using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    private sealed class RewritingPlugin : IUrbePlugin
    {
        public PluginManifest Manifest { get; } = new("revisor", "Revisor", "1.0", "Reescreve uma nota.", [PluginPermissions.WriteNotes]);
        public IPluginApi? Api { get; private set; }
        public void Start(IPluginApi api) => Api = api;
    }

    [Fact]
    public async Task Plugin_RewritePersistsOnePreviousVersionWithStableActor() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            const string path = "Casa.md", before = "# Casa\n\nPrimeiro texto.\n", after = "# Casa\n\nSegundo texto.\n";
            var (view, window, vault, dir) = await OpenCreateVault(root => File.WriteAllText(Path.Combine(root, path), before));
            try
            {
                view.Customization.Device = new MemoryDeviceStore();
                var id = view.Documents!.Get(path)!.Id;
                var plugin = new RewritingPlugin();
                view.AddPlugin(() => plugin);
                view.SetNativePlugin(plugin.Manifest.Id, true);
                Assert.NotNull(plugin.Api);
                await plugin.Api.WriteNoteAsync(path, after);

                AssertTrail(view, path, "plugin:revisor", before, after, File.ReadAllText(Path.Combine(vault, path)));
                var saved = LegacyHistory.Read(File.ReadAllText(Path.Combine(vault, LegacyHistory.Path)), null, out var readOnly);
                Assert.False(readOnly);
                Assert.Equal(Assert.Single(view.History.List(id)), Assert.Single(saved.List(id)));
            }
            finally
            {
                window.Close();
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
            return true;
        }, CancellationToken.None));
}
