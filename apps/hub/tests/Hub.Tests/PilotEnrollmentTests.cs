using Hub.Core;

namespace Hub.Tests;

// Isolated registration data only. No certificate or grant is added to the signed pilot.
public sealed class PilotEnrollmentTests
{
    static readonly string Digest = new('b', 64);
    static readonly AndroidProductTrust Numa = AbiDistribution.PilotEnrollments()
        .Single(row => row.Pin.ApprovalDecision == "DEC-0079").Pin;

    static AndroidProductTrust AccountOnly()
    {
        var edition = Assert.Single(AndroidQueries.Direct);
        return Bind(new(edition.Product, edition.Package, Numa.Repository, edition.Prefix,
            new string('A', 64), "DEC-9000", "", edition.Source, false));
    }

    static AndroidProductTrust Bind(AndroidProductTrust pin) =>
        pin with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(pin) };

    [Fact]
    public void FirstEditionHasItsOwnFloorAndDoesNotBorrowTheRecoveryDecision()
    {
        var first = AccountOnly();
        AndroidProductTrust[] rows = [Numa, first];
        var route = AbiDistribution.ResolveEnrollment(rows, first.ApprovalDecision, 1, Digest);
        Assert.Equal(first, route.Pin);
        Assert.Equal(1, route.Minimum);
        Assert.Equal(Digest, route.Enrollment);
        Assert.False(AbiDistribution.Recoveries!.ContainsKey(first.PackageId));
        var prior = AbiDistribution.Recoveries[Numa.PackageId];
        Assert.Equal("DEC-0088", prior.Decision);
        Assert.Equal(Numa, AbiDistribution.ResolveEnrollment(rows, Numa.ApprovalDecision, prior.PriorCode, Digest).Pin);
        foreach (var bad in new[] { 1, 2000087, 2000088, 2000089 })
            Assert.Throws<InvalidDataException>(() => AbiDistribution.ResolveEnrollment(rows, Numa.ApprovalDecision, bad, Digest));
    }

    [Fact]
    public void NoUnknownOrSharedIdentityCanUseTheFirstEditionPath()
    {
        var first = AccountOnly();
        foreach (var invalid in new[]
        {
            first with { PublicDevelopmentKey = true }, first with { MigrationTagPrefix = "legacy-v" },
            first with { IdentitySource = "unexpected" }, first with { ProductId = "different" },
            first with { CertificateSha256 = Numa.CertificateSha256.ToLowerInvariant() },
            first with { PackageId = Numa.PackageId }, first with { TagPrefix = Numa.TagPrefix },
            first with { CertificateSha256 = new string('0', 64) },
            first with { ApprovalDecision = "DEC-0088" }, first with { ApprovalDecision = Numa.ApprovalDecision },
            Numa with { ProductId = "new", PackageId = "org.example.new", ApprovalDecision = "DEC-9002",
                CertificateSha256 = new string('C', 64), TagPrefix = "new-account-v", MigrationTagPrefix = null }
        })
            Assert.Throws<InvalidDataException>(() => AbiDistribution.ResolveEnrollment(
                [Numa, Bind(invalid)], invalid.ApprovalDecision, 1, Digest));
        Assert.Throws<InvalidDataException>(() => AbiDistribution.ResolveEnrollment([Numa], first.ApprovalDecision, 1, Digest));
        Assert.Throws<InvalidDataException>(() => AbiDistribution.ResolveEnrollment(
            [Numa, first with { ApprovalOption = "different" }], first.ApprovalDecision, 1, Digest));
    }

    [Fact]
    public void EnrollmentNeedsExactCodeRangeAndCanonicalCatalogDigest()
    {
        var first = AccountOnly();
        foreach (var code in new[] { 0, -1, 2100000001 })
            Assert.Throws<InvalidDataException>(() => AbiDistribution.ResolveEnrollment([first], first.ApprovalDecision, code, Digest));
        foreach (var invalid in new[] { "", new string('0', 64), new string('A', 64), new string('b', 63) })
            Assert.Throws<InvalidDataException>(() => AbiDistribution.ResolveEnrollment([first], first.ApprovalDecision, 1, invalid));
    }
}
