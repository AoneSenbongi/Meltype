// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
namespace Meltype.Engine.Lexicon;

[Flags]
public enum WordFlags : byte
{
    None = 0,
    /// <summary>A word of a narrow domain; it only appears when nothing common competes.</summary>
    Rare = 1,
    /// <summary>The reading is a short alias of the word (ぱわぽ → PowerPoint).</summary>
    Shortened = 2,
    /// <summary>The reading is a common mistake for the word; offered as a candidate, not as the first choice.</summary>
    Misspelled = 4,
    /// <summary>Emoji, kaomoji and symbols: candidates only, never part of the best path.</summary>
    Symbol = 8,
    /// <summary>Added by Meltype (not from the Mozc data): a name or a new word, which a sentence model hardly knows.</summary>
    Meltype = 16,
    /// <summary>Other words written like this are read in a more usual way (し for 歯, うまれる for 生まれる beside いきる for 生きる).</summary>
    OtherReading = 32,
    /// <summary>A word with a kanji numeral that Mozc's dictionary has more often with digits (八日, 8日).</summary>
    InDigits = 64,
    /// <summary>A <see cref="Symbol"/> that is an emoji or kaomoji (the user can turn these off; → and ℃ stay).</summary>
    Emoji = 128,
}

public enum WordClass
{
    Noun,
    ProperNoun,
    SuruNoun,
    Number,
    Counter,
    Symbol,
    Interjection,
    Adverb,
    VerbGodanK,
    VerbGodanG,
    VerbGodanS,
    VerbGodanT,
    VerbGodanN,
    VerbGodanB,
    VerbGodanM,
    VerbGodanR,
    VerbGodanW,
    VerbIchidan,
    AdjectiveI,
}

public readonly record struct WordReading(string Reading, WordFlags Flags);

/// <summary>How a word is typed in Latin letters. A rare spelling is more often Japanese (doha, zozo).</summary>
public readonly record struct WordSpelling(string Text, bool IsRare);

/// <summary>One line of a Meltype word dictionary: 表記 TAB CLASS 品詞 TAB SPELLING 綴り [RARE] TAB READING 読み [RARE|SHORTENED|MISSPELLED] …</summary>
public sealed record WordEntry(string Surface, WordClass Class, IReadOnlyList<WordSpelling> Spellings, IReadOnlyList<WordReading> Readings);

public static class WordDictionaryFile
{
    public static WordClass ParseClass(string s) => s switch
    {
        "NOUN" => WordClass.Noun,
        "PROPER_NOUN" => WordClass.ProperNoun,
        "SURU_NOUN" => WordClass.SuruNoun,
        "NUMBER" => WordClass.Number,
        "COUNTER" => WordClass.Counter,
        "SYMBOL" => WordClass.Symbol,
        "INTERJECTION" => WordClass.Interjection,
        "ADVERB" => WordClass.Adverb,
        "VERB_GODAN_K" => WordClass.VerbGodanK,
        "VERB_GODAN_G" => WordClass.VerbGodanG,
        "VERB_GODAN_S" => WordClass.VerbGodanS,
        "VERB_GODAN_T" => WordClass.VerbGodanT,
        "VERB_GODAN_N" => WordClass.VerbGodanN,
        "VERB_GODAN_B" => WordClass.VerbGodanB,
        "VERB_GODAN_M" => WordClass.VerbGodanM,
        "VERB_GODAN_R" => WordClass.VerbGodanR,
        "VERB_GODAN_W" => WordClass.VerbGodanW,
        "VERB_ICHIDAN" => WordClass.VerbIchidan,
        "ADJ_I" => WordClass.AdjectiveI,
        _ => throw new FormatException($"unknown CLASS '{s}'"),
    };

    public static string ClassName(WordClass c) => c switch
    {
        WordClass.Noun => "NOUN",
        WordClass.ProperNoun => "PROPER_NOUN",
        WordClass.SuruNoun => "SURU_NOUN",
        WordClass.Number => "NUMBER",
        WordClass.Counter => "COUNTER",
        WordClass.Symbol => "SYMBOL",
        WordClass.Interjection => "INTERJECTION",
        WordClass.Adverb => "ADVERB",
        WordClass.VerbGodanK => "VERB_GODAN_K",
        WordClass.VerbGodanG => "VERB_GODAN_G",
        WordClass.VerbGodanS => "VERB_GODAN_S",
        WordClass.VerbGodanT => "VERB_GODAN_T",
        WordClass.VerbGodanN => "VERB_GODAN_N",
        WordClass.VerbGodanB => "VERB_GODAN_B",
        WordClass.VerbGodanM => "VERB_GODAN_M",
        WordClass.VerbGodanR => "VERB_GODAN_R",
        WordClass.VerbGodanW => "VERB_GODAN_W",
        WordClass.VerbIchidan => "VERB_ICHIDAN",
        WordClass.AdjectiveI => "ADJ_I",
        _ => "NOUN",
    };

    /// <summary>Parses one line. Returns null for comments and blank lines; throws <see cref="FormatException"/>
    /// with the reason on a malformed line.</summary>
    public static WordEntry? ParseLine(string line)
    {
        // A hashtag can itself be the surface of a structured dictionary record.
        if (line.Length == 0 || line[0] == '#' && !line.Contains("\tCLASS ", StringComparison.Ordinal)) return null;
        var fields = line.Split('\t');
        if (fields.Length < 2) throw new FormatException("expected 表記 TAB CLASS …");
        var surface = fields[0];
        if (surface.Length == 0) throw new FormatException("empty surface");
        WordClass? cls = null;
        var spellings = new List<WordSpelling>();
        var readings = new List<WordReading>();
        for (int i = 1; i < fields.Length; i++)
        {
            var f = fields[i];
            if (f.Length == 0) continue;
            var parts = f.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            switch (parts[0])
            {
                case "CLASS":
                    if (parts.Length < 2) throw new FormatException("CLASS without a value");
                    cls = ParseClass(parts[1]);
                    break;
                case "SPELLING":
                    if (parts.Length < 2) throw new FormatException("SPELLING without a value");
                    spellings.Add(new WordSpelling(parts[1], parts.AsSpan(2).Contains("RARE")));
                    break;
                case "READING":
                    if (parts.Length < 2) throw new FormatException("READING without a value");
                    var flags = WordFlags.None;
                    for (int k = 2; k < parts.Length; k++)
                    {
                        flags |= parts[k] switch
                        {
                            "RARE" => WordFlags.Rare,
                            "SHORTENED" => WordFlags.Shortened,
                            "MISSPELLED" => WordFlags.Misspelled,
                            _ => throw new FormatException($"unknown reading flag '{parts[k]}'"),
                        };
                    }
                    readings.Add(new WordReading(parts[1], flags));
                    break;
                default:
                    throw new FormatException($"unknown field '{parts[0]}'");
            }
        }
        if (cls is null) throw new FormatException("missing CLASS");
        return new WordEntry(surface, cls.Value, spellings, readings);
    }

    public static IEnumerable<WordEntry> Parse(IEnumerable<string> lines, string sourceName = "")
    {
        int n = 0;
        foreach (var line in lines)
        {
            n++;
            WordEntry? e;
            try
            {
                e = ParseLine(line.TrimEnd('\r'));
            }
            catch (FormatException ex)
            {
                throw new FormatException($"{sourceName}:{n}: {ex.Message}", ex);
            }
            if (e is not null) yield return e;
        }
    }
}
