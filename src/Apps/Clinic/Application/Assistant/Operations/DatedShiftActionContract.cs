using System.Globalization;
using System.Text.Json;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Appointments.Domain.Rules;
using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Application.Assistant.Operations;

public static class DatedShiftActionContract
{
    public const string ActionType = "change_shift_occurrence";
    public const string PrepareTool = "prepare_shift_occurrence_change";
    public const string Workflow = "appointments.shift-occurrence";
    public const string TargetDenied = "dated_shift_target_denied";
    public const string ShiftChanged = "dated_shift_changed";

    public static string? DescribeFailedPreparation(AssistantContext context, AgentToolExecution execution)
    {
        if (execution.ToolName != PrepareTool || execution.IsError) return null;

        using JsonDocument output = JsonDocument.Parse(execution.Output);
        JsonElement result = output.RootElement;
        if (result.ValueKind != JsonValueKind.Object ||
            !result.TryGetProperty(JsonNamingPolicy.CamelCase.ConvertName(nameof(AgentSchedulingResult.Status)), out JsonElement status) ||
            status.ValueKind != JsonValueKind.String ||
            !Enum.TryParse(status.GetString(), out AgentSchedulingStatus resultStatus))
            return null;

        bool persian = CultureInfo.GetCultureInfo(context.Locale).TwoLetterISOLanguageName == "fa";
        if (resultStatus is AgentSchedulingStatus.Forbidden or AgentSchedulingStatus.NotFound)
            return persian ? "به این نوبت شیفت دسترسی ندارید. فهرست شیفت‌ها را دوباره بگیرید."
                : "This shift occurrence is unavailable to you. List the shifts again.";
        if (resultStatus is AgentSchedulingStatus.ValidationFailure)
            return persian ? "تاریخ یا ساعت درخواستی برای این تغییر معتبر نیست. تاریخ و ساعت موردنظر را مشخص کنید."
                : "The proposed date or hours do not fit this change. Specify the date and hours you want.";
        if (resultStatus is AgentSchedulingStatus.Conflict)
        {
            bool affectsBookings = result.TryGetProperty(JsonNamingPolicy.CamelCase.ConvertName(nameof(AgentSchedulingResult.Message)), out JsonElement reason) &&
                reason.ValueKind == JsonValueKind.String &&
                reason.GetString() == nameof(ShiftOccurrenceChangeFailure.BookingConflict);
            return affectsBookings
                ? persian ? "این تغییر با رزروهای فعلی تداخل دارد. زمان دیگری پیشنهاد دهید."
                    : "This change would interfere with existing bookings. Suggest a different time."
                : persian ? "این تاریخ یا ساعت در دسترس نیست. شیفت را دوباره بررسی کنید."
                    : "This date or time is unavailable. Check the shift again.";
        }
        return null;
    }
}
