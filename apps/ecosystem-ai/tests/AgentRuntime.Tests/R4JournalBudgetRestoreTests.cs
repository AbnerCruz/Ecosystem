using AgentRuntime;
using AgentRuntime.Testing;
using EcosystemAi.Cli;
using EcosystemAi.RunJournal;

namespace AgentRuntime.Tests;

public sealed class R4JournalBudgetRestoreTests
{
    private static readonly DateTimeOffset When = new(2026, 10, 9, 0, 0, 0, TimeSpan.Zero);
    private static readonly AgentIdentity Agent = new("cli", "Assistente", "executor");
    private const string Context = "ecosystem/product/project";

    [Fact]
    public async Task Reaplica_custo_conciliado_sem_gravar_nem_refazer_ferramenta()
    {
        var directory = TempDir();
        try
        {
            await AppendInterrupted(directory, "run-aberto", 12, "segredo-no-payload");
            await AppendDone(directory, "run-feito", 5);
            var before = Snapshot(directory);
            var ledger = Ledger(30);
            var scope = Scope();

            var result = await JournalBudgetRestore.Apply(ledger, scope, "USD", directory);

            Assert.True(result.Applied);
            Assert.Equal(new Money(17, "USD"), result.SettledCost);
            Assert.Equal(new Money(13, "USD"), result.Remaining);
            Assert.Equal(new Money(13, "USD"), ledger.Remaining(scope));
            Assert.Equal(2, result.RunsRead);
            Assert.Equal(1, result.InterruptedRuns);
            Assert.Equal(1, result.OpenToolCalls);
            Assert.Equal(0, result.OpenReservations);
            var text = string.Join("\n", JournalBudgetRestore.Describe(result));
            Assert.DoesNotContain("segredo-no-payload", text, StringComparison.Ordinal);
            Assert.Contains("Aplicado: sim", text, StringComparison.Ordinal);
            Assert.Equal(before, Snapshot(directory));
            var events = await new LocalRunEventLog(directory).ReadRunAsync("run-aberto", CancellationToken.None);
            Assert.DoesNotContain(events, e => e.Kind == EventKind.RunResumed);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task Reserva_sem_resposta_nao_entra_no_custo()
    {
        var directory = TempDir();
        try
        {
            var journal = new LocalRunEventLog(directory);
            await journal.AppendAsync(Event("run-pedido", 1, EventKind.RunCreated), CancellationToken.None);
            await journal.AppendAsync(Event("run-pedido", 2, EventKind.ModelRequested, model: "local"), CancellationToken.None);
            var ledger = Ledger(30);

            var result = await JournalBudgetRestore.Apply(ledger, Scope(), "USD", directory);

            Assert.True(result.Applied);
            Assert.Equal(0, result.SettledCost!.Value.Minor);
            Assert.Equal(1, result.OpenReservations);
            Assert.Equal(1, result.InterruptedRuns);
            Assert.Equal(new Money(30, "USD"), ledger.Remaining(Scope()));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task Journal_incompleto_ou_acima_do_limite_nao_altera_o_ledger()
    {
        var directory = TempDir();
        try
        {
            await AppendDone(directory, "run-valido", 10);
            await File.WriteAllTextAsync(Path.Combine(directory, "lixo.json"), "nao-e-journal");
            var before = Snapshot(directory);
            var ledger = Ledger(30);

            var result = await JournalBudgetRestore.Apply(ledger, Scope(), "USD", directory);

            Assert.False(result.Applied);
            Assert.Null(result.SettledCost);
            Assert.Equal(new Money(30, "USD"), ledger.Remaining(Scope()));
            var text = string.Join("\n", JournalBudgetRestore.Describe(result));
            Assert.Contains("desconhecido", text, StringComparison.Ordinal);
            Assert.Contains("nada foi reaplicado", text, StringComparison.Ordinal);
            Assert.DoesNotContain("lixo.json", text, StringComparison.Ordinal);
            Assert.Equal(before, Snapshot(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task Moeda_diferente_ou_limite_menor_recusam_sem_reserva_parcial()
    {
        var mixed = TempDir();
        var over = TempDir();
        try
        {
            await AppendDone(mixed, "run-usd", 5);
            await AppendDone(mixed, "run-brl", 5, "BRL");
            var mixedLedger = Ledger(30);
            var mixedResult = await JournalBudgetRestore.Apply(mixedLedger, Scope(), "USD", mixed);
            Assert.False(mixedResult.Applied);
            Assert.Equal(new Money(30, "USD"), mixedLedger.Remaining(Scope()));

            await AppendDone(over, "run-caro", 40);
            var overLedger = Ledger(30);
            var overResult = await JournalBudgetRestore.Apply(overLedger, Scope(), "USD", over);
            Assert.False(overResult.Applied);
            Assert.Equal(new Money(40, "USD"), overResult.SettledCost);
            Assert.Equal(new Money(30, "USD"), overLedger.Remaining(Scope()));
        }
        finally
        {
            Directory.Delete(mixed, recursive: true);
            Directory.Delete(over, recursive: true);
        }
    }

    [Fact]
    public async Task Consulta_inexistente_nao_cria_diretorio()
    {
        var directory = Path.Combine(Path.GetTempPath(), "r4-budget-missing-" + Guid.NewGuid().ToString("N"));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            async () => await JournalBudgetRestore.Apply(Ledger(10), Scope(), "USD", directory));
        Assert.False(Directory.Exists(directory));
        Assert.Equal(2, await EcosystemAiCli.RunAsync(
            ["--show-budget", "--journal", directory, "--budget-cents", "10"]));
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task Cli_reaplica_sem_chave_e_recusa_execucao()
    {
        var directory = TempDir();
        try
        {
            await AppendDone(directory, "run-cli", 4);
            Assert.Equal(0, await EcosystemAiCli.RunAsync(
                ["--show-budget", "--journal", directory, "--budget-cents", "10"]));
            Assert.Equal(1, await EcosystemAiCli.RunAsync(
                ["--show-budget", "--journal", directory, "--budget-cents", "3"]));
            Assert.Equal(2, await EcosystemAiCli.RunAsync(
                ["--show-budget", "--journal", directory, "--budget-cents", "10", "--allow-create"]));
            Assert.Equal(2, await EcosystemAiCli.RunAsync(
                ["--show-budget", "--journal", directory, "--budget-cents", "10", "--endpoint", "http://127.0.0.1/v1"]));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static string TempDir()
    {
        var directory = Path.Combine(Path.GetTempPath(), "r4-budget-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static InMemoryLedger Ledger(long cents)
    {
        var ledger = new InMemoryLedger(new FakeClock(), "USD");
        ledger.SetLimits(Scope(), new BudgetLimits(Total: new Money(cents, "USD")));
        return ledger;
    }

    private static BudgetScope Scope() => new(BudgetScopeKind.Task, "journal-restore");

    private static async Task AppendDone(string directory, string runId, long cents, string currency = "USD")
    {
        var journal = new LocalRunEventLog(directory);
        await journal.AppendAsync(Event(runId, 1, EventKind.RunCreated), CancellationToken.None);
        await journal.AppendAsync(Event(runId, 2, EventKind.ModelRequested, model: "local"), CancellationToken.None);
        await journal.AppendAsync(Event(runId, 3, EventKind.ModelResponded, model: "local",
            cost: new Money(cents, currency)), CancellationToken.None);
        await journal.AppendAsync(Event(runId, 4, EventKind.VerificationPassed, verification: "response-present"), CancellationToken.None);
        await journal.AppendAsync(Event(runId, 5, EventKind.RunSucceeded, result: "succeeded"), CancellationToken.None);
    }

    private static async Task AppendInterrupted(string directory, string runId, long cents, string payload)
    {
        var journal = new LocalRunEventLog(directory);
        await journal.AppendAsync(Event(runId, 1, EventKind.RunCreated), CancellationToken.None);
        await journal.AppendAsync(Event(runId, 2, EventKind.ModelRequested, model: "local"), CancellationToken.None);
        await journal.AppendAsync(Event(runId, 3, EventKind.ModelResponded, model: "local",
            cost: new Money(cents, "USD"), payload: payload), CancellationToken.None);
        await journal.AppendAsync(Event(runId, 4, EventKind.ToolCalled, tool: "files.read", approvedBy: "policy",
            payload: payload, data: new Dictionary<string, string> { ["callId"] = "c1" }), CancellationToken.None);
    }

    private static RuntimeEvent Event(string runId, long sequence, EventKind kind, string? model = null,
        Money? cost = null, string? result = null, string? verification = null, string? tool = null,
        string? approvedBy = null, string? payload = null, IReadOnlyDictionary<string, string>? data = null) =>
        new(runId, sequence, When, kind, Agent, "task", Context, tool, model, cost, result, verification,
            approvedBy, payload, data);

    private static Dictionary<string, string> Snapshot(string directory)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in Directory.GetFiles(directory))
            files.Add(Path.GetFileName(path), File.ReadAllText(path));
        return files;
    }
}
