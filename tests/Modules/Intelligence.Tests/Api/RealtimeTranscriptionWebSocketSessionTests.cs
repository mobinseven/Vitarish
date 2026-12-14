using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vitarish.Intelligence.Domain.Options;
using Vitarish.Intelligence.Api;
using Vitarish.Intelligence.Application.Abstractions;
using Vitarish.Intelligence.Application.LiveTranscription;
using Vitarish.Intelligence.Contracts;
using Vitarish.Intelligence.Infrastructure.Services.OpenAi;

namespace Intelligence.Tests.Api;

public sealed class RealtimeTranscriptionWebSocketSessionTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Valid_frames_emit_one_ordered_segment_and_one_completed_terminal()
    {
        FakeWebSocket socket = new([
            TextFrame("""{"type":"start","language":"fa-IR","mimeType":"audio/pcm;rate=24000"}"""),
            BinaryFrame([1, 2, 3]),
            TextFrame("""{"type":"stop"}""")
        ]);
        EchoProvider provider = new();

        await CreateSession(socket, provider).RunAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(2));

        RealtimeTranscriptionServerMessage[] messages = socket.SentMessages
            .Select(DeserializeMessage)
            .ToArray();
        messages.Select(message => message.Type).Should().Equal(
            RealtimeTranscriptionMessageTypes.Started,
            RealtimeTranscriptionMessageTypes.Preview,
            RealtimeTranscriptionMessageTypes.Segment,
            RealtimeTranscriptionMessageTypes.Completed);
        messages.Select(message => message.SessionId).Distinct().Should().ContainSingle();
        messages[1].Sequence.Should().Be(0);
        messages[1].Text.Should().Be(" tentative");
        messages[2].Sequence.Should().Be(0);
        messages[2].Text.Should().Be("confirmed");
        messages.Count(IsTerminal).Should().Be(1);
        provider.ReceivedAudio.Should().Equal(new byte[] { 1, 2, 3 });
        socket.CloseStatus.Should().Be(WebSocketCloseStatus.NormalClosure);
    }

    [Fact]
    public async Task Invalid_first_frame_is_rejected_before_provider_work_starts()
    {
        FakeWebSocket socket = new([BinaryFrame([1, 2, 3])]);
        EchoProvider provider = new();

        await CreateSession(socket, provider).RunAsync(CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(2));

        RealtimeTranscriptionServerMessage message = socket.SentMessages
            .Select(DeserializeMessage)
            .Should()
            .ContainSingle()
            .Subject;
        message.Type.Should().Be(RealtimeTranscriptionMessageTypes.Failed);
        message.Error!.Code.Should().Be(RealtimeTranscriptionErrorCode.InvalidStart);
        provider.CallCount.Should().Be(0);
        socket.CloseStatus.Should().Be(WebSocketCloseStatus.PolicyViolation);
    }

    [Fact]
    public void Missing_server_key_disables_capabilities_and_session_creation()
    {
        var provider = new OpenAiLiveTranscriptionProvider(Options.Create(new AiOptions()));
        LiveTranscriptionSettings settings = new();
        var capabilities = new LiveTranscriptionCapabilitiesQuery(provider, settings).Execute();
        capabilities.Available.Should().BeFalse();
        capabilities.MimeTypes.Should().Equal("audio/pcm;rate=24000");
        var factory = new LiveTranscriptionSessionFactory(provider, settings, TimeProvider.System);
        var creation = factory.Create(new("fa-IR", LiveTranscriptionSettings.PcmMediaType),
            (_, _) => throw new InvalidOperationException(), CancellationToken.None);
        creation.Error!.Code.Should().Be(LiveTranscriptionErrorCode.ProviderUnavailable);
    }

    [Theory]
    [InlineData("fa-IR", "fa")]
    [InlineData("en-US", "en")]
    public async Task Realtime_handshake_requires_the_requested_transcription_model(string language, string expected)
    {
        FakeWebSocket socket = new([
            TextFrame("""{"type":"session.created"}"""),
            TextFrame("""{"type":"session.updated","session":{"type":"transcription","audio":{"input":{"transcription":{"model":"gpt-live-transcribe"}}}}}""")
        ]);
        await OpenAiLiveTranscriptionProvider.ConfigureAsync(socket, language, CancellationToken.None);
        using var update = JsonDocument.Parse(socket.SentMessages.Single());
        var input = update.RootElement.GetProperty("session").GetProperty("audio").GetProperty("input");
        input.GetProperty("format").GetProperty("rate").GetInt32().Should().Be(24000);
        input.GetProperty("format").GetProperty("type").GetString().Should().Be("audio/pcm");
        input.GetProperty("transcription").GetProperty("language").GetString().Should().Be(expected);
        input.GetProperty("transcription").GetProperty("model").GetString().Should().Be("gpt-live-transcribe");
        input.GetProperty("turn_detection").ValueKind.Should().Be(JsonValueKind.Null);
        FakeWebSocket wrong = new([TextFrame("""{"type":"session.updated","session":{"type":"conversation"}}""")]);
        await FluentActions.Awaiting(() => OpenAiLiveTranscriptionProvider.ConfigureAsync(wrong, language, CancellationToken.None))
            .Should().ThrowAsync<TranscriptionProviderException>();
    }

    [Fact]
    public async Task Realtime_audio_is_cleared_after_send_and_only_the_matching_final_is_confirmed()
    {
        FakeWebSocket socket = new([
            TextFrame("""{"type":"conversation.item.input_audio_transcription.delta","item_id":"a","delta":"Hi"}"""),
            TextFrame("""{"type":"input_audio_buffer.committed","item_id":"a"}"""),
            TextFrame("""{"type":"conversation.item.input_audio_transcription.completed","item_id":"a","transcript":"Hi!"}""")
        ]);
        var audio = Channel.CreateUnbounded<byte[]>();
        byte[] frame = Enumerable.Repeat((byte)1, 4800).ToArray();
        audio.Writer.TryWrite(frame).Should().BeTrue();
        audio.Writer.Complete();
        List<TranscriptionProviderEvent> events = [];
        await OpenAiLiveTranscriptionProvider.StreamAsync(socket, audio.Reader,
            (e, _) => { events.Add(e); return ValueTask.CompletedTask; }, CancellationToken.None);
        events.Should().Equal(new TranscriptionProviderEvent(TranscriptionProviderEventKind.Preview, "Hi"),
            TranscriptionProviderEvent.FinalSegment("Hi!"));
        frame.Should().OnlyContain(value => value == 0);
        socket.SentMessages.Should().HaveCount(2);
        using var sent = JsonDocument.Parse(socket.SentMessages.First());
        sent.RootElement.GetProperty("audio").GetBytesFromBase64().Should().OnlyContain(value => value == 1);
        Encoding.UTF8.GetString(socket.SentMessages.Last()).Should().Be("""{"type":"input_audio_buffer.commit"}""");
    }

    [Theory]
    [InlineData("""{"type":"error","error":{"message":"private"}}""")]
    [InlineData("""{"type":"conversation.item.input_audio_transcription.completed","item_id":"b","transcript":"private"}""")]
    public async Task Unexpected_provider_events_do_not_publish_or_expose_content(string failure)
    {
        FakeWebSocket socket = new([TextFrame("""{"type":"input_audio_buffer.committed","item_id":"a"}"""), TextFrame(failure)]);
        var audio = Channel.CreateUnbounded<byte[]>();
        audio.Writer.TryWrite(new byte[4800]).Should().BeTrue();
        audio.Writer.Complete();
        var result = await FluentActions.Awaiting(() => OpenAiLiveTranscriptionProvider.StreamAsync(socket, audio.Reader,
            (_, _) => throw new InvalidOperationException(), CancellationToken.None))
            .Should().ThrowAsync<TranscriptionProviderException>();
        result.Which.Code.Should().Be(LiveTranscriptionErrorCode.ProviderUnavailable);
        result.Which.Message.Should().NotContain("private");
    }

    [Fact]
    public async Task Realtime_commit_acknowledgement_can_arrive_before_the_send_completes()
    {
        var commitSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using FakeWebSocket socket = new([
            TextFrame("""{"type":"input_audio_buffer.committed","item_id":"a"}"""),
            TextFrame("""{"type":"conversation.item.input_audio_transcription.completed","item_id":"a","transcript":"Hi!"}""")
        ], commitSent.Task);
        var audio = Channel.CreateUnbounded<byte[]>();
        audio.Writer.TryWrite(new byte[4800]).Should().BeTrue();
        audio.Writer.Complete();
        List<TranscriptionProviderEvent> events = [];

        Task transcription = OpenAiLiveTranscriptionProvider.StreamAsync(socket, audio.Reader,
            (e, _) => { events.Add(e); return ValueTask.CompletedTask; }, CancellationToken.None);
        transcription.IsCompleted.Should().BeFalse();
        events.Should().BeEmpty();

        commitSent.SetResult();
        await transcription;
        events.Should().Equal(TranscriptionProviderEvent.FinalSegment("Hi!"));
    }

    [Fact]
    public async Task Realtime_acknowledgement_before_client_commit_is_rejected()
    {
        using FakeWebSocket socket = new([TextFrame("""{"type":"input_audio_buffer.committed","item_id":"a"}""")]);
        var audio = Channel.CreateUnbounded<byte[]>();
        await FluentActions.Awaiting(() => OpenAiLiveTranscriptionProvider.StreamAsync(socket, audio.Reader,
            (_, _) => throw new InvalidOperationException(), CancellationToken.None))
            .Should().ThrowAsync<TranscriptionProviderException>();
        socket.SentMessages.Should().BeEmpty();
    }

    private static RealtimeTranscriptionWebSocketSession CreateSession(
        WebSocket socket,
        ITranscriptionProvider provider)
    {
        LiveTranscriptionSettings settings = new()
        {
            MaxFrameBytes = 2048,
            MaxTotalBytes = 4096,
            MaxDurationSeconds = 30,
            IdleTimeoutSeconds = 15,
            ProviderOperationTimeoutSeconds = 35,
            ChannelCapacity = 2
        };
        LiveTranscriptionSessionFactory factory = new(provider, settings, TimeProvider.System);
        return new RealtimeTranscriptionWebSocketSession(
            socket,
            factory,
            settings,
            NullLogger<RealtimeTranscriptionWebSocketSession>.Instance);
    }

    private static RealtimeTranscriptionServerMessage DeserializeMessage(byte[] payload) =>
        JsonSerializer.Deserialize<RealtimeTranscriptionServerMessage>(payload, JsonOptions)!;

    private static bool IsTerminal(RealtimeTranscriptionServerMessage message) =>
        message.Type is RealtimeTranscriptionMessageTypes.Completed
            or RealtimeTranscriptionMessageTypes.Failed
            or RealtimeTranscriptionMessageTypes.Canceled;

    private static FakeFrame TextFrame(string value) =>
        new(WebSocketMessageType.Text, Encoding.UTF8.GetBytes(value));

    private static FakeFrame BinaryFrame(byte[] value) =>
        new(WebSocketMessageType.Binary, value);

    private sealed class EchoProvider : ITranscriptionProvider
    {
        public bool IsAvailable => true;

        public int CallCount { get; private set; }

        public ConcurrentQueue<byte> ReceivedAudio { get; } = new();

        public async Task TranscribeAsync(
            ChannelReader<byte[]> audio,
            LiveTranscriptionProviderRequest request,
            Func<TranscriptionProviderEvent, CancellationToken, ValueTask> publish,
            CancellationToken cancellationToken)
        {
            CallCount++;
            await publish(TranscriptionProviderEvent.Ready(), cancellationToken);
            await foreach (byte[] frame in audio.ReadAllAsync(cancellationToken))
            {
                foreach (byte value in frame)
                {
                    ReceivedAudio.Enqueue(value);
                }

                await publish(new(TranscriptionProviderEventKind.Preview, " tentative"), cancellationToken);
                await publish(
                    TranscriptionProviderEvent.FinalSegment("confirmed"),
                    cancellationToken);
            }
        }
    }

    private sealed record FakeFrame(WebSocketMessageType Type, byte[] Payload);

    private sealed class FakeWebSocket(IEnumerable<FakeFrame> frames, Task? commitCompletion = null) : WebSocket
    {
        private readonly Queue<FakeFrame> _frames = new(frames);
        private WebSocketState _state = WebSocketState.Open;
        private WebSocketCloseStatus? _closeStatus;
        private string? _closeDescription;

        public ConcurrentQueue<byte[]> SentMessages { get; } = new();

        public override WebSocketCloseStatus? CloseStatus => _closeStatus;

        public override string? CloseStatusDescription => _closeDescription;

        public override WebSocketState State => _state;

        public override string? SubProtocol => RealtimeTranscriptionProtocol.Subprotocol;

        public override void Abort() => _state = WebSocketState.Aborted;

        public override Task CloseAsync(
            WebSocketCloseStatus closeStatus,
            string? statusDescription,
            CancellationToken cancellationToken)
        {
            SetClosed(closeStatus, statusDescription);
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(
            WebSocketCloseStatus closeStatus,
            string? statusDescription,
            CancellationToken cancellationToken)
        {
            SetClosed(closeStatus, statusDescription);
            return Task.CompletedTask;
        }

        public override void Dispose() => _state = WebSocketState.Closed;

        public override Task<WebSocketReceiveResult> ReceiveAsync(
            ArraySegment<byte> buffer,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FakeFrame frame = _frames.Dequeue();
            frame.Payload.AsSpan().CopyTo(buffer.AsSpan());
            return Task.FromResult(new WebSocketReceiveResult(
                frame.Payload.Length,
                frame.Type,
                true));
        }

        public override Task SendAsync(
            ArraySegment<byte> buffer,
            WebSocketMessageType messageType,
            bool endOfMessage,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            messageType.Should().Be(WebSocketMessageType.Text);
            endOfMessage.Should().BeTrue();
            SentMessages.Enqueue(buffer.ToArray());
            return SentMessages.Count == 2 && commitCompletion is not null
                ? commitCompletion.WaitAsync(cancellationToken)
                : Task.CompletedTask;
        }

        private void SetClosed(WebSocketCloseStatus closeStatus, string? statusDescription)
        {
            _closeStatus = closeStatus;
            _closeDescription = statusDescription;
            _state = WebSocketState.Closed;
        }
    }
}
