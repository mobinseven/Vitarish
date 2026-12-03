using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vitarish.Clinic.Application.Events;

public static class ClinicalEventPayload
{
    public const int MaximumBytes = 64 * 1024;

    public static string Serialize(ClinicalEventContent content) =>
        JsonSerializer.Serialize(content, ClinicalEventPayloadJsonContext.Default.ClinicalEventContent);

    public static ClinicalEventContent? Deserialize(string payload) =>
        JsonSerializer.Deserialize(payload, ClinicalEventPayloadJsonContext.Default.ClinicalEventContent);
}

[JsonSerializable(typeof(ClinicalEventContent))]
internal sealed partial class ClinicalEventPayloadJsonContext : JsonSerializerContext;
