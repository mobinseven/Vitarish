using System.Net.Http.Json;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Intelligence.Contracts;
using Vitarish.Intelligence.Infrastructure.Services.Agents;
using Vitarish.Modules.Base.Core.Endpoints;

namespace Vitarish.E2e.Infrastructure.Events;

internal sealed class E2eResearchToolCallback(HttpClient client, IAgentRuntimeCredentialService credentials, TimeProvider clock)
{
    internal async Task<AgentToolResult> ExecuteAsync(
        AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken)
    {
        var envelope = AgentRuntimeExecutionEnvelope.FromContext(context, clock.GetUtcNow().AddMinutes(5),
            call.Id, call.Name);
        string credential = credentials.Create(envelope);
        string signature = HmacAgentRuntimeCredentialService.SignCallback(credential, envelope);
        var contract = new AgentRuntimeExecutionEnvelopeContract(envelope.Version, envelope.ExecutionId,
            envelope.AgentKey, envelope.TenantId, envelope.PracticeId, envelope.SubjectKind, envelope.SubjectId,
            envelope.AuthenticatedUserId, envelope.ConversationId, envelope.ToolCallId, envelope.ToolName,
            envelope.CredentialVersion, envelope.ExpiresAt, envelope.CorrelationId, envelope.Role, envelope.Locale,
            envelope.TimeZone, envelope.Calendar, envelope.CurrentUtc, envelope.CurrentLocal, envelope.Permissions,
            envelope.PatientNationalId, signature, envelope.SelectedRecordId, envelope.SelectedRecordDate);
        using var request = new HttpRequestMessage(HttpMethod.Post,
            IntelligenceApiRoutes.Base + IntelligenceApiRoutes.InternalAgentToolExecution);
        request.Headers.Add(InternalServiceEndpointConventions.CredentialHeaderName, credential);
        request.Content = JsonContent.Create(new InternalAgentToolExecutionRequest(contract, call.ArgumentsJson));
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<InternalAgentToolExecutionResponse>(cancellationToken);
        if (result is null || result.CallId != call.Id)
        {
            throw new InvalidOperationException("The scripted research callback returned an invalid response.");
        }

        return new AgentToolResult(result.CallId, result.Output, result.IsError);
    }
}
