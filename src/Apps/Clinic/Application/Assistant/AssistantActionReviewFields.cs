namespace Vitarish.Clinic.Application.Assistant;

/// <summary>Stable display fields shared by Clinic appointment surfaces and cancellation reviews.</summary>
public static class ClinicAssistantAppointmentFields
{
    public const string PatientName = "patientName";
    public const string ServiceName = "serviceName";
    public const string ProviderName = "providerName";
    public const string Date = "date";
    public const string ShiftStartTime = "shiftStartTime";
    public const string TimeZone = "timeZone";
    public const string Status = "status";
    public const string EstimatedSessionMinutes = "estimatedSessionMinutes";
}

/// <summary>Stable JSON property names added to the authorized assistant action-review payload.</summary>
public static class ClinicAssistantActionReviewFields
{
    public const string AppointmentReview = "appointmentReview";
}
