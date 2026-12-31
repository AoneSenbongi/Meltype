// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Text;

namespace Meltype.Engine.Text;

/// <summary>Character class helpers and conversions between hiragana, katakana and widths.</summary>
public static class Kana
{
    public static bool IsHiragana(char c) => c is >= '\u3041' and <= '\u3096' || c is 'ー' or 'ゝ' or 'ゞ' or 'ゔ';
    public static bool IsKatakana(char c) => c is >= '\u30A1' and <= '\u30FA' || c is 'ー' or 'ヽ' or 'ヾ';
    public static bool IsHalfWidthKatakana(char c) => c is >= '\uFF66' and <= '\uFF9F';
    public static bool IsKana(char c) => IsHiragana(c) || IsKatakana(c);
    public static bool IsKanji(char c) => c is >= '\u4E00' and <= '\u9FFF' || c is >= '\u3400' and <= '\u4DBF' || c is '々' or '〆' or 'ヶ' || char.IsSurrogate(c);
    public static bool IsAsciiLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
    public static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';

    public static bool IsAllHiragana(ReadOnlySpan<char> s)
    {
        if (s.IsEmpty) return false;
        foreach (var c in s) if (!IsHiragana(c)) return false;
        return true;
    }

    public static bool IsAllKatakana(ReadOnlySpan<char> s)
    {
        if (s.IsEmpty) return false;
        foreach (var c in s) if (!IsKatakana(c)) return false;
        return true;
    }

    public static string ToKatakana(ReadOnlySpan<char> s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is >= '\u3041' and <= '\u3096') sb.Append((char)(c + 0x60));
            else if (c == 'ゝ') sb.Append('ヽ');
            else if (c == 'ゞ') sb.Append('ヾ');
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public static char ToHiragana(char c) => c is >= '\u30A1' and <= '\u30F6' ? (char)(c - 0x60) : c;

    public static string ToHiragana(ReadOnlySpan<char> s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is >= '\u30A1' and <= '\u30F6') sb.Append((char)(c - 0x60));
            else if (c == 'ヽ') sb.Append('ゝ');
            else if (c == 'ヾ') sb.Append('ゞ');
            else if (IsHalfWidthKatakana(c) || c is >= '\uFF61' and <= '\uFF65')
            {
                // handled by full width conversion first
                sb.Append(ToHiragana(HalfToFullKatakana(c.ToString())));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static readonly string FullKanaForHalf =
        "ヲァィゥェォャュョッーアイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワン";

    private static readonly Dictionary<char, string> FullToHalfKana = BuildFullToHalf();

    private static Dictionary<char, string> BuildFullToHalf()
    {
        var map = new Dictionary<char, string>();
        for (int i = 0; i < FullKanaForHalf.Length; i++)
            map[FullKanaForHalf[i]] = ((char)(0xFF66 + i)).ToString();
        const string voiced = "ガギグゲゴザジズゼゾダヂヅデドバビブベボ";
        const string voicedBase = "カキクケコサシスセソタチツテトハヒフヘホ";
        for (int i = 0; i < voiced.Length; i++) map[voiced[i]] = map[voicedBase[i]] + "ﾞ";
        const string semi = "パピプペポ";
        const string semiBase = "ハヒフヘホ";
        for (int i = 0; i < semi.Length; i++) map[semi[i]] = map[semiBase[i]] + "ﾟ";
        map['ヴ'] = "ｳﾞ";
        map['ヮ'] = "ﾜ";
        map['ヵ'] = "ｶ";
        map['ヶ'] = "ｹ";
        map['ヰ'] = "ｲ";
        map['ヱ'] = "ｴ";
        map['ヷ'] = "ﾜﾞ";
        map['ヺ'] = "ｦﾞ";
        map['。'] = "｡";
        map['「'] = "｢";
        map['」'] = "｣";
        map['、'] = "､";
        map['・'] = "･";
        map['゛'] = "ﾞ";
        map['゜'] = "ﾟ";
        return map;
    }

    public static string ToHalfWidthKatakana(ReadOnlySpan<char> s)
    {
        var kata = ToKatakana(s);
        var sb = new StringBuilder(kata.Length * 2);
        foreach (var c in kata)
        {
            if (FullToHalfKana.TryGetValue(c, out var h)) sb.Append(h);
            else sb.Append(ToHalfWidthChar(c));
        }
        return sb.ToString();
    }

    public static string HalfToFullKatakana(ReadOnlySpan<char> s)
    {
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is >= '\uFF66' and <= '\uFF9D')
            {
                char full = FullKanaForHalf[c - 0xFF66];
                if (i + 1 < s.Length && s[i + 1] == 'ﾞ')
                {
                    if (full == 'ウ') { sb.Append('ヴ'); i++; continue; }
                    int idx = "カキクケコサシスセソタチツテトハヒフヘホ".IndexOf(full);
                    if (idx >= 0) { sb.Append("ガギグゲゴザジズゼゾダヂヅデドバビブベボ"[idx]); i++; continue; }
                }
                if (i + 1 < s.Length && s[i + 1] == 'ﾟ')
                {
                    int idx = "ハヒフヘホ".IndexOf(full);
                    if (idx >= 0) { sb.Append("パピプペポ"[idx]); i++; continue; }
                }
                sb.Append(full);
            }
            else if (c == 'ﾞ') sb.Append('゛');
            else if (c == 'ﾟ') sb.Append('゜');
            else if (c == '｡') sb.Append('。');
            else if (c == '｢') sb.Append('「');
            else if (c == '｣') sb.Append('」');
            else if (c == '､') sb.Append('、');
            else if (c == '･') sb.Append('・');
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>ASCII printable to full width (Ａ, ０, ！ …). Space becomes the ideographic space.</summary>
    public static char ToFullWidthChar(char c) => c switch
    {
        ' ' => '\u3000',
        >= '!' and <= '~' => (char)(c + 0xFEE0),
        _ => c,
    };

    public static char ToHalfWidthChar(char c) => c switch
    {
        '\u3000' => ' ',
        >= '\uFF01' and <= '\uFF5E' => (char)(c - 0xFEE0),
        '”' or '“' => '"',
        '’' or '‘' => '\'',
        'ー' => '-',
        '。' => '.',
        '、' => ',',
        '「' => '[',
        '」' => ']',
        '・' => '/',
        _ => c,
    };

    public static string ToFullWidth(ReadOnlySpan<char> s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(ToFullWidthChar(c));
        return sb.ToString();
    }

    public static string ToHalfWidth(ReadOnlySpan<char> s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(c is >= '\uFF01' and <= '\uFF5E' or '\u3000' ? ToHalfWidthChar(c) : c);
        return sb.ToString();
    }

    /// <summary>Hiragana reading → romaji in Hepburn style, used for spelling lookups and displays.</summary>
    public static string ToRomaji(ReadOnlySpan<char> hiragana)
    {
        var sb = new StringBuilder(hiragana.Length * 2);
        var s = ToHiragana(hiragana);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == 'っ' && i + 1 < s.Length)
            {
                var next = RomajiOf(s, i + 1, out _);
                if (next.Length > 0 && char.IsAsciiLetter(next[0]) && "aiueo".IndexOf(next[0]) < 0)
                {
                    sb.Append(next.StartsWith("ch", StringComparison.Ordinal) ? 't' : next[0]);
                    continue;
                }
            }
            if (c == 'ー')
            {
                sb.Append('-');
                continue;
            }
            var r = RomajiOf(s, i, out int used);
            sb.Append(r);
            i += used - 1;
        }
        return sb.ToString();
    }

    private static readonly Dictionary<string, string> RomajiMap = BuildRomajiMap();

    private static Dictionary<string, string> BuildRomajiMap()
    {
        var m = new Dictionary<string, string>
        {
            ["あ"] = "a",
            ["い"] = "i",
            ["う"] = "u",
            ["え"] = "e",
            ["お"] = "o",
            ["か"] = "ka",
            ["き"] = "ki",
            ["く"] = "ku",
            ["け"] = "ke",
            ["こ"] = "ko",
            ["さ"] = "sa",
            ["し"] = "shi",
            ["す"] = "su",
            ["せ"] = "se",
            ["そ"] = "so",
            ["た"] = "ta",
            ["ち"] = "chi",
            ["つ"] = "tsu",
            ["て"] = "te",
            ["と"] = "to",
            ["な"] = "na",
            ["に"] = "ni",
            ["ぬ"] = "nu",
            ["ね"] = "ne",
            ["の"] = "no",
            ["は"] = "ha",
            ["ひ"] = "hi",
            ["ふ"] = "fu",
            ["へ"] = "he",
            ["ほ"] = "ho",
            ["ま"] = "ma",
            ["み"] = "mi",
            ["む"] = "mu",
            ["め"] = "me",
            ["も"] = "mo",
            ["や"] = "ya",
            ["ゆ"] = "yu",
            ["よ"] = "yo",
            ["ら"] = "ra",
            ["り"] = "ri",
            ["る"] = "ru",
            ["れ"] = "re",
            ["ろ"] = "ro",
            ["わ"] = "wa",
            ["ゐ"] = "wi",
            ["ゑ"] = "we",
            ["を"] = "wo",
            ["ん"] = "n",
            ["が"] = "ga",
            ["ぎ"] = "gi",
            ["ぐ"] = "gu",
            ["げ"] = "ge",
            ["ご"] = "go",
            ["ざ"] = "za",
            ["じ"] = "ji",
            ["ず"] = "zu",
            ["ぜ"] = "ze",
            ["ぞ"] = "zo",
            ["だ"] = "da",
            ["ぢ"] = "di",
            ["づ"] = "du",
            ["で"] = "de",
            ["ど"] = "do",
            ["ば"] = "ba",
            ["び"] = "bi",
            ["ぶ"] = "bu",
            ["べ"] = "be",
            ["ぼ"] = "bo",
            ["ぱ"] = "pa",
            ["ぴ"] = "pi",
            ["ぷ"] = "pu",
            ["ぺ"] = "pe",
            ["ぽ"] = "po",
            ["ぁ"] = "xa",
            ["ぃ"] = "xi",
            ["ぅ"] = "xu",
            ["ぇ"] = "xe",
            ["ぉ"] = "xo",
            ["ゃ"] = "xya",
            ["ゅ"] = "xyu",
            ["ょ"] = "xyo",
            ["っ"] = "xtsu",
            ["ゎ"] = "xwa",
            ["ゔ"] = "vu",
        };
        string[] yoonBase = ["き", "し", "ち", "に", "ひ", "み", "り", "ぎ", "じ", "ぢ", "び", "ぴ"];
        string[] yoonRoma = ["ky", "sh", "ch", "ny", "hy", "my", "ry", "gy", "j", "dy", "by", "py"];
        for (int i = 0; i < yoonBase.Length; i++)
        {
            m[yoonBase[i] + "ゃ"] = yoonRoma[i] + "a";
            m[yoonBase[i] + "ゅ"] = yoonRoma[i] + "u";
            m[yoonBase[i] + "ょ"] = yoonRoma[i] + "o";
        }
        m["しぇ"] = "she"; m["ちぇ"] = "che"; m["じぇ"] = "je";
        m["ふぁ"] = "fa"; m["ふぃ"] = "fi"; m["ふぇ"] = "fe"; m["ふぉ"] = "fo";
        m["てぃ"] = "thi"; m["でぃ"] = "dhi"; m["とぅ"] = "twu"; m["どぅ"] = "dwu";
        m["うぃ"] = "wi"; m["うぇ"] = "we"; m["うぉ"] = "who";
        m["ゔぁ"] = "va"; m["ゔぃ"] = "vi"; m["ゔぇ"] = "ve"; m["ゔぉ"] = "vo";
        m["つぁ"] = "tsa"; m["つぃ"] = "tsi"; m["つぇ"] = "tse"; m["つぉ"] = "tso";
        return m;
    }

    private static string RomajiOf(string s, int i, out int used)
    {
        if (i + 1 < s.Length && RomajiMap.TryGetValue(s.Substring(i, 2), out var two))
        {
            used = 2;
            return two;
        }
        used = 1;
        if (RomajiMap.TryGetValue(s[i].ToString(), out var one))
        {
            if (one == "n" && i + 1 < s.Length && "あいうえおやゆよな".Contains(s[i + 1])) return "n'";
            return one;
        }
        return s[i].ToString();
    }
}
