// SPIKE (não é produto): lista as missões do servidor usando o mesmo ClientCore do app Android.
// Uso: dotnet run --project src/Institution.Spike.Desktop -- http://127.0.0.1:8740 <token>
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Institution.ClientCore;

if (args.Length < 2) { Console.Error.WriteLine("uso: spike <servidor> <token>"); return 2; }
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
var req = new HttpRequestMessage(HttpMethod.Post, args[0].TrimEnd('/') + "/api/v1/commands/missions.list")
{
    Content = new StringContent("{\"open_only\":false}", Encoding.UTF8, "application/json"),
};
req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", args[1]);
try
{
    using var resp = await http.SendAsync(req);
    var j = JsonNode.Parse(await resp.Content.ReadAsStringAsync()) as JsonObject;
    if (!resp.IsSuccessStatusCode)
    {
        var e = j?["error"];
        Console.Error.WriteLine(ErrorText.Human(e?["code"]?.ToString() ?? "http_" + (int)resp.StatusCode, e?["message"]?.ToString() ?? "", (int)resp.StatusCode));
        return 1;
    }
    var list = (j?["data"] ?? j) as JsonArray ?? [];
    Console.WriteLine($"Missões ({list.Count}) — SPIKE de cliente desktop, mesma lógica do Android");
    foreach (var m in list)
    {
        var r = Rows.Mission(m!);
        Console.WriteLine($"- {r.Title} [{Labels.State(r.State)}] · {r.Subtitle}");
    }
    return 0;
}
catch (HttpRequestException ex) { Console.Error.WriteLine(ErrorText.Human("offline", ex.Message, 0)); return 1; }
