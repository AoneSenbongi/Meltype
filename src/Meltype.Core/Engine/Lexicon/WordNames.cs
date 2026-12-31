// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using Meltype.Engine.Text;

namespace Meltype.Engine.Lexicon;

/// <summary>What the weights call a word: the letter of its kind and its stem (v書 for 書いた).</summary>
internal static class WordNames
{
    // in the order of PosKind; the file of the weights has them
    private const string Letters = "o^npdvartcihsjxy";

    public static char Letter(PosKind kind) => Letters[(int)kind];

    /// <summary>Stands before a reading where a word has the letter of its kind.</summary>
    public const char ReadingLetter = '%';

    /// <summary>What all numbers are to the weights, and what an English word is besides itself.</summary>
    public const string Numeral = "〈数〉", English = "〈英語〉";

    public static readonly uint EnglishId = WordWeights.Id(English, Letter(PosKind.Noun));

    public static bool IsKanji(char c) => c is >= '一' and <= '龯' or '々';

    /// <summary>The part that all forms of the word share: 書 for 書い, かけ for かける. All names of people share one, and all numbers:
    /// what sentences say around a few of them holds for the many they never have.</summary>
    public static ReadOnlySpan<char> Stem(string surface, ReadOnlySpan<string> fields)
    {
        if (fields is [_, "固有名詞", "人名", ..]) return "〈人名〉";
        if (fields is [_, "数", ..] && NumberNotation.AfterNumeral(surface) is "") return Numeral;
        // 12月 is 十二月
        if (fields[0] is not ("動詞" or "形容詞")) return surface.AsSpan().ContainsAnyInRange('0', '9') ? NumberNotation.DigitsToKanji(surface) : surface;
        for (int i = surface.Length - 1; i >= 0; i--) if (IsKanji(surface[i])) return surface.AsSpan(0, i + 1);
        // a part of speech of its own: いる, する, ない
        if (fields[6] != "*") return fields[6];
        var (type, form) = (fields[4], fields[5]);
        int ending = type.StartsWith("一段", StringComparison.Ordinal) && form is "未然形" or "連用形" || form == "ガル接続" ? 0
            : form.StartsWith("仮定縮約", StringComparison.Ordinal) || fields[0] == "形容詞" && form is "連用タ接続" or "仮定形" or "未然ヌ接続" or "未然ウ接続" or "命令ｅ" ? 2 : 1;
        return surface.Length > ending ? surface.AsSpan(0, surface.Length - ending) : surface;
    }

    /// <summary>What is read for the stem (う for the 生 of 生まれ), or nothing when it has no kanji or many words share it (〈人名〉).</summary>
    public static ReadOnlySpan<char> ReadingOfStem(ReadOnlySpan<char> stem, string surface, string reading) =>
        surface.AsSpan().StartsWith(stem) && stem.ContainsAnyInRange('一', '龯') ? reading.AsSpan(0, Math.Max(0, reading.Length - (surface.Length - stem.Length))) : default;

    /// <summary>The name of a word with <see cref="WordFlags.OtherReading"/>: 歯〈し〉.</summary>
    public static string WithReading(ReadOnlySpan<char> stem, string surface, string reading) => $"{stem}〈{ReadingOfStem(stem, surface, reading)}〉";
}
