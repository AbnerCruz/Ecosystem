using System.Text.Json.Nodes;
using Institution.Android;

namespace Institution.Tests;

public sealed class ConversationHistoryCatchUpTests
{
    [Theory]
    [InlineData("""{"seq":3,"sender_name":[]}""")]
    [InlineData("""{"seq":3,"refs":[null]}""")]
    public async Task NewerPageRetriesFromLastDisplayedMessage(string invalidRow)
    {
        var page = Page(false, 2);
        ((JsonArray)page["items"]!).Add(JsonNode.Parse(invalidRow));
        var displayed = new List<long> { 1 };
        void Append(JsonNode row) => displayed.Add(row["seq"]!.GetValue<long>());

        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() =>
            ConversationHistoryCatchUp.Drain(1, _ => Task.FromResult<JsonNode?>(page), Append, () => true));
        Assert.Equal(new long[] { 1 }, displayed);
        await ConversationHistoryCatchUp.Drain(displayed[^1], after =>
        {
            Assert.Equal(1, after);
            return Task.FromResult<JsonNode?>(Page(false, 2, 3));
        }, Append, () => true);
        Assert.Equal(new long[] { 1, 2, 3 }, displayed);
    }

    [Fact]
    public async Task CatchUpDrainsAllPagesFromLastSeenSequence()
    {
        var requested = new List<long>();
        var appended = new List<long>();
        await ConversationHistoryCatchUp.Drain(10, after =>
        {
            requested.Add(after);
            var pending = Enumerable.Range(11, 251).Select(n => (long)n).Where(n => n > after).ToArray();
            return Task.FromResult<JsonNode?>(Page(pending.Length > 100, pending.Take(100).ToArray()));
        }, item => appended.Add(item["seq"]!.GetValue<long>()), () => true);

        Assert.Equal(new long[] { 10, 110, 210 }, requested);
        Assert.Equal(Enumerable.Range(11, 251).Select(n => (long)n), appended);
    }

    [Fact]
    public async Task StalePageCannotSkipLaterMessagesOrLoop()
    {
        var reads = 0;
        var appended = new List<long>();
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => ConversationHistoryCatchUp.Drain(30, _ =>
        {
            if (++reads > 1) throw new InvalidOperationException("Stale page repeated");
            return Task.FromResult<JsonNode?>(Page(true, 31, 30, 33));
        }, item => appended.Add(item["seq"]!.GetValue<long>()), () => true));

        Assert.Equal(1, reads);
        Assert.Empty(appended);
    }

    [Fact]
    public async Task RemovingConversationDuringFetchDiscardsLatePage()
    {
        var current = true;
        var appended = new List<long>();
        await ConversationHistoryCatchUp.Drain(3, _ =>
        {
            current = false;
            return Task.FromResult<JsonNode?>(Page(true, 4));
        }, item => appended.Add(item["seq"]!.GetValue<long>()), () => current);

        Assert.Empty(appended);
    }

    [Fact]
    public void OlderPageDoesNotAcceptOverlapRegressionOrEmptyContinuation()
    {
        Assert.Null(ConversationHistoryCatchUp.ParseOlder(Page(true, 1, 5), 5));
        Assert.Null(ConversationHistoryCatchUp.ParseOlder(Page(true, 4, 3), 5));
        Assert.Null(ConversationHistoryCatchUp.ParseOlder(Page(true), 5));
        var older = ConversationHistoryCatchUp.ParseOlder(Page(true, 2, 4), 5);
        Assert.True(older.HasValue);
        Assert.Equal(2, older.Value.Items.Count);
        Assert.True(older.Value.HasMore);
        Assert.False(ConversationHistoryCatchUp.ParseOlder(Page(false), 5)!.Value.HasMore);
    }

    [Theory]
    [InlineData("""{"seq":4,"refs":{}}""")]
    [InlineData("""{"seq":4,"refs":[null]}""")]
    [InlineData("""{"seq":4,"body":[]}""")]
    public void OlderPageRejectsMalformedBubbleBeforeAnyRowCanBeApplied(string invalidRow)
    {
        var page = Page(false, 2);
        ((JsonArray)page["items"]!).Add(JsonNode.Parse(invalidRow));

        Assert.Null(ConversationHistoryCatchUp.ParseOlder(page, 5));
        var valid = Page(false, 2);
        ((JsonArray)valid["items"]!).Add(JsonNode.Parse("""{"seq":4,"refs":["reference"],"body":"text"}"""));
        Assert.Equal(2, ConversationHistoryCatchUp.ParseOlder(valid, 5)!.Value.Items.Count);
    }

    private static JsonObject Page(bool more, params long[] sequence) => new()
    {
        ["has_more"] = more,
        ["items"] = new JsonArray(sequence.Select(n => (JsonNode)new JsonObject { ["seq"] = n }).ToArray())
    };
}
