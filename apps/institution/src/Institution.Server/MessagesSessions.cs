using System.Net;
using System.Net.Sockets;
using System.Net.Http.Headers;
using System.Text.Json;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Server;

// Only the operator may change the subject map. The service holds read-only
// access to it. Session rotation has separate storage outside data backups.
internal sealed class MessagesSessions
{
    private readonly string _policy, _sessions, _profile;
    private readonly Uri _userinfo;
    // Keep the exact TLS authority (including SNI and certificate checks), but
    // connect only to the existing HTTPS listener on this machine.
    private static readonly HttpClient Http = new(new SocketsHttpHandler
        {
            UseProxy = false, UseCookies = false, AllowAutoRedirect = false,
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(IPAddress.Loopback, 443, ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch { socket.Dispose(); throw; }
            }
        })
        { Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 16384 };

    public MessagesSessions(string path, string sessions, string profile, string issuer)
    {
        _policy = path + ".policy";
        _sessions = sessions;
        _profile = profile;
        _userinfo = new Uri(issuer + "/protocol/openid-connect/userinfo");
        using var db = Open();
        using var policy = OpenPolicy();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _sessions, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 3
        }.ToString());
        try
        {
            connection.Open();
            Db.Exec(connection, null, "PRAGMA synchronous=FULL; PRAGMA trusted_schema=OFF");
            if (Db.Scalar(connection, null, "SELECT profile FROM settings WHERE id=1") as string != _profile)
                throw new InvalidDataException("Wrong session store");
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    private SqliteConnection OpenPolicy()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _policy, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 3
        }.ToString());
        try
        {
            db.Open();
            Db.Exec(db, null, "PRAGMA trusted_schema=OFF");
            if (Db.Scalar(db, null, "SELECT profile FROM settings WHERE id=1") as string != _profile)
                throw new InvalidDataException("Wrong authority profile");
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    internal bool CurrentRevision(string participant, long revision)
    {
        using var db = OpenPolicy();
        return Db.Scalar(db, null, """
            SELECT 1 FROM bindings WHERE participant=$p AND enabled=1 AND revision=$r
            """, ("$p", participant), ("$r", revision)) != null;
    }

    private string? Permitted(string subject, long issued)
    {
        using var db = OpenPolicy();
        return Db.Scalar(db, null, """
            SELECT participant FROM bindings WHERE subject=$sub AND enabled=1 AND changed < $issued
            """, ("$sub", subject), ("$issued", issued)) as string;
    }

    public async Task<MessagesAuthority.Grant?> Admit(string bearer, string subject, string sid, string jti,
        long issued, long expires, bool exchange, CancellationToken ct)
    {
        var participant = Permitted(subject, issued);
        if (participant == null) return null;
        var grant = new MessagesAuthority.Grant(subject, participant, sid, jti);
        // The JWT alone cannot prove that the IdP session has not ended.
        using var request = new HttpRequestMessage(HttpMethod.Get, _userinfo);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        using var response = await Http.SendAsync(request, ct);
        if (response.StatusCode != System.Net.HttpStatusCode.OK) return null;
        var body = JsonElement.Parse(await response.Content.ReadAsByteArrayAsync(ct),
            new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("sub", out var sub) ||
            sub.ValueKind != JsonValueKind.String || sub.GetString() != subject) return null;
        if (!exchange) return Current(grant, issued, expires) ? grant : null;

        // Only whoami can admit a new token. A competing request may have
        // renewed or withdrawn this login while the IdP was responding.
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        ct.ThrowIfCancellationRequested();
        if (Permitted(subject, issued) != participant || DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= expires)
            return null;
        var previous = Db.Row(db, tx,
            "SELECT token,issued FROM logins WHERE subject=$sub AND session=$sid", ("$sub", subject), ("$sid", sid));
        if (previous != null && (long)previous["issued"]! >= issued)
            return (long)previous["issued"]! == issued && (string)previous["token"]! == jti ? grant : null;
        // Bound the session cache. A row may only be collected once every token
        // it could supersede has expired, even across refresh and restart.
        Db.Exec(db, tx, "DELETE FROM logins WHERE issued<=$cut", ("$cut", DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 300));
        int changed = Db.Exec(db, tx, """
            INSERT INTO logins(subject,session,token,issued) VALUES ($sub,$sid,$jti,$iat)
            ON CONFLICT(subject,session) DO UPDATE SET token=excluded.token,issued=excluded.issued
            WHERE excluded.issued>issued
            """, ("$sub", subject), ("$sid", sid), ("$jti", jti), ("$iat", issued));
        if (changed != 1) return null;
        tx.Commit();
        return grant;
    }

    public bool Current(MessagesAuthority.Grant grant, long issued, long expires)
    {
        using var db = Open();
        return Db.Scalar(db, null, """
            SELECT 1 FROM logins WHERE subject=$sub AND session=$sid AND token=$jti AND issued=$iat
            """, ("$sub", grant.Subject), ("$sid", grant.Session), ("$jti", grant.TokenId), ("$iat", issued)) != null &&
            Permitted(grant.Subject, issued) == grant.Participant && DateTimeOffset.UtcNow.ToUnixTimeSeconds() < expires;
    }
}
