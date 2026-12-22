using System.Text;
using System.Text.Json.Nodes;
using Urbe.Core.Mutation;

namespace Urbe.Client;

// Input to the trusted host only. No bearer, local path or note text is sent to the service.
// Reading a message, artifact or execution does not confer the right to create an editable copy.
public sealed record NoteCopyRequest(MessagesBinding Recipient, string ConversationId, string RequestId,
    string MessageId, long Sequence, string AgentId, string ExecutionId, string OrganizationId,
    string Classification, string ArtifactId, long Version, long Size, string Sha256,
    string DestinationVault, string DestinationName);

public delegate ValueTask<bool> NoteCopyPermission(NoteCopyRequest request, CancellationToken cancellationToken);

public sealed partial class MessagesInbox
{
    public NoteCopyPermission? MayCopyToNotes { get; init; }
    private bool _artifactQuery;
    internal bool OffersNotes => MayCopyToNotes != null && _artifactQuery && _workQuery;

    internal sealed record Delivery(string Conversation, string Message, long Sequence, string Agent, string Artifact);
    internal sealed record Preview(NoteCopyRequest Receipt, string Text);

    private static bool Identifier(string? value) => value is { Length: > 0 and <= 128 } &&
        value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-');

    internal Delivery? NoteReference(JsonObject row)
    {
        if (!OffersNotes || StringField(row, "sender_kind") != "agent" ||
            row["refs"] is not JsonArray { Count: 1 } refs ||
            refs[0] is not JsonValue reference || !reference.TryGetValue<string>(out var id) ||
            !Identifier(id) || !id.StartsWith("art_", StringComparison.Ordinal) ||
            row["seq"] is not JsonValue number || !number.TryGetValue<long>(out var seq) || seq <= 0 ||
            StringField(row, "sender_id") is not { } agent || !Identifier(agent) || agent == _binding.PrincipalId ||
            StringField(row, "conversation_id") is not { } conversation || !Identifier(conversation) ||
            StringField(row, "id") is not { } message || !Identifier(message)) return null;
        return new(conversation, message, seq, agent, id);
    }

    // Run once to preview and again after explicit consent. Authorize exactly this text revision,
    // its original execution, its own sender and the selected destination on each pass.
    internal async Task<Preview> ReviewAsync(Delivery delivery, IReadOnlySet<string> ownRequests, string destination,
        CancellationToken ct)
    {
        if (!OffersNotes || MayCopyToNotes is not { } permit || !Identifier(_binding.InstanceId) ||
            string.IsNullOrWhiteSpace(destination))
            throw new UnauthorizedAccessException();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(Ended, ct);
        var token = lifetime.Token;
        var page = await ExecuteAsync("messages.list", new()
            { ["conversation_id"] = delivery.Conversation, ["after_seq"] = delivery.Sequence - 1, ["limit"] = 1 }, null, token);
        if (page is not JsonObject history || history["items"] is not JsonArray { Count: 1 } items ||
            items[0] is not JsonObject row || NoteReference(row) != delivery) throw new InvalidDataException();

        var access = await AuthorizeAsync(token);
        var response = await RequestAsync("commands/artifacts.read", access,
            new() { ["id"] = delivery.Artifact, ["max_chars"] = 50000 }, null, token);
        if (response["data"] is not JsonObject file || StringField(file, "id") != delivery.Artifact ||
            StringField(file, "owner_id") != delivery.Agent || StringField(file, "media_type") != "text/plain" ||
            StringField(file, "classification") != "org" || StringField(file, "organization_id") is not { } org ||
            !Identifier(org) || StringField(file, "source") is not { } source ||
            file["truncated"] is not JsonValue tr || !tr.TryGetValue<bool>(out var truncated) || truncated ||
            file["hash_verified"] is not JsonValue check || !check.TryGetValue<bool>(out var verified) || !verified ||
            file["version"] is not JsonValue ver || !ver.TryGetValue<long>(out var version) || version <= 0 ||
            file["size"] is not JsonValue length || !length.TryGetValue<long>(out var size) ||
            StringField(file, "content") is not { } text || text.Length > 50000 ||
            text.Contains('\0') || text.Contains("```", StringComparison.Ordinal) ||
            size != Encoding.UTF8.GetByteCount(text) || StringField(file, "sha256") != NoteRevision.Of(text))
            throw new InvalidDataException();

        var recent = await RecentWorkAsync(token) ?? throw new UnauthorizedAccessException();
        foreach (var (request, runs) in recent)
        {
            if (!ownRequests.Contains(request) || !Identifier(request)) continue;
            foreach (var run in runs)
            {
                if (run.AgentId != delivery.Agent || run.State != "completed" || !Identifier(run.ExecutionId) ||
                    source != $"principal:{delivery.Agent}/exec:{run.ExecutionId}") continue;
                var digest = NoteRevision.Of(text);
                var key = NoteRevision.Of($"{_binding.InstanceId}\n{delivery.Artifact}\n{version}\n{digest}");
                var receipt = new NoteCopyRequest(_binding, delivery.Conversation, request, delivery.Message,
                    delivery.Sequence, delivery.Agent, run.ExecutionId, org, "org", delivery.Artifact, version, size,
                    digest, destination, $"Nota da Mai - {key[..16]}.md");
                if (!await permit(receipt, token)) throw new UnauthorizedAccessException();
                token.ThrowIfCancellationRequested();
                return new(receipt, text);
            }
        }
        throw new InvalidDataException();
    }
}
