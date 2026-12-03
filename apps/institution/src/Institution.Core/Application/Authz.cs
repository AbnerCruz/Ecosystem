using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

/// <summary>
/// Authorization is kernel code, never prompt text. Recomputed on every sensitive operation,
/// including when an old run resumes. Owner is a control identity; everyone else acts via grants.
/// Scopes: "instance" or "org:&lt;id&gt;" (that organization and its descendants).
/// </summary>
public static class Authz
{
    public sealed record GrantRow(string Id, string Action, string Scope, bool Delegable, bool RequiresApproval, string? ExpiresAt, string? ParentId);

    public static bool ActionMatches(string pattern, string action)
        => pattern == "*" || pattern == action || (pattern.EndsWith(".*") && action.StartsWith(pattern[..^1], StringComparison.Ordinal));

    /// <summary>True when pattern a covers everything pattern b covers.</summary>
    public static bool ActionCovers(string a, string b)
        => a == "*" || a == b || (a.EndsWith(".*") && (b.StartsWith(a[..^1], StringComparison.Ordinal)));

    public static List<string> Ancestors(SqliteConnection c, SqliteTransaction? tx, string orgId)
    {
        var list = new List<string>();
        string? cur = orgId;
        var guard = 0;
        while (cur != null && guard++ < 256)
        {
            list.Add(cur);
            cur = Db.Scalar(c, tx, "SELECT parent_id FROM organizations WHERE id=$i", ("$i", cur)) as string;
        }
        return list;
    }

    public static bool ScopeCovers(SqliteConnection c, SqliteTransaction? tx, string scope, string? targetOrg)
    {
        if (scope == "instance") return true;
        if (!scope.StartsWith("org:") || targetOrg == null) return false;
        return Ancestors(c, tx, targetOrg).Contains(scope[4..]);
    }

    /// <summary>Scope a ⊇ scope b.</summary>
    public static bool ScopeContains(SqliteConnection c, SqliteTransaction? tx, string a, string b)
    {
        if (a == "instance") return true;
        if (b == "instance") return false;
        return ScopeCovers(c, tx, a, b[4..]);
    }

    public static void EnsureActive(SqliteConnection c, SqliteTransaction? tx, Actor actor)
    {
        if (Db.Scalar(c, tx, "SELECT value FROM settings WHERE key='instance.suspended'") as string == "true" && !actor.IsOwner)
            throw new DomainException("suspended", "The instance is suspended", 423);
        var st = Db.Scalar(c, tx, "SELECT state FROM principals WHERE id=$i", ("$i", actor.PrincipalId)) as string;
        if (st != "active") throw new DomainException("principal_inactive", "Principal is not active", 403);
        if (actor.Kind == "agent")
        {
            var row = Db.Row(c, tx, "SELECT state, home_org_id FROM agents WHERE id=$i", ("$i", actor.PrincipalId));
            if (row == null || (string)row["state"]! != "active") throw new DomainException("agent_suspended", "Agent is not active", 423);
            if (row["home_org_id"] is string home)
                foreach (var o in Ancestors(c, tx, home))
                    if (Db.Scalar(c, tx, "SELECT state FROM organizations WHERE id=$i", ("$i", o)) as string == "suspended")
                        throw new DomainException("org_suspended", "An organization containing this agent is suspended", 423);
        }
    }

    public static bool GrantValid(SqliteConnection c, SqliteTransaction? tx, string grantId, string now, int depth = 0)
    {
        if (depth > 32) return false;
        var g = Db.Row(c, tx, "SELECT revoked_at, expires_at, parent_grant_id, granted_by FROM grants WHERE id=$i", ("$i", grantId));
        if (g == null || g["revoked_at"] != null) return false;
        if (g["expires_at"] is string e && string.CompareOrdinal(e, now) <= 0) return false;
        // A delegated grant dies with its parent and with its grantor's activity.
        if (Db.Scalar(c, tx, "SELECT state FROM principals WHERE id=$i", ("$i", g["granted_by"])) as string != "active") return false;
        return g["parent_grant_id"] is not string p || GrantValid(c, tx, p, now, depth + 1);
    }

    /// <summary>Returns the matching grant (null for owner) or throws forbidden.</summary>
    public static GrantRow? Require(SqliteConnection c, SqliteTransaction? tx, IClock clock, Actor actor, string action, string? targetOrg)
    {
        EnsureActive(c, tx, actor);
        if (actor.IsOwner) return null;
        var g = Find(c, tx, clock, actor.PrincipalId, action, targetOrg);
        if (g == null) throw new DomainException("forbidden", $"No grant allows '{action}'" + (targetOrg != null ? $" in {targetOrg}" : ""), 403);
        return g;
    }

    public static GrantRow? Find(SqliteConnection c, SqliteTransaction? tx, IClock clock, string principal, string action, string? targetOrg)
    {
        var now = Ids.Ts(clock.Now);
        GrantRow? best = null;
        foreach (var r in Db.Rows(c, tx, "SELECT id, action, scope, delegable, requires_approval, expires_at, parent_grant_id FROM grants WHERE subject_id=$s AND revoked_at IS NULL", ("$s", principal)))
        {
            var g = new GrantRow((string)r["id"]!, (string)r["action"]!, (string)r["scope"]!, (long)r["delegable"]! == 1, (long)r["requires_approval"]! == 1, r["expires_at"] as string, r["parent_grant_id"] as string);
            if (!ActionMatches(g.Action, action) || !ScopeCovers(c, tx, g.Scope, targetOrg) || !GrantValid(c, tx, g.Id, now)) continue;
            if (best == null || (best.RequiresApproval && !g.RequiresApproval)) best = g;
        }
        return best;
    }

    public static bool Allowed(SqliteConnection c, SqliteTransaction? tx, IClock clock, Actor actor, string action, string? targetOrg)
    {
        try { Require(c, tx, clock, actor, action, targetOrg); return true; } catch (DomainException) { return false; }
    }
}
