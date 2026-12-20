using Vitarish.Clinic.Application.Assistant.Presentation;

namespace Vitarish.Clinic.Application.Assistant.Operations;

public sealed record OperationsActionReview(
    string ActionType,
    Guid ActionId,
    OperationsPatientReview? Patient,
    OperationsAppointmentReview? Appointment,
    OperationsRescheduleReview? Reschedule,
    OperationsShiftReview? Shift,
    Guid? EntityId,
    string? ExpectedAppointmentStatus,
    string? ExpectedShiftStatus,
    DateTimeOffset ExpiresAt,
    AppointmentReviewDetails? AppointmentReview = null)
{
    public const string ExpiredAction = "expired_action";
    public const string SchedulingCommitFailed = "scheduling_commit_failed";
    public const string CandidateBookingUnavailable = "candidate_booking_unavailable";
    public const string CancellationTargetUnavailable = "cancellation_target_unavailable";
    public const string MoveTargetUnavailable = "move_target_unavailable";
    public const string BookAppointmentActionType = "book_appointment";
    public const string RescheduleAppointmentActionType = "reschedule_appointment";
    public const string CancelAppointmentActionType = "cancel_appointment";
    public const string RejectAppointmentActionType = "reject_appointment";
    public const string CreateShiftActionType = "create_shift";
    public const string EditShiftActionType = "edit_shift";
    public const string CloseShiftActionType = "close_shift";
    public const string CancelShiftActionType = "cancel_shift";
    public const string ArchiveShiftActionType = "archive_shift";
    public const string AppointmentOperationsWorkflowKey = "appointments.operations";
    public const string PrepareCancelAppointmentToolName = "prepare_cancel_appointment";
}

public sealed record OperationsPatientReview(string DisplayName, string MaskedIdentification, string MaskedPhone);

public sealed record OperationsAppointmentReview(
    Guid ShiftId,
    DateOnly Date,
    TimeSpan? EstimatedSessionLength);

public sealed record OperationsRescheduleReview(
    Guid ReservationId,
    Guid TargetShiftId,
    DateOnly TargetDate);

public sealed record OperationsShiftReview(
    Guid Id,
    string Visibility,
    string DayOfWeek,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string TimeZone,
    int TotalSeats,
    Guid? ServiceProviderId,
    Guid? ServiceId,
    int? BookingOpensBefore,
    int? BookingCloseBefore);
