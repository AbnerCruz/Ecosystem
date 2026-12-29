using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Lunet.Client.Ui;
using Lunet.Editor;

namespace Lunet.Client.Views;

/// <summary>
/// Tooltip de símbolo do editor (hover ~500 ms no desktop, toque longo / «Info do símbolo»): assinatura Roslyn e
/// resumo XML-doc quando existir. Sem rede. Nome estável para a jornada do CI.
/// </summary>
public sealed class CodeHoverPopup : Border
{
    private readonly TextBlock _signature = new()
    {
        FontFamily = LunetTokens.MonoFont,
        FontSize = LunetTokens.Type.Callout,
        Foreground = LunetTokens.Brush(LunetTokens.Color.Code),
        TextWrapping = TextWrapping.Wrap,
    };
    private readonly TextBlock _docs = new()
    {
        FontSize = LunetTokens.Type.Caption,
        Foreground = LunetTokens.Brush(LunetTokens.Color.TextSecondary),
        TextWrapping = TextWrapping.Wrap,
        IsVisible = false,
        Margin = new Thickness(0, LunetTokens.Space.Xxs, 0, 0),
    };

    public CodeHoverPopup()
    {
        IsVisible = false;
        Focusable = false;
        IsHitTestVisible = false;
        Name = "CodeHoverPopup";
        AutomationProperties.SetName(this, "Informação do símbolo");
        Background = LunetTokens.Brush(LunetTokens.Color.SurfaceOverlay);
        BorderBrush = LunetTokens.Brush(LunetTokens.Color.BorderStrong);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(LunetTokens.Radius.M);
        MaxWidth = 420;
        Padding = new Thickness(LunetTokens.Space.S);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(LunetTokens.Space.S);
        Child = new StackPanel { Children = { _signature, _docs } };
    }

    public bool IsOpen => IsVisible;
    public string? SignatureText => IsVisible ? _signature.Text : null;
    public string? DocumentationText => IsVisible && _docs.IsVisible ? _docs.Text : null;

    public void Show(HoverInfo info, Thickness? margin = null)
    {
        _signature.Text = info.Signature;
        if (string.IsNullOrWhiteSpace(info.Documentation))
        {
            _docs.Text = "";
            _docs.IsVisible = false;
        }
        else
        {
            _docs.Text = info.Documentation;
            _docs.IsVisible = true;
        }
        if (margin is { } m) Margin = m;
        IsVisible = true;
        AutomationProperties.SetHelpText(this, info.Documentation ?? info.Kind);
    }

    public bool Close()
    {
        if (!IsVisible) return false;
        IsVisible = false;
        _signature.Text = "";
        _docs.Text = "";
        _docs.IsVisible = false;
        return true;
    }
}
