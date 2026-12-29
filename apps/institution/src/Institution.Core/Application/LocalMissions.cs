using System.Text.Json;
using Microsoft.Data.Sqlite;
using Institution.Core.Storage;

namespace Institution.Core.Application;

// Opt-in at composition only, on a dedicated institutional host. This is a
// restriction, never a grant. No client command can enroll a provider or job.
public sealed record LocalMissionProfile(string Provider, string BaseUrl, string Model, int MaxOutputTokens);

public sealed record LocalMissionCheck(string Status, bool ProfileBound, int? MaxOutputTokens,
    long? MaxSteps, int MaxConcurrentRunsPerWorker, decimal? AvailableHardTokens);

public sealed partial class Platform
{
    internal LocalMissionProfile? LocalMissions { get; private set; }

    private static bool ValidProfile(LocalMissionProfile profile) =>
        profile.MaxOutputTokens is >= 1 and <= 2048 && !string.IsNullOrWhiteSpace(profile.Provider) &&
        !string.IsNullOrWhiteSpace(profile.Model) && LocalModelEndpoint(profile.BaseUrl);

    internal static int RunLimit(string? setting, int fallback) =>
        int.TryParse(setting, out var n) ? Math.Clamp(n, 1, 8) : fallback;

    // Trusted host only. No command, binding, probe, reservation or dispatch.
    // The supplied profile is an operator input, not proof of approval or availability.
    public LocalMissionCheck CheckLocalMissionConfiguration(LocalMissionProfile? profile, string agent) =>
        Db.Read(c => InspectLocalMission(c, profile, agent, Options.MaxConcurrentRuns, Clock.Now,
            LocalMissions, MessageWorker != null));

    internal static LocalMissionCheck InspectLocalMission(SqliteConnection c, LocalMissionProfile? profile,
        string agent, int fallback, DateTimeOffset now, LocalMissionProfile? bound, bool messages)
    {
        using var tx = c.BeginTransaction(deferred: true);
        string? SettingValue(string key) => Db.Scalar(c, tx, "SELECT value FROM settings WHERE key=$k", ("$k", key)) as string;
        var configured = SettingValue("runs.max_concurrent");
        var limit = messages ? 1 : RunLimit(configured, fallback);
        long? steps = null;
        decimal? available = null;
        LocalMissionCheck Report(string status) => new(status, bound != null && bound == profile,
            profile?.MaxOutputTokens, steps, limit, available);

        if (messages || bound != null && bound != profile) return Report("profile_conflict");
        if (profile == null) return Report("profile_absent");
        if (!ValidProfile(profile)) return Report("invalid_profile");
        if (limit is < 1 or > 8 || configured != null && (!int.TryParse(configured, out var n) || n != limit))
            return Report("invalid_concurrency");
        var a = Db.Row(c, tx, """
            SELECT a.provider_id,a.model,a.max_steps,a.tools FROM agents a JOIN principals p ON p.id=a.id
            WHERE a.id=$a AND a.state='active' AND p.kind='agent' AND p.state='active'
            """, ("$a", agent));
        if (a == null) return Report("agent_unavailable");
        steps = (long)a["max_steps"]!;
        if (steps is < 1 or > 100) return Report("invalid_steps");
        if (a["provider_id"] is not string id) return Report("no_provider");
        var provider = Db.Row(c, tx, "SELECT * FROM providers WHERE id=$id", ("$id", id));
        if (provider == null) return Report("no_provider");
        if (id != profile.Provider || provider["base_url"] as string != profile.BaseUrl ||
            (a["model"] as string ?? provider["default_model"] as string) != profile.Model ||
            !LocalProviderAllowed(provider)) return Report("provider_mismatch");
        if (provider["cooldown_until"] is string until && string.CompareOrdinal(until, Ids.Ts(now)) > 0)
            return Report("provider_cooldown");
        if (!J.A(a["tools"] as string).Any(tool => tool != null && Authz.ActionMatches(tool.ToString(), "missions.submit")))
            return Report("submission_tool_missing");
        if (RequireWorkerBudget(c, tx, agent) is {} reason) return Report(reason.Split(':')[0]);
        foreach (var scope in BudgetScopes(c, tx, agent))
        {
            var row = Db.Row(c, tx, "SELECT state,hard,balance,reserved FROM resource_accounts WHERE scope=$s AND unit='tokens'", ("$s", scope));
            if (row == null) continue;
            if (row["state"] is not "active") return Report("budget_suspended");
            if (row["hard"] is not 1L) continue;
            var left = Dec(row["balance"]) - Dec(row["reserved"]);
            available = Math.Min(available ?? left, left);
        }
        // The actual input depends on the future prompt and tools. Reserve remains authoritative.
        if (available == null || available < profile.MaxOutputTokens + 64) return Report("budget_insufficient");
        if (SettingValue("dispatch.paused") == "true") return Report("dispatch_paused");
        return Report(bound == null ? "configuration_only" : "profile_bound");
    }

    public void BindLocalMissions(LocalMissionProfile profile)
    {
        if (WorkerPin != null || !ValidProfile(profile))
            throw new InvalidDataException("Invalid local mission profile");

        HttpHandlerFactory = LocalModelHandler;
        WorkerPin = "mission:" + Ids.Sha256(JsonSerializer.Serialize(profile));
        LocalMissions = profile;
    }

    private static bool LocalModelEndpoint(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" &&
        uri.Port > 0 && url == $"{uri.Scheme}://127.0.0.1:{uri.Port}/v1";

    private static HttpMessageHandler LocalModelHandler() =>
        new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false };

    // Recheck both under the reservation transaction and immediately before dispatch.
    private string? BeforeMissionCall(SqliteConnection c, SqliteTransaction tx, string execution,
        long version, LocalMissionProfile policy)
    {
        var agent = Db.Scalar(c, tx, """
            SELECT a.id FROM executions e
            JOIN missions m ON m.id=e.mission_id AND m.assignee_id=e.agent_id
            JOIN agents a ON a.id=e.agent_id AND a.state='active'
            JOIN providers p ON p.id=a.provider_id
            WHERE e.id=$e AND m.state IN ('ready','in_progress')
              AND json_extract(e.checkpoint,'$.input.worker_pin')=$pin
              AND p.id=$provider AND p.version=$v AND COALESCE(a.model,p.default_model)=$model
            """, ("$e", execution), ("$pin", WorkerPin), ("$provider", policy.Provider),
            ("$v", version), ("$model", policy.Model)) as string;
        return agent == null ? "mission_scope_changed" : RequireWorkerBudget(c, tx, agent);
    }
}
