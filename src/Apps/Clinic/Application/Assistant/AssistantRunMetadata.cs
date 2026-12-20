namespace Vitarish.Clinic.Application.Assistant;

/// <summary>
/// Keys of the trusted run metadata that the Clinic assistant writes for every run and its tools read. The values come
/// from the authenticated request, never from the model.
/// </summary>
public static class AssistantRunMetadata
{
    public const string PracticeId = "practiceId";
    public const string AuthenticatedUserId = "authenticatedUserId";
    public const string TimeZone = "timeZone";
    public const string CurrentUtc = "currentUtc";
    public const string PatientId = "patientId";
    public const string SubjectKind = "subjectKind";
}
