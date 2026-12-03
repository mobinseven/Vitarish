using System.Text.Json.Serialization;

namespace Vitarish.Clinic.Infrastructure.Assistant.Capabilities.PracticeData;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PracticePrescriptionUsageResponse))]
[JsonSerializable(typeof(PracticePrescribedPatientsResponse))]
[JsonSerializable(typeof(PracticeNoteSearchResponse))]
internal sealed partial class PracticeDataJsonSerializerContext : JsonSerializerContext;

/// <summary>Practice-wide counts of issued prescription items; the period is practice-local and inclusive.</summary>
internal sealed record PracticePrescriptionUsageResponse(
    string Outcome,
    DateOnly From,
    DateOnly To,
    int PrescriptionCount,
    int PatientCount,
    IReadOnlyList<PracticePrescriptionUsageItem> Items,
    bool HasMore);

internal sealed record PracticePrescriptionUsageItem(
    string ItemKey,
    string? ReferenceCode,
    string? DisplayName,
    string Category,
    int PrescriptionCount,
    int PatientCount,
    DateOnly FirstIssuedOn,
    DateOnly LastIssuedOn);

/// <summary>
/// The patients issued one item. <c>candidates</c> has the patient-candidate shape of <c>search_patients</c>, so the
/// same presentation shows it and the tokens work with the other patient tools.
/// </summary>
internal sealed record PracticePrescribedPatientsResponse(
    string Outcome,
    DateOnly From,
    DateOnly To,
    string ItemKey,
    int PatientCount,
    IReadOnlyList<PracticePrescribedPatient> Candidates,
    int NotListedCount,
    bool HasMore);

internal sealed record PracticePrescribedPatient(
    string CandidateToken,
    string DisplayName,
    DateOnly? DateOfBirth,
    string MaskedPhone,
    string MaskedIdentification,
    int PrescriptionCount,
    DateOnly FirstIssuedOn,
    DateOnly LastIssuedOn);

internal sealed record PracticeNoteSearchResponse(string Query, IReadOnlyList<PracticeNote> Notes, bool HasMore);

/// <summary>One matching note or step description, with the patient it belongs to when that patient is current.</summary>
internal sealed record PracticeNote(
    string Kind,
    Guid? StepId,
    string? StepTitle,
    string Excerpt,
    string? PatientCandidateToken,
    string? PatientName);
