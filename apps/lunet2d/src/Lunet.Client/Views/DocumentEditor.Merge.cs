using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Lunet.Client.Ui;
using Lunet.Git;

namespace Lunet.Client.Views;

public sealed partial class DocumentEditor
{
    private Func<string, bool>? _mergeMarkers;
    private TextBlock? _mergeWarning;

    private void LoadMergeConflict(string? path)
    {
        _mergeMarkers = null;
        _mergeWarning = null;
        if (path is null || _shell.Workspace.Project?.Files.LocalDirectory is not { } directory) return;
        try
        {
            if (!GitRepository.IsRepository(directory)) return;
            var repo = GitRepository.Open(directory);
            if (repo.IsMerging && repo.Conflicts().Any(c => c.Path == path && !c.IsBinary))
                _mergeMarkers = repo.ConflictMarkerCheck(path);
        }
        catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException or InvalidDataException) { }
    }

    private Control MergeBar()
    {
        _mergeWarning = LunetUi.Text("", LunetTokens.Type.Label, LunetTokens.Color.Warning, FontWeight.SemiBold);
        _mergeWarning.Name = "MergeConflictWarning";
        _mergeWarning.VerticalAlignment = VerticalAlignment.Center;
        var back = LunetUi.Button("Voltar ao merge", ButtonKind.Secondary, null, () =>
        {
            if (_shell.TrySaveAll()) _shell.WorkspaceView.OpenGit();
        });
        back.Name = "BackToMerge";
        back.MinHeight = LunetTokens.MinTouch;
        back.Margin = new Thickness(LunetTokens.Space.Xs, 0, 0, 0);
        var bar = new DockPanel { Margin = new Thickness(LunetTokens.Space.S, LunetTokens.Space.Xxs) };
        DockPanel.SetDock(back, Dock.Right);
        bar.Children.Add(back);
        bar.Children.Add(_mergeWarning);
        UpdateMergeWarning();
        return new Border { Child = bar, Background = LunetTokens.Brush(LunetTokens.Color.SurfaceRaised), Name = "MergeConflictBar" };
    }

    private void UpdateMergeWarning()
    {
        if (_mergeWarning is null || _mergeMarkers is null) return;
        var marked = _mergeMarkers(_surface.Text);
        _mergeWarning.Text = marked ? "Remova os marcadores <<<<<<<, ======= e >>>>>>>." : "Conflito resolvido.";
        _mergeWarning.Foreground = LunetTokens.Brush(marked ? LunetTokens.Color.Warning : LunetTokens.Color.Success);
    }
}
