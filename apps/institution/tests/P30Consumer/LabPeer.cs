using System.Net.Http.Json;
using System.Text.Json.Nodes;

internal delegate Task<JsonNode?> CommandCall(string name, JsonObject args, string? key = null);

internal static class LabPeer
{
    internal static async Task Run(JsonNode input, Func<CommandCall, Task> exercise)
    {
        var url = new Uri(input["url"]!.GetValue<string>());
        if (url.Scheme != "http" || url.Host != "127.0.0.1" || url.UserInfo.Length != 0)
            throw new InvalidOperationException("Expected isolated loopback");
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
            return (await response.Content.ReadFromJsonAsync<JsonObject>())?["data"];
        }

        await exercise(Command);
    }
}
