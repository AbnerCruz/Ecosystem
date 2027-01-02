using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lunet.Core;

namespace Lunet.Client.Shell;

/// <summary>
/// The panel layout of one game's workspace, as the person left it. A null size means "the window's own default".
/// Open files and their active tab stay in the editor session (<c>.lunet/editor-session.json</c>).
/// </summary>
public sealed record IdeLayout
{
    public const double MinExplorerWidth = WorkspaceLayout.MinExplorerWidth;
    public const double MaxExplorerWidth = WorkspaceLayout.MaxExplorerWidth;
    public const double MinSupportWidth = 200;
    public const double MaxSupportWidth = 640;
    public const double MinSupportFraction = 0.15;
    public const double MaxSupportFraction = 0.7;
    public const double MinCodeFraction = 0.25;
    public const double MaxCodeFraction = 0.75;

    public int Version { get; init; } = 1;
    public string Workspace { get; init; } = nameof(WorkspaceTab.Code);
    public bool ExplorerOpen { get; init; } = true;
    public bool ExplorerDrawerOpen { get; init; }
    public bool ExplorerSearch { get; init; }
    public bool SupportOpen { get; init; }
    public string SupportTab { get; init; } = nameof(SupportPanel.Console);
    public string? Page { get; init; }
    public double? ExplorerWidth { get; init; }
    public double? SupportWidth { get; init; }
    public double? SupportFraction { get; init; }
    public double? CodeFraction { get; init; }

    public const string TestsPage = "tests";
    public const string VersionsPage = "versions";

    [JsonIgnore] public WorkspaceTab WorkspaceTab => ParseTab(Workspace);
    [JsonIgnore] public SupportPanel Support => ParseSupport(SupportTab);

    /// <summary>Panels worth reopening: the command palette and the "Painéis" menu are passing choices.</summary>
    public static bool IsDurable(SupportPanel panel) =>
        panel is not (SupportPanel.None or SupportPanel.Explorer or SupportPanel.Commands or SupportPanel.More)
        && Enum.IsDefined(panel);

    /// <summary>The Preview is a running game, so a reopened workspace lands on the code instead.</summary>
    public static WorkspaceTab Durable(WorkspaceTab tab) => tab switch
    {
        WorkspaceTab.Art or WorkspaceTab.Map or WorkspaceTab.Sound => WorkspaceTab.Art,
        WorkspaceTab.Notes => WorkspaceTab.Notes,
        _ => WorkspaceTab.Code,
    };

    /// <summary>Unknown names fall back to the default; sizes outside the absolute range are clamped.</summary>
    public IdeLayout Normalized() => this with
    {
        Version = 1,
        Workspace = WorkspaceTab.ToString(),
        SupportTab = Support.ToString(),
        Page = Page is TestsPage or VersionsPage ? Page : null,
        ExplorerWidth = Clamp(ExplorerWidth, MinExplorerWidth, MaxExplorerWidth),
        SupportWidth = Clamp(SupportWidth, MinSupportWidth, MaxSupportWidth),
        SupportFraction = Clamp(SupportFraction, MinSupportFraction, MaxSupportFraction),
        CodeFraction = Clamp(CodeFraction, MinCodeFraction, MaxCodeFraction),
    };

    private static double? Clamp(double? value, double min, double max) =>
        value is { } v && double.IsFinite(v) ? Math.Clamp(v, min, max) : null;

    private static WorkspaceTab ParseTab(string? name) =>
        Enum.GetNames<WorkspaceTab>().Contains(name) ? Durable(Enum.Parse<WorkspaceTab>(name!)) : Lunet.Client.Shell.WorkspaceTab.Code;

    private static SupportPanel ParseSupport(string? name) =>
        Enum.GetNames<SupportPanel>().Contains(name) && Enum.Parse<SupportPanel>(name!) is var panel && IsDurable(panel)
            ? panel : SupportPanel.Console;
}

/// <summary>
/// One layout file per game in the person's local app data (beside settings.json), never inside the game's folder,
/// so it stays out of the game's version control and of <c>lunet.json</c>.
/// </summary>
public sealed class IdeLayoutStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private const long MaxBytes = 64 * 1024;

    private string? _saved;

    public IdeLayoutStore(string folder, string gameId)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(gameId ?? ""))).ToLowerInvariant();
        FilePath = System.IO.Path.Combine(folder, id + ".json");
    }

    public string FilePath { get; }

    /// <summary>Reads the layout. A missing file is the default; a broken one is the default plus a warning.</summary>
    public IdeLayout Load(out string? warning)
    {
        warning = null;
        _saved = null;
        try
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists) return new IdeLayout();
            if (info.Length > MaxBytes) throw new InvalidDataException("arquivo grande demais");
            var layout = JsonSerializer.Deserialize<IdeLayout>(File.ReadAllText(FilePath), Options)
                ?? throw new InvalidDataException("arquivo vazio");
            if (layout.Version != 1) throw new InvalidDataException($"versão {layout.Version} desconhecida");
            layout = layout.Normalized();
            _saved = JsonSerializer.Serialize(layout, Options);
            return layout;
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            warning = $"Aviso: o layout salvo dos painéis estava corrompido ({ex.Message}); usei o layout padrão.";
            return new IdeLayout();
        }
    }

    /// <summary>Writes the layout when it changed. An untouched default never creates a file.</summary>
    public void Save(IdeLayout layout)
    {
        layout = layout.Normalized();
        var json = JsonSerializer.Serialize(layout, Options);
        if (json == _saved) return;
        if (_saved is null && layout == new IdeLayout() && !File.Exists(FilePath)) return;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + ".lunet-tmp";
        File.WriteAllText(temporary, json, Utf8);
        File.Move(temporary, FilePath, overwrite: true);
        _saved = json;
    }
}
