using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core.Mai;
using Urbe.Core.Sync;

namespace Urbe.Client.Tests;

/// <summary>
/// "Pedir à Mai" on the real MainView with a real folder vault. The executor is a scripted fake of the job contract (SIMULATED: no Mai, no
/// model, no network); the real Mai over HTTP is exercised in tests/eco-sync-mai-numa.
/// </summary>
public sealed partial class HeadlessUiTests
{
    private sealed class FakeMai : IMaiClient
    {
        public List<MaiJob> Jobs { get; } = [];
        public List<MaiCourseRequest> Requests { get; } = [];
        public List<(string Id, bool Approve)> Decisions { get; } = [];
        public List<string> Cancelled { get; } = [];
        public Exception? Fail;
        public TaskCompletionSource<bool>? DecisionReply;
        public Func<string, Task>? CancelReply;
        public Task<MaiJob> SubmitAsync(MaiCourseRequest r, CancellationToken ct = default)
        {
            if (Fail is not null) throw Fail;
            Requests.Add(r);
            var job = Job("njb_" + Requests.Count, MaiJobState.Queued, r.ExpectedPaths("Mai/").ToList());
            Jobs.Add(job);
            return Task.FromResult(job);
        }
        public Task<IReadOnlyList<MaiJob>> ListAsync(CancellationToken ct = default) => Fail is not null ? throw Fail : Task.FromResult<IReadOnlyList<MaiJob>>(Jobs.ToList());
        public Task<MaiJob> GetAsync(string id, CancellationToken ct = default) => Task.FromResult(Jobs.First(j => j.Id == id));
        public Task ApproveAsync(string id, bool approve, CancellationToken ct = default)
        {
            Decisions.Add((id, approve));
            return DecisionReply is { } reply ? reply.Task : Task.CompletedTask;
        }
        public Task CancelAsync(string executionId, CancellationToken ct = default) { Cancelled.Add(executionId); return CancelReply?.Invoke(executionId) ?? Task.CompletedTask; }
        public Task<MaiProbe> ProbeAsync(CancellationToken ct = default) => Fail is not null ? throw Fail : Task.FromResult(new MaiProbe("Mai/", "vault", 1));

        public static MaiJob Job(string id, MaiJobState state, List<string> expected, int written = 0, string? wait = null, string? error = null, List<MaiApproval>? approvals = null, string? cost = null, string at = "2026-12-10T10:00:00Z")
            => new(id, "k", "exe_" + id, state, wait, error, null, expected, expected.Skip(written).ToList(),
                expected.Take(written).Select(p => new MaiArtifact(p, "written", null)).ToList(), approvals ?? [], [], cost is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["USD"] = cost }, at, at);
    }

    private static readonly string[] CoursePaths = ["Mai/Curso Fotossíntese/01 A luz.md", "Mai/Curso Fotossíntese/02 Cloroplastos.md", "Mai/Curso Fotossíntese/03 As duas etapas.md", "Mai/Curso Fotossíntese/04 Revisão.md"];

    private static void SeedCourse(string vault, int notes)
    {
        Directory.CreateDirectory(Path.Combine(vault, "Mai", "Curso Fotossíntese"));
        for (var i = 0; i < notes; i++) File.WriteAllText(Path.Combine(vault, CoursePaths[i]), "# " + Path.GetFileNameWithoutExtension(CoursePaths[i]) + "\n\nTexto da Mai.\n");
    }

    private static TextBox MaiBox(Control root, string name) => root.GetLogicalDescendants().OfType<TextBox>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
    private static List<string?> MaiTexts(Control root) => root.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

    private static async Task<(SyncRig Rig, FakeMai Fake)> OpenMaiRigAsync(bool configured, bool enabled = true, int seeded = 0, double width = 412, double height = 860)
    {
        var rig = await OpenSyncRigAsync(seed: v => SeedCourse(v, seeded), width: width, height: height);
        var fake = new FakeMai();
        rig.View.MaiClient = fake;
        rig.View.MaiPollInterval = TimeSpan.FromMilliseconds(60);
        if (configured) Assert.Null(rig.View.Mai.Apply(enabled, "http://127.0.0.1:8740", "mai-token-segredo-9d41", "nlk_1", "agt_1", "Mai/"));
        return (rig, fake);
    }

    private static async Task OpenMaiAsync(SyncRig rig, Task? other = null) { _ = rig.View.ShowMaiAsync(); await Pump(250); }

    [Fact]
    public async Task Mai_IsOffByDefault_TheNumaIsUntouched_AndTheEntryShowsADisabledState() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var (rig, fake) = await OpenMaiRigAsync(configured: false);
        using var _ = rig;
        Assert.False(rig.View.Mai.Enabled);
        Assert.False(File.Exists(Path.Combine(rig.DeviceFolder, MaiDeviceStore.FileName)));
        Assert.Equal(NoteSyncPhase.Off, rig.Status.Phase);
        await OpenMaiAsync(rig);
        var texts = MaiTexts(rig.View.Dialogs);
        Assert.Contains("A Mai não está conectada", texts);
        var ask = rig.View.Dialogs.GetLogicalDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Pedir um curso à Mai");
        Assert.False(ask.IsEnabled);
        Assert.Empty(fake.Requests);
        Snapshot(rig.Window, "mai-lista-off-phone.png");
        ClickButtonWithText(rig.View.Dialogs, "Fechar");
        await Pump(100);
        // the Numa itself keeps working: a note is created and saved with the Mai off
        await rig.View.CreateNoteAsync(null, "Normal.md", open: false);
        Assert.True(File.Exists(Path.Combine(rig.Vault, "Normal.md")));
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task Mai_ConnectionSheet_SavesTheTokenOnlyOnTheDevice_AndNeverInTheVaultOrOnScreen() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var (rig, _) = await OpenMaiRigAsync(configured: false);
        using var _r = rig;
        _ = rig.View.ShowMaiAsync(); await Pump(200);
        ClickButtonWithText(rig.View.Dialogs, "Conexão"); await Pump(200);
        Snapshot(rig.Window, "mai-connection-empty-phone.png");
        MaiBox(rig.View.Dialogs, "Endereço da Mai").Text = "http://mai.exemplo.com";
        MaiBox(rig.View.Dialogs, "Token de acesso da Mai").Text = "mai-token-segredo-9d41";
        MaiBox(rig.View.Dialogs, "Vínculo da pasta designada").Text = "nlk_1";
        MaiBox(rig.View.Dialogs, "Agente que faz o trabalho").Text = "agt_1";
        ClickButtonWithText(rig.View.Dialogs, "Salvar"); await Pump(100);
        Assert.Contains(MaiTexts(rig.View.Dialogs), t => t is not null && t.Contains("https://"));          // plain http to a remote host is refused, in words
        Snapshot(rig.Window, "mai-connection-refused-http-phone.png");
        MaiBox(rig.View.Dialogs, "Endereço da Mai").Text = "https://mai.exemplo.com";
        ClickButtonWithText(rig.View.Dialogs, "Salvar"); await Pump(100);
        Assert.Contains("Salvo. A Mai está desligada.", MaiTexts(rig.View.Dialogs));                          // saved, still off: the switch was not turned on
        Assert.False(rig.View.Mai.Enabled);
        Assert.DoesNotContain("mai-token-segredo-9d41", MaiTexts(rig.View.Dialogs));
        Assert.Equal("", MaiBox(rig.View.Dialogs, "Token de acesso da Mai").Text);
        var device = File.ReadAllText(Path.Combine(rig.DeviceFolder, MaiDeviceStore.FileName));
        Assert.Contains("mai-token-segredo-9d41", device);                                                  // on the device...
        foreach (var f in Directory.EnumerateFiles(rig.Vault, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain("mai-token-segredo-9d41", File.ReadAllText(f));                           // ...never in the vault
        Snapshot(rig.Window, "mai-connection-saved-off-phone.png");
        ClickButtonWithText(rig.View.Dialogs, "Fechar");
        await Pump(100);
        return true;
    }, CancellationToken.None));

    [Theory]
    [InlineData(MaiJobState.Cancelled, "Cancelado")]
    [InlineData(MaiJobState.Failed, "Falhou")]
    [InlineData(MaiJobState.Done, "Pronto")]
    public async Task Mai_AFinishedJob_NeverOffersApproveOrRefuse_EvenIfTheExecutorStillListsAPendingApproval(MaiJobState state, string chip) => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var (rig, fake) = await OpenMaiRigAsync(configured: true, seeded: 0);
        using var _r = rig;
        string[] e = [.. CoursePaths];
        fake.Jobs.Clear();
        fake.Jobs.Add(FakeMai.Job("x", state, [.. e], written: 0, approvals: [new MaiApproval("apr_x", "numa.notes.write", e[0])]));
        fake.Jobs.Add(FakeMai.Job("w", MaiJobState.WaitingApproval, [.. e], written: 0, approvals: [new MaiApproval("apr_w", "numa.notes.write", e[1])]));
        await OpenMaiAsync(rig);
        await Pump(300);
        bool Has(string name) => rig.View.Dialogs.GetLogicalDescendants().OfType<Button>().Any(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
        Assert.Contains(chip, MaiTexts(rig.View.Dialogs));
        Assert.False(Has("Aprovar " + e[0]));
        Assert.False(Has("Recusar " + e[0]));
        Assert.True(Has("Aprovar " + e[1]));
        Assert.True(Has("Recusar " + e[1]));
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task Mai_RequestACourse_SendsOneJobWithTheExpectedNotes_AndTheListShowsEveryState() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var (rig, fake) = await OpenMaiRigAsync(configured: true, seeded: 2);
        using var _r = rig;
        await OpenMaiAsync(rig);
        Assert.Contains("Conectado à Mai", MaiTexts(rig.View.Dialogs));
        Snapshot(rig.Window, "mai-lista-online-empty-phone.png");

        ClickButtonWithText(rig.View.Dialogs, "Pedir um curso à Mai"); await Pump(200);
        Snapshot(rig.Window, "mai-course-empty-phone.png");
        ClickButtonWithText(rig.View.Dialogs, "Enviar pedido"); await Pump(100);
        Assert.Contains("Escreva o assunto do curso.", MaiTexts(rig.View.Dialogs));
        Snapshot(rig.Window, "mai-course-problem-phone.png");
        MaiBox(rig.View.Dialogs, "Assunto do curso").Text = "Fotossíntese";
        MaiBox(rig.View.Dialogs, "Roteiro esperado, um tópico por linha").Text = "A luz\nCloroplastos\nAs duas etapas\nRevisão";
        MaiBox(rig.View.Dialogs, "Limite de custo do pedido (opcional)").Text = "2 USD";
        ClickButtonWithText(rig.View.Dialogs, "Nível Médio"); await Pump(100);
        Snapshot(rig.Window, "mai-course-filled-phone.png");
        ClickButtonWithText(rig.View.Dialogs, "Enviar pedido"); await Pump(300);

        var request = Assert.Single(fake.Requests);
        Assert.Equal("Médio", request.Level);
        Assert.Equal(CoursePaths, request.ExpectedPaths("Mai/"));
        Assert.Equal("USD", request.Budget[0].Unit);
        Assert.Contains("Fotossíntese", request.Brief("Mai/"));
        Assert.Contains("Seus pedidos", MaiTexts(rig.View.Dialogs));                                          // back on the list, with the new job
        Assert.Contains("Na fila", MaiTexts(rig.View.Dialogs));
        Snapshot(rig.Window, "mai-lista-queued-phone.png");

        // every other state, as the executor would report it
        string[] e = [.. CoursePaths];
        fake.Jobs.Clear();
        fake.Jobs.Add(FakeMai.Job("a", MaiJobState.Running, [.. e], written: 1, at: "2026-12-10T10:05:00Z", cost: "0.0056"));
        fake.Jobs.Add(FakeMai.Job("b", MaiJobState.WaitingApproval, [.. e], written: 2, at: "2026-12-10T10:04:00Z", approvals: [new MaiApproval("apr_1", "numa.notes.write", e[2])]));
        fake.Jobs.Add(FakeMai.Job("c", MaiJobState.Blocked, [.. e], written: 2, wait: "budget_insufficient", at: "2026-12-10T10:03:00Z", cost: "0.0198"));
        fake.Jobs.Add(FakeMai.Job("d", MaiJobState.Failed, [.. e], written: 0, error: "artifacts_unconfirmed: Mai/Curso Fotossíntese/03 As duas etapas.md", at: "2026-12-10T10:02:00Z"));
        fake.Jobs.Add(FakeMai.Job("e", MaiJobState.Done, [.. e], written: 4, at: "2026-12-10T10:01:00Z", cost: "0.0314"));
        fake.Jobs.Add(FakeMai.Job("f", MaiJobState.Failed, [.. e], error: "A tarefa foi interrompida.", at: "2026-12-10T10:00:00Z"));
        await Pump(400);
        var texts = MaiTexts(rig.View.Dialogs);
        foreach (var chip in new[] { "Em andamento", "Aguarda você", "Parou no limite", "Entrega não confirmada", "Falhou", "Pronto" }) Assert.Contains(chip, texts);
        Assert.Contains("2 de 4 notas entregues", texts);
        Assert.Contains("A Mai não confirmou a entrega das notas deste pedido.", texts);
        Assert.DoesNotContain(texts, t => t?.Contains("artifacts_unconfirmed") == true);
        Assert.DoesNotContain("Recusa registrada para esta ação.", texts);
        Assert.Contains(texts, t => t is not null && t.StartsWith("Parou no limite de custo"));
        Snapshot(rig.Window, "mai-lista-states-phone.png");

        ClickButtonWithText(rig.View.Dialogs, "Aprovar " + e[2]); await Pump(150);
        Assert.Equal([("apr_1", true)], fake.Decisions);
        ClickButtonWithText(rig.View.Dialogs, "Cancelar pedido"); await Pump(150);
        Assert.Equal("exe_a", fake.Cancelled[0]);

        // "notas entregues": the delivered notes that are in the vault open as ordinary notes; one not yet synced says so
        Assert.Contains(texts, t => t is not null && t.Contains("(chega na próxima sincronização)"));
        ClickButtonWithText(rig.View.Dialogs, "Abrir a nota 01 A luz"); await Pump(300);
        Assert.False(rig.View.Dialogs.IsOpen);
        Assert.Equal(CoursePaths[0], rig.View.Editor.Current?.Path);
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task Mai_UnreachableOrRefused_SaysSo_DisablesAsking_AndTheNumaKeepsWorking() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var (rig, fake) = await OpenMaiRigAsync(configured: true);
        using var _r = rig;
        fake.Fail = new MaiUnreachableException("Não foi possível falar com a Mai: connection refused");
        await OpenMaiAsync(rig);
        Assert.Contains("Sem resposta da Mai", MaiTexts(rig.View.Dialogs));
        Assert.False(rig.View.Dialogs.GetLogicalDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Pedir um curso à Mai").IsEnabled);
        Snapshot(rig.Window, "mai-lista-unreachable-phone.png");
        fake.Fail = new MaiRefusedException("unauthenticated", "A Mai não aceitou o token. Confira o token em Pedir à Mai > Conexão.", 401);
        await Pump(300);
        Assert.Contains("A Mai recusou o acesso", MaiTexts(rig.View.Dialogs));
        Snapshot(rig.Window, "mai-lista-refused-phone.png");
        ClickButtonWithText(rig.View.Dialogs, "Fechar"); await Pump(100);
        await rig.View.CreateNoteAsync(null, "SemMai.md", open: false);
        Assert.True(File.Exists(Path.Combine(rig.Vault, "SemMai.md")));
        return true;
    }, CancellationToken.None));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Mai_RejectAction_OnlyConfirmsWhenTheExecutorAcknowledges(bool acknowledged) => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var (rig, fake) = await OpenMaiRigAsync(configured: true);
        using var _ = rig;
        var path = CoursePaths[0];
        fake.Jobs.Add(FakeMai.Job("a", MaiJobState.WaitingApproval, [path], approvals: [new MaiApproval("apr_1", "numa.notes.write", path)]));
        var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fake.DecisionReply = reply;
        await OpenMaiAsync(rig);
        ClickButtonWithText(rig.View.Dialogs, "Recusar " + path);
        Assert.Equal([("apr_1", false)], fake.Decisions);
        Assert.DoesNotContain("Recusa registrada para esta ação.", MaiTexts(rig.View.Dialogs));

        if (acknowledged)
        {
            fake.Jobs.Clear();
            fake.Jobs.Add(FakeMai.Job("a", MaiJobState.Failed, [path], error: "artifacts_unconfirmed: " + path));
            reply.SetResult(true);
        }
        else reply.SetException(new MaiRefusedException("not_pending", "A ação já não aguarda resposta.", 409));
        await Pump(200);

        var texts = MaiTexts(rig.View.Dialogs);
        if (acknowledged)
        {
            Assert.Contains("Recusa registrada para esta ação.", texts);
            Assert.Contains("0 de 1 notas entregues", texts);
            Assert.Contains("Entrega não confirmada", texts); // refusing one action is not an execution outcome
            Assert.DoesNotContain(texts, text => text?.Contains("artifacts_unconfirmed") == true);
        }
        else
        {
            Assert.Contains("A ação já não aguarda resposta.", texts);
            Assert.DoesNotContain("Recusa registrada para esta ação.", texts);
        }
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task Mai_CancelWithLostReply_UsesExecutorStateInsteadOfClaimingNotSent() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var (rig, fake) = await OpenMaiRigAsync(configured: true);
        using var _ = rig;
        var path = CoursePaths[0];
        fake.Jobs.Add(FakeMai.Job("a", MaiJobState.WaitingApproval, [path], approvals: [new MaiApproval("apr_1", "numa.notes.write", path)]));
        fake.CancelReply = _ =>
        {
            // The executor applied the cancellation, but its reply did not reach the Numa.
            fake.Jobs[0] = FakeMai.Job("a", MaiJobState.Cancelled, [path]);
            return Task.FromException(new MaiUnreachableException("A resposta se perdeu."));
        };
        await OpenMaiAsync(rig);
        ClickButtonWithText(rig.View.Dialogs, "Cancelar pedido");
        await Pump(250);

        var texts = MaiTexts(rig.View.Dialogs);
        Assert.Equal(["exe_a"], fake.Cancelled);
        Assert.Contains("Cancelado", texts);
        Assert.Contains("Não deu para confirmar o cancelamento. Confira o estado do pedido antes de tentar novamente.", texts);
        Assert.DoesNotContain(texts, text => text?.Contains("Nada foi enviado", StringComparison.Ordinal) == true);
        Assert.False(File.Exists(Path.Combine(rig.Vault, path)));
        return true;
    }, CancellationToken.None));

    [Fact]
    public async Task Mai_WideLayout_ShowsTheSameStates() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var (rig, fake) = await OpenMaiRigAsync(configured: true, seeded: 2, width: 1100, height: 760);
        using var _r = rig;
        string[] e = [.. CoursePaths];
        fake.Jobs.Add(FakeMai.Job("b", MaiJobState.WaitingApproval, [.. e], written: 2, approvals: [new MaiApproval("apr_1", "numa.notes.write", e[2])]));
        fake.Jobs.Add(FakeMai.Job("e", MaiJobState.Done, [.. e], written: 2, at: "2026-12-10T10:01:00Z", cost: "0.0314"));
        await OpenMaiAsync(rig);
        Snapshot(rig.Window, "mai-lista-states-wide.png");
        ClickButtonWithText(rig.View.Dialogs, "Pedir um curso à Mai"); await Pump(200);
        MaiBox(rig.View.Dialogs, "Assunto do curso").Text = "Fotossíntese";
        MaiBox(rig.View.Dialogs, "Roteiro esperado, um tópico por linha").Text = "A luz\nCloroplastos";
        Snapshot(rig.Window, "mai-course-filled-wide.png");
        ClickButtonWithText(rig.View.Dialogs, "Voltar"); await Pump(150);
        ClickButtonWithText(rig.View.Dialogs, "Conexão"); await Pump(200);
        Snapshot(rig.Window, "mai-connection-wide.png");
        ClickButtonWithText(rig.View.Dialogs, "Fechar"); await Pump(100);
        return true;
    }, CancellationToken.None));
}
