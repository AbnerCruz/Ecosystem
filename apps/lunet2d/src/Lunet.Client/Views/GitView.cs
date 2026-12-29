using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Git;

namespace Lunet.Client.Views;

/// <summary>
/// Versões (Git) of the game in the shell (P6), in plain words: what changed since the last version, save a version
/// with a sentence, and the list of versions with what each one changed. Built on Lunet.Git (no external git). Sending
/// to and receiving from a remote (GitHub and others) is here too: the address, the account (token in the app's private
/// storage) and Receber/Enviar. Also: local lines (branches), switch with a block when dirty, revert (new commit) and
/// discard a file — each with confirmation; never rewrite history and never discard without asking.
/// </summary>
public sealed class GitView : UserControl
{
    private const string DefaultIgnore = ".lunet/\nbin/\nobj/\n*.lunet-tmp\n";
    private readonly LunetShell _shell;
    private readonly Action _close;
    private readonly StackPanel _page = new() { Spacing = LunetTokens.Space.S };
    private readonly string _directory;
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);
    private string? _message;
    private string? _pendingKind;   // switch | revert | discard
    private string? _pendingTarget; // branch name, commit hex, or file path

    public GitView(LunetShell shell, Action close)
    {
        _shell = shell;
        _close = close;
        _directory = shell.Workspace.Project!.Directory;
        Background = LunetTokens.Brush(LunetTokens.Color.Background);
        var back = LunetUi.IconButton(LunetIcons.Back, "Voltar", () => Close());
        var bar = new DockPanel { Height = 56, Margin = new Thickness(LunetTokens.Space.Xxs, 0, LunetTokens.Space.M, 0) };
        DockPanel.SetDock(back, Dock.Left);
        bar.Children.Add(back);
        var title = LunetUi.Title("Versões");
        title.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(title);
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = new Border { Child = _page, MaxWidth = 760, Padding = new Thickness(LunetTokens.Space.M, 0, LunetTokens.Space.M, LunetTokens.Space.Xl) } });
        Content = root;
        Refresh();
    }

    public bool IsRepository => GitRepository.IsRepository(_directory);

    /// <summary>Pending confirmation kind (<c>switch</c>, <c>revert</c>, <c>discard</c>), or null.</summary>
    public string? PendingAction => _pendingKind;

    /// <summary>Target of the pending confirmation (branch, commit hex, or file path).</summary>
    public string? PendingTarget => _pendingTarget;

    /// <summary>Current line name, or null when HEAD is detached / no repo.</summary>
    public string? CurrentBranchName => IsRepository ? GitRepository.Open(_directory).CurrentBranch : null;

    /// <summary>Local branches only (no remotes), current first.</summary>
    public IReadOnlyList<BranchInfo> LocalBranches() =>
        !IsRepository ? [] : GitRepository.Open(_directory).Branches(includeRemote: false);

    public bool Close() { _close(); return true; }

    /// <summary>Starts the history (git init with the game's ignore list).</summary>
    public void Start()
    {
        GitRepository.Init(_directory);
        var ignore = Path.Combine(_directory, ".gitignore");
        if (!File.Exists(ignore)) File.WriteAllText(ignore, DefaultIgnore);
        Refresh();
    }

    /// <summary>Saves a version of everything that changed (stage all + commit). Returns the new version's id.</summary>
    public ObjectId? SaveVersion(string message, string name, string email)
    {
        _shell.SaveAll(); // what is open is part of the version
        var repo = GitRepository.Open(_directory);
        var config = repo.Config;
        config.Set("user", null, "name", name.Trim());
        config.Set("user", null, "email", email.Trim());
        config.Save();
        repo.StageAll();
        var id = repo.Commit(message.Trim(), new GitSignature(name.Trim(), email.Trim(), DateTimeOffset.Now));
        var switchAfter = _pendingKind == "switch" ? _pendingTarget : null;
        ClearPending();
        _message = "Versão salva.";
        if (switchAfter is { } branch)
        {
            // "commitar antes": after a successful save, finish the blocked switch.
            if (TrySwitchBranch(branch)) _message = "Versão salva. Linha ativa: " + CurrentBranchName;
            else _message = "Versão salva.";
            return id;
        }
        Refresh();
        return id;
    }

    /// <summary>Creates a local line from the current tip and switches to it (working tree unchanged).</summary>
    public void CreateBranch(string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Escreva um nome para a linha (sem espaços).");
        _shell.SaveAll();
        var repo = GitRepository.Open(_directory);
        repo.CheckoutNewBranch(name);
        AfterTreeChanged("Linha criada e ativa: " + name);
    }

    /// <summary>
    /// Switches to an existing local line. When tracked changes would be lost, blocks with a clear warning
    /// (commit first or cancel) — never discards without a separate confirmation. Returns false when blocked.
    /// </summary>
    public bool TrySwitchBranch(string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Informe a linha.");
        _shell.SaveAll();
        var repo = GitRepository.Open(_directory);
        if (name == repo.CurrentBranch)
        {
            ClearPending();
            _message = "Já está nesta linha.";
            Refresh();
            return true;
        }
        if (HasTrackedPending(repo))
        {
            _pendingKind = "switch";
            _pendingTarget = name;
            _message = null;
            Refresh();
            return false;
        }
        try
        {
            repo.Checkout(name);
            ClearPending();
            AfterTreeChanged("Linha ativa: " + repo.CurrentBranch);
            return true;
        }
        catch (GitException e) when (WouldLoseLocalChanges(e))
        {
            _pendingKind = "switch";
            _pendingTarget = name;
            _message = null;
            Refresh();
            return false;
        }
    }

    /// <summary>Asks for confirmation before creating a revert commit for <paramref name="id"/>.</summary>
    public void RequestRevert(ObjectId id)
    {
        _pendingKind = "revert";
        _pendingTarget = id.Hex;
        _message = null;
        Refresh();
    }

    /// <summary>Asks for confirmation before discarding unstaged changes of <paramref name="path"/>.</summary>
    public void RequestDiscard(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Informe o arquivo.");
        _pendingKind = "discard";
        _pendingTarget = path;
        _message = null;
        Refresh();
    }

    /// <summary>Confirms the pending switch / revert / discard. Never discards without this step.</summary>
    public void ConfirmPending()
    {
        if (_pendingKind is null || _pendingTarget is null) return;
        var kind = _pendingKind;
        var target = _pendingTarget;
        Run(() =>
        {
            switch (kind)
            {
                case "switch":
                    ClearPending();
                    if (!TrySwitchBranch(target))
                        throw new InvalidOperationException("Ainda há alterações não commitadas. Salve uma versão antes de trocar, ou cancele.");
                    break;
                case "revert":
                    ClearPending();
                    RevertCommit(ObjectId.Parse(target));
                    break;
                case "discard":
                    ClearPending();
                    DiscardFile(target);
                    break;
            }
        });
    }

    /// <summary>Cancels the pending confirmation without changing the repository.</summary>
    public void CancelPending()
    {
        ClearPending();
        _message = "Cancelado.";
        Refresh();
    }

    /// <summary>
    /// Creates a new commit that undoes <paramref name="id"/> (never rewrites history). On conflict, aborts
    /// cleanly, warns on <see cref="ShellNotifications"/>, and leaves the repository usable.
    /// </summary>
    public ObjectId? RevertCommit(ObjectId id)
    {
        _shell.SaveAll();
        var repo = GitRepository.Open(_directory);
        var (name, email) = Author(repo);
        var before = repo.Head;
        try
        {
            var revert = repo.Revert(id, new GitSignature(name, email, DateTimeOffset.Now));
            AfterTreeChanged("Revertido: novo commit " + revert.Short);
            return revert;
        }
        catch (GitException e)
        {
            // Revert throws before mutating the tree when it cannot apply; ensure we stay clean and warn.
            var after = GitRepository.Open(_directory);
            var dirty = after.GetStatus().Where(s => s.Staged != FileChange.None || s.Unstaged is FileChange.Modified or FileChange.Deleted).ToList();
            if (dirty.Count > 0 || after.Head != before)
            {
                // Defensive: should not happen with Lunet.Git.Revert; surface loudly if it ever does.
                _shell.ReportError(ShellNotifications.KindGit, "Revert com conflito",
                    "O revert não pôde ser concluído e o repositório pode precisar de atenção: " + e.Message,
                    new ShellNotificationAction("Fechar", () => _shell.Notifications.Dismiss(), "ErrorBannerClose"));
            }
            else
            {
                _shell.ReportError(ShellNotifications.KindGit, "Não foi possível reverter",
                    e.Message + " O histórico não foi alterado.",
                    new ShellNotificationAction("Fechar", () => _shell.Notifications.Dismiss(), "ErrorBannerClose"));
            }
            _message = null;
            Refresh();
            return null;
        }
    }

    /// <summary>Discards unstaged changes of one file (after confirmation). Reloads open documents.</summary>
    public void DiscardFile(string path)
    {
        _shell.SaveAll();
        var repo = GitRepository.Open(_directory);
        repo.DiscardChanges(path);
        AfterTreeChanged("Alterações de " + path + " descartadas.");
    }

    public void Refresh()
    {
        _page.Children.Clear();
        if (!IsRepository)
        {
            _page.Children.Add(LunetUi.EmptyState(LunetIcons.Folder, "Este jogo ainda não guarda versões",
                "Comece o histórico para salvar versões do jogo e voltar a elas quando quiser. Fica tudo dentro da pasta do jogo (Git).",
                Named(LunetUi.Button("Começar o histórico", ButtonKind.Primary, LunetIcons.Plus, () => Run(Start)), "StartHistory")));
            return;
        }
        GitRepository repo;
        IReadOnlyList<StatusEntry> status;
        IReadOnlyList<CommitInfo> log;
        IReadOnlyList<BranchInfo> branches;
        try
        {
            _shell.SaveAll();
            repo = GitRepository.Open(_directory);
            status = repo.GetStatus().Where(s => s.Staged != FileChange.None || s.Unstaged != FileChange.None).ToArray();
            log = repo.Head is null ? [] : repo.Log(50);
            branches = repo.Branches(includeRemote: false);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            _page.Children.Add(Notice("Não foi possível ler o histórico: " + e.Message, LunetTokens.Color.Danger));
            return;
        }
        if (_message is { } note) _page.Children.Add(Notice(note, note.StartsWith("Cancel", StringComparison.Ordinal) ? LunetTokens.Color.Info : LunetTokens.Color.Success));
        var branchLabel = LunetUi.Text(repo.CurrentBranch is { } branch ? "Linha: " + branch : "Linha: (commit solto)", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);
        branchLabel.Name = "CurrentBranch";
        _page.Children.Add(branchLabel);

        if (_pendingKind is { } pending) PendingSection(pending, repo, status);

        // ---- local lines ----
        BranchesSection(branches);

        // ---- changes and saving a version ----
        _page.Children.Add(Section(status.Count == 0 ? "Nada mudou desde a última versão" : $"Mudanças ({status.Count})"));
        foreach (var entry in status)
        {
            var change = entry.Unstaged != FileChange.None ? entry.Unstaged : entry.Staged;
            var path = entry.Path;
            var row = new DockPanel();
            if (entry.Unstaged != FileChange.None)
            {
                var discard = Named(LunetUi.Button("Descartar", ButtonKind.Ghost, null, () => RequestDiscard(path)), "Discard:" + path);
                discard.MinHeight = LunetTokens.MinTouch;
                discard.MinWidth = LunetTokens.MinTouch;
                DockPanel.SetDock(discard, Dock.Right);
                row.Children.Add(discard);
            }
            row.Children.Add(Expandable("change:" + path, $"{Badge(change)}  {path}",
                () => SafeDiff(() => repo.DiffWorking(path) is { Length: > 0 } d ? d : repo.DiffStaged(path))));
            _page.Children.Add(row);
        }
        if (status.Count > 0)
        {
            var name = repo.Config.Get("user", null, "name") ?? "";
            var email = repo.Config.Get("user", null, "email") ?? "";
            var message = Box("Ex.: inimigos mais rápidos na fase 2", "", "VersionMessage");
            _page.Children.Add(LunetUi.Field("O que mudou nesta versão?", message));
            TextBox? nameBox = null, emailBox = null;
            if (name.Length == 0 || email.Length == 0)
            {
                nameBox = Box("Ex.: Ana Souza", name, "AuthorName");
                emailBox = Box("voce@exemplo.com", email, "AuthorEmail");
                _page.Children.Add(LunetUi.Field("Seu nome", nameBox, "Quem assina as versões (fica neste jogo)."));
                _page.Children.Add(LunetUi.Field("Seu e-mail", emailBox));
            }
            var saveLabel = _pendingKind == "switch" ? "Salvar versão e trocar" : "Salvar versão";
            var save = LunetUi.Button(saveLabel, ButtonKind.Primary, LunetIcons.Check, () => Run(() =>
            {
                var text = message.Text ?? "";
                var who = nameBox?.Text ?? name;
                var mail = emailBox?.Text ?? email;
                if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Escreva em uma frase o que mudou.");
                if (string.IsNullOrWhiteSpace(who) || string.IsNullOrWhiteSpace(mail)) throw new ArgumentException("Informe nome e e-mail para assinar a versão.");
                SaveVersion(text, who, mail);
            }));
            save.Name = "SaveVersion";
            save.HorizontalAlignment = HorizontalAlignment.Stretch;
            save.MinHeight = 52;
            _page.Children.Add(save);
        }

        // ---- history ----
        _page.Children.Add(Section(log.Count == 0 ? "Nenhuma versão salva ainda" : "Versões"));
        foreach (var commit in log)
        {
            var id = commit.Id;
            var block = new DockPanel();
            if (commit.Parents.Count == 1)
            {
                var revert = Named(LunetUi.Button("Reverter", ButtonKind.Ghost, null, () => RequestRevert(id)), "Revert:" + id.Short);
                revert.MinHeight = LunetTokens.MinTouch;
                DockPanel.SetDock(revert, Dock.Right);
                block.Children.Add(revert);
            }
            block.Children.Add(Expandable("commit:" + id, $"{commit.Summary}\n{commit.Author.Name} · {commit.Author.When.ToLocalTime():dd/MM/yyyy HH:mm}",
                () => SafeDiff(() => string.Join("\n", repo.CommitChanges(id).Select(f => $"{Badge(f.Change)}  {f.Path}")))));
            _page.Children.Add(block);
        }

        RemoteSection(repo);
    }

    private void PendingSection(string kind, GitRepository repo, IReadOnlyList<StatusEntry> status)
    {
        var target = _pendingTarget ?? "";
        string text = kind switch
        {
            "switch" => $"Há alterações não commitadas. Salve uma versão antes de trocar para «{target}», ou cancele. Nada será descartado sem confirmação.",
            "revert" => $"Criar um novo commit que desfaz «{Summarize(repo, target)}»? O histórico antigo permanece.",
            "discard" => $"As alterações de «{target}» serão perdidas e não dá para desfazer.",
            _ => "Confirme a ação.",
        };
        _page.Children.Add(Notice(text, LunetTokens.Color.Warning));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = LunetTokens.Space.S };
        if (kind is "revert" or "discard" || (kind == "switch" && status.Count == 0))
        {
            var okLabel = kind switch { "discard" => "Descartar", "revert" => "Reverter", _ => "Trocar" };
            var ok = Named(LunetUi.Button(okLabel, kind == "discard" ? ButtonKind.Destructive : ButtonKind.Primary, null, ConfirmPending), "ConfirmPending");
            ok.MinHeight = LunetTokens.MinTouch;
            actions.Children.Add(ok);
        }
        var cancel = Named(LunetUi.Button("Cancelar", ButtonKind.Ghost, null, CancelPending), "CancelPending");
        cancel.MinHeight = LunetTokens.MinTouch;
        actions.Children.Add(cancel);
        _page.Children.Add(actions);
    }

    private void BranchesSection(IReadOnlyList<BranchInfo> branches)
    {
        _page.Children.Add(Section("Linhas"));
        var nameBox = Box("ex.: experimento", "", "BranchName");
        var create = Named(LunetUi.Button("Criar linha", ButtonKind.Secondary, LunetIcons.Plus, () => Run(() => CreateBranch(nameBox.Text ?? ""))), "CreateBranch");
        create.MinHeight = LunetTokens.MinTouch;
        var row = new DockPanel();
        DockPanel.SetDock(create, Dock.Right);
        create.Margin = new Thickness(LunetTokens.Space.Xs, 0, 0, 0);
        row.Children.Add(create);
        row.Children.Add(nameBox);
        _page.Children.Add(LunetUi.Field("Nova linha a partir da atual", row));

        var list = new StackPanel { Spacing = LunetTokens.Space.Xxs, Name = "BranchList" };
        if (branches.Count == 0) list.Children.Add(LunetUi.Secondary("Sem linhas ainda: salve a primeira versão."));
        foreach (var branch in branches)
        {
            var captured = branch.Name;
            var label = (branch.IsCurrent ? "● " : "○ ") + branch.Name + " · " + branch.Id.Short;
            if (branch.IsCurrent)
            {
                var current = LunetUi.Text(label, LunetTokens.Type.Callout, LunetTokens.Color.TextPrimary, FontWeight.SemiBold);
                current.Name = "BranchCurrent:" + captured;
                list.Children.Add(current);
            }
            else
            {
                var switchTo = Named(LunetUi.Button(label, ButtonKind.Ghost, null, () => Run(() =>
                {
                    if (!TrySwitchBranch(captured) && PendingAction == "switch")
                    { /* blocked: pending section shows the warning */ }
                })), "SwitchBranch:" + captured);
                switchTo.HorizontalAlignment = HorizontalAlignment.Stretch;
                switchTo.HorizontalContentAlignment = HorizontalAlignment.Left;
                switchTo.MinHeight = LunetTokens.MinTouch;
                list.Children.Add(switchTo);
            }
        }
        _page.Children.Add(list);
    }

    private void AfterTreeChanged(string success)
    {
        _shell.WorkspaceView.ReloadFromDisk();
        _message = success;
        Refresh();
    }

    private void ClearPending()
    {
        _pendingKind = null;
        _pendingTarget = null;
    }

    private static bool HasTrackedPending(GitRepository repo) =>
        repo.GetStatus().Any(s => s.Staged != FileChange.None || s.Unstaged is FileChange.Modified or FileChange.Deleted);

    private static bool WouldLoseLocalChanges(GitException e) =>
        e.Message.Contains("alterações locais", StringComparison.OrdinalIgnoreCase)
        || e.Message.Contains("não commitadas", StringComparison.OrdinalIgnoreCase);

    private static string Summarize(GitRepository repo, string hex)
    {
        if (!ObjectId.TryParse(hex, out var id)) return hex;
        try { return repo.GetCommit(id).Summary; }
        catch { return id.Short; }
    }

    private (string Name, string Email) Author(GitRepository repo)
    {
        var account = Account;
        var name = account.Name.Length > 0 ? account.Name : repo.Config.Get("user", null, "name") ?? "";
        var email = account.Email.Length > 0 ? account.Email : repo.Config.Get("user", null, "email") ?? "";
        if (name.Length == 0 || email.Length == 0)
            throw new ArgumentException("Informe nome e e-mail (conta ou ao salvar uma versão) para assinar o revert.");
        return (name, email);
    }

    // ---------- Sending and receiving (remote) ----------

    private bool _accountOpen;
    private string? _remoteStatus;
    private bool _remoteBusy;

    public string? RemoteUrl => GitRepository.IsRepository(_directory) ? GitRepository.Open(_directory).Remotes().FirstOrDefault(r => r.Name == "origin")?.Url : null;
    public GitAccount Account => new GitAccountStore(_shell.GitAccountPath).Load();
    public string? RemoteStatus => _remoteStatus;

    public void SetRemoteUrl(string url)
    {
        url = url.Trim();
        if (url.Length == 0) throw new ArgumentException("Cole o endereço do repositório (https://…).");
        GitRepository.Open(_directory).SetRemote("origin", url);
        _remoteStatus = "Endereço salvo.";
        Refresh();
    }

    public void OpenAccount() { _accountOpen = true; Refresh(); }

    public void SaveAccount(GitAccount account)
    {
        new GitAccountStore(_shell.GitAccountPath).Save(account);
        _accountOpen = false;
        _remoteStatus = "Conta salva.";
        Refresh();
    }

    /// <summary>Receives the server's versions and merges them into this line (pull).</summary>
    public Task<string> ReceiveAsync() => Remote("Recebendo…", async (repo, transport, progress) =>
    {
        var account = Account;
        var name = account.Name.Length > 0 ? account.Name : repo.Config.Get("user", null, "name") ?? "";
        var email = account.Email.Length > 0 ? account.Email : repo.Config.Get("user", null, "email") ?? "";
        if (name.Length == 0 || email.Length == 0) throw new ArgumentException("Informe nome e e-mail na conta para receber versões.");
        var outcome = await repo.PullAsync("origin", transport, new GitSignature(name, email, DateTimeOffset.Now), progress);
        _shell.WorkspaceView.ReloadFromDisk();
        return outcome switch { MergeOutcome.UpToDate => "Já estava atualizado.", MergeOutcome.FastForward => "Recebido: o jogo está igual ao do servidor.", _ => "Recebido e juntado com as suas versões." };
    });

    /// <summary>Sends this line's versions to the server (push).</summary>
    public Task<string> SendAsync() => Remote("Enviando…", async (repo, transport, progress) =>
    {
        var branch = repo.CurrentBranch ?? throw new ArgumentException("Volte para uma linha antes de enviar.");
        if (repo.Head is null) throw new ArgumentException("Salve uma versão antes de enviar.");
        var result = await repo.PushAsync("origin", branch, transport, progress: progress);
        return result.UpToDate ? "O servidor já tinha estas versões." : $"Enviado para {branch}.";
    });

    private async Task<string> Remote(string busy, Func<GitRepository, IGitTransport, IProgress<string>, Task<string>> operation)
    {
        if (_remoteBusy) return _remoteStatus ?? "";
        var url = RemoteUrl;
        if (url is null) { _remoteStatus = "Informe o endereço do repositório primeiro."; Refresh(); return _remoteStatus; }
        _remoteBusy = true;
        _remoteStatus = busy;
        Refresh();
        try
        {
            _shell.SaveAll();
            var repo = GitRepository.Open(_directory);
            var progress = new Progress<string>(p => { if (_remoteBusy) { _remoteStatus = p; Refresh(); } });
            _remoteStatus = await operation(repo, _shell.GitTransport(url, Account), progress);
        }
        catch (Exception e) when (e is GitException or IOException or HttpRequestException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or TaskCanceledException)
        {
            _remoteStatus = "Não foi possível: " + e.Message;
        }
        finally { _remoteBusy = false; }
        Refresh();
        return _remoteStatus!;
    }

    private void RemoteSection(GitRepository repo)
    {
        _page.Children.Add(Section("Enviar e receber (GitHub e outros)"));
        var url = repo.Remotes().FirstOrDefault(r => r.Name == "origin")?.Url ?? "";
        var account = Account;
        if (_remoteStatus is { } status)
            _page.Children.Add(Notice(status, status.StartsWith("Não foi possível", StringComparison.Ordinal) ? LunetTokens.Color.Danger : LunetTokens.Color.Success));
        var address = Box("https://github.com/voce/jogo.git", url, "RemoteUrl");
        Avalonia.Input.TextInput.TextInputOptions.SetContentType(address, Avalonia.Input.TextInput.TextInputContentType.Url);
        var saveUrl = Named(LunetUi.Button("Salvar", ButtonKind.Secondary, null, () => Run(() => SetRemoteUrl(address.Text ?? ""))), "SaveRemote");
        var urlRow = new DockPanel();
        DockPanel.SetDock(saveUrl, Dock.Right);
        saveUrl.Margin = new Thickness(LunetTokens.Space.Xs, 0, 0, 0);
        urlRow.Children.Add(saveUrl);
        urlRow.Children.Add(address);
        _page.Children.Add(LunetUi.Field("Endereço do repositório", urlRow, "https:// do GitHub, GitLab ou outro servidor Git."));
        if (url.Length > 0)
        {
            var actions = new Avalonia.Controls.Primitives.UniformGrid { Columns = 2 };
            var receive = Named(LunetUi.Button("Receber", ButtonKind.Secondary, LunetIcons.Download, () => _ = ReceiveAsync()), "Receive");
            var send = Named(LunetUi.Button("Enviar", ButtonKind.Secondary, LunetIcons.Share, () => _ = SendAsync()), "Send");
            foreach (var b in new[] { receive, send }) { b.MinHeight = 52; b.HorizontalAlignment = HorizontalAlignment.Stretch; b.Margin = new Thickness(LunetTokens.Space.Xxs); b.Opacity = _remoteBusy ? 0.5 : 1; actions.Children.Add(b); }
            _page.Children.Add(actions);
        }
        var who = account.CanCommit ? $"Conta · {account.Name} <{account.Email}>" : "Conta ainda não configurada";
        var token = account.Token.Length > 0 ? "token configurado" : "sem token: só recebe de repositórios públicos";
        var header = new Button
        {
            Content = LunetUi.Text($"{who}\n{token}", LunetTokens.Type.Callout), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            MinHeight = LunetTokens.MinTouch, Padding = new Thickness(LunetTokens.Space.S), Background = LunetTokens.Brush(LunetTokens.Color.Surface),
            BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(LunetTokens.Radius.M), Name = "AccountHeader",
        };
        AutomationProperties.SetName(header, who);
        header.Click += (_, _) => { _accountOpen = !_accountOpen; Refresh(); };
        _page.Children.Add(header);
        if (!_accountOpen) return;
        var name = Box("Ex.: Ana Souza", account.Name, "AccountName");
        var email = Box("voce@exemplo.com", account.Email, "AccountEmail");
        var user = Box("Opcional no GitHub", account.Username, "AccountUser");
        var secret = Box("ghp_…", account.Token, "AccountToken");
        secret.PasswordChar = '•';
        var save = Named(LunetUi.Button("Salvar conta", ButtonKind.Secondary, LunetIcons.Check, () => Run(() => SaveAccount(new GitAccount
        {
            Name = (name.Text ?? "").Trim(), Email = (email.Text ?? "").Trim(), Username = (user.Text ?? "").Trim(), Token = (secret.Text ?? "").Trim(),
        }))), "SaveAccount");
        save.HorizontalAlignment = HorizontalAlignment.Left;
        foreach (var c in new Control[]
        {
            LunetUi.Field("Seu nome", name), LunetUi.Field("Seu e-mail", email), LunetUi.Field("Usuário do servidor", user),
            LunetUi.Field("Token de acesso", secret, "Fica só neste aparelho; nunca vai para a pasta do jogo."), save,
        }) _page.Children.Add(c);
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is GitException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _message = null;
            Refresh();
            _page.Children.Insert(0, Notice(e.Message, LunetTokens.Color.Danger));
        }
    }

    private static string SafeDiff(Func<string> diff)
    {
        try { return diff(); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException) { return e.Message; }
    }

    private static string Badge(FileChange change) => change switch
    {
        FileChange.Added or FileChange.Untracked => "novo", FileChange.Deleted => "apagado", FileChange.Modified => "mudou", _ => "",
    };

    private Control Expandable(string key, string title, Func<string> details)
    {
        var open = _open.Contains(key);
        var header = new Button
        {
            Content = LunetUi.Text(title, LunetTokens.Type.Callout), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            MinHeight = LunetTokens.MinTouch, Padding = new Thickness(LunetTokens.Space.S), Background = LunetTokens.Brush(LunetTokens.Color.Surface),
            BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(LunetTokens.Radius.M),
        };
        AutomationProperties.SetName(header, title.Replace('\n', ' '));
        header.Click += (_, _) => { if (!_open.Remove(key)) _open.Add(key); Refresh(); };
        if (!open) return header;
        var body = new SelectableTextBlock
        {
            Text = details(), FontFamily = LunetTokens.MonoFont, FontSize = LunetTokens.Type.Label, TextWrapping = TextWrapping.NoWrap,
            Foreground = LunetTokens.Brush(LunetTokens.Color.TextSecondary),
        };
        return new StackPanel
        {
            Children =
            {
                header,
                new Border
                {
                    Child = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, MaxHeight = 320 },
                    Background = LunetTokens.Brush(LunetTokens.Color.Stage), Padding = new Thickness(LunetTokens.Space.S), CornerRadius = new CornerRadius(LunetTokens.Radius.S),
                },
            },
        };
    }

    private static TextBox Box(string hint, string text, string name)
    {
        // The accessible name comes from the label around it (LunetUi.Field); the placeholder is only an example.
        return new TextBox { PlaceholderText = hint, Text = text, MinHeight = LunetTokens.MinTouch, VerticalContentAlignment = VerticalAlignment.Center, Name = name };
    }

    private static TextBlock Section(string text) => LunetUi.Section(text);

    private static Control Notice(string text, string color) => LunetUi.Notice(text, color);

    private static Button Named(Button b, string name) { b.Name = name; return b; }
}
