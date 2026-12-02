using Vitarish.Entities.Server.Data;
using Vitarish.Entities.Contracts.Models;

namespace Vitarish.Appointments.Infrastructure.Repositories;

/// <summary>Serializes concurrent writes to a shift's bookable date, including occurrence changes.</summary>
internal static class ShiftDateWriteLocks
{
    internal static EntityError Conflict => EntityError.Concurrency("This slot is temporarily locked. Please try again.");

    internal static async Task<ShiftReservationLock[]?> AcquireAsync(
        AppointmentsDbContext dbContext,
        string tenantId,
        Guid shiftId,
        IEnumerable<DateOnly> dates,
        CancellationToken cancellationToken)
    {
        ShiftReservationLock[] locks = [.. dates.Distinct().Order().Select(date => new ShiftReservationLock
        {
            TenantId = tenantId,
            ShiftId = shiftId,
            Date = date
        })];

        dbContext.ShiftReservationLocks.AddRange(locks);
        try
        {
            _ = await dbContext.SaveChangesAsync(cancellationToken);
            return locks;
        }
        catch (DbUpdateException exception) when (DatabaseExceptions.IsUniqueConstraintViolation(exception))
        {
            foreach (ShiftReservationLock entry in locks)
            {
                dbContext.Entry(entry).State = EntityState.Detached;
            }
            return null;
        }
    }
}
