using System.Text.Json.Nodes;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using static Institution.Android.Ui;

namespace Institution.Android;

public abstract class Screen(MainActivity a)
{
    protected MainActivity A { get; } = a;
    public abstract string Title { get; }
    public abstract View Build();
    /// <summary>Re-renders from the server (event-driven); default rebuilds the view.</summary>
    public virtual void OnEvent(JsonObject e) { }
    public virtual void OnShown() { }
    public virtual void OnHidden() { }
}

[Activity(Label = "Instituição", MainLauncher = true, Exported = true, WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = global::Android.Content.PM.ConfigChanges.Orientation | global::Android.Content.PM.ConfigChanges.ScreenSize | global::Android.Content.PM.ConfigChanges.UiMode)]
public class MainActivity : Activity
{
    public Api Api { get; private set; } = new("http://127.0.0.1:8740", null);
    public ReadCache Cache { get; private set; } = null!;
    public bool IsOwner { get; private set; } = true;
    public string Me { get; private set; } = "";
    private readonly Dictionary<int, Stack<Screen>> _stacks = new();
    private int _tab;
    private bool _wide;

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        if ((newConfig.ScreenWidthDp >= 840) != _wide) Recreate(); // switch between rail and bottom bar
    }
    private FrameLayout _content = null!;
    private TextView _title = null!, _status = null!;
    private LinearLayout _nav = null!, _root = null!;
    private ImageButton _back = null!;
    private CancellationTokenSource? _live;
    private long _cursor = -1;
    private readonly string[] _tabs = ["Sede", "Mensagens", "Trabalho", "Recursos", "Gestão"];
    public Action<int, Result, Intent?>? PendingResult;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        P = Palette.For(this);
        Cache = new ReadCache(this);
        Window!.SetStatusBarColor(P.Bg); Window.SetNavigationBarColor(P.Surface);
        _root = Col(this); _root.SetBackgroundColor(P.Bg);
        _root.SetFitsSystemWindows(true);
        var bar = Row(this); bar.SetGravity(GravityFlags.CenterVertical); bar.SetPadding(Dp(this, 4), Dp(this, 6), Dp(this, 12), Dp(this, 2));
        _back = new ImageButton(this); _back.SetImageResource(global::Android.Resource.Drawable.IcMenuRevert); _back.SetBackgroundColor(Color.Transparent); _back.SetColorFilter(P.Fg);
        _back.ContentDescription = "Voltar"; _back.Click += (_, _) => GoBack();
        bar.AddView(_back, new LinearLayout.LayoutParams(Dp(this, 44), Dp(this, 44)));
        var titles = Col(this); titles.SetPadding(Dp(this, 12), 0, 0, 0);
        _title = Text(this, "", 20, bold: true, maxLines: 1); _status = Text(this, "", 12, muted: true, maxLines: 1);
        titles.AddView(_title); titles.AddView(_status);
        bar.AddView(titles, Weight());
        // Wide windows (>= 840 dp, Android "expanded" class) get a side rail; narrow ones keep the bottom bar.
        _wide = Resources!.Configuration!.ScreenWidthDp >= 840;
        var main = _wide ? Col(this) : _root;
        main.AddView(bar, Wide());
        _content = new FrameLayout(this);
        main.AddView(_content, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        _nav = _wide ? Col(this) : Row(this); _nav.SetBackgroundColor(P.Surface);
        if (_wide) _nav.SetPadding(Dp(this, 8), Dp(this, 16), Dp(this, 8), Dp(this, 8));
        for (var i = 0; i < _tabs.Length; i++)
        {
            var idx = i;
            var b = Text(this, _tabs[i], 13, bold: false); b.Gravity = GravityFlags.Center; b.SetPadding(Dp(this, 2), Dp(this, 14), Dp(this, 2), Dp(this, 14));
            // One line always: on narrow screens the label shrinks instead of wrapping ("Mensagen/s").
            b.SetMaxLines(1); b.SetAutoSizeTextTypeUniformWithConfiguration(9, 13, 1, (int)global::Android.Util.ComplexUnitType.Sp);
            b.Clickable = true; b.Click += (_, _) => SwitchTab(idx); Ripple(this, b);
            if (_wide) { b.Gravity = GravityFlags.CenterVertical | GravityFlags.Start; b.SetPadding(Dp(this, 16), Dp(this, 14), Dp(this, 16), Dp(this, 14)); b.TextSize = 15; b.SetAutoSizeTextTypeWithDefaults(global::Android.Widget.AutoSizeTextType.None); _nav.AddView(b, Wide()); }
            else _nav.AddView(b, Weight());
        }
        if (_wide)
        {
            _root.Orientation = global::Android.Widget.Orientation.Horizontal;
            _root.AddView(_nav, new LinearLayout.LayoutParams(Dp(this, 220), ViewGroup.LayoutParams.MatchParent));
            var sep = new View(this); sep.SetBackgroundColor(P.Line); _root.AddView(sep, new LinearLayout.LayoutParams(Math.Max(1, Dp(this, 0.7f)), ViewGroup.LayoutParams.MatchParent));
            _root.AddView(main, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1));
        }
        else { _root.AddView(Divider(this)); _root.AddView(_nav, Wide()); }
        SetContentView(_root);
        // Dark icons on the light palette, light icons on the dark one: status bar always readable.
        var night = (Resources!.Configuration!.UiMode & global::Android.Content.Res.UiMode.NightMask) == global::Android.Content.Res.UiMode.NightYes;
        Window.InsetsController?.SetSystemBarsAppearance(night ? 0 : (int)(global::Android.Views.WindowInsetsControllerAppearance.LightStatusBars | global::Android.Views.WindowInsetsControllerAppearance.LightNavigationBars),
            (int)(global::Android.Views.WindowInsetsControllerAppearance.LightStatusBars | global::Android.Views.WindowInsetsControllerAppearance.LightNavigationBars));

        var (server, token) = SecureStore.Load(this);
        if (server != null && token != null) { Api = new Api(server, token); StartSession(); }
        else ShowSetup(server);
    }

    public void ShowSetup(string? server)
    {
        _nav.Visibility = ViewStates.Gone; _back.Visibility = ViewStates.Gone;
        _stacks.Clear();
        Show(new SetupScreen(this, server));
    }

    public void ShowSetupStep(Screen s) => Show(s);

    public void SignedIn(string server, string token)
    {
        SecureStore.Save(this, server, token);
        Api = new Api(server, token);
        Cache.Clear();
        StartSession();
    }

    private async void StartSession()
    {
        _nav.Visibility = ViewStates.Visible;
        _stacks.Clear();
        for (var i = 0; i < _tabs.Length; i++) _stacks[i] = new Stack<Screen>();
        _stacks[0].Push(new SedeScreen(this, null));
        _stacks[1].Push(new ConversationsScreen(this));
        _stacks[2].Push(new WorkScreen(this));
        _stacks[3].Push(new ResourcesScreen(this));
        _stacks[4].Push(new ManagementScreen(this));
        try
        {
            var who = await Api.Send(new HttpRequestMessage(HttpMethod.Get, Api.BaseUrl + "/api/v1/whoami") { Headers = { Authorization = new("Bearer", Api.Token) } });
            IsOwner = who?["is_owner"]?.GetValue<bool>() ?? false; Me = S(who, "you");
            Cache.Put("whoami", who);
        }
        catch (ApiException ex) when (ex.Code == "unauthenticated") { SecureStore.ClearToken(this); Toast(ex.Human); ShowSetup(Api.BaseUrl); return; }
        catch (ApiException) { var c = Cache.Get("whoami"); if (c != null) { IsOwner = c.Value.value?["is_owner"]?.GetValue<bool>() ?? false; Me = S(c.Value.value, "you"); } }
        SwitchTab(_tab);
        StartLive();
    }

    public void SwitchTab(int i)
    {
        if (!_stacks.ContainsKey(i)) return;
        CurrentScreen?.OnHidden();
        _tab = i;
        for (var k = 0; k < _nav.ChildCount; k++) { var t = (TextView)_nav.GetChildAt(k)!; t.SetTextColor(k == i ? P.Accent : P.Muted); t.SetTypeface(null, k == i ? TypefaceStyle.Bold : TypefaceStyle.Normal); }
        Render();
    }

    public Screen? CurrentScreen => _stacks.TryGetValue(_tab, out var s) && s.Count > 0 ? s.Peek() : null;

    public void Push(Screen s) { CurrentScreen?.OnHidden(); _stacks[_tab].Push(s); Render(); }
    public void GoBack()
    {
        if (_stacks.TryGetValue(_tab, out var s) && s.Count > 1) { s.Pop().OnHidden(); Render(); }
    }
    private void Show(Screen s) { _content.RemoveAllViews(); _title.Text = s.Title; _content.AddView(s.Build()); s.OnShown(); }
    public void Render()
    {
        var s = CurrentScreen; if (s == null) return;
        _back.Visibility = _stacks[_tab].Count > 1 ? ViewStates.Visible : ViewStates.Gone;
        Show(s);
    }
    public void SetTitle(string t) => _title.Text = t;

    public override void OnBackPressed()
    {
        if (_stacks.TryGetValue(_tab, out var s) && s.Count > 1) GoBack();
        else base.OnBackPressed();
    }

    public void SetStatus(string text, bool warn = false) { _status.Text = text; _status.SetTextColor(warn ? P.Warn : P.Muted); }
    public void Toast(string msg) => global::Android.Widget.Toast.MakeText(this, msg, ToastLength.Long)!.Show();

    /// <summary>Read with cache fallback: shows "offline · updated at" instead of failing when the server is unreachable.</summary>
    public async Task<JsonNode?> Load(string cmd, JsonObject? args = null)
    {
        var key = cmd + (args?.ToJsonString() ?? "");
        try
        {
            var r = await Api.Cmd(cmd, args);
            Cache.Put(key, r);
            SetStatus(ServerLabel());
            return r;
        }
        catch (ApiException ex) when (ex.Offline)
        {
            var c = Cache.Get(key);
            SetStatus(c == null ? "offline · sem dados salvos" : $"offline · dados de {c.Value.at.ToLocalTime():dd/MM HH:mm}", true);
            return c?.value;
        }
        catch (ApiException ex) when (ex.Code == "unauthenticated") { SecureStore.ClearToken(this); Toast(ex.Human); ShowSetup(Api.BaseUrl); return null; }
    }

    private string ServerLabel() => new Uri(Api.BaseUrl).Host + " · conectado";

    /// <summary>Runs a mutation; only reports success after the server committed. Errors are shown, never hidden.</summary>
    public async Task<JsonNode?> Do(string cmd, JsonObject args, string? ok = null)
    {
        try
        {
            var r = await Api.Cmd(cmd, args);
            if (ok != null) Toast(ok);
            return r;
        }
        catch (ApiException ex)
        {
            if (ex.Code == "approval_required") Toast("Requer aprovação: pedido " + ex.Extra?["approval_id"] + " criado em Gestão.");
            else Toast(ex.Offline ? "Sem conexão: nada foi alterado. Tente de novo." : ex.Human);
            return null;
        }
    }

    // ---------- Live updates: long-poll; coalesced; stops when the activity is not visible ----------
    protected override void OnResume() { base.OnResume(); if (Api.Token != null && _stacks.Count > 0) StartLive(); }
    protected override void OnPause() { base.OnPause(); _live?.Cancel(); _live = null; }

    private void StartLive()
    {
        if (_live != null) return;
        var cts = _live = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            var backoff = 1;
            var pending = false;
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var (events, cursor) = await Api.Events(_cursor, cts.Token);
                    _cursor = cursor; backoff = 1;
                    if (events.Count > 0 && !pending)
                    {
                        pending = true;
                        await Task.Delay(400, cts.Token); // coalesce bursts
                        pending = false;
                        RunOnUiThread(() =>
                        {
                            SetStatus(ServerLabel());
                            foreach (var e in events.OfType<JsonObject>()) CurrentScreen?.OnEvent(e);
                        });
                    }
                }
                catch (System.OperationCanceledException) { return; }
                catch (ApiException ex)
                {
                    RunOnUiThread(() => SetStatus(ex.Offline ? "offline · tentando reconectar" : "erro: " + ex.Human, true));
                    try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(60, backoff *= 2)), cts.Token); } catch { return; }
                }
            }
        });
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        PendingResult?.Invoke(requestCode, resultCode, data);
        PendingResult = null;
    }

    // ---------- Dialog helpers ----------
    public void Form(string title, (string key, string hint, string? value, bool multi)[] fields, Func<Dictionary<string, string>, Task> submit, string ok = "Salvar")
    {
        var col = Col(this, 16);
        var edits = new Dictionary<string, EditText>();
        foreach (var f in fields)
        {
            var label = Text(this, f.hint, 12, muted: true); col.AddView(label);
            var e = Field(this, f.hint, f.value, f.multi, secret: f.key.StartsWith("secret")); edits[f.key] = e; col.AddView(e, Wide());
        }
        var scroll = new ScrollView(this); scroll.AddView(col);
        var d = new AlertDialog.Builder(this).SetTitle(title)!.SetView(scroll)!.SetPositiveButton(ok, (EventHandler<DialogClickEventArgs>?)null)!.SetNegativeButton("Cancelar", (_, _) => { })!.Create()!;
        d.Show();
        d.GetButton((int)DialogButtonType.Positive)!.Click += async (_, _) =>
        {
            var values = edits.ToDictionary(k => k.Key, v => v.Value.Text?.Trim() ?? "");
            d.GetButton((int)DialogButtonType.Positive)!.Enabled = false;
            try { await submit(values); d.Dismiss(); }
            finally { if (d.IsShowing) d.GetButton((int)DialogButtonType.Positive)!.Enabled = true; }
        };
    }

    public void Menu(string title, params (string label, Action act)[] items)
        => new AlertDialog.Builder(this).SetTitle(title)!.SetItems(items.Select(i => i.label).ToArray(), (_, e) => items[e.Which].act())!.Show();

    public void Confirm(string title, string message, Action yes, string ok = "Confirmar")
        => new AlertDialog.Builder(this).SetTitle(title)!.SetMessage(message)!.SetPositiveButton(ok, (_, _) => yes())!.SetNegativeButton("Cancelar", (_, _) => { })!.Show();

    public void PickMany(string title, (string id, string label)[] options, Action<List<string>> done)
    {
        var checkedItems = new bool[options.Length];
        new AlertDialog.Builder(this).SetTitle(title)!
            .SetMultiChoiceItems(options.Select(o => o.label).ToArray(), checkedItems, (_, e) => checkedItems[e.Which] = e.IsChecked)!
            .SetPositiveButton("OK", (_, _) => done(options.Where((o, i) => checkedItems[i]).Select(o => o.id).ToList()))!.SetNegativeButton("Cancelar", (_, _) => { })!.Show();
    }

    public void PickOne(string title, (string id, string label)[] options, Action<string> done)
        => new AlertDialog.Builder(this).SetTitle(title)!.SetItems(options.Select(o => o.label).ToArray(), (_, e) => done(options[e.Which].id))!.Show();
}
