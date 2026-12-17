#if HUB_IDENTITY_LAB
using System.Net;
using System.Net.Http.Json;
using Android.Widget;
using Ecosystem.Identity.Client;

namespace HubApp;

public sealed partial class MainActivity
{
    private static readonly Uri StoreFixtureIssuer = new("https://hub-p11-keystore.fixture.invalid/");
    private const string FixtureClient = "synthetic-store-probe";
    private const string FirstRefresh = "fixture-refresh-one-not-a-credential";
    private const string NextRefresh = "fixture-refresh-two-not-a-credential";

    private void AddKeystoreDiagnostic(LinearLayout content)
    {
        var output = new TextView(this) { Text = "Cofre Android: diagnóstico sintético, sem rede e sem conta." };
        content.AddView(output);
        var controls = new List<Button>();
        Add("1. Preparar sessão sintética", "Gravação sintética confirmada", async () =>
        {
            var store = NewStore(FixtureClient);
            using var http = new HttpClient(new FixtureTransport());
            var session = NewSession(http, store);
            var challenge = session.BeginLogin();
            await session.CompleteLoginAsync(challenge,
                new Uri(StoreFixtureIssuer + "callback?code=fixture&state=" + challenge.State), CancellationToken.None);
            Require(session.State == SessionState.SignedIn && store.Load() == FirstRefresh);
            Require(NewStore(FixtureClient + "-isolado").Load() is null);
        });
        Add("2. Reabrir e renovar", "Recuperação e rotação sintéticas confirmadas", async () =>
        {
            var store = NewStore(FixtureClient);
            using var http = new HttpClient(new FixtureTransport());
            Require(store.Load() == FirstRefresh);
            var session = NewSession(http, store);
            Require(session.State == SessionState.SignedIn);
            Require(await session.GetAccessTokenAsync(CancellationToken.None) is not null);
            Require(NewStore(FixtureClient).Load() == NextRefresh);
        });
        Add("3. Encerrar sem rede", "Limpeza local confirmada; revogação remota não confirmada", async () =>
        {
            var store = NewStore(FixtureClient);
            Require(store.Load() == NextRefresh);
            using var http = new HttpClient(new FixtureTransport());
            var session = NewSession(http, store);
            var unconfirmed = false;
            try { await session.SignOutAsync(CancellationToken.None); }
            catch (SessionException e) when (e.Code == "remote_revocation_unconfirmed") { unconfirmed = true; }
            Require(unconfirmed && session.State == SessionState.SignedOut && NewStore(FixtureClient).Load() is null);
        });
        Add("4. Conferir sessão ausente", "Sessão sintética ausente", () =>
        {
            using var http = new HttpClient(new FixtureTransport());
            var store = NewStore(FixtureClient);
            Require(store.Load() is null && NewSession(http, store).State == SessionState.SignedOut);
            return Task.CompletedTask;
        });

        void Add(string label, string success, Func<Task> run)
        {
            var button = new Button(this) { Text = label };
            controls.Add(button);
            content.AddView(button);
            button.Click += async (_, _) =>
            {
                foreach (var item in controls) item.Enabled = false;
                try
                {
                    await Task.Run(run);
                    if (!_destroyed) output.Text = success;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    if (!_destroyed) output.Text = "Falhou: condição do diagnóstico não confirmada";
                }
                finally
                {
                    if (!_destroyed)
                        foreach (var item in controls) item.Enabled = true;
                }
            };
        }

        IRefreshTokenStore NewStore(string client) => new AndroidKeystoreRefreshTokenStore(ApplicationContext!, StoreFixtureIssuer, client);
    }

    private static AccountSession NewSession(HttpClient http, IRefreshTokenStore store) => new(http,
        new IssuerEndpoints(new Uri(StoreFixtureIssuer, "authorize"), new Uri(StoreFixtureIssuer, "token"),
            new Uri(StoreFixtureIssuer, "revoke"), FixtureClient, new Uri(StoreFixtureIssuer, "callback")), store);

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("keystore_fixture_condition_failed");
    }

    // Synthetic HTTPS origin is an ordinary issuer/client binding only. This transport never opens sockets.
    private sealed class FixtureTransport : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (request.RequestUri == new Uri(StoreFixtureIssuer, "revoke"))
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            Require(request.RequestUri == new Uri(StoreFixtureIssuer, "token"));
            var body = await request.Content!.ReadAsStringAsync(ct);
            var refresh = body.Contains("grant_type=refresh_token", StringComparison.Ordinal);
            if (refresh) Require(body.Contains("refresh_token=" + FirstRefresh, StringComparison.Ordinal));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new
            {
                access_token = "fixture-access", token_type = "Bearer", expires_in = 300,
                refresh_token = refresh ? NextRefresh : FirstRefresh
            }) };
        }
    }
}
#endif
