namespace Vitarish.Clinic.Application.Assistant.Operations;

public static class DatedShiftActionContract
{
    public const string ActionType = "change_shift_occurrence";
    public const string PrepareTool = "prepare_shift_occurrence_change";
    public const string Workflow = "appointments.shift-occurrence";
    public const string TargetDenied = "dated_shift_target_denied";
    public const string ShiftChanged = "dated_shift_changed";
}
