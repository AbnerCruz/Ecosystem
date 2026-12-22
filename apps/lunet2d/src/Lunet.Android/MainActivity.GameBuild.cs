using Android.App;
using Android.Content;
using Android.Widget;
using AndroidUri = Android.Net.Uri;
using Lunet.Client;
using Lunet.Core;
using Lunet.Compiler;
using Lunet.Runtime;
using Game = global::Lunet.Game;

namespace Lunet.Android;

/// <summary>Compilação de jogos standalone no Android, offline, sem credenciais externas.</summary>
public sealed partial class MainActivity
{
    private bool _gameApkBuildBusy;
    private CancellationTokenSource? _gameApkBuildCancel;

    /// <summary>No GitHub, network, login or token: compile C# and package a standalone game APK on-device.</summary>
    /// <summary>Opens a packaged Android asset for LUN-R15 notices; returns null when absent.</summary>
    private Stream? OpenAndroidAsset(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Assets is null) return null;
        try { return Assets.Open(relativePath); }
        catch (Java.Lang.Exception) { return null; }
        catch (IOException) { return null; }
    }

    private void AskBuildGameApk()
    {
        if (_project is null || _gameApkBuildBusy) return;
        SaveCurrent();
        var project = _project;
        if (!Guid.TryParse(project.Manifest.GameId, out var gameId))
        {
            new AlertDialog.Builder(this)!.SetTitle("Projeto inválido")!
                .SetMessage("GameId inválido em lunet.json.")!.SetPositiveButton("OK", (_, _) => { })!.Show();
            return;
        }
        if (!OfflineGameApkBuilder.ValidPackage(project.Manifest.PackageId))
        {
            new AlertDialog.Builder(this)!.SetTitle("Projeto inválido")!
                .SetMessage("PackageId inválido em lunet.json. Use o formato com.exemplo.meujogo.")!
                .SetPositiveButton("OK", (_, _) => { })!.Show();
            return;
        }
        if (project.Manifest.Orientation is not ("portrait" or "landscape"))
        {
            new AlertDialog.Builder(this)!.SetTitle("Orientação inválida")!
                .SetMessage("Use Arquivo → Orientação do jogo e selecione Vertical ou Horizontal.")!
                .SetPositiveButton("OK", (_, _) => { })!.Show();
            return;
        }

        // Legacy imported/cloned projects may share package and signing identities.
        // Ask explicitly before modifying an already installed game's update identity.
        string? conflict = _store.FindIdentityConflict(project.Manifest, project.Directory);
        if (conflict is not null)
        {
            new AlertDialog.Builder(this)!.SetTitle("Dois jogos com o mesmo identificador")!
                .SetMessage($"Este projeto usa a identidade Android do projeto \"{conflict}\". " +
                    "Se exportado assim, um jogo substituirá o outro. " +
                    "Separar cria uma identidade própria para este jogo, sem alterar o outro projeto.")!
                .SetNegativeButton("Cancelar", (_, _) => { })!
                .SetPositiveButton("Separar e gerar APK", (_, _) =>
                {
                    try
                    {
                        _store.ForkIdentity(project);
                        _ = RunLocalGameBuild(project, Guid.Parse(project.Manifest.GameId));
                    }
                    catch (Exception ex) when (ex is ProjectException or IOException or UnauthorizedAccessException)
                    {
                        new AlertDialog.Builder(this)!.SetTitle("Não foi possível separar os jogos")!
                            .SetMessage(ex.Message)!.SetPositiveButton("OK", (_, _) => { })!.Show();
                    }
                })!.Show();
            return;
        }

        // Um toque no comando começa o build. Sem confirmação, login, token ou internet.
        _ = RunLocalGameBuild(project, gameId);
    }

    /// <summary>Project-owned setting, persisted in lunet.json and applied to the signed APK manifest.</summary>
    private void AskSetGameOrientation()
    {
        if (_project is null) return;
        var project = _project;
        string[] choices = ["Vertical (9:16)", "Horizontal (16:9)"];
        int selected = project.Manifest.Orientation == "landscape" ? 1 : 0;
        new AlertDialog.Builder(this)!.SetTitle("Orientação do jogo")!
            .SetSingleChoiceItems(choices, selected, (_, args) => selected = args.Which)!
            .SetNegativeButton("Cancelar", (_, _) => { })!
            .SetPositiveButton("Salvar", (_, _) =>
            {
                string previous = project.Manifest.Orientation;
                project.Manifest.Orientation = selected == 1 ? "landscape" : "portrait";
                try
                {
                    project.WriteText(ProjectStore.ManifestFileName, project.Manifest.ToJson());
                    Toast.MakeText(this, selected == 1 ? "Jogo horizontal configurado." : "Jogo vertical configurado.", ToastLength.Short)?.Show();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProjectException)
                {
                    project.Manifest.Orientation = previous;
                    Toast.MakeText(this, "Falha ao salvar orientação: " + ex.Message, ToastLength.Long)?.Show();
                }
            })!.Show();
    }

    private async Task RunLocalGameBuild(LunetProject project, Guid gameId)
    {
        if (_gameApkBuildBusy) return;
        _gameApkBuildBusy = true;
        _gameApkBuildCancel = new CancellationTokenSource();
        var ct = _gameApkBuildCancel.Token;
        string stage = "Preparação do projeto";
        var dialog = new AlertDialog.Builder(this)!.SetTitle("Gerando APK no dispositivo")!
            .SetMessage("Compilando Game.cs…")!
            .SetCancelable(false)!
            .SetNegativeButton("Cancelar", (_, _) => _gameApkBuildCancel?.Cancel())!.Show();
        try
        {
            stage = "Carregamento do runtime Android";
            using var template = Assets!.Open("templates/game-runtime.apk");
            using var templateBuffer = new MemoryStream();
            await template.CopyToAsync(templateBuffer, ct);
            if (templateBuffer.Length < 1024)
                throw new InvalidDataException("Runtime Android do Lunet ausente no pacote.");
            byte[] host = templateBuffer.ToArray();

            // Use the same Roslyn compiler and allowed game references as Run/Preview.
            stage = "Compilação do código C#";
            var sources = project.LoadSources().Select(s => new SourceFile(s.Path, s.Text)).ToList();
            // Stable assembly name + deterministic emit (LUN-R16) so ArtifactSha256 is reproducible.
            var result = await Task.Run(() => SharedCompiler.Value.Compile(
                GameBuildPipeline.StableAssemblyName(project), sources), ct);
            if (!result.Success || result.Assembly is null)
            {
                _problems = result.Diagnostics;
                SetPanel(false);
                throw new InvalidDataException($"Jogo não compila: {result.ErrorCount} erro(s). Abra Problemas para ver as linhas.");
            }
            dialog.SetMessage("Empacotando o jogo e seus recursos…");
            var apk = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                stage = "Leitura dos recursos Content/ e Assets/";
                var assets = GameBuildPipeline.CollectPackageFiles(
                    project, result.Assembly, ct, androidAssets: OpenAndroidAsset);
                stage = "Android Keystore: obtenção da chave de assinatura";
                var signer = new AndroidGameApkSigner(gameId);
                stage = "Empacotamento e assinatura APK v2";
                var packaged = OfflineGameApkBuilder.Build(host, assets,
                    project.Manifest.PackageId, project.Name, signer, project.Manifest.Orientation);
                stage = "BuildRecord (LUN-R16)";
                var fingerprint = GameBuildPipeline.CertificateFingerprint(signer);
                // Same GamePackageToolchain.Identity as ApkView (single package toolchain string).
                var toolchain = GamePackageToolchain.Identity();
                var staging = Path.Combine(CacheDir!.AbsolutePath, "lunet-apk-rev-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var sourceRevision = GameBuildPipeline.CaptureSourceRevision(project, toolchain, staging, ct);
                    var diagnostics = result.Diagnostics
                        .Select(d => new BuildDiagnostic(d.Severity.ToString(), d.Id, d.Message, d.FilePath, d.Line, d.Column))
                        .ToArray();
                    GameBuildPipeline.CompleteBuild(
                        project, packaged, sourceRevision, toolchain, fingerprint, diagnostics);
                }
                finally
                {
                    try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return packaged;
            }, ct);

            ct.ThrowIfCancellationRequested();
            stage = "Gravação do APK temporário";
            var dest = Path.Combine(CacheDir!.AbsolutePath, "lunet-" + gameId.ToString("N") + ".apk");
            await File.WriteAllBytesAsync(dest, apk, ct);
            if (IsFinishing || IsDestroyed) return;
            _pendingGameApkPath = dest;
            _pendingGameApkName = project.Name + ".apk";
            dialog.Dismiss();
            stage = "Exportação para o armazenamento Android";
            var intent = new Intent(Intent.ActionCreateDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("application/vnd.android.package-archive");
            intent.PutExtra(Intent.ExtraTitle, _pendingGameApkName);
            StartActivityForResult(intent, GameApkExportRequestCode);
        }
        catch (OperationCanceledException)
        {
            if (!IsFinishing && !IsDestroyed)
                Toast.MakeText(this, "Geração de APK cancelada.", ToastLength.Short)?.Show();
        }
        catch (Exception ex)
        {
            // Keep the full stack trace in Logcat and identify the failed pipeline step
            // for users; the exception type alone does not locate an Android JNI cast.
            global::Android.Util.Log.Error("Lunet.GameApk", $"Etapa: {stage}\n{ex}");
            if (!IsFinishing && !IsDestroyed)
                new AlertDialog.Builder(this)!.SetTitle("Falha ao gerar APK local")!
                    .SetMessage($"Etapa: {stage}\n{ex.GetType().Name}: {ex.Message}")!
                    .SetPositiveButton("Fechar", (_, _) => { })!.Show();
        }
        finally
        {
            dialog.Dismiss();
            _gameApkBuildCancel?.Dispose();
            _gameApkBuildCancel = null;
            _gameApkBuildBusy = false;
        }
    }

    private void CompleteApkExport(Result resultCode, AndroidUri? uri)
    {
        string? cached = _pendingGameApkPath;
        _pendingGameApkPath = null;
        _pendingGameApkName = null;
        if (resultCode != Result.Ok || uri is null || string.IsNullOrWhiteSpace(cached)) return;
        try
        {
            using (var input = File.OpenRead(cached))
            using (var output = ContentResolver?.OpenOutputStream(uri) ?? throw new IOException("Destino indisponível"))
                input.CopyTo(output);
            try { File.Delete(cached); } catch (IOException) { }
            new AlertDialog.Builder(this)!.SetTitle("APK do jogo salvo")!
                .SetMessage("O APK está no local escolhido e roda sem o Lunet. O Android poderá pedir autorização para instalar. Assinatura beta: evite desinstalar o Lunet antes de preservar a chave, pois isso pode impedir futuras atualizações deste jogo.")!
                .SetPositiveButton("Instalar", (_, _) =>
                {
                    try
                    {
                        var intent = new Intent(Intent.ActionView);
                        intent.SetDataAndType(uri, "application/vnd.android.package-archive");
                        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
                        StartActivity(intent);
                    }
                    catch (Exception ex) when (ex is ActivityNotFoundException or global::Java.Lang.SecurityException)
                    { Toast.MakeText(this, "Abra o APK no aplicativo Arquivos: " + ex.Message, ToastLength.Long)?.Show(); }
                })!
                .SetNegativeButton("Fechar", (_, _) => { })!.Show();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or global::Java.Lang.SecurityException)
        {
            new AlertDialog.Builder(this)!.SetTitle("Não foi possível salvar APK")!
                .SetMessage(ex.Message)!.SetPositiveButton("OK", (_, _) => { })!.Show();
        }
    }
}
