// Headless lab. Reuse the Android conversation components, without the Android runtime.
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Institution.Android;

var input = JsonNode.Parse(await Console.In.ReadToEndAsync())!;
var url = new Uri(input["url"]!.GetValue<string>());
if (url.Scheme != "http" || url.Host != "127.0.0.1" || url.UserInfo.Length != 0)
    throw new InvalidOperationException("Expected isolated loopback");
var conversation = input["conversation"]!.GetValue<string>();
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    { BaseAddress = url, Timeout = TimeSpan.FromSeconds(5) };
http.DefaultRequestHeaders.Authorization = new("Bearer", input["token"]!.GetValue<string>());

async Task<JsonNode?> Command(string name, JsonObject args, string? key = null)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/commands/" + name)
        { Content = JsonContent.Create(args) };
    if (key != null) request.Headers.Add("Idempotency-Key", key);
    using var response = await http.SendAsync(request);
    response.EnsureSuccessStatusCode();
    return (await response.Content.ReadFromJsonAsync<JsonObject>())!["data"];
}

var items = new JsonArray();
var reads = 0;
await ConversationHistoryCatchUp.Drain(0, cursor =>
{
    reads++;
    return Command("messages.list", new JsonObject
        { ["conversation_id"] = conversation, ["after_seq"] = cursor, ["limit"] = 1 });
}, item => items.Add(item.DeepClone()), () => true);
if (reads != 2 || !JsonNode.DeepEquals(items, input["history"]))
    throw new InvalidOperationException("Catch-up differs from the peer's ordered history");

var composer = new ConversationComposer(conversation);
var draft = composer.Prepare("synthetic reply");
var original = await Command("messages.send", draft.Arguments(), draft.RequestId);
// Simulate a missing acknowledgement at the composer, then replay the same operation.
if (composer.TryConfirm(draft, null)) throw new InvalidOperationException("Confirmed without a receipt");
var retry = composer.Prepare(draft.Body);
if (retry.RequestId != draft.RequestId) throw new InvalidOperationException("Lost retry identity");
var receipt = await Command("messages.send", retry.Arguments(), retry.RequestId);
if (!JsonNode.DeepEquals(original, receipt) || !composer.TryConfirm(retry, receipt))
    throw new InvalidOperationException("Retry did not confirm the original send");
Console.WriteLine(receipt!.ToJsonString());
