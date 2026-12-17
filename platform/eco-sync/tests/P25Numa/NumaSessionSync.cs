using System.Text.Json;
using Ecosystem.Identity.Client;
using Urbe.Core.Sync;

namespace Urbe.Client;

// Lab composition only. The host supplies trusted service configuration and a
// validator pinned to that issuer, client and Sync audience. Never parse an
// unsigned subject or use the vault's stored manual token as a fallback.
internal sealed class NumaSessionSync(Uri issuer, Uri? service, string space, string expectedSubject,
    Func<string, CancellationToken, ValueTask<string?>> validatedSubject)
{
    public async Task<TypedSyncSummary> SyncAsync(SyncedTypedDataStore store, AccountSession? session,
        CancellationToken ct)
    {
        TypedSyncSummary Local() => new(0, 0, 0, 0, store.PendingCount, true,
            "Sincronização indisponível. Alterações preservadas neste dispositivo.");
        if (service is not { IsAbsoluteUri: true, IsLoopback: true } || service.Scheme != "http" ||
            service.UserInfo.Length != 0 || service.PathAndQuery != "/" || service.Fragment.Length != 0 ||
            string.IsNullOrWhiteSpace(space) || session?.State != SessionState.SignedIn) return Local();

        try
        {
            var token = await session.GetAccessTokenAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(token)) return Local();
            var subject = await validatedSubject(token, ct).ConfigureAwait(false);
            // Require the account selected for this device before first binding too.
            if (string.IsNullOrWhiteSpace(subject) || subject != expectedSubject) return Local();

            // Existing journal hashes its binding. A different account, service or
            // space must not inherit an outbox, even when both accounts can write.
            var binding = JsonSerializer.Serialize(new[] { issuer.AbsoluteUri, subject, service.AbsoluteUri, space });
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
                { BaseAddress = service, Timeout = TimeSpan.FromSeconds(10) };
            return await Task.Run(() =>
            {
                string Current()
                {
                    ct.ThrowIfCancellationRequested();
                    if (session.State != SessionState.SignedIn ||
                        session.GetAccessTokenAsync(ct).GetAwaiter().GetResult() != token)
                        throw new IOException("Sessão alterada. Sincronize novamente.");
                    return token;
                }
                var result = store.Sync(new HttpSyncAuthority(http, space, Current), binding);
                return result.OtherSpace ? result with { Interrupted = true } : result;
            }, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is SessionException or HttpRequestException or IOException or
            TimeoutException or OperationCanceledException or JsonException)
        {
            ct.ThrowIfCancellationRequested();
            return Local();
        }
    }
}
