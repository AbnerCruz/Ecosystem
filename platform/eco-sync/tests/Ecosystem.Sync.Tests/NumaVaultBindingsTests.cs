using System.Security.Cryptography;
using Ecosystem.Sync.Server;
using Microsoft.Data.Sqlite;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

public sealed class NumaVaultBindingsTests : IDisposable
{
    private const string Issuer = "https://issuer.lab.invalid/realms/eco";
    private const string Audience = "sync-lab";
    private const string Client = "numa-lab";
    private static readonly Uri Origin = new("https://sync.lab.invalid/");
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("eco-numa-binding-");

    private string PathFor(string file) => Path.Combine(_directory.FullName, file);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Delete(true);

    [Fact]
    public async Task ExplicitOperatorProvisioningIsDurableAndCannotRetarget()
    {
        var db = PathFor("auth.db");
        var authority = new SqliteAuthorization(db);
        var bindings = new SqliteNumaVaultBindings(authority);
        var output = new StringWriter();
        var error = new StringWriter();

        Assert.True(authority.AssignOwner("ana", "first", "operator"));
        Assert.True(authority.AssignOwner("ana", "second", "operator"));
        authority.Grant("ana", "first", SpaceAccess.Read, "operator");
        Assert.Null(bindings.FindCanonicalVault("ana"));
        Assert.Throws<NumaVaultSchemaException>(() => bindings.Bind("ana", "vault-a", "first", "operator", allowLocalEdits: true));
        Assert.Equal(0, NumaVaultBindingCommand.Run(db, ["migrate"], output, error));
        Assert.Equal(0, NumaVaultBindingCommand.Run(db, ["migrate"], output, error));
        Assert.Equal(VaultBindResult.NoEligibleOwnerGrant, bindings.Bind("ana", "vault-a", "first", "operator", allowLocalEdits: true));

        authority.Grant("ana", "first", SpaceAccess.ReadWrite, "operator");
        authority.Grant("ana", "second", SpaceAccess.ReadWrite, "operator");
        authority.Grant("bea", "first", SpaceAccess.ReadWrite, "operator");
        Assert.Equal(64, NumaVaultBindingCommand.Run(db, ["bind", "ana", "vault-a", "first", "operator"], output, error));
        Assert.Equal(VaultBindResult.LocalEditsNotApproved, bindings.Bind("ana", "vault-a", "first", "operator", allowLocalEdits: false));
        Assert.Equal(0, NumaVaultBindingCommand.Run(db, ["bind", "ana", "vault-a", "first", "operator", "--allow-local-edits"], output, error));
        var reopened = new SqliteNumaVaultBindings(SqliteAuthorization.OpenExisting(db));
        Assert.Equal(VaultBindResult.AlreadyBound, reopened.Bind("ana", "vault-a", "first", "operator-two", allowLocalEdits: true));
        Assert.Equal(VaultBindResult.Conflict, reopened.Bind("ana", "vault-a", "second", "operator", allowLocalEdits: true));
        Assert.Equal(VaultBindResult.Conflict, reopened.Bind("ana", "vault-b", "second", "operator", allowLocalEdits: true));
        Assert.Equal(VaultBindResult.NoEligibleOwnerGrant, reopened.Bind("bea", "vault-a", "first", "operator", allowLocalEdits: true));
        Assert.Equal("vault-a", reopened.FindCanonicalVault("ana"));
        Assert.Equal("first", await reopened.FindSpaceAsync("ana", "vault-a", Ct));
        Assert.Null(await reopened.FindSpaceAsync("bea", "vault-a", Ct));
        Assert.Null(reopened.FindCanonicalVault("bea"));

        authority.Grant("ana", "first", SpaceAccess.Read, "operator");
        authority.Grant("ana", "first", SpaceAccess.ReadWrite, "operator");
        Assert.Null(reopened.FindCanonicalVault("ana"));
        Assert.Equal(VaultBindResult.Conflict, reopened.Bind("ana", "vault-a", "first", "operator", allowLocalEdits: true));
        Assert.Equal(VaultBindResult.Created, reopened.Bind("ana", "vault-new", "first", "operator", allowLocalEdits: true));
        Assert.True(authority.Revoke("ana", "first"));
        authority.Grant("ana", "first", SpaceAccess.ReadWrite, "operator");
        Assert.Null(reopened.FindCanonicalVault("ana"));
        Assert.Equal(VaultBindResult.Conflict, reopened.Bind("ana", "vault-new", "first", "operator", allowLocalEdits: true));
    }

    [Fact]
    public async Task TwoSessionsDiscoverTheSameBindingAndAWithdrawalDuringLookupDoesNotReturnIt()
    {
        var auth = new SqliteAuthorization(PathFor("auth.db"));
        var bindings = new SqliteNumaVaultBindings(auth);
        bindings.Migrate();
        Bind(auth, bindings, "ana", "vault-a", "first");
        using var identity = RSA.Create(2048);
        var key = new RsaSecurityKey(identity) { KeyId = "lab-key" };
        var publicKey = new RsaSecurityKey(identity.ExportParameters(false)) { KeyId = key.KeyId };
        var service = new NumaVaultConfirmationService(Issuer, Audience, Client, Origin, "lab-instance", [publicKey], auth, bindings);
        var firstSession = Token(key, "ana", "phone-a");
        var secondSession = Token(key, "ana", "phone-b");
        var first = await service.ConfirmAsync(firstSession, "vault-a", Ct);
        var second = await service.ConfirmAsync(secondSession, "vault-a", Ct);
        Assert.Equal(new NumaVaultConfirmation(NumaVaultConfirmationStatus.Confirmed,
            new(Issuer, Audience, Client, Origin, "lab-instance", "ana", "vault-a", "first")), first);
        Assert.Equal(first, second);
        Assert.Equal(NumaVaultConfirmationStatus.NotFound,
            (await service.ConfirmAsync(Token(key, "bea", "phone-b"), "vault-a", Ct)).Status);
        Assert.Equal(NumaVaultConfirmationStatus.Unauthenticated,
            (await service.ConfirmAsync(Token(key, "ana", "phone-b", "hub-lab"), "vault-a", Ct)).Status);

        var competing = new WithdrawAfterRead(bindings, () => auth.Revoke("ana", "first"));
        var contested = new NumaVaultConfirmationService(Issuer, Audience, Client, Origin, "lab-instance", [publicKey], auth, competing);
        var denied = await contested.ConfirmAsync(firstSession, "vault-a", Ct);
        Assert.Equal(NumaVaultConfirmationStatus.NotFound, denied.Status);
        Assert.Null(denied.Binding);
        auth.Grant("ana", "first", SpaceAccess.ReadWrite, "operator");
        Assert.Equal(NumaVaultConfirmationStatus.NotFound, (await service.ConfirmAsync(firstSession, "vault-a", Ct)).Status);
        Assert.Equal(VaultBindResult.Created, bindings.Bind("ana", "vault-new", "first", "operator", allowLocalEdits: true));
        Assert.Equal(NumaVaultConfirmationStatus.Confirmed, (await service.ConfirmAsync(secondSession, "vault-new", Ct)).Status);
        auth.RevokeSession("phone-b");
        Assert.Equal(NumaVaultConfirmationStatus.Unauthenticated, (await service.ConfirmAsync(secondSession, "vault-new", Ct)).Status);
        Assert.Equal(NumaVaultConfirmationStatus.Confirmed, (await service.ConfirmAsync(firstSession, "vault-new", Ct)).Status);
        auth.RevokeSubject("ana");
        Assert.Null(bindings.FindCanonicalVault("ana"));
    }

    [Fact]
    public async Task AmbiguousAuthorityDoesNotChooseABindingEvenIfOnlyOneHasAValidGrant()
    {
        var db = PathFor("auth.db");
        var authority = new SqliteAuthorization(db);
        var bindings = new SqliteNumaVaultBindings(authority);
        bindings.Migrate();
        Bind(authority, bindings, "ana", "first-vault", "first");
        Change(db, """
            INSERT INTO numa_vault_bindings(vault, subject, space, issuance, bound_by, active)
            VALUES ('ambiguous-vault', 'ana', 'space-no-grant', 'legacy-issuance', 'operator', 1)
            """);
        Assert.Null(bindings.FindCanonicalVault("ana"));
        Assert.Null(await bindings.FindSpaceAsync("ana", "first-vault", Ct));
    }

    [Fact]
    public void RestoreRetainsOnlyExactLiveIntersectionAndNeverReusesRetiredIds()
    {
        var current = PathFor("current.db");
        var auth = new SqliteAuthorization(current);
        var bindings = new SqliteNumaVaultBindings(auth);
        var sync = PathFor("sync.db");
        using var store = new SyncStore(sync, 8192);
        bindings.Migrate();
        Bind(auth, bindings, "ana", "keep", "a");
        Bind(auth, bindings, "bea", "retire", "b");
        Bind(auth, bindings, "cel", "same-tuple", "c");
        var set = PathFor("set");
        BackupSet.Create(sync, current, set);

        Assert.True(bindings.Revoke("bea", "retire"));
        Assert.Equal("bea", auth.OwnerOf("b"));
        Assert.Equal(SpaceAccess.ReadWrite, auth.For("bea")["b"]);
        Bind(auth, bindings, "dan", "current-only", "d");
        // Represents a distinct issuance of the same tuple in another historical snapshot.
        Change(current, "UPDATE numa_vault_bindings SET issuance = 'another-issuance' WHERE vault = 'same-tuple'");
        var target = PathFor("restored.db");
        BackupSet.Restore(set, PathFor("history-restored.db"), target, current);
        var restoredAuthority = SqliteAuthorization.OpenExisting(target);
        var restored = new SqliteNumaVaultBindings(restoredAuthority);
        Assert.Equal("keep", restored.FindCanonicalVault("ana"));
        Assert.Null(restored.FindCanonicalVault("bea"));
        Assert.Null(restored.FindCanonicalVault("cel"));
        Assert.Null(restored.FindCanonicalVault("dan"));
        Assert.Equal(VaultBindResult.Conflict, restored.Bind("bea", "retire", "b", "operator", allowLocalEdits: true));
        Assert.True(restoredAuthority.AssignOwner("dan", "d", "operator"));
        restoredAuthority.Grant("dan", "d", SpaceAccess.ReadWrite, "operator");
        Assert.Equal(VaultBindResult.Conflict, restored.Bind("dan", "current-only", "d", "operator", allowLocalEdits: true));
    }

    [Fact]
    public void LegacyBackupRestoresZeroBindingsAndUnknownCurrentSchemaRefusesBothDestinations()
    {
        var sync = PathFor("sync.db");
        using var store = new SyncStore(sync, 8192);
        var current = PathFor("current.db");
        var auth = new SqliteAuthorization(current);
        var legacy = PathFor("legacy");
        Assert.True(auth.AssignOwner("ana", "a", "operator"));
        auth.Grant("ana", "a", SpaceAccess.ReadWrite, "operator");
        BackupSet.Create(sync, current, legacy);
        var bindings = new SqliteNumaVaultBindings(auth);
        bindings.Migrate();
        Assert.Equal(VaultBindResult.Created, bindings.Bind("ana", "active", "a", "operator", allowLocalEdits: true));
        var modern = PathFor("modern");
        BackupSet.Create(sync, current, modern);

        var legacyTarget = PathFor("legacy-auth.db");
        BackupSet.Restore(legacy, PathFor("legacy-history.db"), legacyTarget, current);
        var restored = new SqliteNumaVaultBindings(SqliteAuthorization.OpenExisting(legacyTarget));
        Assert.Null(restored.FindCanonicalVault("ana"));
        Assert.Equal(VaultBindResult.Conflict, restored.Bind("ana", "active", "a", "operator", allowLocalEdits: true));

        var withoutCurrent = PathFor("missing-current-auth.db");
        BackupSet.Restore(modern, PathFor("missing-current-history.db"), withoutCurrent);
        Assert.Null(new SqliteNumaVaultBindings(SqliteAuthorization.OpenExisting(withoutCurrent)).FindCanonicalVault("ana"));

        Change(current, "PRAGMA user_version=2");
        var refusedAuth = PathFor("refused-auth.db");
        var refusedHistory = PathFor("refused-history.db");
        Assert.Throws<BackupException>(() => BackupSet.Restore(modern, refusedHistory, refusedAuth, current));
        Assert.False(File.Exists(refusedAuth));
        Assert.False(File.Exists(refusedHistory));
        Assert.Empty(BackupSet.Verify(modern));
    }

    private static void Bind(SqliteAuthorization auth, SqliteNumaVaultBindings bindings, string subject, string vault, string space)
    {
        Assert.True(auth.AssignOwner(subject, space, "operator"));
        auth.Grant(subject, space, SpaceAccess.ReadWrite, "operator");
        Assert.Equal(VaultBindResult.Created, bindings.Bind(subject, vault, space, "operator", allowLocalEdits: true));
    }

    private static string Token(RsaSecurityKey key, string subject, string session, string client = Client)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Audience, TokenType = "at+jwt",
            Claims = new Dictionary<string, object> { ["sub"] = subject, ["sid"] = session, ["jti"] = Guid.NewGuid().ToString("N"), ["client_id"] = client },
            IssuedAt = now.AddSeconds(-1), NotBefore = now.AddSeconds(-1), Expires = now.AddMinutes(2),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256)
        });
    }

    private static void Change(string path, string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private sealed class WithdrawAfterRead(INumaVaultBindings inner, Action withdraw) : INumaVaultBindings
    {
        public async ValueTask<string?> FindSpaceAsync(string subject, string vault, CancellationToken cancellationToken)
        {
            var result = await inner.FindSpaceAsync(subject, vault, cancellationToken);
            withdraw();
            return result;
        }
    }
}
