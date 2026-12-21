using System.Text.RegularExpressions;

namespace Urbe.Core.Semantics;

/// <summary>A half-open character range of a note's text.</summary>
public readonly record struct SemanticRange(int Start, int Length)
{
    public int End => Start + Length;
    public bool Contains(int index) => index >= Start && index < End;
}

/// <summary>
/// A declaration, <c>@Nome = valor</c>, alone on a line (up to three spaces before it), optionally closed by the
/// block marker <c>^sym-…</c> that gives it a durable identity (ADR-0056). <see cref="Value"/> is the text as
/// written, between the quotes when it is quoted and without the marker; it may itself mention other references.
/// </summary>
public sealed record SemanticDeclaration(
    string Name, SemanticRange NameRange, SemanticRange Line, int LineNumber,
    string Value, SemanticRange ValueRange, bool Quoted, string? Anchor, SemanticRange? AnchorRange);

public enum SemanticUsageKind
{
    /// <summary><c>@Nome</c>: a reference to be resolved.</summary>
    Reference,
    /// <summary><c>@Nome.Campo</c>: reserved for objects (not part of this slice), never resolved.</summary>
    Member,
    /// <summary><c>@Nome(…)</c>: reserved for functions (not part of this slice), never resolved.</summary>
    Call
}

/// <summary>
/// A use of a name. <see cref="Declaration"/> is the index (in <see cref="SemanticScan.Declarations"/>) of the declaration
/// whose value holds it, or -1 when it is in the text of the note.
/// </summary>
public sealed record SemanticUsage(string Name, SemanticRange Range, int LineNumber, SemanticUsageKind Kind, int Declaration);

/// <summary>An escaped at-sign, <c>\@Nome</c>: the writer says it is not a reference.</summary>
public sealed record SemanticEscape(SemanticRange Range);

public sealed record SemanticScan(
    IReadOnlyList<SemanticDeclaration> Declarations,
    IReadOnlyList<SemanticUsage> Usages,
    IReadOnlyList<SemanticEscape> Escapes)
{
    public static SemanticScan Empty { get; } = new([], [], []);
}

/// <summary>
/// Recognition of declarations and uses in the text of one note (ADR-0056). It reads the Markdown, it does not rewrite
/// it, and it never looks inside what Markdown already owns: front matter, fenced and inline code, comments,
/// formulas, link destinations, addresses, HTML tags and wiki links. An <c>@</c> after a letter, digit, <c>_</c>, <c>@</c>,
/// <c>\</c> or <c>/</c> (an e-mail address, <c>medium.com/@x</c>) is not a reference.
/// </summary>
public static partial class SemanticSyntax
{
    public const string AnchorPrefix = "sym-";

    // a name: starts with a letter or "_"; letters (any script), digits and "_" follow
    private const string NameClass = @"[\p{L}_][\p{L}\p{N}_]*";

    [GeneratedRegex(@"^( {0,3})@(" + NameClass + @")[ \t]*=(?!=)[ \t]*(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex DeclarationRx();

    [GeneratedRegex(@"(?<![\p{L}\p{N}_@\\/])@(" + NameClass + ")", RegexOptions.CultureInvariant)]
    private static partial Regex UsageRx();

    [GeneratedRegex(@"\\@(?=[\p{L}_])", RegexOptions.CultureInvariant)]
    private static partial Regex EscapeRx();

    // trailing: Assistente seals, then the block marker, then spaces (what EmbedFragments reads as the line's id)
    [GeneratedRegex(@"(?:[ \t]*\{ia:""[^""\n]*""\})*[ \t]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SealsRx();

    [GeneratedRegex(@"[ \t]+\^([A-Za-z0-9-]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex AnchorRx();

    [GeneratedRegex(@"(?<!`)(`+)(?!`)(?:(?!\n[ \t]*\n).)+?(?<!`)\1(?!`)", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex InlineCodeRx();

    [GeneratedRegex(@"%%.*?%%", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex CommentRx();

    // tags only: an HTML comment is found by CommentSpans, because "<!--.*?-->" without a closing "-->" rescans to the end of the
    // text from every "<!--" (quadratic on a long note of unterminated comments)
    [GeneratedRegex(@"</?[A-Za-z][^<>\n]*>", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlRx();

    /// <summary>The HTML comments "&lt;!-- … --&gt;" of the text, in one linear pass; after the first one that never closes, no later one can.</summary>
    private static IEnumerable<(int Start, int Length)> HtmlCommentSpans(string text)
    {
        var from = 0;
        while (from < text.Length)
        {
            var open = text.IndexOf("<!--", from, StringComparison.Ordinal);
            if (open < 0) yield break;
            var close = text.IndexOf("-->", open + 4, StringComparison.Ordinal);
            if (close < 0) yield break;
            yield return (open, close + 3 - open);
            from = close + 3;
        }
    }

    [GeneratedRegex(@"\$\$.+?\$\$|(?<![\\$])\$(?!\s)(?:[^$\n\\]|\\.)+?(?<!\s)\$", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex MathRx();

    [GeneratedRegex(@"!?\[\[[^\[\]\n]+?\]\]", RegexOptions.CultureInvariant)]
    private static partial Regex WikiRx();

    // the destination of a Markdown link or image: "](…)"
    [GeneratedRegex(@"\]\([^)\s]*(?:\s+""[^""]*"")?\)", RegexOptions.CultureInvariant)]
    private static partial Regex DestinationRx();

    [GeneratedRegex(@"(?:https?://|mailto:|www\.)[^\s<>()\[\]]+", RegexOptions.CultureInvariant)]
    private static partial Regex UrlRx();

    /// <summary>True when a character may be part of a name.</summary>
    public static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>True when <paramref name="name"/> is a valid name (without the <c>@</c>).</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && (char.IsLetter(name[0]) || name[0] == '_') && name.All(IsNameChar);

    /// <summary>Whether the text can hold a declaration or a use at all (a quick test before scanning).</summary>
    public static bool MayContain(string? text) => text is not null && text.Contains('@');

    public static SemanticScan Scan(string? text)
    {
        if (!MayContain(text)) return SemanticScan.Empty;
        var source = text!;
        var guarded = Guard(source);
        var declarations = new List<SemanticDeclaration>();
        var usages = new List<SemanticUsage>();
        var escapes = new List<SemanticEscape>();
        var lineStarts = LineStarts(source);

        int LineOf(int index)
        {
            var at = lineStarts.BinarySearch(index);
            return (at >= 0 ? at : ~at - 1) + 1;
        }

        // declarations first: they own their line's name, and their value is searched for uses on its own
        var occupied = new HashSet<int>();
        for (int i = 0; i < lineStarts.Count; i++)
        {
            var start = lineStarts[i];
            var end = i + 1 < lineStarts.Count ? lineStarts[i + 1] - 1 : source.Length;
            // LineStarts omits the empty line after a terminal newline.
            if (end > start && source[end - 1] == '\n') end--;
            if (end > start && source[end - 1] == '\r') end--;
            if (end <= start) continue;
            var line = source.AsSpan(start, end - start);
            if (line.IndexOf('@') < 0) continue;
            var m = DeclarationRx().Match(source, start, end - start);
            if (!m.Success) continue;
            var nameGroup = m.Groups[2];
            if (guarded[nameGroup.Index - 1]) continue;

            var rest = m.Groups[3];
            var valueStart = rest.Index;
            var valueEnd = rest.Index + rest.Length;
            // seals, then the marker, from the end of the line
            var seals = SealsRx().Match(source, valueStart, valueEnd - valueStart);
            if (seals.Success && seals.Length > 0) valueEnd = seals.Index;
            string? anchor = null;
            SemanticRange? anchorRange = null;
            var mark = AnchorRx().Match(source, valueStart, valueEnd - valueStart);
            if (mark.Success)
            {
                anchor = mark.Groups[1].Value;
                anchorRange = new SemanticRange(mark.Groups[1].Index - 1, mark.Groups[1].Length + 1);
                valueEnd = mark.Index;
            }
            while (valueEnd > valueStart && (source[valueEnd - 1] is ' ' or '\t')) valueEnd--;
            var quoted = false;
            if (valueEnd - valueStart >= 2 && source[valueStart] == '"' && source[valueEnd - 1] == '"')
            {
                quoted = true;
                valueStart++;
                valueEnd--;
            }
            var value = source.Substring(valueStart, valueEnd - valueStart);
            var name = nameGroup.Value;
            declarations.Add(new SemanticDeclaration(
                name, new SemanticRange(nameGroup.Index - 1, name.Length + 1), new SemanticRange(start, end - start), LineOf(start),
                value, new SemanticRange(valueStart, valueEnd - valueStart), quoted, anchor, anchorRange));
            occupied.Add(nameGroup.Index - 1);
        }

        foreach (Match m in EscapeRx().Matches(source))
            if (!guarded[m.Index]) escapes.Add(new SemanticEscape(new SemanticRange(m.Index, m.Length)));

        foreach (Match m in UsageRx().Matches(source))
        {
            if (guarded[m.Index]) continue;
            var range = new SemanticRange(m.Index, m.Length);
            if (occupied.Contains(range.Start)) continue;
            var after = m.Index + m.Length;
            var kind = SemanticUsageKind.Reference;
            if (after < source.Length)
            {
                if (source[after] == '(') kind = SemanticUsageKind.Call;
                else if (source[after] == '.' && after + 1 < source.Length && IsNameChar(source[after + 1])) kind = SemanticUsageKind.Member;
            }
            // declarations are in text order and do not overlap: the last one starting at or before the use is the only candidate
            var owner = -1;
            int lo = 0, hi = declarations.Count - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (declarations[mid].ValueRange.Start <= range.Start) { owner = mid; lo = mid + 1; } else hi = mid - 1;
            }
            if (owner >= 0 && !(range.End <= declarations[owner].ValueRange.End)) owner = -1;
            usages.Add(new SemanticUsage(m.Groups[1].Value, range, LineOf(m.Index), kind, owner));
        }
        if (declarations.Count == 0 && usages.Count == 0 && escapes.Count == 0) return SemanticScan.Empty;
        return new SemanticScan(declarations, usages, escapes);
    }

    private static List<int> LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n' && i + 1 <= text.Length) starts.Add(i + 1);
        if (starts.Count > 1 && starts[^1] == text.Length) starts.RemoveAt(starts.Count - 1);
        return starts;
    }

    /// <summary>The characters that are Markdown's, not ours: true for each one inside code, a comment, a formula, an address…</summary>
    internal static bool[] Guard(string text)
    {
        var guarded = new bool[text.Length];
        void Mark(int start, int length)
        {
            for (int i = Math.Max(0, start); i < Math.Min(text.Length, start + length); i++) guarded[i] = true;
        }

        // front matter: the first line is --- and a later line is ---
        var pos = 0;
        if (text.StartsWith("---", StringComparison.Ordinal) && (text.Length == 3 || text[3] is '\n' or '\r'))
        {
            NextLine(text, 0, out var after);
            pos = after;
            var closed = false;
            var cursor = pos;
            while (cursor < text.Length)
            {
                var l = NextLine(text, cursor, out var next);
                if (l.TrimEnd() == "---" || l.TrimEnd() == "...") { closed = true; cursor = next; break; }
                cursor = next;
            }
            if (closed) { Mark(0, cursor); pos = cursor; }
            else pos = 0;
        }

        // fenced code: whole lines
        char open = '\0';
        int length = 0;
        var at = pos;
        while (at < text.Length)
        {
            var lineStart = at;
            var line = NextLine(text, at, out var next);
            var fenceLine = MarkdownEngine.Fence(line, ref open, ref length, out _);
            if (fenceLine || open != '\0') Mark(lineStart, next - lineStart);
            at = next;
        }

        // the rest, looked at as text with the fenced lines kept in place (so offsets stay)
        var masked = text.ToCharArray();
        for (int i = 0; i < masked.Length; i++) if (guarded[i] && masked[i] != '\n') masked[i] = ' ';
        var view = new string(masked);
        foreach (var rx in new[] { InlineCodeRx(), CommentRx(), HtmlRx(), MathRx(), WikiRx(), DestinationRx(), UrlRx() })
            foreach (Match m in rx.Matches(view))
                Mark(m.Index, m.Length);
        foreach (var (start, length2) in HtmlCommentSpans(view)) Mark(start, length2);
        return guarded;
    }

    private static string NextLine(string text, int start, out int next)
    {
        var nl = text.IndexOf('\n', start);
        next = nl < 0 ? text.Length : nl + 1;
        var end = nl < 0 ? text.Length : nl;
        if (end > start && text[end - 1] == '\r') end--;
        return text.Substring(start, end - start);
    }
}
