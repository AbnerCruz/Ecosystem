using System.Security.Cryptography;
using System.Text;

namespace Urbe.Core.Mai;

/// <summary>
/// A course the person asks for: the topic, the level and the outline they expect. It becomes a Mai job whose <c>expected_paths</c> are
/// one note per outline item inside one folder of the designated area, so the job is done only when every note is confirmed delivered.
/// The brief is plain text for whatever model the Mai runs; the Numa does not choose, call or pay for a model (ADD-0027).
/// </summary>
public sealed class MaiCourseRequest
{
    public const int MaxOutline = 40;

    public string Topic { get; }
    public string Level { get; }
    public IReadOnlyList<string> Outline { get; }
    public string? Notes { get; }
    public IReadOnlyList<MaiBudgetLine> Budget { get; }
    /// <summary>The idempotency key: made once per request, so a retry (lost answer, reopened app) is the same job and never a second course.</summary>
    public string Key { get; }

    public MaiCourseRequest(string topic, string level, IEnumerable<string> outline, string? notes = null, IEnumerable<MaiBudgetLine>? budget = null, string? key = null)
    {
        Topic = (topic ?? "").Trim();
        Level = (level ?? "").Trim();
        Outline = (outline ?? []).Select(o => (o ?? "").Trim()).Where(o => o.Length > 0).ToList();
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Budget = (budget ?? []).ToList();
        Key = key ?? "curso-" + Guid.NewGuid().ToString("N")[..20];
    }

    /// <summary>A sentence for the person when the request cannot be sent, else null.</summary>
    public string? Problem()
    {
        if (Topic.Length == 0) return "Escreva o assunto do curso.";
        if (Topic.Length > 120) return "O assunto é longo demais (até 120 letras).";
        if (Level.Length == 0) return "Escolha o nível do curso.";
        if (Outline.Count == 0) return "Escreva ao menos um tópico do roteiro, um por linha.";
        if (Outline.Count > MaxOutline) return "O roteiro tem tópicos demais (até " + MaxOutline + ").";
        if (Outline.Any(o => o.Length > 120)) return "Um tópico do roteiro é longo demais (até 120 letras).";
        foreach (var b in Budget)
            if (b.Unit.Length is 0 or > 40 || !decimal.TryParse(b.Limit, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) || d <= 0)
                return "O limite de custo precisa ser um número maior que zero.";
        return null;
    }

    /// <summary>The folder of this course inside the designated folder (for example <c>Mai/Curso de Fotossíntese/</c>).</summary>
    public string CourseFolder(string designatedFolder) => EnsureSlash(designatedFolder) + "Curso " + FileName(Topic) + "/";

    /// <summary>The notes the job must deliver, in outline order: <c>…/01 Introdução.md</c>.</summary>
    public IReadOnlyList<string> ExpectedPaths(string designatedFolder)
    {
        var folder = CourseFolder(designatedFolder);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        for (var i = 0; i < Outline.Count; i++)
        {
            var name = (i + 1).ToString("00") + " " + FileName(Outline[i]);
            while (!seen.Add(name)) name += " (" + (i + 1) + ")";
            paths.Add(folder + name + ".md");
        }
        return paths;
    }

    public string Brief(string designatedFolder)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Produza um curso em notas Markdown sobre: " + Topic + ".");
        sb.AppendLine("Nível: " + Level + ".");
        sb.AppendLine("Escreva exatamente uma nota por tópico do roteiro, nestes caminhos (e só neles):");
        var paths = ExpectedPaths(designatedFolder);
        for (var i = 0; i < paths.Count; i++) sb.AppendLine("- " + paths[i] + "  (tópico: " + Outline[i] + ")");
        sb.AppendLine("Cada nota começa com um título de nível 1 e é um texto comum, que a pessoa vai editar. Não sobrescreva o que a pessoa alterou.");
        if (Notes is not null) { sb.AppendLine(); sb.AppendLine("Observações da pessoa: " + Notes); }
        return sb.ToString();
    }

    private static string EnsureSlash(string folder) => string.IsNullOrEmpty(folder) ? "" : folder.EndsWith('/') ? folder : folder + "/";

    /// <summary>A name that is a valid note path segment everywhere the vault goes (no separators, controls or edge blanks).</summary>
    public static string FileName(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.Trim())
            sb.Append(char.IsControl(c) || "/\\:*?\"<>|#^[]".Contains(c) ? ' ' : c);
        var name = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim().TrimEnd('.');
        if (name.Length > 80) name = name[..80].TrimEnd();
        return name.Length == 0 ? "Curso" : name;
    }

    /// <summary>A stable short id of a request's content, for tests and for telling two requests apart.</summary>
    public string ContentId() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Topic + "\0" + Level + "\0" + string.Join("\n", Outline))))[..12].ToLowerInvariant();
}
