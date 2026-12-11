using System.Text;

namespace Urbe.Core.Semantics;

/// <summary>
/// A value is text, not Markdown. The engine has no backslash escape, so a value that comes into a note's text is written
/// with its punctuation as private-use look-alikes that <see cref="MarkdownEngine"/> turns back into the plain character
/// after it has parsed the note: a value like <c>2*3*4</c> or <c># x</c> is shown as it is and never becomes emphasis, a heading,
/// a link or a formula (dossier 05 §8; ADR-0056).
/// </summary>
public static class SemanticLiteral
{
    private const int Base = 0xE200;

    /// <summary>
    /// Marks the next character as an encoded one. A private-use character in the note's own text (an icon font) has no
    /// mark in front of it, so it is never taken for an encoded value (ADV2-03). The mark is a Unicode noncharacter, which
    /// notes do not carry.
    /// </summary>
    internal const char Mark = '\uFDD0';

    private static bool Encodable(char c) => c is > ' ' and < (char)0x7F && !char.IsLetterOrDigit(c) && c is not ('.' or ',' or ';' or '?' or '\'' or '"');

    public static string Encode(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var sb = new StringBuilder(value.Length + 8);
        for (int i = 0; i < value.Length; i++)
        {
            var c = value[i];
            // "1. x" at the start of a line would make a list: the point is a mark there
            var listMark = (c is '.' or ')') && i > 0 && char.IsDigit(value[i - 1]) && value.AsSpan(0, i).Trim("0123456789").Length == 0;
            if (Encodable(c) || listMark) sb.Append(Mark).Append((char)(Base + c));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public static bool HasEncoded(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i + 1 < text.Length; i++)
            if (text[i] == Mark && text[i + 1] >= Base + 0x21 && text[i + 1] <= Base + 0x7E) return true;
        return false;
    }

    /// <summary>The plain characters again (what the reader and the exports show).</summary>
    public static string Decode(string text) => Decode(text, html: false);

    /// <summary>The plain characters again; in HTML the three that HTML owns come back escaped, never as markup.</summary>
    public static string Decode(string text, bool html)
    {
        if (!HasEncoded(text)) return text;
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c != Mark || i + 1 >= text.Length || text[i + 1] < Base + 0x21 || text[i + 1] > Base + 0x7E) { sb.Append(c); continue; }
            var plain = (char)(text[++i] - Base);
            if (html && plain == '&') sb.Append("&amp;");
            else if (html && plain == '<') sb.Append("&lt;");
            else if (html && plain == '>') sb.Append("&gt;");
            else sb.Append(plain);
        }
        return sb.ToString();
    }
}

public sealed record SemanticRendering(string Text, IReadOnlyList<SemanticDiagnostic> Diagnostics, int Substituted);

/// <summary>
/// Reading and exports (ADR-0056): the declarations leave the page (they are definitions, not text), every use that resolves
/// shows the value, and anything that does not resolve stays as it was written, with a diagnostic, never an empty string or a
/// zero. Rendering is pure: nothing is saved and no code runs. The source text is never changed.
/// </summary>
public static class SemanticText
{
    /// <summary>The note's text as it reads (the markdown, with values in place of references).</summary>
    public static string ForReading(SemanticIndex index, string noteId, string text) => Render(index, noteId, text).Text;

    /// <summary>
    /// <paramref name="text"/> is the whole note as the person sees it now (its unsaved text counts), unless
    /// <paramref name="wholeNote"/> is false: then it is a part of the note (a heading's section, a block) and the note's names
    /// are looked up in the index as it is.
    /// </summary>
    public static SemanticRendering Render(SemanticIndex index, string noteId, string text, bool wholeNote = true)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (!SemanticSyntax.MayContain(text)) return new SemanticRendering(text ?? "", [], 0);
        var scoped = wholeNote ? index.With(new SemanticNote(noteId, index.Note(noteId)?.Path ?? "", text)) : index;
        var scan = wholeNote ? scoped.ScanOf(noteId) : SemanticSyntax.Scan(text);
        var calcBlocks = wholeNote ? scoped.CalcBlocksOf(noteId) : SemanticCalc.Scan(noteId, text);
        if (scan.Declarations.Count == 0 && scan.Usages.Count == 0 && scan.Escapes.Count == 0 && calcBlocks.Count == 0) return new SemanticRendering(text, [], 0);

        var edits = new List<(int Start, int End, string With)>();
        foreach (var d in scan.Declarations)
        {
            var end = d.Line.End;
            if (end < text.Length && text[end] == '\r') end++;
            if (end < text.Length && text[end] == '\n') end++;
            edits.Add((d.Line.Start, end, ""));
        }
        var substituted = 0;
        foreach (var u in scan.Usages)
        {
            if (u.Declaration >= 0 || u.Kind != SemanticUsageKind.Reference) continue;
            var r = scoped.Resolve(noteId, u.Name);
            if (r.Kind != SemanticResolutionKind.Resolved) continue;
            var value = scoped.ValueOf(r.Symbol!);
            if (!value.Ok) continue;
            edits.Add((u.Range.Start, u.Range.End, SemanticLiteral.Encode(value.Text!)));
            substituted++;
        }
        foreach (var e in scan.Escapes) edits.Add((e.Range.Start, e.Range.End, SemanticLiteral.Encode("@")));
        // a ```calculo block reads the numbers (the line shows the number; the note keeps @Nome)
        foreach (var s in SemanticCalc.Substitutions(scoped, noteId, calcBlocks)) { edits.Add(s); substituted++; }

        var sb = new StringBuilder(text.Length);
        var cursor = 0;
        foreach (var (start, end, with) in edits.OrderBy(e => e.Start))
        {
            if (start < cursor) continue;
            sb.Append(text, cursor, start - cursor).Append(with);
            cursor = end;
        }
        sb.Append(text, cursor, text.Length - cursor);
        return new SemanticRendering(sb.ToString(), wholeNote ? scoped.DiagnosticsOf(noteId) : [], substituted);
    }
}
