using Microsoft.EntityFrameworkCore;
using Moq;
using Testcontainers.PostgreSql;
using Vitarish.Appointments.Domain.Entities;
using Vitarish.Appointments.Domain.Enums;
using Vitarish.Appointments.Infrastructure.Data;
using Vitarish.Appointments.Infrastructure.Migrations.AppointmentsDb;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Testing;

namespace Vitarish.Appointments.Tests.Infrastructure;

public sealed class ReservationChangeOutboxTests
{
    private const string Practice = "booking-practice";
    private readonly Clock clock = new();

    [DockerFact]
    public async Task Only_committed_changes_survive_and_expired_workers_cannot_acknowledge_redelivery()
    {
        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        AppointmentsDbContext Open(string tenant = Practice, bool capture = true)
        {
            Mock<IRequestContext> request = new();
            request.SetupGet(context => context.TenantId).Returns(tenant);
            return new(new DbContextOptionsBuilder<AppointmentsDbContext>()
                .UseNpgsql(postgres.GetConnectionString()).Options,
                capture ? [new ReservationChangeCapture(clock)] : [], request.Object);
        }

        Guid shiftId = Guid.NewGuid();
        Guid id = Guid.NewGuid();
        await using (var db = Open(capture: false))
        {
            await db.Database.MigrateAsync(nameof(StoreDatedShiftChangeReceipts));
            db.Shifts.Add(new Shift { Id = shiftId, StartTime = new(9, 0), EndTime = new(12, 0), Status = ShiftStatus.Active });
            db.Reservations.Add(Booking(id, shiftId));
            await db.SaveChangesAsync();
            await db.Database.MigrateAsync();
            db.ChangeTracker.Clear();
            Assert.Equal(id, (await db.Reservations.SingleAsync()).Id);
            Assert.Empty(await db.ReservationChanges.ToListAsync());
            db.Reservations.Remove(await db.Reservations.SingleAsync());
            await db.SaveChangesAsync();
            Assert.Empty(await db.ReservationChanges.ToListAsync());
        }

        await using (var db = Open())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            db.Reservations.Add(Booking(id, shiftId));
            await db.SaveChangesAsync();
            Assert.Single(await db.ReservationChanges.ToListAsync());
            await using var reader = Open();
            Assert.Null(await new ReservationChangeOutbox(reader, clock).TryClaimAsync(default));
            await tx.RollbackAsync();
        }

        await using (var db = Open())
        {
            Assert.Empty(await db.Reservations.ToListAsync());
            Assert.Empty(await db.ReservationChanges.ToListAsync());
            Reservation invalid = Booking(id, Guid.NewGuid());
            db.Reservations.Add(invalid);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Empty(await db.ReservationChanges.AsNoTracking().ToListAsync());
            Guid pending = Assert.Single(db.ReservationChanges.Local).Id;
            invalid.ShiftId = shiftId;
            db.SaveChanges();
            Assert.Equal(pending, (await db.ReservationChanges.AsNoTracking().SingleAsync()).Id);
            await db.SaveChangesAsync();
            Assert.Single(await db.ReservationChanges.ToListAsync());
        }

        await using var first = Open();
        await using var second = Open();
        await using var other = Open("other-practice");
        ReservationChangeOutbox a = new(first, clock), b = new(second, clock), foreign = new(other, clock);
        Assert.Null(await foreign.TryClaimAsync(default));
        var claims = await Task.WhenAll(a.TryClaimAsync(default), b.TryClaimAsync(default));
        var original = Assert.Single(claims.OfType<ReservationChangeLease>());
        Assert.Equal(id, original.ReservationId);
        Assert.False(await foreign.AcknowledgeAsync(original, default));
        clock.Advance();
        Assert.False(await a.AcknowledgeAsync(original, default));
        var recovered = Assert.IsType<ReservationChangeLease>(await b.TryClaimAsync(default));
        Assert.Equal(original.EventId, recovered.EventId);
        Assert.NotEqual(original.LeaseId, recovered.LeaseId);
        Assert.False(await a.AcknowledgeAsync(original, default));
        Assert.True(await b.AcknowledgeAsync(recovered, default));
        Assert.False(await b.AcknowledgeAsync(recovered, default));

        var reservation = await first.Reservations.SingleAsync();
        reservation.Date = reservation.Date.AddDays(1);
        await first.SaveChangesAsync();
        var moved = Assert.IsType<ReservationChangeLease>(await b.TryClaimAsync(default));
        Assert.NotEqual(original.EventId, moved.EventId);
        Assert.True(await b.AcknowledgeAsync(moved, default));
        first.Reservations.Remove(reservation);
        await first.SaveChangesAsync();
        for (int attempt = 0; attempt < ReservationChangeOutbox.MaximumAttempts; attempt++)
        {
            Assert.NotNull(await b.TryClaimAsync(default));
            clock.Advance();
        }
        Assert.Null(await b.TryClaimAsync(default));
        Assert.Equal(ReservationChangeOutbox.MaximumAttempts, (await second.ReservationChanges.SingleAsync()).Attempts);
    }

    private static Reservation Booking(Guid id, Guid shiftId) =>
        new() { Id = id, ShiftId = shiftId, Date = new(2026, 12, 14), Status = ReservationStatus.Confirmed };

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance() => now += ReservationChangeOutbox.LeaseDuration;
    }
}
