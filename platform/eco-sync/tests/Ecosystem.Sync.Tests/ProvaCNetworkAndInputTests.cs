using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Ecosystem.Sync.Tests;

/// <summary>Prova C, lab only: clients that misbehave on the network and inputs at the edge. Every test ends by proving the server is still healthy and wrote only what it should.</summary>
public sealed class ProvaCNetworkAndInputTests
{
    private const string A = TestHost.TokenA;

    private static async Task AssertHealthyAndEmptyAsync(TestHost h)
    {
        var (s, j) = await W.Push(h.Http, A, "space-a", W.Put("health", "health", "ok", null, type: "test.health"));
        Assert.Equal(HttpStatusCode.OK, s);
        Assert.Equal("accepted", (string)j!["outcome"]!);
        var (_, page) = await W.Pull(h.Http, A, "space-a", "?type=test.rec");
        Assert.Empty(page!["deltas"]!.AsArray());
    }

    [Fact]
    public async Task ClientDropsMidBody_ManyTimes_WritesNothing_AndServerStaysHealthy()
    {
        await using var h = await TestHost.StartAsync();
        var json = W.Put("op1", "n1", new string('a', 20000), null).ToJsonString();
        for (var i = 0; i < 40; i++)
        {
            using var c = await RawConn.ConnectAsync(h.Port);
            var req = RawConn.PushRequest(h.Port, A, "space-a", json);
            await c.SendAsync(req[..(req.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4 + 100 + i * 300)]); // headers plus part of the body, then the socket dies
        }
        await Task.Delay(300, TestContext.Current.CancellationToken);
        await AssertHealthyAndEmptyAsync(h);
        Invariants.Check(h.DbPath);
    }

    [Fact]
    public async Task TruncatedJson_WithMatchingLength_Is400_AndWritesNothing()
    {
        await using var h = await TestHost.StartAsync();
        var full = W.Put("op1", "n1", "texto", null).ToJsonString();
        for (var cut = 1; cut < full.Length; cut += 13)
        {
            var (s, j) = await W.PushRaw(h.Http, A, "space-a", full[..cut]);
            Assert.Equal(HttpStatusCode.BadRequest, s);
            Assert.Equal("invalid_input", (string)j!["error"]!["code"]!);
        }
        await AssertHealthyAndEmptyAsync(h);
    }

    [Fact]
    public async Task SlowClient_TrickledBody_IsAccepted_AndAStalledClientDoesNotBlockOthers()
    {
        await using var h = await TestHost.StartAsync();
        using var stalled = await RawConn.ConnectAsync(h.Port); // headers promise a body that never comes
        await stalled.SendAsync(RawConn.PushRequest(h.Port, A, "space-a", "", declaredLength: 5000));

        var json = W.Put("slow", "slow1", "devagar", null).ToJsonString();
        var req = RawConn.PushRequest(h.Port, A, "space-a", json);
        var split = req.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4;
        using var slow = await RawConn.ConnectAsync(h.Port);
        await slow.SendAsync(req[..split]);
        for (var i = split; i < req.Length; i += 20) { await slow.SendAsync(req[i..Math.Min(req.Length, i + 20)]); await Task.Delay(30, TestContext.Current.CancellationToken); }

        var (s, j) = await W.Push(h.Http, A, "space-a", W.Put("fast", "fast1", "rápido", null)); // answered while the stalled socket is still open
        Assert.Equal(HttpStatusCode.OK, s);
        Assert.Equal("accepted", (string)j!["outcome"]!);
        var response = await slow.ReadAllAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(200, RawConn.StatusOf(response));
        Assert.Contains("\"accepted\"", response);
        var (_, page) = await W.Pull(h.Http, A, "space-a");
        Assert.Equal(2, page!["deltas"]!.AsArray().Count);
    }

    [Fact]
    public async Task OversizedBody_DeclaredOrChunked_IsRefusedWith413_WithoutBufferingIt()
    {
        await using var h = await TestHost.StartAsync(maxBody: 4096);
        // declared far above the limit, body never sent: answered at once
        using (var c = await RawConn.ConnectAsync(h.Port))
        {
            await c.SendAsync(RawConn.PushRequest(h.Port, A, "space-a", "", declaredLength: 1_000_000_000));
            Assert.Equal(413, RawConn.StatusOf(await c.ReadAllAsync(TimeSpan.FromSeconds(5))));
        }
        // A well-formed operation keeps JSON validation independent of the chunked request-size limit.
        using (var c = await RawConn.ConnectAsync(h.Port))
        {
            await c.SendAsync($"POST /eco-sync/v1/spaces/space-a/push HTTP/1.1\r\nHost: x\r\nAuthorization: Bearer {A}\r\nContent-Type: application/json\r\nTransfer-Encoding: chunked\r\n\r\n");
            var body = W.Put("chunked-over", "chunked-over", new string('z', 100_000), null).ToJsonString();
            for (var i = 0; i < body.Length; i += 4000)
            {
                var chunk = body.Substring(i, Math.Min(4000, body.Length - i));
                await c.SendAsync($"{System.Text.Encoding.UTF8.GetByteCount(chunk):x}\r\n{chunk}\r\n");
            }
            await c.SendAsync("0\r\n\r\n");
            Assert.Equal(413, RawConn.StatusOf(await c.ReadAllAsync(TimeSpan.FromSeconds(5))));
        }
        // exactly at the limit passes, one byte over does not
        var (ok, _) = await W.Push(h.Http, A, "space-a", W.Put("at", "at", new string('b', 4096), null));
        var (over, _) = await W.Push(h.Http, A, "space-a", W.Put("over", "over", new string('b', 4097), null));
        Assert.Equal(HttpStatusCode.OK, ok);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, over);
        // 4096 bytes made of 3-byte characters is 12288 bytes: counted in UTF-8 bytes, not chars
        var (utf, _) = await W.Push(h.Http, A, "space-a", W.Put("u8", "u8", new string('€', 4096), null));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, utf);
        var (_, page) = await W.Pull(h.Http, A, "space-a");
        Assert.Single(page!["deltas"]!.AsArray());
    }

    [Fact]
    public async Task HeaderInjection_IsNotReflected_AndMalformedAuthIsRefused()
    {
        await using var h = await TestHost.StartAsync();
        // CR/LF smuggled into the token and into the path never turn into response headers
        using (var c = await RawConn.ConnectAsync(h.Port))
        {
            await c.SendAsync($"GET /eco-sync/v1/spaces/space-a/pull HTTP/1.1\r\nHost: x\r\nAuthorization: Bearer {A}\r\nX-Smuggle: a\r\n\r\n");
            var r = await c.ReadAllAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(200, RawConn.StatusOf(r));
            Assert.DoesNotContain("X-Smuggle", r, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Server:", r, StringComparison.OrdinalIgnoreCase);
        }
        using (var c = await RawConn.ConnectAsync(h.Port))
        {
            await c.SendAsync("GET /eco-sync/v1/spaces/space-a/pull HTTP/1.1\r\nHost: x\r\nAuthorization: Bearer abc\r\nSet-Cookie: pwned=1\r\n\r\n");
            var r = await c.ReadAllAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(401, RawConn.StatusOf(r));
            Assert.DoesNotContain("pwned", r);
            Assert.DoesNotContain("abc", r[(r.IndexOf("\r\n\r\n", StringComparison.Ordinal))..]); // the token is never echoed in the body
        }
        using (var c = await RawConn.ConnectAsync(h.Port))
        {
            await c.SendAsync("GET /eco-sync/v1/spaces/space-a%0d%0aSet-Cookie:x%3D1/pull HTTP/1.1\r\nHost: x\r\nAuthorization: Bearer " + A + "\r\n\r\n");
            var r = await c.ReadAllAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(404, RawConn.StatusOf(r));
            Assert.DoesNotContain("Set-Cookie", r[..r.IndexOf("\r\n\r\n", StringComparison.Ordinal)], StringComparison.OrdinalIgnoreCase);
        }
        // raw CRLF inside a header value is a framing error for Kestrel, never a second header
        using (var c = await RawConn.ConnectAsync(h.Port))
        {
            await c.SendAsync("GET /eco-sync/v1/spaces/space-a/pull HTTP/1.1\r\nHost: x\r\nAuthorization: Bearer " + A + "\nX-Evil: 1\r\n\r\n");
            var r = await c.ReadAllAsync(TimeSpan.FromSeconds(5));
            Assert.DoesNotContain("X-Evil", r, StringComparison.OrdinalIgnoreCase);
        }
        foreach (var header in new[] { "Bearer", "Bearer ", "Basic " + A, "bearer", A, "Bearer\t" + A, "Bearer " + new string('x', 70000) })
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "eco-sync/v1/spaces/space-a/pull");
            req.Headers.TryAddWithoutValidation("Authorization", header);
            using var res = await h.Http.SendAsync(req, TestContext.Current.CancellationToken);
            Assert.True(res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.RequestHeaderFieldsTooLarge or HttpStatusCode.BadRequest, header.Length + " -> " + res.StatusCode);
        }
        await AssertHealthyAndEmptyAsync(h);
    }

    [Theory]
    [InlineData("limit=2147483647")] [InlineData("limit=99999999999999999999")] [InlineData("limit=-1")] [InlineData("limit=0")]
    [InlineData("limit=501")] [InlineData("limit=%205")] [InlineData("limit=%2B5")] [InlineData("limit=1e2")] [InlineData("limit=")]
    [InlineData("limit=5&limit=6x")] [InlineData("limit=%EF%BC%95")] [InlineData("limit=0x10")]
    public async Task PullLimit_OutsideTheContractRange_Is400(string query)
    {
        await using var h = await TestHost.StartAsync();
        var (s, j) = await W.Pull(h.Http, A, "space-a", "?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, s);
        Assert.Equal("invalid_input", (string)j!["error"]!["code"]!);
    }

    [Fact]
    public async Task PullLimit_MaxIsHonoured_AndNeverExceeded()
    {
        await using var h = await TestHost.StartAsync();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async w =>
        {
            using var http = h.NewClient();
            for (var i = 0; i < 70; i++) await W.Push(http, A, "space-a", W.Put($"o{w}-{i}", $"i{w}-{i}", "x", null, replica: "w" + w));
        }));
        var (_, page) = await W.Pull(h.Http, A, "space-a", "?limit=500");
        Assert.Equal(500, page!["deltas"]!.AsArray().Count);
        Assert.True((bool)page["hasMore"]!);
        var (_, dflt) = await W.Pull(h.Http, A, "space-a");
        Assert.Equal(100, dflt!["deltas"]!.AsArray().Count);
    }

    [Theory]
    [InlineData("c1.-1")] [InlineData("c1.abc")] [InlineData("c1.")] [InlineData("c1.1e3")] [InlineData("c2.5")] [InlineData("C1.5")]
    [InlineData("%20c1.5")] [InlineData("c1.%205")] [InlineData("c1.%2B5")] [InlineData("c1.5%20")] [InlineData("c1.99999999999999999999")]
    [InlineData("c1.0x5")] [InlineData("c1.05")] [InlineData("YzEuNQ==")] [InlineData("c1.5.6")] [InlineData("")]
    [InlineData("c1.%EF%BC%95")]
    public async Task TamperedCursor_IsRefused_NotInterpreted(string cursor)
    {
        await using var h = await TestHost.StartAsync();
        await W.Push(h.Http, A, "space-a", W.Put("op1", "n1", "um", null));
        var (s, j) = await W.Pull(h.Http, A, "space-a", "?cursor=" + cursor);
        Assert.Equal(HttpStatusCode.BadRequest, s);
        Assert.Equal("invalid_input", (string)j!["error"]!["code"]!);
        Assert.DoesNotContain("deltas", j.ToJsonString()); // an error never carries data
    }

    [Fact]
    public async Task CursorFromTheFuture_IsRefused_SoAClientAfterARestoreCannotSilentlySkipNewOps()
    {
        await using var h = await TestHost.StartAsync();
        for (var i = 1; i <= 3; i++) await W.Push(h.Http, A, "space-a", W.Put("op" + i, "n" + i, "t" + i, null));
        var (s, j) = await W.Pull(h.Http, A, "space-a", "?cursor=c1.1000");
        Assert.Equal(HttpStatusCode.BadRequest, s);
        Assert.Contains("cursor", (string)j!["error"]!["message"]!);
        // the head itself is fine, and so is an older one: replay is deterministic
        var (s3, p3) = await W.Pull(h.Http, A, "space-a", "?cursor=c1.3");
        Assert.Equal(HttpStatusCode.OK, s3); Assert.Empty(p3!["deltas"]!.AsArray());
        var (_, first) = await W.Pull(h.Http, A, "space-a", "?cursor=c1.1&limit=1");
        var (_, again) = await W.Pull(h.Http, A, "space-a", "?cursor=c1.1&limit=1");
        Assert.Equal(first!.ToJsonString(), again!.ToJsonString());
        // a cursor of a space is a number, not a capability: it never grants anything in another space
        var (sb, _) = await W.Pull(h.Http, TestHost.TokenB, "space-a", "?cursor=c1.0");
        Assert.Equal(HttpStatusCode.NotFound, sb);
    }

    [Fact]
    public async Task EdgeIdsAndKeys_RoundTripExactly_OrAreRefused_NeverA500()
    {
        await using var h = await TestHost.StartAsync();
        var accepted = new[]
        {
            "../../etc/passwd", "a/b\\c", "C:\\Windows\\x", "%00%2e%2e", "'; DROP TABLE records;--", "\" OR 1=1", "{{7*7}}${jndi:x}", "ola mundo",
            "日本語/ノート.md", "😀/emoji", "e\u0301", "\u00e9", "\u202eRTL", "\u200bzw", "İstanbul", "ß", "\uFEFFbom", "\uFFFF", new string('k', 128),
        };
        var n = 0;
        foreach (var id in accepted)
        {
            var key = id.Length > 128 ? id : id + "/key"; // keys are free text up to 1024
            var (s, j) = await W.Push(h.Http, A, "space-a", W.Put("op" + n, id, "corpo " + n, null, key: key));
            Assert.True(s == HttpStatusCode.OK, $"{id}: {s} {j}");
            Assert.Equal("accepted", (string)j!["outcome"]!);
            n++;
        }
        var (_, page) = await W.Pull(h.Http, A, "space-a", "?limit=500");
        var back = page!["deltas"]!.AsArray().Select(d => ((string)d!["recordId"]!, (string?)d["key"])).ToList();
        for (var i = 0; i < accepted.Length; i++)
            Assert.Equal((accepted[i], accepted[i].Length > 128 ? accepted[i] : accepted[i] + "/key"), back[i]); // byte-exact: no normalisation, no escaping
        // NFC and NFD forms are different ids and different keys here (the server never normalises; path collisions are a client concern)
        Assert.Equal(accepted.Length, back.Distinct().Count());

        foreach (var (bad, why) in new (string, string)[]
        {
            ("a\u0000b", "NUL"), ("a\nb", "LF"), ("a\tb", "TAB"), ("a\u007fb", "DEL"), ("a\u0085b", "C1"), (new string('i', 129), "129 chars"), ("", "empty"),
        })
        {
            var (s, j) = await W.Push(h.Http, A, "space-a", W.Put("bad" + why, bad, "x", null));
            Assert.True(s == HttpStatusCode.BadRequest, $"{why}: {s}");
        }
        var (sk, _) = await W.Push(h.Http, A, "space-a", W.Put("badkey", "idk", "x", null, key: new string('k', 1025)));
        Assert.Equal(HttpStatusCode.BadRequest, sk);
        var (sk2, _) = await W.Push(h.Http, A, "space-a", W.Put("okkey", "idk", "x", null, key: new string('k', 1024)));
        Assert.Equal(HttpStatusCode.OK, sk2);
        // token fields (replica, op, type) are a strict alphabet
        foreach (var bad in new[] { "a b", "a/b", "ä", "a\u0000", new string('t', 65), "../x", "a;b" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await W.Push(h.Http, A, "space-a", W.Put("o1", "idt", "x", null, type: bad))).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await W.Push(h.Http, A, "space-a", W.Put(bad, "idt", "x", null))).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await W.Push(h.Http, A, "space-a", W.Put("o1", "idt", "x", null, replica: bad))).Status);
        }
        Invariants.Check(h.DbPath);
    }

    [Fact]
    public async Task LoneSurrogatesAndBrokenEncodings_AreRefusedAsInput_NeverA500_NeverStored()
    {
        await using var h = await TestHost.StartAsync();
        string Raw(string idJson, string bodyJson, string keyJson = "null") =>
            $$"""{"replicaId":"r1","opId":"o{{Guid.NewGuid():N}}","recordType":"test.rec","recordId":{{idJson}},"kind":"put","expectedRevision":null,"revision":"rv","key":{{keyJson}},"body":{{bodyJson}},"bodyHash":"{{W.Hash("x")}}"}""";
        foreach (var raw in new[]
        {
            Raw("\"a\\ud800b\"", "\"x\""), Raw("\"a\\udc00\"", "\"x\""), Raw("\"id\"", "\"x\\ud800\""), Raw("\"id\"", "\"x\"", "\"k\\udfff\""),
        })
        {
            var (s, _) = await W.PushRaw(h.Http, A, "space-a", raw);
            Assert.True(s is HttpStatusCode.BadRequest, "lone surrogate: " + s);
        }
        // invalid UTF-8 bytes on the wire
        using var req = new HttpRequestMessage(HttpMethod.Post, "eco-sync/v1/spaces/space-a/push") { Content = new ByteArrayContent([.. "{\"replicaId\":\"r1\",\"recordId\":\""u8.ToArray(), 0xC3, 0x28, 0xFF, .. "\"}"u8.ToArray()]) };
        req.Content.Headers.ContentType = new("application/json");
        req.Headers.Authorization = new("Bearer", A);
        using var res = await h.Http.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        // a valid surrogate pair (emoji) is fine and the body hash is over its UTF-8 bytes
        var (ok, j) = await W.Push(h.Http, A, "space-a", W.Put("e", "e", "😀 corpo", null));
        Assert.Equal(HttpStatusCode.OK, ok); Assert.Equal("accepted", (string)j!["outcome"]!);
        var (_, page) = await W.Pull(h.Http, A, "space-a");
        Assert.Single(page!["deltas"]!.AsArray());
    }

    [Fact]
    public async Task MalformedStructures_AreRefusedWith400()
    {
        await using var h = await TestHost.StartAsync();
        var deep = new string('[', 100_000) + new string(']', 100_000);
        foreach (var raw in new[] { "", "null", "[]", "42", "\"s\"", "{", "{}", "{\"x\":" + deep + "}", """{"replicaId":1}""", """{"replicaId":"r","replicaId":"r2"}""", "\u0000\u0000" })
        {
            var (s, _) = await W.PushRaw(h.Http, A, "space-a", raw);
            Assert.True(s == HttpStatusCode.BadRequest, $"{(raw.Length > 20 ? raw[..20] : raw)}: {s}");
        }
        var withUnknown = W.Put("o", "i", "x", null); withUnknown["extra"] = 1;
        Assert.Equal(HttpStatusCode.BadRequest, (await W.Push(h.Http, A, "space-a", withUnknown)).Status);
        var wrongCase = W.Put("o", "i", "x", null); wrongCase["RecordId"] = wrongCase["recordId"]!.DeepClone(); wrongCase.Remove("recordId");
        Assert.Equal(HttpStatusCode.BadRequest, (await W.Push(h.Http, A, "space-a", wrongCase)).Status);
        await AssertHealthyAndEmptyAsync(h);
    }

    [Fact]
    public async Task PathishSpaceNames_AreIndistinguishableFromMissingOnes()
    {
        await using var h = await TestHost.StartAsync();
        var baseline = await RawGet(h, "/eco-sync/v1/spaces/does-not-exist/pull");
        foreach (var space in new[] { "..", "%2e%2e", "space-a%00", "space-a%2f..%2fspace-b", "SPACE-A", "space-a%20", "%e3%82%b9", new string('s', 65), "space-b" })
        {
            var r = await RawGet(h, $"/eco-sync/v1/spaces/{space}/pull");
            Assert.True(r.Status is 404 or 400, space + " -> " + r.Status);
            if (space is "space-b" or "SPACE-A" or "space-a%20") Assert.Equal((baseline.Status, baseline.Body), (r.Status, r.Body)); // reaches the handler: byte-identical to "does not exist"
        }
        var (s, _) = await W.Pull(h.Http, A, "space-a");
        Assert.Equal(HttpStatusCode.OK, s);
    }

    private static async Task<(int Status, string Body)> RawGet(TestHost h, string path)
    {
        using var c = await RawConn.ConnectAsync(h.Port);
        await c.SendAsync($"GET {path} HTTP/1.1\r\nHost: x\r\nAuthorization: Bearer {A}\r\n\r\n");
        var r = await c.ReadAllAsync(TimeSpan.FromSeconds(5));
        var split = r.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        return (RawConn.StatusOf(r), split < 0 ? r : r[(split + 4)..]);
    }
}
