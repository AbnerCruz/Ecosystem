using System.Text.Json.Nodes;

namespace Institution.Android;

/// <summary>One draft per open conversation. Only a receipt for the current attempt may clear it.</summary>
internal sealed class ConversationComposer(string conversationId)
{
    private ConversationSendAttempt? _pending;

    internal ConversationSendAttempt Prepare(string body)
    {
        body = body.Trim();
        return _pending is { } prior && prior.Body == body
            ? prior
            : (_pending = new(conversationId, body, Guid.NewGuid().ToString("N")));
    }

    internal bool TryConfirm(ConversationSendAttempt attempt, JsonNode? response)
    {
        if (!ReferenceEquals(_pending, attempt) || response is not JsonObject receipt ||
            receipt["id"] is not JsonValue id || !id.TryGetValue<string>(out var messageId) || string.IsNullOrWhiteSpace(messageId) ||
            receipt["conversation_id"] is not JsonValue conv || !conv.TryGetValue<string>(out var receivedConversation) ||
            receivedConversation != conversationId ||
            receipt["seq"] is not JsonValue seq || !seq.TryGetValue<long>(out var number) || number <= 0)
            return false;

        _pending = null;
        return true;
    }
}

internal sealed record ConversationSendAttempt(string ConversationId, string Body, string RequestId)
{
    internal JsonObject Arguments() => new()
    {
        ["conversation_id"] = ConversationId,
        ["body"] = Body,
        ["client_request_id"] = RequestId,
    };
}
