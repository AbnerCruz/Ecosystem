using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Mutation;

namespace Urbe.Client.Tests;

/// <summary>NUM-R16: plugin and Assistente writes leave the same auditable trail through the app.</summary>
public sealed partial class HeadlessUiTests
{
    private sealed class WriterPlugin : IUrbePlugin
    {
        public PluginManifest Manifest { get; } = new("escritor", "Escritor", "1.0", "Grava notas.", [PluginPermissions.ReadNotes, PluginPermissions.WriteNotes]);
        public IPluginApi? Api { get; private set; }
        public void Start(IPluginApi api) => Api = api;
    }

    [Fact]
    public async Task MutationPath_PluginAndAssistantWritesKeepVersionsAndGuardConflicts() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, vault, dir) = await OpenCreateVault();
            view.Customization.Device = new MemoryDeviceStore();
            try
            {
                IAssistantApp app = view;
                var doc = await app.CreateNoteAsync("Fluxo.md", "um\n");
                var writer = new WriterPlugin();
                view.AddPlugin(() => writer);
                view.SetNativePlugin("escritor", true);
                var api = writer.Api!;

                Assert.Equal("um\n", api.ReadNote("Fluxo.md"));
                await api.WriteNoteAsync("Fluxo.md", "um\ndois\n");
                var versions = view.History.List(doc.Id);
                Assert.Equal("plugin:escritor", Assert.Single(versions).By);
                Assert.Equal("um\n", versions[0].Content);

                // the person changes the note after the plugin read it: the plugin's write is refused
                var current = view.Documents!.Get("Fluxo.md")!;
                await app.SaveNoteAsync(current, "um\ndois\ntres\n", "Luna");
                await Assert.ThrowsAsync<NoteMutationException>(() => api.WriteNoteAsync("Fluxo.md", "perdido"));
                Assert.Equal("um\ndois\ntres\n", view.Documents!.Get("Fluxo.md")!.Content);
                Assert.Equal("Luna", view.History.List(doc.Id)[0].By);

                // a plugin-made note is a real document
                api.ReadNote("Nova.md");
                await api.WriteNoteAsync("Nova.md", "criada");
                Assert.NotNull(view.Documents!.Get("Nova.md"));
                window.Close();
                return true;
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }, CancellationToken.None));
}
