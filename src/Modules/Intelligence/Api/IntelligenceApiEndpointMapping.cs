using System.Diagnostics;
using System.Net.Mime;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Mvc;
using Vitarish.Intelligence.Application.Abstractions;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Intelligence.Application.GuidedSurfaces;
using Vitarish.Intelligence.Contracts;
using Vitarish.Modules.Base.Core.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using D = Vitarish.Intelligence.Domain.Models;

namespace Vitarish.Intelligence.Api;

public static class IntelligenceApiEndpointMapping
{
    internal const string WebSocketContentType = "application/websocket";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapIntelligenceApi(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapProtectedModuleGroup(IntelligenceApiRoutes.Base);
        _ = group.MapModulePost(IntelligenceApiRoutes.Responder, RespondAsync, "IntelligenceRespond");
        _ = group.MapModulePost(IntelligenceApiRoutes.ResponderStream, StreamRespondAsync, "IntelligenceStreamRespond", profile: ModuleEndpointProfile.Streaming, contentType: ModuleEndpointOpenApiConventions.JsonStream);
        _ = group.MapModulePost(IntelligenceApiRoutes.Transcription, TranscribeAsync, "IntelligenceTranscribe");
        _ = group.MapModulePost(IntelligenceApiRoutes.TranscriptionStream, StreamTranscribeAsync, "IntelligenceStreamTranscribe", profile: ModuleEndpointProfile.Streaming, contentType: ModuleEndpointOpenApiConventions.JsonStream);
        // Live dictation and the person's own memory serve any signed-in person, including one without
        // a clinic (ADR-0017); dictation's per-session limits, origin check and no-storage rule are
        // unchanged, and memory is only ever the session user's own. Every other Intelligence endpoint
        // keeps requiring tenant access.
        RouteGroupBuilder personal = endpoints.MapProtectedModuleGroup(IntelligenceApiRoutes.Base, requireTenantAccess: false);
        _ = personal.MapRealtimeTranscription();
        _ = group.MapModuleGet(IntelligenceApiRoutes.Voice, VoiceSocket.ConnectAsync, IntelligenceApiOperations.Voice,
                profile: ModuleEndpointProfile.Streaming, contentType: WebSocketContentType)
            .ExcludeFromOpenApiWithJustification("Authenticated duplex audio and control frames use a versioned WebSocket subprotocol.");
        _ = personal.MapUserMemory();
        _ = group.MapModulePost(IntelligenceApiRoutes.Rewrite, RewriteAsync, "IntelligenceRewrite", typeof(RewriteResult));
        _ = group.MapModulePost(IntelligenceApiRoutes.RewriteStream, StreamRewriteAsync, "IntelligenceStreamRewrite", profile: ModuleEndpointProfile.Streaming, contentType: ModuleEndpointOpenApiConventions.JsonStream);
        _ = group.MapModulePost(IntelligenceApiRoutes.AgentConversation, RunAgentConversationAsync, "IntelligenceRunAgentConversation", typeof(RunAgentConversationResponse))
            .ProducesAgentConversationErrors();
        _ = group.MapModulePost(IntelligenceApiRoutes.AgentConversationStream, StreamAgentConversationAsync, IntelligenceApiOperations.StreamAgentConversation, typeof(IntelligenceStreamChunk<AgentTurnPayload>), profile: ModuleEndpointProfile.Streaming, contentType: ModuleEndpointOpenApiConventions.JsonStream)
            .ProducesAgentConversationErrors();
        _ = group.MapModuleGet(IntelligenceApiRoutes.AgentConversationCapabilities, GetAgentConversationCapabilities, IntelligenceApiOperations.GetAgentConversationCapabilities, typeof(AgentConversationCapabilitiesResponse));
        RouteGroupBuilder internalGroup = endpoints.MapInternalServiceModuleGroup(IntelligenceApiRoutes.Base);
        _ = internalGroup.MapModulePost(IntelligenceApiRoutes.InternalAgentToolExecution, ExecuteAgentToolAsync, "IntelligenceExecuteInternalAgentTool", typeof(InternalAgentToolExecutionResponse), profile: ModuleEndpointProfile.AnonymousJson, anonymousJustification: "Internal agent runtime callback protected by a signed, short-lived execution credential.")
            .ExcludeFromOpenApiWithJustification("Internal agent runtime callback; not a public module API.");
        return endpoints;
    }

    private static async Task<IResult> ExecuteAgentToolAsync(
        InternalAgentToolExecutionRequest request,
        HttpRequest httpRequest,
        [FromServices] IAgentRuntimeCredentialService credentials,
        [FromServices] IAgentRuntimeReplayGuard replayGuard,
        [FromServices] Lazy<IAgentRuntimeToolEndpointRegistry> endpoints,
        [FromServices] PresentableResultPublisher presentation,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        ILogger logger = loggerFactory.CreateLogger("Vitarish.Intelligence.AgentRuntimeCallback");
        if (request is null || request.ExecutionEnvelope is null || string.IsNullOrWhiteSpace(request.ArgumentsJson))
        {
            IntelligenceAgentRuntimeTelemetry.CallbackRejected(logger, "invalid_request", request?.ExecutionEnvelope?.ExecutionId ?? "", request?.ExecutionEnvelope?.AgentKey ?? "");
            return Results.BadRequest();
        }
        AgentRuntimeExecutionEnvelope envelope = ToApplicationEnvelope(request.ExecutionEnvelope);
        string? credential = httpRequest.Headers[InternalServiceEndpointConventions.CredentialHeaderName].FirstOrDefault();
        if (!credentials.ValidateCallback(credential ?? string.Empty, envelope))
        {
            IntelligenceAgentRuntimeTelemetry.CallbackRejected(logger, "credential_or_envelope", envelope.ExecutionId, envelope.AgentKey);
            return Results.Unauthorized();
        }
        if (!await replayGuard.TryClaimAsync(envelope, ct))
        {
            IntelligenceAgentRuntimeTelemetry.CallbackRejected(logger, "replay_or_expired", envelope.ExecutionId, envelope.AgentKey);
            return Results.Conflict();
        }
        IAgentRuntimeToolEndpoint? endpoint = endpoints.Value.Resolve(envelope.AgentKey);
        if (endpoint is null) return Results.NotFound();
        long handlingStartedAt = Stopwatch.GetTimestamp();
        string handlingOutcome = AgentTurnOutcomes.Faulted;
        try
        {
            AgentExecutionContext context = envelope.ToExecutionContext();
            if (request.SurfaceValidated)
                context = context with { Metadata = new Dictionary<string, string>(context.Metadata!, StringComparer.Ordinal) { [PresentSurfaceTool.ValidatedMetadataKey] = "true" } };
            AgentToolResult result = await endpoint.ExecuteAsync(
                new(new AgentToolCall(envelope.ToolCallId, envelope.ToolName, request.ArgumentsJson), context, envelope), ct);
            result = await presentation.PublishAsync(envelope, result, ct);
            handlingOutcome = result.IsError ? IntelligenceAgentRuntimeTelemetry.ToolErrorOutcome : AgentTurnOutcomes.Succeeded;
            return Results.Ok(new InternalAgentToolExecutionResponse(result.CallId, result.Output, result.IsError));
        }
        catch (KeyNotFoundException) { handlingOutcome = IntelligenceAgentRuntimeTelemetry.NotFoundOutcome; return Results.NotFound(); }
        catch (UnauthorizedAccessException) { handlingOutcome = IntelligenceAgentRuntimeTelemetry.ForbiddenOutcome; return Results.Forbid(); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { handlingOutcome = AgentTurnOutcomes.Cancelled; throw; }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException or InvalidOperationException)
        {
            handlingOutcome = IntelligenceAgentRuntimeTelemetry.RejectedOutcome;
            IntelligenceAgentRuntimeTelemetry.ToolExecutionFailed(logger, envelope.ToolName, exception.GetType().Name, envelope.ExecutionId, envelope.AgentKey);
            return Results.BadRequest();
        }
        finally
        {
            IntelligenceAgentRuntimeTelemetry.ToolExecutionHandled(logger, envelope.ToolName, envelope.ToolCallId, handlingOutcome, (long)Stopwatch.GetElapsedTime(handlingStartedAt).TotalMilliseconds, envelope.ExecutionId, envelope.AgentKey);
        }
    }

    /// <summary>
    /// Publishes the real pre-acceptance error body of the conversation routes. They answer with an
    /// <see cref="IntelligenceError"/> JSON body, not Problem Details, and the module convention's Problem Details
    /// entries for the same statuses are replaced so the generated contract matches the wire.
    /// </summary>
    private static RouteHandlerBuilder ProducesAgentConversationErrors(this RouteHandlerBuilder builder) =>
        builder
            .WithMetadataRemoved(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .Produces<IntelligenceError>(StatusCodes.Status400BadRequest, MediaTypeNames.Application.Json)
            .Produces<IntelligenceError>(StatusCodes.Status404NotFound, MediaTypeNames.Application.Json)
            .Produces<IntelligenceError>(StatusCodes.Status409Conflict, MediaTypeNames.Application.Json)
            .Produces<IntelligenceError>(StatusCodes.Status502BadGateway, MediaTypeNames.Application.Json);

    private static RouteHandlerBuilder WithMetadataRemoved(this RouteHandlerBuilder builder, params int[] statusCodes)
    {
        builder.Add(endpoint =>
        {
            for (int index = endpoint.Metadata.Count - 1; index >= 0; index--)
                if (endpoint.Metadata[index] is IProducesResponseTypeMetadata produced && statusCodes.Contains(produced.StatusCode))
                    endpoint.Metadata.RemoveAt(index);
        });
        return builder;
    }

    internal static IResult? RejectInvalidConversationRequest(RunAgentConversationRequest request) =>
        request is null || string.IsNullOrWhiteSpace(request.AgentKey) ||
        string.IsNullOrWhiteSpace(request.SubjectKind) || string.IsNullOrWhiteSpace(request.SubjectId) ||
        string.IsNullOrWhiteSpace(request.Message) || request.SelectedRecordId == Guid.Empty ||
        request.SelectedRecordDate == default(DateOnly) ||
        (request.SelectedRecordDate.HasValue && !request.SelectedRecordId.HasValue)
            ? Results.BadRequest(new IntelligenceError(IntelligenceErrorCode.ValidationFailure, "Agent, subject, and message are required. A selected record ID must be nonempty. A selected record date requires an ID."))
            : null;

    private static Task<IResult> StreamAgentConversationAsync(
        RunAgentConversationRequest request,
        [FromServices] IAgentConversationEndpointRegistry endpoints,
        [FromServices] ILoggerFactory loggerFactory,
        [FromServices] TimeProvider time,
        HttpContext context,
        CancellationToken ct) =>
        AgentConversationStreamEndpoint.StreamAsync(
            request,
            endpoints,
            loggerFactory.CreateLogger("Vitarish.Intelligence.AgentConversation"),
            time,
            context,
            AgentConversationStreamEndpoint.FrameWriteTimeout,
            AgentConversationStreamEndpoint.TerminalFrameWriteTimeout,
            ct);

    private static IResult GetAgentConversationCapabilities([FromServices] IAgentConversationEndpointRegistry endpoints) =>
        Results.Ok(new AgentConversationCapabilitiesResponse(endpoints.Routes
            .Select(route => new AgentConversationCapability(route.AgentKey, route.SubjectKind, route.StreamingEnabled))
            .ToArray()));

    private static async Task<IResult> RunAgentConversationAsync(
        RunAgentConversationRequest request,
        [FromServices] IAgentConversationEndpointRegistry endpoints,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        if (RejectInvalidConversationRequest(request) is { } rejected)
            return rejected;

        IAgentConversationEndpoint? endpoint = endpoints.Resolve(request.AgentKey, request.SubjectKind);
        if (endpoint is null)
            return Results.NotFound(new IntelligenceError(IntelligenceErrorCode.NotFound, "The agent conversation route was not found."));

        long acceptedAt = Stopwatch.GetTimestamp();
        string outcome = AgentTurnOutcomes.Faulted;
        try
        {
            AgentConversationEndpointResult result = await endpoint.RunAsync(
                new(request.AgentKey, request.SubjectKind, request.SubjectId, request.Message, request.ConversationId, SelectedRecordId: request.SelectedRecordId, SelectedRecordDate: request.SelectedRecordDate), ct);
            outcome = result.Outcome.ToString();
            return IntelligenceAgentConversationResultMapper.ToHttpResult(result, IntelligenceAgentConversationResultMapper.IsResume(request));
        }
        catch (OperationCanceledException)
        {
            outcome = AgentTurnOutcomes.Cancelled;
            throw;
        }
        finally
        {
            IntelligenceAgentRuntimeTelemetry.ConversationRequestCompleted(
                loggerFactory.CreateLogger("Vitarish.Intelligence.AgentConversation"),
                outcome,
                (long)Stopwatch.GetElapsedTime(acceptedAt).TotalMilliseconds);
        }
    }

    private static async Task<IResult> RespondAsync(ResponderRequest request, IResponder responder, CancellationToken ct)
    {
        IReadOnlyList<D.ResponderOutput> outputs = await responder.GenerateAsync(request.Inputs.Select(ToDomain).ToArray(), ToDomain(request.Options), ct).ConfigureAwait(false);
        return Results.Ok(new ResponderResult(outputs.Select(ToContract).ToArray(), request.Context));
    }

    private static async Task StreamRespondAsync(ResponderRequest request, IResponder responder, HttpContext context, CancellationToken ct)
    {
        context.Response.ContentType = ModuleEndpointOpenApiConventions.JsonStream;
        string operationId = request.Context?.OperationId ?? Guid.NewGuid().ToString("N");
        long seq = 0;
        try
        {
            await Write(context, new IntelligenceStreamChunk<ResponderProgress>(StreamChunkKind.Started, Meta(operationId, seq++, IntelligenceProgressStage.Responding, request.Context), new ResponderProgress(IntelligenceProgressStage.Responding)), ct);
            await foreach (D.ResponderOutput output in responder.StreamAsync(request.Inputs.Select(ToDomain).ToArray(), ToDomain(request.Options), ct).WithCancellation(ct).ConfigureAwait(false))
            {
                await Write(context, new IntelligenceStreamChunk<ResponderProgress>(StreamChunkKind.Delta, Meta(operationId, seq++, IntelligenceProgressStage.Responding, request.Context), new ResponderProgress(IntelligenceProgressStage.Responding, ToContract(output))), ct);
            }

            await Write(context, new IntelligenceStreamChunk<ResponderProgress>(StreamChunkKind.Completed, Meta(operationId, seq, IntelligenceProgressStage.Completed, request.Context), new ResponderProgress(IntelligenceProgressStage.Completed)), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await TryWriteFailed(context, new IntelligenceStreamChunk<ResponderProgress>(StreamChunkKind.Failed, Meta(operationId, seq, IntelligenceProgressStage.Failed, request.Context), new ResponderProgress(IntelligenceProgressStage.Failed), new IntelligenceError(IntelligenceErrorCode.UnexpectedFailure, ex.Message)), ct).ConfigureAwait(false);
        }
    }

    private static Task<IResult> TranscribeAsync(TranscriptionRequest request, CancellationToken ct) => Task.FromResult<IResult>(Results.BadRequest(IntelligenceResult<TranscriptionResult>.Failed(new IntelligenceError(IntelligenceErrorCode.UnsupportedMediaType, "Direct Intelligence transcription upload is not approved; provide Files-owned references to a backend-approved transcription workflow."))));
    private static async Task StreamTranscribeAsync(TranscriptionRequest request, HttpContext context, CancellationToken ct) { context.Response.ContentType = ModuleEndpointOpenApiConventions.JsonStream; await Write(context, new IntelligenceStreamChunk<TranscriptionProgress>(StreamChunkKind.Failed, Meta(request.Context?.OperationId ?? Guid.NewGuid().ToString("N"), 0, IntelligenceProgressStage.Failed, request.Context), new TranscriptionProgress(IntelligenceProgressStage.Failed), new IntelligenceError(IntelligenceErrorCode.UnsupportedMediaType, "Transcription streaming upload is deferred by the accepted ADR.")), ct); }

    private static async Task<IResult> RewriteAsync(RewriteRequest request, IResponder responder, CancellationToken ct)
    {
        D.ResponderInput[] input = [D.ResponderInput.TextInput(request.Prompt)];
        IReadOnlyList<D.ResponderOutput> outputs = await responder.GenerateAsync(input, new D.ResponderOptions { Instructions = request.Options?.Instructions, Model = request.Options?.ModelId }, ct).ConfigureAwait(false);
        return Results.Ok(new RewriteResult(string.Concat(outputs.Where(o => o.Type == D.ResponderOutputType.Text).Select(o => o.Text)), request.Context));
    }

    private static async Task StreamRewriteAsync(RewriteRequest request, IResponder responder, HttpContext context, CancellationToken ct)
    {
        context.Response.ContentType = ModuleEndpointOpenApiConventions.JsonStream;
        string operationId = request.Context?.OperationId ?? Guid.NewGuid().ToString("N");
        long seq = 0;
        try
        {
            await Write(context, new IntelligenceStreamChunk<RewriteProgress>(StreamChunkKind.Started, Meta(operationId, seq++, IntelligenceProgressStage.Rewriting, request.Context), new RewriteProgress(IntelligenceProgressStage.Rewriting)), ct);
            await foreach (D.ResponderOutput output in responder.StreamAsync([D.ResponderInput.TextInput(request.Prompt)], new D.ResponderOptions { Instructions = request.Options?.Instructions, Model = request.Options?.ModelId }, ct).WithCancellation(ct).ConfigureAwait(false))
            {
                await Write(context, new IntelligenceStreamChunk<RewriteProgress>(StreamChunkKind.Delta, Meta(operationId, seq++, IntelligenceProgressStage.Rewriting, request.Context), new RewriteProgress(IntelligenceProgressStage.Rewriting, output.Text)), ct);
            }

            await Write(context, new IntelligenceStreamChunk<RewriteProgress>(StreamChunkKind.Completed, Meta(operationId, seq, IntelligenceProgressStage.Completed, request.Context), new RewriteProgress(IntelligenceProgressStage.Completed)), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await TryWriteFailed(context, new IntelligenceStreamChunk<RewriteProgress>(StreamChunkKind.Failed, Meta(operationId, seq, IntelligenceProgressStage.Failed, request.Context), new RewriteProgress(IntelligenceProgressStage.Failed), new IntelligenceError(IntelligenceErrorCode.UnexpectedFailure, ex.Message)), ct).ConfigureAwait(false);
        }
    }

    private static IntelligenceStreamMetadata Meta(string operationId, long sequence, IntelligenceProgressStage stage, IntelligenceSessionContext? context) => new(operationId, sequence, DateTimeOffset.UtcNow, stage, context);
    private static async Task Write<T>(HttpContext context, IntelligenceStreamChunk<T> chunk, CancellationToken ct) { await context.Response.WriteAsync(JsonSerializer.Serialize(chunk, JsonOptions), ct); await context.Response.WriteAsync("\n", ct); await context.Response.Body.FlushAsync(ct); }
    private static async Task TryWriteFailed<T>(HttpContext context, IntelligenceStreamChunk<T> chunk, CancellationToken ct)
    {
        try
        {
            await Write(context, chunk, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
        {
            // The response stream is no longer writable, so there is no client transport left for the contract failure.
        }
    }
    private static D.ResponderInput ToDomain(ResponderInput input) => input.Type switch { ResponderInputType.Image => D.ResponderInput.ImageInput(input.ImageUrl ?? string.Empty, (D.ResponderInputImageDetail)(int)(input.Detail ?? ResponderInputImageDetail.Auto)), ResponderInputType.File => D.ResponderInput.FileInput(input.File?.FileId ?? string.Empty, input.File?.TemporaryUploadReference ?? string.Empty, input.File?.FileName ?? string.Empty), _ => D.ResponderInput.TextInput(input.Text ?? string.Empty) };
    private static D.ResponderOptions ToDomain(ResponderOptions? options) => new() { Instructions = options?.Instructions, Model = options?.ModelId };
    private static ResponderOutput ToContract(D.ResponderOutput output) => new() { Type = output.Type == D.ResponderOutputType.Text ? ResponderOutputType.Text : ResponderOutputType.Json, Text = output.Text };
    private static AgentRuntimeExecutionEnvelope ToApplicationEnvelope(AgentRuntimeExecutionEnvelopeContract contract) => new(
        contract.Version, contract.ExecutionId, contract.AgentKey, contract.TenantId, contract.PracticeId,
        contract.SubjectKind, contract.SubjectId, contract.AuthenticatedUserId, contract.ConversationId,
        contract.ToolCallId, contract.ToolName, contract.CredentialVersion, contract.ExpiresAt,
        contract.CorrelationId, contract.Role, contract.Locale, contract.TimeZone, contract.Calendar,
        contract.CurrentUtc, contract.CurrentLocal, contract.Permissions, contract.PatientNationalId,
        contract.CallbackSignature, contract.SelectedRecordId, contract.SelectedRecordDate)
    {
        IsVoice = contract.IsVoice
    };
}
