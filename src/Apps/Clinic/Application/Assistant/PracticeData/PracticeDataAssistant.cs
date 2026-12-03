namespace Vitarish.Clinic.Application.Assistant.PracticeData;

/// <summary>
/// The practice-data capability of the operations assistant: questions across all of a practice's patients,
/// answered from issued prescriptions and from the clinical notes the signed-in user may open
/// (practice ADR-0002).
/// </summary>
public static class PracticeDataAssistant
{
    public const string CapabilityName = "PracticeData";
    public const string PrescriptionUsageToolName = "practice_prescription_usage";
    public const string PrescribedPatientsToolName = "practice_prescribed_patients";
    public const string NoteSearchToolName = "practice_search_notes";

    /// <summary>The <c>outcome</c> values of the prescription tools' results.</summary>
    public const string AnsweredOutcome = "answered";
    public const string TooBroadOutcome = "tooBroad";
    public const string InvalidOutcome = "invalid";
}
