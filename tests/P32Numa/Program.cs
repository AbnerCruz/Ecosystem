// Isolated lab host for the real Numa view. Input and session live only for this process.
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;

if (args.Length != 0 && !args.SequenceEqual(new[] { "--window" }))
    throw new ArgumentException("Use --window or no arguments");
var input = JsonNode.Parse(Console.In.ReadToEnd())!.AsObject();
var url = new Uri(input["url"]!.GetValue<string>());
if ((args.Length == 0 && input["history"] == null && input["denied"] == null) || url.Scheme != "http" || url.Host != "127.0.0.1" || url.UserInfo.Length != 0 ||
    url.PathAndQuery != "/" || url.Fragment.Length != 0) throw new InvalidOperationException("Expected loopback");
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    { BaseAddress = url, Timeout = TimeSpan.FromSeconds(5) };
http.DefaultRequestHeaders.Authorization = new("Bearer", input["token"]!.GetValue<string>());
bool interactive = args.SequenceEqual(new[] { "--window" });
var keys = new List<string>();
var receipts = new List<JsonNode?>();
int? denial = null;
async Task<JsonNode?> Transport(string name, JsonObject payload, string? key, CancellationToken ct)
{
    if (name is not ("messages.list" or "messages.send")) throw new InvalidOperationException();
    using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/commands/" + name)
        { Content = JsonContent.Create(payload) };
    if (key != null) request.Headers.Add("Idempotency-Key", key);
    using var response = await http.SendAsync(request, ct);
    if (!response.IsSuccessStatusCode) denial = (int)response.StatusCode;
    response.EnsureSuccessStatusCode();
    var result = (await response.Content.ReadFromJsonAsync<JsonObject>(ct))?["data"];
    if (!interactive && name == "messages.send")
    {
        keys.Add(key!);
        receipts.Add(result);
        if (keys.Count == 1) throw new TaskCanceledException("Simulated missing acknowledgement");
    }
    return result;
}

UrbeFonts.Enable();
var app = AppBuilder.Configure<UrbeApp>().WithInterFont().With(new FontManagerOptions { DefaultFamilyName = UrbeFonts.Embedded });
if (interactive) app.UsePlatformDetect();
else
{
    UrbeTokens.Motion.Reduced = true;
    app.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
app.SetupWithoutStarting();
var view = new MainView { Messages = new SharedConversation(input["conversation"]!.GetValue<string>(), Transport) };
view.LoadAsync([]).GetAwaiter().GetResult();
var window = new Window { Width = 360, Height = 640, Content = view, Title = "Numa · Laboratório" };
window.Show();
view.ShowNotes();
if (interactive)
{
    using var closed = new CancellationTokenSource();
    window.Closed += (_, _) => closed.Cancel();
    Dispatcher.UIThread.MainLoop(closed.Token);
    return;
}

IEnumerable<T> Find<T>() where T : Control => view.GetVisualDescendants().OfType<T>().Where(x => x.IsEffectivelyVisible);
T Named<T>(string name) where T : Control => Find<T>().Single(x => x.Name == name);
void Until(Func<bool> done, string stage)
{
    var deadline = Environment.TickCount64 + 6000;
    do
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        if (done()) return;
        Thread.Sleep(5);
    } while (Environment.TickCount64 < deadline);
    throw new Exception("Timeout " + stage);
}
void Tap(Control control)
{
    var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
    if (point.X is < 0 or >= 360 || point.Y is < 0 or >= 640 || control.Bounds.Height < 30)
        throw new Exception("Outside mobile viewport: " + control.Name);
    window.MouseDown(point, MouseButton.Left);
    window.MouseUp(point, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
}
void Open()
{
    Button? More() => Find<Button>().FirstOrDefault(x => AutomationProperties.GetName(x) == "Mais opções");
    Until(() => More() != null && !view.Dialogs.IsOpen, "Explorer");
    Tap(More()!);
    TextBlock? Entry() => Find<TextBlock>().FirstOrDefault(x => x.Text == "Mensagens");
    Until(() => Entry() != null, "menu");
    Tap(Entry()!.FindAncestorOfType<Button>()!);
    Until(() => Find<Button>().Any(x => x.Name == "MessageSend"), "conversation");
}
void CheckRows(int count)
{
    var rows = Named<StackPanel>("MessageHistory");
    Until(() => Named<TextBox>("MessageDraft").IsEnabled && rows.Children.Count == count, "read");
    var texts = rows.Children.Cast<TextBlock>().Select(t => t.Text!).ToArray();
    var expected = input["history"]!.AsArray().Select(m => $"{m!["sender_name"] ?? m["sender_id"]} · {m["body"]}");
    if (!texts.Take(2).SequenceEqual(expected) || (count == 3 && !texts.Last().EndsWith(" · synthetic reply")))
        throw new Exception("Unexpected conversation");
}

Open();
var send = Named<Button>("MessageSend");
var draft = Named<TextBox>("MessageDraft");
var status = Named<TextBlock>("MessageStatus");
if (input["denied"] is { } expected)
{
    Until(() => denial != null && !Named<Button>("MessageRefresh").IsEnabled && !status.Text!.StartsWith("Buscando"), "denial");
    if (denial != expected.GetValue<int>() || send.IsEnabled || draft.IsEnabled ||
        Named<StackPanel>("MessageHistory").Children.Count != 0 || keys.Count != 0) throw new Exception("Access not blocked");
    window.Close();
    Console.WriteLine("denied");
    return;
}
CheckRows(2);
Tap(draft);
window.KeyTextInput("synthetic reply");
Until(() => send.IsEnabled, "input");
Tap(send);
Until(() => send.IsEnabled && status.Text!.StartsWith("Sem confirmação"), "missing acknowledgement");
if (!draft.IsReadOnly || draft.Text != "synthetic reply") throw new Exception("Lost unconfirmed draft");
Tap(Named<Button>("MessageClose"));
Open();
CheckRows(3);
Until(() => Named<Button>("MessageSend").IsEnabled, "resume");
Tap(Named<Button>("MessageSend"));
CheckRows(3);
if (!string.IsNullOrEmpty(Named<TextBox>("MessageDraft").Text) || Named<TextBlock>("MessageStatus").Text != "Gravada no servidor" ||
    keys.Count != 2 || string.IsNullOrEmpty(keys[0]) || keys[0] != keys[1] || !JsonNode.DeepEquals(receipts[0], receipts[1]))
    throw new Exception("Invalid retry confirmation");
Tap(Named<Button>("MessageRefresh"));
CheckRows(3);
window.Close();
Console.WriteLine(receipts[1]!.ToJsonString());
