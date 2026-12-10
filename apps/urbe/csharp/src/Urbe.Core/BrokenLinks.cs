using System.Text.RegularExpressions;

namespace Urbe.Core;

public enum BrokenLinkKind { Wiki, Markdown }

public enum BrokenLinkReason
{
    /// <summary>No note answers to the target.</summary>
    Missing,
    /// <summary>More than one note answers to the name, so which one was meant cannot be known.</summary>
    Ambiguous
}

/// <summary>
/// F4: a link of a note that does not lead to exactly one note. <see cref="Target"/> is as written (decoded for Markdown),
/// <see cref="Candidates"/> the paths of the notes that answer to it when it is ambiguous, <see cref="Line"/> the 1-based line.
/// </summary>
public sealed record BrokenLink(BrokenLinkKind Kind, string Target, BrokenLinkReason Reason, IReadOnlyList<string> Candidates, int Line, bool Embed)
{
    /// <summary>How it was written: <c>[[alvo]]</c>, <c>![[alvo]]</c> or the Markdown destination.</summary>
    public string Written => Kind == BrokenLinkKind.Wiki ? (Embed ? "![[" : "[[") + Target + "]]" : "(" + Target + ")";

    /// <summary>A sentence for the person.</summary>
    public string Describe() => Reason == BrokenLinkReason.Missing
        ? "Não existe nenhuma nota para " + Written + "."
        : Written + " pode ser " + string.Join(" ou ", Candidates.Select(c => "“" + c + "”")) + ". Use o caminho completo para escolher.";
}

public static partial class BrokenLinks
{
    [GeneratedRegex(@"^\.[A-Za-z][A-Za-z0-9]{1,4}$", RegexOptions.CultureInvariant)]
    private static partial Regex FileExtensionRegex();

    /// <summary>A wiki link written with a file extension that is not a note's (<c>[[foto.png]]</c>): the index knows notes only, so it is not judged.</summary>
    public static bool IsOtherFile(string target)
    {
        var ext = ArtifactModel.Extension(target);
        return ext.Length > 0 && FileExtensionRegex().IsMatch(ext) && !ArtifactModel.IsNote(target);
    }
}
