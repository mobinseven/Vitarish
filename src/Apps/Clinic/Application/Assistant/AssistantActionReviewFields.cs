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
    public const string Appointment = "appointment";
    public const string AppointmentShiftId = "shiftId";
    public const string AppointmentReview = "appointmentReview";
    public const string PreviousAppointmentReview = "previousAppointmentReview";
    public const string MoveTargetFingerprint = "moveTargetFingerprint";
    public const string BookingIdentityFingerprint = "bookingIdentityFingerprint";
    public const string CancellationTargetFingerprint = "cancellationTargetFingerprint";
    public const string Patient = "patient";
    public const string DisplayName = "displayName";
    public const string MaskedIdentification = "maskedIdentification";
    public const string MaskedPhone = "maskedPhone";
}
