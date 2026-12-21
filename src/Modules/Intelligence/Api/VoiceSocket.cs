using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Intelligence.Domain.Options;
using static Vitarish.Intelligence.Contracts.VoiceProtocol;

namespace Vitarish.Intelligence.Api;

internal static class VoiceSocket
{
    private static readonly ConcurrentDictionary<VoiceIdentity, byte> Active = new();
    private const int MaxFrame = 65536;

    internal static async Task ConnectAsync(HttpContext http, [FromServices] IOptionsMonitor<AgentRuntimeOptions> settings,
        [FromServices] IEnumerable<IVoiceConversation> providers, [FromServices] ILoggerFactory logs, CancellationToken ct)
    {
        AgentRuntimeOptions options = settings.CurrentValue;
        IVoiceConversation? clinic = providers.SingleOrDefault();
        string origin = http.Request.Headers.Origin.ToString();
        IList<string> requested = http.WebSockets.WebSocketRequestedProtocols;
        bool isolated = requested.Contains(BrowserVersion);
        if (!options.Voice.Enabled || clinic is null ||
            !options.Voice.AllowsOrigin(origin, http.Request.Host.Value) ||
            !http.WebSockets.IsWebSocketRequest || (!isolated && !requested.Contains(Contracts.VoiceProtocol.Version)) ||
            string.IsNullOrWhiteSpace(options.SharedSecret))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        using WebSocket browser = await http.WebSockets.AcceptWebSocketAsync(isolated ? BrowserVersion : Contracts.VoiceProtocol.Version);
        using var admission = CancellationTokenSource.CreateLinkedTokenSource(ct);
        admission.CancelAfter(TimeSpan.FromSeconds(5));
        Guid? patient;
        string? conversation;
        byte[] data = new byte[512];
        try
        {
            int length = await ReceiveAsync(browser, data, admission.Token);
            if (length <= 0) return;
            using JsonDocument start = JsonDocument.Parse(data.AsMemory(0, length));
            JsonElement root = start.RootElement;
            if (root.GetProperty("type").GetString() != Start) return;
            patient = root.TryGetProperty("patient", out JsonElement id) ? id.GetGuid() : null;
            conversation = root.TryGetProperty("conversation", out JsonElement value) ? value.GetString() : null;
            if (patient == Guid.Empty || conversation is not null && !Guid.TryParse(conversation, out _)) return;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or
            KeyNotFoundException or OperationCanceledException or WebSocketException or InvalidDataException)
        {
            if (browser.State == WebSocketState.Open && !ct.IsCancellationRequested)
                await browser.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, null, ct);
            return;
        }
        finally { Array.Clear(data); }
        VoiceIdentity identity;
        try { identity = await clinic.AuthorizeAsync(patient, conversation, ct); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or KeyNotFoundException)
        {
            await browser.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, null, ct);
            return;
        }
        if (!options.Voice.Allows(identity.Practice, identity.User))
        {
            await browser.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, null, ct);
            return;
        }
        if (!Active.TryAdd(identity, 0))
        {
            await browser.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, null, ct);
            return;
        }
        ILogger logger = logs.CreateLogger(typeof(VoiceSocket));
        try
        {
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lifetime.CancelAfter(TimeSpan.FromMinutes(10));
            using var subscription = settings.OnChange(_ => lifetime.Cancel());
            using ClientWebSocket runtime = new();
            UriBuilder url = new(options.BaseUrl) { Port = options.Voice.Port };
            url.Scheme = url.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";
            runtime.Options.SetRequestHeader("Authorization", $"Bearer {options.SharedSecret}");
            runtime.Options.AddSubProtocol(Contracts.VoiceProtocol.Version);
            using var connect = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            connect.CancelAfter(TimeSpan.FromSeconds(12));
            await runtime.ConnectAsync(url.Uri, connect.Token);
            logger.LogInformation("Voice session opened");
            await RelayAsync(browser, runtime, clinic, identity, patient, conversation, options.Voice, logger, lifetime.Token, isolated);
        }
        catch (UnauthorizedAccessException)
        {
            if (browser.State == WebSocketState.Open)
                await browser.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, null, ct);
        }
        catch (OperationCanceledException) { logger.LogInformation("Voice session cancelled"); }
        catch (Exception ex)
        {
            logger.LogWarning("Voice session ended with {FailureCategory}", ex.GetType().Name);
            if (!http.Response.HasStarted) http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        finally
        {
            Active.TryRemove(identity, out _);
            logger.LogInformation("Voice session closed");
        }
    }

    internal static async Task RelayAsync(WebSocket browser, WebSocket runtime, IVoiceConversation clinic,
        VoiceIdentity identity, Guid? patient, string? conversation, VoicePilotOptions options, ILogger logger, CancellationToken ct, bool isolated = false)
    {
        byte[] input = new byte[MaxFrame], output = new byte[MaxFrame];
        using var session = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken token = session.Token;
        Task<int> fromUser = ReceiveAsync(browser, input, token);
        Task<int> fromAgent = ReceiveAsync(runtime, output, token);
        Queue<VoiceConfirmation> reviews = new();
        VoiceConfirmation? pending = null;

        async Task BeginReviewAsync()
        {
            pending = reviews.Dequeue();
            await SendAsync(browser, new
            {
                type = Challenge,
                pending.Proposal.Summary,
                pending.Proposal.Review,
                pending.Phrase,
                fa = pending.Persian
            }, token);
        }

        bool muted = false;
        bool supportsFreshApproval = false;
        int turns = 0;
        long bytes = 0;
        DateTimeOffset started = DateTimeOffset.UtcNow;
        DateTimeOffset lastActivity = started;
        int controls = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (DateTimeOffset.UtcNow - lastActivity > TimeSpan.FromMinutes(2)) return;
                bool user = await Task.WhenAny(fromUser, fromAgent).WaitAsync(TimeSpan.FromSeconds(60), token) == fromUser;
                int count = await (user ? fromUser : fromAgent);
                if (count == 0) return;
                byte[] buffer = user ? input : output;
                WebSocket destination = user ? runtime : browser;
                if (count < 0)
                {
                    if (user)
                    {
                        bytes += -count;
                        // 24 kHz mono PCM16 plus a bounded allowance for network jitter.
                        if (bytes > 96000 + (DateTimeOffset.UtcNow - started).TotalSeconds * 52000 ||
                            -count > 8192 || count % 2 != 0) return;
                    }
                    if (!muted) await destination.SendAsync(buffer.AsMemory(0, -count), WebSocketMessageType.Binary, true, token);
                }
                else
                {
                    using JsonDocument frame = JsonDocument.Parse(buffer.AsMemory(0, count));
                    JsonElement root = frame.RootElement;
                    string? type = root.GetProperty("type").GetString();
                    if (user)
                    {
                        if (++controls > 240) return;
                        if (type == Played && pending is not null)
                        {
                            if (!pending.FinishReadback(DateTimeOffset.UtcNow)) return;
                            await SendAsync(runtime, new { type = Played }, token);
                        }
                        else if (type is Mute or Resume)
                        {
                            muted = type == Mute;
                            reviews.Clear();
                            pending = null;
                            await SendAsync(runtime, new { type }, token);
                        }
                        else return;
                    }
                    else if (type == Ask)
                    {
                        lastActivity = DateTimeOffset.UtcNow;
                        if (++turns > 40 || muted || await clinic.AuthorizeAsync(patient, null, token) != identity) return;
                        pending = null;
                        string message = root.GetProperty("message").GetString() ?? string.Empty;
                        if (message.Length is 0 or > 4000) return;
                        VoiceReply reply = await clinic.AskAsync(patient, conversation, message, token);
                        conversation = reply.ConversationId;
                        logger.LogInformation("Voice clinic turn completed");
                        if (isolated)
                            await SendAsync(browser, new { type = Turn, reply.ConversationId, reply.Actions, reply.RequiresChat }, token);
                        else
                            // The old reader still gets the metadata it needs to refresh confirmed records.
                            await SendAsync(browser, new
                            {
                                type = Result,
                                message = string.Empty,
                                display = new { reply.ConversationId, reply.Actions, messages = Array.Empty<object>() }
                            }, token);
                        reviews.Clear();
                        if (options.SpokenConfirmation && supportsFreshApproval && reply.Proposals.Count > 0)
                        {
                            foreach (VoiceProposal proposal in reply.Proposals)
                            {
                                if (proposal.Review.Length is > 0 and <= MaximumReviewCharacters)
                                    reviews.Enqueue(new VoiceConfirmation(proposal, message));
                            }
                            if (reviews.Count > 0) await BeginReviewAsync();
                        }
                        await SendAsync(runtime, new { type = Reply, answer = reply.Answer, review = pending is not null }, token);
                    }
                    else if (type == Transcript && pending is not null)
                    {
                        // The runtime only marks the first item that begins after the provider clears its earlier audio.
                        if (root.TryGetProperty(FreshApprovalProperty, out JsonElement fresh) && fresh.ValueKind == JsonValueKind.True)
                        {
                            VoiceConfirmation challenge = pending;
                            pending = null;
                            string spoken = root.GetProperty("text").GetString() ?? string.Empty;
                            bool accepted = challenge.Accepts(spoken, DateTimeOffset.UtcNow) &&
                                await clinic.AuthorizeAsync(patient, null, token) == identity &&
                                await clinic.ConfirmAsync(patient, conversation!, challenge.Proposal, token);
                            logger.LogInformation("Spoken confirmation completed: {Accepted}", accepted);
                            await SendAsync(browser, new { type = Outcome, accepted, actionId = challenge.Proposal.Id }, token);
                            if (accepted && reviews.Count > 0) await BeginReviewAsync();
                            else
                            {
                                reviews.Clear();
                                await SendAsync(runtime, new { type = Outcome, accepted }, token);
                            }
                        }
                    }
                    else if (type == Selection && pending is null && patient is null && !muted)
                    {
                        int position = root.GetProperty("position").GetInt32();
                        if (position < 1) return;
                        await SendAsync(browser, new { type = Selection, position }, token);
                    }
                    else if (type is Ready or Caption or Transcript or Interrupted or Thinking or Listening)
                    {
                        if (type == Ready)
                            supportsFreshApproval = root.TryGetProperty(FreshApprovalProperty, out JsonElement support) &&
                                support.ValueKind == JsonValueKind.True;
                        if (type == Transcript) lastActivity = DateTimeOffset.UtcNow;
                        if (type == Interrupted)
                        {
                            pending = null;
                            reviews.Clear();
                        }
                        await browser.SendAsync(output.AsMemory(0, count), WebSocketMessageType.Text, true, token);
                    }
                    else return;
                }
                Array.Clear(buffer, 0, Math.Abs(count));
                if (user) fromUser = ReceiveAsync(browser, input, token);
                else fromAgent = ReceiveAsync(runtime, output, token);
            }
        }
        finally
        {
            await session.CancelAsync();
            // The final receives must release their buffers before we erase them.
            await ((Task)Task.WhenAll(fromUser, fromAgent)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Array.Clear(input);
            Array.Clear(output);
        }
    }

    private static async Task SendAsync(WebSocket socket, object frame, CancellationToken token)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(frame, JsonSerializerOptions.Web);
        try { await socket.SendAsync(data.AsMemory(), WebSocketMessageType.Text, true, token); }
        finally { Array.Clear(data); }
    }

    private static async Task<int> ReceiveAsync(WebSocket socket, byte[] buffer, CancellationToken token)
    {
        int count = 0;
        while (count < buffer.Length)
        {
            ValueWebSocketReceiveResult result = await socket.ReceiveAsync(buffer.AsMemory(count), token);
            if (result.MessageType == WebSocketMessageType.Close) return 0;
            count += result.Count;
            if (result.EndOfMessage) return result.MessageType == WebSocketMessageType.Binary ? -count : count;
        }
        throw new InvalidDataException();
    }
}
