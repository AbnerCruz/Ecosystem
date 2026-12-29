using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;
using Mai.Context;
using Microsoft.Data.Sqlite;

namespace Institution.Server;

// Internal application port only. A future reviewed host must authenticate a dedicated
// session and resolve its live subject binding independently of the conversation DB.
// Never bind this proof, its profile, or a principal from request parameters.
internal interface IContextProof
{
    // Already authenticated by the host. Reading these properties must not perform I/O.
    ConfirmedContext Bound { get; }
    CancellationToken Ended { get; }
    ConfirmedContext? Revalidate();
}

internal sealed record ConfirmedContext(ContextPolicy Profile, ContextPerson Viewer,
    string Session, long BindingRevision, DateTimeOffset Expires);

internal sealed record ContextProfile(ContextPolicy Policy, string Issuer, string Instance,
    string MessagesClient, string MessagesAudience);

internal sealed class ContextQuery : IContextSession
{
    private readonly Platform domain;
    private readonly IContextProof authority;

    private readonly ConfirmedContext bound;
    public ContextPolicy Policy => bound.Profile;
    public ContextPerson Viewer => bound.Viewer;
    public CancellationToken Ended { get; }

    private ContextQuery(Platform domain, IContextProof authority,
        ConfirmedContext bound, CancellationToken ended)
        => (this.domain, this.authority, this.bound, Ended) =
            (domain, authority, bound, ended);

    // No profile is registered at startup. No command, agent tool, HTTP route or write path.
    internal static IContextSession? Open(Platform domain, ContextProfile? profile, IContextProof? authority)
    {
        if (authority == null || profile?.Policy is not { } policy ||
            policy.Origin is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true,
                UserInfo: "", PathAndQuery: "/", Fragment: "" } ||
            !Uri.TryCreate(profile.Issuer, UriKind.Absolute, out var issuer) ||
            issuer.Scheme != "https" || issuer.UserInfo != "" || issuer.Query != "" || issuer.Fragment != "" ||
            !Id(profile.Instance) || profile.Instance != domain.Setting("instance.id") ||
            !Id(profile.MessagesClient) || !Id(profile.MessagesAudience) || !Id(policy.Client) || !Id(policy.Audience) ||
            policy.Client == profile.MessagesClient || policy.Audience == profile.MessagesAudience ||
            policy.Client == policy.Audience) return null;
        var ended = authority.Ended;
        var bound = authority.Bound;
        if (!ended.CanBeCanceled || ended.IsCancellationRequested || bound?.Viewer is not { } person ||
            bound.Profile != policy || person.Issuer != profile.Issuer || person.Instance != profile.Instance ||
            !Id(person.Subject) || !Id(person.Participant) || !Id(bound.Session) ||
            bound.BindingRevision <= 0 || bound.Expires <= domain.Clock.Now) return null;
        return new ContextQuery(domain, authority, bound, ended);
    }

    private static bool Id(string? id) => id is { Length: > 0 and <= 256 } &&
        !id.Any(char.IsWhiteSpace) && !id.Any(char.IsControl);

    private void RequireCurrent()
    {
        if (authority.Revalidate() != bound ||
            authority.Ended != Ended || Ended.IsCancellationRequested || bound.Expires <= domain.Clock.Now)
            throw new UnauthorizedAccessException();
    }

    public async Task<ConversationWork> ReadAsync(string room, CancellationToken ct)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct, Ended);
        var result = await Task.Run(() => Read(room, pending.Token), pending.Token).ConfigureAwait(false);
        pending.Token.ThrowIfCancellationRequested();
        return result;
    }

    private ConversationWork Read(string room, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Id(room)) throw new UnauthorizedAccessException();
        RequireCurrent();
        var result = domain.Db.Read(c =>
        {
            using var tx = c.BeginTransaction(deferred: true);
            var (org, name) = Require(c, tx, room, Viewer);
            return Snapshot(c, tx, Viewer, room, org, name, ct);
        });
        result.Validate();
        ct.ThrowIfCancellationRequested();
        // Recheck independently of the first SQLite snapshot and without holding it
        // over a call to the authority. A withdrawn grant must not release stale data.
        RequireCurrent();
        domain.Db.Read(c =>
        {
            using var tx = c.BeginTransaction(deferred: true);
            if (Require(c, tx, room, Viewer).Org != result.OrganizationId)
                throw new UnauthorizedAccessException();
            return true;
        });
        ct.ThrowIfCancellationRequested();
        return result;
    }

    private (string Org, string Name) Require(SqliteConnection c, SqliteTransaction tx, string room, ContextPerson viewer)
    {
        var row = Db.Row(c, tx, """
            SELECT o.id,o.name FROM conversations r
            JOIN organizations o ON o.id=r.organization_id AND o.state='active'
            JOIN participants p ON p.conversation_id=r.id
            JOIN principals h ON h.id=p.principal_id AND h.kind='human' AND h.is_owner=0 AND h.state='active'
            JOIN memberships m ON m.principal_id=h.id AND m.organization_id=o.id
            WHERE r.id=$room AND h.id=$me AND (m.valid_until IS NULL OR m.valid_until>$now)
              AND (SELECT value FROM settings WHERE key='instance.id')=$instance LIMIT 1
            """, ("$room", room), ("$me", viewer.Participant), ("$now", Ids.Ts(domain.Clock.Now)),
            ("$instance", viewer.Instance)) ?? throw new UnauthorizedAccessException();
        var org = (string)row["id"]!;
        var ancestors = Authz.Ancestors(c, tx, org);
        if (ancestors.Count >= 256 || ancestors.Distinct().Count() != ancestors.Count ||
            ancestors.Any(id => Db.Scalar(c, tx, "SELECT state FROM organizations WHERE id=$id", ("$id", id)) as string != "active"))
            throw new UnauthorizedAccessException();
        var actor = new Actor(viewer.Participant, false, "human");
        foreach (var action in new[] { "organizations.get", "missions.read", "agents.read" })
        {
            Authz.GrantRow? grant;
            try { grant = Authz.Require(c, tx, domain.Clock, actor, action, org); }
            catch (DomainException) { throw new UnauthorizedAccessException(); }
            if (grant is not { RequiresApproval: false, ParentId: null } || grant.Action != action ||
                grant.Scope != "org:" + org ||
                Db.Scalar(c, tx, "SELECT limits FROM grants WHERE id=$id", ("$id", grant.Id)) as string != "{}")
                throw new UnauthorizedAccessException();
        }
        return (org, (string)row["name"]!);
    }

    private ConversationWork Snapshot(SqliteConnection c, SqliteTransaction tx, ContextPerson viewer,
        string room, string org, string name, CancellationToken ct)
    {
        var people = Db.Rows(c, tx, """
            SELECT p.id,p.name,group_concat(m.role, ' · ' ORDER BY m.role) AS role
            FROM memberships m JOIN principals p ON p.id=m.principal_id AND p.state='active'
            LEFT JOIN agents a ON a.id=p.id AND a.home_org_id=$org
            WHERE m.organization_id=$org AND (m.valid_until IS NULL OR m.valid_until>$now)
              AND (p.kind='human' OR a.id IS NOT NULL)
            GROUP BY p.id,p.name ORDER BY p.name,p.id LIMIT 101
            """, ("$org", org), ("$now", Ids.Ts(domain.Clock.Now)))
            .Select(r => new VisibleMember((string)r["id"]!, (string)r["name"]!, (string)r["role"]!)).ToArray();
        if (people.Length > 100) throw new InvalidDataException();
        var visible = people.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        ct.ThrowIfCancellationRequested();
        var dependencies = Db.Rows(c, tx, """
            SELECT d.mission_id,d.depends_on FROM mission_deps d JOIN missions m ON m.id=d.mission_id
            WHERE m.organization_id=$org ORDER BY d.mission_id,d.depends_on
            """, ("$org", org)).ToLookup(r => (string)r["mission_id"]!, r => (string)r["depends_on"]!);
        var missions = Db.Rows(c, tx, """
            SELECT id,title,state,assignee_id FROM missions WHERE organization_id=$org
            ORDER BY priority DESC,created_at,id
            """, ("$org", org)).Select(r =>
            {
                ct.ThrowIfCancellationRequested();
                var id = (string)r["id"]!;
                var person = r["assignee_id"] as string;
                var hidden = person != null && !visible.Contains(person);
                return new VisibleMission(id, (string)r["title"]!, (string)r["state"]!,
                    hidden ? null : person, hidden, dependencies[id].ToArray());
            }).ToArray();
        return new(viewer, room, org, name, true, people, missions);
    }
}
