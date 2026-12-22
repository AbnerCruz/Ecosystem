using Ecosystem.Identity.Client;
using System.Web;
using Urbe.Client;

internal static class BrowserChecks
{
    public static async Task Run()
    {
        var origin = new Uri("https://identity.invalid");
        var profile = new IssuerEndpoints(new(origin, "auth"), new(origin, "token"),
            new(origin, "revoke"), "numa-test", new("https://numa.invalid/return"));
        var store = new MemoryRefreshTokenStore();
        var handler = new Local();
        using var http = new HttpClient(handler);
        var scenario = "path";
        var late = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        Uri? delayed = null;
        Task<Uri> Browser(Uri url, CancellationToken token)
        {
            var query = HttpUtility.ParseQueryString(url.Query);
            if (query["client_id"] != profile.ClientId || query["redirect_uri"] != profile.RedirectUri.AbsoluteUri ||
                query["scope"] != "openid" || query["prompt"] != null ||
                query["code_challenge_method"] != "S256" || string.IsNullOrEmpty(query["code_challenge"]) ||
                string.IsNullOrEmpty(query["state"]) || query["code_verifier"] != null)
                throw new Exception("Invalid browser request");
            var target = scenario switch
            {
                "path" => "https://numa.invalid/return/other",
                "origin" => "https://other.invalid/return",
                _ => profile.RedirectUri.AbsoluteUri
            };
            var state = scenario == "state" ? "unexpected" : query["state"];
            var result = new Uri($"{target}?code=synthetic&state={state}");
            if (scenario == "cancel") return Task.FromCanceled<Uri>(new CancellationToken(true));
            if (scenario != "late") return Task.FromResult(result);
            delayed = result;
            return late.Task;
        }

        using var owner = NumaAccount.ForBrowser(http, profile, store, Browser);
        foreach (var test in new[] { "path", "origin", "state", "cancel" })
        {
            scenario = test;
            try { await owner.SignInAsync(default); throw new Exception("Unexpected login"); }
            catch (SessionException ex) when (test != "cancel" &&
                ex.Code == (test == "state" ? "state_mismatch" : "unexpected_redirect")) { }
            catch (OperationCanceledException) when (test == "cancel") { }
            if (handler.Calls != 0 || store.Load() != null) throw new Exception("Unexpected exchange");
        }
        scenario = "late";
        using (var closing = NumaAccount.ForBrowser(http, profile, store, Browser))
        {
            var opening = closing.SignInAsync(default);
            await closing.SignOutAsync(default);
            late.SetResult(delayed!);
            try { await opening; throw new Exception("Late login"); }
            catch (OperationCanceledException) { }
            if (handler.Calls != 0 || store.Load() != null) throw new Exception("Late exchange");
        }
        scenario = "success";
        await owner.SignInAsync(default);
        if (!await owner.ResumeAsync(default) || handler.Calls != 1 || store.Load() != "rotated")
            throw new Exception("Browser login failed");
        await owner.SignOutAsync(default);
        if (store.Load() != null) throw new Exception("Logout failed");
        Console.WriteLine("PASS browser: path, origin, state, cancel, late return, approval, logout");
    }
}
