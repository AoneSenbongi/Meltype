// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Globalization;
using System.Text;

namespace Meltype.Engine.Text;

/// <summary>How numbers are said.</summary>
internal static class SpokenNumbers
{
    private static readonly (string Kana, int Value)[] s_words =
    [
        ("せん", 1000), ("にせん", 2000), ("さんぜん", 3000), ("よんせん", 4000), ("ごせん", 5000),
        ("ろくせん", 6000), ("ななせん", 7000), ("はっせん", 8000), ("きゅうせん", 9000),
        ("ひゃく", 100), ("にひゃく", 200), ("さんびゃく", 300), ("よんひゃく", 400), ("ごひゃく", 500),
        ("ろっぴゃく", 600), ("ななひゃく", 700), ("はっぴゃく", 800), ("きゅうひゃく", 900),
        ("じゅう", 10), ("にじゅう", 20), ("さんじゅう", 30), ("よんじゅう", 40), ("ごじゅう", 50),
        ("ろくじゅう", 60), ("ななじゅう", 70), ("はちじゅう", 80), ("きゅうじゅう", 90),
        ("いち", 1), ("に", 2), ("さん", 3), ("よん", 4), ("よ", 4), ("ご", 5), ("ろく", 6),
        ("なな", 7), ("しち", 7), ("はち", 8), ("きゅう", 9), ("く", 9),
    ];

    /// <summary>The numbers of more than one word in kana (にじゅうご) that begin at <paramref name="start"/>, and how many digits each
    /// has from its first to the last that is not 0. The dictionary has the words they are made of, but each is as rare there as it is
    /// by itself, so that a long number loses to anything (に十五日 for 二十五日). From 万 on the words are cheap.</summary>
    public static IEnumerable<(int End, string Kanji, string Digits, int Length)> At(string reading, int start) =>
        from number in Below(int.MaxValue, reading, start)
            // the dictionary does not have にじゅっ either
        where number.Words > 1 || number.Value >= 10 && reading[number.End - 1] == 'っ'
        let digits = number.Value.ToString(CultureInfo.InvariantCulture)
        select (number.End, NumberNotation.ToKanji(number.Value), digits, digits.TrimEnd('0').Length);

    private static IEnumerable<(int End, int Value, int Words)> Below(int limit, string reading, int start)
    {
        foreach (var (kana, value) in s_words)
        {
            int end = start + kana.Length;
            if (value >= limit || end > reading.Length || !IsSaid(kana, reading.AsSpan(start, kana.Length), reading.AsSpan(end))) continue;
            yield return (end, value, 1);
            int place = value >= 1000 ? 1000 : value >= 100 ? 100 : value >= 10 ? 10 : 1;
            foreach (var rest in place > 1 ? Below(place, reading, end) : []) yield return (rest.End, value + rest.Value, rest.Words + 1);
        }
    }

    private static bool IsSaid(string word, ReadOnlySpan<char> kana, ReadOnlySpan<char> after) => word switch
    {
        // よじ, くにん
        "よ" => kana is "よ" && after is ['じ' or 'に' or 'ね' or 'え', ..],
        "く" => kana is "く" && after is ['じ' or 'に' or 'ね', ..],
        _ => kana.SequenceEqual(word)
            // いっかい, ろっぴき, じゅっぷん, ひゃっこ
            || word is [.., 'ち' or 'く' or 'う'] and not ("しち" or "きゅう") && kana[^1] == 'っ' && kana[..^1].SequenceEqual(word.AsSpan(0, word.Length - 1))
                && after.Length > 0 && (KRow + SRow + TRow + PRow).Contains(after[0]),
    };

    private const string KRow = "かきくけこ", SRow = "さしすせそ", TRow = "たちつてと", HRow = "はひふへほ", PRow = "ぱぴぷぺぽ";

    /// <summary>A numeral (or 何 and 数) and what it counts as they are said together: さんぼん for 三本, if <paramref name="reading"/> is ほん.
    /// Null if it is a form that follows from another of the <paramref name="readings"/> of the counter (ぼん), and where a word of its own
    /// says it (ふたり, みっか).</summary>
    public static string? Read(string numeral, string counter, string reading, IReadOnlyCollection<string> readings)
    {
        bool what = numeral == "何", some = numeral == "数";
        // what comes after 何 changes like after 3, and after 数 as little as after 5
        if ((what ? 3 : some ? 5 : NumberNotation.Parse(numeral)) is not (> 0 and < 1_0000_0000 and var number) || Plain(reading, readings) != reading) return null;
        // ひとり, みっか, みっつ
        if (reading == "つ" || counter[0] == '人' && (number is 1 or 2 || reading[0] == 'り')
            || counter[0] == '日' && (!what && !some && number is >= 2 and <= 10 or 14 or 20 or 24 || !reading.StartsWith("にち", StringComparison.Ordinal))) return null;
        if (some && counter[0] == '日') reading = "じつ" + reading["にち".Length..];

        long last = 1;
        while (number / last % 10 == 0) last *= 10;
        long digit = last == 1 ? number % 10 : 0;
        char first = reading[0];
        var h = Kana.IsKatakana(counter[0]) ? "" : HRow; // はちふぃーと
        // いっかい, ろっかい, but ろくさつ
        bool pops = digit is 1 or 8 || last == 10 ? (KRow + SRow + TRow + h).Contains(first) : (digit == 6 || last == 100) && (KRow + h).Contains(first);
        if (h.Contains(first))
        {
            // さんぼん, but さんぷん and よんぷん
            if (!pops && (digit == 3 || last >= 1000) && "本匹杯遍俵".Contains(counter[0])) reading = Changed(HRow, "ばびぶべぼ");
            else if (pops || digit == 3 || last >= 1000 || digit == 4 && first == 'ふ') reading = Changed(HRow, PRow);
        }
        else if (digit == 3 && Changed(KRow + SRow, "がぎぐげござじずぜぞ") is var voiced && readings.Contains(voiced)) reading = voiced; // さんがい
        if (Kana.IsAsciiDigit(numeral[0])) return numeral + reading;
        if (what || some) return (what ? "なん" : "すう") + reading;

        bool month = reading == "がつ", hour = counter[0] == '時';
        var kana = digit switch
        {
            4 when month => "し",
            4 when first is 'じ' or 'に' or 'ね' or 'え' => "よ",
            7 when month || hour && reading != "じかん" => "しち",
            9 when month || hour => "く",
            _ => null,
        };
        var said = InKana(kana is null ? number : number - digit) + kana;
        return (pops ? said[..^1] + 'っ' : said) + reading;

        string Changed(string row, string to) => row.IndexOf(first) is >= 0 and var i ? to[i] + reading[1..] : reading;
    }

    /// <summary>ほん for ぼん and ぽん. 分 is ぶん too, which is no form of ふん.</summary>
    internal static string Plain(string reading, IReadOnlyCollection<string> readings)
    {
        int i = "がぎぐげござじずぜぞばびべぼぱぴぷぺぽ".IndexOf(reading[0]);
        if (i < 0) return reading;
        var plain = "かきくけこさしすせそはひへほはひふへほ"[i] + reading[1..];
        // 三羽 is さんば as well as さんわ
        return readings.Contains(plain) ? plain : reading is "ば" or "ぱ" && readings.Contains("わ") ? "わ" : reading;
    }

    private static string InKana(long number)
    {
        if (number >= 10000) return InKana(number / 10000) + "まん" + InKana(number % 10000);
        var kana = new StringBuilder();
        for (int place = 1000; place > 0; place /= 10)
            if (number / place % 10 * place is > 0 and var value) kana.Append(Array.Find(s_words, w => w.Value == value).Kana);
        return kana.ToString();
    }
}
