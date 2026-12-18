using System.Security.Cryptography;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

public sealed class NumaVaultConfirmationTests
{
    private const string Issuer = "https://id.lab.invalid/realms/eco", Audience = "eco-sync", Client = "numa-android";
    private sealed class ExistingBindings : INumaVaultBindings
    {
        public Action? OnRead { get; set; }
        public ValueTask<string?> FindSpaceAsync(string subject, string vaultId, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            OnRead?.Invoke();
            return ValueTask.FromResult<string?>(subject == "conta-a" && vaultId == "cofre-a" ? "space-a" : null);
        }
    }

    [Fact]
    public async Task ConfirmationUsesExistingAccountBindingAndLiveWriteGrant()
    {
        var dir = Path.Combine(Path.GetTempPath(), "eco-p25-" + Guid.NewGuid().ToString("N"));
        var db = Path.Combine(dir, "authorization.db");
        var ct = TestContext.Current.CancellationToken;
        using var rsa = RSA.Create(2048);
        var signing = new RsaSecurityKey(rsa) { KeyId = "test-key" };
        var verify = new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = "test-key" };
        try
        {
            var authority = new SqliteAuthorization(db);
            authority.Grant("conta-a", "space-a", SpaceAccess.ReadWrite, "operator");
            authority.Grant("conta-b", "space-a", SpaceAccess.ReadWrite, "operator");
            var bindings = new ExistingBindings();
            var service = new NumaVaultConfirmationService(Issuer, Audience, Client, new Uri("https://sync.lab.invalid"),
                "instance-a", [verify], SqliteAuthorization.OpenExisting(db), bindings);

            string Token(string subject, string client = Client, string audience = Audience)
            {
                var now = DateTime.UtcNow;
                return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
                {
                    Issuer = Issuer, Audience = audience, TokenType = "at+jwt",
                    IssuedAt = now.AddSeconds(-1), Expires = now.AddMinutes(5),
                    Claims = new Dictionary<string, object>
                    {
                        ["sub"] = subject, ["client_id"] = client, ["sid"] = "session-" + subject, ["jti"] = "test-" + subject
                    },
                    SigningCredentials = new SigningCredentials(signing, SecurityAlgorithms.RsaSha256)
                });
            }

            var own = Token("conta-a");
            var confirmed = await service.ConfirmAsync(own, "cofre-a", ct);
            Assert.Equal(NumaVaultConfirmationStatus.Confirmed, confirmed.Status);
            Assert.Equal("space-a", Assert.IsType<NumaVaultBinding>(confirmed.Binding).Space);
            Assert.Null((await service.ConfirmAsync(Token("conta-b"), "cofre-a", ct)).Binding);
            Assert.Null((await service.ConfirmAsync(own, "cofre-b", ct)).Binding);
            Assert.Equal(NumaVaultConfirmationStatus.Unauthenticated,
                (await service.ConfirmAsync(Token("conta-a", client: "hub"), "cofre-a", ct)).Status);
            Assert.Equal(NumaVaultConfirmationStatus.Unauthenticated,
                (await service.ConfirmAsync(Token("conta-a", audience: "eco-messages"), "cofre-a", ct)).Status);

            bindings.OnRead = () => authority.Grant("conta-a", "space-a", SpaceAccess.Read, "operator");
            var reduced = await service.ConfirmAsync(own, "cofre-a", ct);
            Assert.Equal(NumaVaultConfirmationStatus.ReadOnly, reduced.Status);
            Assert.Null(reduced.Binding);
            bindings.OnRead = null;
            Assert.True(authority.Revoke("conta-a", "space-a"));
            Assert.Equal(NumaVaultConfirmationStatus.NotFound, (await service.ConfirmAsync(own, "cofre-a", ct)).Status);

            authority.Grant("conta-a", "space-a", SpaceAccess.ReadWrite, "operator");
            bindings.OnRead = () => authority.RevokeSession("session-conta-a");
            var revoked = await service.ConfirmAsync(own, "cofre-a", ct);
            Assert.Equal(NumaVaultConfirmationStatus.Unauthenticated, revoked.Status);
            Assert.Null(revoked.Binding);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
