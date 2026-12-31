// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Meltype.Engine.Text;

/// <summary>Kanji numerals.</summary>
public static partial class NumberNotation
{
    private const string Digits = "〇一二三四五六七八九", Numerals = "0123456789.,０１２３４５６７８９" + Digits + "十百千万億兆";

    public static bool IsNumeral(char c) => Numerals.Contains(c);

    /// <summary>What comes after the numeral at the start of the text: 回 for 三回, nothing for 三. Null if it does not begin with one.</summary>
    public static string? AfterNumeral(string text) => text.AsSpan().TrimStart(Numerals) is var rest && rest.Length < text.Length ? rest.ToString() : null;

    /// <summary>12月 → 十二月.</summary>
    public static string DigitsToKanji(string text) => AsciiNumber().Replace(text, number => long.TryParse(number.Value, out long n) ? ToKanji(n) : number.Value);

    /// <summary>十二月 → 12月, 十万円 → 10万円. Null if the text does not begin with a numeral.</summary>
    public static string? KanjiToDigits(string text)
    {
        int length = text.TakeWhile(c => Digits.Contains(c) || c is '十' or '百' or '千').Count();
        return length > 0 && Parse(text[..length]) is { } number ? number.ToString(CultureInfo.InvariantCulture) + text[length..] : null;
    }

    private static readonly Regex AsciiNumberPattern = new("[0-9]+");
    private static Regex AsciiNumber() => AsciiNumberPattern;

    /// <summary>The number that a numeral stands for (二十八, 12), or null for one that is not written the usual way (二〇二六, 007).</summary>
    public static long? Parse(string numeral)
    {
        if (numeral.All(Kana.IsAsciiDigit)) return long.TryParse(numeral, out long value) && value.ToString(CultureInfo.InvariantCulture) == numeral ? value : null;
        long all = 0, below = 0, digit = 0;
        foreach (char c in numeral)
        {
            if (Digits.IndexOf(c) is >= 0 and var d) digit = d;
            else if ("十百千".IndexOf(c) is >= 0 and var small) (below, digit) = (below + Math.Max(digit, 1) * (int)Math.Pow(10, small + 1), 0);
            else if ("万億兆".IndexOf(c) is >= 0 and var large) (all, below, digit) = (all + (below + digit) * (long)Math.Pow(10000, large + 1), 0, 0);
            else return null;
        }
        return ToKanji(all + below + digit) == numeral ? all + below + digit : null;
    }

    public static string ToKanji(long n)
    {
        if (n == 0) return "〇";
        var units = new[] { (1_0000_0000_0000L, "兆"), (1_0000_0000L, "億"), (1_0000L, "万"), (1L, "") };
        var sb = new StringBuilder();
        if (n < 0) { sb.Append('マ').Append('イ').Append('ナ').Append('ス'); n = -n; }
        foreach (var (u, name) in units)
        {
            long part = n / u % 10000;
            if (part == 0) continue;
            sb.Append(Under10000(part)).Append(name);
        }
        return sb.ToString();
    }

    private static string Under10000(long n)
    {
        var sb = new StringBuilder();
        foreach (var (u, name) in new[] { (1000L, "千"), (100L, "百"), (10L, "十") })
        {
            long d = n / u % 10;
            if (d == 0) continue;
            if (d != 1) sb.Append(Digits[(int)d]);
            sb.Append(name);
        }
        long one = n % 10;
        if (one != 0) sb.Append(Digits[(int)one]);
        return sb.ToString();
    }
}
