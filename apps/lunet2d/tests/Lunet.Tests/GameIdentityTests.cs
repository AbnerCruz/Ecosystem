using Avalonia.Controls;
using Lunet.Client;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>LUN-R21: game/publisher identity and PackageId immutability after publication.</summary>
public sealed class GameIdentityTests
{
    [Fact]
    public void ProjectManifest_WithoutDeveloperIdOrPublicationMark_ParsesCompatibly()
    {
        var manifest = ProjectManifest.Parse("""{"name":"Legado","gameId":"11111111-1111-1111-1111-111111111111","packageId":"com.exemplo.legado"}""");
        Assert.Equal("Legado", manifest.Name);
        Assert.Equal("11111111-1111-1111-1111-111111111111", manifest.GameId);
        Assert.Equal("com.exemplo.legado", manifest.PackageId);
        Assert.Null(manifest.DeveloperId);
        Assert.Null(manifest.PublishedPackageId);
        Assert.Null(manifest.PublishedAtUtc);
        Assert.False(GameIdentity.IsPublished(manifest));

        var roundTrip = ProjectManifest.Parse(manifest.ToJson());
        Assert.Null(roundTrip.DeveloperId);
        Assert.Null(roundTrip.PublishedPackageId);
        Assert.Null(roundTrip.PublishedAtUtc);
        Assert.DoesNotContain("developerId", manifest.ToJson(), StringComparison.Ordinal);
        Assert.DoesNotContain("publishedPackageId", manifest.ToJson(), StringComparison.Ordinal);
        Assert.DoesNotContain("publishedAtUtc", manifest.ToJson(), StringComparison.Ordinal);
    }

    [Fact]
    public void ProjectManifest_WithDeveloperIdAndPublicationMark_RoundTrips()
    {
        var publishedAt = new DateTime(2026, 12, 21, 15, 30, 0, DateTimeKind.Utc);
        var manifest = ProjectManifest.Parse(
            """{"name":"Loja","gameId":"22222222-2222-2222-2222-222222222222","packageId":"com.exemplo.loja","developerId":"pub.exemplo","publishedPackageId":"com.exemplo.loja","publishedAtUtc":"2026-12-21T15:30:00Z"}""");
        Assert.Equal("pub.exemplo", manifest.DeveloperId);
        Assert.Equal("com.exemplo.loja", manifest.PublishedPackageId);
        Assert.Equal(publishedAt, manifest.PublishedAtUtc!.Value.ToUniversalTime());
        Assert.True(GameIdentity.IsPublished(manifest));

        var again = ProjectManifest.Parse(manifest.ToJson());
        Assert.Equal(manifest.DeveloperId, again.DeveloperId);
        Assert.Equal(manifest.PublishedPackageId, again.PublishedPackageId);
        Assert.Equal(publishedAt, again.PublishedAtUtc!.Value.ToUniversalTime());
    }

    [Fact]
    public void ChangePackageId_AllowedBeforePublication()
    {
        var manifest = new ProjectManifest
        {
            Name = "Draft",
            GameId = Guid.NewGuid().ToString("D"),
            PackageId = "com.exemplo.rascunho",
        };
        GameIdentity.ChangePackageId(manifest, "com.exemplo.novo");
        Assert.Equal("com.exemplo.novo", manifest.PackageId);
        Assert.False(GameIdentity.IsPublished(manifest));
    }

    [Fact]
    public void ChangePackageId_BlockedAfterPublication_WhenDifferent()
    {
        var manifest = new ProjectManifest
        {
            Name = "Published",
            GameId = Guid.NewGuid().ToString("D"),
            PackageId = "com.exemplo.fixo",
            DeveloperId = "dev.exemplo",
        };
        GameIdentity.RecordPublication(manifest, new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc));
        Assert.True(GameIdentity.IsPublished(manifest));
        Assert.Equal("com.exemplo.fixo", manifest.PublishedPackageId);

        var ex = Assert.Throws<ProjectException>(() => GameIdentity.ChangePackageId(manifest, "com.exemplo.outro"));
        Assert.Contains("não pode mudar depois da publicação", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("com.exemplo.fixo", ex.Message, StringComparison.Ordinal);
        Assert.Equal("com.exemplo.fixo", manifest.PackageId);
    }

    [Fact]
    public void ChangePackageId_SameValueAfterPublication_IsAllowed()
    {
        var manifest = new ProjectManifest
        {
            Name = "Published",
            GameId = Guid.NewGuid().ToString("D"),
            PackageId = "com.exemplo.fixo",
        };
        GameIdentity.RecordPublication(manifest);
        GameIdentity.ChangePackageId(manifest, "com.exemplo.fixo");
        Assert.Equal("com.exemplo.fixo", manifest.PackageId);
    }

    [Fact]
    public void RecordPublication_LocksCurrentPackageId_IdempotentForSamePackage()
    {
        var gameId = Guid.NewGuid().ToString("D");
        var manifest = new ProjectManifest
        {
            Name = "Ship",
            GameId = gameId,
            PackageId = "com.exemplo.ship",
            DeveloperId = "studio-a",
        };
        var at = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        GameIdentity.RecordPublication(manifest, at);
        Assert.Equal("com.exemplo.ship", manifest.PublishedPackageId);
        Assert.Equal(at, manifest.PublishedAtUtc);
        GameIdentity.RecordPublication(manifest, DateTime.UtcNow);
        Assert.Equal(at, manifest.PublishedAtUtc);
        Assert.Equal("com.exemplo.ship", manifest.PublishedPackageId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void ValidateGameId_RejectsInvalid(string? gameId)
    {
        var ex = Assert.Throws<ProjectException>(() => GameIdentity.ValidateGameId(gameId));
        Assert.Contains("GameId", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateGameId_AcceptsGuid()
    {
        GameIdentity.ValidateGameId(Guid.NewGuid().ToString("D"));
        GameIdentity.ValidateGameId(Guid.NewGuid().ToString("N"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad")]
    [InlineData("com")]
    [InlineData("1com.exemplo.jogo")]
    [InlineData("-com.exemplo.jogo")]
    public void ValidatePackageId_RejectsInvalid(string packageId)
    {
        var ex = Assert.Throws<ProjectException>(() => GameIdentity.ValidatePackageId(packageId));
        Assert.Contains("PackageId", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidatePackageId_AcceptsValidAndroidId()
    {
        GameIdentity.ValidatePackageId("com.exemplo.meujogo");
        GameIdentity.ValidatePackageId("com.lunet.games.demo_1");
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("barra/path")]
    [InlineData(".starts.with.dot")]
    [InlineData("ends.with.dot.")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 65
    public void ValidateDeveloperId_RejectsInvalid(string developerId)
    {
        var ex = Assert.Throws<ProjectException>(() => GameIdentity.ValidateDeveloperId(developerId));
        Assert.Contains("DeveloperId", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    [InlineData("pub.exemplo")]
    [InlineData("Studio_01")]
    [InlineData("dev-name")]
    public void ValidateDeveloperId_AcceptsAbsentOrValid(string? developerId) =>
        GameIdentity.ValidateDeveloperId(developerId);

    [Fact]
    public void ApkView_SetPackage_AllowsChangeBeforePublication_AndBlocksAfter()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r21-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var apk = shell.WorkspaceView.OpenApk();

                apk.SetPackage("com.exemplo.antes");
                Assert.Equal("com.exemplo.antes", shell.Workspace.Project!.Manifest.PackageId);

                GameIdentity.RecordPublication(shell.Workspace.Project.Manifest);
                Assert.True(GameIdentity.IsPublished(shell.Workspace.Project.Manifest));

                var ex = Assert.Throws<ProjectException>(() => apk.SetPackage("com.exemplo.depois"));
                Assert.Contains("não pode mudar depois da publicação", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.Equal("com.exemplo.antes", shell.Workspace.Project.Manifest.PackageId);

                // Same id remains allowed after publication (LostFocus → Run shows ProjectException.Message in Status).
                apk.SetPackage("com.exemplo.antes");
                Assert.Equal("com.exemplo.antes", shell.Workspace.Project.Manifest.PackageId);
                Assert.StartsWith("Salvo.", apk.Status);
            });
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void ForkIdentity_BlockedAfterPublication_KeepsLockedPackageId()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r21-fork-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProjectStore(root);
            var published = store.Create("Publicado");
            var locked = published.Manifest.PackageId;
            var gameId = published.Manifest.GameId;
            GameIdentity.RecordPublication(published.Manifest, new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc));
            published.WriteText(ProjectStore.ManifestFileName, published.Manifest.ToJson());

            var other = store.Create("Conflito");
            other.Manifest.PackageId = locked;
            other.WriteText(ProjectStore.ManifestFileName, other.Manifest.ToJson());
            Assert.Equal("Conflito", store.FindIdentityConflict(published.Manifest, "Publicado"));

            var ex = Assert.Throws<ProjectException>(() => store.ForkIdentity(published));
            Assert.Contains("depois da publicação", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(locked, ex.Message, StringComparison.Ordinal);
            Assert.Equal(locked, published.Manifest.PackageId);
            Assert.Equal(gameId, published.Manifest.GameId);
            Assert.Equal(locked, store.Open("Publicado").Manifest.PackageId);
            Assert.True(GameIdentity.IsPublished(store.Open("Publicado").Manifest));
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void Duplicate_ClearsPublicationMarkOnCopy_KeepsSourcePublished()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r21-dup-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProjectStore(root);
            var original = store.Create("Nave");
            GameIdentity.RecordPublication(original.Manifest, new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc));
            original.WriteText(ProjectStore.ManifestFileName, original.Manifest.ToJson());

            var copy = store.Duplicate("Nave");
            Assert.Equal("Nave-copia", copy.Name);
            Assert.NotEqual(original.Manifest.PackageId, copy.Manifest.PackageId);
            Assert.Null(copy.Manifest.PublishedPackageId);
            Assert.Null(copy.Manifest.PublishedAtUtc);
            Assert.False(GameIdentity.IsPublished(copy.Manifest));

            var source = store.Open("Nave");
            Assert.True(GameIdentity.IsPublished(source.Manifest));
            Assert.Equal(original.Manifest.PackageId, source.Manifest.PublishedPackageId);
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void ImportZip_DuplicateIdentity_ClearsPublicationMark()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r21-zip-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProjectStore(root);
            var original = store.Create("Game");
            GameIdentity.RecordPublication(original.Manifest, new DateTime(2026, 10, 5, 9, 0, 0, DateTimeKind.Utc));
            original.WriteText(ProjectStore.ManifestFileName, original.Manifest.ToJson());
            using var zip = new MemoryStream();
            original.ExportZip(zip);
            zip.Position = 0;

            var copy = store.ImportZip(zip);
            Assert.Equal("Game_2", copy.Name);
            Assert.NotEqual(original.Manifest.GameId, copy.Manifest.GameId);
            Assert.NotEqual(original.Manifest.PackageId, copy.Manifest.PackageId);
            Assert.Null(copy.Manifest.PublishedPackageId);
            Assert.Null(copy.Manifest.PublishedAtUtc);
            Assert.False(GameIdentity.IsPublished(copy.Manifest));
            Assert.True(GameIdentity.IsPublished(store.Open("Game").Manifest));
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }
}
