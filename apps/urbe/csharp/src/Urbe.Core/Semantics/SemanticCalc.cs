using System.Globalization;
using System.Text.RegularExpressions;

namespace Urbe.Core.Semantics;

/// <summary>A <c>@Nome</c> written inside a <c>```calculo</c> block: its place in the note's text and the note's line.</summary>
public sealed record SemanticCalcUse(string Name, SemanticRange Range, int LineNumber);

/// <summary>
/// A <c>```calculo</c> block that reads <c>@Nome</c> values. <see cref="Id"/> is <c>{noteId}#calculo:{linha da cerca}</c>: a
/// position, not a durable identity (the block has no marker), recomputed from the text on every build.
/// </summary>
public sealed record SemanticCalcBlock(string Id, string NoteId, int FenceLine, int Ordinal, SemanticRange Content, IReadOnlyList<SemanticCalcUse> Uses);

public enum SemanticCalcFault { None, Missing, Ambiguous, Broken, NotNumeric }

/// <summary>What a <c>@Nome</c> in a calculation answers: a canonical number (dot decimal, no grouping), or why not.</summary>
public sealed record SemanticCalcValue(SemanticCalcFault Fault, string? Number, string Message, SemanticSymbol? Symbol, IReadOnlyList<string> Related)
{
    public bool Ok => Fault == SemanticCalcFault.None;
}

/// <summary>
/// The bridge between <c>```calculo</c> blocks and semantic variables (ADR-0056 + CST-206, dossier 06 "variáveis e fórmulas"):
/// a calculation line may write <c>@Nome</c> and read the numeric value declared by <c>@Nome = 12,5</c>. Everything here is a
/// projection of the notes' text (NN-001): nothing is saved, nothing is written, no code runs. A name that is missing,
/// ambiguous, in a cycle or not a number is a diagnostic and the line stays as written (the Calculator then says so); it is
/// never a zero and never an exception.
/// </summary>
public static partial class SemanticCalc
{
    [GeneratedRegex(@"(?<![\p{L}\p{N}_@\\/])@([\p{L}_][\p{L}\p{N}_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex UseRx();

    [GeneratedRegex(@"^[+-]?(?:\d+(?:[.,]\d+)*|[.,]\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberRx();

    /// <summary>The calculation blocks of a text that mention <c>@Nome</c>, in order. Blocks without a use are not listed.</summary>
    public static IReadOnlyList<SemanticCalcBlock> Scan(string noteId, string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('@')) return [];
        var blocks = new List<SemanticCalcBlock>();
        char open = '\0';
        int length = 0, offset = 0, lineNo = 0, fenceLine = 0, ordinal = 0, contentStart = 0;
        bool inCalc = false;
        var uses = new List<SemanticCalcUse>();
        while (offset <= text.Length)
        {
            var nl = text.IndexOf('\n', offset);
            var next = nl < 0 ? text.Length + 1 : nl + 1;
            var end = nl < 0 ? text.Length : nl;
            if (end > offset && text[end - 1] == '\r') end--;
            lineNo++;
            var line = text.Substring(offset, end - offset);
            var wasOpen = open != '\0';
            if (MarkdownEngine.Fence(line, ref open, ref length, out var language))
            {
                if (!wasOpen && Calculus.Calculator.IsLanguage(language)) { inCalc = true; fenceLine = lineNo; ordinal++; contentStart = Math.Min(text.Length, next); uses = []; }
                else if (wasOpen && inCalc) { Close(offset); }
            }
            else if (inCalc)
            {
                var trimmed = line.TrimStart();
                if (!trimmed.StartsWith("//", StringComparison.Ordinal) && !trimmed.StartsWith('#'))
                    foreach (Match m in UseRx().Matches(line))
                        uses.Add(new SemanticCalcUse(m.Groups[1].Value, new SemanticRange(offset + m.Index, m.Length), lineNo));
            }
            offset = next;
        }
        if (inCalc) Close(text.Length);
        return blocks;

        void Close(int contentEnd)
        {
            inCalc = false;
            if (uses.Count > 0)
                blocks.Add(new SemanticCalcBlock(noteId + "#calculo:" + fenceLine, noteId, fenceLine, ordinal, new SemanticRange(contentStart, Math.Max(0, contentEnd - contentStart)), uses));
        }
    }

    /// <summary>
    /// A declared value as a number: <c>12</c>, <c>-3,5</c>, <c>1.000,50</c>, <c>1,000.50</c> → canonical text (<c>.</c> decimal, no
    /// grouping). A lone separator is the decimal point (<c>1.000</c> is one, not a thousand). Units, percent signs and exponents
    /// are not numbers here.
    /// </summary>
    public static bool TryNumber(string? text, out string number)
    {
        number = "";
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t) || !NumberRx().IsMatch(t)) return false;
        var sign = t[0] == '-' ? "-" : "";
        t = t.TrimStart('+', '-');
        var dots = t.Count(c => c == '.');
        var commas = t.Count(c => c == ',');
        char? decimalMark = null;
        if (dots > 0 && commas > 0) decimalMark = t.LastIndexOf('.') > t.LastIndexOf(',') ? '.' : ',';
        else if (dots == 1) decimalMark = '.';
        else if (commas == 1) decimalMark = ',';
        // several of one mark and no other: grouping
        var sb = new System.Text.StringBuilder(sign);
        for (int i = 0; i < t.Length; i++)
        {
            var c = t[i];
            if (c is '.' or ',')
            {
                if (c == decimalMark && i == t.LastIndexOf(c)) sb.Append('.');
                continue;
            }
            sb.Append(c);
        }
        var canonical = sb.ToString();
        if (canonical.StartsWith('.') || canonical.StartsWith("-.", StringComparison.Ordinal)) canonical = canonical.Replace(".", "0.");
        if (!double.TryParse(canonical, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || double.IsInfinity(d) || double.IsNaN(d)) return false;
        number = canonical;
        return true;
    }

    /// <summary>What <c>@name</c> written in a calculation of <paramref name="noteId"/> answers.</summary>
    public static SemanticCalcValue Resolve(SemanticIndex index, string noteId, string name)
    {
        ArgumentNullException.ThrowIfNull(index);
        var r = index.Resolve(noteId, name);
        if (r.Kind == SemanticResolutionKind.Missing)
            return new(SemanticCalcFault.Missing, null, "No cálculo, @" + name + " não tem declaração. Declare @" + name + " = número em alguma nota.", null, []);
        if (r.Kind == SemanticResolutionKind.Ambiguous)
            return new(SemanticCalcFault.Ambiguous, null,
                "No cálculo, @" + name + " foi declarado em mais de um lugar: " + string.Join(", ", r.Candidates.Select(c => "“" + c.Path + "”")) + ".",
                null, [.. r.Candidates.Select(c => c.Id)]);
        var symbol = r.Symbol!;
        var value = index.ValueOf(symbol);
        if (!value.Ok)
            return new(SemanticCalcFault.Broken, null, "No cálculo, o valor de @" + name + " não pôde ser resolvido (" + SemanticIndex.Describe(value) + ").", symbol, [symbol.Id]);
        if (!TryNumber(value.Text, out var number))
            return new(SemanticCalcFault.NotNumeric, null,
                "No cálculo, @" + name + " vale “" + Short(value.Text) + "”, que não é um número. Use um valor como 12,5 (sem unidade nem %).", symbol, [symbol.Id]);
        return new(SemanticCalcFault.None, number, "", symbol, [symbol.Id]);
    }

    private static string Short(string? s)
    {
        s = (s ?? "").Trim();
        return s.Length <= 40 ? s : s[..39] + "…";
    }

    /// <summary>
    /// The edits that put each resolvable number in place of its <c>@Nome</c> inside the blocks (a negative number in parentheses,
    /// so <c>@A^2</c> stays a square of A). Names that do not resolve to a number are left as written.
    /// </summary>
    public static IEnumerable<(int Start, int End, string With)> Substitutions(SemanticIndex index, string noteId, IEnumerable<SemanticCalcBlock> blocks)
    {
        foreach (var b in blocks)
            foreach (var u in b.Uses)
                if (Resolve(index, noteId, u.Name) is { Ok: true } v)
                    yield return (u.Range.Start, u.Range.End, v.Number!.StartsWith('-') ? "(" + v.Number + ")" : v.Number!);
    }
}
