using Ecosystem.Sync.MiniClient;

// Disposable Prova D worker. No server assembly, app, persistent credential or configurable host.
if (args is not [("start" or "resume" or "receipt" or "provenance" or "delivery"), var port] || !ushort.TryParse(port, out var localPort) || localPort == 0)
    return 2;
var token = Console.ReadLine() ?? throw new EndOfStreamException();
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    { BaseAddress = new Uri($"http://127.0.0.1:{localPort}/") };
if (args[0] is "provenance" or "delivery")
{
    try
    {
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var request = System.Text.Json.Nodes.JsonNode.Parse(Console.ReadLine()!)?.AsObject()
            ?? throw new InvalidDataException();
        var expected = request["expected"]?.AsObject() ?? throw new InvalidDataException();
        object result = args[0] == "delivery"
            ? await ReceiptReader.ReadDeliveryAsync(http, request, default)
            : await ReceiptReader.ReadProvenanceAsync(http,
            (string)request["instance"]!, (string)request["principal"]!,
            request["message"]?.AsObject() ?? throw new InvalidDataException(),
            request["artifact"]?.AsObject() ?? throw new InvalidDataException(),
            new((string)expected["sender_id"]!, (string)expected["sender_kind"]!,
                (string)expected["owner_id"]!, (string)expected["source"]!), default);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result,
            new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower }));
        return 0;
    }
    catch (HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.Forbidden) { return 10; }
    catch (HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.Unauthorized) { return 11; }
    catch (HttpRequestException) { return 12; }
    catch (Exception e) when (e is InvalidDataException or InvalidOperationException or
        ArgumentException or FormatException or System.Text.Json.JsonException) { return 12; }
}
if (args[0] == "receipt")
{
    var request = System.Text.Json.Nodes.JsonNode.Parse(Console.ReadLine()!)!;
    http.DefaultRequestHeaders.Authorization = new("Bearer", token);
    try
    {
        var text = await ReceiptReader.ReadAsync(http, (string)request["instance"]!, (string)request["principal"]!,
            request["message"]!.AsObject(), request["artifact"]!.AsObject(), default);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(text));
        return 0;
    }
    catch (HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.Forbidden) { return 10; }
    catch (HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.Unauthorized) { return 11; }
    catch (InvalidDataException) { return 12; }
}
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
