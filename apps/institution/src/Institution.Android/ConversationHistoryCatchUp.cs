using System.Text.Json.Nodes;

namespace Institution.Android;

internal static class ConversationHistoryCatchUp
{
    internal static async Task Drain(long after,
        Func<long, Task<JsonNode?>> readPage, Action<JsonNode> append, Func<bool> current)
    {
        while (current())
        {
            var response = await readPage(after);
            if (!current() || response is not JsonObject page || page["items"] is not JsonArray { Count: > 0 } items)
                return;

            // Validate a whole page first: a stale or malformed page must not advance past unseen messages.
            var next = after;
            foreach (var item in items)
            {
                if (item is not JsonObject message || message["seq"] is not JsonValue value ||
                    !value.TryGetValue<long>(out var sequence) || sequence <= next)
                    return;
                next = sequence;
            }

            foreach (var item in items) append(item!);
            after = next;
            if (page["has_more"] is not JsonValue more || !more.TryGetValue<bool>(out var hasMore) || !hasMore)
                return;
        }
    }
}
