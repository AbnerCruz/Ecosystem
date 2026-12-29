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
    private readonly Border _feedback = new() { Name = "GitFeedback", MaxWidth = 760, IsVisible = false };
    private readonly ScrollViewer _scroll;
    private readonly string _directory;
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);
    private string? _message;
    private string _messageColor = LunetTokens.Color.Success;
    private string? _pendingKind;   // switch | revert | discard
    private string? _pendingTarget; // branch name, commit hex, or file path
    private TextBox? _versionMessage;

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
        // Confirmations and results stay in sight wherever the list is scrolled.
        DockPanel.SetDock(_feedback, Dock.Top);
        root.Children.Add(_feedback);
        _scroll = new ScrollViewer { Content = new Border { Child = _page, MaxWidth = 760, Padding = new Thickness(LunetTokens.Space.M, 0, LunetTokens.Space.M, LunetTokens.Space.Xl) } };
        root.Children.Add(_scroll);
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

    /// <summary>Local branches only (no remotes).</summary>
    public IReadOnlyList<BranchInfo> LocalBranches() =>
        !IsRepository ? [] : GitRepository.Open(_directory).Branches(includeRemote: false);

    public bool Close()
    {
        if (_pendingKind is not null) { CancelPending(); return true; }
        _close();
        return true;
    }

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
        var switchAfter = _pendingKind == "switch" ? _pendingTarget : null;
        if (switchAfter is not null) SaveBeforeGit();
        else _shell.SaveAll(); // what is open is part of the version
        var repo = GitRepository.Open(_directory);
        var config = repo.Config;
        config.Set("user", null, "name", name.Trim());
        config.Set("user", null, "email", email.Trim());
        config.Save();
        repo.StageAll();
        var id = repo.Commit(message.Trim(), new GitSignature(name.Trim(), email.Trim(), DateTimeOffset.Now));
        ClearPending();
        _message = null;
        if (switchAfter is { } branch)
        {
            // "commitar antes": after a successful save, finish the blocked switch.
            if (TrySwitchBranch(branch))
            {
                Say("Versão salva. Linha ativa: " + CurrentBranchName);
                Refresh();
            }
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
        SaveBeforeGit();
        var repo = GitRepository.Open(_directory);
        repo.CheckoutNewBranch(name);
        ClearPending();
        Say("Linha criada e ativa: " + name);
        Refresh();
    }

    /// <summary>
    /// Switches to an existing local line. With uncommitted changes it blocks and offers to commit first or cancel —
    /// never discards. Returns false when blocked.
    /// </summary>
    public bool TrySwitchBranch(string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Informe a linha.");
        SaveBeforeGit();
        var repo = GitRepository.Open(_directory);
        if (repo.ResolveRef("refs/heads/" + name) is null) throw new GitException($"A linha \"{name}\" não existe.");
        if (name == repo.CurrentBranch)
        {
            ClearPending();
            Say("Já está nesta linha.", LunetTokens.Color.Info);
            Refresh();
            return true;
        }
        if (repo.GetStatus().Count > 0)
        {
            Ask("switch", name);
            return false;
        }
        try { ChangeTree(() => repo.Checkout(name)); }
        catch (GitException e) when (e.Message.Contains("alterações locais", StringComparison.OrdinalIgnoreCase))
        {
            Ask("switch", name);
            return false;
        }
        ClearPending();
        Say("Linha ativa: " + repo.CurrentBranch);
        Refresh();
        return true;
    }

    /// <summary>Asks for confirmation before creating a revert commit for <paramref name="id"/>.</summary>
    public void RequestRevert(ObjectId id) => Ask("revert", id.Hex);

    /// <summary>Asks for confirmation before discarding the changes of <paramref name="path"/>.</summary>
    public void RequestDiscard(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Informe o arquivo.");
        Ask("discard", path);
    }

    /// <summary>Confirms the pending switch / revert / discard.</summary>
    public void ConfirmPending()
    {
        if (_pendingKind is null || _pendingTarget is null) return;
        var kind = _pendingKind;
        var target = _pendingTarget;
        ClearPending();
        Run(() =>
        {
            switch (kind)
            {
                case "switch": TrySwitchBranch(target); break;
                case "revert": RevertCommit(ObjectId.Parse(target)); break;
                case "discard": DiscardFile(target); break;
            }
        });
    }

    /// <summary>Cancels the pending confirmation without changing the repository.</summary>
    public void CancelPending()
    {
        ClearPending();
        Say("Cancelado. Nada foi alterado.", LunetTokens.Color.Info);
        Refresh();
    }

    /// <summary>
    /// Creates a new commit that undoes <paramref name="id"/> (never rewrites history). On conflict, aborts
    /// cleanly, warns on <see cref="ShellNotifications"/>, and leaves the repository usable.
    /// </summary>
    public ObjectId? RevertCommit(ObjectId id)
    {
        SaveBeforeGit();
        var repo = GitRepository.Open(_directory);
        var (name, email) = Author(repo);
        try
        {
            ObjectId revert = default;
            ChangeTree(() => revert = repo.Revert(id, new GitSignature(name, email, DateTimeOffset.Now)));
            if (_shell.Notifications.Current?.Kind == ShellNotifications.KindGit) _shell.Notifications.Dismiss();
            Say("Revertido na nova versão " + revert.Short + ".");
            Refresh();
            return revert;
        }
        catch (GitException e)
        {
            _shell.ReportError(ShellNotifications.KindGit, "Não foi possível reverter", e.Message + " O histórico não foi alterado.");
            _message = null;
            Refresh();
            return null;
        }
    }

    /// <summary>Puts one file back as it was in the last version (after confirmation). Reloads open documents.</summary>
    public void DiscardFile(string path)
    {
        SaveBeforeGit();
        var repo = GitRepository.Open(_directory);
        ChangeTree(() =>
        {
            repo.Unstage(path);
            repo.DiscardChanges(path);
        });
        Say("Alterações de " + path + " descartadas.");
        Refresh();
    }

    public void Refresh()
    {
        _page.Children.Clear();
        _versionMessage = null;
        ShowFeedback(null);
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
        catch (Exception e) when (e is GitException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            _page.Children.Add(Notice("Não foi possível ler o histórico: " + e.Message, LunetTokens.Color.Danger));
            return;
        }
        if (_pendingKind is { } pending) ShowFeedback(PendingSection(pending, repo, status));
        else if (_message is { } note) ShowFeedback(Notice(note, _messageColor));

        // ---- local lines ----
        BranchesSection(repo, branches);

        // ---- changes and saving a version ----
        _page.Children.Add(Section(status.Count == 0 ? "Nada mudou desde a última versão" : $"Mudanças ({status.Count})"));
        foreach (var entry in status)
        {
            var change = entry.Unstaged != FileChange.None ? entry.Unstaged : entry.Staged;
            var path = entry.Path;
            var isNew = change is FileChange.Added or FileChange.Untracked;
            _page.Children.Add(Expandable("change:" + path, $"{Badge(change)}  {path}",
                () => SafeDiff(() => repo.DiffWorking(path) is { Length: > 0 } d ? d : repo.DiffStaged(path)),
                () => Wide(isNew ? "Apagar este arquivo novo" : "Descartar alterações", ButtonKind.Destructive, () => RequestDiscard(path), "Discard:" + path)));
        }
        if (status.Count > 0)
        {
            var name = repo.Config.Get("user", null, "name") ?? "";
            var email = repo.Config.Get("user", null, "email") ?? "";
            var message = Box("Ex.: inimigos mais rápidos na fase 2", "", "VersionMessage");
            _versionMessage = message;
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
                var switching = _pendingKind == "switch";
                SaveVersion(text, who, mail);
                if (switching) return;
                Say("Versão salva.");
                Refresh();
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
            Func<Control>? revert = commit.Parents.Count == 1
                ? () => Wide("Reverter esta versão", ButtonKind.Secondary, () => RequestRevert(id), "Revert:" + id.Short)
                : null;
            _page.Children.Add(Expandable("commit:" + id, $"{commit.Summary}\n{commit.Author.Name} · {commit.Author.When.ToLocalTime():dd/MM/yyyy HH:mm}",
                () => SafeDiff(() => string.Join("\n", repo.CommitChanges(id).Select(f => $"{Badge(f.Change)}  {f.Path}"))), revert));
        }

        RemoteSection(repo);
    }

    private void ShowFeedback(Control? content)
    {
        _feedback.Child = content is null ? null : new Border
        {
            Child = content,
            Padding = new Thickness(LunetTokens.Space.M, 0, LunetTokens.Space.M, LunetTokens.Space.S),
        };
        _feedback.IsVisible = content is not null;
    }

    private Control PendingSection(string kind, GitRepository repo, IReadOnlyList<StatusEntry> status)
    {
        var target = _pendingTarget ?? "";
        var panel = new StackPanel { Spacing = LunetTokens.Space.Xs, Name = "GitConfirm" };
        string text;
        var actions = new StackPanel { Spacing = LunetTokens.Space.Xxs };
        switch (kind)
        {
            case "switch":
                text = $"Há alterações não salvas em uma versão ({status.Count} arquivo{(status.Count == 1 ? "" : "s")}). Salve uma versão antes de trocar para «{target}», ou cancele. Nada será descartado.";
                if (status.Count > 0)
                    actions.Children.Add(Wide("Salvar versão antes", ButtonKind.Primary, GoToVersionMessage, "CommitBeforeSwitch"));
                else
                    actions.Children.Add(Wide("Trocar", ButtonKind.Primary, ConfirmPending, "ConfirmPending"));
                break;
            case "revert":
                text = $"Reverter «{Summarize(repo, target)}»? O Lunet cria uma versão nova que desfaz essas mudanças. O histórico continua igual.";
                if (status.Any(s => s.Staged != FileChange.None || s.Unstaged is FileChange.Modified or FileChange.Deleted))
                    text += " Antes, salve uma versão com as mudanças pendentes.";
                actions.Children.Add(Wide("Reverter", ButtonKind.Primary, ConfirmPending, "ConfirmPending"));
                break;
            default:
                var entry = status.FirstOrDefault(s => s.Path == target);
                var isNew = entry is not null && (entry.Staged == FileChange.Added || entry.Unstaged == FileChange.Untracked && entry.Staged == FileChange.None);
                text = isNew
                    ? $"«{target}» não existe na última versão e será apagado. Não dá para desfazer."
                    : $"As alterações de «{target}» serão perdidas e o arquivo volta à última versão. Não dá para desfazer.";
                actions.Children.Add(Wide(isNew ? "Apagar arquivo" : "Descartar", ButtonKind.Destructive, ConfirmPending, "ConfirmPending"));
                break;
        }
        actions.Children.Add(Wide("Cancelar", ButtonKind.Secondary, CancelPending, "CancelPending"));
        panel.Children.Add(Notice(text, LunetTokens.Color.Warning));
        panel.Children.Add(actions);
        return panel;
    }

    private void GoToVersionMessage()
    {
        if (_versionMessage is not { } box) return;
        _scroll.UpdateLayout();
        box.BringIntoView();
        box.Focus();
    }

    private void BranchesSection(GitRepository repo, IReadOnlyList<BranchInfo> branches)
    {
        var current = LunetUi.Text(repo.CurrentBranch is { } branch ? "Linha atual: " + branch : "Linha atual: nenhuma (versão avulsa)",
            LunetTokens.Type.Callout, LunetTokens.Color.TextPrimary, FontWeight.SemiBold);
        current.Name = "CurrentBranch";
        _page.Children.Add(current);
        if (repo.Head is null) return;

        const string key = "branches";
        var open = _open.Contains(key);
        var toggle = Row(open ? "Ocultar linhas" : $"Linhas ({branches.Count}) · criar ou trocar", () =>
        {
            if (!_open.Remove(key)) _open.Add(key);
            Refresh();
        }, "ToggleBranches");
        _page.Children.Add(toggle);
        if (!open) return;

        var list = new StackPanel { Spacing = LunetTokens.Space.Xxs, Name = "BranchList" };
        foreach (var line in branches)
        {
            var captured = line.Name;
            if (line.IsCurrent)
            {
                var label = LunetUi.Text("● " + captured + " (atual)", LunetTokens.Type.Callout, LunetTokens.Color.Primary, FontWeight.SemiBold);
                label.Name = "BranchCurrent:" + captured;
                label.Margin = new Thickness(LunetTokens.Space.S, LunetTokens.Space.Xs);
                list.Children.Add(label);
            }
            else list.Children.Add(Row("Trocar para " + captured, () => Run(() => TrySwitchBranch(captured)), "SwitchBranch:" + captured));
        }
        _page.Children.Add(list);

        var nameBox = Box("ex.: experimento", "", "BranchName");
        _page.Children.Add(LunetUi.Field("Nova linha a partir da atual", nameBox, "Sem espaços. A nova linha vira a atual."));
        _page.Children.Add(Wide("Criar linha", ButtonKind.Secondary, () => Run(() => CreateBranch(nameBox.Text ?? "")), "CreateBranch"));
    }

    private void SaveBeforeGit()
    {
        if (_remoteBusy) throw new InvalidOperationException("Aguarde o envio ou recebimento terminar.");
        if (!_shell.TrySaveAll())
            throw new InvalidOperationException($"Não foi possível salvar {_shell.LastSaveFailurePath ?? "o documento aberto"}. Salve antes de mexer nas versões.");
    }

    /// <summary>Runs a change to the files and reloads what is open, also when it fails halfway.</summary>
    private void ChangeTree(System.Action change)
    {
        var before = _shell.Workspace.Files().ToArray();
        var head = GitRepository.Open(_directory).Head;
        try { change(); }
        catch (GitException) when (GitRepository.Open(_directory).Head == head) { throw; }
        catch
        {
            ReloadOpenWork(before);
            throw;
        }
        ReloadOpenWork(before);
    }

    private void ReloadOpenWork(IReadOnlyList<string> before)
    {
        var workspace = _shell.WorkspaceView;
        var files = _shell.Workspace.Files().ToHashSet(StringComparer.Ordinal);
        if (_shell.Assistant is { } assistant)
        {
            foreach (var gone in before.Where(f => !files.Contains(f) && f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
                assistant.RemoveFile(gone);
            var sources = files.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                .Select(f => (f, _shell.Workspace.Read(f))).ToArray();
            _ = assistant.LoadProjectAsync(sources);
        }
        foreach (var editor in new[] { workspace.Code, workspace.Notes })
            foreach (var tab in editor.OpenTabs.Where(t => t != editor.OpenPath && !files.Contains(t)))
                editor.CloseTab(tab);
        workspace.ReloadAfterGit();
    }

    private void Ask(string kind, string target)
    {
        _pendingKind = kind;
        _pendingTarget = target;
        _message = null;
        Refresh();
    }

    private void Say(string message, string color = LunetTokens.Color.Success)
    {
        _message = message;
        _messageColor = color;
    }

    private void ClearPending()
    {
        _pendingKind = null;
        _pendingTarget = null;
    }

    private static string Summarize(GitRepository repo, string hex)
    {
        if (!ObjectId.TryParse(hex, out var id)) return hex;
        try { return repo.GetCommit(id).Summary; }
        catch (GitException) { return id.Short; }
    }

    private (string Name, string Email) Author(GitRepository repo)
    {
        var name = repo.Config.Get("user", null, "name") ?? "";
        var email = repo.Config.Get("user", null, "email") ?? "";
        if (name.Length == 0 || email.Length == 0)
        {
            var account = Account;
            name = account.Name;
            email = account.Email;
        }
        if (name.Length == 0 || email.Length == 0)
            throw new ArgumentException("Informe nome e e-mail na conta para assinar o revert.");
        return (name, email);
    }

    private static Button Wide(string label, ButtonKind kind, System.Action run, string name)
    {
        var button = Named(LunetUi.Button(label, kind, null, run), name);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.MinHeight = LunetTokens.MinTouch;
        return button;
    }

    private static Button Row(string label, System.Action run, string name)
    {
        var button = new Button
        {
            Content = LunetUi.Text(label, LunetTokens.Type.Callout), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            MinHeight = LunetTokens.MinTouch, Padding = new Thickness(LunetTokens.Space.S), Background = LunetTokens.Brush(LunetTokens.Color.Surface),
            BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(LunetTokens.Radius.M), Name = name,
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => run();
        return button;
    }

    // ---------- Sending and receiving (remote) ----------

    private bool _accountOpen;
    private bool _reconfigureUnavailableToken;
    private string? _remoteStatus;
    private bool _remoteBusy;

    public string? RemoteUrl => GitRepository.IsRepository(_directory) ? GitRepository.Open(_directory).Remotes().FirstOrDefault(r => r.Name == "origin")?.Url : null;
    public GitAccount Account => _shell.GitAccounts().LoadForDisplay();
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

    /// <returns>True when the account was written.</returns>
    public bool SaveAccount(GitAccount account)
    {
        try
        {
            _shell.SaveGitAccount(account);
            _accountOpen = false;
            _remoteStatus = "Conta salva.";
            Refresh();
            return true;
        }
        catch (InvalidOperationException ex)
        {
            _remoteStatus = "Não foi possível: " + ex.Message;
            Refresh();
            return false;
        }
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
            _remoteStatus = await operation(repo, _shell.GitTransport(url, _shell.LoadGitAccount()), progress);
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
        var token = account.TokenUnavailable ? "não foi possível ler o token no cofre"
            : account.Token.Length > 0 ? "token configurado" : "sem token: só recebe de repositórios públicos";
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
        // Once the person chose «Informar novo token», stay in that mode until a successful save.
        var replacing = _reconfigureUnavailableToken;
        var save = Named(LunetUi.Button("Salvar conta", ButtonKind.Secondary, LunetIcons.Check, () => Run(() =>
        {
            var next = new GitAccount
            {
                Name = (name.Text ?? "").Trim(), Email = (email.Text ?? "").Trim(), Username = (user.Text ?? "").Trim(),
                Token = (secret.Text ?? "") == account.Token ? account.Token : (secret.Text ?? "").Trim(),
                TokenUnavailable = account.TokenUnavailable && !replacing,
                ReplaceUnavailableToken = replacing,
            };
            if (SaveAccount(next) && replacing) _reconfigureUnavailableToken = false;
        })), "SaveAccount");
        save.HorizontalAlignment = HorizontalAlignment.Left;
        if (account.TokenUnavailable && !replacing) { secret.IsEnabled = false; save.IsEnabled = false; }
        var tokenHint = account.TokenUnavailable && !replacing
            ? "O cofre não pôde ser lido. Nada será alterado até a leitura voltar, ou até você informar um token novo."
            : replacing ? "Informe um token novo (não deixe em branco). O valor ilegível no cofre não será lido; só o novo será gravado."
            : _shell.SecretsAreSessionOnly ? "Cofre do sistema indisponível: fica só nesta sessão; nunca vai para a pasta do jogo."
            : _shell.SecretVault is not null ? "Fica no cofre do sistema; nunca vai para a pasta do jogo."
            : "Fica só neste aparelho; nunca vai para a pasta do jogo.";
        foreach (var c in new Control[]
        {
            LunetUi.Field("Seu nome", name), LunetUi.Field("Seu e-mail", email), LunetUi.Field("Usuário do servidor", user),
            LunetUi.Field("Token de acesso", secret, tokenHint), save,
        }) _page.Children.Add(c);
        if (account.TokenUnavailable && !replacing)
        {
            var reconfigure = Named(LunetUi.Button("Informar novo token", ButtonKind.Secondary, LunetIcons.Edit, () =>
            {
                _reconfigureUnavailableToken = true;
                Refresh();
            }), "ReconfigureToken");
            reconfigure.HorizontalAlignment = HorizontalAlignment.Left;
            _page.Children.Add(reconfigure);
        }
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is GitException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _message = null;
            Refresh();
            var error = Notice(e.Message, LunetTokens.Color.Danger);
            if (_feedback.Child is { } shown)
            {
                _feedback.Child = null;
                ShowFeedback(new StackPanel { Spacing = LunetTokens.Space.Xs, Children = { error, shown } });
            }
            else ShowFeedback(error);
        }
    }

    private static string SafeDiff(Func<string> diff)
    {
        try { return diff(); }
        catch (Exception e) when (e is GitException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException) { return e.Message; }
    }

    private static string Badge(FileChange change) => change switch
    {
        FileChange.Added or FileChange.Untracked => "novo", FileChange.Deleted => "apagado", FileChange.Modified => "mudou", _ => "",
    };

    private Control Expandable(string key, string title, Func<string> details, Func<Control>? action = null)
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
        var expanded = new StackPanel
        {
            Spacing = LunetTokens.Space.Xxs,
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
        if (action is not null) expanded.Children.Add(action());
        return expanded;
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
