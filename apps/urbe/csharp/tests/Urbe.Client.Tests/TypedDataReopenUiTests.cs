using System.Reflection;
using System.Text.Json.Nodes;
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
/// Reopening and persistence of typed tables through the app (#1109, the gap left after the bench evidence): a table kept only on this
/// device is too big for one record, so its adoption goes in parts; the connection drops after the first part, the app is closed and
/// opened again with the connection still down, and the table is all there, says what is still waiting, and nothing is sent twice.
/// When the connection is back the rest goes by itself, once, and another device reads the same table. Headless; not DEVICE, and not
/// a process death (the window is closed normally).
/// </summary>
public sealed partial class HeadlessUiTests
{
    private const int ReopenRows = 30;

    private static NoteSyncOptions ReopenSyncOptions() => new() { Debounce = TimeSpan.FromMilliseconds(40), MaxWait = TimeSpan.FromSeconds(2), RetryDelays = [TimeSpan.FromMilliseconds(80)], DeferredRetry = TimeSpan.FromMilliseconds(80) };

    private static SyncedTypedDataStore OpenTypedStoreOf(MainView view) =>
        (SyncedTypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;

    private static string[] ReopenNames(TypedDataPanel panel, int rows) =>
        Enumerable.Range(1, rows).Select(i => FieldNamed(panel, $"Nome, linha {i}").Text ?? "").Order(StringComparer.Ordinal).ToArray();

    private static string WithoutSeq(ITypedDataStore s)
    {
        var o = JsonNode.Parse(s.ExportCanonical())!.AsObject();
        o.Remove("seq");   // the local position of each device, not the data
        return o.ToJsonString();
    }

    [Fact]
    public Task TypedData_AnAdoptionCutAfterItsFirstPart_SurvivesClosingTheApp_AndGoesOnce_WhenTheConnectionIsBack() => CutReopenAndResume(addRowMidCut: false);

    /// <summary>
    /// The same cut, with a row added on the table while the adoption is half sent: the row stays on this device across the reopening,
    /// goes after every adoption part it depends on, reaches the second device once, and the table kept only on this device is untouched.
    /// </summary>
    [Fact]
    public Task TypedData_ARowAddedWhileTheAdoptionIsCut_StaysAfterReopening_AndGoesAfterTheAdoption_Once() => CutReopenAndResume(addRowMidCut: true);

    private const string MidCutName = "Pessoa nova no corte";

    private async Task CutReopenAndResume(bool addRowMidCut) => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var previousRoot = MainView.TypedDataFolder;
        var typedRoot = Path.Combine(Path.GetTempPath(), "urbe-typedreopen-" + Guid.NewGuid().ToString("N"));
        var otherDevice = Path.Combine(Path.GetTempPath(), "urbe-typedreopen-b-" + Guid.NewGuid().ToString("N"));
        MainView.TypedDataFolder = typedRoot;
        try
        {
            using var rig = await OpenSyncRigAsync();
            rig.Remote.MaxBody = 4096;   // a small server limit: the adopted table cannot go as one record
            var tableDir = (string)typeof(MainView).GetMethod("TypedDataDirectory", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(rig.View, null)!;
            var expected = Enumerable.Range(1, ReopenRows).Select(i => $"Pessoa {i:00}").ToArray();
            using (var legacy = FileTypedDataStore.Open(tableDir))
            {
                legacy.Commit([DataOp.CreateType(new TypeDef("Contatos", 1, [new FieldDef("Nome", FieldKind.Text, Required: true), new FieldDef("Nota", FieldKind.Text)]))]);
                for (int i = 1; i <= ReopenRows; i++)
                    legacy.Commit([DataOp.Insert("Contatos", new Dictionary<string, object?> { ["Nome"] = expected[i - 1], ["Nota"] = new string('n', 280) + " " + i }, id: $"r{i:00}")]);
            }
            var original = File.ReadAllText(Path.Combine(tableDir, "data.log"));

            Assert.Null(Enable(rig));
            Assert.True(await SyncWaitPhase(rig, NoteSyncPhase.UpToDate), rig.Status.ToString());
            await Pump(150);
            Assert.Equal(0, rig.Remote.RecordsOf(TxType));
            rig.Remote.DropRecordPushAfter = rig.Remote.RecordLog.Count() + 1;   // the first part of the table goes, then the connection drops

            rig.View.ShowTypedData();
            Dispatcher.UIThread.RunJobs();
            var panel = rig.View.TypedDataPanel!;
            Assert.Equal(expected, ReopenNames(panel, ReopenRows));
            var before = OpenTypedStoreOf(rig.View);
            Assert.True(await SyncWait(() => rig.Remote.RecordsOf(TxType) == 1 && before.PendingCount > 1 && rig.Remote.RecordPushCalls > rig.Remote.RecordLog.Count() + 1),
                $"no servidor {rig.Remote.RecordsOf(TxType)}, esperando {before.PendingCount}");
            await Pump(150);
            Assert.Equal(1, rig.Remote.RecordsOf(TxType));
            if (addRowMidCut)
            {
                // a row added on the table while the rest of the adoption waits
                FieldNamed(panel, "Novo Nome").Text = MidCutName;
                FieldNamed(panel, "Novo Nota").Text = "feita sem conexão";
                ClickButtonWithText(panel, "Adicionar linha");
                Assert.Null(panel.Table.Error);
                expected = [.. expected, MidCutName];
                Array.Sort(expected, StringComparer.Ordinal);
                Assert.Equal(expected, ReopenNames(panel, expected.Length));
                await Pump(150);
                Assert.Equal(1, rig.Remote.RecordsOf(TxType));
            }

            // the app is closed and opened again, the connection still down
            var oldWorker = rig.View.SyncCoordinator!;
            rig.Window.Close();
            await oldWorker.Stopped.WaitAsync(TimeSpan.FromSeconds(10));
            await Pump(60);
            var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(rig.Vault), Path.Combine(rig.Dir, "app", "sel.json")))
            {
                SyncDeviceStorage = new FolderAssistantStorage(rig.DeviceFolder),
                SyncAuthorityFactory = _ => rig.Remote,
                SyncOptions = ReopenSyncOptions()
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
                Assert.Equal(expected, ReopenNames(again, expected.Length));                     // every row is still on this device
                var store = OpenTypedStoreOf(view);
                var waiting = store.PendingCount;
                Assert.True(waiting >= 2, $"esperando {waiting} depois de reabrir");   // every part, the first one too: it went, but its echo never came back
                Assert.Contains("esperando para ir aos outros aparelhos", again.SyncText);   // and the table says it is waiting
                await Pump(200);
                Assert.Equal(1, rig.Remote.RecordsOf(TxType));                   // reopening did not adopt again nor resend the first part

                // the connection is back: the rest goes by itself, once
                rig.Remote.DropRecordPushAfter = null;
                Assert.True(await SyncWait(() => store.PendingCount == 0, 10000), $"ainda esperando {store.PendingCount}");
                Assert.Equal(waiting, rig.Remote.RecordsOf(TxType));   // the first part is not sent again
                await Pump(300);
                Assert.Equal(waiting, rig.Remote.RecordsOf(TxType));   // the first part is not sent again
                Assert.Empty(store.Notices);
                if (addRowMidCut)
                {
                    // the row went after every part of the adoption, and only once
                    var sent = rig.Remote.RecordLog.Where(d => d.RecordType == TxType).OrderBy(d => d.Seq).ToList();
                    Assert.Single(sent, d => d.Body!.Contains(MidCutName));
                    Assert.Contains(MidCutName, sent[^1].Body);
                }

                // another device reads the same table
                using var other = SyncedTypedDataStore.Open(otherDevice);
                var read = other.Sync(rig.Remote, "vault-de-teste");
                Assert.Null(read.Error);
                Assert.Equal(WithoutSeq(store), WithoutSeq(other));
                Assert.Equal(expected, other.List("Contatos").Select(e => e.Values["Nome"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray());
            }
            finally { window.Close(); await Pump(30); }
            Assert.Equal(original, File.ReadAllText(Path.Combine(tableDir, "data.log")));   // the table kept only on this device is untouched
            return true;
        }
        finally
        {
            MainView.TypedDataFolder = previousRoot;
            try { Directory.Delete(typedRoot, true); } catch (IOException) { }
            try { Directory.Delete(otherDevice, true); } catch (IOException) { }
        }
    }, CancellationToken.None));
    /// <summary>
    /// A row added with no connection: the table says at once that a change waits to go (before, the caption kept saying only where the
    /// table lives until a sync that could not come, or until the app was opened again). When the connection is back it goes, and the
    /// caption says so.
    /// </summary>
    [Fact]
    public async Task TypedData_ARowAddedWithNoConnection_IsSaidToBeWaiting_AtOnce() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var previousRoot = MainView.TypedDataFolder;
        var typedRoot = Path.Combine(Path.GetTempPath(), "urbe-typedwait-" + Guid.NewGuid().ToString("N"));
        MainView.TypedDataFolder = typedRoot;
        try
        {
            using var rig = await OpenSyncRigAsync();
            var tableDir = (string)typeof(MainView).GetMethod("TypedDataDirectory", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(rig.View, null)!;
            using (var legacy = FileTypedDataStore.Open(tableDir))
            {
                legacy.Commit([DataOp.CreateType(new TypeDef("Compras", 1, [new FieldDef("Item", FieldKind.Text, Required: true)]))]);
                legacy.Commit([DataOp.Insert("Compras", new Dictionary<string, object?> { ["Item"] = "Caneta" }, id: "r1")]);
            }
            Assert.Null(Enable(rig));
            rig.View.ShowTypedData();
            Dispatcher.UIThread.RunJobs();
            var panel = rig.View.TypedDataPanel!;
            Assert.True(await SyncWait(() => rig.Remote.RecordsOf(TxType) == 1 && panel.SyncText == TypedDataPanel.LocalText), panel.SyncText);

            rig.Remote.Offline = true;
            FieldNamed(panel, "Novo Item").Text = "Borracha";
            ClickButtonWithText(panel, "Adicionar linha");
            Assert.Null(panel.Table.Error);
            Assert.True(await SyncWait(() => panel.SyncText == "1 alteração esperando para ir aos outros aparelhos.", 2000), panel.SyncText);
            await Pump(300);
            Assert.Equal("1 alteração esperando para ir aos outros aparelhos.", panel.SyncText);   // the failed sync does not take it away
            Assert.Equal(1, rig.Remote.RecordsOf(TxType));

            rig.Remote.Offline = false;
            Assert.True(await SyncWait(() => rig.Remote.RecordsOf(TxType) == 2 && panel.SyncText == TypedDataPanel.LocalText, 10000), panel.SyncText);
            return true;
        }
        finally
        {
            MainView.TypedDataFolder = previousRoot;
            try { Directory.Delete(typedRoot, true); } catch (IOException) { }
        }
    }, CancellationToken.None));

    /// <summary>
    /// Found on the Android emulator (#1109): with the server down, Android's own HTTP handler fails with a WebException ("unexpected end
    /// of stream"), which is an InvalidOperationException. The worker said "A sincronização parou" and never tried again, so a row saved
    /// offline stayed waiting after the server came back, until the person touched the table. Now it is a lost connection: offline, retried.
    /// A failure of a type the client does not know at all is retried too.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TypedData_ARowSavedWhileTheHttpHandlerFailsInItsOwnWay_GoesByItself_WhenTheServerIsBack(bool webException) => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var previousRoot = MainView.TypedDataFolder;
        var typedRoot = Path.Combine(Path.GetTempPath(), "urbe-typedunknown-" + Guid.NewGuid().ToString("N"));
        MainView.TypedDataFolder = typedRoot;
        try
        {
            using var rig = await OpenSyncRigAsync();
            var tableDir = (string)typeof(MainView).GetMethod("TypedDataDirectory", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(rig.View, null)!;
            using (var legacy = FileTypedDataStore.Open(tableDir))
            {
                legacy.Commit([DataOp.CreateType(new TypeDef("Compras", 1, [new FieldDef("Item", FieldKind.Text, Required: true)]))]);
                legacy.Commit([DataOp.Insert("Compras", new Dictionary<string, object?> { ["Item"] = "Caneta" }, id: "r1")]);
            }
            Assert.Null(Enable(rig));
            rig.View.ShowTypedData();
            Dispatcher.UIThread.RunJobs();
            var panel = rig.View.TypedDataPanel!;
            Assert.True(await SyncWait(() => rig.Remote.RecordsOf(TxType) == 1 && panel.SyncText == TypedDataPanel.LocalText), panel.SyncText);

            rig.Remote.OfflineFailure = webException
                ? () => new System.Net.WebException("unexpected end of stream", new IOException("unexpected end of stream"))
                : () => new PlatformHttpFailure("unexpected end of stream");
            rig.Remote.Offline = true;
            FieldNamed(panel, "Novo Item").Text = "Borracha";
            ClickButtonWithText(panel, "Adicionar linha");
            Assert.Null(panel.Table.Error);
            // the connection is said lost (WebException) or the failure is said (unknown), and the worker keeps trying on its own
            Assert.True(await SyncWait(() => webException ? rig.View.SyncStatus.Offline : rig.View.SyncStatus.Phase == NoteSyncPhase.Error, 3000), rig.View.SyncStatus.ToString());
            if (webException) Assert.NotEqual(NoteSyncPhase.Error, rig.View.SyncStatus.Phase);
            Assert.Equal(1, rig.Remote.RecordsOf(TxType));
            Assert.Equal("1 alteração esperando para ir aos outros aparelhos.", panel.SyncText);

            // the server is back; nobody touches the app
            rig.Remote.Offline = false;
            Assert.True(await SyncWait(() => rig.Remote.RecordsOf(TxType) == 2 && panel.SyncText == TypedDataPanel.LocalText, 10000), panel.SyncText + " | " + rig.View.SyncStatus);
            Assert.NotEqual(NoteSyncPhase.Error, rig.View.SyncStatus.Phase);
            return true;
        }
        finally
        {
            MainView.TypedDataFolder = previousRoot;
            try { Directory.Delete(typedRoot, true); } catch (IOException) { }
        }
    }, CancellationToken.None));

    /// <summary>Stands for a platform HTTP handler's own network exception: not an IOException, not an HttpRequestException.</summary>
    private sealed class PlatformHttpFailure(string message) : Exception(message);
}
