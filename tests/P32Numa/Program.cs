using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using System.Text.Json.Nodes;

var input = JsonNode.Parse(Console.In.ReadToEnd())!;
AppBuilder.Configure<Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
Application.Current!.Styles.Add(new FluentTheme());
LabPeer.Run(input, command =>
{
    var id = input["conversation"]!.GetValue<string>();
    var keys = new List<string>();
    var receipts = new List<JsonNode?>();
    int? denial = null;
    async Task<JsonNode?> Transport(string name, JsonObject args, string? key = null)
    {
        JsonNode? result;
        try { result = await command(name, args, key); }
        catch (HttpRequestException ex) when (name == "messages.list")
        {
            denial = (int?)ex.StatusCode;
            throw;
        }
        if (name == "messages.send")
        {
            keys.Add(key!);
            receipts.Add(result);
            if (keys.Count == 1) throw new TaskCanceledException("Simulated missing acknowledgement");
        }
        return result;
    }

    var pane = new ConversationPane(id, Transport);
    var window = new Window { Width = 320, Height = 480, Content = pane };
    void Until(Func<bool> done)
    {
        var deadline = Environment.TickCount64 + 6000;
        do
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            if (done()) return;
            Thread.Sleep(5);
        } while (Environment.TickCount64 < deadline);
        throw new Exception($"Unexpected UI state: {pane.Status.Text}, rows={pane.History.Children.Count}");
    }
    void Tap(Control control)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        if (point.X is < 0 or >= 320 || point.Y is < 0 or >= 480 || control.Bounds.Height < 48)
            throw new Exception("Composer outside narrow viewport");
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
    void CheckRows(int count)
    {
        Until(() => pane.Send.IsEnabled && pane.History.Children.Count == count);
        var texts = pane.History.Children.Cast<TextBlock>().Select(t => t.Text!).ToArray();
        var expected = input["history"]!.AsArray().Select(m => $"{m!["sender_name"] ?? m["sender_id"]} · {m["body"]}");
        if (!texts.Take(2).SequenceEqual(expected) || (count == 3 && !texts.Last().EndsWith(" · synthetic reply")))
            throw new Exception("Unexpected conversation on screen");
    }

    window.Show();
    if (input["denied"] is { } expected)
    {
        Until(() => pane.Status.Text == "Não foi possível abrir a conversa.");
        if (denial != expected.GetValue<int>() || pane.Send.IsEnabled || pane.History.Children.Count != 0 || keys.Count != 0)
            throw new Exception("Denied pane must stay empty with send disabled");
        window.Close();
        Console.WriteLine("denied");
        return Task.CompletedTask;
    }
    CheckRows(2);
    Tap(pane.Draft);
    window.KeyTextInput("synthetic reply");
    Tap(pane.Send);
    Until(() => pane.Send.IsEnabled && pane.Status.Text!.StartsWith("Sem confirmação"));
    if (pane.Draft.Text != "synthetic reply") throw new Exception("Lost unconfirmed draft");
    Tap(pane.Send);
    CheckRows(3);
    if (!string.IsNullOrEmpty(pane.Draft.Text) || pane.Status.Text != "Gravada no servidor" ||
        keys.Count != 2 || string.IsNullOrEmpty(keys[0]) || keys[0] != keys[1] || !JsonNode.DeepEquals(receipts[0], receipts[1]))
        throw new Exception("Invalid retry confirmation");
    window.Content = pane = new ConversationPane(id, Transport);
    CheckRows(3);
    window.Close();
    Console.WriteLine(receipts[1]!.ToJsonString());
    return Task.CompletedTask;
}).GetAwaiter().GetResult();
