// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Collections.Frozen;

namespace Meltype.Engine.Romaji;

/// <summary>One rule of a romaji table: typed <see cref="Input"/> becomes <see cref="Output"/>,
/// and <see cref="Remain"/> is kept as the start of the next unit (kk → っ + k).</summary>
public readonly record struct RomajiRule(string Input, string Output, string Remain);

/// <summary>A romaji table with prefix lookups. It does not change once it is made.</summary>
public sealed class RomajiTable
{
    // the tables are asked for parts of the typed keys
    private readonly FrozenDictionary<string, RomajiRule>.AlternateLookup<ReadOnlySpan<char>> _rules;
    /// <summary>The first keys of longer rules, and the characters that their kana can begin with.</summary>
    private readonly FrozenDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> _prefixes;

    private RomajiTable(Dictionary<string, RomajiRule> rules)
    {
        _rules = rules.ToFrozenDictionary(StringComparer.Ordinal).GetAlternateLookup<ReadOnlySpan<char>>();
        _prefixes = rules.Values.SelectMany(rule => Enumerable.Range(1, rule.Input.Length - 1).Select(length => (Keys: rule.Input[..length], Kana: rule.Output[0]))).ToLookup(p => p.Keys, p => p.Kana)
            .ToFrozenDictionary(p => p.Key, p => string.Concat(p.Distinct()), StringComparer.Ordinal).GetAlternateLookup<ReadOnlySpan<char>>();
        MaxInputLength = rules.Keys.Max(input => input.Length);
    }

    public int MaxInputLength { get; }

    public bool TryGet(ReadOnlySpan<char> input, out RomajiRule rule) => _rules.TryGetValue(input, out rule);

    /// <summary>True when some longer rule starts with <paramref name="input"/>.</summary>
    public bool IsPrefix(ReadOnlySpan<char> input) => _prefixes.ContainsKey(input);

    /// <summary>The characters that the kana can begin with whose first keys are <paramref name="input"/>.</summary>
    public string Beginnings(ReadOnlySpan<char> input) => _prefixes.TryGetValue(input, out var kana) ? kana : "";

    public bool Contains(ReadOnlySpan<char> input) => _rules.ContainsKey(input);

    /// <summary>The spellings of Microsoft IME.</summary>
    /// <param name="own">Spellings of the user, which win over the standard ones.</param>
    public static RomajiTable CreateStandard(IEnumerable<(string Input, string Output)>? own = null)
    {
        var rules = new Dictionary<string, RomajiRule>(StringComparer.Ordinal);
        AddStandard(rules);
        foreach (var (input, output) in own ?? []) if (input.Length > 0 && output.Length > 0) rules[input.ToLowerInvariant()] = new RomajiRule(input.ToLowerInvariant(), output, "");
        return new RomajiTable(rules);
    }

    private static void AddStandard(Dictionary<string, RomajiRule> rules)
    {
        void Add(string input, string output, string remain = "") => rules[input] = new RomajiRule(input, output, remain);

        void Row(string consonant, string kana)
        {
            // kana: five entries separated by ',' for a, i, u, e, o; "-" means no rule
            var parts = kana.Split(',');
            const string vowels = "aiueo";
            for (int i = 0; i < 5; i++)
                if (parts[i] != "-") Add(consonant + vowels[i], parts[i]);
        }

        Row("", "あ,い,う,え,お");
        Row("k", "か,き,く,け,こ");
        Row("s", "さ,し,す,せ,そ");
        Row("t", "た,ち,つ,て,と");
        Row("n", "な,に,ぬ,ね,の");
        Row("h", "は,ひ,ふ,へ,ほ");
        Row("m", "ま,み,む,め,も");
        Row("y", "や,い,ゆ,いぇ,よ");
        Row("r", "ら,り,る,れ,ろ");
        Row("w", "わ,うぃ,う,うぇ,を");
        Row("g", "が,ぎ,ぐ,げ,ご");
        Row("z", "ざ,じ,ず,ぜ,ぞ");
        Row("d", "だ,ぢ,づ,で,ど");
        Row("b", "ば,び,ぶ,べ,ぼ");
        Row("p", "ぱ,ぴ,ぷ,ぺ,ぽ");
        Row("c", "か,し,く,せ,こ");
        Row("q", "くぁ,くぃ,く,くぇ,くぉ");
        Row("f", "ふぁ,ふぃ,ふ,ふぇ,ふぉ");
        Row("v", "ゔぁ,ゔぃ,ゔ,ゔぇ,ゔぉ");
        Row("j", "じゃ,じ,じゅ,じぇ,じょ");
        Row("l", "ぁ,ぃ,ぅ,ぇ,ぉ");
        Row("x", "ぁ,ぃ,ぅ,ぇ,ぉ");
        Row("ky", "きゃ,きぃ,きゅ,きぇ,きょ");
        Row("sy", "しゃ,しぃ,しゅ,しぇ,しょ");
        Row("sh", "しゃ,し,しゅ,しぇ,しょ");
        Row("ty", "ちゃ,ちぃ,ちゅ,ちぇ,ちょ");
        Row("ch", "ちゃ,ち,ちゅ,ちぇ,ちょ");
        Row("cy", "ちゃ,ちぃ,ちゅ,ちぇ,ちょ");
        Row("ny", "にゃ,にぃ,にゅ,にぇ,にょ");
        Row("hy", "ひゃ,ひぃ,ひゅ,ひぇ,ひょ");
        Row("my", "みゃ,みぃ,みゅ,みぇ,みょ");
        Row("ry", "りゃ,りぃ,りゅ,りぇ,りょ");
        Row("gy", "ぎゃ,ぎぃ,ぎゅ,ぎぇ,ぎょ");
        Row("zy", "じゃ,じぃ,じゅ,じぇ,じょ");
        Row("jy", "じゃ,じぃ,じゅ,じぇ,じょ");
        Row("dy", "ぢゃ,ぢぃ,ぢゅ,ぢぇ,ぢょ");
        Row("by", "びゃ,びぃ,びゅ,びぇ,びょ");
        Row("py", "ぴゃ,ぴぃ,ぴゅ,ぴぇ,ぴょ");
        Row("fy", "ふゃ,ふぃ,ふゅ,ふぇ,ふょ");
        Row("vy", "ゔゃ,ゔぃ,ゔゅ,ゔぇ,ゔょ");
        Row("qy", "くゃ,くぃ,くゅ,くぇ,くょ");
        Row("ts", "つぁ,つぃ,つ,つぇ,つぉ");
        Row("th", "てゃ,てぃ,てゅ,てぇ,てょ");
        Row("dh", "でゃ,でぃ,でゅ,でぇ,でょ");
        Row("wh", "うぁ,うぃ,う,うぇ,うぉ");
        Row("tw", "とぁ,とぃ,とぅ,とぇ,とぉ");
        Row("dw", "どぁ,どぃ,どぅ,どぇ,どぉ");
        Row("kw", "くぁ,くぃ,くぅ,くぇ,くぉ");
        Row("qw", "くぁ,くぃ,くぅ,くぇ,くぉ");
        Row("gw", "ぐぁ,ぐぃ,ぐぅ,ぐぇ,ぐぉ");
        Row("sw", "すぁ,すぃ,すぅ,すぇ,すぉ");
        Row("zw", "ずぁ,ずぃ,ずぅ,ずぇ,ずぉ");
        Row("hw", "ふぁ,ふぃ,-,ふぇ,ふぉ");
        Row("fw", "ふぁ,ふぃ,ふぅ,ふぇ,ふぉ");
        Row("xy", "ゃ,ぃ,ゅ,ぇ,ょ");
        Row("ly", "ゃ,ぃ,ゅ,ぇ,ょ");
        Add("ye", "いぇ");
        Add("wyi", "ゐ");
        Add("wye", "ゑ");
        Add("xtu", "っ");
        Add("ltu", "っ");
        Add("xtsu", "っ");
        Add("ltsu", "っ");
        Add("xwa", "ゎ");
        Add("lwa", "ゎ");
        Add("xka", "ヵ");
        Add("lka", "ヵ");
        Add("xke", "ヶ");
        Add("lke", "ヶ");
        Add("tsu", "つ");
        Add("shi", "し");
        Add("chi", "ち");
        Add("nn", "ん");
        Add("n'", "ん");
        Add("xn", "ん");
        Add("-", "ー");
        Add("~", "〜");
        // z + key symbols (Microsoft IME compatible) and z> for the full width period
        Add("z/", "・");
        Add("z.", "…");
        Add("z,", "‥");
        Add("zh", "←");
        Add("zj", "↓");
        Add("zk", "↑");
        Add("zl", "→");
        Add("z-", "〜");
        Add("z[", "『");
        Add("z]", "』");
        Add("z>", "．");
        Add("z<", "，");

        // n before a consonant or ー is ん; doubled consonants are っ.
        Add("n-", "ん", "-");
        const string consonants = "bcdfghjklmpqrstvwxyz";
        foreach (char c in consonants)
        {
            if (c != 'y') Add("n" + c, "ん", c.ToString());
            Add($"{c}{c}", "っ", c.ToString());
        }
        // tch → っch (matcha)
        Add("tch", "っ", "ch");
    }
}
