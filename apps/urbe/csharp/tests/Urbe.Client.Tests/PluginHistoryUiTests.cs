using Avalonia.Controls;
using Avalonia.Threading;
using Urbe.Client;

namespace Urbe.Client.Tests;

/// <summary>P24: a plugin that rewrites a note keeps the previous text in Versões anteriores, named after the plugin.</summary>
public sealed partial class HeadlessUiTests
{
    private sealed class RewritingPlugin : IUrbePlugin
    {
        public PluginManifest Manifest { get; } = new("revisor", "Revisor", "1.0", "Reescreve uma nota.", [PluginPermissions.ReadNotes, PluginPermissions.WriteNotes]);
        public IPluginApi? Api { get; private set; }
        public void Start(IPluginApi api) => Api = api;
    }

    [Fact]
    public async Task Plugin_RewriteKeepsThePreviousTextUnderThePluginName() =>
        Assert.True(await Session.Dispatch(PluginHistoryScenario, CancellationToken.None));

    private static async Task<bool> PluginHistoryScenario()
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-plugin-history-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Casa.md"), "# Casa\n\nPrimeiro texto.\n");
        try
        {
            var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
            view.Customization.Device = new MemoryDeviceStore();
            var window = new Window { Width = 412, Height = 860, Content = view };
            window.Show();
            await view.OpenVaultAsync();
            await Settle(window, view);
            var plugin = new RewritingPlugin();
            view.AddPlugin(() => plugin);
            view.SetNativePlugin("revisor", true);
            Assert.NotNull(plugin.Api);
            Assert.Contains("Primeiro texto", plugin.Api!.ReadNote("Casa.md"));
            await plugin.Api.WriteNoteAsync("Casa.md", "# Casa\n\nSegundo texto.\n");
            Dispatcher.UIThread.RunJobs();
            var history = Path.Combine(vault, ".urbe", "history.v2.json");
            for (int i = 0; i < 50 && !File.Exists(history); i++) { await Task.Delay(20); Dispatcher.UIThread.RunJobs(); }
            Assert.True(File.Exists(history), "a plugin rewrite did not keep a previous version");
            var saved = File.ReadAllText(history);
            Assert.Contains("Primeiro texto", saved);
            Assert.Contains("\"by\":\"plugin:revisor\"", saved);
            Assert.Equal("# Casa\n\nSegundo texto.\n", File.ReadAllText(Path.Combine(vault, "Casa.md")));
            window.Close();
            return true;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
