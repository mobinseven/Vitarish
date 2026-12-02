using Microsoft.EntityFrameworkCore.Storage;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Appointments.Domain.Rules;
using Vitarish.Appointments.Domain.Services;
using Vitarish.Appointments.Infrastructure.Services;
using Vitarish.Entities.Server.Data;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Appointments.Infrastructure.AgentCapabilities;

internal sealed class ShiftOccurrenceChangeAuthority(IRequestContext context) : IShiftOccurrenceChangeAuthority
{
    public bool CanChange(ShiftOccurrenceChangeContext change) =>
        string.Equals(change.PracticeId, context.TenantId, StringComparison.Ordinal) &&
        string.Equals(change.ActorId, context.UserId, StringComparison.Ordinal) &&
        (context.IsTenantOwner() || context.IsPlatformAdmin());
}

internal sealed class ShiftOccurrenceChangeStore(
    IDbContextFactory<AppointmentsDbContext> contexts,
    TimeProvider timeProvider) : IShiftOccurrenceChangeStore
{
    public async Task<AgentSchedulingResult<ShiftOccurrenceChangeSnapshot>> ReadAsync(
        ShiftOccurrenceChangeRequest request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using AppointmentsDbContext dbContext = await contexts.CreateDbContextAsync(cancellationToken);
        return await ReadCurrentAsync(dbContext, request, now, cancellationToken);
    }

    public async Task<AgentSchedulingResult> CommitAsync(
        ShiftOccurrenceChangeProposal proposal, CancellationToken cancellationToken)
    {
        await using AppointmentsDbContext strategyContext = await contexts.CreateDbContextAsync(cancellationToken);
        IExecutionStrategy strategy = strategyContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using AppointmentsDbContext dbContext = await contexts.CreateDbContextAsync(cancellationToken);
            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            ShiftOccurrenceKey target = proposal.Request.Target;
            ShiftReservationLock[]? locks = await ShiftDateWriteLocks.AcquireAsync(
                dbContext, proposal.Context.PracticeId, target.ShiftId,
                [target.OriginalDate, proposal.Before.Current.Window.Date, proposal.Request.ProposedWindow.Date],
                cancellationToken);
            if (locks is null)
            {
                return new AgentSchedulingResult(AgentSchedulingStatus.Conflict, proposal.Id);
            }

            try
            {
                AgentSchedulingResult result = await CommitLockedAsync(dbContext, proposal, cancellationToken);
                dbContext.ShiftReservationLocks.RemoveRange(locks);
                _ = await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return result;
            }
            catch (DbUpdateConcurrencyException)
            {
                return new AgentSchedulingResult(AgentSchedulingStatus.Conflict, proposal.Id);
            }
            catch (DbUpdateException exception) when (DatabaseExceptions.IsUniqueConstraintViolation(exception))
            {
                return new AgentSchedulingResult(AgentSchedulingStatus.Conflict, proposal.Id);
            }
        });
    }

    private async Task<AgentSchedulingResult> CommitLockedAsync(
        AppointmentsDbContext dbContext, ShiftOccurrenceChangeProposal proposal, CancellationToken cancellationToken)
    {
        ShiftOccurrenceKey target = proposal.Request.Target;
        ShiftOccurrenceChangeReceipt? receipt = await dbContext.ShiftOccurrenceChangeReceipts.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == proposal.Id, cancellationToken);
        if (receipt is not null)
        {
            return receipt.ActorId == proposal.Context.ActorId && receipt.ConversationId == proposal.Context.ConversationId &&
                receipt.ShiftId == target.ShiftId && receipt.OriginalDate == target.OriginalDate
                ? new(AgentSchedulingStatus.AlreadyApplied, proposal.Id, receipt.ShiftId)
                : new(AgentSchedulingStatus.Forbidden);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (proposal.ExpiresAt <= now)
        {
            return new(AgentSchedulingStatus.Expired, proposal.Id);
        }

        AgentSchedulingResult<ShiftOccurrenceChangeSnapshot> current = await ReadCurrentAsync(dbContext, proposal.Request, now, cancellationToken, proposal.Before);
        if (current.Status != AgentSchedulingStatus.Succeeded || current.Value is null)
        {
            return new(current.Status, proposal.Id, Message: current.Message);
        }

        if (current.Value != proposal.Before)
        {
            return new(AgentSchedulingStatus.Conflict, proposal.Id);
        }

        ShiftOccurrenceOverride? row = await dbContext.ShiftOccurrenceOverrides
            .FirstOrDefaultAsync(item => item.ShiftId == target.ShiftId && item.OriginalDate == target.OriginalDate, cancellationToken);
        if (row is null)
        {
            row = new ShiftOccurrenceOverride
            {
                ShiftId = target.ShiftId,
                OriginalDate = target.OriginalDate
            };
            _ = dbContext.ShiftOccurrenceOverrides.Add(row);
        }

        ShiftOccurrenceWindow window = proposal.Request.ProposedWindow;
        row.EffectiveDate = window.Date;
        row.StartTime = window.StartTime;
        row.EndTime = window.EndTime;
        row.IsClosed = proposal.Request.Kind == ShiftOccurrenceChangeKind.Close;
        row.Revision = proposal.Id;
        _ = dbContext.ShiftOccurrenceChangeReceipts.Add(new ShiftOccurrenceChangeReceipt
        {
            Id = proposal.Id,
            ShiftId = target.ShiftId,
            OriginalDate = target.OriginalDate,
            ActorId = proposal.Context.ActorId,
            ConversationId = proposal.Context.ConversationId
        });
        return new(AgentSchedulingStatus.Succeeded, proposal.Id, target.ShiftId);
    }

    private static async Task<AgentSchedulingResult<ShiftOccurrenceChangeSnapshot>> ReadCurrentAsync(
        AppointmentsDbContext dbContext, ShiftOccurrenceChangeRequest request, DateTimeOffset now,
        CancellationToken cancellationToken, ShiftOccurrenceChangeSnapshot? expected = null)
    {
        ShiftOccurrenceKey target = request.Target;
        Shift? shift = await dbContext.Shifts.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == target.ShiftId, cancellationToken);
        if (shift is null)
        {
            return new(AgentSchedulingStatus.NotFound);
        }

        ShiftOccurrenceOverride? row = await dbContext.ShiftOccurrenceOverrides.AsNoTracking()
            .FirstOrDefaultAsync(item => item.ShiftId == target.ShiftId && item.OriginalDate == target.OriginalDate, cancellationToken);
        if (row is null && target.OriginalDate.DayOfWeek != shift.DayOfWeek)
        {
            return new(AgentSchedulingStatus.NotFound);
        }

        ShiftOccurrence current = row?.ToOccurrence() ??
            new(target, new(target.OriginalDate, shift.StartTime, shift.EndTime), IsClosed: false);
        Guid revision = row?.Revision ?? Guid.Empty;
        DateTime modifiedAt = shift.UpdatedAt ?? shift.CreatedAt;
        if (expected is not null && (current != expected.Current || revision != expected.Revision ||
            modifiedAt != expected.ShiftModifiedAt || shift.TimeZone != expected.TimeZone))
        {
            return new(AgentSchedulingStatus.Conflict);
        }

        if (shift.Status != ShiftStatus.Active ||
            !ShiftBookingRules.TryGetSlotStart(shift, current.Window, out DateTime currentStart) ||
            currentStart <= now.UtcDateTime)
        {
            return new(AgentSchedulingStatus.Conflict);
        }

        bool closedByPolicy = await dbContext.ShiftBookingPolicies.AsNoTracking().AnyAsync(
            policy => policy.ShiftId == target.ShiftId && policy.Date == target.OriginalDate && policy.Closed,
            cancellationToken);
        if (closedByPolicy)
        {
            return new(AgentSchedulingStatus.Conflict);
        }

        DateOnly date = current.Window.Date;
        DateTime utcNow = now.UtcDateTime;
        TimeSpan?[] bookingDurations = await ActiveBookings(dbContext, shift.Id, date, utcNow)
            .Select(reservation => reservation.EstimatedSessionLength)
            .ToArrayAsync(cancellationToken);
        TimeSpan booked = TimeSpan.Zero;
        foreach (TimeSpan? duration in bookingDurations)
        {
            booked += duration is { Ticks: > 0 } known ? known : current.Window.Duration;
        }

        ShiftOccurrenceChangeFailure? failure = ShiftOccurrenceChangeRules.Validate(
            current, request.Kind, request.ProposedWindow, booked);
        if (failure is not null)
        {
            return new(failure is ShiftOccurrenceChangeFailure.InvalidChange or ShiftOccurrenceChangeFailure.InvalidWindow
                ? AgentSchedulingStatus.ValidationFailure
                : AgentSchedulingStatus.Conflict, Message: failure.Value.ToString());
        }

        if (!ShiftBookingRules.TryGetSlotStart(shift, request.ProposedWindow, out DateTime proposedStart) ||
            proposedStart <= utcNow)
        {
            return new(AgentSchedulingStatus.ValidationFailure);
        }

        DateOnly destination = request.ProposedWindow.Date;
        if (destination != date &&
            (await ShiftOccurrenceRepository.ReadOnDateAsync(dbContext, shift, destination, cancellationToken) is not null ||
             await ActiveBookings(dbContext, shift.Id, destination, utcNow).AnyAsync(cancellationToken)))
        {
            return new(AgentSchedulingStatus.Conflict);
        }

        return new(AgentSchedulingStatus.Succeeded, new ShiftOccurrenceChangeSnapshot(
            current, revision, modifiedAt,
            shift.TimeZone, bookingDurations.Length, booked));
    }

    private static IQueryable<Reservation> ActiveBookings(AppointmentsDbContext dbContext, Guid shiftId, DateOnly date, DateTime now) =>
        dbContext.Reservations.AsNoTracking()
            .Where(row => row.ShiftId == shiftId && row.Date == date &&
                (row.Status == ReservationStatus.Pending || row.Status == ReservationStatus.Confirmed ||
                 row.Status == ReservationStatus.Present || row.Status == ReservationStatus.Completed) &&
                (!row.IsHold || row.ExpiresAt == null || row.ExpiresAt > now));
}
