using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Institution.Core.Storage;

namespace Institution.Core.Application;

public sealed partial class Platform
{
    public bool HasOwner => Db.Read(c => Db.Scalar(c, null, "SELECT 1 FROM principals WHERE is_owner=1") != null);
    public string InstallCodePath => Path.Combine(Options.DataDir, "install-code.txt");

    /// <summary>On first start: creates the instance id and a single-use install code in a 0600 file (never a default credential).</summary>
    public string? PrepareInstall()
    {
        Db.Write((c, tx) =>
        {
            if (Db.Scalar(c, tx, "SELECT value FROM settings WHERE key='instance.id'") == null) SetSetting(c, tx, "instance.id", Ids.New("ins"));
            return 0;
        });
        if (HasOwner) { if (File.Exists(InstallCodePath)) File.Delete(InstallCodePath); return null; }
        var existing = Setting("install.code_hash");
        if (existing != null && File.Exists(InstallCodePath)) return InstallCodePath;
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        code = string.Join("-", Enumerable.Range(0, 6).Select(i => code.Substring(i * 4, 4)));
        File.WriteAllText(InstallCodePath, code + "\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(InstallCodePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Db.Write((c, tx) => { SetSetting(c, tx, "install.code_hash", Ids.Sha256(code)); return 0; });
        return InstallCodePath;
    }

    /// <summary>Consumes the install code once and creates the owner (a control identity, not an agent) and its first token.</summary>
    public JsonObject Bootstrap(string installCode, string ownerName, string deviceLabel)
    {
        var result = Db.Write((c, tx) =>
        {
            if (Db.Scalar(c, tx, "SELECT 1 FROM principals WHERE is_owner=1") != null) throw new DomainException("already_installed", "This instance already has an owner", 409);
            var hash = Db.Scalar(c, tx, "SELECT value FROM settings WHERE key='install.code_hash'") as string;
            if (hash == null || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hash), Convert.FromHexString(Ids.Sha256(installCode.Trim().ToLowerInvariant()))))
                throw new DomainException("invalid_install_code", "Invalid install code", 401);
            var id = Ids.New("own");
            var now = Ids.Ts(Clock.Now);
            Db.Exec(c, tx, "INSERT INTO principals(id,kind,name,is_owner,created_at,updated_at) VALUES($i,'human',$n,1,$t,$t)", ("$i", id), ("$n", ownerName), ("$t", now));
            Db.Exec(c, tx, "DELETE FROM settings WHERE key='install.code_hash'");
            var token = IssueToken(c, tx, id, deviceLabel, now);
            Journal.Event(c, tx, Clock, "instance.bootstrapped", new Actor(id, true, "human"), id, null, new JsonObject { ["owner"] = ownerName });
            Journal.Audit(c, tx, Clock, new Actor(id, true, "human"), "instance.bootstrap", null, new JsonObject { ["owner"] = ownerName }, "ok");
            return new JsonObject { ["owner_id"] = id, ["token"] = token, ["instance_id"] = Db.Scalar(c, tx, "SELECT value FROM settings WHERE key='instance.id'") as string };
        });
        if (File.Exists(InstallCodePath)) File.Delete(InstallCodePath);
        return result;
    }

    /// <summary>Resolves a bearer token to an actor; null if unknown, revoked, expired or principal inactive.</summary>
    public Actor? Authenticate(string? bearer)
    {
        if (string.IsNullOrEmpty(bearer)) return null;
        var hash = Ids.Sha256(bearer);
        var now = Ids.Ts(Clock.Now);
        var row = Db.Read(c => Db.Row(c, null, "SELECT t.id, t.principal_id, t.expires_at, t.revoked_at, t.last_used_at, p.kind, p.is_owner, p.state FROM tokens t JOIN principals p ON p.id=t.principal_id WHERE t.hash=$h", ("$h", hash)));
        if (row == null || row["revoked_at"] != null || (row["expires_at"] is string e && string.CompareOrdinal(e, now) <= 0) || (string)row["state"]! != "active") return null;
        if (row["last_used_at"] is not string lu || string.CompareOrdinal(lu, Ids.Ts(Clock.Now.AddMinutes(-5))) < 0)
            Db.Write((c, tx) => Db.Exec(c, tx, "UPDATE tokens SET last_used_at=$n WHERE id=$i", ("$n", now), ("$i", row["id"])));
        return new Actor((string)row["principal_id"]!, (long)row["is_owner"]! == 1, (string)row["kind"]!, null, Ids.New("cor"));
    }
}
