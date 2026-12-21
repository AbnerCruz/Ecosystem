using System.Text;
using System.Text.Json;
using Lunet.Core;
using Lunet.Core.Capabilities;

namespace Lunet.Tests;

/// <summary>L2 · LUN-R28–R31: capabilities do Lunet no Host em processo (OCAP + UNAVAILABLE).</summary>
public class LunetCapabilityHostL2Tests
{
    private static readonly Version V1 = new(1, 0, 0);

    private static string TempRoot() =>
        Path.Combine(Path.GetTempPath(), "lunet-l2-" + Guid.NewGuid().ToString("N"));

    private static JsonElement Empty() => JsonSerializer.SerializeToElement(new { });

    private static JsonElement Obj(object value) => JsonSerializer.SerializeToElement(value);

    [Fact]
    public void DefaultHostRegistersAndDiscoversAllNineL2Capabilities()
    {
        var root = TempRoot();
        try
        {
            var project = new ProjectStore(root).Create("Disco");
            using var session = LunetCapabilityHost.CreateDefault().OpenForProject(project);

            var discovered = session.Discover().Select(c => c.Capability).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("text.inspect", discovered);
            foreach (var id in LunetL2Capabilities.Ids)
                Assert.Contains(id, discovered);
            Assert.Equal(LunetL2Capabilities.Ids.Length, session.Discover()
                .Count(c => c.Capability.StartsWith("lunet.", StringComparison.Ordinal)));
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task ProjectCreateReadWriteRoundTrip()
    {
        var root = TempRoot();
        try
        {
            var store = new ProjectStore(root);
            var host = LunetCapabilityHost.CreateDefault(new LunetL2CapabilityServices { ProjectStore = store });
            var seed = store.Create("Seed");
            using var session = host.OpenForProject(seed);

            var created = await session.InvokeAsync("lunet.project.create", V1,
                Obj(new { name = "NovoJogo", orientation = "landscape" }),
                TestContext.Current.CancellationToken);
            Assert.True(created.Succeeded, created.Error);
            Assert.Equal("NovoJogo", created.Output!.Value.GetProperty("name").GetString());
            var newId = created.Output.Value.GetProperty("gameId").GetString()!;

            var createdProject = store.Open("NovoJogo");
            using var projectSession = host.OpenForProject(createdProject);

            var write = await projectSession.InvokeAsync("lunet.project.write", V1,
                Obj(new { gameId = newId, path = "Notes/hello.txt", content = "olá L2" }),
                TestContext.Current.CancellationToken);
            Assert.True(write.Succeeded, write.Error);
            Assert.Equal("Notes/hello.txt", write.Output!.Value.GetProperty("path").GetString());

            var read = await projectSession.InvokeAsync("lunet.project.read", V1,
                Obj(new { gameId = newId, path = "Notes/hello.txt" }),
                TestContext.Current.CancellationToken);
            Assert.True(read.Succeeded, read.Error);
            Assert.Equal("olá L2", read.Output!.Value.GetProperty("content").GetString());

            var tree = await projectSession.InvokeAsync("lunet.project.read", V1,
                Obj(new { gameId = newId }),
                TestContext.Current.CancellationToken);
            Assert.True(tree.Succeeded, tree.Error);
            var files = tree.Output!.Value.GetProperty("files").EnumerateArray().Select(x => x.GetString()).ToArray();
            Assert.Contains("Notes/hello.txt", files);
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task AssetsListAndImport()
    {
        var root = TempRoot();
        try
        {
            var project = new ProjectStore(root).Create("AssetsGame");
            project.WriteBytes("Content/hero.png", [1, 2, 3, 4]);
            using var session = LunetCapabilityHost.CreateDefault().OpenForProject(project);

            var list = await session.InvokeAsync("lunet.assets.list", V1, Empty(),
                TestContext.Current.CancellationToken);
            Assert.True(list.Succeeded, list.Error);
            Assert.Contains(list.Output!.Value.GetProperty("assets").EnumerateArray(),
                a => a.GetProperty("path").GetString() == "Content/hero.png");

            var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes("pixel"));
            var imported = await session.InvokeAsync("lunet.assets.import", V1,
                Obj(new { fileName = "note.txt", contentBase64 = payload, directory = "Assets" }),
                TestContext.Current.CancellationToken);
            Assert.True(imported.Succeeded, imported.Error);
            Assert.Equal("Assets/note.txt", imported.Output!.Value.GetProperty("path").GetString());
            Assert.Equal("pixel", project.ReadText("Assets/note.txt"));
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task BuildTestAndHeadlessSucceedWithInjectedExecutors()
    {
        var root = TempRoot();
        try
        {
            var project = new ProjectStore(root).Create("Runners");
            var services = new LunetL2CapabilityServices
            {
                BuildApk = (call, _) => Task.FromResult(Obj(new
                {
                    gameId = call.Project!.Manifest.GameId,
                    status = "built",
                    artifactPath = ".lunet/builds/latest.apk"
                })),
                RunTests = (call, _) => Task.FromResult(Obj(new
                {
                    gameId = call.Project!.Manifest.GameId,
                    passed = 2,
                    failed = 0
                })),
                RunHeadless = (call, _) => Task.FromResult(Obj(new
                {
                    gameId = call.Project!.Manifest.GameId,
                    frames = 3,
                    status = "completed"
                }))
            };
            using var session = LunetCapabilityHost.CreateDefault(services).OpenForProject(project);

            var apk = await session.InvokeAsync("lunet.build.apk", V1, Empty(),
                TestContext.Current.CancellationToken);
            Assert.True(apk.Succeeded, apk.Error);
            Assert.Equal("built", apk.Output!.Value.GetProperty("status").GetString());

            var tests = await session.InvokeAsync("lunet.test.run", V1, Empty(),
                TestContext.Current.CancellationToken);
            Assert.True(tests.Succeeded, tests.Error);
            Assert.Equal(2, tests.Output!.Value.GetProperty("passed").GetInt32());

            var headless = await session.InvokeAsync("lunet.run.headless", V1, Obj(new { frames = 3 }),
                TestContext.Current.CancellationToken);
            Assert.True(headless.Succeeded, headless.Error);
            Assert.Equal(3, headless.Output!.Value.GetProperty("frames").GetInt32());
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task BuildRecordReadListsAndLoadsPersistedJsonWithoutInternalTypes()
    {
        var root = TempRoot();
        try
        {
            var project = new ProjectStore(root).Create("Records");
            project.Files.CreateDirectory(".lunet/builds");
            project.Files.Write(".lunet/builds/b1.json",
                Encoding.UTF8.GetBytes("""{"id":"b1","status":"ok","target":"android"}"""));

            using var session = LunetCapabilityHost.CreateDefault().OpenForProject(project);

            var listed = await session.InvokeAsync("lunet.build.record.read", V1, Empty(),
                TestContext.Current.CancellationToken);
            Assert.True(listed.Succeeded, listed.Error);
            Assert.Equal(["b1"], listed.Output!.Value.GetProperty("builds").EnumerateArray()
                .Select(x => x.GetString()).ToArray());

            var one = await session.InvokeAsync("lunet.build.record.read", V1,
                Obj(new { buildId = "b1" }), TestContext.Current.CancellationToken);
            Assert.True(one.Succeeded, one.Error);
            Assert.Equal("ok", one.Output!.Value.GetProperty("record").GetProperty("status").GetString());
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task OcapRefusesForeignGameIdAndPathEscape()
    {
        var root = TempRoot();
        try
        {
            var store = new ProjectStore(root);
            var a = store.Create("Alpha");
            var b = store.Create("Beta");
            using var session = LunetCapabilityHost.CreateDefault().OpenForProject(a);

            var foreign = await session.InvokeAsync("lunet.project.read", V1,
                Obj(new { gameId = b.Manifest.GameId }),
                TestContext.Current.CancellationToken);
            Assert.False(foreign.Succeeded);
            Assert.Equal("FORBIDDEN", foreign.CapabilityError);

            var escape = await session.InvokeAsync("lunet.project.write", V1,
                Obj(new { path = "../Beta/stolen.txt", content = "nope" }),
                TestContext.Current.CancellationToken);
            Assert.False(escape.Succeeded);
            Assert.Equal("FORBIDDEN", escape.CapabilityError);

            using var noGrant = LunetCapabilityHost.CreateDefault()
                .OpenForProject(a, grants: []);
            Assert.DoesNotContain(noGrant.Discover(), c => c.Capability.StartsWith("lunet.", StringComparison.Ordinal));
            var denied = await noGrant.InvokeAsync("lunet.project.read", V1, Empty(),
                TestContext.Current.CancellationToken);
            Assert.Equal("CAPABILITY_UNAVAILABLE", denied.HostError);
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task UnavailableWhenPrerequisitesMissing()
    {
        var root = TempRoot();
        try
        {
            var project = new ProjectStore(root).Create("Missing");
            using var session = LunetCapabilityHost.CreateDefault().OpenForProject(project);

            var apk = await session.InvokeAsync("lunet.build.apk", V1, Empty(),
                TestContext.Current.CancellationToken);
            Assert.Equal("UNAVAILABLE", apk.CapabilityError);

            var tests = await session.InvokeAsync("lunet.test.run", V1, Empty(),
                TestContext.Current.CancellationToken);
            Assert.Equal("UNAVAILABLE", tests.CapabilityError);

            var headless = await session.InvokeAsync("lunet.run.headless", V1, Empty(),
                TestContext.Current.CancellationToken);
            Assert.Equal("UNAVAILABLE", headless.CapabilityError);

            var record = await session.InvokeAsync("lunet.build.record.read", V1, Empty(),
                TestContext.Current.CancellationToken);
            Assert.Equal("UNAVAILABLE", record.CapabilityError);

            var create = await session.InvokeAsync("lunet.project.create", V1,
                Obj(new { name = "SemStore" }),
                TestContext.Current.CancellationToken);
            Assert.Equal("UNAVAILABLE", create.CapabilityError);

            var entitlement = await session.InvokeAsync("lunet.assets.import", V1,
                Obj(new
                {
                    fileName = "paid.png",
                    contentBase64 = Convert.ToBase64String([1, 2, 3]),
                    requiresEntitlement = true
                }),
                TestContext.Current.CancellationToken);
            Assert.Equal("FORBIDDEN", entitlement.CapabilityError);
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }
}
