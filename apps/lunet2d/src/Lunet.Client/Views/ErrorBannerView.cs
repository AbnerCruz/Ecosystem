using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Lunet.Client.Shell;
using Lunet.Client.Ui;

namespace Lunet.Client.Views;

/// <summary>
/// Persistent error banner at the top of the shell (Home and workspace, 320 dp and expanded).
/// Shows title, detail, offered actions and Fechar; stays until dismissed.
/// </summary>
public sealed class ErrorBannerView : UserControl
{
    private readonly ShellNotifications _notifications;
    private readonly Border _host = new()
    {
        Name = "ErrorBanner",
        Background = LunetTokens.Brush(LunetTokens.Color.DangerSoft),
        BorderBrush = LunetTokens.Brush(LunetTokens.Color.Danger),
        BorderThickness = new Thickness(0, 0, 0, 1),
        Padding = new Thickness(LunetTokens.Space.M, LunetTokens.Space.S),
        IsVisible = false,
    };

    public ErrorBannerView(ShellNotifications notifications)
    {
        _notifications = notifications;
        AutomationProperties.SetName(_host, "Banner de erro");
        Content = _host;
        IsVisible = false;
        _notifications.Changed += Rebuild;
        Rebuild();
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Rebuild(); // a publish before attach still paints once the shell is on screen
    }

    /// <summary>True while an error is on screen (tests).</summary>
    public bool IsShowing => _host.IsVisible && _notifications.Current is not null;

    public void Rebuild()
    {
        var error = _notifications.Current;
        if (error is null)
        {
            _host.Child = null;
            _host.IsVisible = false;
            IsVisible = false;
            return;
        }
        IsVisible = true;

        var secrets = error.Kind == ShellNotifications.KindSecrets;
        var compact = secrets && _notifications.StandingMinimized && _notifications.IsShowingStanding;
        _host.Background = LunetTokens.Brush(secrets ? LunetTokens.Color.InfoSoft : LunetTokens.Color.DangerSoft);
        _host.BorderBrush = LunetTokens.Brush(secrets ? LunetTokens.Color.Info : LunetTokens.Color.Danger);
        _host.Padding = compact
            ? new Thickness(LunetTokens.Space.M, LunetTokens.Space.Xxs)
            : new Thickness(LunetTokens.Space.M, LunetTokens.Space.S);

        var body = new StackPanel { Spacing = LunetTokens.Space.Xxs };
        var title = LunetUi.Text(error.Title, LunetTokens.Type.Callout,
            secrets ? LunetTokens.Color.Info : LunetTokens.Color.Danger, FontWeight.SemiBold);
        title.Name = "ErrorBannerTitle";
        body.Children.Add(title);
        if (!compact && error.Detail.Length > 0)
        {
            var detail = LunetUi.Text(error.Detail, LunetTokens.Type.Caption, LunetTokens.Color.TextPrimary);
            detail.Name = "ErrorBannerDetail";
            body.Children.Add(detail);
        }

        var actions = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, LunetTokens.Space.Xs, 0, 0) };
        foreach (var action in error.Actions)
        {
            var captured = action;
            var button = LunetUi.Button(captured.Label, ButtonKind.Secondary, null, () =>
            {
                try { captured.Invoke(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Lunet.Core.ProjectException)
                {
                    _notifications.Publish(error.Kind, error.Title, ex.Message, error.Actions.ToArray());
                }
            });
            button.Name = captured.Name ?? ("ErrorBannerAction-" + captured.Label);
            button.Margin = new Thickness(0, 0, LunetTokens.Space.Xs, LunetTokens.Space.Xxs);
            actions.Children.Add(button);
        }

        var close = LunetUi.IconButton(LunetIcons.Close, "Fechar", () =>
        {
            if (_notifications.IsShowingStanding) _notifications.ShrinkStanding();
            else _notifications.Dismiss();
        }, secrets ? LunetTokens.Color.Info : LunetTokens.Color.Danger);
        close.Name = "ErrorBannerClose";
        AutomationProperties.SetName(close, "Fechar");
        // Standing notices may shrink once via Fechar; the compact form stays while the condition holds.
        close.IsVisible = !(_notifications.IsShowingStanding && _notifications.StandingMinimized);

        var row = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(close);
        var stack = new StackPanel { Spacing = LunetTokens.Space.Xxs };
        stack.Children.Add(body);
        stack.Children.Add(actions);
        row.Children.Add(stack);

        _host.Child = row;
        _host.IsVisible = true;
        AutomationProperties.SetName(_host, "Banner de erro: " + error.Title);
    }
}
