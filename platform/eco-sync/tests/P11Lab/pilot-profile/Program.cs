using HubApp;
var good = PilotIdentityConfiguration.Parse("https://eco.synthetic.ts.net/realms/pilot", "hub-pilot", new string('a', 64));
Check(good.Callback.AbsoluteUri == "https://eco.synthetic.ts.net/hub/account/callback");
Check(good.IsCallback(new Uri(good.Callback + "?code=synthetic&state=synthetic")));
foreach (var wrong in new[] {
    "http://eco.synthetic.ts.net/hub/account/callback", "https://some.synthetic.ts.net/hub/account/callback",
    "https://eco.synthetic.ts.net:8443/hub/account/callback", "https://eco.synthetic.ts.net/hub/account/elsewhere",
    "https://eco.synthetic.ts.net/hub/account/callback#fragment", "https://person@eco.synthetic.ts.net/hub/account/callback" })
    Check(!good.IsCallback(new Uri(wrong)));
foreach (var wrong in new[] { null, "http://eco.synthetic.ts.net/realms/pilot", "https://127.0.0.1/realms/pilot",
    "https://eco.synthetic.ts.net.public.invalid/realms/pilot", "https://eco.synthetic.ts.net/realms/pilot?x=y",
    "https://person@eco.synthetic.ts.net/realms/pilot", "https://eco.synthetic.ts.net/" })
    Refuses(wrong, "hub-pilot", new string('a', 64));
Refuses(good.Issuer.ToString(), "bad,client", new string('a', 64));
Refuses(good.Issuer.ToString(), "hub-pilot", "71000bac4befecde53087225d6c604a9b15c066b3e70a1696aa14565f5d80c7a");
Check(!good.IsSameOrigin(new Uri("https://public.invalid/token")));
Console.WriteLine("PASS pilot issuer/client/signing, callback path and same-origin checks");
await BrowserProbe.Run(good);
static void Check(bool ok) { if (!ok) throw new Exception("pilot configuration oracle"); }
static void Refuses(string? issuer, string client, string fingerprint)
{
    try { PilotIdentityConfiguration.Parse(issuer, client, fingerprint); }
    catch (InvalidOperationException e) when (e.Message == "pilot_configuration_invalid") { return; }
    throw new Exception("expected refusal");
}
