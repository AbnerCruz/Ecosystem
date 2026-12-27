using System.Text.Json.Nodes;
using Institution.Core.Storage;

namespace Institution.Core.Application;

public sealed partial class Platform
{
    // Do not expose the general org feed, execution logs or arbitrary artifact ids to the app.
    // Match the request, both current participants and the agent's home in one query.
    private const string RequestedWork = """
        FROM executions e
        JOIN agents a ON a.id=e.agent_id
        JOIN principals p ON p.id=a.id
        JOIN messages m ON e.trigger='message:'||m.id AND m.sender_id=$me
        JOIN conversations c ON c.id=m.conversation_id AND c.organization_id=a.home_org_id
        JOIN participants u ON u.conversation_id=c.id AND u.principal_id=$me
        JOIN participants v ON v.conversation_id=c.id AND v.principal_id=a.id
        """;

    private static bool DirectGrant(Ctx x, string action, string org) =>
        Db.Rows(x.C, x.Tx, """
            SELECT id FROM grants WHERE subject_id=$me AND action=$act AND scope=$scope
             AND revoked_at IS NULL AND requires_approval=0
            """, ("$me", x.Actor.PrincipalId), ("$act", action), ("$scope", "org:" + org))
            .Any(r => Authz.GrantValid(x.C, x.Tx, (string)r["id"]!, x.Now));

    private static JsonNode DeliveryQuery(Ctx x, CommandDef def, JsonObject args, Action<Ctx> validate)
    {
        static DomainException Denied() => new("forbidden", "Delivery unavailable", 403);
        var me = x.Actor.PrincipalId;
        if (def.Name == "executions.list")
        {
            if (args.Any(k => k.Key != "limit")) throw Denied();
            var limit = Math.Clamp(J.Int(args, "limit", 100), 1, 100);
            var result = new JsonArray();
            foreach (var r in Db.Rows(x.C, null,
                "SELECT e.id,e.agent_id,p.name AS agent_name,e.trigger,e.state,c.organization_id " +
                RequestedWork + " ORDER BY e.created_at DESC,e.id LIMIT $n", ("$me", me), ("$n", limit)))
            {
                if (!DirectGrant(x, "executions.read", (string)r["organization_id"]!)) continue;
                r.Remove("organization_id");
                result.Add(J.RowToJson(r));
            }
            validate(x);
            return result;
        }

        if (def.Name != "artifacts.read" || args.Any(k => k.Key is not ("id" or "max_chars")) ||
            J.Int(args, "max_chars", 50000) != 50000) throw Denied();
        var id = J.Req(args, "id");
        string? VisibleOrg() => Db.Scalar(x.C, null, "SELECT c.organization_id " + RequestedWork + "\n" + """
            JOIN artifacts f ON f.owner_id=a.id AND f.organization_id=c.organization_id
              AND f.source='principal:'||a.id||'/exec:'||e.id
            JOIN messages reply ON reply.conversation_id=c.id AND reply.sender_id=a.id
              AND reply.seq>m.seq AND reply.refs=json_array(f.id)
            WHERE f.id=$id AND e.state='completed' AND f.media_type='text/plain'
              AND f.classification='org' AND f.size BETWEEN 1 AND 200000
            """, ("$me", me), ("$id", id)) as string;
        bool Granted(string org) => DirectGrant(x, "executions.read", org) && DirectGrant(x, "artifacts.read", org);
        if (VisibleOrg() is not { } org || !Granted(org)) throw Denied();
        if (def.Handler(x, args) is not JsonObject file || file["hash_verified"]?.GetValue<bool>() != true ||
            file["truncated"]?.GetValue<bool>() != false || VisibleOrg() != org || !Granted(org)) throw Denied();
        validate(x);
        var response = new JsonObject();
        foreach (var field in new[] { "id", "owner_id", "organization_id", "classification", "media_type",
            "source", "size", "version", "content", "sha256", "hash_verified", "truncated" })
            response[field] = file[field]?.DeepClone();
        return response;
    }
}
