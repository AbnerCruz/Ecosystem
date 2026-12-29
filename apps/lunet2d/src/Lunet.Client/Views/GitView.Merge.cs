using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Git;

namespace Lunet.Client.Views;

public sealed partial class GitView
{
    /// <summary>
    /// Receives the server's versions and merges them into this line (pull). Saves open documents first; with
    /// uncommitted changes it blocks and offers to commit first or cancel — same pattern as switching lines.
    /// On conflict, leaves the merge open for the conflict list.
    /// </summary>
    public Task<string> ReceiveAsync()
    {
        if (_remoteBusy) return Task.FromResult(_remoteStatus ?? "");
        if (RemoteUrl is null) return Remote("Recebendo…", (_, _, _) => Task.FromResult(""));
        try
        {
            SaveBeforeGit();
            var repo = GitRepository.Open(_directory);
            if (repo.IsMerging) throw new GitException("Há um merge em andamento. Conclua ou cancele o merge antes de receber de novo.");
            if (repo.GetStatus().Count > 0)
            {
                _remoteStatus = null;
                Ask("pull", "origin");
                return Task.FromResult("Há alterações pendentes.");
            }
            ClearPending();
        }
        catch (Exception e) when (IsGitFailure(e))
        {
            _remoteStatus = "Não foi possível: " + e.Message;
            MergeFailed("Não foi possível receber", e);
            return Task.FromResult(_remoteStatus);
        }

        return Remote("Recebendo…", async (repo, transport, progress) =>
        {
            var author = MergeAuthor(repo);
            var branch = repo.CurrentBranch ?? throw new GitException("Volte para uma linha antes de receber.");
            await repo.FetchAsync("origin", transport, progress);
            var tip = repo.ResolveRef($"refs/remotes/origin/{branch}") ?? throw new GitException($"A linha \"{branch}\" ainda não existe no servidor. Envie primeiro.");
            // The fetch took time: nothing may have been edited meanwhile.
            if (!_shell.TrySaveAll()) throw new InvalidOperationException($"Não foi possível salvar {_shell.LastSaveFailurePath ?? "o documento aberto"}.");
            if (repo.CurrentBranch != branch || repo.GetStatus().Count > 0)
                throw new GitException("O jogo mudou durante o recebimento. Salve uma versão e receba de novo.");
            var before = _shell.Workspace.Files().ToArray();
            MergeOutcome outcome;
            try { outcome = repo.MergeWithConflicts(tip, author, $"Mesclar origin/{branch} em {branch}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ReloadOpenWork(before);
                throw;
            }
            ReloadOpenWork(before);
            DismissGitError();
            _message = null;
            if (outcome == MergeOutcome.Conflicts)
            {
                _scroll.Offset = default;
                return "Conflito ao receber: escolha o que fica em cada arquivo.";
            }
            return outcome switch
            {
                MergeOutcome.UpToDate => "Já estava atualizado.",
                MergeOutcome.FastForward => "Recebido: o jogo está igual ao do servidor.",
                _ => "Recebido e juntado com as suas versões.",
            };
        });
    }

    private GitSignature MergeAuthor(GitRepository repo)
    {
        var account = Account;
        var name = account.Name.Length > 0 ? account.Name : repo.Config.Get("user", null, "name") ?? "";
        var email = account.Email.Length > 0 ? account.Email : repo.Config.Get("user", null, "email") ?? "";
        if (name.Length == 0 || email.Length == 0) throw new ArgumentException("Informe nome e e-mail na conta para receber versões.");
        return new GitSignature(name, email, DateTimeOffset.Now);
    }

    /// <summary>Keeps the local side of a conflicted file.</summary>
    public void ResolveConflictOurs(string path) => ResolveConflict(repo => repo.ResolveOurs(path), "Mantida a minha versão de " + path + ".");

    /// <summary>Takes the server's side of a conflicted file.</summary>
    public void ResolveConflictTheirs(string path) => ResolveConflict(repo => repo.ResolveTheirs(path), "Usada a versão do servidor de " + path + ".");

    private void ResolveConflict(Action<GitRepository> resolve, string done)
    {
        SaveBeforeGit();
        var repo = GitRepository.Open(_directory);
        ChangeTree(() => resolve(repo));
        DismissGitError();
        Say(done);
        Refresh();
    }

    /// <summary>Opens a text conflict in the editor with its markers; the editor warns while markers remain.</summary>
    public void EditConflictManually(string path)
    {
        SaveBeforeGit();
        var repo = GitRepository.Open(_directory);
        ChangeTree(() => repo.BeginManualResolution(path));
        DismissGitError();
        _close();
        _shell.WorkspaceView.OpenConflictText(path);
    }

    /// <summary>Finishes the merge commit when every conflict is resolved (no markers left).</summary>
    public ObjectId CompleteMerge()
    {
        SaveBeforeGit();
        var repo = GitRepository.Open(_directory);
        var author = MergeAuthor(repo);
        ObjectId id = default;
        ChangeTree(() => id = repo.CommitMerge(author));
        DismissGitError();
        _remoteStatus = null;
        Say("Merge concluído na versão " + id.Short + ".");
        Refresh();
        return id;
    }

    /// <summary>Aborts the merge and restores the files to how they were before receiving.</summary>
    public void CancelMerge()
    {
        SaveBeforeGit();
        var repo = GitRepository.Open(_directory);
        ChangeTree(repo.AbortMerge);
        DismissGitError();
        _remoteStatus = null;
        Say("Merge cancelado. O jogo voltou ao estado anterior ao recebimento.", LunetTokens.Color.Info);
        Refresh();
    }

    private void ConflictsSection(GitRepository repo)
    {
        var conflicts = repo.Conflicts();
        var unresolved = conflicts.Count(c => !c.Resolved);
        _page.Children.Add(Section(unresolved == 0
            ? "Conflitos resolvidos"
            : $"Conflitos ao receber ({unresolved} pendente{(unresolved == 1 ? "" : "s")})"));
        _page.Children.Add(Notice(unresolved == 0
            ? "Todos os arquivos foram resolvidos. Conclua o merge para gravar a versão juntada."
            : "Você e o servidor mudaram os mesmos arquivos. Escolha o que fica em cada um.", LunetTokens.Color.Warning));

        var list = new StackPanel { Spacing = LunetTokens.Space.S, Name = "ConflictList" };
        foreach (var conflict in conflicts)
        {
            var path = conflict.Path;
            var card = new StackPanel { Spacing = LunetTokens.Space.Xxs, Name = "Conflict:" + path };
            var status = conflict.Resolved
                ? conflict.Choice switch { "ours" => "Resolvido: a minha", "theirs" => "Resolvido: a do servidor", _ => "Resolvido: editado" }
                : conflict.IsBinary ? "Arquivo binário: escolha um lado"
                : conflict.Choice == "manual" ? "Ainda há marcadores de conflito" : "Pendente";
            var title = LunetUi.Text(path, LunetTokens.Type.Callout, LunetTokens.Color.TextPrimary, FontWeight.SemiBold);
            title.Name = "ConflictTitle:" + path;
            card.Children.Add(title);
            var state = LunetUi.Text(status, LunetTokens.Type.Label, conflict.Resolved ? LunetTokens.Color.Success : LunetTokens.Color.Warning);
            state.Name = "ConflictStatus:" + path;
            card.Children.Add(state);
            card.Children.Add(Wide("Manter a minha", ButtonKind.Secondary, () => RunMerge("Não foi possível resolver o conflito", () => ResolveConflictOurs(path)), "ConflictOurs:" + path));
            card.Children.Add(Wide("Usar a do servidor", ButtonKind.Secondary, () => RunMerge("Não foi possível resolver o conflito", () => ResolveConflictTheirs(path)), "ConflictTheirs:" + path));
            if (!conflict.IsBinary)
                card.Children.Add(Wide("Editar manualmente", ButtonKind.Secondary, () => RunMerge("Não foi possível abrir o conflito", () => EditConflictManually(path)), "ConflictEdit:" + path));
            list.Children.Add(new Border
            {
                Child = card, Padding = new Thickness(LunetTokens.Space.S),
                Background = LunetTokens.Brush(LunetTokens.Color.Surface), CornerRadius = new CornerRadius(LunetTokens.Radius.M),
            });
        }
        _page.Children.Add(list);

        var finish = Wide("Concluir merge", ButtonKind.Primary, () => RunMerge("Não foi possível concluir o merge", () => CompleteMerge()), "CompleteMerge");
        finish.IsEnabled = unresolved == 0;
        finish.Opacity = finish.IsEnabled ? 1 : 0.5;
        _page.Children.Add(finish);
        _page.Children.Add(Wide("Cancelar merge", ButtonKind.Destructive, () => RunMerge("Não foi possível cancelar o merge", CancelMerge), "CancelMerge"));
    }

    private static bool IsGitFailure(Exception e) => e is GitException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException;

    private void RunMerge(string title, Action action)
    {
        try { action(); }
        catch (Exception e) when (IsGitFailure(e)) { MergeFailed(title, e); }
    }

    private void MergeFailed(string title, Exception e)
    {
        _message = null;
        Refresh();
        if (_shell.Notifications.Current?.Kind != ShellNotifications.KindSave)
            _shell.ReportError(ShellNotifications.KindGit, title, e.Message);
    }

    private void DismissGitError()
    {
        if (_shell.Notifications.Current?.Kind == ShellNotifications.KindGit) _shell.Notifications.Dismiss();
    }
}
