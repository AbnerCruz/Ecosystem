using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EcoIdentityLab;

public static class B64
{
    public static string Enc(ReadOnlySpan<byte> b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static byte[] Dec(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }
}

/// <summary>Signing key (ES256 / P-256). Private part never leaves the issuer; Jwk() is what the JWKS publishes.</summary>
public sealed class SigningKey
{
    public string Kid { get; }
    public ECDsa Key { get; }
    public SigningKey() { Key = ECDsa.Create(ECCurve.NamedCurves.nistP256); Kid = B64.Enc(RandomNumberGenerator.GetBytes(8)); }
    public JsonObject Jwk()
    {
        var p = Key.ExportParameters(false);
        return new JsonObject { ["kty"] = "EC", ["crv"] = "P-256", ["alg"] = "ES256", ["use"] = "sig", ["kid"] = Kid,
            ["x"] = B64.Enc(p.Q.X!), ["y"] = B64.Enc(p.Q.Y!) };
    }
}

public static class Jwt
{
    public static string Sign(SigningKey k, JsonObject claims)
    {
        var header = new JsonObject { ["alg"] = "ES256", ["typ"] = "at+jwt", ["kid"] = k.Kid };
        var signingInput = B64.Enc(Encoding.UTF8.GetBytes(header.ToJsonString())) + "." + B64.Enc(Encoding.UTF8.GetBytes(claims.ToJsonString()));
        var sig = k.Key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256); // IEEE P1363, as JWS requires
        return signingInput + "." + B64.Enc(sig);
    }

    /// <summary>Builds a verifier from a JWKS document (what a resource server would fetch from the issuer).</summary>
    public static Dictionary<string, ECDsa> LoadJwks(JsonObject jwks)
    {
        var d = new Dictionary<string, ECDsa>(StringComparer.Ordinal);
        foreach (var n in jwks["keys"]!.AsArray())
        {
            if (n!["kty"]?.GetValue<string>() != "EC" || n["crv"]?.GetValue<string>() != "P-256") continue; // unknown key types ignored
            var e = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = B64.Dec(n["x"]!.GetValue<string>()), Y = B64.Dec(n["y"]!.GetValue<string>()) }
            });
            d[n["kid"]!.GetValue<string>()] = e;
        }
        return d;
    }
}
