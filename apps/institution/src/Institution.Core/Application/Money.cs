using System.Globalization;
using System.Text.RegularExpressions;

namespace Institution.Core.Application;

/// <summary>
/// Exact money: signed 64-bit integers in the currency's minimum unit. Never float/double/decimal arithmetic.
/// Text in, text out: "1000.00" BRL is 100000. Amounts with more decimals than the currency allows are refused, never rounded.
/// </summary>
public static partial class Money
{
    private static readonly Dictionary<string, int> Exponents = new(StringComparer.Ordinal)
    {
        ["BRL"] = 2, ["USD"] = 2, ["EUR"] = 2, ["GBP"] = 2, ["ARS"] = 2, ["MXN"] = 2,
        ["JPY"] = 0, ["CLP"] = 0, ["KRW"] = 0, ["PYG"] = 0,
        ["KWD"] = 3, ["BHD"] = 3, ["JOD"] = 3, ["TND"] = 3,
    };

    [GeneratedRegex(@"^(\d{1,18})(?:\.(\d+))?$")] private static partial Regex Amount();
    [GeneratedRegex(@"^[A-Z]{3}$")] private static partial Regex Code();

    public static void CheckCurrency(string cur)
    {
        if (!Code().IsMatch(cur ?? "")) throw new DomainException("invalid_currency", $"'{cur}' is not a 3-letter uppercase currency code");
    }

    public static int Exponent(string cur) { CheckCurrency(cur); return Exponents.GetValueOrDefault(cur, 2); }

    public static long Parse(string s, string cur)
    {
        var e = Exponent(cur);
        var m = Amount().Match((s ?? "").Trim());
        if (!m.Success) throw new DomainException("invalid_amount", $"'{s}' is not a valid non-negative amount (digits with an optional '.' decimal part)");
        var frac = m.Groups[2].Success ? m.Groups[2].Value : "";
        if (frac.Length > e) throw new DomainException("invalid_amount", $"{cur} has {e} decimal places; '{s}' would need rounding");
        var digits = m.Groups[1].Value + frac.PadRight(e, '0');
        if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var v)) throw new DomainException("invalid_amount", "amount too large");
        return v;
    }

    /// <summary>Basis points of an amount, floored (10% = 1000 bps). Int128 intermediate: no overflow, no float.</summary>
    public static long Percent(long amount, int bps) => (long)((Int128)amount * bps / 10_000);

    /// <summary>Plain decimal text of an amount, e.g. 100000 BRL -> "1000.00".</summary>
    public static string Plain(long minor, string cur)
    {
        var e = Exponent(cur);
        var abs = minor < 0 ? -(Int128)minor : minor;
        var s = abs.ToString(CultureInfo.InvariantCulture).PadLeft(e + 1, '0');
        var text = e == 0 ? s : s[..^e] + "." + s[^e..];
        return minor < 0 ? "-" + text : text;
    }

    /// <summary>Human text: pt-BR style for BRL (R$ 1.000,00), "CODE 1,000.00" for the rest.</summary>
    public static string Display(long minor, string cur)
    {
        var plain = Plain(minor, cur);
        var neg = plain.StartsWith('-'); if (neg) plain = plain[1..];
        var parts = plain.Split('.');
        var intPart = parts[0];
        var grouped = new System.Text.StringBuilder();
        for (int i = 0; i < intPart.Length; i++)
        {
            if (i > 0 && (intPart.Length - i) % 3 == 0) grouped.Append(cur == "BRL" ? '.' : ',');
            grouped.Append(intPart[i]);
        }
        var dec = parts.Length > 1 ? (cur == "BRL" ? "," : ".") + parts[1] : "";
        var body = grouped + dec;
        return (neg ? "-" : "") + (cur == "BRL" ? "R$ " + body : cur + " " + body);
    }
}
