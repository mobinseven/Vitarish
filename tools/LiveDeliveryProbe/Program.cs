using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using StackExchange.Redis;

if (args is not [string port, string channel] ||
    !ushort.TryParse(port, out ushort redisPort) || redisPort == 0 ||
    !Guid.TryParseExact(channel, "D", out Guid run))
    return 2;

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var builder = WebApplication.CreateSlimBuilder();
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Warning)
    .SetMinimumLevel(LogLevel.Warning);
builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
builder.Services.AddSignalR()
    .AddJsonProtocol(options => options.PayloadSerializerOptions.TypeInfoResolver = ProbeJson.Default)
    .AddStackExchangeRedis(options =>
    {
        options.Configuration.EndPoints.Add(IPAddress.Loopback, redisPort);
        options.Configuration.ChannelPrefix = RedisChannel.Literal(run.ToString());
    });

await using var app = builder.Build();
// Disposable loopback fixture only. No application services, credentials or user data.
const string path = "/probe";
app.MapHub<ProbeHub>(path, options => options.Transports = HttpTransportType.WebSockets);
await app.StartAsync(timeout.Token);
try
{
    Console.WriteLine(app.Urls.Single() + path);
    var hub = app.Services.GetRequiredService<IHubContext<ProbeHub>>();
    using var input = new StreamReader(Console.OpenStandardInput());
    int sequence = 0;
    while (await input.ReadLineAsync(timeout.Token) is { } connection)
    {
        if (connection.Length is 0 or > 128 || !connection.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return 2;

        await hub.Clients.Client(connection).SendAsync(nameof(Notice), new Notice(run, ++sequence), timeout.Token);
    }
    return 0;
}
finally
{
    await app.StopAsync(timeout.Token);
}

sealed class ProbeHub : Hub
{
    public override Task OnConnectedAsync() =>
        Clients.Caller.SendAsync(nameof(Ready), new Ready(Context.ConnectionId), Context.ConnectionAborted);
}

sealed record Ready(string ConnectionId);
sealed record Notice(Guid EventId, int Sequence);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Ready))]
[JsonSerializable(typeof(Notice))]
internal partial class ProbeJson : JsonSerializerContext;
