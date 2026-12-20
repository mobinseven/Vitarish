using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vitarish.Clinic.Application.Assistant.Operations;

public static class AppointmentAdministrationPayload
{
    public const string AppointmentAdministrationToolName = "appointment_manage";
    public const string AppointmentAdministrationWorkflowKey = "appointment-management";
    public const string CreateReservationOperation = "create_reservation";
    public const string CancelReservationOperation = "cancel_reservation";
    public const string MoveReservationOperation = "move_reservation";

    public const string OperationProperty = "operation";
    public const string PayloadProperty = "payload";
    public const string IdProperty = "id";
    public static readonly string TargetShiftIdProperty = JsonNamingPolicy.CamelCase.ConvertName(nameof(OperationsRescheduleReview.TargetShiftId));
    public static readonly string TargetDateProperty = JsonNamingPolicy.CamelCase.ConvertName(nameof(OperationsRescheduleReview.TargetDate));

    public static JsonSerializerOptions PayloadJsonOptions { get; } = CreatePayloadJsonOptions();

    private static JsonSerializerOptions CreatePayloadJsonOptions()
    {
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    public static bool TryReadCancellationTarget(string reviewPayload, out Guid? reservationId)
    {
        reservationId = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(reviewPayload);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty(OperationProperty, out JsonElement operation) ||
                operation.ValueKind != JsonValueKind.String ||
                !string.Equals(operation.GetString(), CancelReservationOperation, StringComparison.Ordinal))
                return false;

            if (root.TryGetProperty(PayloadProperty, out JsonElement payload) &&
                payload.ValueKind == JsonValueKind.Object &&
                payload.TryGetProperty(IdProperty, out JsonElement id) &&
                id.ValueKind == JsonValueKind.String &&
                id.TryGetGuid(out Guid parsed) &&
                parsed != Guid.Empty)
                reservationId = parsed;

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
