using System.Reflection;
using Avalonia.Controls;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Client.Ui;
using Urbe.Core.Assistant;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;
using Urbe.Core.Tests.Sync;

namespace Urbe.Client.Tests;

/// <summary>
/// Prova A (#1107), typed data through the screen: a table kept only on this device is opened from the app, goes to its sync space,
/// never to another one after the space is changed (also after the app is reopened), says so on the table, and goes again once the
/// space is back. The server is the in-memory authority, the same for both spaces, so anything sent to the wrong space would show in
/// it. Headless; not DEVICE.
/// </summary>
public sealed partial class HeadlessUiTests
{
    private const string TxType = "numa.data.tx";

    [Fact]
    public async Task TypedData_AnExistingTableGoesToItsSpace_NeverToAnother_EvenAfterReopening() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var previousRoot = MainView.TypedDataFolder;
        var typedRoot = Path.Combine(Path.GetTempPath(), "urbe-typedsync-" + Guid.NewGuid().ToString("N"));
        MainView.TypedDataFolder = typedRoot;
        try
        {
            using var rig = await OpenSyncRigAsync();
            // a table kept only on this device, where this vault's table lives (as before sync existed)
            var tableDir = (string)typeof(MainView).GetMethod("TypedDataDirectory", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(rig.View, null)!;
            using (var legacy = FileTypedDataStore.Open(tableDir))
            {
                legacy.Commit([DataOp.CreateType(new TypeDef("Compras", 1, [new FieldDef("Item", FieldKind.Text, Required: true), new FieldDef("Qtd", FieldKind.Number)]))]);
                legacy.Commit([DataOp.Insert("Compras", new Dictionary<string, object?> { ["Item"] = "Caneta", ["Qtd"] = 4.0 }, id: "r1")]);
            }
            var original = File.ReadAllText(Path.Combine(tableDir, "data.log"));

            Assert.Null(Enable(rig));
            rig.View.ShowTypedData();
            Dispatcher.UIThread.RunJobs();
            var panel = rig.View.TypedDataPanel!;
            Assert.Equal("Compras", panel.Table.Selected);
            Assert.Equal("Caneta", FieldNamed(panel, "Item, linha 1").Text);
            Assert.True(await SyncWait(() => rig.Remote.RecordsOf(TxType) == 1 && panel.SyncText == TypedDataPanel.LocalText), panel.SyncText);

            // a row added on the table goes by itself, with no note changed
            FieldNamed(panel, "Novo Item").Text = "Borracha";
            FieldNamed(panel, "Novo Qtd").Text = "1";
            ClickButtonWithText(panel, "Adicionar linha");
            Assert.Null(panel.Table.Error);
            Assert.True(await SyncWait(() => rig.Remote.RecordsOf(TxType) == 2 && panel.SyncText == TypedDataPanel.LocalText), panel.SyncText);

            // another space: a new row stays here, and the table says why
            Assert.Null(rig.View.ApplySyncSettings(true, "http://127.0.0.1:5077", "outro-espaco", ""));
            FieldNamed(panel, "Novo Item").Text = "Lapis";
            FieldNamed(panel, "Novo Qtd").Text = "2";
            ClickButtonWithText(panel, "Adicionar linha");
            Assert.Null(panel.Table.Error);
            Assert.True(await SyncWait(() => panel.SyncText.Contains("outro servidor ou espaço")), panel.SyncText);
            Assert.Equal(2, rig.Remote.RecordsOf(TxType));
            await Pump(30);
            Snapshot(rig.Window, "native-typed-data-other-space.png");

            // the app is closed and opened again, still on the other space
            var oldWorker = rig.View.SyncCoordinator!;
            rig.Window.Close();
            await oldWorker.Stopped.WaitAsync(TimeSpan.FromSeconds(10));   // one engine per journal: the closed app's worker has stopped
            await Pump(60);
            var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(rig.Vault), Path.Combine(rig.Dir, "app", "sel.json")))
            {
                SyncDeviceStorage = new FolderAssistantStorage(rig.DeviceFolder),
                SyncAuthorityFactory = _ => rig.Remote,
                SyncOptions = new NoteSyncOptions { Debounce = TimeSpan.FromMilliseconds(40), MaxWait = TimeSpan.FromSeconds(2), RetryDelays = [TimeSpan.FromMilliseconds(80)], DeferredRetry = TimeSpan.FromMilliseconds(80) }
            };
            var window = new Window { Width = 412, Height = 860, Content = view };
            window.Show();
            try
            {
                await view.OpenVaultAsync();
                await Settle(window, view);
                Assert.True(await SyncWait(() => view.SyncCoordinator is not null), view.SyncStatus.Label);
                view.ShowTypedData();
                Dispatcher.UIThread.RunJobs();
                var again = view.TypedDataPanel!;
                var rows = Enumerable.Range(1, 3).Select(i => FieldNamed(again, $"Item, linha {i}").Text);   // rows are in id order
                Assert.Equal(new[] { "Borracha", "Caneta", "Lapis" }, rows.Order().ToArray());
                Assert.True(await SyncWait(() => again.SyncText.Contains("outro servidor ou espaço")), again.SyncText);
                Assert.Equal(2, rig.Remote.RecordsOf(TxType));

                // back to its own space: the row goes, once
                Assert.Null(view.ApplySyncSettings(true, "http://127.0.0.1:5077", "vault-de-teste", ""));
                Assert.True(await SyncWait(() => rig.Remote.RecordsOf(TxType) == 3 && again.SyncText == TypedDataPanel.LocalText), again.SyncText);
                await Pump(200);
                Assert.Equal(3, rig.Remote.RecordsOf(TxType));
            }
            finally { window.Close(); await Pump(30); }
            Assert.Equal(original, File.ReadAllText(Path.Combine(tableDir, "data.log")));   // the table kept only on this device is untouched
            return true;
        }
        finally
        {
            MainView.TypedDataFolder = previousRoot;
            try { Directory.Delete(typedRoot, true); } catch (IOException) { }
        }
    }, CancellationToken.None));
}
