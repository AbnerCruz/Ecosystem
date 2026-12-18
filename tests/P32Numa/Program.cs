// Isolated lab host for the real Numa view. Input and session live only for this process.
using System.Net;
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

if (args.SequenceEqual(new[] { "--scope" })) { ScopeChecks.Run(); return; }
bool history = args.SequenceEqual(new[] { "--history" });
if (!history && !args.SequenceEqual(new[] { "--membership" }) && args.Length != 0 && !args.SequenceEqual(new[] { "--window" }))
    throw new ArgumentException("Use --history, --membership, --scope, --window or no arguments");
var input = JsonNode.Parse(Console.In.ReadToEnd())!.AsObject();
bool interactive = args.Length != 0 && !history;
using var session = new SyntheticSession(input);
using var inbox = session.Connect();
if (args.SequenceEqual(new[] { "--membership" }))
{
    var owner = input["role"]!.GetValue<string>() == "owner";
    try
    {
        var items = await inbox.ListAsync(default);
        if (owner || items.Count != 2 || items.Any(x => x.Participants != "Alex, Alex" || x.Title == "Private"))
            throw new Exception("Unexpected participant scope");
        Console.WriteLine("PASS participant context for two authorized conversations");
    }
    catch (HttpRequestException e) when (owner && e.StatusCode == HttpStatusCode.Forbidden)
    {
        Console.WriteLine("PASS owner rejected before privileged listing");
    }
    return;
}
if (!interactive && !history)
{
    async Task MustDeny(MessagesInbox client)
    {
        try { await client.ListAsync(default); }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized) { return; }
        throw new Exception("Wrong session accepted");
    }

    foreach (var mismatch in new[] { session.Binding with { Subject = "different" },
        session.Binding with { Audience = "other-service" }, session.Binding with { ClientId = "other-client" },
        session.Binding with { Issuer = "https://other.invalid" } })
    {
        using var denied = session.Connect(mismatch);
        await MustDeny(denied);
    }
    var conversations = await inbox.ListAsync(default);
    if (conversations.Count != 2 || conversations.Any(c => c.Title == "Private"))
        throw new Exception("Unexpected participant history");
    session.ChangePrincipal = true;
    session.Account.Invalidate();
    await MustDeny(inbox);
    session.ChangePrincipal = false;
    session.Account.Invalidate();
    if ((await inbox.ListAsync(default)).Count != 2 || session.Refreshes != 3)
        throw new Exception("Refresh failed");
    Console.WriteLine("PASS bound session, v1 capabilities, visible conversations and principal check on refresh");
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
var view = new MainView { Messages = inbox };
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
void Tap(Control control, bool drain = true)
{
    var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
    if (point.X is < 0 or >= 360 || point.Y is < 0 or >= 640 || control.Bounds.Height < 30)
        throw new Exception("Outside mobile viewport: " + control.Name);
    window.MouseDown(point, MouseButton.Left);
    window.MouseUp(point, MouseButton.Left);
    if (drain) Dispatcher.UIThread.RunJobs();
}
void Open()
{
    Button? More() => Find<Button>().FirstOrDefault(x => AutomationProperties.GetName(x) == "Mais opções");
    Until(() => More() != null && !view.Dialogs.IsOpen, "Explorer");
    Tap(More()!);
    TextBlock? Entry() => Find<TextBlock>().FirstOrDefault(x => x.Text == "Mensagens");
    Until(() => Entry() != null, "menu");
    Tap(Entry()!.FindAncestorOfType<Button>()!);
    TextBlock? Choice() => Find<TextBlock>().FirstOrDefault(x => x.Text == "Equipe");
    Until(() => Choice() != null, "authorized list");
    if (Find<TextBlock>().Any(x => x.Text == "Private")) throw new Exception("Unrelated conversation");
    Tap(Choice()!.FindAncestorOfType<Button>()!);
    Until(() => Find<Button>().Any(x => x.Name == "MessageSend"), "conversation");
}

Open();
Until(() => Named<TextBox>("MessageDraft").IsEnabled, "selected conversation");
var rows = Named<StackPanel>("MessageHistory");
if (history)
{
    var refresh = Named<Button>("MessageRefresh");
    void CheckHistory(int count, string label)
    {
        Until(() => refresh.IsEnabled, "history batch");
        var status = count < 401 ? "Há mais mensagens no histórico." : "Conversa atualizada";
        if (Named<TextBlock>("MessageStatus").Text != status) throw new Exception("Unexpected read state");
        if (rows.Children.Count != count || refresh.Content?.ToString() != label)
            throw new Exception($"History at {count}: {rows.Children.Count}, {refresh.Content}");
        for (int i = 0; i < count; i++)
        {
            string expected = i == 0 ? "mensagem da equipe" : $"linha {i + 1}";
            if (rows.Children[i] is not TextBlock row || row.Text?.EndsWith(" · " + expected, StringComparison.Ordinal) != true)
                throw new Exception($"History order at {i + 1}");
        }
    }

    CheckHistory(200, "Carregar mais");
    Tap(refresh, drain: false);
    if (refresh.IsEnabled) throw new Exception("Expected a read in progress");
    Tap(refresh);
    CheckHistory(400, "Carregar mais");
    Tap(refresh);
    CheckHistory(401, "Atualizar");
    // A loopback request may complete before MouseUp returns. Observe the transition itself.
    var started = false;
    var readState = Named<TextBlock>("MessageStatus");
    readState.PropertyChanged += (_, change) =>
    {
        if (change.Property == TextBlock.TextProperty && readState.Text == "Buscando mensagens…") started = true;
    };
    Tap(refresh);
    Until(() => started, "final refresh started");
    CheckHistory(401, "Atualizar");
    window.Close();
    Console.WriteLine("PASS history 200/400/401/401, ordered, overlapping tap and final refresh");
    return;
}
if (rows.Children.Count != 1 || !((TextBlock)rows.Children[0]).Text!.EndsWith(" · mensagem da equipe"))
    throw new Exception("Wrong selection");
Tap(Named<TextBox>("MessageDraft"));
window.KeyTextInput("resposta do Numa");
Until(() => Named<Button>("MessageSend").IsEnabled, "input");
Tap(Named<Button>("MessageSend"));
Until(() => rows.Children.Count == 2 && Named<TextBlock>("MessageStatus").Text == "Gravada no servidor", "commit");
inbox.Dispose();
Until(() => !view.Dialogs.IsOpen, "session teardown");
session.Account.SignOutAsync(default).GetAwaiter().GetResult();
window.Close();
Console.WriteLine("PASS authorized selection, real message and closing the panel on logout");
