using System.Globalization;
using System.Text.Json.Nodes;

namespace Urbe.Core.Mai;

/// <summary>
/// The Numa side of the job contract <c>eco-job.numa-artifacts.v1</c> (versioned schema and description:
/// <c>docs/proposals/numa-1107-lab/course/job-contract.v1.md</c>). Followed by contract only: there is no project or code reference to
/// whoever executes the job (NN-002, NN-007). The Numa works fully without it (NN-003): everything under <c>Urbe.Core.Mai</c> is opt-in and off by default.
/// </summary>
public static class MaiJobContract
{
    public const string Id = "eco-job.numa-artifacts.v1";
    public const string Submit = "numa.jobs.submit", Get = "numa.jobs.get", List = "numa.jobs.list", Links = "numa.links.list",
        Decide = "approvals.decide", Cancel = "executions.cancel";
}

/// <summary>What a job is doing, as the person sees it. Projected by the Mai from its durable execution; the Numa never stores it twice.</summary>
public enum MaiJobState { Queued, Running, WaitingApproval, Blocked, Done, Failed, Cancelled, Unknown }

/// <summary>One note the job tried to deliver. <c>Written</c> is the only outcome that counts as delivered.</summary>
public sealed record MaiArtifact(string Path, string Outcome, string? Detail)
{
    public bool Written => Outcome == "written";
}

/// <summary>An action waiting for the person's decision, bound by the Mai to the exact parameters (for a note write: its path).</summary>
public sealed record MaiApproval(string Id, string Action, string? Path);

/// <summary>A hard limit of the job in one unit and what is left of it.</summary>
public sealed record MaiBudgetLine(string Unit, string Limit, string? Remaining = null);

public sealed record MaiJob(
    string Id, string JobKey, string ExecutionId, MaiJobState State, string? WaitReason, string? Error, string? Result,
    IReadOnlyList<string> ExpectedPaths, IReadOnlyList<string> MissingPaths, IReadOnlyList<MaiArtifact> Artifacts,
    IReadOnlyList<MaiApproval> PendingApprovals, IReadOnlyList<MaiBudgetLine> Budget, IReadOnlyDictionary<string, string> Cost,
    string? CreatedAt, string? UpdatedAt)
{
    /// <summary>The job stopped because its own limit ran out (the owner may raise it on the Mai; the Numa cannot).</summary>
    public bool IsBudgetStop => State == MaiJobState.Blocked && WaitReason?.StartsWith("budget", StringComparison.Ordinal) == true;

    public bool IsFinished => State is MaiJobState.Done or MaiJobState.Failed or MaiJobState.Cancelled;

    public IReadOnlyList<string> DeliveredPaths => Artifacts.Where(a => a.Written).Select(a => a.Path).Order(StringComparer.Ordinal).ToList();

    /// <summary>The first line of what is wrong, in the person's words, or null when nothing is.</summary>
    public bool IsDeliveryUnconfirmed => State == MaiJobState.Failed &&
        Error?.StartsWith("artifacts_unconfirmed:", StringComparison.Ordinal) == true;

    public string? Problem => State switch
    {
        MaiJobState.Failed when IsDeliveryUnconfirmed
            => "A Mai não confirmou a entrega das notas deste pedido.",
        MaiJobState.Failed => Error ?? "A Mai não conseguiu terminar este pedido.",
        MaiJobState.Blocked when IsBudgetStop => "Parou no limite de custo do pedido. Quem administra a Mai pode aumentá-lo.",
        MaiJobState.Blocked => "Parado: " + (WaitReason ?? "a Mai está esperando algo"),
        _ => null
    };

    public static MaiJob Parse(JsonObject j)
    {
        static string Str(JsonObject o, string name) => o[name]?.ToString() ?? "";
        static string? Opt(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;
        static List<string> Strings(JsonNode? n) => (n as JsonArray)?.Select(x => x?.ToString() ?? "").Where(s => s.Length > 0).ToList() ?? [];
        var state = Str(j, "state") switch
        {
            "queued" => MaiJobState.Queued,
            "running" => MaiJobState.Running,
            "waiting-approval" => MaiJobState.WaitingApproval,
            "blocked" => MaiJobState.Blocked,
            "done" => MaiJobState.Done,
            "failed" => MaiJobState.Failed,
            "cancelled" => MaiJobState.Cancelled,
            _ => MaiJobState.Unknown
        };
        var artifacts = (j["artifacts"] as JsonArray)?.OfType<JsonObject>().Select(a => new MaiArtifact(Str(a, "path"), Str(a, "outcome"), Opt(a, "detail"))).ToList() ?? [];
        var approvals = (j["pending_approvals"] as JsonArray)?.OfType<JsonObject>().Select(a => new MaiApproval(Str(a, "id"), Str(a, "action"), a["params"]?["path"]?.ToString())).ToList() ?? [];
        var budget = (j["budget"] as JsonArray)?.OfType<JsonObject>().Select(b => new MaiBudgetLine(Str(b, "unit"), Str(b, "limit"), Opt(b, "remaining"))).ToList() ?? [];
        var cost = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (j["cost"] is JsonObject c) foreach (var (unit, v) in c) cost[unit] = v?.ToString() ?? "0";
        return new MaiJob(Str(j, "id"), Str(j, "job_key"), Str(j, "execution_id"), state, Opt(j, "wait_reason"), Opt(j, "error"), Opt(j, "result"),
            Strings(j["expected_artifacts"]), Strings(j["missing_artifacts"]), artifacts, approvals, budget, cost, Opt(j, "created_at"), Opt(j, "updated_at"));
    }

    /// <summary>The spend of the first unit, for a short line ("0,0140 USD"), or null when nothing was spent.</summary>
    public string? CostLine => Cost.Count == 0 ? null
        : string.Join(" · ", Cost.Select(kv => (decimal.TryParse(kv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d.ToString("0.####", CultureInfo.GetCultureInfo("pt-BR")) : kv.Value) + " " + kv.Key));
}

/// <summary>The words the interface uses for each state (one place, so the list, the chip and the tests agree).</summary>
public static class MaiJobWords
{
    public static string Chip(MaiJob job) => job.State switch
    {
        MaiJobState.Queued => "Na fila",
        MaiJobState.Running => "Em andamento",
        MaiJobState.WaitingApproval => "Aguarda você",
        MaiJobState.Blocked when job.IsBudgetStop => "Parou no limite",
        MaiJobState.Blocked => "Parado",
        MaiJobState.Done => "Pronto",
        MaiJobState.Failed when job.IsDeliveryUnconfirmed => "Entrega não confirmada",
        MaiJobState.Failed => "Falhou",
        MaiJobState.Cancelled => "Cancelado",
        _ => "Desconhecido"
    };
}
