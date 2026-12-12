using System.Globalization;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;

var store = new Journal(args.Single());
var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddSignalR();
var app = builder.Build();
app.MapHub<NoticeHub>("/notices", o => o.Transports = HttpTransportType.WebSockets);
app.MapGet("/events", (long after) => store.Read(after));
app.MapGet("/stream", (HttpContext context) =>
{
    long after = long.TryParse(context.Request.Headers["Last-Event-ID"], out var seen)
        ? seen : store.Tail;
    return TypedResults.ServerSentEvents(Stream(after, context.RequestAborted));
});
app.MapPost("/events/{value}", async (string value, IHubContext<NoticeHub> hub) =>
{
    var entry = store.Append(value);
    await hub.Clients.All.SendAsync("advanced", entry.Seq);
    return entry;
});
await app.StartAsync();
Console.WriteLine(app.Urls.Single());
await app.WaitForShutdownAsync();

async IAsyncEnumerable<SseItem<Entry>> Stream(long after, [EnumeratorCancellation] CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        var current = store.Signal();
        foreach (var row in store.Read(after))
        {
            yield return new SseItem<Entry>(row, "advance")
                { EventId = row.Seq.ToString(CultureInfo.InvariantCulture) };
            after = row.Seq;
        }
        await current.WaitAsync(ct);
    }
}

public sealed class NoticeHub : Hub
{
    // Group/presence is purposely not implemented; handshake, send and push are exercised.
    public string Ping() => "pong";
}

public sealed record Entry(long Seq, string Payload);

public sealed class Journal
{
    private readonly object _lock = new();
    private readonly string _path;
    private readonly List<Entry> _entries;
    private TaskCompletionSource _signal = NewSignal();
    public Journal(string path)
    {
        _path = path;
        _entries = File.Exists(path)
            ? File.ReadLines(path).Select(x => JsonSerializer.Deserialize<Entry>(x)!).ToList()
            : [];
    }
    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    public long Tail { get { lock (_lock) return _entries.Count; } }
    public Entry[] Read(long after) { lock (_lock) return _entries.Where(x => x.Seq > after).ToArray(); }
    public Task Signal() { lock (_lock) return _signal.Task; }
    public Entry Append(string value)
    {
        lock (_lock)
        {
            Entry entry = new(_entries.Count + 1, value);
            using (var file = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                file.Write(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry) + "\n"));
                file.Flush(flushToDisk: true);
            }
            _entries.Add(entry);
            _signal.TrySetResult();
            _signal = NewSignal();
            return entry;
        }
    }
}
