#if HUB_IDENTITY_PILOT
namespace HubApp;

// Pure checks shared by the handset binding and the synthetic contract probe.
internal sealed record PilotIdentityConfiguration(Uri Issuer, string ClientId, Uri Callback, string CertificateSha256)
{
    public static PilotIdentityConfiguration Parse(string? issuerValue, string? clientId, string? fingerprint)
    {
        if (!Uri.TryCreate(issuerValue, UriKind.Absolute, out var issuer) || issuer.Scheme != Uri.UriSchemeHttps ||
            !issuer.IsDefaultPort || issuer.HostNameType != UriHostNameType.Dns || issuer.IsLoopback ||
            (!issuer.IdnHost.EndsWith(".ts.net", StringComparison.Ordinal) &&
             !string.Equals(issuerValue, "https://conta.abicruz.com.br/realms/eco", StringComparison.Ordinal)) ||
            issuer.UserInfo.Length != 0 || issuer.Query.Length != 0 || issuer.Fragment.Length != 0 ||
            issuer.AbsolutePath is "/" || issuer.AbsolutePath.EndsWith('/') ||
            string.IsNullOrEmpty(clientId) || clientId.Length > 128 ||
            clientId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) ||
            fingerprint is not { Length: 64 } || fingerprint.Any(c => !char.IsAsciiHexDigit(c)) ||
            fingerprint.Equals("71000bac4befecde53087225d6c604a9b15c066b3e70a1696aa14565f5d80c7a", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("pilot_configuration_invalid");
        return new(issuer, clientId, new Uri($"https://{issuer.IdnHost}/hub/account/callback"), fingerprint.ToUpperInvariant());
    }

    public bool IsSameOrigin(Uri target) => target.IsAbsoluteUri && target.Scheme == Uri.UriSchemeHttps &&
        target.IsDefaultPort && target.UserInfo.Length == 0 && target.Fragment.Length == 0 &&
        string.Equals(target.IdnHost, Issuer.IdnHost, StringComparison.Ordinal);

    public bool IsCallback(Uri target) => IsSameOrigin(target) &&
        string.Equals(target.AbsolutePath, Callback.AbsolutePath, StringComparison.Ordinal);
}
#endif
