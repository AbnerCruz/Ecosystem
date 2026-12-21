using System.Text.RegularExpressions;

namespace Lunet.Core;

/// <summary>
/// Domain rules for game and publisher identity (LUN-R21): GameId, PackageId, DeveloperId,
/// and PackageId immutability after the game is marked as published.
/// </summary>
public static partial class GameIdentity
{
    public const int MaxDeveloperIdLength = 64;

    /// <summary>True when the manifest records a prior publication that locks PackageId.</summary>
    public static bool IsPublished(ProjectManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return !string.IsNullOrWhiteSpace(manifest.PublishedPackageId);
    }

    /// <summary>GameId must be a non-empty GUID (format D preferred).</summary>
    public static void ValidateGameId(string? gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId) || !Guid.TryParse(gameId, out var id) || id == Guid.Empty)
            throw new ProjectException("GameId inválido: use um GUID não vazio.");
    }

    /// <summary>PackageId must be a valid Android application id (segments with letters/digits/underscore).</summary>
    public static void ValidatePackageId(string? packageId)
    {
        var value = packageId?.Trim() ?? "";
        if (!OfflineGameApkBuilder.ValidPackage(value))
            throw new ProjectException("PackageId inválido: use o formato com.exemplo.meujogo (letras, números, underscore e pontos).");
    }

    /// <summary>DeveloperId is optional; when present it must be a short stable publisher token.</summary>
    public static void ValidateDeveloperId(string? developerId)
    {
        if (string.IsNullOrWhiteSpace(developerId)) return;
        var value = developerId.Trim();
        if (value.Length > MaxDeveloperIdLength)
            throw new ProjectException($"DeveloperId inválido: no máximo {MaxDeveloperIdLength} caracteres.");
        if (!DeveloperIdPattern().IsMatch(value))
            throw new ProjectException("DeveloperId inválido: use letras, números, ponto, hífen ou underscore (sem espaços).");
    }

    /// <summary>
    /// Ensures <paramref name="newPackageId"/> may replace the current PackageId.
    /// Allowed before publication, or when the value is unchanged after publication.
    /// </summary>
    public static void EnsureCanChangePackageId(ProjectManifest manifest, string newPackageId)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var package = (newPackageId ?? "").Trim();
        ValidatePackageId(package);
        if (!IsPublished(manifest)) return;
        if (string.Equals(manifest.PackageId, package, StringComparison.OrdinalIgnoreCase)) return;
        var locked = manifest.PublishedPackageId!.Trim();
        var when = manifest.PublishedAtUtc is { } at
            ? $" em {at.ToUniversalTime():yyyy-MM-dd HH:mm} UTC"
            : "";
        throw new ProjectException(
            $"O PackageId não pode mudar depois da publicação. Este jogo foi publicado como \"{locked}\"{when}. " +
            "Mantenha o mesmo identificador Android ou separe a identidade para um jogo novo.");
    }

    /// <summary>Applies a PackageId change after <see cref="EnsureCanChangePackageId"/>.</summary>
    public static void ChangePackageId(ProjectManifest manifest, string newPackageId)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var package = (newPackageId ?? "").Trim();
        EnsureCanChangePackageId(manifest, package);
        manifest.PackageId = package;
    }

    /// <summary>Removes the publication lock so a copy/fork can receive a new PackageId freely.</summary>
    public static void ClearPublication(ProjectManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        manifest.PublishedPackageId = null;
        manifest.PublishedAtUtc = null;
    }

    /// <summary>
    /// Marks the current PackageId as published, locking it against later changes.
    /// Idempotent when the same PackageId is already recorded.
    /// </summary>
    public static void RecordPublication(ProjectManifest manifest, DateTime? publishedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ValidateGameId(manifest.GameId);
        ValidatePackageId(manifest.PackageId);
        ValidateDeveloperId(manifest.DeveloperId);

        var package = manifest.PackageId.Trim();
        if (IsPublished(manifest) &&
            !string.Equals(manifest.PublishedPackageId, package, StringComparison.OrdinalIgnoreCase))
        {
            throw new ProjectException(
                $"Este jogo já foi publicado como \"{manifest.PublishedPackageId}\" e não pode ser republicado com outro PackageId.");
        }

        manifest.PackageId = package;
        manifest.PublishedPackageId = package;
        manifest.PublishedAtUtc ??= (publishedAtUtc ?? DateTime.UtcNow).ToUniversalTime();
    }

    [GeneratedRegex(@"^[A-Za-z0-9]([A-Za-z0-9._-]*[A-Za-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex DeveloperIdPattern();
}
