using MediatR;
using Microsoft.EntityFrameworkCore;
using Vitarish.Medical.Application.Queries.Prescriptions;
using Vitarish.Medical.Domain.Entities.Prescriptions;
using Vitarish.Medical.Domain.Enums.Prescriptions;
using Vitarish.Medical.Infrastructure.Data;

namespace Vitarish.Medical.Infrastructure.Handlers.Prescriptions;

public sealed class GetPracticePrescribedItemUsageHandler(PrescriptionDbContext dbContext)
    : IRequestHandler<GetPracticePrescribedItemUsageQuery, PracticePrescribedItemUsageDto>
{
    public async Task<PracticePrescribedItemUsageDto> Handle(GetPracticePrescribedItemUsageQuery request, CancellationToken cancellationToken)
    {
        string? search = string.IsNullOrWhiteSpace(request.ItemSearch) ? null : request.ItemSearch.Trim();
        if (!PracticePrescriptionRows.IsValid(request.ClinicId, request.FromUtc, request.ToUtc) ||
            search is { Length: > PracticePrescriptionQueryLimits.MaxItemSearchLength } ||
            request.Category is { } category && !Enum.IsDefined(category))
        {
            return new() { Outcome = PracticePrescriptionQueryOutcome.Invalid };
        }

        IQueryable<PrescriptionItem> items = dbContext.PrescriptionItems.AsNoTracking();
        if (request.Category is { } selected)
        {
            items = items.Where(item => item.Category == selected);
        }

        if (search is not null)
        {
            string term = search.ToLowerInvariant();
            items = items.Where(item => (item.ReferenceCode != null && item.ReferenceCode.ToLower() == term) ||
                (item.DisplayName != null && item.DisplayName.ToLower().Contains(term)));
        }

        IReadOnlyList<PracticePrescriptionRows.Row>? rows = await PracticePrescriptionRows.ReadAsync(
            dbContext, items, request.ClinicId, request.FromUtc, request.ToUtc, cancellationToken);
        if (rows is null)
        {
            return new() { Outcome = PracticePrescriptionQueryOutcome.TooBroad };
        }

        int take = Math.Clamp(request.Take, 1, PracticePrescriptionQueryLimits.MaxTake);
        PracticePrescribedItemUsage[] usage = [.. rows
            .GroupBy(row => row.ItemKey, StringComparer.Ordinal)
            .Select(group => new PracticePrescribedItemUsage(
                group.Key,
                group.Select(row => row.ReferenceCode).FirstOrDefault(code => !string.IsNullOrWhiteSpace(code)),
                group.OrderByDescending(row => row.IssuedAt).Select(row => row.DisplayName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)),
                group.OrderByDescending(row => row.IssuedAt).First().Category,
                group.Select(row => row.PrescriptionId).Distinct().Count(),
                group.Select(row => row.PatientId).Distinct().Count(),
                group.Min(row => row.IssuedAt),
                group.Max(row => row.IssuedAt)))
            .OrderByDescending(item => item.PatientCount)
            .ThenByDescending(item => item.PrescriptionCount)
            .ThenBy(item => item.ItemKey, StringComparer.Ordinal)];

        return new()
        {
            Outcome = PracticePrescriptionQueryOutcome.Answered,
            Items = [.. usage.Take(take)],
            HasMore = usage.Length > take,
            PrescriptionCount = rows.Select(row => row.PrescriptionId).Distinct().Count(),
            PatientCount = rows.Select(row => row.PatientId).Distinct().Count()
        };
    }
}

public sealed class GetPracticePrescribedItemPatientsHandler(PrescriptionDbContext dbContext)
    : IRequestHandler<GetPracticePrescribedItemPatientsQuery, PracticePrescribedItemPatientsDto>
{
    public async Task<PracticePrescribedItemPatientsDto> Handle(GetPracticePrescribedItemPatientsQuery request, CancellationToken cancellationToken)
    {
        string? key = string.IsNullOrWhiteSpace(request.ItemKey) ? null : request.ItemKey.Trim();
        if (!PracticePrescriptionRows.IsValid(request.ClinicId, request.FromUtc, request.ToUtc) ||
            key is null or { Length: > PracticePrescriptionQueryLimits.MaxItemKeyLength })
        {
            return new() { Outcome = PracticePrescriptionQueryOutcome.Invalid };
        }

        // The same key the usage query reports: the reference code, or the trimmed display name of an uncoded item.
        IQueryable<PrescriptionItem> items = dbContext.PrescriptionItems.AsNoTracking().Where(item =>
            item.ReferenceCode == key ||
            ((item.ReferenceCode == null || item.ReferenceCode == "") && item.DisplayName != null && item.DisplayName.Trim() == key));
        IReadOnlyList<PracticePrescriptionRows.Row>? rows = await PracticePrescriptionRows.ReadAsync(
            dbContext, items, request.ClinicId, request.FromUtc, request.ToUtc, cancellationToken);
        if (rows is null)
        {
            return new() { Outcome = PracticePrescriptionQueryOutcome.TooBroad };
        }

        int take = Math.Clamp(request.Take, 1, PracticePrescriptionQueryLimits.MaxTake);
        PracticePrescribedItemPatient[] patients = [.. rows
            .GroupBy(row => row.PatientId)
            .Select(group => new PracticePrescribedItemPatient(
                group.Key,
                group.Select(row => row.PrescriptionId).Distinct().Count(),
                group.Min(row => row.IssuedAt),
                group.Max(row => row.IssuedAt)))
            .OrderByDescending(patient => patient.LastIssuedAt)
            .ThenBy(patient => patient.PatientId)];

        return new()
        {
            Outcome = PracticePrescriptionQueryOutcome.Answered,
            Patients = [.. patients.Take(take)],
            PatientCount = patients.Length
        };
    }
}

/// <summary>The issued prescription items of one clinic and period that the practice-level queries aggregate.</summary>
internal static class PracticePrescriptionRows
{
    internal sealed record Row(
        string ItemKey,
        string? ReferenceCode,
        string? DisplayName,
        PrescriptionItemCategory Category,
        Guid PrescriptionId,
        Guid PatientId,
        DateTime IssuedAt);

    /// <summary>
    /// The period limit is in practice-local days; one day of slack absorbs daylight-saving shifts in the UTC span of a
    /// period the caller already limited.
    /// </summary>
    internal static bool IsValid(Guid clinicId, DateTime fromUtc, DateTime toUtc) =>
        clinicId != Guid.Empty &&
        fromUtc < toUtc &&
        (toUtc - fromUtc).TotalDays <= PracticePrescriptionQueryLimits.MaxPeriodDays + 1;

    /// <summary>Returns null when more rows match than one question may read.</summary>
    internal static async Task<IReadOnlyList<Row>?> ReadAsync(
        PrescriptionDbContext dbContext,
        IQueryable<PrescriptionItem> items,
        Guid clinicId,
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken)
    {
        IQueryable<PrescriptionRecord> issued = dbContext.Prescriptions.AsNoTracking()
            .Where(PrescriptionRecord.IsIssued(dbContext.PrescriptionSubmissions.AsNoTracking()))
            .Where(record => record.ClinicId == clinicId &&
                (record.SubmittedAt ?? record.CreatedAt) >= fromUtc &&
                (record.SubmittedAt ?? record.CreatedAt) < toUtc);

        var rows = await (
                from item in items
                join record in issued on item.PrescriptionRecordId equals record.Id
                where (item.ReferenceCode != null && item.ReferenceCode != "") || (item.DisplayName != null && item.DisplayName.Trim() != "")
                select new
                {
                    item.ReferenceCode,
                    item.DisplayName,
                    item.Category,
                    PrescriptionId = record.Id,
                    record.PatientId,
                    IssuedAt = record.SubmittedAt ?? record.CreatedAt
                })
            .Take(PracticePrescriptionQueryLimits.MaxItemsRead + 1)
            .ToListAsync(cancellationToken);

        if (rows.Count > PracticePrescriptionQueryLimits.MaxItemsRead)
        {
            return null;
        }

        return [.. rows.Select(row => new Row(
            string.IsNullOrEmpty(row.ReferenceCode) ? row.DisplayName!.Trim() : row.ReferenceCode,
            row.ReferenceCode,
            row.DisplayName,
            row.Category,
            row.PrescriptionId,
            row.PatientId,
            row.IssuedAt))];
    }
}
