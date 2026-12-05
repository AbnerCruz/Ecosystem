using System.Text.Json.Nodes;

namespace Institution.ClientCore;

public sealed record MissionRow(string Title, string Subtitle, string State);

/// <summary>Linhas de lista prontas para qualquer cliente desenhar do seu jeito.</summary>
public static class Rows
{
    static string S(JsonNode? n, string k) => n?[k]?.ToString() ?? "";

    public static MissionRow Mission(JsonNode m)
        => new(S(m, "title"), (S(m, "assignee_name") is { Length: > 0 } n ? n : "sem responsável") + (S(m, "organization_name") is { Length: > 0 } o ? " · " + o : ""), S(m, "state"));
}
