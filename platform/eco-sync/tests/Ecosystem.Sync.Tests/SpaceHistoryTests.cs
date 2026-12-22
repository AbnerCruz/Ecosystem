using Ecosystem.Sync.Server;
using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Tests;

/// <summary>Provision must not assign an owner if the history at the operator's path is unrecognizable.</summary>
public sealed class SpaceHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("eco-history-check-").FullName;
    private string HistoryPath => Path.Combine(_dir, "history.db");
    private SqliteAuthorization Authority => new(Path.Combine(_dir, "authority.db"));

    private void Execute(string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = HistoryPath, Pooling = false
        }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void ForeignDatabaseWithIdenticallyNamedTablesDoesNotProveAnEmptySpace()
    {
        Execute("CREATE TABLE spaces(space TEXT,head_seq INTEGER); CREATE TABLE log(space TEXT); CREATE TABLE records(space TEXT)");
        var history = new SyncDatabaseHistory(HistoryPath);
        var authority = Authority;
        Assert.Null(history.HasHistory("space-a"));
        Assert.Null(history.Spaces());
        Assert.Equal(ProvisionResult.HistoryUnknown, authority.Provision("new-owner", "space-a", history));
        Assert.Null(authority.OwnerOf("space-a"));
        Assert.Empty(authority.For("new-owner"));
    }

    [Theory]
    [InlineData("DELETE FROM meta WHERE k='schema'")]
    [InlineData("UPDATE meta SET v='999' WHERE k='schema'")]
    [InlineData("DROP TABLE receipts")]
    [InlineData("ALTER TABLE receipts RENAME COLUMN space TO other_space")]
    [InlineData("ALTER TABLE log RENAME COLUMN space TO other_space")]
    public void IncompleteOrUnsupportedHistoryCannotBeTreatedAsEmpty(string damage)
    {
        using (var store = new SyncStore(HistoryPath, 1024)) { }
        Execute(damage);
        var history = new SyncDatabaseHistory(HistoryPath);
        var authority = Authority;
        Assert.Null(history.HasHistory("space-a"));
        Assert.Null(history.Spaces());
        Assert.Equal(ProvisionResult.HistoryUnknown, authority.Provision("new-owner", "space-a", history));
        Assert.Null(authority.OwnerOf("space-a"));
    }

    [Fact]
    public void ReceiptsSurvivingAPartialRestorePreventImplicitOwnership()
    {
        using (var store = new SyncStore(HistoryPath, 1024)) { }
        Execute("""
            INSERT INTO receipts(space,replica,op,fingerprint,outcome,record_id,seq) VALUES
                ('space-a','rep','op1','fp1','accepted','id',1),
                ('space-a','rep','op2','fp2','accepted','id',2)
            """);
        var history = new SyncDatabaseHistory(HistoryPath);
        var authority = Authority;
        Assert.True(history.HasHistory("space-a"));
        Assert.False(history.HasHistory("space-b"));
        Assert.Equal(new[] { "space-a" }, history.Spaces());
        Assert.Equal(ProvisionResult.HistoryWithoutOwner, authority.Provision("new-owner", "space-a", history));
        Assert.Null(authority.OwnerOf("space-a"));
        Assert.Empty(authority.For("new-owner"));
        Assert.Equal(new[] { "space-a" }, authority.Unowned(history));
        Assert.Equal(ProvisionResult.Created, authority.Provision("new-owner", "space-b", history));
    }

    [Fact]
    public void ValidHistoryDistinguishesExistingAndUnusedSpaces()
    {
        using (var store = new SyncStore(HistoryPath, 1024)) { }
        Execute("INSERT INTO spaces(space,head_seq) VALUES('space-old',1)");
        var history = new SyncDatabaseHistory(HistoryPath);
        var authority = Authority;
        Assert.True(history.HasHistory("space-old"));
        Assert.False(history.HasHistory("space-new"));
        Assert.Equal(new[] { "space-old" }, history.Spaces());
        Assert.Equal(ProvisionResult.HistoryWithoutOwner, authority.Provision("new-owner", "space-old", history));
        Assert.Equal(ProvisionResult.Created, authority.Provision("new-owner", "space-new", history));
        Assert.Equal("new-owner", authority.OwnerOf("space-new"));
        Assert.Null(authority.OwnerOf("space-old"));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
