namespace Ecosystem.Sync.Server;

/// <summary>
/// Startup checks that keep the development mode from being mistaken for an operational one: refused, not just warned about.
/// </summary>
public static class StartupGuard
{
    /// <summary>Configuration names that belong to the operational identity route, which cannot be mixed with the development resolver.</summary>
    public static readonly string[] OperationalKeys = ["ECO_SYNC_OIDC_ISSUER", "ECO_SYNC_OIDC_AUDIENCE", "ECO_SYNC_OIDC_JWKS_FILE"];

    /// <summary>Null when the static-token development mode may start; otherwise why it may not.</summary>
    public static string? DevModeProblem(string urls, Func<string, string?> env)
    {
        var present = OperationalKeys.Where(k => !string.IsNullOrWhiteSpace(env(k))).ToList();
        if (present.Count > 0)
            return $"configuração operacional ({string.Join(", ", present)}) junto com tokens estáticos de desenvolvimento; os dois modos não se misturam.";
        var addresses = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (addresses.Length == 0) return "endereço ausente";
        foreach (var raw in addresses)
        {
            if (!Uri.TryCreate(raw, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
                return $"endereço inválido: {raw}";
            if (!(u.IsLoopback && u.Host is "127.0.0.1" or "[::1]" or "localhost"))
                return $"modo de desenvolvimento só escuta em loopback (127.0.0.1, [::1] ou localhost), não em {u.Host}.";
        }
        return null;
    }
}
