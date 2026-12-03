using Lunet.Graphics;

namespace Lunet;

/// <summary>Configuração de um jogo: passo de atualização e resolução virtual.</summary>
/// <example>
/// <code>
/// Configuration.VirtualWidth = 720;
/// Configuration.VirtualHeight = 1280;
/// Configuration.UpdatesPerSecond = 60;
/// Configuration.ViewportScaling = ViewportScalingMode.Fill;
/// </code>
/// </example>
public sealed class GameConfiguration
{
    /// <summary>Atualizações por segundo. Padrão: 60.</summary>
    public int UpdatesPerSecond { get => _updatesPerSecond; set { _updatesPerSecond = value; _updatesPerSecondExplicit = true; } }

    /// <summary>Largura da resolução virtual em que o jogo desenha.</summary>
    public int VirtualWidth { get => _virtualWidth; set { _virtualWidth = value; _virtualWidthExplicit = true; } }

    /// <summary>Altura da resolução virtual em que o jogo desenha.</summary>
    public int VirtualHeight { get => _virtualHeight; set { _virtualHeight = value; _virtualHeightExplicit = true; } }

    /// <summary>Ajuste de tela: Fit (padrão retrocompatível) ou Fill (sem barras, com recorte).</summary>
    public ViewportScalingMode ViewportScaling { get => _viewportScaling; set { _viewportScaling = value; _viewportScalingExplicit = true; } }

    /// <summary>Maior tempo real (s) processado por quadro; protege contra a espiral da morte.</summary>
    public double MaxFrameSeconds { get; set; } = 0.25;

    private int _updatesPerSecond = 60;
    private bool _updatesPerSecondExplicit;
    private int _virtualWidth = 360;
    private bool _virtualWidthExplicit;
    private int _virtualHeight = 640;
    private bool _virtualHeightExplicit;
    private ViewportScalingMode _viewportScaling = ViewportScalingMode.Fit;
    private bool _viewportScalingExplicit;
    internal void ApplyProjectDefaults(int width, int height, int rate, ViewportScalingMode scaling)
    {
        if (!_virtualWidthExplicit) _virtualWidth = width;
        if (!_virtualHeightExplicit) _virtualHeight = height;
        if (!_updatesPerSecondExplicit) _updatesPerSecond = rate;
        if (!_viewportScalingExplicit) _viewportScaling = scaling;
    }

    internal void Validate()
    {
        if (UpdatesPerSecond is < 1 or > 1000) throw new InvalidOperationException("UpdatesPerSecond deve estar entre 1 e 1000.");
        if (VirtualWidth < 1 || VirtualHeight < 1) throw new InvalidOperationException("A resolução virtual deve ser positiva.");
        if (MaxFrameSeconds <= 0) throw new InvalidOperationException("MaxFrameSeconds deve ser positivo.");
        if (ViewportScaling is not (ViewportScalingMode.Fit or ViewportScalingMode.Fill))
            throw new InvalidOperationException("ViewportScaling deve ser Fit ou Fill.");
    }
}
