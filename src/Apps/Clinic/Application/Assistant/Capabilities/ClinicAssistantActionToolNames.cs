namespace Vitarish.Clinic.Application.Assistant.Capabilities;

/// <summary>Names of Clinic assistant action tools shared by app composition and its provider-neutral domain model.</summary>
public static class ClinicAssistantActionToolNames
{
    public const string PrepareBookAppointment = "prepare_book_appointment";
    public const string PrepareRescheduleAppointment = "prepare_reschedule_appointment";
    public const string PrepareRejectAppointment = "prepare_reject_appointment";
    public const string PrepareCreateShift = "prepare_create_shift";
    public const string PrepareEditShift = "prepare_edit_shift";
    public const string PrepareCloseShift = "prepare_close_shift";
    public const string PrepareCancelShift = "prepare_cancel_shift";
    public const string PrepareArchiveShift = "prepare_archive_shift";
    public const string PrepareOperationsSurgery = "prepare_operations_surgery";
    public const string PrepareOperationsSurgeryUpdate = "prepare_operations_surgery_update";
}
