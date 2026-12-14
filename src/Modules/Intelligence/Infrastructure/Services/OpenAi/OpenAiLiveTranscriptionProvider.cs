using System.Buffers;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using Vitarish.Intelligence.Application.Abstractions;
using Vitarish.Intelligence.Application.LiveTranscription;
using Vitarish.Intelligence.Domain.Options;

namespace Vitarish.Intelligence.Infrastructure.Services.OpenAi;

public sealed class OpenAiLiveTranscriptionProvider(IOptions<AiOptions> options) : ITranscriptionProvider
{
    private static readonly Uri Endpoint = new("wss://api.openai.com/v1/realtime?intent=transcription");
    private const string ModelField = "model";
    private const string Model = "gpt-live-transcribe";
    private const string Type = "type";
    private const string Session = "session";
    private const string Audio = "audio";
    private const string Input = "input";
    private const string Transcription = "transcription";
    private const string ItemId = "item_id";
    private const string TranscriptEvent = "conversation.item.input_audio_transcription.";
    private const string Updated = "session.updated";
    private const string Created = "session.created";
    private const string Committed = "input_audio_buffer.committed";
    private const string Delta = TranscriptEvent + "delta";
    private const string Completed = TranscriptEvent + "completed";
    private const int MaxEventBytes = 256 * 1024;
    private const int MaxCharacters = 64 * 1024;
    private const int SampleRate = 24000;
    private static readonly TimeSpan ProviderDeadline = TimeSpan.FromSeconds(15);
    private const int MinimumBytes = SampleRate * sizeof(short) / 10;
    private readonly string _key = options.Value.OpenAi.ApiKey;

    public bool IsAvailable => !string.IsNullOrWhiteSpace(_key)
        && !_key.StartsWith('<') && !_key.Contains("REPLACE", StringComparison.OrdinalIgnoreCase);

    public async Task TranscribeAsync(ChannelReader<byte[]> audio, LiveTranscriptionProviderRequest request,
        Func<TranscriptionProviderEvent, CancellationToken, ValueTask> publish, CancellationToken cancellationToken)
    {
        if (!IsAvailable) throw Unavailable();
        if (request.MimeType != LiveTranscriptionSettings.PcmMediaType)
            throw new TranscriptionProviderException(LiveTranscriptionErrorCode.UnsupportedMediaType, "PCM audio is required.");

        using ClientWebSocket socket = new();
        socket.Options.SetRequestHeader("Authorization", $"Bearer {_key}");
        try
        {
            using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                handshake.CancelAfter(ProviderDeadline);
                await socket.ConnectAsync(Endpoint, handshake.Token).ConfigureAwait(false);
                await ConfigureAsync(socket, request.Language, handshake.Token).ConfigureAwait(false);
            }
            await publish(TranscriptionProviderEvent.Ready(), cancellationToken).ConfigureAwait(false);
            await StreamAsync(socket, audio, publish, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TranscriptionProviderException(LiveTranscriptionErrorCode.ProviderTimeout, "Transcription timed out.");
        }
        catch (Exception ex) when (ex is WebSocketException or JsonException or InvalidOperationException or HttpRequestException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw Unavailable();
        }
    }

    internal static async Task ConfigureAsync(WebSocket socket, string language, CancellationToken token)
    {
        using MemoryStream payload = new();
        using (Utf8JsonWriter writer = new(payload))
        {
            writer.WriteStartObject();
            writer.WriteString(Type, "session.update");
            writer.WriteStartObject(Session);
            writer.WriteString(Type, Transcription);
            writer.WriteStartObject(Audio);
            writer.WriteStartObject(Input);
            writer.WriteStartObject("format");
            writer.WriteString(Type, "audio/pcm");
            writer.WriteNumber("rate", SampleRate);
            writer.WriteEndObject();
            writer.WriteStartObject(Transcription);
            writer.WriteString(ModelField, Model);
            writer.WriteString("language", language.Split('-')[0].ToLowerInvariant());
            writer.WriteEndObject();
            writer.WriteNull("turn_detection");
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        await SendAsync(socket, payload, token).ConfigureAwait(false);
        using JsonDocument initial = await ReadAsync(socket, token).ConfigureAwait(false);
        using JsonDocument? update = Required(initial.RootElement, Type) == Created
            ? await ReadAsync(socket, token).ConfigureAwait(false) : null;
        JsonElement response = (update ?? initial).RootElement;
        if (Required(response, Type) != Updated ||
            !response.TryGetProperty(Session, out var session) || Required(session, Type) != Transcription ||
            !session.TryGetProperty(Audio, out var audio) || !audio.TryGetProperty(Input, out var input) ||
            !input.TryGetProperty(Transcription, out var transcription) || Required(transcription, ModelField) != Model)
            throw Unavailable();
    }

    internal static async Task StreamAsync(WebSocket socket, ChannelReader<byte[]> audio,
        Func<TranscriptionProviderEvent, CancellationToken, ValueTask> publish, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var commitStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task sending = SendAudioAsync(socket, audio, commitStarted, lifetime.Token);
        if (sending.IsCompleted && !sending.IsCompletedSuccessfully)
            await sending.ConfigureAwait(false);
        Task receiving = ReceiveTextAsync(socket, commitStarted.Task, sending, publish, lifetime.Token);
        Task first = await Task.WhenAny(sending, receiving).ConfigureAwait(false);
        if (!first.IsCompletedSuccessfully)
            await lifetime.CancelAsync().ConfigureAwait(false);
        if (first == sending && first.IsCompletedSuccessfully)
            lifetime.CancelAfter(ProviderDeadline);
        await Task.WhenAll(sending, receiving).ConfigureAwait(false);
    }

    private static async Task SendAudioAsync(WebSocket socket, ChannelReader<byte[]> audio,
        TaskCompletionSource commitStarted, CancellationToken token)
    {
        long total = 0;
        await foreach (byte[] frame in audio.ReadAllAsync(token).ConfigureAwait(false))
        {
            using MemoryStream payload = new();
            try
            {
                if (frame.Length % sizeof(short) != 0) throw InvalidAudio();
                total += frame.Length;
                using (Utf8JsonWriter writer = new(payload))
                {
                    writer.WriteStartObject();
                    writer.WriteString(Type, "input_audio_buffer.append");
                    writer.WriteBase64String(Audio, frame);
                    writer.WriteEndObject();
                }
                await SendAsync(socket, payload, token).ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(frame);
                CryptographicOperations.ZeroMemory(payload.GetBuffer());
            }
        }
        if (total < MinimumBytes) throw InvalidAudio();
        commitStarted.SetResult();
        await socket.SendAsync("""{"type":"input_audio_buffer.commit"}"""u8.ToArray().AsMemory(),
            WebSocketMessageType.Text, true, token).ConfigureAwait(false);
    }

    private static ValueTask SendAsync(WebSocket socket, MemoryStream payload, CancellationToken token) =>
        socket.SendAsync(payload.GetBuffer().AsMemory(0, checked((int)payload.Length)), WebSocketMessageType.Text, true, token);

    private static async Task ReceiveTextAsync(WebSocket socket, Task commitStarted, Task sending,
        Func<TranscriptionProviderEvent, CancellationToken, ValueTask> publish, CancellationToken token)
    {
        string? item = null;
        bool committed = false;
        int length = 0;
        while (true)
        {
            using JsonDocument message = await ReadAsync(socket, token).ConfigureAwait(false);
            JsonElement root = message.RootElement;
            string type = Required(root, Type);
            if (type is "error" or TranscriptEvent + "failed") throw Unavailable();
            if (type is not (Committed or Delta or Completed)) continue;
            string id = Required(root, ItemId);
            if (id.Length is 0 or > 256 || (item ??= id) != id) throw Unavailable();
            if (type == Committed)
            {
                if (committed || !commitStarted.IsCompletedSuccessfully) throw Unavailable();
                // The provider can acknowledge the commit before the local send continuation runs.
                await sending.WaitAsync(token).ConfigureAwait(false);
                committed = true;
                continue;
            }
            if (type == Delta)
            {
                string delta = Required(root, "delta");
                length += delta.Length;
                if (length > MaxCharacters) throw Unavailable();
                await publish(new(TranscriptionProviderEventKind.Preview, delta), token).ConfigureAwait(false);
                continue;
            }
            string final = Required(root, "transcript");
            if (!committed || final.Length > MaxCharacters) throw Unavailable();
            if (!string.IsNullOrWhiteSpace(final))
                await publish(TranscriptionProviderEvent.FinalSegment(final), token).ConfigureAwait(false);
            return;
        }
    }

    private static string Required(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Unavailable();

    private static async Task<JsonDocument> ReadAsync(WebSocket socket, CancellationToken token)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(MaxEventBytes);
        try
        {
            int length = 0;
            while (length < MaxEventBytes)
            {
                var part = await socket.ReceiveAsync(buffer.AsMemory(length, MaxEventBytes - length), token).ConfigureAwait(false);
                if (part.MessageType != WebSocketMessageType.Text) throw Unavailable();
                length += part.Count;
                if (part.EndOfMessage)
                {
                    using MemoryStream data = new(buffer, 0, length, writable: false);
                    return JsonDocument.Parse(data);
                }
            }
            throw Unavailable();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private static TranscriptionProviderException InvalidAudio() =>
        new(LiveTranscriptionErrorCode.InvalidAudio, "Invalid PCM recording.");

    private static TranscriptionProviderException Unavailable() =>
        new(LiveTranscriptionErrorCode.ProviderUnavailable, "Live transcription is unavailable.");
}
