using System.Text.Json.Nodes;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Prova A (#1107), typed data: two Numa devices keep a typed table (ADR-0055) in app-private storage and converge through the real
/// eco-sync server over HTTP, using the generic record face of wire v1 (record type <c>numa.data.tx</c>), offline first, with refusals
/// decided by the server's order the same way on every device and kept visible.
/// </summary>
public sealed class TypedDataOverHttpTests : IAsyncDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("numa-typed-http-").FullName;
    private readonly List<TestHost> _hosts = [];
    private readonly List<IDisposable> _open = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var d in _open) d.Dispose();
        foreach (var h in _hosts) await h.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => throw new HttpRequestException("sem rede");
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw new HttpRequestException("sem rede");
    }

    private async Task<TestHost> HostAsync(long maxBody = 1024 * 1024)
    {
        var host = await TestHost.StartAsync(maxBody);
        _hosts.Add(host);
        return host;
    }

    private SyncedTypedDataStore Open(string name)
    {
        var s = SyncedTypedDataStore.Open(Path.Combine(_dir, name));
        _open.Add(s);
        return s;
    }

    /// <summary>Delivers the first push to the server, then drops its answer: the server has it, the device does not know.</summary>
    private sealed class LoseFirstAnswer() : DelegatingHandler(new SocketsHttpHandler())
    {
        private int _lost;
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = base.Send(request, cancellationToken);
            return Lose(request, response);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Lose(request, await base.SendAsync(request, cancellationToken));  // the transport may use either path (Android only has SendAsync)

        private HttpResponseMessage Lose(HttpRequestMessage request, HttpResponseMessage response)
        {
            if (request.Method == HttpMethod.Post && Interlocked.Exchange(ref _lost, 1) == 0) { response.Dispose(); throw new HttpRequestException("resposta perdida"); }
            return response;
        }
    }

    /// <summary>The name the app gives a server and space (the store keeps only its hash).</summary>
    private const string SpaceA = "http://servidor-de-teste/|space-a";

    /// <summary>Counts every call, to prove that a sync for another space never reaches the network.</summary>
    private sealed class Counting(ISyncRecordAuthority inner) : ISyncRecordAuthority
    {
        public int Calls;
        public long MaxBodyBytes() { Calls++; return inner.MaxBodyBytes(); }
        public RecordPushResult PushRecord(RecordPush push) { Calls++; return inner.PushRecord(push); }
        public RecordPage PullRecords(string recordType, string? cursor, int limit) { Calls++; return inner.PullRecords(recordType, cursor, limit); }
    }

    private static HttpSyncAuthority Online(TestHost host) => new(host.NewClient(), "space-a", () => TestHost.TokenA);
    private static HttpSyncAuthority Offline() => new(new HttpClient(new NoNetwork()) { BaseAddress = new Uri("http://127.0.0.1:9/") }, "space-a", () => TestHost.TokenA);

    private static readonly TypeDef Produto = new("Produto", 1,
    [
        new FieldDef("codigo", FieldKind.Text, Required: true, Unique: true),
        new FieldDef("preco", FieldKind.Number),
        new FieldDef("quantidade", FieldKind.Number),
    ]);

    private static Dictionary<string, object?> V(params (string K, object? V)[] kv) => kv.ToDictionary(x => x.K, x => x.V);

    /// <summary>The whole data without the local log counter: equal text means the two devices hold the same data and revisions.</summary>
    private static string Canon(ITypedDataStore s)
    {
        var o = JsonNode.Parse(s.ExportCanonical())!.AsObject();
        o.Remove("seq");
        return o.ToJsonString();
    }

    private static double Num(ITypedDataStore s, string id, string field) => s.Get("Produto", id)!.Values[field]!.GetValue<double>();

    private static void Ok(TypedSyncSummary r)
    {
        Assert.False(r.Interrupted, r.Error);
        Assert.Equal(0, r.Pending);
    }

    [Fact]
    public async Task OfflineEditsOnOneDevice_ArriveOnTheOther_AsTheSameTypedTable()
    {
        var host = await HostAsync();
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto)]);
        a.Commit([DataOp.Insert("Produto", V(("codigo", "cafe"), ("preco", 10.0), ("quantidade", 3.0)), id: "p1"),
                  DataOp.Insert("Produto", V(("codigo", "cha"), ("preco", 7.5), ("quantidade", 1.0)), id: "p2")]);

        var down = a.Sync(Offline(), SpaceA);
        Assert.True(down.Interrupted);
        Assert.Equal(2, a.PendingCount);                          // nothing lost while offline

        Ok(a.Sync(Online(host), SpaceA));
        var b = Open("B");
        Assert.Null(b.GetType("Produto"));
        var pulled = b.Sync(Online(host), SpaceA);
        Ok(pulled);
        Assert.Equal(2, pulled.Applied);
        Assert.Equal(10.0, Num(b, "p1", "preco"));
        Assert.Equal(Canon(a), Canon(b));

        // the way back: an edit made on B reaches A
        b.Commit([DataOp.Update("Produto", "p2", b.Get("Produto", "p2")!.Revision, V(("quantidade", 4.0)))]);
        Ok(b.Sync(Online(host), SpaceA));
        Ok(a.Sync(Online(host), SpaceA));
        Assert.Equal(4.0, Num(a, "p2", "quantidade"));
        Assert.Equal(Canon(a), Canon(b));
        Assert.Empty(a.Notices);
        Assert.Empty(b.Notices);
    }

    [Fact]
    public async Task ConcurrentEditsOfDifferentFields_Merge_OnBothDevices()
    {
        var host = await HostAsync();
        var (a, b) = TwoWithOneRow(host);
        a.Commit([DataOp.Update("Produto", "p1", 1, V(("preco", 12.0)))]);
        b.Commit([DataOp.Update("Produto", "p1", 1, V(("quantidade", 9.0)))]);

        Ok(a.Sync(Online(host), SpaceA));
        Ok(b.Sync(Online(host), SpaceA));
        Ok(a.Sync(Online(host), SpaceA));

        foreach (var s in new[] { a, b })
        {
            Assert.Equal(12.0, Num(s, "p1", "preco"));
            Assert.Equal(9.0, Num(s, "p1", "quantidade"));
        }
        Assert.Equal(Canon(a), Canon(b));
        Assert.Empty(a.Notices);
        Assert.Empty(b.Notices);
    }

    [Fact]
    public async Task ConcurrentEditsOfTheSameField_AreDecidedByTheServerOrder_AndTheRefusalIsVisibleOnBothDevices()
    {
        var host = await HostAsync();
        var (a, b) = TwoWithOneRow(host);
        a.Commit([DataOp.Update("Produto", "p1", 1, V(("preco", 20.0)))]);
        var lost = new[] { DataOp.Update("Produto", "p1", 1, V(("preco", 30.0))) };
        b.Commit(lost);
        Assert.Equal(30.0, Num(b, "p1", "preco"));                // offline, B sees its own edit

        Ok(a.Sync(Online(host), SpaceA));                                 // A reaches the server first
        var rb = b.Sync(Online(host), SpaceA);
        Ok(rb);
        Assert.Equal(1, rb.Rejected);
        Ok(a.Sync(Online(host), SpaceA));

        Assert.Equal(20.0, Num(a, "p1", "preco"));
        Assert.Equal(20.0, Num(b, "p1", "preco"));
        Assert.Equal(Canon(a), Canon(b));
        var txId = SyncedTypedDataStore.TxId(lost);
        foreach (var s in new[] { a, b })
        {
            var n = Assert.Single(s.Notices);
            Assert.Equal(txId, n.TxId);
            Assert.Equal("conflict", n.Code);
            Assert.Contains("30", n.Message);                     // the value that did not win is named, never lost in silence
        }
    }

    [Fact]
    public async Task TheSameUniqueValueCreatedOfflineOnTwoDevices_KeepsOneRecord_TheSameOnBoth()
    {
        var host = await HostAsync();
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto)]);
        Ok(a.Sync(Online(host), SpaceA));
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));

        a.Commit([DataOp.Insert("Produto", V(("codigo", "pao"), ("preco", 1.0)), id: "a1")]);
        b.Commit([DataOp.Insert("Produto", V(("codigo", "pao"), ("preco", 2.0)), id: "b1")]);
        Ok(b.Sync(Online(host), SpaceA));
        Ok(a.Sync(Online(host), SpaceA));
        Ok(b.Sync(Online(host), SpaceA));

        foreach (var s in new[] { a, b })
        {
            var only = Assert.Single(s.List("Produto"));
            Assert.Equal("b1", only.Id);
            Assert.Equal("constraint", Assert.Single(s.Notices).Code);
        }
        Assert.Equal(Canon(a), Canon(b));
    }

    [Fact]
    public async Task PendingTransactions_SurviveAClosedApp_AndAreSentOnTheNextSync()
    {
        var host = await HostAsync();
        var dir = Path.Combine(_dir, "A");
        using (var a = SyncedTypedDataStore.Open(dir))
        {
            a.Commit([DataOp.CreateType(Produto)]);
            a.Commit([DataOp.Insert("Produto", V(("codigo", "sal"), ("preco", 3.0)), id: "s1")]);
            Assert.True(a.Sync(Offline(), SpaceA).Interrupted);
        }
        var again = Open("A");
        Assert.Equal(2, again.PendingCount);
        Assert.Equal(3.0, Num(again, "s1", "preco"));            // the app reopened offline and the table is there
        Ok(again.Sync(Online(host), SpaceA));
        Ok(again.Sync(Online(host), SpaceA));                             // a second sync is a no-op, never a second write

        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Equal(3.0, Num(b, "s1", "preco"));
        Assert.Single(b.List("Produto"));
        Assert.Equal(Canon(again), Canon(b));
    }

    [Fact]
    public async Task ARefusedLocalTransaction_IsNeverJournaled_NorSent()
    {
        var host = await HostAsync();
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto)]);
        var e = Assert.Throws<DataStoreException>(() => a.Commit([DataOp.Insert("Produto", V(("preco", 1.0)))]));  // required 'codigo' missing
        Assert.Contains(e.Code, new[] { DataErrorCode.Constraint, DataErrorCode.Invalid });
        Assert.Equal(1, a.PendingCount);
        Ok(a.Sync(Online(host), SpaceA));
        var b = Open("B");
        Assert.Equal(1, b.Sync(Online(host), SpaceA).Pulled);
    }

    [Fact]
    public async Task ASendWhoseAnswerWasLost_IsSentAgain_AndTheRowExistsOnce()
    {
        var host = await HostAsync();
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto), DataOp.Insert("Produto", V(("codigo", "mel"), ("preco", 5.0)), id: "m1")]);
        var lossy = new HttpSyncAuthority(new HttpClient(new LoseFirstAnswer()) { BaseAddress = host.BaseAddress }, "space-a", () => TestHost.TokenA);
        Assert.True(a.Sync(lossy, SpaceA).Interrupted);                   // the server stored it; A did not hear back
        Assert.Equal(1, a.PendingCount);
        Ok(a.Sync(Online(host), SpaceA));                                 // sent again: a duplicate, never a second record
        Assert.Single(a.List("Produto"));

        var b = Open("B");
        var r = b.Sync(Online(host), SpaceA);
        Ok(r);
        Assert.Equal(1, r.Pulled);
        Assert.Single(b.List("Produto"));
        Assert.Equal(Canon(a), Canon(b));
    }

    [Fact]
    public async Task ADestinationThatCrashedBeforeSavingItsPlace_ReappliesNothing_AndKeepsItsStateAfterReopening()
    {
        var host = await HostAsync();
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto)]);
        a.Commit([DataOp.Insert("Produto", V(("codigo", "ovo"), ("preco", 1.5)), id: "o1"), DataOp.Insert("Produto", V(("codigo", "leite"), ("preco", 4.0)), id: "l1")]);
        Ok(a.Sync(Online(host), SpaceA));

        var dirB = Path.Combine(_dir, "B");
        var journal = Path.Combine(dirB, "sync.json");
        string before;
        using (var b = SyncedTypedDataStore.Open(dirB))
        {
            before = File.ReadAllText(journal);                    // the place in the stream before pulling
            Ok(b.Sync(Online(host), SpaceA));
            Assert.Equal(2, b.List("Produto").Count);
        }
        File.WriteAllText(journal, before);                        // as if the device died after applying but before saving its place

        var reopened = Open("B");
        Assert.Equal(2, reopened.List("Produto").Count);           // the data is there after reopening, before any network
        var again = reopened.Sync(Online(host), SpaceA);
        Ok(again);
        Assert.Equal(2, again.Pulled);                             // the same transactions came again...
        Assert.Equal(0, again.Applied);                            // ...and changed nothing
        Assert.Equal(2, reopened.List("Produto").Count);
        Assert.Equal(Canon(a), Canon(reopened));
        Assert.Empty(reopened.Notices);
    }

    [Fact]
    public async Task ATableKeptOnlyOnThisDevice_IsBroughtIntoSyncOnce_AndReachesTheOtherDevice()
    {
        var host = await HostAsync();
        var oldDir = Path.Combine(_dir, "local-only");
        using (var local = FileTypedDataStore.Open(oldDir))
        {
            local.Commit([DataOp.CreateType(Produto)]);
            local.Commit([DataOp.Insert("Produto", V(("codigo", "arroz"), ("preco", 6.0)), id: "r1")]);
            local.Commit([DataOp.Update("Produto", "r1", 1, V(("preco", 6.5)))]);
        }
        var a = Open("A");
        using (var local = FileTypedDataStore.Open(oldDir))
        {
            Assert.Equal(1, a.Adopt(local));
            Assert.Equal(0, a.Adopt(local));                      // once: a store that already has data adopts nothing
        }
        Assert.Equal(6.5, Num(a, "r1", "preco"));
        Ok(a.Sync(Online(host), SpaceA));
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Equal(6.5, Num(b, "r1", "preco"));
        Assert.Equal(Canon(a), Canon(b));
        using var untouched = FileTypedDataStore.Open(oldDir);
        Assert.Equal(6.5, untouched.Get("Produto", "r1")!.Values["preco"]!.GetValue<double>());   // the old files stay as they were
    }

    [Fact]
    public async Task AJournalThatCannotBeWritten_LeavesNoChange_NothingToSend_AndALaterRetryWritesOnce()
    {
        var host = await HostAsync();
        var dir = Path.Combine(_dir, "A");
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto)]);
        Ok(a.Sync(Online(host), SpaceA));
        var journal = Path.Combine(dir, "sync.json");
        var onDisk = File.ReadAllText(journal);

        var blocker = Path.Combine(dir, "sync.json.partial");
        Directory.CreateDirectory(blocker);                        // controlled I/O failure: the journal's temporary file cannot be created
        var insert = DataOp.Insert("Produto", V(("codigo", "pao"), ("preco", 2.0)), id: "x1");
        Assert.ThrowsAny<Exception>(() => a.Commit([insert]));
        Assert.Equal(0, a.PendingCount);                            // no phantom pending transaction...
        Assert.Empty(a.List("Produto"));                            // ...no local change...
        Assert.Equal(onDisk, File.ReadAllText(journal));           // ...and the journal on disk is the one before
        Directory.Delete(blocker);

        Ok(a.Sync(Online(host), SpaceA));                           // nothing to send
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Empty(b.List("Produto"));                            // no remote change

        a.Commit([insert]);                                         // the explicit retry
        Ok(a.Sync(Online(host), SpaceA));
        Ok(a.Sync(Online(host), SpaceA));
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Single(b.List("Produto"));                           // written exactly once
        Assert.Equal(Canon(a), Canon(b));
    }

    [Fact]
    public async Task AFirstBindingThatCannotBeWritten_SendsNothing_EvenOnARetryInTheSameSession_AndIsNotRemembered()
    {
        var host = await HostAsync();
        var dir = Path.Combine(_dir, "A");
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto), DataOp.Insert("Produto", V(("codigo", "sal"), ("preco", 3.0)), id: "s1")]);

        var blocker = Path.Combine(dir, "sync.json.partial");
        Directory.CreateDirectory(blocker);                        // controlled I/O failure while the store is bound for the first time
        var net = new Counting(Online(host));
        for (var attempt = 0; attempt < 2; attempt++)               // the first try and a retry in the same session
        {
            var r = a.Sync(net, SpaceA);
            Assert.True(r.Interrupted);
            Assert.False(r.OtherSpace);
            Assert.Equal(0, net.Calls);                             // not one request without a binding on disk
            Assert.Equal(1, a.PendingCount);
        }
        Directory.Delete(blocker);

        // the failed binding was not kept in memory: the store is still free and binds to the first space that syncs with it
        const string spaceB = "http://servidor-de-teste/|space-b";
        Ok(a.Sync(Online(host), spaceB));
        Assert.False(a.BoundToOtherSpace);
        Assert.Equal(0, a.PendingCount);
        a.Dispose();
        var reopened = Open("A");
        Assert.True(reopened.Sync(new Counting(Online(host)), SpaceA).OtherSpace);   // and that binding is the durable one
    }

    [Fact]
    public async Task ARefusedChangeLeftInTheJournalByADoubleFailure_IsDroppedWithANotice_OnReopening_AndNeverSent()
    {
        var host = await HostAsync();
        var dir = Path.Combine(_dir, "A");
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto), DataOp.Insert("Produto", V(("codigo", "pao"), ("preco", 2.0)), id: "p1")]);
        a.Dispose();

        // The state that a crash leaves after a double failure: the journal kept a transaction that the store refused
        // (the same unique code as p1), because the journal could not write the undo either.
        var journal = Path.Combine(dir, "sync.json");
        var j = JsonNode.Parse(File.ReadAllText(journal))!.AsObject();
        j["pending"]!.AsArray().Add(new JsonObject
        {
            ["txId"] = "tx-recusada-nao-desfeita", ["pushed"] = false, ["splittable"] = false,
            ["ops"] = new JsonArray(new JsonObject
            {
                ["opId"] = "op-recusada", ["kind"] = "Insert", ["type"] = "Produto", ["id"] = "p2",
                ["values"] = new JsonObject { ["codigo"] = "pao", ["preco"] = 3.0 },
            }),
        });
        File.WriteAllText(journal, j.ToJsonString());

        var reopened = Open("A");
        Assert.Equal(1, reopened.PendingCount);                                       // only the change that applies
        Assert.Contains(reopened.Notices, n => n.TxId == "tx-recusada-nao-desfeita"); // the refused one is visible, never silent
        Assert.Single(reopened.List("Produto"));
        var onDisk = JsonNode.Parse(File.ReadAllText(journal))!["pending"]!.AsArray();
        Assert.DoesNotContain(onDisk, p => p!["txId"]!.GetValue<string>() == "tx-recusada-nao-desfeita");   // and the journal no longer holds it

        Ok(reopened.Sync(Online(host), SpaceA));
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Single(b.List("Produto"));
        Assert.Equal(2.0, Num(b, "p1", "preco"));
        Assert.Empty(b.Notices);                                                      // nothing refused reached the server
    }

    /// <summary>Makes the next write of the table store's log fail the way a storage error does: the log can still be read, not written.</summary>
    private static void BreakTheTableStorage(SyncedTypedDataStore s, string store = "_working")
    {
        const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var working = typeof(SyncedTypedDataStore).GetField(store, Private)!.GetValue(s)!;
        var field = working.GetType().GetField("_log", Private)!;
        var log = (FileStream)field.GetValue(working)!;
        var path = log.Name;
        log.Dispose();
        var readOnly = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        readOnly.Seek(0, SeekOrigin.End);
        field.SetValue(working, readOnly);
    }

    [Fact]
    public async Task AValidChangeHitByAStorageFailure_IsKeptAndSaidSo_ThenAppliedAndSentOnce()
    {
        var host = await HostAsync();
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto)]);
        Ok(a.Sync(Online(host), SpaceA));
        var asked = 0;
        a.Committed += () => asked++;

        BreakTheTableStorage(a);
        var e = Assert.Throws<TypedChangeKeptException>(() => a.Commit([DataOp.Insert("Produto", V(("codigo", "cha"), ("preco", 7.0)), id: "c1")]));
        Assert.Equal(DataErrorCode.Io, e.Code);
        Assert.Contains("ficou guardada", e.Message);           // the screen is told the change is kept, not that it failed
        Assert.Equal(1, a.PendingCount);                         // the intent is not swallowed
        Assert.Equal(1, asked);                                  // and a sync is asked for

        Ok(a.Sync(Online(host), SpaceA));                        // storage works again: applied here and sent
        Assert.Equal(7.0, Num(a, "c1", "preco"));
        Ok(a.Sync(Online(host), SpaceA));
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Single(b.List("Produto"));
        Assert.Equal(Canon(a), Canon(b));
    }

    [Fact]
    public async Task AValidChangeHitByAStorageFailure_AndThenACrash_IsAppliedOnReopening_AsTheScreenWasTold()
    {
        var host = await HostAsync();
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto)]);
        BreakTheTableStorage(a);
        Assert.Throws<TypedChangeKeptException>(() => a.Commit([DataOp.Insert("Produto", V(("codigo", "cafe"), ("preco", 9.0)), id: "k1")]));
        a.Dispose();                                             // no sync before the app goes away

        var reopened = Open("A");
        Assert.Equal(9.0, Num(reopened, "k1", "preco"));          // kept, as promised: neither lost nor a surprise
        Assert.Equal(2, reopened.PendingCount);
        Assert.Empty(reopened.Notices);
        Ok(reopened.Sync(Online(host), SpaceA));
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Equal(Canon(reopened), Canon(b));
    }

    /// <summary>Runs <paramref name="before"/> just before the second page is asked for.</summary>
    private sealed class BeforeSecondPage(ISyncRecordAuthority inner, Action before) : ISyncRecordAuthority
    {
        private int _pulls;
        public long MaxBodyBytes() => inner.MaxBodyBytes();
        public RecordPushResult PushRecord(RecordPush push) => inner.PushRecord(push);
        public RecordPage PullRecords(string recordType, string? cursor, int limit)
        {
            if (++_pulls == 2) before();
            return inner.PullRecords(recordType, cursor, limit);
        }
    }

    [Fact]
    public async Task AReceivedTransactionThatThisDeviceCannotStore_IsNotSkipped_AndArrivesOnceWhenTheStorageWorks()
    {
        var host = await HostAsync();
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto), DataOp.Insert("Produto", V(("codigo", "arroz"), ("preco", 6.0)), id: "r1")]);
        a.Commit([DataOp.Insert("Produto", V(("codigo", "feijao"), ("preco", 8.0)), id: "f1")]);
        Ok(a.Sync(Online(host), SpaceA));

        var b = Open("B");
        var r = b.Sync(new BeforeSecondPage(Online(host), () => BreakTheTableStorage(b, "_confirmed")), SpaceA, pageSize: 1);
        Assert.True(r.Interrupted);                               // the second transaction could not be stored here
        Assert.Empty(b.Notices);                                  // a storage failure is never noted as a refusal
        Assert.True(b.Sync(Online(host), SpaceA).Interrupted);   // still failing in this session: stopped again at the same place
        Assert.Empty(b.Notices);
        Assert.Null(b.Get("Produto", "f1"));
        b.Dispose();

        var reopened = Open("B");                                 // the storage works again
        var after = reopened.Sync(Online(host), SpaceA);
        Ok(after);
        Assert.Equal(1, after.Pulled);                            // only the one that was not stored: the first is not received again
        Assert.Equal(2, reopened.List("Produto").Count);
        Assert.Equal(8.0, Num(reopened, "f1", "preco"));
        Assert.Equal(Canon(a), Canon(reopened));
    }

    [Fact]
    public async Task PendingTransactionsOfOneSpace_AreNeverSentToAnother_AndStillGoToTheirOwn()
    {
        var host = await HostAsync();
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto)]);
        Ok(a.Sync(Online(host), SpaceA));                           // the store now belongs to space A
        a.Commit([DataOp.Insert("Produto", V(("codigo", "uva"), ("preco", 9.0)), id: "u1")]);

        var other = new Counting(Online(host));
        var r = a.Sync(other, "http://servidor-de-teste/|space-b");
        Assert.True(r.OtherSpace);
        Assert.False(r.Interrupted);
        Assert.Equal(0, other.Calls);                               // not one request
        Assert.Equal(1, a.PendingCount);                            // the pending transaction stays in its space
        Assert.True(a.BoundToOtherSpace);
        a.Dispose();

        var reopened = Open("A");                                   // the binding survives a closed app
        var again = new Counting(Online(host));
        Assert.True(reopened.Sync(again, "http://outro-servidor/|space-a").OtherSpace);
        Assert.Equal(0, again.Calls);
        Assert.Equal(1, reopened.PendingCount);

        Ok(reopened.Sync(Online(host), SpaceA));                    // back to its own space: sent there
        Assert.False(reopened.BoundToOtherSpace);
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Equal(9.0, Num(b, "u1", "preco"));
    }

    [Fact]
    public async Task ATableKeptOnlyOnThisDevice_AdoptedOffline_SurvivesReopening_AndIsImportedOnce()
    {
        var host = await HostAsync();
        var oldDir = Path.Combine(_dir, "local-only");
        using (var local = FileTypedDataStore.Open(oldDir))
        {
            local.Commit([DataOp.CreateType(Produto)]);
            local.Commit([DataOp.Insert("Produto", V(("codigo", "feijao"), ("preco", 8.0)), id: "f1")]);
        }
        var original = Directory.GetFiles(oldDir).Where(f => !f.EndsWith("data.lock")).ToDictionary(f => Path.GetFileName(f), File.ReadAllText);
        var dir = Path.Combine(_dir, "A");
        using (var a = SyncedTypedDataStore.Open(dir))
        using (var local = FileTypedDataStore.Open(oldDir))
        {
            Assert.Equal(1, a.Adopt(local));
            Assert.True(a.Sync(Offline(), SpaceA).Interrupted);    // offline: nothing sent yet
        }
        var reopened = Open("A");
        Assert.Equal(8.0, Num(reopened, "f1", "preco"));            // the table is there after reopening, offline
        using (var local = FileTypedDataStore.Open(oldDir))
            Assert.Equal(0, reopened.Adopt(local));                 // not imported a second time
        Ok(reopened.Sync(Online(host), SpaceA));
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Single(b.List("Produto"));
        Assert.Equal(Canon(reopened), Canon(b));
        foreach (var (name, text) in original)
            Assert.Equal(text, File.ReadAllText(Path.Combine(oldDir, name)));   // the original files are byte for byte the same
    }

    [Fact]
    public async Task AnAdoptedTableAboveTheServerLimit_GoesInParts_AndARecordTooBigToSendStaysVisibleHere()
    {
        var host = await HostAsync(maxBody: 8192);
        var oldDir = Path.Combine(_dir, "local-only");
        var nota = new TypeDef("Nota", 1, [new FieldDef("titulo", FieldKind.Text, Required: true), new FieldDef("texto", FieldKind.Text)]);
        using (var local = FileTypedDataStore.Open(oldDir))
        {
            local.Commit([DataOp.CreateType(nota)]);
            for (var i = 0; i < 60; i++)
                local.Commit([DataOp.Insert("Nota", V(("titulo", "n" + i), ("texto", new string('x', 300))), id: "n" + i.ToString("D2"))]);
            local.Commit([DataOp.Insert("Nota", V(("titulo", "grande"), ("texto", new string('y', 10_000))), id: "zz-grande")]);
        }
        var a = Open("A");
        using (var local = FileTypedDataStore.Open(oldDir)) Assert.Equal(61, a.Adopt(local));

        var r = a.Sync(Online(host), SpaceA);
        Assert.False(r.Interrupted, r.Error);
        Assert.Equal(1, r.Pending);                                  // only the record bigger than the limit stays unsent
        Assert.Equal("too-large", Assert.Single(a.Notices).Code);
        Assert.Equal(61, a.List("Nota").Count);   // nothing disappeared on this device
        Assert.True(a.Sync(Online(host), SpaceA).Pending == 1);       // a second sync neither sends it nor drops it
        Assert.Single(a.Notices);

        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Equal(60, b.List("Nota").Count);                      // every other record arrived, each once
        Assert.Null(b.Get("Nota", "zz-grande"));
        Assert.Empty(b.Notices);

        a.Dispose();
        var reopened = Open("A");
        Assert.Equal(61, reopened.List("Nota").Count);               // still there after reopening, still waiting
        Assert.Equal(1, reopened.PendingCount);
    }

    [Fact]
    public async Task AdoptedRecordsThatPointToRecordsListedAfterThem_KeepReferencesAndFormulas_AfterReopening()
    {
        var host = await HostAsync();
        var oldDir = Path.Combine(_dir, "local-only");
        var categoria = new TypeDef("Categoria", 1, [new FieldDef("nome", FieldKind.Text, Required: true), new FieldDef("pai", FieldKind.Reference, RefType: "Categoria")]);
        var item = new TypeDef("Item", 1,
        [
            new FieldDef("nome", FieldKind.Text, Required: true), new FieldDef("categoria", FieldKind.Reference, Required: true, RefType: "Categoria"),
            new FieldDef("preco", FieldKind.Number), new FieldDef("qtd", FieldKind.Number), new FieldDef("total", FieldKind.Derived, Expression: "preco * qtd"),
        ]);
        using (var local = FileTypedDataStore.Open(oldDir))
        {
            local.Commit([DataOp.CreateType(categoria), DataOp.CreateType(item)]);
            local.Commit([DataOp.Insert("Categoria", V(("nome", "raiz")), id: "z-pai")]);
            local.Commit([DataOp.Insert("Categoria", V(("nome", "folha"), ("pai", "z-pai")), id: "a-filho")]);        // the child's id sorts first
            local.Commit([DataOp.Insert("Item", V(("nome", "cafe"), ("categoria", "a-filho"), ("preco", 4.0), ("qtd", 3.0)), id: "a-item")]);
            local.Commit([DataOp.Insert("Categoria", V(("nome", "c1")), id: "c1")]);                                   // a cycle: c1 -> c2 -> c1
            local.Commit([DataOp.Insert("Categoria", V(("nome", "c2"), ("pai", "c1")), id: "c2")]);
            local.Commit([DataOp.Update("Categoria", "c1", 1, V(("pai", "c2")))]);
        }
        var dir = Path.Combine(_dir, "A");
        using (var a = SyncedTypedDataStore.Open(dir))
        using (var local = FileTypedDataStore.Open(oldDir))
            Assert.Equal(5, a.Adopt(local));

        static void Check(ITypedDataStore s)
        {
            string Ref(string type, string id, string field) => s.Get(type, id)!.Values[field]!.GetValue<string>();
            Assert.Equal("z-pai", Ref("Categoria", "a-filho", "pai"));
            Assert.Equal("a-filho", Ref("Item", "a-item", "categoria"));
            Assert.Equal("c2", Ref("Categoria", "c1", "pai"));
            Assert.Equal("c1", Ref("Categoria", "c2", "pai"));
            Assert.Equal(12.0, s.Get("Item", "a-item")!.Values["total"]!.GetValue<double>());
            Assert.All(new[] { ("Categoria", "z-pai"), ("Categoria", "a-filho"), ("Item", "a-item") }, k => Assert.Equal(1, s.Get(k.Item1, k.Item2)!.Revision));
            Assert.Equal(3, s.Get("Categoria", "c1")!.Revision + s.Get("Categoria", "c2")!.Revision);   // one of the cycle got its reference by a later update
        }
        var reopened = Open("A");
        Check(reopened);
        Ok(reopened.Sync(Online(host), SpaceA));
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Check(b);
        Assert.Equal(Canon(reopened), Canon(b));
        Assert.Empty(b.Notices);
    }

    /// <summary>Two types that point at each other (the second reference added by a migration) and records in a cycle too.</summary>
    private static void WriteTablesInACycle(string oldDir)
    {
        using var local = FileTypedDataStore.Open(oldDir);
        // Equipe -> Pessoa exists first; Pessoa -> Equipe comes later by a migration, closing a cycle between the two types
        local.Commit([DataOp.CreateType(new TypeDef("Pessoa", 1, [new FieldDef("nome", FieldKind.Text, Required: true), new FieldDef("bio", FieldKind.Text)]))]);
        local.Commit([DataOp.CreateType(new TypeDef("Equipe", 1,
            [new FieldDef("nome", FieldKind.Text, Required: true), new FieldDef("lider", FieldKind.Reference, RefType: "Pessoa"), new FieldDef("cor", FieldKind.Text)]))]);
        local.Commit([DataOp.Migrate("Pessoa", 1, [new MigrationStep(MigrationKind.AddField, new FieldDef("equipe", FieldKind.Reference, RefType: "Equipe"))])]);
        local.Commit([DataOp.Insert("Equipe", V(("nome", "azul"), ("cor", "#00f")), id: "e1")]);
        for (var i = 0; i < 40; i++)
            local.Commit([DataOp.Insert("Pessoa", V(("nome", "p" + i), ("bio", new string('x', 300)), ("equipe", "e1")), id: "p" + i.ToString("D2"))]);
        local.Commit([DataOp.Update("Equipe", "e1", 1, V(("lider", "p07")))]);                     // records in a cycle too: e1 -> p07 -> e1
    }

    private static void CheckTablesInACycle(ITypedDataStore s)
    {
        Assert.Equal("p07", s.Get("Equipe", "e1")!.Values["lider"]!.GetValue<string>());
        Assert.Equal("#00f", s.Get("Equipe", "e1")!.Values["cor"]!.GetValue<string>());
        Assert.Equal(["e1"], s.List("Equipe").Select(e => e.Id));
        Assert.Equal(Enumerable.Range(0, 40).Select(i => "p" + i.ToString("D2")), s.List("Pessoa").Select(p => p.Id).Order(StringComparer.Ordinal));
        Assert.All(s.List("Pessoa"), p => Assert.Equal("e1", p.Values["equipe"]!.GetValue<string>()));
        // every field comes back; a field added after the cycle was closed goes to the end of its type
        Assert.Equal(["nome", "cor", "lider"], s.Types.Single(t => t.Name == "Equipe").Fields.Select(f => f.Name));
        Assert.Equal(["nome", "bio", "equipe"], s.Types.Single(t => t.Name == "Pessoa").Fields.Select(f => f.Name));
    }

    [Fact]
    public async Task TypesThatPointAtEachOther_MadeByAMigration_AreAdoptedInParts_WithEveryReference_AfterReopening()
    {
        var host = await HostAsync(maxBody: 8192);
        var oldDir = Path.Combine(_dir, "local-only");
        WriteTablesInACycle(oldDir);
        var dir = Path.Combine(_dir, "A");
        using (var a = SyncedTypedDataStore.Open(dir))
        using (var local = FileTypedDataStore.Open(oldDir))
            Assert.Equal(41, a.Adopt(local));                                                  // before this change: the adoption failed

        var reopened = Open("A");
        CheckTablesInACycle(reopened);
        var r = reopened.Sync(Online(host), SpaceA);
        Assert.False(r.Interrupted, r.Error);
        Assert.Equal(0, r.Pending);
        Assert.True(r.Pushed > 1, "the adoption should have gone in parts under the 8 KiB limit");
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        CheckTablesInACycle(b);
        Assert.Equal(Canon(reopened), Canon(b));
        Assert.Empty(b.Notices);
        Assert.Empty(reopened.Notices);
    }

    /// <summary>Lets <paramref name="n"/> sends through, then the network fails.</summary>
    private sealed class NetworkFailsAfter(ISyncRecordAuthority inner, int n) : ISyncRecordAuthority
    {
        private int _sent;
        public long MaxBodyBytes() => inner.MaxBodyBytes();
        public RecordPushResult PushRecord(RecordPush push) =>
            ++_sent > n ? throw new HttpRequestException("rede caiu no meio da adoção") : inner.PushRecord(push);
        public RecordPage PullRecords(string recordType, string? cursor, int limit) => inner.PullRecords(recordType, cursor, limit);
    }

    [Fact]
    public async Task AnAdoptionInACycle_CutInTheMiddleOfItsParts_AndReopened_ArrivesWithTheSameIdsAndReferences_Once()
    {
        var host = await HostAsync(maxBody: 8192);
        var oldDir = Path.Combine(_dir, "local-only");
        WriteTablesInACycle(oldDir);
        var dir = Path.Combine(_dir, "A");
        int partsBefore;
        using (var a = SyncedTypedDataStore.Open(dir))
        {
            using (var local = FileTypedDataStore.Open(oldDir)) Assert.Equal(41, a.Adopt(local));
            var cut = a.Sync(new NetworkFailsAfter(Online(host), 1), SpaceA);
            Assert.True(cut.Interrupted);
            Assert.Equal(1, cut.Pushed);
            Assert.True(cut.Pending > 1, "the adoption should be in parts, with parts still unsent");
            partsBefore = cut.Pending;
        }                                                                                         // the app closes in the middle of the adoption

        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));                                                         // the other device sees only the parts that arrived
        Assert.True(b.List("Pessoa").Count < 40);

        var reopened = Open("A");
        CheckTablesInACycle(reopened);                                                            // nothing lost or doubled here while waiting
        Assert.Equal(partsBefore, reopened.PendingCount);
        using (var again = FileTypedDataStore.Open(oldDir)) Assert.Equal(0, reopened.Adopt(again));   // never adopted twice
        var r = reopened.Sync(Online(host), SpaceA);
        Assert.False(r.Interrupted, r.Error);
        Assert.Equal(partsBefore - 1, r.Pushed);                                                 // only what had not gone yet
        Assert.Equal(0, r.Pending);
        Ok(b.Sync(Online(host), SpaceA));
        CheckTablesInACycle(reopened);
        CheckTablesInACycle(b);
        Assert.Equal(Canon(reopened), Canon(b));
        Assert.Empty(b.Notices);
        Assert.Empty(reopened.Notices);
    }

    private (SyncedTypedDataStore A, SyncedTypedDataStore B) TwoWithOneRow(TestHost host)
    {
        var a = Open("A");
        a.Commit([DataOp.CreateType(Produto), DataOp.Insert("Produto", V(("codigo", "cafe"), ("preco", 10.0), ("quantidade", 3.0)), id: "p1")]);
        Ok(a.Sync(Online(host), SpaceA));
        var b = Open("B");
        Ok(b.Sync(Online(host), SpaceA));
        Assert.Equal(1, b.Get("Produto", "p1")!.Revision);
        return (a, b);
    }
}
