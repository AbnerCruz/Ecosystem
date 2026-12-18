using Ecosystem.Sync.MiniClient;

// Disposable Prova D worker. No server assembly, app, persistent credential or configurable host.
if (args is not [("start" or "resume"), var port] || !ushort.TryParse(port, out var localPort) || localPort == 0)
    return 2;
var token = Console.ReadLine() ?? throw new EndOfStreamException();
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    { BaseAddress = new Uri($"http://127.0.0.1:{localPort}/") };
var client = new MiniClient(http, "space-a", () => token, "mini-process");
const string file = "mini.state.json";
const string id = "task-reentry";
const string body = "edited before exit";
if (args[0] == "start")
{
    if (await client.PullAsync() != 1 || client.Replica[id].Text != "original") return 3;
    client.Set(id, body);
    await using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
        await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(client.ExportState()));
    if (await client.PushAsync() != 1 || client.Outcomes is not ["accepted"]) return 4;
    Console.WriteLine("accepted");
    Console.Out.Flush();
    // Hold the exact window between server commit and local acknowledgement until killed.
    Console.ReadLine();
    return 5;
}

client.ImportState(await File.ReadAllTextAsync(file));
if (client.Pending != 1 || client.Replica[id].Text != "original") return 6;
if (await client.PushAsync() != 1 || client.Outcomes is not ["duplicate"] || client.Pending != 0) return 7;
if (await client.PullAsync() != 1 || client.Replica[id].Text != body || await client.PullAsync() != 0) return 8;
await File.WriteAllTextAsync(file, client.ExportState());
return 0;
