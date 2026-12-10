using System.Text;
using System.Text.RegularExpressions;

namespace Urbe.Core;

/// <summary>
/// A formula as short readable text, for the places that show a line of a note without drawing it (the snippet of a card):
/// "x^2" becomes "x²", "\frac{a}{b}" becomes "a/b", "\alpha" becomes "α". Not a renderer: what has no plain form keeps its letters.
/// </summary>
public static class MathPlainText
{
    private const string Sup = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁼⁽⁾ⁿⁱ";
    private const string SupFrom = "0123456789+-=()ni";
    private const string Sub = "₀₁₂₃₄₅₆₇₈₉₊₋₌₍₎";
    private const string SubFrom = "0123456789+-=()";

    private static readonly Lazy<Dictionary<string, string>> Symbols = new(() =>
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["\\to"] = "→", ["\\rightarrow"] = "→", ["\\leftarrow"] = "←", ["\\Rightarrow"] = "⇒", ["\\ldots"] = "…", ["\\dots"] = "…", ["\\cdots"] = "…",
            ["\\le"] = "≤", ["\\ge"] = "≥", ["\\ne"] = "≠", ["\\in"] = "∈", ["\\sum"] = "∑", ["\\prod"] = "∏", ["\\int"] = "∫", ["\\partial"] = "∂", ["\\nabla"] = "∇"
        };
        foreach (var group in MathEditing.Symbols)
            foreach (var item in group.Items)
            {
                var tex = item.Tex.Trim();
                if (Regex.IsMatch(tex, @"^\\[A-Za-z]+$") && item.Label.Length is > 0 and <= 2 && !item.Label.StartsWith('\\')) map.TryAdd(tex, item.Label);
            }
        return map;
    });

    public static string Text(string? tex)
    {
        if (string.IsNullOrWhiteSpace(tex)) return "";
        var s = Convert(tex);
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    private static string Convert(string tex)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i < tex.Length)
        {
            char c = tex[i];
            if (c == '\\')
            {
                int j = i + 1;
                if (j < tex.Length && char.IsLetter(tex[j]))
                {
                    while (j < tex.Length && char.IsLetter(tex[j])) j++;
                    var cmd = tex[i..j];
                    i = j;
                    switch (cmd)
                    {
                        case "\\frac" or "\\dfrac" or "\\tfrac":
                        {
                            var a = Group(tex, ref i); var b = Group(tex, ref i);
                            sb.Append(Wrap(Convert(a))).Append('/').Append(Wrap(Convert(b)));
                            break;
                        }
                        case "\\sqrt":
                        {
                            if (i < tex.Length && tex[i] == '[') { var close = tex.IndexOf(']', i); if (close > 0) i = close + 1; }
                            var a = Convert(Group(tex, ref i));
                            sb.Append('√').Append(Wrap(a));
                            break;
                        }
                        case "\\left" or "\\right" or "\\displaystyle" or "\\textstyle" or "\\limits" or "\\big" or "\\Big" or "\\bigg" or "\\Bigg":
                            break;
                        case "\\text" or "\\mathrm" or "\\mathbf" or "\\mathit" or "\\mathbb" or "\\mathcal" or "\\operatorname" or "\\textbf" or "\\mathsf" or "\\boldsymbol" or "\\vec" or "\\hat" or "\\bar" or "\\overline":
                            sb.Append(Convert(Group(tex, ref i)));
                            break;
                        default:
                            sb.Append(Symbols.Value.TryGetValue(cmd, out var glyph) ? glyph : cmd[1..]);
                            break;
                    }
                    continue;
                }
                if (j < tex.Length)
                {
                    var next = tex[j];
                    i = j + 1;
                    if (next is ',' or ';' or ':' or '!' or ' ' or '>') sb.Append(next == '!' ? "" : " ");
                    else if (next == '\\') sb.Append(' ');
                    else sb.Append(next);   // \{ \} \% \_ ...
                    continue;
                }
                i++;
                continue;
            }
            if (c is '^' or '_')
            {
                i++;
                var arg = Group(tex, ref i);
                var plain = Convert(arg).Replace(" ", "", StringComparison.Ordinal);
                var from = c == '^' ? SupFrom : SubFrom;
                var to = c == '^' ? Sup : Sub;
                if (plain.Length > 0 && plain.All(ch => from.Contains(ch))) foreach (var ch in plain) sb.Append(to[from.IndexOf(ch)]);
                else if (plain.Length > 0) sb.Append(c).Append(Wrap(plain, always: true));
                continue;
            }
            if (c is '{' or '}') { i++; continue; }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    /// <summary>The argument after a command: a {group}, a \command, or one character.</summary>
    private static string Group(string tex, ref int i)
    {
        while (i < tex.Length && tex[i] == ' ') i++;
        if (i >= tex.Length) return "";
        if (tex[i] == '{')
        {
            int depth = 0, start = i + 1;
            for (; i < tex.Length; i++)
            {
                if (tex[i] == '{') depth++;
                else if (tex[i] == '}' && --depth == 0) { var inner = tex[start..i]; i++; return inner; }
            }
            return tex[start..];
        }
        if (tex[i] == '\\')
        {
            int j = i + 1;
            while (j < tex.Length && char.IsLetter(tex[j])) j++;
            if (j == i + 1 && j < tex.Length) j++;
            var cmd = tex[i..j]; i = j; return cmd;
        }
        return tex[i++].ToString();
    }

    private static string Wrap(string s, bool always = false) =>
        always ? (s.Length == 1 ? s : "(" + s + ")") : (s.Length <= 1 || s.All(char.IsLetterOrDigit) ? s : "(" + s + ")");
}
