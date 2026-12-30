using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Lunet.Client.Ui;
using Lunet.Editor;

namespace Lunet.Client.Views;

/// <summary>
/// Tooltip de símbolo do editor (hover do mouse ou «Info do símbolo»): assinatura Roslyn e resumo XML-doc quando
/// existir. Não recebe foco nem toque.
/// </summary>
public sealed class CodeHoverPopup : Border
{
    private readonly TextBlock _signature = new()
    {
        FontFamily = LunetTokens.MonoFont,
        FontSize = LunetTokens.Type.Label,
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
        ClipToBounds = true;
        Name = "CodeHoverPopup";
        AutomationProperties.SetName(this, "Informação do símbolo");
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        Background = LunetTokens.Brush(LunetTokens.Color.SurfaceOverlay);
        BorderBrush = LunetTokens.Brush(LunetTokens.Color.BorderStrong);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(LunetTokens.Radius.M);
        MaxWidth = 420;
        Padding = new Thickness(LunetTokens.Space.S, LunetTokens.Space.Xs);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Child = new StackPanel { Children = { _signature, _docs } };
    }

    public bool IsOpen => IsVisible;
    public string? SignatureText => IsVisible ? _signature.Text : null;
    public string? DocumentationText => IsVisible && _docs.IsVisible ? _docs.Text : null;

    public void Show(HoverInfo info)
    {
        _signature.Text = info.Signature;
        _docs.Text = info.Documentation ?? "";
        _docs.IsVisible = !string.IsNullOrWhiteSpace(info.Documentation);
        AutomationProperties.SetHelpText(this, _docs.IsVisible ? info.Signature + ". " + info.Documentation : info.Signature);
        IsVisible = true;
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
