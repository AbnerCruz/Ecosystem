using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Client.Views;
using Lunet.Host;

namespace Lunet.Tests;

/// <summary>ADR 0013 / DEC-0068: the one Avalonia shell (Lunet.Client) — navigation, game session, tokens and the real UI headless.</summary>
public sealed class LunetClientTests
{
    private const string RedGame = """
        using Lunet; using Lunet.Graphics;
        public sealed class G : Game
        {
            public int Frames;
            protected override void Update(GameTime time) => Frames++;
            protected override void Draw(GameTime time) => GraphicsDevice.Clear(new Color(255, 0, 0));
        }
        """;

    private static string NewRoot() => Path.Combine(Path.GetTempPath(), "lunet-client-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void ShellState_BackClosesPanelThenLeavesWorkspaceThenIsNotConsumed()
    {
        var s = new ShellState();
        s.OpenProject("A");
        s.ShowPanel(SupportPanel.Console);
        Assert.True(s.Back());
        Assert.Equal(SupportPanel.None, s.Panel);
        Assert.Equal(ShellLevel.Workspace, s.Level);
        Assert.True(s.Back());
        Assert.Equal(ShellLevel.Home, s.Level);
        Assert.False(s.Back());
    }

    [Fact]
    public void ShellState_AiOpensCompactAndBackReducesBeforeClosing()
    {
        var s = new ShellState();
        s.OpenProject("A");
        Assert.False(s.ToggleAiSize());
        s.ShowPanel(SupportPanel.Ai);
        Assert.False(s.AiExpanded);
        Assert.True(s.ToggleAiSize());
        Assert.True(s.AiExpanded);
        Assert.True(s.Back());
        Assert.Equal(SupportPanel.Ai, s.Panel);
        Assert.False(s.AiExpanded);
        Assert.True(s.Back());
        Assert.Equal(SupportPanel.None, s.Panel);
        s.ShowPanel(SupportPanel.Ai);
        s.ToggleAiSize();
        s.ShowPanel(SupportPanel.Problems);
        s.ShowPanel(SupportPanel.Ai);
        Assert.False(s.AiExpanded);
    }

    [Fact]
    public void ShellState_RemembersTheTabOfEachGame()
    {
        var s = new ShellState();
        s.OpenProject("A"); s.SelectTab(WorkspaceTab.Map);
        s.OpenProject("B"); Assert.Equal(WorkspaceTab.Code, s.Tab); s.SelectTab(WorkspaceTab.Sound);
        s.GoHome();
        s.OpenProject("A");
        Assert.Equal(WorkspaceTab.Map, s.Tab);
        s.OpenProject("B");
        Assert.Equal(WorkspaceTab.Sound, s.Tab);
    }

    [Fact]
    public void ShellState_ExpandedWidthPutsCodeAndGameSideBySide()
    {
        var s = new ShellState();
        s.OpenProject("A");
        Assert.False(s.Resize(412));
        Assert.False(s.CodeAndGameSideBySide);
        Assert.True(s.Resize(ShellState.ExpandedMinWidth));
        Assert.True(s.CodeAndGameSideBySide);
        s.SelectTab(WorkspaceTab.Art);
        Assert.False(s.CodeAndGameSideBySide);
        Assert.True(s.Resize(ShellState.ExpandedMinWidth, ShellState.ShortHeightMax));
        Assert.True(s.ShortHeight);
        Assert.True(s.SupportBeside(900, 400));
    }

    [Fact]
    public void GameSession_PausesStepsExactlyOneFrameAndScalesTime()
    {
        var root = NewRoot();
        try
        {
            var workspace = new WorkspaceSession(root);
            var project = workspace.Create("Passo");
            workspace.Write(project.Manifest.EntryPoint, RedGame);
            using var session = new GameSession(workspace);
            Assert.True(session.Run(64, 64));
            Assert.Equal(GameState.Running, session.State);
            Assert.True(session.Tick(1 / 60.0));
            Assert.Equal(new Lunet.Graphics.Color(255, 0, 0), session.Game!.Screen.ScreenPixel(32, 32));

            session.TogglePause();
            Assert.False(session.Tick(1 / 60.0));
            var frames = session.FramesRendered;
            Assert.True(session.Step());
            Assert.Equal(frames + 1, session.FramesRendered);
            Assert.Equal(GameState.Paused, session.State);

            session.SetSpeed(0.25);
            Assert.Equal(0.25, session.Speed);
            Assert.Throws<ArgumentOutOfRangeException>(() => session.SetSpeed(3));
            session.Stop();
            Assert.Equal(GameState.Stopped, session.State);
            Assert.Null(session.Game);
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void GameSession_ReportsCompileProblemsInsteadOfRunning()
    {
        var root = NewRoot();
        try
        {
            var workspace = new WorkspaceSession(root);
            var project = workspace.Create("Quebrado");
            workspace.Write(project.Manifest.EntryPoint, "class X { void M() { int a = ; } }");
            using var session = new GameSession(workspace);
            Assert.False(session.Run(64, 64));
            Assert.Equal(GameState.CompileErrors, session.State);
            Assert.Contains(session.Problems, p => p.Id.Contains("CS1525") || p.ToString().Contains("CS1525"));
        }
        finally { TempDirectory.Delete(root); }
    }

    [Theory]
    [InlineData("Game.cs", WorkspaceTab.Code)]
    [InlineData("lunet.json", WorkspaceTab.Code)]
    [InlineData("Assets/heroi.sprite.json", WorkspaceTab.Art)]
    [InlineData("Assets/fase1.tilemap.json", WorkspaceTab.Map)]
    [InlineData("Content/Audio/beep.wav", WorkspaceTab.Sound)]
    [InlineData("Assets/tema.song.json", WorkspaceTab.Sound)]
    [InlineData("Notes/ideias.md", WorkspaceTab.Notes)]
    public void ProjectFiles_PutsEachFileInItsTab(string path, WorkspaceTab tab)
    {
        foreach (var t in Enum.GetValues<WorkspaceTab>().Where(t => t != WorkspaceTab.Game))
            Assert.Equal(t == tab, ProjectFiles.For(t, [path]).Count == 1);
    }

    [Fact]
    public void Tokens_TextPairsMeetAA()
    {
        foreach (var bg in new[] { LunetTokens.Color.Background, LunetTokens.Color.Surface, LunetTokens.Color.SurfaceRaised })
        foreach (var fg in new[] { LunetTokens.Color.TextPrimary, LunetTokens.Color.TextSecondary, LunetTokens.Color.TextTertiary, LunetTokens.Color.Primary, LunetTokens.Color.Info, LunetTokens.Color.Danger, LunetTokens.Color.Success, LunetTokens.Color.Warning, LunetTokens.Color.Code })
            Assert.True(LunetTokens.Contrast(fg, bg) >= 4.5, $"{fg} sobre {bg}: {LunetTokens.Contrast(fg, bg):0.00}");
        // White on the solid of the main action, and on the blue solid (§1.1).
        Assert.True(LunetTokens.Contrast(LunetTokens.Color.OnAccent, LunetTokens.Color.Accent) >= 4.5);
        Assert.True(LunetTokens.Contrast("#FFFFFF", LunetTokens.Color.InfoSolid) >= 4.5);
    }

    /// <summary>
    /// D6 (design study 25/11): tonal surfaces step up in light from the app background to the sheets, the keyboard keys
    /// sit above their deck with modifiers between, and the text tokens stay AA on every one of them.
    /// </summary>
    [Fact]
    public void Tokens_TonalSurfacesStepUpAndKeepTextAA()
    {
        static double L(string hex) => LunetTokens.Contrast(hex, "#000000");
        string[] ladder = [LunetTokens.Color.Background, LunetTokens.Color.BackgroundSubtle, LunetTokens.Color.Surface,
            LunetTokens.Color.SurfaceRaised, LunetTokens.Color.SurfaceOverlay];
        for (int i = 1; i < ladder.Length; i++)
            Assert.True(L(ladder[i]) > L(ladder[i - 1]), $"{ladder[i]} deveria ser mais claro que {ladder[i - 1]}");
        Assert.True(L(LunetTokens.Color.KeyboardDeck) < L(LunetTokens.Color.KeyModifier));
        Assert.True(L(LunetTokens.Color.KeyModifier) < L(LunetTokens.Color.Key));
        Assert.True(L(LunetTokens.Color.Key) < L(LunetTokens.Color.KeyPressed));

        string[] surfaces = [.. ladder, LunetTokens.Color.Key, LunetTokens.Color.KeyModifier, LunetTokens.Color.KeyPressed];
        foreach (var bg in surfaces)
        foreach (var fg in new[] { LunetTokens.Color.TextPrimary, LunetTokens.Color.TextSecondary, LunetTokens.Color.Primary, LunetTokens.Color.Code })
            Assert.True(LunetTokens.Contrast(fg, bg) >= 4.5, $"{fg} sobre {bg}: {LunetTokens.Contrast(fg, bg):0.00}");
        // Tertiary text (captions, hints) stays AA up to the overlay sheets.
        foreach (var bg in ladder)
            Assert.True(LunetTokens.Contrast(LunetTokens.Color.TextTertiary, bg) >= 4.5, $"terciário sobre {bg}: {LunetTokens.Contrast(LunetTokens.Color.TextTertiary, bg):0.00}");
    }

    /// <summary>APCA (SAPC 0.0.98G) for light text on dark, as the visual language requires (§11).</summary>
    private static double Apca(string text, string background)
    {
        static double Y(string hex)
        {
            var c = Avalonia.Media.Color.Parse(hex);
            return 0.2126729 * Math.Pow(c.R / 255.0, 2.4) + 0.7151522 * Math.Pow(c.G / 255.0, 2.4) + 0.0721750 * Math.Pow(c.B / 255.0, 2.4);
        }
        double t = Y(text), b = Y(background);
        t = t > 0.022 ? t : t + Math.Pow(0.022 - t, 1.414);
        b = b > 0.022 ? b : b + Math.Pow(0.022 - b, 1.414);
        var s = (Math.Pow(b, 0.65) - Math.Pow(t, 0.62)) * 1.14;
        return s > -0.1 ? 0 : -(s + 0.027) * 100;
    }

    [Fact]
    public void Tokens_MeetTheApcaFloorsOfTheVisualLanguage()
    {
        foreach (var bg in new[] { LunetTokens.Color.Background, LunetTokens.Color.Surface })
        {
            Assert.True(Apca(LunetTokens.Color.TextPrimary, bg) >= 75, $"texto principal Lc {Apca(LunetTokens.Color.TextPrimary, bg):0}");
            Assert.True(Apca(LunetTokens.Color.TextSecondary, bg) >= 60, $"texto secundário Lc {Apca(LunetTokens.Color.TextSecondary, bg):0}");
            Assert.True(Apca(LunetTokens.Color.TextTertiary, bg) >= 43, $"texto terciário Lc {Apca(LunetTokens.Color.TextTertiary, bg):0}");
        }
    }

    [Fact]
    public void Motion_EntriesSettleVisible_AndReduceMotionSkipsThem()
    {
        UiSession.Run(() =>
        {
            var page = Lunet.Client.Ui.LunetUi.Enter(new Border { Width = 10, Height = 10 }, 24, TimeSpan.FromMilliseconds(1));
            Assert.Equal(0, page.Opacity);                                       // starts hidden, below its place
            var window = new Window { Width = 100, Height = 100, Content = page };
            window.Show();
            // Settles visible: with the render clock (a frame), or by the safety that drops the transition after its time.
            for (var i = 0; i < 100 && page.Opacity < 1; i++)
            {
                Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(5);
            }
            Assert.Equal(1, page.Opacity, 2);
            Lunet.Client.Ui.LunetUi.ReduceMotion = true;
            try { Assert.Equal(1, Lunet.Client.Ui.LunetUi.Enter(new Border()).Opacity); }
            finally { Lunet.Client.Ui.LunetUi.ReduceMotion = false; }
            window.Close();
        });
    }

    /// <summary>The Lunet copy of the tokens matches docs/design/tokens.json, the single authority (NN-001, DEC-0069).</summary>
    [Fact]
    public void Tokens_MatchTheEcosystemVisualLanguage()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "design", "tokens.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "docs", "design", "tokens.json")));
        var root = json.RootElement;
        Assert.Equal(LunetTokens.LanguageVersion, root.GetProperty("version").GetString());
        var ink = root.GetProperty("color").GetProperty("ink");
        var lunet = new[] { LunetTokens.Ink.I1, LunetTokens.Ink.I2, LunetTokens.Ink.I3, LunetTokens.Ink.I4, LunetTokens.Ink.I5, LunetTokens.Ink.I6,
            LunetTokens.Ink.I7, LunetTokens.Ink.I8, LunetTokens.Ink.I9, LunetTokens.Ink.I10, LunetTokens.Ink.I11, LunetTokens.Ink.I12 };
        for (var i = 0; i < 12; i++) Assert.Equal(ink.GetProperty((i + 1).ToString()).GetString(), lunet[i], ignoreCase: true);
        var violet = root.GetProperty("color").GetProperty("violet");
        Assert.Equal(LunetTokens.Color.Accent, violet.GetProperty("9").GetString(), ignoreCase: true);
        Assert.Equal(LunetTokens.Color.Primary, violet.GetProperty("11").GetString(), ignoreCase: true);
        Assert.Equal(LunetTokens.Color.Info, root.GetProperty("color").GetProperty("blue").GetProperty("11").GetString(), ignoreCase: true);
        var radius = root.GetProperty("radius");
        Assert.Equal(LunetTokens.Radius.M, radius.GetProperty("m").GetDouble());
        Assert.Equal(LunetTokens.Radius.L, radius.GetProperty("l").GetDouble());
        Assert.Equal(LunetTokens.Radius.Xl, radius.GetProperty("xl").GetDouble());
        Assert.Equal(LunetTokens.MinTouch, root.GetProperty("size").GetProperty("touch").GetDouble());
        Assert.Equal("violet", root.GetProperty("productAccent").GetProperty("lunet2d").GetString());
    }

    [Fact]
    public void Shell_CreateEditRunShowsTheGameAndSavesVerified_WithoutAnyDialog()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Empty(shell.Home.Shown);

                shell.CreateProject();
                Assert.Equal(ShellLevel.Workspace, shell.State.Level);
                Assert.Equal(ShellLayout.Compact, shell.State.Layout);
                var entry = shell.Workspace.Project!.Manifest.EntryPoint;
                Assert.Equal(entry, shell.WorkspaceView.Code.OpenPath);

                shell.WorkspaceView.Code.Surface.Text = RedGame;
                shell.RunGame();
                Assert.Equal(GameState.Running, shell.Game.State);
                Assert.Equal(WorkspaceTab.Game, shell.State.Tab);
                Assert.Equal(RedGame, File.ReadAllText(Path.Combine(shell.Workspace.Project.Directory, entry)));
                for (int i = 0; i < 3; i++) shell.TickGame(1 / 60.0);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var frame = window.CaptureRenderedFrame()!;
                Assert.True(CountRed(frame) > 1000, "the running game is visible in the Jogo tab");

                Assert.Empty(window.GetVisualDescendants().OfType<Window>());
                Assert.True(shell.State.Back()); // Back first returns to the tab before Rodar (Código)
                Assert.Equal(WorkspaceTab.Code, shell.State.Tab);
                Assert.Equal(ShellLevel.Workspace, shell.State.Level);
                Assert.True(shell.State.Back());
                Assert.Equal(ShellLevel.Home, shell.State.Level);
                Assert.Equal(GameState.Stopped, shell.Game.State);
                Assert.Single(shell.Home.Shown);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Shell_WideWindowOpensFullPreview_AndCompileErrorsOpenProblems()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 1280, Height = 800, Content = shell };
                window.Show();
                shell.CreateProject();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(shell.State.CodeAndGameSideBySide);

                shell.WorkspaceView.Code.Surface.Text = RedGame;
                shell.RunGame();
                shell.TickGame(1 / 60.0);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(WorkspaceTab.Game, shell.State.Tab);
                Assert.True(shell.WorkspaceView.PreviewFull);
                Assert.False(shell.WorkspaceView.Code.IsAttachedToVisualTree());
                Assert.True(shell.WorkspaceView.Game.IsEffectivelyVisible);
                Assert.True(shell.Back());

                shell.WorkspaceView.Code.Surface.Text = "class X { void M() { int a = ; } }";
                shell.RunGame();
                Assert.Equal(GameState.CompileErrors, shell.Game.State);
                Assert.Equal(SupportPanel.Problems, shell.State.Panel);
                Assert.True(shell.WorkspaceView.Support.IsEffectivelyVisible);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Theory]
    [InlineData(915, double.NaN, false, 0)]       // keyboard closed
    [InlineData(915, 600, true, 0)]               // Android ≤ 14, adjustResize: the system already shrank the window
    [InlineData(915, 600, false, 315)]            // Android 15+, edge-to-edge: the shell leaves the keyboard's height
    [InlineData(915, 1000, false, 0)]             // keyboard below the window (rotating): nothing covered
    public void KeyboardFit_CoversOnlyAnEdgeToEdgeWindow(double window, double keyboardTop, bool shrinks, double expected) =>
        Assert.Equal(expected, KeyboardFit.Cover(window, keyboardTop, shrinks));

    [Theory]
    [InlineData(0, 0, SwipeDirection.None)]
    [InlineData(10, -12, SwipeDirection.None)]
    [InlineData(0, -30, SwipeDirection.Up)]
    [InlineData(4, 25, SwipeDirection.Down)]
    [InlineData(-40, 10, SwipeDirection.Left)]
    [InlineData(30, -20, SwipeDirection.Right)]
    public void CodeKeys_ResolvesTapsAndSwipes(double dx, double dy, SwipeDirection expected) =>
        Assert.Equal(expected, CodeKeys.Resolve(dx, dy));

    [Fact]
    public void CodeKeys_BarIsTenKeysWithEveryCSharpSymbolOneGestureAway()
    {
        Assert.Equal(10, CodeKeys.Bar.Count);
        var reachable = CodeKeys.Bar.SelectMany(k => Enum.GetValues<SwipeDirection>().Select(k.For)).ToHashSet();
        foreach (var s in new[] { "{", "}", "(", ")", "[", "]", "<", ">", ";", ":", ",", ".", "=", "+", "-", "!", "=>", "\"", "'", "&", "|", "?", "*", "/", "%", "_", CodeKeys.Tab, CodeKeys.Left, CodeKeys.Right, CodeKeys.Up, CodeKeys.Down })
            Assert.Contains(s, reachable);
    }

    [Fact]
    public void CodeKeys_OpeningBraceMakesAnIndentedBlockInOneEdit()
    {
        var text = "    if (x)\n    ";
        var edit = CodeKeys.Apply(text, text.Length, text.Length, "{")!.Value;
        var result = text[..edit.Start] + edit.Insert + text[edit.End..];
        Assert.Equal("    if (x)\n    {\n        \n    }", result);
        Assert.Equal("    if (x)\n    {\n        ".Length, edit.Caret);
    }

    [Fact]
    public void CodeKeys_PairsWrapTheSelectionAndArrowsMove()
    {
        var edit = CodeKeys.Apply("a + b", 0, 5, "(")!.Value;
        Assert.Equal("(a + b)", edit.Insert);
        Assert.Equal(6, edit.Caret);
        Assert.Null(CodeKeys.Apply("abc", 1, 1, CodeKeys.Left));
        const string two = "abcd\nxy\nlonger";
        Assert.Equal(7, CodeKeys.Move(two, 2, CodeKeys.Down));      // column 2 on "xy" → its end
        Assert.Equal(2, CodeKeys.Move(two, 7, CodeKeys.Up));        // back to column 2 of "abcd"
        Assert.Equal(0, CodeKeys.Move(two, 0, CodeKeys.Up));
        Assert.Equal(two.Length, CodeKeys.Move(two, 9, CodeKeys.Down));
    }

    [Fact]
    public void KeyboardLayout_ShiftCapitalizesOnceOrLocksOnDoubleTap()
    {
        var q = KeyboardLayout.Letters[1][0];
        Assert.Equal("q", KeyboardLayout.Typed(q, ShiftState.Off));
        Assert.Equal("Q", KeyboardLayout.Typed(q, ShiftState.Once));
        Assert.Equal(ShiftState.Once, KeyboardLayout.Toggle(ShiftState.Off, TimeSpan.FromSeconds(5)));
        Assert.Equal(ShiftState.Locked, KeyboardLayout.Toggle(ShiftState.Once, TimeSpan.FromMilliseconds(200)));
        Assert.Equal(ShiftState.Off, KeyboardLayout.Toggle(ShiftState.Once, TimeSpan.FromSeconds(1)));
        Assert.Equal(ShiftState.Off, KeyboardLayout.AfterTyping(ShiftState.Once));
        Assert.Equal(ShiftState.Locked, KeyboardLayout.AfterTyping(ShiftState.Locked));
        Assert.Contains("ç", KeyboardLayout.Letters.SelectMany(r => r).Single(k => k.Label == "c").Variants!);
        Assert.Contains("ã", KeyboardLayout.Letters.SelectMany(r => r).Single(k => k.Label == "a").Variants!);
    }

    [Fact]
    public void KeyboardLayout_BackspaceDeletesSelectionCharOrWords_AndEnterKeepsIndentation()
    {
        Assert.Equal(new CodeEdit(1, 3, "", 1), KeyboardLayout.Backspace("abcd", 1, 3));
        Assert.Equal(new CodeEdit(3, 4, "", 3), KeyboardLayout.Backspace("abcd", 4, 4));
        Assert.Null(KeyboardLayout.Backspace("abcd", 0, 0));
        const string line = "var speed = player.Speed";
        var two = KeyboardLayout.Backspace(line, line.Length, line.Length, words: 2)!.Value;
        Assert.Equal("var speed = player", line[..two.Start] + line[two.End..]);
        Assert.Equal(1, KeyboardLayout.GlideWords(-30));
        Assert.Equal(0, KeyboardLayout.GlideWords(5));

        var enter = KeyboardLayout.Enter("    if (x) {", 12, 12);
        Assert.Equal("\n        ", enter.Insert);
        Assert.Equal("\n    ", KeyboardLayout.Enter("    x();", 8, 8).Insert);
        Assert.Equal(5, KeyboardLayout.GlideCursor("abcdefgh", 2, 3 * KeyboardLayout.CursorStep + 1));
        Assert.Equal(0, KeyboardLayout.GlideCursor("abc", 1, -100));
    }

    [Fact]
    public void MethodCatalog_ReadsTheGeneratedApi_SortsAlphabetically_AndAddsTheGamesMembers()
    {
        var catalog = new MethodCatalog();
        Assert.True(catalog.All.Count() > 500, "the generated docs/api/lunet-framework.json is embedded");
        var draw = catalog.All.Single(m => m.Type == "SpriteBatch" && m.Name == "Draw");
        Assert.True(draw.Signatures.Count > 1, "overloads are one entry");
        var tree = catalog.Tree();
        Assert.Equal(tree.Select(n => n.Name).Order(StringComparer.OrdinalIgnoreCase), tree.Select(n => n.Name));
        foreach (var ns in tree)
        {
            Assert.Equal(ns.Types.Select(t => t.Name).Order(StringComparer.OrdinalIgnoreCase), ns.Types.Select(t => t.Name));
            foreach (var t in ns.Types) Assert.Equal(t.Members.Select(m => m.Name).Order(StringComparer.OrdinalIgnoreCase), t.Members.Select(m => m.Name));
        }

        catalog.SetProjectSources([("Game.cs", "public sealed class Hero { public void Jump(float force) {} public int Lives { get; set; } protected override void Update(GameTime t) {} }")]);
        var hero = catalog.Tree().Single(n => n.Name == MethodCatalog.ProjectNamespace).Types.Single(t => t.Name == "Hero");
        Assert.Equal(["Jump", "Lives"], hero.Members.Select(m => m.Name));
    }

    [Fact]
    public void MethodCatalog_RecentAndMostUsedFollowTheirMeaning_AndPersist()
    {
        var root = NewRoot();
        try
        {
            var path = Path.Combine(root, "metodos.json");
            var catalog = new MethodCatalog(path);
            var all = catalog.All.ToArray();
            CatalogMember M(string type, string name) => all.First(m => m.Type == type && m.Name == name);
            var t0 = new DateTime(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc);
            catalog.RecordUse(M("SpriteBatch", "Draw"), t0);
            catalog.RecordUse(M("SpriteBatch", "Draw"), t0.AddMinutes(1));
            catalog.RecordUse(M("SpriteBatch", "Begin"), t0.AddMinutes(2));
            catalog.RecordUse(M("SpriteBatch", "End"), t0.AddMinutes(2));
            Assert.Equal(["Begin", "End", "Draw"], catalog.Recent().Select(m => m.Name));      // newest first, ties alphabetical
            Assert.Equal(["Draw", "Begin", "End"], catalog.MostUsed().Select(m => m.Name));    // most used first, ties alphabetical
            Assert.Equal(["Begin", "End", "Draw"], new MethodCatalog(path).Recent().Select(m => m.Name));
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void MethodCatalog_InsertsCallsWithoutPlaceholders()
    {
        var all = new MethodCatalog().All.ToArray();
        var draw = all.First(m => m.Type == "SpriteBatch" && m.Name == "Draw");
        var edit = MethodCatalog.Insertion(draw, "batch.", 6, 6);
        Assert.Equal("Draw()", edit.Insert);
        Assert.Equal(6 + "Draw(".Length, edit.Caret);                       // caret inside: it takes parameters
        var end = all.First(m => m.Type == "SpriteBatch" && m.Name == "End");
        Assert.Equal(6 + "End()".Length, MethodCatalog.Insertion(end, "batch.", 6, 6).Caret); // no parameters: after ()
        var staticMember = all.First(m => m.IsStatic && m.Kind == "method" && m.Namespace != MethodCatalog.ProjectNamespace);
        Assert.StartsWith(staticMember.Type + "." + staticMember.Name + "(", MethodCatalog.Insertion(staticMember, "", 0, 0).Insert);
        var ctor = all.First(m => m.Kind == "constructor" && m.Type == "SpriteBatch");
        Assert.Equal("new SpriteBatch()", MethodCatalog.Insertion(ctor, "", 0, 0).Insert);
        var prop = all.First(m => m.Kind == "property" && !m.IsStatic);
        Assert.Equal(prop.Name, MethodCatalog.Insertion(prop, "x.", 2, 2).Insert);
    }

    [Fact]
    public void CodeBar_KeepsTheSystemKeyboard_AndSwitchingTabsKeepsCaretSelectionAndFocus()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var editor = shell.WorkspaceView.Code;
                editor.Surface.Text = "xAaç";
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                editor.Surface.Focus();
                editor.Surface.Caret = 1;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.True(editor.KeyboardVisible, $"focused={editor.Surface.IsFocused} bar={editor.Keyboard is not null}");
                Assert.True(Avalonia.Input.InputMethod.GetIsInputMethodEnabled(editor.Surface.InputTarget)); // typing is the system keyboard's
                Assert.False(shell.WorkspaceView.TabBarVisible);
                var bar = editor.Keyboard!;
                Assert.Equal(CodeBarTab.Keys, bar.Tab);

                editor.Surface.Select(1, 3);
                foreach (var tab in new[] { CodeBarTab.Shortcuts, CodeBarTab.Keys, CodeBarTab.Shortcuts })
                {
                    bar.Show(tab);
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    Assert.Equal((1, 3), (editor.Surface.SelectionStart, editor.Surface.SelectionEnd));
                    Assert.True(editor.Surface.IsFocused);
                }
                bar.Shortcut("(");                                        // wraps the selection
                Assert.Equal("x(Aa)ç", editor.Surface.Text);

                bar.Show(CodeBarTab.Methods);                              // the catalog takes the keyboard's place
                Assert.False(Avalonia.Input.InputMethod.GetIsInputMethodEnabled(editor.Surface.InputTarget));
                var end = bar.Catalog.All.First(m => m.Type == "SpriteBatch" && m.Name == "End");
                editor.Surface.Caret = editor.Surface.Text.Length;
                bar.Insert(end);
                Assert.EndsWith("çEnd()", editor.Surface.Text);           // instance member: no type prefix
                Assert.Contains(bar.Catalog.Recent(), m => m.Name == "End");
                Assert.Equal(CodeBarTab.Keys, bar.Tab);                    // back to typing
                Assert.True(Avalonia.Input.InputMethod.GetIsInputMethodEnabled(editor.Surface.InputTarget));

                Assert.True(shell.Back());                               // Back closes the bar (and the keyboard) first
                Assert.False(editor.KeyboardVisible);
                Assert.Equal(ShellLevel.Workspace, shell.State.Level);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void CodeBar_StepsAsideForAHardwareKeyboard_AndLeavesWithTheSystemKeyboard()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var editor = shell.WorkspaceView.Code;
                editor.ShowKeyboard();
                Assert.True(editor.KeyboardVisible);

                shell.SetKeyboard(true);
                shell.SetKeyboard(false);                                     // closed by its own Back/hide key
                Assert.False(editor.KeyboardVisible);

                shell.HardwareKeyboard = true;
                editor.ShowKeyboard();
                Assert.False(editor.KeyboardVisible);                         // a physical keyboard has its own symbols
                shell.HardwareKeyboard = false;
                editor.ShowKeyboard();
                Assert.True(editor.KeyboardVisible);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Shell_RoutesToTheScreensNotMovedYet_AndReloadsWhatTheyChanged()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var routes = new List<(string Route, string? Project)>();
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "Nav-Studios");   // Studios is in the shell
                Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "Nav-Learn");      // Aprender is in the shell
                shell.OpenRoute = (r, p) => routes.Add((r, p));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                // Studios opens in the shell (no route); Mais lists Biblioteca, Explorar and Ajustes.
                shell.Home.Go(HomeView.Destination.Studios);
                Assert.IsType<StudiosView>(shell.Home.Sheet);
                Assert.Empty(routes);
                shell.Home.CloseSheet();
                shell.Home.Go(HomeView.Destination.More);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                foreach (var route in new[] { "library", "explore", "settings" })
                    Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "Route-" + route);
                shell.Home.CloseSheet();
                routes.Clear();

                shell.CreateProject();
                var entry = shell.Workspace.Project!.Manifest.EntryPoint;
                shell.State.ShowPanel(SupportPanel.More);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                // Nothing in a game's ⋮ opens a previous screen any more.
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => Avalonia.Automation.AutomationProperties.GetName(b) is "Editor completo" or "Recursos e Studios" or "Notas e mapas mentais");
                // A routed screen still reloads what it changed (the Home's routes, e.g. Studios, use it).
                shell.OpenRoute!("editor", shell.State.Project);
                Assert.Equal(("editor", (string?)shell.State.Project), routes.Last());
                // Gerar APK moved into the shell (P5): it opens its own page, no route.
                shell.State.ShowPanel(SupportPanel.More);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var apk = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "OpenApk");
                apk.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.IsType<ApkView>(shell.WorkspaceView.Studio);
                Assert.DoesNotContain(routes, r => r.Route == "apk");
                shell.Back();

                // The routed screen (e.g. the AI) edits the game on disk; back in the shell the editor shows it.
                File.WriteAllText(Path.Combine(shell.Workspace.Project.Directory, entry), "// editado pela IA");
                shell.ReturnedFromRoute();
                Assert.Equal("// editado pela IA", shell.WorkspaceView.Code.Surface.Text);

                // Unsaved edits made in the shell are never overwritten by a reload.
                shell.WorkspaceView.Code.Surface.Text = "// meu texto";
                File.WriteAllText(Path.Combine(shell.Workspace.Project.Directory, entry), "// outro");
                shell.ReturnedFromRoute();
                Assert.Equal("// meu texto", shell.WorkspaceView.Code.Surface.Text);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void CodeEditor_HasLineNumbersHighlightingAndUndoesKeyboardEditsInOneStep()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var code = Assert.IsType<CodeSurface>(shell.WorkspaceView.Code.Surface);
                Assert.True(code.Editor.ShowLineNumbers);
                Assert.Equal("C#", code.Editor.SyntaxHighlighting?.Name);
                Assert.True(code.Editor.Options.HighlightCurrentLine);
                Assert.Contains(window.GetVisualDescendants(), v => v.GetType().Name == "LineNumberMargin");

                shell.WorkspaceView.Code.ShowKeyboard();
                var kb = shell.WorkspaceView.Code.Keyboard!;
                var before = code.Text;
                code.Caret = 0;
                kb.Shortcut("{");                                   // a whole indented block…
                Assert.StartsWith("{\n    \n}", code.Text);
                code.Undo();                                        // …undoes in one step
                Assert.Equal(before, code.Text);
                Assert.True(Avalonia.Input.InputMethod.GetIsInputMethodEnabled(code.InputTarget)); // typing is the system keyboard's
                Assert.IsType<NotesSurface>(shell.WorkspaceView.Notes.Surface);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Suggestions_FollowTheWordBeingTyped_TypesAndMembers()
    {
        var catalog = new MethodCatalog();
        Assert.Equal("Spri", MethodCatalog.WordBefore("x = Spri", 8));
        Assert.Equal("", MethodCatalog.WordBefore("x = ", 4));
        Assert.Contains(catalog.Suggest("Spri"), m => m.Name == "SpriteBatch" && m.Kind == "type");
        var afterDot = catalog.Suggest("Dra");
        Assert.Contains(afterDot, m => m.Name == "Draw");
        Assert.All(catalog.Suggest("cle"), m => Assert.StartsWith("cle", m.Name, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(catalog.Suggest("Dra").Select(m => m.Name).Distinct().Count(), catalog.Suggest("Dra").Count); // one per name
        Assert.DoesNotContain(catalog.Tree().SelectMany(n => n.Types).SelectMany(t => t.Members), m => m.Kind == "type");
    }

    [Fact]
    public void CodeBar_SuggestsAfterAPause_AndCompletesTheWord()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var editor = shell.WorkspaceView.Code;
                editor.Surface.Text = "batch.";
                editor.ShowKeyboard();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var bar = editor.Keyboard!;
                editor.Surface.Replace(6, 6, "Dr", 8);                      // what the system keyboard types
                Assert.Empty(bar.Suggestions);                              // nothing runs on the key itself
                bar.RefreshRow();                                           // what the pause timer does
                Assert.Contains(bar.Suggestions, m => m.Name == "Draw");
                bar.AcceptSuggestion(bar.Suggestions.First(m => m.Name == "Draw"));
                Assert.Equal("batch.Draw()", editor.Surface.Text);
                Assert.Equal("batch.Draw(".Length, editor.Surface.Caret);   // inside the parentheses
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(bar.Bounds.Height <= CodeBar.RowHeight + 2);    // one row: the system keyboard keeps its room
                Assert.True(LunetTokens.Contrast(LunetTokens.Color.TextPrimary, LunetTokens.Color.Surface) >= 4.5);
                Assert.True(LunetTokens.Contrast(LunetTokens.Color.OnAccent, LunetTokens.Color.Accent) >= 4.5);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Chrome_FollowsTheDesignStudy()
    {
        Assert.Equal("editado agora", HomeView.Edited(DateTime.UtcNow, DateTime.UtcNow));
        Assert.Equal("editado há 5 min", HomeView.Edited(DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow));
        Assert.Equal("editado ontem", HomeView.Edited(DateTime.UtcNow.AddHours(-30), DateTime.UtcNow));
        Assert.Equal(HomeView.CardColor("Plataforma"), HomeView.CardColor("Plataforma"));  // stable per game
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                // IDE chrome: top bar holds back + files (☰) + ▶ + ⋮; workspace tabs restore Código · Jogo · Recursos · Notas.
                var bar = window.GetVisualDescendants().OfType<Button>().Where(b => b.Bounds.Height > 0 && b.IsEffectivelyVisible && b.TranslatePoint(default, window)?.Y < 56).ToArray();
                Assert.True(bar.Length <= 4, string.Join(", ", bar.Select(b => Avalonia.Automation.AutomationProperties.GetName(b))));
                Assert.All(bar, b => Assert.True(b.Bounds.Height >= LunetTokens.MinTouch - 0.5));
                var tabs = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("lunet-tab") && b.IsEffectivelyVisible).ToArray();
                Assert.Equal(4, tabs.Length);
                Assert.Equal(["Código", "Jogo", "Recursos", "Notas"], tabs.Select(b => Avalonia.Automation.AutomationProperties.GetName(b)).ToArray());
                Assert.All(tabs, b => Assert.True(b.MinHeight >= LunetTokens.MinTouch - 0.5));
                shell.GoHome();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "1 jogo");
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void LiveAnalysis_ShowsErrorsWhileTyping_CompletesWithRoslyn_AndShowsTheSignature()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var editor = shell.WorkspaceView.Code;
                var code = Assert.IsType<CodeSurface>(editor.Surface);
                editor.ShowKeyboard();

                // An error appears under the code and in Problemas without running the game.
                code.Text = "using Lunet;\npublic sealed class G : Game\n{\n    void M() { int a = ; }\n}\n";
                Wait(editor.AnalyzeNow());
                Assert.Contains(code.Diagnostics, d => d.Severity == Lunet.Compiler.DiagnosticSeverity.Error && d.Line == 4);
                Assert.Contains(shell.LiveProblems, d => d.Line == 4);
                shell.State.ShowPanel(SupportPanel.Problems);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var row = window.GetVisualDescendants().OfType<Button>().First(b => (Avalonia.Automation.AutomationProperties.GetName(b) ?? "").StartsWith("Ir para a linha 4"));
                row.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(4, code.Editor.TextArea.Caret.Line);

                // Roslyn completions for a member access, accepted from the strip.
                code.Text = "using Lunet;\nusing Lunet.Graphics;\npublic sealed class G : Game\n{\n    SpriteBatch b = null!;\n    void M() { b.Dr }\n}\n";
                code.Caret = code.Text.IndexOf("b.Dr", StringComparison.Ordinal) + 4;
                editor.ShowKeyboard();                              // a tap on the code brings the keyboard back
                Wait(editor.AnalyzeNow());
                var kb = editor.Keyboard!;
                Assert.Contains(kb.Completions, c => c.Label == "Draw");
                kb.AcceptCompletion(kb.Completions.First(c => c.Label == "Draw"));
                Assert.Contains("b.Draw()", code.Text);

                // Inside the call: the signature with the active parameter.
                Wait(editor.AnalyzeNow());
                Assert.NotNull(kb.SignatureText);
                Assert.StartsWith("Draw(", kb.SignatureText);
                Assert.Contains("[", kb.SignatureText);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void CommandPalette_ParsesPrefixes_MatchesFuzzily_AndPutsRecentsFirst()
    {
        Assert.Equal((PaletteMode.Outline, "Upd"), CommandPalette.Parse("@Upd"));
        Assert.Equal((PaletteMode.Line, "42"), CommandPalette.Parse(":42"));
        Assert.Equal((PaletteMode.Symbols, "Hero"), CommandPalette.Parse("#Hero"));
        Assert.Equal((PaletteMode.Find, "speed"), CommandPalette.Parse("/speed"));
        Assert.Equal((PaletteMode.Commands, "fmt"), CommandPalette.Parse(">fmt"));
        Assert.Equal(42, CommandPalette.Line("42"));
        Assert.Null(CommandPalette.Score("xyz", "Formatar documento"));
        Assert.NotNull(CommandPalette.Score("fdoc", "Formatar documento"));
        Assert.True(CommandPalette.Score("for", "Formatar documento") > CommandPalette.Score("for", "Fazer outro arquivo")); // word start + consecutive
        PaletteItem I(string t) => new(t, "", () => { });
        var items = new[] { I("Formatar documento"), I("Ir para definição"), I("Renomear símbolo…") };
        Assert.Equal("Renomear símbolo…", CommandPalette.Rank(items, "", ["Renomear símbolo…"])[0].Title);
        Assert.Equal("Ir para definição", CommandPalette.Rank(items, "def", [])[0].Title);
    }

    [Fact]
    public void CommandPalette_FormatsGoesToLinesListsTheOutlineAndRenamesAcrossFiles()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                shell.Workspace.Write("Hero.cs", "public sealed class Hero\n{\n    public void Jump() { }\n}\n");
                var editor = shell.WorkspaceView.Code;
                var code = Assert.IsType<CodeSurface>(editor.Surface);
                code.Text = "using Lunet;\npublic sealed class G : Game\n{\nHero h = new();\nprotected override void Update(GameTime t) { h.Jump(); }\n}\n";
                shell.Assistant!.SetFile("Hero.cs", shell.Workspace.Read("Hero.cs"));
                var palette = shell.WorkspaceView.Support.Palette;
                PaletteItem Find(string title) => palette.Items.First(i => i.Title == title);

                shell.OpenPalette();
                Assert.Equal(SupportPanel.Commands, shell.State.Panel);
                palette.Run(Find("Formatar documento"));
                Assert.Contains("    Hero h = new();", code.Text);              // indented by the formatter
                Assert.Equal(SupportPanel.None, shell.State.Panel);

                shell.OpenPalette(":4");
                Wait(palette.RefreshAsync());
                palette.Run(palette.Items.Single());
                Assert.Equal(4, code.Editor.TextArea.Caret.Line);

                shell.OpenPalette("@");
                Wait(palette.RefreshAsync());
                Assert.Contains(palette.Items, i => i.Title.Trim() == "Update");

                // Rename Jump (caret on the call) in both files, the open one as one undo step.
                code.Caret = code.Text.IndexOf("Jump", StringComparison.Ordinal) + 1;
                shell.OpenPalette();
                palette.Run(Find("Renomear símbolo…"));
                palette.SetQuery("Pular");
                var submit = (Task)typeof(CommandPaletteView).GetMethod("SubmitAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(palette, null)!;
                Wait(submit);
                Assert.Contains("h.Pular()", code.Text);
                Assert.Contains("public void Pular()", shell.Workspace.Read("Hero.cs"));

                // Go to definition opens Hero.cs at the declaration.
                code.Caret = code.Text.IndexOf("Pular", StringComparison.Ordinal) + 1;
                shell.OpenPalette();
                palette.Run(Find("Ir para definição"));
                var deadline = DateTime.UtcNow.AddSeconds(30);
                while (editor.OpenPath != "Hero.cs" && DateTime.UtcNow < deadline) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
                Assert.Equal("Hero.cs", editor.OpenPath);
                Assert.Equal(3, ((CodeSurface)editor.Surface).Editor.TextArea.Caret.Line);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    private sealed class MemoryVault : Lunet.Core.ISecretVault
    {
        private readonly Dictionary<string, string> _values = [];
        public string? Get(string name) => _values.GetValueOrDefault(name);
        public void Set(string name, string value) => _values[name] = value;
        public void Delete(string name) => _values.Remove(name);
    }

    private sealed class ScriptedModel(params AgentRuntime.ModelResponse[] script) : AgentRuntime.IModelProvider
    {
        private int _next;
        public string ProviderId => "chat-completions";
        public ValueTask<AgentRuntime.ModelResponse> CompleteAsync(AgentRuntime.ModelRequest request, CancellationToken cancellationToken)
        {
            var response = script[Math.Min(_next++, script.Length - 1)];
            var mapped = response.Content.Select(b => b is AgentRuntime.ToolUseBlock use
                ? use with { Name = request.Tools.FirstOrDefault(t => t.Name == use.Name || t.Name == use.Name.Replace('.', '_'))?.Name ?? use.Name }
                : b).ToArray();
            return ValueTask.FromResult(response with { Content = mapped });
        }
    }

    private static AgentRuntime.ModelResponse Says(string text) =>
        new([new AgentRuntime.TextBlock(text)], AgentRuntime.StopReason.EndTurn, new AgentRuntime.Usage(1, 1, AgentRuntime.Money.Zero("USD")));

    private static AgentRuntime.ModelResponse Calls(string name, object input) =>
        new([new AgentRuntime.ToolUseBlock("call-" + Guid.NewGuid().ToString("N")[..6], name, System.Text.Json.JsonSerializer.SerializeToElement(input))],
            AgentRuntime.StopReason.ToolUse, new AgentRuntime.Usage(1, 1, AgentRuntime.Money.Zero("USD")));

    [Fact]
    public void AiPanel_StudyIsTheDefault_DoShowsTheDiff_AndUndoRestores()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var aiDir = Path.Combine(root, ".ai");
                var store = new Lunet.Ai.LunetAiSettingsStore(Path.Combine(aiDir, "settings.json"), new MemoryVault());
                var model = new ScriptedModel(
                    Says("O método Update roda a cada quadro."),
                    Calls("lunet.files.write", new { path = "Enemy.cs", content = "class Enemy {}\n", expected_sha256 = "" }),
                    Says("Criei o inimigo."));
                var shell = new LunetShell(root) { AiHost = new AiHost(store, aiDir, model) };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                shell.State.ShowPanel(SupportPanel.Ai);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var ai = shell.WorkspaceView.Support.Ai;
                Assert.Equal(Lunet.Ai.LunetAiMode.Teach, ai.Mode);              // Estudo by default

                ai.Input.Text = "o que faz o Update?";
                Wait(ai.SendAsync());
                Assert.Contains(ai.Session!.History, t => t.Role != "user" && t.Text.Contains("cada quadro"));
                Assert.False(File.Exists(Path.Combine(shell.Workspace.Project!.Directory, "Enemy.cs")));

                // Fazer is chosen for one message; the change is shown and can be undone.
                typeof(AiPanelView).GetProperty("Mode")!.SetValue(ai, Lunet.Ai.LunetAiMode.Do);
                ai.Input.Text = "crie um inimigo";
                Wait(ai.SendAsync());
                Assert.Equal(Lunet.Ai.LunetAiMode.Teach, ai.Mode);              // back to Estudo after the message
                var enemy = Path.Combine(shell.Workspace.Project.Directory, "Enemy.cs");
                Assert.True(File.Exists(enemy));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                // Like the Numa (27/11): the change shows in the file; the panel steps aside, the conversation keeps its card.
                Assert.Contains(window.GetVisualDescendants().OfType<Control>(), c => c.Name == "AiReviewBar" && c.IsEffectivelyVisible);
                shell.State.ShowPanel(SupportPanel.Ai);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Alterou 1 arquivo(s)");
                var undo = window.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Desfazer estas alterações");
                undo.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.False(File.Exists(enemy));
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void AiPanel_ResizesInPlaceAndRendersRecordedStepsAndMarkdown()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var store = new Lunet.Ai.LunetAiSettingsStore(Path.Combine(root, "ai.json"), new MemoryVault());
                var model = new ScriptedModel(
                    Calls("lunet.files.list", new { }),
                    Says("## Movimento\n\n1. **Leia** o arquivo.\n\n| Eixo | Valor |\n| --- | --- |\n| X | 1 |\n\n```csharp\nvar x = 1;\n```"));
                var shell = new LunetShell(root) { AiHost = new AiHost(store, root, model) };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                shell.State.ShowPanel(SupportPanel.Ai);
                var ai = shell.WorkspaceView.Support.Ai;
                ai.Input.Text = "rascunho";
                var ready = System.Diagnostics.Stopwatch.StartNew();
                while (ai.Session is null && ready.Elapsed < TimeSpan.FromSeconds(10))
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(5);
                }
                var session = Assert.IsType<Lunet.Ai.LunetAiSession>(ai.Session);
                var renders = ai.FullRenders;

                Button Find(string name)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    return window.GetVisualDescendants().OfType<Button>().First(b => b.Name == name);
                }
                void Click(string name) => Find(name).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Click("AiExpand");
                Assert.True(shell.State.AiExpanded);
                Assert.Same(session, ai.Session);
                Assert.Equal("rascunho", ai.Input.Text);
                Assert.Equal(renders, ai.FullRenders);

                Wait(ai.SendAsync());
                Assert.True(shell.State.AiExpanded);
                Assert.Contains(ai.Session!.History, t => t.Steps?.Count > 0);
                Click("AiActivityToggle");
                window.UpdateLayout();
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Listando os arquivos do projeto");
                Assert.Contains(window.GetVisualDescendants().OfType<SelectableTextBlock>(), t =>
                    t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Any(r => r.Text == "Eixo") == true);
                var copy = Find("AiCopyCode");
                copy.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                var clipboard = Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(window.Clipboard!);
                Wait(clipboard);
                Assert.Equal("var x = 1;", clipboard.Result);

                renders = ai.FullRenders;
                Assert.True(shell.Back());
                window.UpdateLayout();
                Assert.False(shell.State.AiExpanded);
                Assert.Equal(SupportPanel.Ai, shell.State.Panel);
                Assert.Equal(renders, ai.FullRenders);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Listando os arquivos do projeto");
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void AiPanel_RecoversFromAForegroundServiceFailure_AndCanRetryTheDraft()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var attempts = 0;
                var store = new Lunet.Ai.LunetAiSettingsStore(Path.Combine(root, "ai.json"), new MemoryVault());
                var shell = new LunetShell(root)
                {
                    AiHost = new AiHost(store, root, new ScriptedModel(Says("Concluído")),
                        KeepAlive: _ => ++attempts == 1 ? throw new InvalidOperationException("Serviço desligado") : null)
                };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                shell.State.ShowPanel(SupportPanel.Ai);
                var ai = shell.WorkspaceView.Support.Ai;
                ai.Input.Text = "Explique o Update";
                Wait(ai.SendAsync());
                Assert.False(ai.Running);
                Assert.Equal("Explique o Update", ai.Input.Text);
                Assert.Empty(ai.Session!.History);

                Wait(ai.SendAsync());
                Assert.Equal("Concluído", ai.LastReply?.Text);
                Assert.Equal(2, ai.Session.History.Count);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void AiPanel_CompilesTheOriginAfterSwitchingGames_AndStopKeepsTheHistory()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var store = new Lunet.Ai.LunetAiSettingsStore(Path.Combine(root, "ai.json"), new MemoryVault());
                var model = new PausedBuildModel();
                var shell = new LunetShell(root) { AiHost = new AiHost(store, root, model) };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject("Origem", Lunet.Core.ProjectTemplate.Blank, "landscape");
                var origin = shell.Workspace.Project!;
                var other = shell.Workspace.Store.Create("Outro");
                other.WriteText("Invalid.cs", "invalid invalid invalid");
                shell.State.ShowPanel(SupportPanel.Ai);
                var ai = shell.WorkspaceView.Support.Ai;
                ai.Input.Text = "Compile este jogo";
                var run = ai.SendAsync();
                Wait(model.Ready.Task);
                Assert.False(model.OnUiThread);
                var history = ai.Session!;
                shell.OpenProject(other.Name);
                Assert.Equal(origin.Manifest.GameId, ai.SessionGameId);
                model.Resume.TrySetResult();
                Wait(model.Compiled.Task);
                Assert.True(model.BuildSucceeded);
                Assert.Null(shell.Workspace.LastCompile);
                ai.Stop();
                Wait(run);
                Assert.False(ai.Running);
                Assert.False(history.History[^1].Pending);
                Assert.Contains("cancelada", history.History[^1].Text, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(other.Manifest.GameId, shell.Workspace.Project!.Manifest.GameId);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    private sealed class PausedBuildModel : AgentRuntime.IModelProvider
    {
        public string ProviderId => "chat-completions";
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Compiled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool OnUiThread { get; private set; }
        public bool BuildSucceeded { get; private set; }

        public async ValueTask<AgentRuntime.ModelResponse> CompleteAsync(AgentRuntime.ModelRequest request, CancellationToken cancellationToken)
        {
            if (!Ready.Task.IsCompleted)
            {
                OnUiThread = Avalonia.Threading.Dispatcher.UIThread.CheckAccess();
                Ready.SetResult();
                await Resume.Task.WaitAsync(cancellationToken);
                var tool = request.Tools.First(t => t.Name is "lunet.build.compile" or "lunet_build_compile");
                return Calls(tool.Name, new { });
            }
            BuildSucceeded = request.Messages.SelectMany(message => message.Content)
                .OfType<AgentRuntime.ToolResultBlock>()
                .Any(result => result.Content.Contains("\"success\":true", StringComparison.Ordinal));
            Compiled.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Says("fim");
        }
    }

    [Fact]
    public void AiPanel_RealizesOnlyVisibleMessages_AndCanReadTheOldestOfALongHistory()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var store = new Lunet.Ai.LunetAiSettingsStore(Path.Combine(root, "ai.json"), new MemoryVault());
                var shell = new LunetShell(root) { AiHost = new AiHost(store, root, new ScriptedModel(Says("Fim"))) };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var gameId = shell.Workspace.Project!.Manifest.GameId;
                var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(gameId))).ToLowerInvariant();
                var history = Enumerable.Range(0, 400).Select(i => new Lunet.Ai.LunetAiTurn("Lunet", $"Mensagem {i}")).ToArray();
                File.WriteAllText(Path.Combine(root, id + ".json"), System.Text.Json.JsonSerializer.Serialize(history));
                shell.State.ShowPanel(SupportPanel.Ai);
                shell.State.ToggleAiSize();
                var ai = shell.WorkspaceView.Support.Ai;
                var ready = System.Diagnostics.Stopwatch.StartNew();
                while (ai.Session is null && ready.Elapsed < TimeSpan.FromSeconds(10))
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(5);
                }
                Assert.Equal(400, ai.Session!.History.Count);
                window.UpdateLayout();
                var viewer = ai.GetVisualDescendants().OfType<ScrollViewer>().First(view => view.Name == "AiTranscript");
                viewer.ScrollToHome();
                window.UpdateLayout();
                Assert.Contains(ai.GetVisualDescendants().OfType<SelectableTextBlock>(),
                    text => text.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Any(run => run.Text == "Mensagem 0") == true);
                Assert.InRange(ai.GetVisualDescendants().OfType<Button>().Count(b => b.Name == "AiCopyResponse"), 1, 40);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void AiPanel_IsConfiguredOnceForTheWholeApp()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var aiDir = Path.Combine(root, ".ai");
                var vault = new MemoryVault();
                var store = new Lunet.Ai.LunetAiSettingsStore(Path.Combine(aiDir, "settings.json"), vault);
                var shell = new LunetShell(root) { AiHost = new AiHost(store, aiDir) };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                shell.State.ShowPanel(SupportPanel.Ai);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var key = window.GetVisualDescendants().OfType<TextBox>().First(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Chave da API");
                key.Text = "sk-or-teste-1234567890";
                var save = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "AiSave"); // the one AI settings form (AiSettingsView)
                save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                // Same store as the rest of Lunet: the key is in the vault and a new store (another screen) sees it.
                Assert.True(new Lunet.Ai.LunetAiSettingsStore(Path.Combine(aiDir, "settings.json"), vault).Load().IsConfigured);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBox>(), t => Avalonia.Automation.AutomationProperties.GetName(t) == "Mensagem para a IA");
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void EditorSession_ReopensTheGameOnTheFileAndCaretYouLeft()
    {
        var root = NewRoot();
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var name = shell.State.Project!;
                shell.Workspace.Write("Hero.cs", "public sealed class Hero\n{\n    public void Jump() { }\n}\n");
                var editor = shell.WorkspaceView.Code;
                editor.Load("Hero.cs");
                editor.Surface.Caret = 30;
                shell.GoHome();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                shell.OpenProject(name);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal("Hero.cs", editor.OpenPath);
                Assert.Equal(30, editor.Surface.Caret);
                Assert.Equal("Hero.cs", editor.Session!.Current);
                Assert.Contains("Hero.cs", editor.Session.Tabs);
                // A second shell (the app opened again) finds the same session on disk.
                var again = new LunetShell(root);
                var window2 = new Window { Width = 412, Height = 915, Content = again };
                window2.Show();
                again.OpenProject(name);
                Assert.Equal("Hero.cs", again.WorkspaceView.Code.OpenPath);
                window.Close(); window2.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    /// <summary>Runs the UI dispatcher until a task started on it completes (headless tests).</summary>
    private static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Assert.True(task.IsCompleted, "analysis did not finish");
        task.GetAwaiter().GetResult();
    }

    private static int CountRed(Avalonia.Media.Imaging.Bitmap frame)
    {
        var w = frame.PixelSize.Width; var h = frame.PixelSize.Height;
        var pixels = new byte[w * h * 4];
        var buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(pixels.Length);
        try
        {
            frame.CopyPixels(new PixelRect(0, 0, w, h), buffer, pixels.Length, w * 4);
            System.Runtime.InteropServices.Marshal.Copy(buffer, pixels, 0, pixels.Length);
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer); }
        int red = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            // Bgra8888 or Rgba8888: pure red has one channel at 255 and the other two at 0.
            byte a = pixels[i], b = pixels[i + 1], c = pixels[i + 2];
            if ((a == 0 && b == 0 && c == 255) || (a == 255 && b == 0 && c == 0)) red++;
        }
        return red;
    }
}

/// <summary>One Avalonia headless (Skia) session for the whole test run; every UI test runs on its dispatcher.</summary>
internal static class UiSession
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(TestApp)));

    public static void Run(Action action) =>
        Session.Value.Dispatch(action, TestContext.Current.CancellationToken).GetAwaiter().GetResult();

    public static void RunAsync(Func<Task> action) =>
        Session.Value.Dispatch<bool>(async () => { await action(); return true; }, TestContext.Current.CancellationToken)
            .GetAwaiter().GetResult();

    public sealed class TestApp : LunetApp
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>().UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}

/// <summary>
/// Removes a test's temporary folder. The shell saves in the background, so a write can land while the folder is
/// being deleted ("Directory not empty"); the delete is retried briefly. Cleanup only: no assertion depends on it.
/// </summary>
internal static class TempDirectory
{
    public static void Delete(string root)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); return; }
            catch (IOException) when (attempt < 10) { Thread.Sleep(50); }
        }
    }
}
