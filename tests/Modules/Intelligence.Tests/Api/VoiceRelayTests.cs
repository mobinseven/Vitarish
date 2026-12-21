using System.IO.Pipes;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Vitarish.Intelligence.Api;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Intelligence.Contracts;
using Vitarish.Intelligence.Domain.Options;

namespace Intelligence.Tests.Api;

public sealed class VoiceRelayTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Denied_reauthorization_ends_the_relay_before_the_protected_operation(
        bool afterReadback, bool unavailable)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        CancellationToken ct = timeout.Token;
        using Pair browser = await Pair.CreateAsync(ct);
        using Pair runtime = await Pair.CreateAsync(ct);
        Clinic clinic = new();
        Task relay = Start(browser, runtime, clinic, ct);
        await ReadyAsync(browser, runtime, ct);
        string? phrase = afterReadback ? await ReadBackAsync(browser, runtime, ct) : null;

        Exception denial = unavailable ? new TimeoutException() : new UnauthorizedAccessException();
        clinic.AccessFailure = denial;
        if (phrase is null) await AskAsync(runtime, ct);
        else await SendApprovalAsync(runtime, phrase, ct);

        Assert.Same(denial, await Record.ExceptionAsync(() => relay.WaitAsync(ct)));
        Assert.Equal(afterReadback ? 2 : 1, clinic.Authorizations);
        Assert.Equal(afterReadback ? 1 : 0, clinic.Questions);
        Assert.Equal(0, clinic.Commits);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Interrupt_or_mute_discards_a_read_back_proposal(bool interrupt)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        CancellationToken ct = timeout.Token;
        using Pair browser = await Pair.CreateAsync(ct);
        using Pair runtime = await Pair.CreateAsync(ct);
        Clinic clinic = new();
        Task relay = Start(browser, runtime, clinic, ct);
        await ReadyAsync(browser, runtime, ct);
        string phrase = await ReadBackAsync(browser, runtime, ct);

        string control = interrupt ? VoiceProtocol.Interrupted : VoiceProtocol.Mute;
        await (interrupt ? runtime : browser).SendAsync(new { type = control }, ct);
        Assert.Equal(control, (await (interrupt ? browser : runtime).ReadAsync(ct)).GetProperty("type").GetString());
        await SendApprovalAsync(runtime, phrase, ct);
        Assert.Equal(VoiceProtocol.Transcript, (await browser.ReadAsync(ct)).GetProperty("type").GetString());
        await browser.Client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
        await relay.WaitAsync(ct);
        Assert.Equal(1, clinic.Authorizations);
        Assert.Equal(0, clinic.Commits);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_a_runtime_transcript_can_confirm_the_scoped_proposal(bool trusted)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        CancellationToken ct = timeout.Token;
        using Pair browser = await Pair.CreateAsync(ct);
        using Pair runtime = await Pair.CreateAsync(ct);
        Clinic clinic = new();
        Task relay = Start(browser, runtime, clinic, ct);
        await ReadyAsync(browser, runtime, ct);
        string phrase = await ReadBackAsync(browser, runtime, ct);

        await runtime.SendAsync(new { type = VoiceProtocol.Transcript, text = phrase }, ct);
        await runtime.SendAsync(new { type = VoiceProtocol.Listening }, ct);
        Assert.Equal(VoiceProtocol.Listening, (await browser.ReadAsync(ct)).GetProperty("type").GetString());
        Assert.Equal(0, clinic.Commits);

        await SendApprovalAsync(trusted ? runtime : browser, phrase, ct);
        if (trusted)
        {
            Assert.True((await browser.ReadAsync(ct)).GetProperty("accepted").GetBoolean());
            Assert.True((await runtime.ReadAsync(ct)).GetProperty("accepted").GetBoolean());
            await runtime.SendAsync(new { type = VoiceProtocol.Transcript, text = phrase }, ct);
            Assert.Equal(VoiceProtocol.Transcript, (await browser.ReadAsync(ct)).GetProperty("type").GetString());
            await browser.Client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
        }
        await relay.WaitAsync(ct);
        Assert.Equal(trusted ? 1 : 0, clinic.Commits);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(VoiceProtocol.MaximumReviewCharacters + 1)]
    public async Task Ineligible_reviews_leave_the_relay_open_without_a_challenge(int reviewLength)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        CancellationToken ct = timeout.Token;
        using Pair browser = await Pair.CreateAsync(ct);
        using Pair runtime = await Pair.CreateAsync(ct);
        Clinic clinic = new(new string('a', reviewLength));
        Task relay = Start(browser, runtime, clinic, ct);
        await ReadyAsync(browser, runtime, ct);
        await AskAsync(runtime, ct);

        Assert.Equal(VoiceProtocol.Result, (await browser.ReadAsync(ct)).GetProperty("type").GetString());
        JsonElement reply = await runtime.ReadAsync(ct);
        Assert.Equal(VoiceProtocol.Reply, reply.GetProperty("type").GetString());
        Assert.False(reply.GetProperty("review").GetBoolean());
        await runtime.SendAsync(new { type = VoiceProtocol.Listening }, ct);
        Assert.Equal(VoiceProtocol.Listening, (await browser.ReadAsync(ct)).GetProperty("type").GetString());

        await browser.Client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
        await relay.WaitAsync(ct);
        Assert.Equal(1, clinic.Questions);
        Assert.Equal(0, clinic.Commits);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Browser_protocols_receive_only_their_compatible_voice_projection(bool isolated)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        CancellationToken ct = timeout.Token;
        using Pair browser = await Pair.CreateAsync(ct);
        using Pair runtime = await Pair.CreateAsync(ct);
        Clinic clinic = new();
        Task relay = VoiceSocket.RelayAsync(browser.Server, runtime.Server, clinic, clinic.Owner,
            null, null, new VoicePilotOptions(), NullLogger.Instance, ct, isolated);
        await ReadyAsync(browser, runtime, ct);
        await AskAsync(runtime, ct);
        JsonElement turn = await browser.ReadAsync(ct);
        Assert.Equal(isolated ? VoiceProtocol.Turn : VoiceProtocol.Result, turn.GetProperty("type").GetString());
        Assert.False(turn.TryGetProperty("blocks", out _));
        Assert.False(turn.TryGetProperty("review", out _));
        if (isolated)
        {
            Assert.False(turn.TryGetProperty("message", out _));
            Assert.False(turn.TryGetProperty("display", out _));
            Assert.Equal("thread", turn.GetProperty("conversationId").GetString());
        }
        else
        {
            Assert.Equal(string.Empty, turn.GetProperty("message").GetString());
            Assert.Equal("thread", turn.GetProperty("display").GetProperty("conversationId").GetString());
        }
        Assert.Equal(VoiceProtocol.Reply, (await runtime.ReadAsync(ct)).GetProperty("type").GetString());
        await browser.Client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
        await relay.WaitAsync(ct);
    }

    private static Task Start(Pair browser, Pair runtime, Clinic clinic, CancellationToken ct) =>
        VoiceSocket.RelayAsync(browser.Server, runtime.Server, clinic, clinic.Owner,
            null, null, new VoicePilotOptions { SpokenConfirmation = true }, NullLogger.Instance, ct);

    private static async Task ReadyAsync(Pair browser, Pair runtime, CancellationToken ct)
    {
        await runtime.SendAsync(new Dictionary<string, object>
        {
            ["type"] = VoiceProtocol.Ready,
            [VoiceProtocol.FreshApprovalProperty] = true
        }, ct);
        Assert.Equal(VoiceProtocol.Ready, (await browser.ReadAsync(ct)).GetProperty("type").GetString());
    }

    private static Task AskAsync(Pair runtime, CancellationToken ct) =>
        runtime.SendAsync(new { type = VoiceProtocol.Ask, message = "book appointment" }, ct);

    private static async Task<string> ReadBackAsync(Pair browser, Pair runtime, CancellationToken ct)
    {
        await AskAsync(runtime, ct);
        JsonElement result = await browser.ReadAsync(ct);
        Assert.Equal(VoiceProtocol.Result, result.GetProperty("type").GetString());
        JsonElement challenge = await browser.ReadAsync(ct);
        Assert.Equal(VoiceProtocol.Challenge, challenge.GetProperty("type").GetString());
        string phrase = challenge.GetProperty("phrase").GetString()!;
        Assert.True((await runtime.ReadAsync(ct)).GetProperty("review").GetBoolean());
        await browser.SendAsync(new { type = VoiceProtocol.Played }, ct);
        Assert.Equal(VoiceProtocol.Played, (await runtime.ReadAsync(ct)).GetProperty("type").GetString());
        return phrase;
    }

    private static Task SendApprovalAsync(Pair sender, string phrase, CancellationToken ct) =>
        sender.SendAsync(new Dictionary<string, object>
        {
            ["type"] = VoiceProtocol.Transcript,
            ["text"] = phrase,
            [VoiceProtocol.FreshApprovalProperty] = true
        }, ct);

    private sealed class Clinic(string review = "{}") : IVoiceConversation
    {
        public VoiceIdentity Owner { get; } = new("practice", "owner");
        public Exception? AccessFailure { get; set; }
        public int Authorizations { get; private set; }
        public int Questions { get; private set; }
        public int Commits { get; private set; }
        private readonly VoiceProposal proposal = new(Guid.NewGuid(), "Review appointment", review, 1);

        public Task<VoiceIdentity> AuthorizeAsync(Guid? patient, string? conversation, CancellationToken ct)
        {
            Authorizations++;
            return AccessFailure is null ? Task.FromResult(Owner) : Task.FromException<VoiceIdentity>(AccessFailure);
        }

        public Task<VoiceReply> AskAsync(Guid? patient, string? conversation, string message, CancellationToken ct)
        {
            Questions++;
            return Task.FromResult(new VoiceReply("thread", "ready", [], false, [proposal]));
        }
        public Task<bool> ConfirmAsync(Guid? patient, string conversation, VoiceProposal current, CancellationToken ct)
        {
            Assert.Equal("thread", conversation);
            Assert.Same(proposal, current);
            Commits++;
            return Task.FromResult(true);
        }
    }

    private sealed record Pair(WebSocket Server, WebSocket Client) : IDisposable
    {
        public static async Task<Pair> CreateAsync(CancellationToken ct)
        {
            string name = Guid.NewGuid().ToString();
            NamedPipeServerStream server = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            NamedPipeClientStream client = new(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await Task.WhenAll(server.WaitForConnectionAsync(ct), client.ConnectAsync(ct));
            return new(WebSocket.CreateFromStream(server, true, VoiceProtocol.Version, Timeout.InfiniteTimeSpan),
                WebSocket.CreateFromStream(client, false, VoiceProtocol.Version, Timeout.InfiniteTimeSpan));
        }

        public Task SendAsync(object message, CancellationToken ct) =>
            Client.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(message)), WebSocketMessageType.Text, true, ct);

        public async Task<JsonElement> ReadAsync(CancellationToken ct)
        {
            byte[] data = new byte[4096];
            WebSocketReceiveResult frame = await Client.ReceiveAsync(new ArraySegment<byte>(data), ct);
            Assert.True(frame.EndOfMessage);
            return JsonSerializer.Deserialize<JsonElement>(data.AsSpan(0, frame.Count));
        }

        public void Dispose()
        {
            Server.Dispose();
            Client.Dispose();
        }
    }
}
