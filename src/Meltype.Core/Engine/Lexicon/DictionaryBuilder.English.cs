// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Meltype.Engine.Romaji;
using Meltype.Engine.Text;

namespace Meltype.Engine.Lexicon;

public sealed partial class DictionaryBuilder
{
    private sealed class English
    {
        public EnglishList List;
        public EnglishMarks Marks;
        public string? Written, Katakana;
        /// <summary>The small letters are an ordinary English word (apple, zoom).</summary>
        public bool IsOrdinary;
        /// <summary>What it is in Japanese, the katakana words too.</summary>
        public IReadOnlyList<string> Meanings = [];
        public int LatinCost = RawEnglish.NoCost, KatakanaCost = RawEnglish.NoCost, SeenCost = RawEnglish.NoCost, TextCost = RawEnglish.NoCost;

        /// <summary>It is not only in the long list.</summary>
        public bool IsWellKnown => List is EnglishList.Common or EnglishList.Ambiguous || KatakanaCost != RawEnglish.NoCost;
    }

    // the word in small letters
    private readonly Dictionary<string, English> _english = new(StringComparer.Ordinal);

    /// <summary>Adds the lists of English words from <paramref name="dictionariesDir"/> (special/, engine/, or legacy tables/).</summary>
    public void AddEnglishLists(string dictionariesDir)
    {
        var romaji = new RomajiConverter(RomajiTable.CreateStandard());
        var readings = _items.Select(i => i.Reading).ToHashSet(StringComparer.Ordinal);
        var special = Path.Combine(dictionariesDir, "special");
        var engine = Path.Combine(dictionariesDir, "engine");
        var tables = Path.Combine(dictionariesDir, "tables");
        string? Find(params string[] paths) => paths.FirstOrDefault(File.Exists);
        string Require(params string[] paths) => Find(paths) ?? throw new FileNotFoundException($"Could not find dictionary table: {paths[0]}", paths[0]);
        var list = EnglishList.Common;
        foreach (var line in File.ReadLines(Require(Path.Combine(engine, "english.txt"), Path.Combine(tables, "english.txt"), Path.Combine(special, "treat-as-english.txt"), Path.Combine(dictionariesDir, "english.txt"))))
        {
            if (line.StartsWith("# ---", StringComparison.Ordinal))
                list = line.Contains("日本語由来") || line.Contains("前後が英語のときだけ") || line.Contains("ローマ字としても読めてしまう一般的な英単語") ? EnglishList.Ambiguous : EnglishList.Common;
            // many of the words listed as ambiguous do not read as romaji to the end (app);
            // "no" (の) is the most common Japanese particle and stays Ambiguous in Japanese text (still cheap in EnglishText via english-frequent.txt).
            else foreach (var word in ListedWords(line))
                AddEnglish(word, word.Equals("no", StringComparison.OrdinalIgnoreCase) ? EnglishList.Ambiguous : romaji.IsRomaji(word) ? list : EnglishList.Common);
        }
        if (Find(Path.Combine(special, "english-abbreviations.txt")) is { } abbrPath)
            foreach (var line in File.ReadLines(abbrPath))
                if (!line.StartsWith('#') && line.Split('\t') is [var abbr, ..] && abbr.Length >= 2 && abbr is not ("cuz" or "sup") && (!romaji.IsRomaji(abbr) || abbr == "fyi"))
                    AddEnglish(abbr, EnglishList.Common);
        // "dot" is a frequent tech/English word (dotとnet) alongside "net", "bit", "bot"
        AddEnglish("dot", EnglishList.Common);
        foreach (var word in ListedWords(Require(Path.Combine(special, "english-even-if-romaji.txt"), Path.Combine(tables, "english-readable.txt"), Path.Combine(dictionariesDir, "english-readable.txt")), File.ReadLines)) AddEnglish(word, EnglishList.Common);
        foreach (var word in ListedWords(Require(Path.Combine(special, "english-words.generated.txt"), Path.Combine(tables, "english-words.txt"), Path.Combine(dictionariesDir, "english-words.txt")), File.ReadLines))
        {
            AddEnglish(word, EnglishList.Rare);
            EnglishRow(word).IsOrdinary = true;
        }
        if (Find(Path.Combine(engine, "propernouns.txt"), Path.Combine(tables, "propernouns.txt"), Path.Combine(dictionariesDir, "propernouns.txt")) is { } propernounsPath)
        {
            foreach (var word in ListedWords(propernounsPath, File.ReadLines))
            {
                AddEnglish(word, romaji.IsRomaji(word) ? EnglishList.Ambiguous : EnglishList.Common);
                Write(_english[word.ToLowerInvariant()], word);
            }
        }
        // few write countries in Latin letters among Japanese: not どっかの Verde は for どっかの ver では, and Togo reads as とご to the end
        if (Find(Path.Combine(engine, "countries.generated.txt"), Path.Combine(engine, "countries.txt"), Path.Combine(tables, "countries.txt"), Path.Combine(dictionariesDir, "countries.txt")) is { } countriesPath)
            foreach (var word in ListedWords(countriesPath, File.ReadLines).Where(w => !romaji.IsRomaji(w))) AddEnglish(word, EnglishList.Rare);
        foreach (var name in (string[])["english-in-japanese.txt", "english-in-japanese-more.txt"])
            if (Find(Path.Combine(engine, name), Path.Combine(tables, name), Path.Combine(dictionariesDir, name)) is { } seenPath)
                foreach (var line in File.ReadLines(seenPath))
                    if (ListedWords(line).ToArray() is [var word, var cost]) EnglishRow(word).SeenCost = int.Parse(cost, CultureInfo.InvariantCulture);
        foreach (var function in ListedWords(Require(Path.Combine(special, "math-functions.txt"), Path.Combine(tables, "math-functions.txt"), Path.Combine(dictionariesDir, "math-functions.txt")), File.ReadLines)) AddEnglish(function + "(", EnglishList.Common);
        // the nth word of a language is about every 10nth word of its texts
        if (Find(Path.Combine(engine, "english-frequent.txt"), Path.Combine(tables, "english-frequent.txt"), Path.Combine(dictionariesDir, "english-frequent.txt")) is { } freqPath)
            foreach (var (rank, word) in ListedWords(freqPath, File.ReadLines).Index()) EnglishRow(word).TextCost = (int)(500 * Math.Log(10 * (rank + 1)));
        if (Find(Path.Combine(engine, "units.txt"), Path.Combine(tables, "units.txt"), Path.Combine(dictionariesDir, "units.txt")) is { } unitsPath)
            foreach (var word in ListedWords(unitsPath, File.ReadLines)) EnglishRow(word).Marks |= EnglishMarks.Unit;
        // Mathematical constant pi after digits (1pi, 2pi)
        EnglishRow("pi").Marks |= EnglishMarks.Unit;
        foreach (var word in ListedWords(Require(Path.Combine(engine, "english-prefixes.txt"), Path.Combine(tables, "english-prefixes.txt"), Path.Combine(special, "english-prefixes.txt"), Path.Combine(dictionariesDir, "english-prefixes.txt")), File.ReadLines)) EnglishRow(word).Marks |= EnglishMarks.Prefix;
        if (Find(Path.Combine(special, "english-before-suru.txt")) is { } beforeSuru)
            foreach (var word in ListedWords(beforeSuru, File.ReadLines)) EnglishRow(word).Marks |= EnglishMarks.BeforeSuru;
        foreach (var (spelling, surface, flags) in _spellings)
        {
            // a spelling of something else (a shortcut, a transliteration) is no English word, and the letters of a word of a narrow
            // domain (SpA, MetS) are more often something else
            if (spelling.Length < 3 || (flags & WordFlags.Rare) != 0) continue;
            bool exact = string.Equals(spelling, surface, StringComparison.OrdinalIgnoreCase);
            bool spaced = !exact && spelling.All(char.IsAsciiLetter) && surface.All(c => char.IsAsciiLetter(c) || c == ' ') && string.Equals(spelling, surface.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
            if (!exact && !spaced) continue;
            if (surface.Contains('-') && surface.Any(char.IsAsciiLetter)) AddEnglish(surface, EnglishList.Common);
            else if (spaced)
                AddEnglish(spelling, spelling.Length >= 4 && !romaji.IsRomaji(spelling) ? EnglishList.Common : _spelledNames.Contains(surface) ? EnglishList.Ambiguous : EnglishList.None);
            // the names are listed to be typed like that, also those that read as romaji to the end (ahamo)
            else if (surface.All(char.IsAsciiLetter) && (surface.Any(char.IsAsciiLetterUpper) || surface.Length >= 4 && !romaji.IsRomaji(surface)) || _spelledNames.Contains(surface))
                AddEnglish(surface, surface.Length >= 4 && !romaji.IsRomaji(surface) ? EnglishList.Common : _spelledNames.Contains(surface) ? EnglishList.Ambiguous : EnglishList.None);
            if (_spelledNames.Contains(surface) && EnglishRow(spaced ? spelling : surface) is var row && (spaced || row.Written == surface)) Write(row, surface);
        }
        foreach (var path in (string?[])[
            Find(Path.Combine(special, "katakana-spellings.generated.txt"), Path.Combine(tables, "katakana-spellings.txt"), Path.Combine(dictionariesDir, "katakana-spellings.txt")),
            Find(Path.Combine(engine, "loanwords.txt"), Path.Combine(tables, "loanwords.txt"), Path.Combine(dictionariesDir, "loanwords.txt")),
        ])
            if (path is not null)
                foreach (var line in File.ReadLines(path))
                    if (ListedWords(line).ToArray() is [var word, .. var katakana])
                        foreach (var k in katakana) _loanwords.Add((word, k));

        if (Find(Path.Combine(engine, "aliases.txt"), Path.Combine(tables, "aliases.txt"), Path.Combine(dictionariesDir, "aliases.txt")) is { } aliasesPath)
            foreach (var line in File.ReadLines(aliasesPath))
                if (!line.StartsWith('#') && line.Split('\t') is [var word, .. var japanese]) _nouns[word] = [.. japanese];
        var translationsPath = Require(Path.Combine(special, "translations.generated.txt"), Path.Combine(tables, "translations.txt"), Path.Combine(dictionariesDir, "translations.txt"));
        // the long list leaves out short words that are rare, of which the translations have many (aster, turbo, reboot)
        foreach (var word in ListedWords(translationsPath, File.ReadLines).SelectMany(part => part.Split(s_marks)))
            if (word.Length > 3 && word.All(char.IsAsciiLetter) && !romaji.IsRomaji(word)) AddEnglish(word.ToLowerInvariant(), EnglishList.Rare);
        foreach (var line in File.ReadLines(translationsPath))
            if (!line.StartsWith('#') && line.Split('\t') is [var noun, "n", var words] && !noun.All(Kana.IsHiragana))
                foreach (var word in words.ToLowerInvariant().Split(',', StringSplitOptions.TrimEntries))
                    if (word.Length >= 3 && word.All(char.IsAsciiLetter) && (_nouns.TryGetValue(word, out var nouns) ? nouns : _nouns[word] = []) is { Count: < 6 } few) few.Add(noun);
        // these keys are far more often the Japanese word (ので, 忍者, かるかん), but in an English sentence. No Japanese word reads like uniqlo
        _onlyInEnglish.UnionWith(ListedWords(Require(Path.Combine(special, "romanized-japanese.txt"), Path.Combine(tables, "japanese.txt"), Path.Combine(dictionariesDir, "japanese.txt")), File.ReadLines).Where(w => romaji.IsRomaji(w) && readings.Contains(romaji.ToKana(w))));
        Log?.Invoke($"English words: {_english.Count}");
    }

    private static void Write(English row, string word)
    {
        row.Written = word;
        bool capitalInside = word.Skip(1).Any(char.IsAsciiLetterUpper) && word.Any(char.IsAsciiLetterLower);
        if (word.Any(char.IsAsciiLetterUpper) && (capitalInside || !row.IsOrdinary)) row.Marks |= EnglishMarks.Name;
    }

    /// <summary>What is between or around the words of a translation.</summary>
    private static readonly char[] s_marks = [',', '-', '(', ')', '\'', '"', '/', '.', '!', '?', ';', ':'];

    private readonly List<(string Word, string Japanese)> _loanwords = [];

    private readonly HashSet<string> _onlyInEnglish = new(StringComparer.Ordinal);

    /// <summary>The Japanese nouns of an English word.</summary>
    private readonly Dictionary<string, List<string>> _nouns = new(StringComparer.Ordinal);

    private static IEnumerable<string> ListedWords(string path, Func<string, IEnumerable<string>> lines) => lines(path).SelectMany(ListedWords);

    /// <summary>The words of a line of a list: # begins a comment.</summary>
    internal static IEnumerable<string> ListedWords(string line)
    {
        if (line.StartsWith('#')) return [];
        int comment = line.IndexOf(" #", StringComparison.Ordinal);
        return (comment < 0 ? line : line[..comment]).Split((char[])[' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);
    }

    private English EnglishRow(string word)
    {
        ref var row = ref CollectionsMarshal.GetValueRefOrAddDefault(_english, word.ToLowerInvariant(), out _);
        return row ??= new English();
    }

    private void AddEnglish(string word, EnglishList list)
    {
        if (!word.Any(char.IsAsciiLetter)) return;
        var row = EnglishRow(word);
        if (!word.All(c => char.IsAsciiLetter(c) || c == '\''))
        {
            (row.Marks, row.Written) = (row.Marks | EnglishMarks.Symbols, word);
            return;
        }
        if (list != EnglishList.None && (row.List == EnglishList.None || list < row.List)) row.List = list;
        if (word.Any(char.IsAsciiLetterUpper)) row.Written ??= word;
    }

    /// <summary>The weight of a word in Latin letters and the Japanese word after it when the dictionary has the two as one word
    /// (Tシャツ, ToDoリスト): it makes up for most of the cost of the second.</summary>
    private const int Together = -4000;

    /// <summary>From this cost on, the words with Latin letters are names of companies and programmes.</summary>
    private const int MostlyNames = 8000;

    /// <summary>Gives the English words their costs and meanings, adds their forms, and lays them out.</summary>
    private (string[] Words, int[] RowOf, RawEnglish[] Rows, uint[] Meanings, short[] Letters) CompileEnglish(IEnumerable<Item> items, Func<string, int> store)
    {
        var katakana = new Dictionary<string, int>(StringComparer.Ordinal);
        var nouns = _nouns.SelectMany(n => n.Value).Concat(_loanwords.Select(l => l.Japanese)).Distinct().ToDictionary(n => n, _ => RawEnglish.NoCost, StringComparer.Ordinal);
        foreach (var it in items)
        {
            if ((it.Flags & (WordFlags.Symbol | WordFlags.Misspelled)) != 0) continue;
            if (it.Surface.Length >= 2 && it.Surface.All(char.IsAsciiLetter))
            {
                var row = EnglishRow(it.Surface);
                bool capitals = it.Surface.Any(char.IsAsciiLetterUpper), had = row.LatinCost != RawEnglish.NoCost, hadCapitals = (row.Marks & EnglishMarks.Capitals) != 0;
                if (had && (capitals == hadCapitals ? it.Cost >= row.LatinCost : capitals)) continue;
                row.LatinCost = it.Cost;
                row.Marks = capitals ? row.Marks | EnglishMarks.Capitals : row.Marks & ~EnglishMarks.Capitals;
            }
            else if (Pos.Kind(it.Lid) is PosKind.Noun or PosKind.ProperNoun)
            {
                if (it.Surface == Kana.ToKatakana(it.Reading)) katakana[it.Surface] = Math.Min(it.Cost, katakana.GetValueOrDefault(it.Surface, RawEnglish.NoCost));
                if (nouns.TryGetValue(it.Surface, out short known) && it.Cost < known) nouns[it.Surface] = (short)it.Cost;
            }
        }
        foreach (var (word, spelling) in _loanwords)
            if (katakana.TryGetValue(spelling, out int cost) && EnglishRow(word) is var row && cost < row.KatakanaCost) (row.KatakanaCost, row.Katakana) = (cost, spelling);
        foreach (var words in _nouns.SelectMany(n => n.Value.Select(noun => (Word: n.Key, Japanese: noun))).Concat(_loanwords.Distinct()).ToLookup(w => w.Word, w => w.Japanese))
            if (_english.TryGetValue(words.Key, out var row)) row.Meanings = [.. words];
        foreach (var (word, row) in _english.Where(w => w.Value.IsWellKnown && w.Key.Length >= 3 && w.Key.All(char.IsAsciiLetter)).ToList())
            foreach (var form in Forms(word))
            {
                var known = _english.GetValueOrDefault(form);
                if (known is { IsWellKnown: true }) continue;
                _english[form] = new English
                {
                    List = row.List,
                    LatinCost = row.LatinCost,
                    KatakanaCost = row.KatakanaCost,
                    Katakana = row.Katakana ?? word,
                    Meanings = row.Meanings,
                    Written = known?.Written,
                    Marks = row.Marks & EnglishMarks.Capitals | EnglishMarks.Form | (known?.Marks ?? 0) & EnglishMarks.Unit,
                };
            }

        foreach (var written in items.Where(it => it.Cost < MostlyNames).Select(it => it.Surface).Concat(_unread))
        {
            int latin = written.TakeWhile(char.IsAsciiLetter).Count();
            if (latin == 0 || latin == written.Length || !written.Skip(latin).All(c => Kana.IsKana(c) || Kana.IsKanji(c))) continue;
            var word = written[..latin].ToLowerInvariant();
            uint first = WordWeights.Id(_english.GetValueOrDefault(word)?.Katakana ?? word, 'n');
            foreach (var kind in (PosKind[])[PosKind.Noun, PosKind.ProperNoun, PosKind.Suffix])
                _weights[WordWeights.Next(first, WordWeights.Id(written.AsSpan(latin), WordNames.Letter(kind)))] = Together;
        }

        foreach (var word in _onlyInEnglish)
            if (_english.TryGetValue(word, out var row))
                _english[word] = new English { Written = row.Written, Meanings = row.Meanings, Katakana = row.Katakana, TextCost = Math.Min(row.TextCost, RawEnglish.JapaneseInText) };

        var sorted = _english.OrderBy(w => w.Key, StringComparer.Ordinal).ToList();
        var rowOf = new List<int>();
        var rows = new Dictionary<RawEnglish, int>();
        var meanings = new List<uint>();
        foreach (var (word, row) in sorted)
        {
            int first = meanings.Count;
            // only those that the weights know
            meanings.AddRange(row.Meanings.Append(word).Select(w => WordWeights.Id(w)).Distinct().Where(_near.Contains).Take(byte.MaxValue));
            var raw = new RawEnglish
            {
                Word = row.Katakana is null ? 0 : WordWeights.Id(row.Katakana, 'n'),
                FirstMeaning = meanings.Count == first ? 0 : first,
                MeaningCount = (byte)(meanings.Count - first),
                Written = row.Written is null ? -1 : store(row.Written),
                Japanese = Usual(row.Meanings) is { } usual ? store(usual) : -1,
                LatinCost = (short)row.LatinCost,
                KatakanaCost = (short)row.KatakanaCost,
                SeenCost = (short)row.SeenCost,
                TextCost = (short)row.TextCost,
                List = row.List,
                Marks = row.Marks,
            };
            if (!rows.TryGetValue(raw, out int at)) rows[raw] = at = rows.Count;
            rowOf.Add(at);
        }
        return ([.. sorted.Select(w => w.Key)], [.. rowOf], [.. rows.OrderBy(r => r.Value).Select(r => r.Key)], [.. meanings], LetterCosts.Count(sorted.Where(w => (w.Value.Marks & EnglishMarks.Symbols) == 0).Select(w => w.Key)));

        // what most of the lists have; of those the loanword (commit is コミット, though the sentences of the lists say 自殺)
        string? Usual(IReadOnlyList<string> japanese) => japanese.Where(j => nouns[j] != RawEnglish.NoCost).GroupBy(j => j)
            .OrderByDescending(j => j.Count()).ThenByDescending(j => katakana.ContainsKey(j.Key)).ThenBy(j => nouns[j.Key]).FirstOrDefault()?.Key;
    }

    /// <summary>The regular plural, past and -ing form of a word.</summary>
    private IEnumerable<string> Forms(string word)
    {
        char last = word[^1];
        bool isY = last == 'y' && word[^2] is not ('a' or 'e' or 'o' or 'u');
        yield return isY ? word[..^1] + "ies" : last is 's' or 'x' or 'z' || word.EndsWith("ch", StringComparison.Ordinal) || word.EndsWith("sh", StringComparison.Ordinal) ? word + "es" : word + "s";
        // stopped and running, but opened: the long list knows
        var stem = _english.ContainsKey(word + last + "ing") ? word + last : last == 'e' ? word[..^1] : word;
        yield return isY ? word[..^1] + "ied" : stem + "ed";
        yield return stem + "ing";
    }
}
