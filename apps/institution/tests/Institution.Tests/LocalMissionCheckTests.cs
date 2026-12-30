using Institution.Core.Application;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Tests;

public sealed class LocalMissionCheckTests : IDisposable
{
    private readonly SqliteConnection db = new("Data Source=:memory:");
    private readonly LocalMissionProfile profile = new("p", "http://127.0.0.1:9999/v1", "local", 256);

    public LocalMissionCheckTests()
    {
        db.Open();
        Migrations.Apply(db, ":memory:");
        Db.Exec(db, null, """
            INSERT INTO principals(id,kind,name,created_at,updated_at) VALUES('a','agent','A','t','t');
            INSERT INTO agents(id,created_by,created_at,updated_at) VALUES('a','a','t','t');
            """);
    }

    private LocalMissionCheck Inspect(LocalMissionProfile? candidate, LocalMissionProfile? bound = null)
    {
        Db.Exec(db, null, "PRAGMA query_only=ON");
        try { return Platform.InspectLocalMission(db, candidate, "a", 2, DateTimeOffset.UnixEpoch, bound, false); }
        finally { Db.Exec(db, null, "PRAGMA query_only=OFF"); }
    }

    private void Configure() => Db.Exec(db, null, """
        UPDATE agents SET provider_id='p',tools=json_array('missions.submit');
        INSERT INTO providers(id,name,base_url,default_model,cost_policy,created_at,updated_at)
            VALUES('p','P','http://127.0.0.1:9999/v1','local','declared_free','t','t');
        """);

    [Fact]
    public void MissingOrIncompatibleConfigurationDoesNotBind()
    {
        Assert.Equal("profile_absent", Inspect(null).Status);
        Assert.Equal("invalid_profile", Inspect(profile with { BaseUrl="https://other.invalid/v1" }).Status);
        Assert.Equal("invalid_profile", Inspect(profile with { MaxOutputTokens=2049 }).Status);
        Assert.Equal("no_provider", Inspect(profile).Status);
        Configure();
        Assert.Equal("profile_conflict", Inspect(profile, profile with { Model="different" }).Status);
        Db.Exec(db, null, "UPDATE agents SET tools='[]'");
        Assert.Equal("submission_tool_missing", Inspect(profile).Status);
        Assert.Equal("provider_mismatch", Inspect(profile with { Model="other" }).Status);
        Db.Exec(db, null, "UPDATE providers SET cost_policy='priced'");
        Assert.Equal("provider_mismatch", Inspect(profile).Status);
        Db.Exec(db, null, "UPDATE providers SET cost_policy='declared_free',secret_ref='unused'");
        Assert.Equal("provider_mismatch", Inspect(profile).Status);
    }

    [Fact]
    public void ReportsEffectiveLimitsWithoutActivationOrReservation()
    {
        Configure();
        Assert.Equal("budget_required", Inspect(profile).Status);
        Db.Exec(db, null, """
            INSERT INTO settings VALUES('runs.max_concurrent','3');
            INSERT INTO resource_accounts(id,scope,unit,balance,reserved,created_by,created_at)
                VALUES('one','agent:a','tokens','1000','100','a','t'),('two','instance','tokens','600','200','a','t');
            """);
        Assert.Equal(new LocalMissionCheck("configuration_only",false,256,12,3,400m), Inspect(profile));
        Db.Exec(db, null, "INSERT INTO settings VALUES('dispatch.paused','true')");
        Assert.Equal("dispatch_paused", Inspect(profile,profile).Status);
        Db.Exec(db, null, "DELETE FROM settings WHERE key='dispatch.paused'; UPDATE resource_accounts SET balance='200' WHERE id='two'");
        Assert.Equal("budget_insufficient", Inspect(profile).Status);
        Db.Exec(db, null, "UPDATE settings SET value='0' WHERE key='runs.max_concurrent'");
        Assert.Equal("invalid_concurrency", Inspect(profile).Status);
        Assert.Equal(0L, Db.Scalar(db, null, "SELECT count(*) FROM reservations"));
        Assert.Equal(0L, Db.Scalar(db, null, "SELECT count(*) FROM jobs"));
    }

    public void Dispose() => db.Dispose();
}
