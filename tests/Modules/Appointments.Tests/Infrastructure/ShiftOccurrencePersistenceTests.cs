using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Testcontainers.PostgreSql;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Appointments.Domain.Entities;
using Vitarish.Appointments.Domain.Enums;
using Vitarish.Appointments.Domain.Models;
using Vitarish.Appointments.Domain.Rules;
using Vitarish.Appointments.Domain.Services;
using Vitarish.Appointments.Infrastructure.Data;
using Vitarish.Appointments.Infrastructure.DependencyInjection;
using Vitarish.Appointments.Infrastructure.Repositories;
using Vitarish.Appointments.Infrastructure.Services;
using Vitarish.Entities.Server.Core;
using Vitarish.Entities.Server.Repositories;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Testing;
using ServiceProvider = Microsoft.Extensions.DependencyInjection.ServiceProvider;

namespace Vitarish.Appointments.Tests.Infrastructure;

public sealed class ShiftOccurrencePersistenceTests
{
    private const string Practice = "occurrence-practice";
    private const string Actor = "occurrence-owner";
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly FirstDate = new(2026, 12, 7);
    private static readonly TimeOnly Start = new(9, 0);
    private static readonly TimeOnly End = new(12, 0);

    [DockerFact]
    public async Task Changes_survive_reload_without_changing_siblings_and_replay_is_idempotent()
    {
        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        TestContextFactory factory = new(postgres.GetConnectionString(), RequestContext(Practice));
        await using ServiceProvider services = Services(factory);
        Shift shift = await SeedAsync(factory);
        ShiftOccurrenceChanges changes = services.GetRequiredService<ShiftOccurrenceChanges>();
        ShiftOccurrenceChangeContext context = new(Practice, Actor, Guid.NewGuid());

        var requests = new[]
        {
            Request(shift, 0, ShiftOccurrenceChangeKind.Close, FirstDate, End),
            Request(shift, 1, ShiftOccurrenceChangeKind.Move, FirstDate.AddDays(8), End),
            Request(shift, 2, ShiftOccurrenceChangeKind.Shorten, FirstDate.AddDays(14), new(11, 0)),
            Request(shift, 3, ShiftOccurrenceChangeKind.Extend, FirstDate.AddDays(21), new(13, 0))
        };
        foreach (ShiftOccurrenceChangeRequest request in requests)
        {
            ShiftOccurrenceChangeProposal proposal = await PrepareAsync(changes, context, request);
            Assert.Equal(AgentSchedulingStatus.Succeeded, (await changes.ConfirmAsync(context, proposal, default)).Status);
            Assert.Equal(AgentSchedulingStatus.AlreadyApplied, (await changes.ConfirmAsync(context, proposal, default)).Status);
        }

        await using AppointmentsDbContext reloaded = factory.CreateDbContext();
        Shift loadedShift = await reloaded.Shifts.SingleAsync();
        ShiftOccurrenceOverride[] rows = await reloaded.ShiftOccurrenceOverrides.AsNoTracking().ToArrayAsync();
        Assert.Equal(4, rows.Length);
        Assert.Equal(4, await reloaded.ShiftOccurrenceChangeReceipts.CountAsync());
        ShiftOccurrence[] overrides = rows.Select(row => row.ToOccurrence()).ToArray();
        foreach (ShiftOccurrenceChangeRequest request in requests)
        {
            ShiftOccurrence occurrence = Assert.Single(overrides, row => row.Key == request.Target);
            Assert.Equal(request.ProposedWindow, occurrence.Window);
            Assert.Equal(request.Kind == ShiftOccurrenceChangeKind.Close, occurrence.IsClosed);
        }
        Assert.Null(ShiftOccurrenceSchedule.OnDate(loadedShift, FirstDate.AddDays(7), overrides));
        IEntityRepository<Reservation, ReservationDescriptor> reservations = new ReservationRepository(reloaded, factory.Context);
        await Assert.ThrowsAsync<EntityFailureException>(() => reservations.AddAsync(new Reservation
        {
            ShiftId = shift.Id,
            Date = FirstDate,
            Status = ReservationStatus.Pending
        }, default));
        Assert.Empty(await reloaded.Reservations.ToListAsync());
        Assert.Empty(await reloaded.ShiftReservationLocks.ToListAsync());
        DateOnly sibling = FirstDate.AddDays(28);
        Assert.Equal(new ShiftOccurrence(new(shift.Id, sibling), new(sibling, Start, End), false),
            ShiftOccurrenceSchedule.OnDate(loadedShift, sibling, overrides));
        var reader = new ShiftBookableDateQueryService(new ShiftRepository(reloaded), new ShiftReservationViewRepository(reloaded), reloaded, new TestClock());
        ShiftDateRangeQuery range = new() { DateFrom = FirstDate, DateTo = sibling };
        var scheduled = await reader.GetScheduledDatesAsync(shift.Id, range, default);
        Assert.Contains(scheduled, row => row.Date == FirstDate && row.OriginalDate == FirstDate && row.IsClosed);
        Assert.Contains(scheduled, row => row.Date == FirstDate.AddDays(8) && row.OriginalDate == FirstDate.AddDays(7));
        var bookable = await reader.GetBookableDatesAsync(shift.Id, range, default);
        Assert.DoesNotContain(bookable, row => row.Date == FirstDate || row.Date == FirstDate.AddDays(7));
        Assert.Contains(bookable, row => row.Date == sibling && row.StartTime == Start && row.EndTime == End);

        var afterBookingWindow = new ShiftBookableDateQueryService(new ShiftRepository(reloaded),
            new ShiftReservationViewRepository(reloaded), reloaded, new TestClock(Now.AddDays(40)));
        Assert.Contains(await afterBookingWindow.GetScheduledDatesAsync(shift.Id, range, default),
            row => row.Date == FirstDate.AddDays(8) && row.OriginalDate == FirstDate.AddDays(7));
        Assert.Empty(await afterBookingWindow.GetBookableDatesAsync(shift.Id, range, default));
    }

    [DockerFact]
    public async Task Confirmation_rechecks_bookings_ownership_and_overlapping_reviews()
    {
        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        TestContextFactory factory = new(postgres.GetConnectionString(), RequestContext(Practice));
        await using ServiceProvider services = Services(factory);
        Shift shift = await SeedAsync(factory);
        ShiftOccurrenceChanges changes = services.GetRequiredService<ShiftOccurrenceChanges>();
        ShiftOccurrenceChangeContext context = new(Practice, Actor, Guid.NewGuid());

        ShiftOccurrenceChangeRequest close = Request(shift, 0, ShiftOccurrenceChangeKind.Close, FirstDate, End);
        ShiftOccurrenceChangeProposal proposal = await PrepareAsync(changes, context, close);
        Assert.Equal(AgentSchedulingStatus.Forbidden,
            (await changes.ConfirmAsync(context with { ConversationId = Guid.NewGuid() }, proposal, default)).Status);
        await using (AppointmentsDbContext booking = factory.CreateDbContext())
        {
            _ = booking.Reservations.Add(new() { Id = Guid.NewGuid(), ShiftId = shift.Id, Date = FirstDate, Status = ReservationStatus.Confirmed });
            _ = await booking.SaveChangesAsync();
        }
        Assert.Equal(AgentSchedulingStatus.Conflict, (await changes.ConfirmAsync(context, proposal, default)).Status);

        DateOnly nextWeek = FirstDate.AddDays(7);
        ShiftOccurrenceChangeRequest collision = Request(shift, 1, ShiftOccurrenceChangeKind.Move, nextWeek.AddDays(7), End);
        Assert.Equal(AgentSchedulingStatus.Conflict, (await changes.PrepareAsync(context, collision, default)).Status);
        ShiftOccurrenceChangeRequest extend = Request(shift, 1, ShiftOccurrenceChangeKind.Extend, nextWeek, new(13, 0));
        ShiftOccurrenceChangeProposal first = await PrepareAsync(changes, context, extend);
        ShiftOccurrenceChangeProposal second = await PrepareAsync(changes, context, extend);
        AgentSchedulingResult[] results = await Task.WhenAll(changes.ConfirmAsync(context, first, default), changes.ConfirmAsync(context, second, default));
        Assert.Single(results, result => result.Status == AgentSchedulingStatus.Succeeded);
        Assert.Single(results, result => result.Status == AgentSchedulingStatus.Conflict);

        await using ServiceProvider otherPractice = Services(new TestContextFactory(postgres.GetConnectionString(), RequestContext("other-practice")));
        ShiftOccurrenceChanges other = otherPractice.GetRequiredService<ShiftOccurrenceChanges>();
        Assert.Equal(AgentSchedulingStatus.Forbidden, (await other.ConfirmAsync(context, first, default)).Status);
        Assert.Equal(AgentSchedulingStatus.NotFound,
            (await other.PrepareAsync(context with { PracticeId = "other-practice" }, extend, default)).Status);

        await using AppointmentsDbContext reloaded = factory.CreateDbContext();
        ShiftOccurrenceOverride accepted = await reloaded.ShiftOccurrenceOverrides.SingleAsync();
        Assert.Equal(nextWeek, accepted.OriginalDate);
        Assert.Equal(new TimeOnly(13, 0), accepted.EndTime);
        Assert.Equal(FirstDate, (await reloaded.Reservations.SingleAsync()).Date);
        Assert.Equal(1, await reloaded.ShiftOccurrenceChangeReceipts.CountAsync());
    }

    private static async Task<ShiftOccurrenceChangeProposal> PrepareAsync(
        ShiftOccurrenceChanges changes, ShiftOccurrenceChangeContext context, ShiftOccurrenceChangeRequest request)
    {
        AgentSchedulingResult<ShiftOccurrenceChangeProposal> result = await changes.PrepareAsync(context, request, default);
        Assert.Equal(AgentSchedulingStatus.Prepared, result.Status);
        return Assert.IsType<ShiftOccurrenceChangeProposal>(result.Value);
    }

    private static ShiftOccurrenceChangeRequest Request(
        Shift shift, int week, ShiftOccurrenceChangeKind kind, DateOnly effectiveDate, TimeOnly end) =>
        new(new(shift.Id, FirstDate.AddDays(week * 7)), kind, new(effectiveDate, Start, end));

    private static async Task<Shift> SeedAsync(TestContextFactory factory)
    {
        await using AppointmentsDbContext context = factory.CreateDbContext();
        await context.Database.MigrateAsync();
        await ViewsInitializerExtensions.InitializeViewsAsync(context, NullLogger<AppointmentsDbContext>.Instance);
        Shift shift = new()
        {
            Id = Guid.NewGuid(),
            CreatedAt = Now.UtcDateTime,
            DayOfWeek = FirstDate.DayOfWeek,
            StartTime = Start,
            EndTime = End,
            Status = ShiftStatus.Active
        };
        _ = context.Shifts.Add(shift);
        _ = await context.SaveChangesAsync();
        return shift;
    }

    private static ServiceProvider Services(TestContextFactory factory)
    {
        ServiceCollection services = new();
        services.AddSingleton<IDbContextFactory<AppointmentsDbContext>>(factory);
        services.AddSingleton(factory.Context);
        services.AddSingleton<TimeProvider>(new TestClock());
        services.AddAppointmentsInfrastructure();
        return services.BuildServiceProvider();
    }

    private static IRequestContext RequestContext(string practice)
    {
        Mock<IRequestContext> context = new();
        context.SetupGet(value => value.TenantId).Returns(practice);
        context.SetupGet(value => value.UserId).Returns(Actor);
        context.SetupGet(value => value.User).Returns(new ClaimsPrincipal(new ClaimsIdentity(
            [new(ClaimTypes.Role, $"{practice}:{IdentityDefinitions.TenantOwner}")], "test")));
        return context.Object;
    }

    private sealed class TestClock(DateTimeOffset? current = null) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => current ?? Now;
    }

    private sealed class TestContextFactory(string connection, IRequestContext context) : IDbContextFactory<AppointmentsDbContext>
    {
        public IRequestContext Context => context;
        public AppointmentsDbContext CreateDbContext() => new(
            new DbContextOptionsBuilder<AppointmentsDbContext>().UseNpgsql(connection, postgres => postgres.EnableRetryOnFailure()).Options,
            [], context);
    }
}
