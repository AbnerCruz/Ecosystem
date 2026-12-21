using System.Text.Json.Nodes;

namespace Institution.Android;

internal static class ConversationHistoryCatchUp
{
    private static readonly string[] BubbleTextFields = ["sender_id", "sender_kind", "sender_name", "created_at", "body"];

    private static bool IsBubbleRenderable(JsonObject message)
    {
        foreach (var field in BubbleTextFields)
            if (message[field] is { } node && (node is not JsonValue value || !value.TryGetValue<string>(out _)))
                return false;

        return message["refs"] is null || (message["refs"] is JsonArray refs && refs.All(reference => reference is not null));
    }

    internal static (JsonArray Items, bool HasMore)? ParseOlder(JsonNode? response, long before)
    {
        if (response is not JsonObject page || page["items"] is not JsonArray items ||
            page["has_more"] is not JsonValue more || !more.TryGetValue<bool>(out var hasMore) ||
            (items.Count == 0 && hasMore))
            return null;

        long previous = 0;
        foreach (var item in items)
        {
            if (item is not JsonObject message || message["seq"] is not JsonValue value ||
                !value.TryGetValue<long>(out var seq) || seq <= previous || seq >= before || !IsBubbleRenderable(message))
                return null;
            previous = seq;
        }
        return (items, hasMore);
    }

    internal static async Task Drain(long after,
        Func<long, Task<JsonNode?>> readPage, Action<JsonNode> append, Func<bool> current)
    {
        while (current())
        {
            var response = await readPage(after);
            if (!current()) return;
            if (response is not JsonObject page || page["items"] is not JsonArray items ||
                page["has_more"] is not JsonValue more || !more.TryGetValue<bool>(out var hasMore) ||
                (items.Count == 0 && hasMore))
                throw new System.Text.Json.JsonException("Invalid conversation page");

            // Validate a whole page first: a stale or malformed page must not advance past unseen messages.
            var next = after;
            foreach (var item in items)
            {
                if (item is not JsonObject message || message["seq"] is not JsonValue value ||
                    !value.TryGetValue<long>(out var sequence) || sequence <= next || !IsBubbleRenderable(message))
                    throw new System.Text.Json.JsonException("Invalid conversation row");
                next = sequence;
            }

            foreach (var item in items) append(item!);
            after = next;
            if (!hasMore)
                return;
        }
    }
}
