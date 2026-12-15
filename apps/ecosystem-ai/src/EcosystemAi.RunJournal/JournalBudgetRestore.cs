using AgentRuntime;

namespace EcosystemAi.RunJournal;

/// <summary>
/// Reaplica, num ledger fresco, só o custo já conciliado em ModelResponded.
/// Não chama provedor, não grava no journal e não refaz ferramenta.
/// </summary>
public sealed record JournalBudgetRestoreResult(
    bool Applied,
    Money? SettledCost,
    Money? Remaining,
    int RunsRead,
    int InterruptedRuns,
    int OpenToolCalls,
    int OpenReservations,
    string? Refusal);

public static class JournalBudgetRestore
{
    public static async Task<JournalBudgetRestoreResult> Apply(ILedger ledger, BudgetScope scope, string currency,
        string journalDirectory, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        ArgumentException.ThrowIfNullOrWhiteSpace(journalDirectory);
        var root = Path.GetFullPath(journalDirectory);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException("Diretório de journal inexistente.");

        var log = new LocalRunEventLog(root);
        var inventory = log.InspectRuns(cancellationToken: cancellationToken);
        if (inventory.UnavailableFiles > 0 || inventory.Truncated)
            return Refuse(inventory.Runs.Count, "Journal incompleto ou acima do limite de leitura; nada foi reaplicado.");

        Money settled = Money.Zero(currency);
        var interrupted = 0;
        var openTools = 0;
        var openReservations = 0;
        foreach (var summary in inventory.Runs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var events = await log.ReadRunAsync(summary.RunId, cancellationToken);
            var state = RunState.Replay(events);
            if (!state.IsTerminal) interrupted++;
            var awaitingModel = false;
            var open = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var entry in events)
            {
                switch (entry.Kind)
                {
                    case EventKind.ModelRequested:
                        if (awaitingModel) openReservations++;
                        awaitingModel = true;
                        break;
                    case EventKind.ModelResponded:
                        awaitingModel = false;
                        if (entry.Cost is not { } cost)
                            return Refuse(inventory.Runs.Count, "Custo de resposta ausente; nada foi reaplicado.");
                        if (!string.Equals(cost.Currency, currency, StringComparison.Ordinal))
                            return Refuse(inventory.Runs.Count, "Moeda do journal diferente do ledger; nada foi reaplicado.");
                        try { settled += cost; }
                        catch (OverflowException)
                        {
                            return Refuse(inventory.Runs.Count, "Soma de custos estoura unidade mínima; nada foi reaplicado.");
                        }
                        break;
                    case EventKind.ProviderFailed:
                    case EventKind.BudgetExceeded:
                    case EventKind.RunBlocked:
                    case EventKind.RunCancelled:
                    case EventKind.RunFailed:
                    case EventKind.RunSucceeded:
                        awaitingModel = false;
                        break;
                    case EventKind.ToolCalled:
                        var opened = CallKey(entry);
                        open[opened] = open.GetValueOrDefault(opened) + 1;
                        break;
                    case EventKind.ToolResult:
                    case EventKind.ToolDenied:
                        var closed = CallKey(entry);
                        if (open.TryGetValue(closed, out var pending) && pending > 0)
                            open[closed] = pending - 1;
                        break;
                }
            }
            if (awaitingModel) openReservations++;
            openTools += open.Values.Sum();
        }

        if (settled.Minor == 0)
            return new(true, settled, ledger.Remaining(scope), inventory.Runs.Count,
                interrupted, openTools, openReservations, null);

        if (!ledger.TryReserve([scope], settled, out var reservation, out _))
            return new(false, settled, ledger.Remaining(scope), inventory.Runs.Count,
                interrupted, openTools, openReservations,
                "Limite não cobre o custo conciliado ou não há orçamento; nada foi reaplicado.");

        ledger.Settle(reservation!, settled);
        return new(true, settled, ledger.Remaining(scope), inventory.Runs.Count,
            interrupted, openTools, openReservations, null);
    }

    public static IReadOnlyList<string> Describe(JournalBudgetRestoreResult result)
    {
        var lines = new List<string>
        {
            "Custo conciliado: " + (result.SettledCost?.ToString() ?? "desconhecido"),
            $"Runs lidos: {result.RunsRead}",
            $"Execuções interrompidas: {result.InterruptedRuns}",
            $"Ferramentas sem resultado: {result.OpenToolCalls}",
            $"Reservas sem resposta: {result.OpenReservations}",
            "Aplicado: " + (result.Applied ? "sim" : "não"),
        };
        if (result.Applied)
            lines.Add("Orçamento restante: " + (result.Remaining?.ToString() ?? "sem limite"));
        if (!string.IsNullOrWhiteSpace(result.Refusal))
            lines.Add("Motivo: " + result.Refusal);
        return lines;
    }

    private static JournalBudgetRestoreResult Refuse(int runsRead, string reason) =>
        new(false, null, null, runsRead, 0, 0, 0, reason);

    private static string CallKey(RuntimeEvent entry)
    {
        if (entry.Data is { } data && data.TryGetValue("callId", out var id) && !string.IsNullOrWhiteSpace(id))
            return "id:" + id;
        return "tool:" + (entry.Tool ?? "");
    }
}
