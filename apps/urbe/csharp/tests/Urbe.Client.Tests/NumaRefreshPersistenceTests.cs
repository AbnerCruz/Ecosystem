#if NUMA_IDENTITY_PILOT
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Ecosystem.Identity.Client;
using Urbe.AndroidHost;

namespace Urbe.Client.Tests;

public sealed class NumaRefreshPersistenceTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly Dictionary<string, byte[]> _keys = new();
    private Store Open() => new(_root.FullName, _keys);
    public void Dispose() => _root.Delete(true);

    private Store Seed()
    {
        var store = Open();
        store.Save("r0");
        store.SaveSelection("vault-a");
        return Open();
    }

    [Fact]
    public async Task LostLocalWriteDoesNotRepeatTheExchangeOrLoseTheVault()
    {
        var store = Seed();
        store.Fail = () => { if (store.Attempts == 1) throw new IOException(); };
        var wire = new Issuer();
        using var http = new HttpClient(wire);
        var session = new AccountSession(http, new(new("https://issuer.invalid/auth"),
            new("https://issuer.invalid/token"), new("https://issuer.invalid/revoke"),
            "numa", new("https://issuer.invalid/return")), store);
        Assert.Equal("a1", await session.GetAccessTokenAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, wire.Requests);
        Assert.Equal(2, store.Attempts);
        Assert.Equal("r1", Open().Load());
        Assert.Equal("vault-a", Open().LoadSelection());
        Assert.Single(_keys);
        Assert.Single(_root.GetFiles());
    }

    [Fact]
    public void PermanentWriteFailureStopsAfterOneLocalRetry()
    {
        var store = Seed();
        store.Fail = () => throw new IOException();
        Assert.Throws<SessionException>(() => store.Save("r1"));
        Assert.Equal(2, store.Attempts);
        Assert.Equal("r0", Open().Load());
        Assert.Equal("vault-a", Open().LoadSelection());
    }

    [Theory]
    [InlineData("logout", null, null)]
    [InlineData("replacement", "r2", "vault-a")]
    [InlineData("selection", "r0", "vault-b")]
    [InlineData("committed", "r1", "vault-a")]
    public void OnlyTheOriginalRecordMayBeRetried(string outcome, string? token, string? selection)
    {
        var store = Seed();
        store.Fail = () =>
        {
            // Model the durable state observed after an ambiguous write error.
            if (outcome == "selection") Open().SaveSelection(selection);
            else Open().Save(token);
            throw new IOException();
        };
        if (outcome == "committed") store.Save("r1");
        else Assert.Throws<SessionException>(() => store.Save("r1"));
        Assert.Equal(1, store.Attempts);
        Assert.Equal(token, Open().Load());
        Assert.Equal(selection, Open().LoadSelection());
        if (outcome == "logout") Assert.Empty(_keys);
    }

    [Fact]
    public void LoginSelectionAndNonIoFailuresAreNotRetried()
    {
        var login = Open();
        login.Fail = () => throw new IOException();
        Assert.Throws<SessionException>(() => login.Save("r0"));
        Assert.Equal(1, login.Attempts);
        var store = Seed();
        store.Fail = () => throw new IOException();
        Assert.Throws<SessionException>(() => store.SaveSelection("vault-b"));
        Assert.Throws<SessionException>(() => store.Save("r0"));
        store.Fail = () => throw new CryptographicException();
        Assert.Throws<SessionException>(() => store.Save("r1"));
        Assert.Equal(3, store.Attempts);
        Assert.Equal("r0", Open().Load());
        Assert.Equal("vault-a", Open().LoadSelection());
    }

    private sealed class Issuer : HttpMessageHandler
    {
        internal int Requests;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (++Requests != 1 || request.Method != HttpMethod.Post ||
                !(await request.Content!.ReadAsStringAsync(ct)).Split('&').Contains("refresh_token=r0"))
                throw new InvalidOperationException("Unexpected credential exchange");
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                { access_token = "a1", refresh_token = "r1", token_type = "Bearer", expires_in = 300 }) };
        }
    }

    // A disposable key stands in for Android Keystore. The file I/O is the production implementation.
    private sealed class Store(string root, Dictionary<string, byte[]> keys)
        : NumaRefreshStore(root, "synthetic.numa", new Uri("https://issuer.invalid"), "numa")
    {
        internal Action? Fail;
        internal int Attempts;
        protected override byte[] Encrypt(byte[] clear, bool allowCreate)
        {
            Attempts++;
            Fail?.Invoke();
            if (allowCreate) keys.Add(Alias, RandomNumberGenerator.GetBytes(32));
            using var aes = new AesGcm(keys[Alias], Tag);
            var data = new byte[Nonce + clear.Length + Tag];
            RandomNumberGenerator.Fill(data.AsSpan(0, Nonce));
            aes.Encrypt(data.AsSpan(0, Nonce), clear, data.AsSpan(Nonce, clear.Length), data.AsSpan(^Tag), Binding);
            return data;
        }

        protected override byte[] Decrypt(byte[] data)
        {
            using var aes = new AesGcm(keys[Alias], Tag);
            var clear = new byte[data.Length - Nonce - Tag];
            aes.Decrypt(data.AsSpan(0, Nonce), data.AsSpan(Nonce, clear.Length), data.AsSpan(^Tag), clear, Binding);
            return clear;
        }

        protected override void DeleteKey() => keys.Remove(Alias);
    }
}
#endif
