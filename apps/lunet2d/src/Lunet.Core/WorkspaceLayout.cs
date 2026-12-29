using System.Text.Json;

namespace Lunet.Core;

/// <summary>Onde fica o painel inferior (Problemas/Console). <see cref="Auto"/> usa a direita em paisagem e embaixo em retrato.</summary>
public enum PanelDock { Auto, Bottom, Right }

/// <summary>Disposição dos painéis do workspace. Salva com nome para reutilizar.</summary>
public sealed class WorkspaceLayout
{
    public const double MinPanelFraction = 0.12;
    public const double MaxPanelFraction = 0.7;
    public const int MinExplorerWidth = 200;
    public const int MaxExplorerWidth = 480;
    public const int MaxSupportWidth = 380;
    public const int MaxExplorerColumnWidth = 260;

    /// <summary>Abas do painel de suporte (legado + casca Avalonia). Valores desconhecidos viram "problems".</summary>
    public static readonly HashSet<string> KnownPanelTabs = new(StringComparer.OrdinalIgnoreCase)
    {
        "problems", "console", "profiler", "learn",
        "more", "commands", "ai", "inspector", "performance", "docs", "objectives", "explorer", "debug",
    };

    public bool ShowPanel { get; set; } = false;
    public PanelDock Dock { get; set; } = PanelDock.Auto;

    /// <summary>Fração da área (altura ou largura, conforme o encaixe) ocupada pelo painel.</summary>
    public double PanelFraction { get; set; } = 0.3;

    /// <summary>Largura do Explorer, em dp.</summary>
    public int ExplorerWidthDp { get; set; } = 300;

    /// <summary>Largura do painel de suporte em coluna (expandido), em dp.</summary>
    public int SupportWidthDp { get; set; } = 280;

    /// <summary>No modo expandido, o Explorer como coluna à esquerda (gaveta no compacto usa <see cref="PanelTab"/>).</summary>
    public bool ExplorerVisible { get; set; } = true;

    /// <summary>Aba visível do suporte: problems/console/… ou nomes Avalonia (more, ai, docs…).</summary>
    public string PanelTab { get; set; } = "problems";

    /// <summary>Página de estúdio aberta sobre o workspace: "none", "tests" ou "versions".</summary>
    public string StudioPage { get; set; } = "none";

    public WorkspaceLayout Normalized()
    {
        PanelFraction = Math.Clamp(double.IsNaN(PanelFraction) ? 0.3 : PanelFraction, MinPanelFraction, MaxPanelFraction);
        ExplorerWidthDp = Math.Clamp(ExplorerWidthDp, MinExplorerWidth, MaxExplorerWidth);
        SupportWidthDp = Math.Clamp(SupportWidthDp <= 0 ? 280 : SupportWidthDp, MinExplorerWidth, MaxSupportWidth);
        if (!Enum.IsDefined(Dock)) Dock = PanelDock.Auto;
        if (PanelTab is null || !KnownPanelTabs.Contains(PanelTab)) PanelTab = "problems";
        else PanelTab = PanelTab.ToLowerInvariant();
        StudioPage = StudioPage?.Trim().ToLowerInvariant() switch
        {
            "tests" => "tests",
            "versions" or "git" or "versoes" => "versions",
            _ => "none",
        };
        return this;
    }

    /// <summary>
    /// Ajusta larguras e fração aos limites de uma janela atual (320–1200+ dp). Valores de outra tela
    /// continuam válidos após o clamp; o editor mantém piso lógico quando a largura permite.
    /// </summary>
    public WorkspaceLayout ClampToViewport(double widthDp, double heightDp = 0)
    {
        Normalized();
        if (widthDp > 0)
        {
            var maxExplorer = widthDp >= 840 ? Math.Min(MaxExplorerColumnWidth, (int)Math.Floor(widthDp * 0.4)) : MaxExplorerWidth;
            var maxSupport = widthDp >= 840 ? Math.Min(MaxSupportWidth, (int)Math.Floor(widthDp * 0.4)) : MaxSupportWidth;
            ExplorerWidthDp = Math.Clamp(ExplorerWidthDp, MinExplorerWidth, Math.Max(MinExplorerWidth, maxExplorer));
            SupportWidthDp = Math.Clamp(SupportWidthDp, MinExplorerWidth, Math.Max(MinExplorerWidth, maxSupport));
            if (widthDp >= 840)
            {
                const int minBody = 320;
                if (ExplorerVisible && ShowPanel && ExplorerWidthDp + SupportWidthDp + minBody > widthDp)
                {
                    SupportWidthDp = Math.Max(MinExplorerWidth, (int)(widthDp - ExplorerWidthDp - minBody));
                    if (ExplorerWidthDp + SupportWidthDp + minBody > widthDp)
                        ExplorerWidthDp = Math.Max(MinExplorerWidth, (int)(widthDp - SupportWidthDp - Math.Min(minBody, Math.Floor(widthDp / 3))));
                }
            }
        }
        if (heightDp > 0 && heightDp <= 480)
            PanelFraction = Math.Min(PanelFraction, 0.45);
        return this;
    }

    /// <summary>Usa toda a área disponível para código, sem perder a aba selecionada do painel.</summary>
    public void FocusCode() => ShowPanel = false;

    /// <summary>Abre um painel conhecido; valores não suportados não alteram a navegação.</summary>
    public bool OpenPanel(string tab)
    {
        if (tab is null || !KnownPanelTabs.Contains(tab)) return false;
        PanelTab = tab.ToLowerInvariant();
        ShowPanel = true;
        return true;
    }

    public WorkspaceLayout Clone() => (WorkspaceLayout)MemberwiseClone();

    /// <summary>Encaixe efetivo para a orientação atual da tela.</summary>
    public PanelDock EffectiveDock(bool landscape) => Dock == PanelDock.Auto ? (landscape ? PanelDock.Right : PanelDock.Bottom) : Dock;
}

/// <summary>Layout atual e layouts salvos com nome, num arquivo JSON. Os predefinidos não podem ser apagados nem sobrescritos.</summary>
public sealed class LayoutStore(string path)
{
    private sealed class Data
    {
        public WorkspaceLayout Current { get; set; } = new();
        public Dictionary<string, WorkspaceLayout> Saved { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, AllowTrailingCommas = true };

    private Data _data = new();

    /// <summary>Caminho relativo ao projeto do layout da casca Avalonia (fora do <c>lunet.json</c> versionado).</summary>
    public const string ProjectRelativePath = ".lunet/ide-layout.json";

    /// <summary>
    /// Aviso da última <see cref="Load"/> quando o arquivo existia mas estava inválido/corrompido.
    /// Nulo quando o arquivo faltava ou carregou bem. A abertura do jogo não deve falhar por isso.
    /// </summary>
    public string? LastLoadWarning { get; private set; }

    /// <summary>Layouts que acompanham o app.</summary>
    public static IReadOnlyDictionary<string, WorkspaceLayout> Presets { get; } = new Dictionary<string, WorkspaceLayout>(StringComparer.OrdinalIgnoreCase)
    {
        ["Padrão"] = new WorkspaceLayout(),
        ["Foco no código"] = new WorkspaceLayout { ShowPanel = false },
        ["Depuração"] = new WorkspaceLayout { ShowPanel = true, PanelFraction = 0.5, PanelTab = "console" },
    };

    public WorkspaceLayout Current
    {
        get => _data.Current;
        set => _data.Current = value.Normalized();
    }

    /// <summary>Nomes disponíveis: predefinidos primeiro, depois os salvos pelo usuário.</summary>
    public IReadOnlyList<string> Names => Presets.Keys.Concat(_data.Saved.Keys.Where(k => !Presets.ContainsKey(k)).OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase)).ToList();

    public bool IsPreset(string name) => Presets.ContainsKey(name);

    public void Load()
    {
        LastLoadWarning = null;
        try
        {
            if (!File.Exists(path)) { _data = new Data(); return; }
            _data = JsonSerializer.Deserialize<Data>(File.ReadAllText(path), Options) ?? new Data();
            _data.Current = (_data.Current ?? new WorkspaceLayout()).Normalized();
            _data.Saved = new Dictionary<string, WorkspaceLayout>((_data.Saved ?? []).ToDictionary(kv => kv.Key, kv => kv.Value.Normalized()), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            _data = new Data();
            LastLoadWarning = "Layout do workspace inválido ou corrompido; usei o padrão.";
        }
    }

    public void Save()
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(_data, Options));
    }

    /// <summary>Guarda o layout atual com um nome. Recusa nomes vazios e os predefinidos.</summary>
    public bool SaveAs(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Length > 40 || IsPreset(name)) return false;
        _data.Saved[name] = _data.Current.Clone();
        return true;
    }

    /// <summary>Torna o layout de <paramref name="name"/> o atual.</summary>
    public bool Apply(string name)
    {
        if (Presets.TryGetValue(name, out var preset)) _data.Current = preset.Clone();
        else if (_data.Saved.TryGetValue(name, out var saved)) _data.Current = saved.Clone();
        else return false;
        return true;
    }

    public bool Delete(string name) => !IsPreset(name) && _data.Saved.Remove(name);
}
