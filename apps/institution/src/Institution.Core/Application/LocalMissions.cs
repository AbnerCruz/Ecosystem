using System.Text.Json;
using Microsoft.Data.Sqlite;
using Institution.Core.Storage;

namespace Institution.Core.Application;

// Opt-in at composition only, on a dedicated institutional host. This is a
// restriction, never a grant. No client command can enroll a provider or job.
public sealed record LocalMissionProfile(string Provider, string BaseUrl, string Model, int MaxOutputTokens);

public sealed partial class Platform
{
    internal LocalMissionProfile? LocalMissions { get; private set; }

    public void BindLocalMissions(LocalMissionProfile profile)
    {
        if (WorkerPin != null || profile.MaxOutputTokens is < 1 or > 2048 ||
            string.IsNullOrWhiteSpace(profile.Provider) || string.IsNullOrWhiteSpace(profile.Model) ||
            !LocalModelEndpoint(profile.BaseUrl))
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
