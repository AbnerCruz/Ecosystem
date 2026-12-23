using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Server;

internal static class NumaSyncCommand
{
    public const string Usage = """
        numa-vault <private-root> <issuer> <audience> <binding-command...>
        numa-lab|numa-service|numa-check <private-root> <issuer> <audience> <client> <service-origin> <instance> <history-generation> <public-jwks-file> <lab-loopback-url|service-unix-socket>
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            NumaSyncHost.RefuseAmbientConfiguration(Environment.GetEnvironmentVariable);
            switch (args)
            {
                case ["numa-vault", var root, var issuer, var audience, .. var command]:
                    return NumaVaultOperatorCommand.Run(root, issuer, audience, command, output, error);
                case [var mode and ("numa-lab" or "numa-check" or "numa-service"), var root, var issuer, var audience, var client, var origin, var instance,
                    var generation, var keys, var url]:
                    var options = new NumaSyncHost.Options(issuer, audience, client, new Uri(origin, UriKind.Absolute), instance, generation, url);
                    var publicKeys = ReadPublicRsaKeys(keys);
                    if (mode == "numa-check")
                    {
                        NumaSyncHost.Check(root, options, publicKeys);
                        output.WriteLine("perfil Numa e bases locais conferidos sem ativação");
                        return 0;
                    }
                    await using (var app = mode == "numa-service"
                        ? NumaSyncHost.CreateService(root, options, publicKeys)
                        : NumaSyncHost.CreateLaboratory(root, options, publicKeys))
                        await app.RunAsync();
                    return 0;
                default:
                    error.WriteLine(Usage);
                    return 64;
            }
        }
        catch (BackupException e)
        {
            error.WriteLine(e.Message);
            return 2;
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or SqliteException or IOException or UnauthorizedAccessException or ArgumentException or
            FormatException or JsonException or InvalidOperationException or KeyNotFoundException or CryptographicException)
        {
            error.WriteLine("composição Numa recusada: confira a autoridade local, configuração explícita e chaves públicas");
            return 2;
        }
    }

    // Only the explicit public RS256 key snapshot is used. No discovery, network fetch, or private material.
    private static RsaSecurityKey[] ReadPublicRsaKeys(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is < 2 or > 65536) throw new JsonException("Invalid public key snapshot length.");
        using var json = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var keys = json.RootElement.GetProperty("keys");
        if (keys.ValueKind != JsonValueKind.Array || keys.GetArrayLength() is < 1 or > 16)
            throw new JsonException("Expected one to sixteen curated public keys.");
        return keys.EnumerateArray().Select(key =>
        {
            if (key.EnumerateObject().Any(property => property.Name is not ("kty" or "kid" or "n" or "e" or "alg" or "use")) ||
                key.GetProperty("kty").GetString() != "RSA" ||
                (key.TryGetProperty("alg", out var algorithm) && algorithm.GetString() != "RS256") ||
                (key.TryGetProperty("use", out var use) && use.GetString() != "sig"))
                throw new JsonException("Expected only a curated public RSA signing key.");
            return new RsaSecurityKey(new RSAParameters
            {
                Modulus = Base64UrlEncoder.DecodeBytes(key.GetProperty("n").GetString()),
                Exponent = Base64UrlEncoder.DecodeBytes(key.GetProperty("e").GetString())
            }) { KeyId = key.GetProperty("kid").GetString() };
        }).ToArray();
    }
}
