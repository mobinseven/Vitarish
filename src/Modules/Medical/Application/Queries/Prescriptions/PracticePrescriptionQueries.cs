using MediatR;
using Vitarish.Medical.Domain.Entities.Prescriptions;
using Vitarish.Medical.Domain.Enums.Prescriptions;

namespace Vitarish.Medical.Application.Queries.Prescriptions;

/// <summary>Bounds shared by the practice-level prescription queries.</summary>
public static class PracticePrescriptionQueryLimits
{
    public const int MaxTake = 50;

    /// <summary>
    /// The most prescription items one question may read. A broader question is answered as too broad instead of
    /// being read whole or answered from a partial count.
    /// </summary>
    public const int MaxItemsRead = 100_000;

    /// <summary>The longest period one question may cover, in practice-local days.</summary>
    public const int MaxPeriodDays = 3_660;

    /// <summary>The longest item search text.</summary>
    public const int MaxItemSearchLength = 100;

    /// <summary>
    /// The longest item key: a reference code, or the display name of an uncoded item, whose stored length bounds
    /// every key.
    /// </summary>
    public const int MaxItemKeyLength = PrescriptionItem.MaxDisplayNameLength;
}

/// <summary>
/// How often each item was prescribed in one clinic over a period. Only issued prescriptions count
/// (<see cref="Vitarish.Medical.Domain.Entities.Prescriptions.PrescriptionRecord.IsIssued"/>), dated by submission, or by creation
/// when no submission time is recorded. Items are grouped by <see cref="PracticePrescribedItemUsage.ItemKey"/>.
/// </summary>
public sealed record GetPracticePrescribedItemUsageQuery : IRequest<PracticePrescribedItemUsageDto>
{
    public required Guid ClinicId { get; init; }

    /// <summary>Inclusive start, UTC.</summary>
    public required DateTime FromUtc { get; init; }

    /// <summary>Exclusive end, UTC.</summary>
    public required DateTime ToUtc { get; init; }

    public PrescriptionItemCategory? Category { get; init; }

    /// <summary>Matches an item's reference code exactly or its display name in part, ignoring case.</summary>
    public string? ItemSearch { get; init; }

    public int Take { get; init; } = 20;
}

/// <summary>The patients of one clinic who were issued a given item over a period, most recent first.</summary>
public sealed record GetPracticePrescribedItemPatientsQuery : IRequest<PracticePrescribedItemPatientsDto>
{
    public required Guid ClinicId { get; init; }
    public required DateTime FromUtc { get; init; }
    public required DateTime ToUtc { get; init; }

    /// <summary>The item's <see cref="PracticePrescribedItemUsage.ItemKey"/>.</summary>
    public required string ItemKey { get; init; }

    public int Take { get; init; } = 20;
}

public enum PracticePrescriptionQueryOutcome
{
    Answered,

    /// <summary>The period or item filter is invalid; nothing was read.</summary>
    Invalid,

    /// <summary>More items match than one question may read; narrow the period or the item.</summary>
    TooBroad
}

public sealed record PracticePrescribedItemUsageDto
{
    public PracticePrescriptionQueryOutcome Outcome { get; init; }
    public IReadOnlyList<PracticePrescribedItemUsage> Items { get; init; } = [];
    public bool HasMore { get; init; }

    /// <summary>Distinct issued prescriptions that contain at least one matching item.</summary>
    public int PrescriptionCount { get; init; }

    /// <summary>Distinct patients with at least one matching item.</summary>
    public int PatientCount { get; init; }
}

/// <summary>
/// One item's usage. <see cref="ItemKey"/> is the reference code, or the trimmed display name for an item recorded
/// without a code; <see cref="GetPracticePrescribedItemPatientsQuery"/> accepts it unchanged. <see cref="Category"/> is
/// the item's most recent category.
/// </summary>
public sealed record PracticePrescribedItemUsage(
    string ItemKey,
    string? ReferenceCode,
    string? DisplayName,
    PrescriptionItemCategory Category,
    int PrescriptionCount,
    int PatientCount,
    DateTime FirstIssuedAt,
    DateTime LastIssuedAt);

public sealed record PracticePrescribedItemPatientsDto
{
    public PracticePrescriptionQueryOutcome Outcome { get; init; }
    public IReadOnlyList<PracticePrescribedItemPatient> Patients { get; init; } = [];

    /// <summary>All matching patients, including those beyond <see cref="Patients"/>.</summary>
    public int PatientCount { get; init; }
}

public sealed record PracticePrescribedItemPatient(
    Guid PatientId,
    int PrescriptionCount,
    DateTime FirstIssuedAt,
    DateTime LastIssuedAt);
