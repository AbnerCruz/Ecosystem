using Avalonia.Controls;
using Avalonia.VisualTree;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>F5: restoring a backup lists the plugin approvals it cannot honour (plugin missing, another version) and writes only the ones that hold.</summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task Restore_ListsMissingAndChangedPluginApprovals_AndAppliesOnlyTheOnesThatHold() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, vault, dir) = await OpenCreateVault();
            try
            {
                // on the origin device three plugins were approved; afterwards one file was deleted and one edited (the approval went stale)
                var plugins = Path.Combine(vault, "Personalização", "plugins");
                Directory.CreateDirectory(plugins);
                const string good = "// ok v1\n", edited = "// versao 1\n";
                File.WriteAllText(Path.Combine(plugins, "bom.js"), good);
                File.WriteAllText(Path.Combine(plugins, "muda.js"), "// versao 2, editada depois de aprovar\n");
                var device = new MemoryDeviceStore();
                var approvals = new System.Text.Json.Nodes.JsonObject
                {
                    ["Numa::Personalização/plugins/bom.js"] = new System.Text.Json.Nodes.JsonObject { ["hash"] = LegacyPlugins.Fingerprint(good), ["em"] = 1 },
                    ["Numa::Personalização/plugins/some.js"] = new System.Text.Json.Nodes.JsonObject { ["hash"] = LegacyPlugins.Fingerprint("// apagado\n"), ["em"] = 1 },
                    ["Numa::Personalização/plugins/muda.js"] = new System.Text.Json.Nodes.JsonObject { ["hash"] = LegacyPlugins.Fingerprint(edited), ["em"] = 1 },
                    ["Outro::x.js"] = new System.Text.Json.Nodes.JsonObject { ["hash"] = "sha256:00" }
                };
                device.Set("urbe.plugins.v1", approvals.ToJsonString());
                await view.OpenVaultAsync();
                await Settle(window, view);
                view.Customization.Device = device;
                byte[]? zip = null;
                view.SaveExport = b => { zip = b; return Task.FromResult<bool?>(true); };
                await view.ExportAsync();
                Assert.NotNull(zip);

                File.WriteAllText(Path.Combine(vault, "Comece.md"), "# Mudou\n");
                await view.OpenVaultAsync();
                await Settle(window, view);
                var fresh = new MemoryDeviceStore();
                view.Customization.Device = fresh;
                view.ImportPicker = _ => Task.FromResult<ImportSelection?>(new ImportSelection([new ImportSource("Urbe-vault.zip", _ => ValueTask.FromResult<Stream>(new MemoryStream(zip!)))]));
                List<string>? shown = null;
                await PickFromNotesMenu(view, "Importar arquivos", async () =>
                {
                    ClickButtonWithText(view.Dialogs, "Arquivos");
                    await Pump(120);
                    ClickButtonWithText(view.Dialogs, "Continuar");
                    await Pump(200);
                    ClickButtonWithText(view.Dialogs, "Restaurar com backup");
                    await UiWait.UntilAsync(() => view.Dialogs.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Preferências do backup"), "view.Dialogs.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == \"Preferências do backup\")");
                    shown = view.Dialogs.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
                    Snapshot(window, "native-restore-plugin-diagnosis.png");
                    ClickButtonWithText(view.Dialogs, "Aplicar preferências");
                    await Pump(200);
                });
                Assert.NotNull(shown);
                var all = string.Join("\n", shown!);
                Assert.Contains("Plugins que serão autorizados neste aparelho (o código é o que foi aprovado): Personalização/plugins/bom.js.", all);
                Assert.Contains("Aprovações do backup que NÃO serão aplicadas:", all);
                Assert.Contains("Personalização/plugins/some.js: o plugin não está neste vault.", all);
                Assert.Contains("Personalização/plugins/muda.js: o código é diferente do que foi aprovado (outra versão).", all);
                Assert.DoesNotContain("Outro::", all);
                var written = System.Text.Json.Nodes.JsonNode.Parse(fresh.Get("urbe.plugins.v1")!)!.AsObject();
                Assert.Equal(["Numa::Personalização/plugins/bom.js"], written.Select(p => p.Key).ToArray());
                window.Close();
                return true;
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }, CancellationToken.None));
}
