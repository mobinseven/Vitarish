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
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_a_runtime_transcript_can_confirm_the_scoped_proposal(bool trusted)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        CancellationToken ct = timeout.Token;
        using Pair browser = await Pair.CreateAsync(ct);
        using Pair runtime = await Pair.CreateAsync(ct);
        Clinic clinic = new();
        Task relay = VoiceSocket.RelayAsync(browser.Server, runtime.Server, clinic, clinic.Owner,
            null, null, new VoicePilotOptions { SpokenConfirmation = true }, NullLogger.Instance, ct);

        await runtime.SendAsync(new Dictionary<string, object>
        {
            ["type"] = VoiceProtocol.Ready,
            [VoiceProtocol.FreshApprovalProperty] = true
        }, ct);
        Assert.Equal(VoiceProtocol.Ready, (await browser.ReadAsync(ct)).GetProperty("type").GetString());
        await runtime.SendAsync(new { type = VoiceProtocol.Ask, message = "book appointment" }, ct);
        JsonElement result = await browser.ReadAsync(ct);
        Assert.Equal(VoiceProtocol.Result, result.GetProperty("type").GetString());
        string phrase = (await browser.ReadAsync(ct)).GetProperty("phrase").GetString()!;
        Assert.True((await runtime.ReadAsync(ct)).GetProperty("review").GetBoolean());
        await browser.SendAsync(new { type = VoiceProtocol.Played }, ct);
        Assert.Equal(VoiceProtocol.Played, (await runtime.ReadAsync(ct)).GetProperty("type").GetString());

        await runtime.SendAsync(new { type = VoiceProtocol.Transcript, text = phrase }, ct);
        await runtime.SendAsync(new { type = VoiceProtocol.Listening }, ct);
        Assert.Equal(VoiceProtocol.Listening, (await browser.ReadAsync(ct)).GetProperty("type").GetString());
        Assert.Equal(0, clinic.Commits);

        await (trusted ? runtime : browser).SendAsync(new Dictionary<string, object>
        {
            ["type"] = VoiceProtocol.Transcript,
            ["text"] = phrase,
            [VoiceProtocol.FreshApprovalProperty] = true
        }, ct);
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

    private sealed class Clinic : IVoiceConversation
    {
        public VoiceIdentity Owner { get; } = new("practice", "owner");
        public int Commits { get; private set; }
        private readonly VoiceProposal proposal = new(Guid.NewGuid(), "Review appointment", "{}", 1);

        public Task<VoiceIdentity> AuthorizeAsync(Guid? patient, CancellationToken ct) => Task.FromResult(Owner);
        public Task<VoiceReply> AskAsync(Guid? patient, string? conversation, string message, CancellationToken ct) =>
            Task.FromResult(new VoiceReply("thread", "ready", new { }, [], [proposal]));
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
