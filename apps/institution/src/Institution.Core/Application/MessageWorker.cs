using System.Text.Json;
using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

// Supplied only by the isolated service. These IDs select pre-existing records;
// the profile does not create a provider, authorize a participant or fund a job.
public sealed record MessageWorkerProfile(string AuthoritySha256, string Participant, long Revision,
    string Conversation, string Organization, string Agent, string Provider, string BaseUrl, string Model,
    int MaxSteps, int MaxOutputTokens, DateTimeOffset Expires);

public sealed partial class Platform
{
    internal MessageWorkerProfile? MessageWorker { get; private set; }
    internal string? WorkerPin { get; private set; }
    private Func<bool>? _current;

    public void BindMessageWorker(MessageWorkerProfile profile, Func<bool> current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (WorkerPin != null || profile.Revision < 1 || profile.Expires <= Clock.Now ||
            profile.MaxSteps is < 1 or > 100 || profile.MaxOutputTokens is < 1 or > 2048 ||
            profile.AuthoritySha256.Length != 64 || !profile.AuthoritySha256.All(char.IsAsciiHexDigit) ||
            new[] { profile.Participant, profile.Conversation, profile.Organization, profile.Agent, profile.Provider, profile.Model }
                .Any(string.IsNullOrWhiteSpace) ||
            !LocalModelEndpoint(profile.BaseUrl) || !current())
            throw new InvalidDataException("Invalid Messages worker profile");
        HttpHandlerFactory = LocalModelHandler;
        _current = current;
        WorkerPin = Ids.Sha256(JsonSerializer.Serialize(profile));
        MessageWorker = profile;
    }

    private bool CurrentWorker()
    {
        try { return MessageWorker!.Expires > Clock.Now && _current!(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException)
        { return false; }
    }

    // Only the authenticated participant command can mark a new job. Existing
    // requests and jobs from a withdrawn policy cannot acquire the new pin.
    private bool AdmitMessage(Ctx x, string agent, string conversation, JsonObject input)
    {
        if (MessageWorker is not { } w) return true;
        if (!x.FromMessages || w.Participant != x.Actor.PrincipalId || agent != w.Agent ||
            conversation != w.Conversation || !CurrentWorker()) return false;
        input["worker_pin"] = WorkerPin;
        return true;
    }

    private void RequireDeliveryAuthority(SqliteConnection c, SqliteTransaction tx, Actor actor)
    {
        if (MessageWorker != null && actor.Kind == "agent" &&
            (actor.PrincipalId != MessageWorker.Agent || actor.ExecutionId == null || WorkBlocked(c, tx, actor.ExecutionId) != null))
            throw new DomainException("forbidden", "Delivery authority ended", 403);
    }

    internal string? WorkBlocked(SqliteConnection c, SqliteTransaction? tx, string execution)
    {
        if (MessageWorker is not { } w) return null;
        var ctx = new Ctx(this, new Actor(w.Participant, false, "human"), c, tx);
        if (!CurrentWorker() || Db.Scalar(c, tx, "SELECT 1 " + RequestedWork + "\n" + """
            JOIN principals sender ON sender.id=m.sender_id AND sender.kind='human' AND sender.is_owner=0
             AND sender.state='active'
            WHERE e.id=$e AND a.id=$agent AND c.id=$chat AND c.organization_id=$org
             AND e.mission_id IS NULL AND e.state NOT IN ('cancelled','failed','completed')
             AND json_extract(e.checkpoint,'$.input.worker_pin')=$pin
             AND json_extract(e.checkpoint,'$.input.conversation_id')=c.id
             AND json_extract(e.checkpoint,'$.input.message_id')=m.id
             AND a.state='active' AND p.state='active' AND a.max_steps<=$max AND a.provider_id=$provider
            """, ("$me", w.Participant), ("$agent", w.Agent), ("$chat", w.Conversation), ("$org", w.Organization),
            ("$e", execution), ("$max", w.MaxSteps), ("$provider", w.Provider), ("$pin", WorkerPin)) == null ||
            !DirectGrant(ctx, "executions.read", w.Organization) || !DirectGrant(ctx, "artifacts.read", w.Organization) ||
            !DirectGrant(new Ctx(this, new Actor(w.Agent, false, "agent"), c, tx), "artifacts.create", w.Organization))
            return "delivery_authority";
        return null;
    }
    // Validate the selected provider snapshot, then require a real hard account
    // in the same transaction as Reserve. The regular worker allows no account.
    internal bool WorkerProvider(Dictionary<string, object?> row, string model)
    {
        if (WorkerPin == null) return true;
        var matches = MessageWorker is { } w
            ? row["id"] as string == w.Provider && model == w.Model && row["base_url"] as string == w.BaseUrl
            : LocalMissions is { } m && row["id"] as string == m.Provider && model == m.Model && row["base_url"] as string == m.BaseUrl;
        return matches && LocalProviderAllowed(row);
    }

    private static bool LocalProviderAllowed(Dictionary<string, object?> row) =>
            row["kind"] as string == "openai-chat" &&
            row["cost_policy"] as string == "declared_free" && row["secret_ref"] == null &&
            row["state"] as string == "active" && (long)row["supports_tools"]! == 1;

    internal string? BeforeWorkerCall(SqliteConnection c, SqliteTransaction tx, string execution, long version)
    {
        if (LocalMissions is { } policy) return BeforeMissionCall(c, tx, execution, version, policy);
        if (MessageWorker is not { } w) return null;
        if (WorkBlocked(c, tx, execution) is { } blocked) return blocked;
        if (Db.Scalar(c, tx, "SELECT 1 FROM providers WHERE id=$p AND version=$v",
            ("$p", w.Provider), ("$v", version)) == null) return "delivery_provider_changed";
        return RequireWorkerBudget(c, tx, w.Agent);
    }

    private static string? RequireWorkerBudget(SqliteConnection c, SqliteTransaction tx, string agent)
    {
        var account = Db.Row(c, tx, """
            SELECT state,balance,reserved FROM resource_accounts
             WHERE scope=$scope AND unit='tokens' AND hard=1 AND kind='limit'
            """, ("$scope", "agent:" + agent));
        if (account == null) return "budget_required: hard agent tokens";
        if (account["state"] as string != "active" || Dec(account["balance"]) < Dec(account["reserved"]))
            return "budget_unavailable";
        return null;
    }

    internal bool DeliveryTool(string execution, string command, JsonObject args)
    {
        if (MessageWorker is not { } w) return true;
        if (command == "artifacts.create")
            return args.All(a => a.Key is "name" or "content" or "media_type" or "organization_id") &&
                J.Opt(args, "organization_id") == w.Organization && J.Opt(args, "media_type") == "text/plain" &&
                J.Opt(args, "content") is { Length: > 0 and <= 50000 } &&
                Db.Read(c => Db.Scalar(c, null, "SELECT 1 FROM artifacts WHERE source=$source",
                    ("$source", $"principal:{w.Agent}/exec:{execution}")) == null);
        return command == "messages.send" && args.All(a => a.Key is "conversation_id" or "body" or "refs") &&
            J.Opt(args, "conversation_id") == w.Conversation && args["refs"] is JsonArray { Count: 1 } refs &&
            Db.Read(c => Db.Scalar(c, null, """
                SELECT 1 FROM artifacts WHERE id=$id AND owner_id=$a AND source=$source
                 AND organization_id=$org AND media_type='text/plain' AND classification='org'
                """, ("$id", refs[0]?.ToString()), ("$a", w.Agent), ("$source", $"principal:{w.Agent}/exec:{execution}"),
                ("$org", w.Organization)) != null);
    }
}
