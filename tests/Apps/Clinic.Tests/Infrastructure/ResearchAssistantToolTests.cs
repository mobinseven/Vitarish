using System.Text.Json;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Research;
using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Tests.Infrastructure;

public sealed class ResearchAssistantToolTests
{
    [Fact]
    public void WithheldResponseHasNoReportOrReason()
    {
        string json = JsonSerializer.Serialize(new ResearchToolReadResult(null),
            ResearchToolJsonContext.Default.ResearchToolReadResult);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(2, document.RootElement.EnumerateObject().Count());
        Assert.Equal("Withheld", document.RootElement.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("report").ValueKind);
    }

    [Fact]
    public async Task DiscoveryRejectsArgumentsBeforeCallingTheQuery()
    {
        var tool = new ListResearchReportsTool(null!);
        using var schema = JsonDocument.Parse(tool.Definition.ParametersJsonSchema);
        Assert.False(schema.RootElement.GetProperty("additionalProperties").GetBoolean());

        await Assert.ThrowsAsync<ArgumentException>(() => tool.ExecuteAsync(
            new("call", tool.Definition.Name, """{"tenantId":"another-practice"}"""),
            new("execution", new Dictionary<string, string>())));
    }

    [Theory]
    [InlineData("""{"definitionId":"bcc118c2-4372-488f-a91b-2772e4c2d2bd","periodStart":"2026-01-01","periodEndExclusive":"2026-04-01","tenantId":"another-practice"}""")]
    [InlineData("""{"definitionId":"bcc118c2-4372-488f-a91b-2772e4c2d2bd","periodStart":"2026-04-01","periodEndExclusive":"2026-01-01"}""")]
    [InlineData("""{"definitionId":"bcc118c2-4372-488f-a91b-2772e4c2d2bd","periodStart":"2026-01-01","patientId":"extra"}""")]
    public async Task ReadRejectsInvalidSelectorsBeforeCallingTheQuery(string arguments)
    {
        var tool = new ReadResearchReportTool(null!);
        using var schema = JsonDocument.Parse(tool.Definition.ParametersJsonSchema);
        Assert.Equal(3, schema.RootElement.GetProperty("required").GetArrayLength());
        Assert.False(schema.RootElement.GetProperty("additionalProperties").GetBoolean());

        await Assert.ThrowsAsync<ArgumentException>(() => tool.ExecuteAsync(
            new("call", tool.Definition.Name, arguments), new("execution", new Dictionary<string, string>())));
    }
}
