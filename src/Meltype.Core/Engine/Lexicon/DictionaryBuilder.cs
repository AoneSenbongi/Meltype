// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Meltype.Engine.Text;

namespace Meltype.Engine.Lexicon;

/// <summary>Compiles meltype.dic from the Mozc OSS data (fetched by tools/fetch_mozc_data.py), the Mozc-UT dictionaries
/// (tools/fetch_ut_dictionaries.py) and the Meltype word dictionaries (dictionaries/words, dictionaries/special).</summary>
public sealed partial class DictionaryBuilder
{
    private readonly record struct Item(string Reading, string Surface, ushort Lid, ushort Rid, short Cost, WordFlags Flags);

    private readonly List<Item> _items = new(1_500_000);
    private readonly List<(string Spelling, string Surface, WordFlags Flags)> _spellings = [];
    /// <summary>The proper nouns of the word dictionaries that have a spelling.</summary>
    private readonly HashSet<string> _spelledNames = new(StringComparer.Ordinal);
    /// <summary>Words that do not come from typing kana: main関数 is only what a word typed in Latin letters joins with.</summary>
    private readonly List<string> _unread = [];
    private PosTable? _pos;
    private short[]? _connection;
    private byte[]? _boundary;
    private Conjugation? _conjugation;
    private readonly List<string> _info = [];
    public Action<string>? Log { get; set; }

    public PosTable Pos => _pos ?? throw new InvalidOperationException("load the Mozc data first");

    /// <summary>Reads id.def, the connection matrix, segmenter rules, cforms and dictionary00-09 from <paramref name="mozcDataDir"/>
    /// (the src/data directory of Mozc, with dictionary_oss/ and rules/).</summary>
    public void LoadMozc(string mozcDataDir)
    {
        string D(string rel) => Path.Combine(mozcDataDir, rel);
        _pos = new PosTable([.. PosTable.ParseIdDef(File.ReadLines(D("dictionary_oss/id.def"))).Features, BeforeDa]);
        Log?.Invoke($"pos ids: {_pos.Count}");
        _connection = ReadConnection(D("dictionary_oss/connection_single_column.txt"), _pos);
        // Mozc cuts 二|匹. As one bunsetsu it is chosen, and learned, as one: 二匹, 2匹
        _boundary = SegmenterRules.Parse(["名詞,数 名詞,接尾,助数詞 false", .. File.ReadLines(D("rules/segmenter.def"))]).Compile(_pos);
        _conjugation = Conjugation.Parse(File.ReadLines(D("rules/cforms.def")));
        int count = 0;
        for (int i = 0; i < 10; i++)
        {
            foreach (var line in File.ReadLines(D($"dictionary_oss/dictionary{i:00}.txt")))
            {
                var f = line.Split('\t');
                if (f.Length < 5) continue;
                var cost = Math.Clamp(int.Parse(f[3], CultureInfo.InvariantCulture), short.MinValue, short.MaxValue);
                _items.Add(new Item(f[0], f[4], ushort.Parse(f[1], CultureInfo.InvariantCulture), ushort.Parse(f[2], CultureInfo.InvariantCulture), (short)cost, WordFlags.None));
                count++;
            }
        }
        _info.Add($"mozc-entries={count}");
        Log?.Invoke($"mozc entries: {count}");
        DropMisreadNumbers();
    }

    /// <summary>一晩 is ひとばん. Mozc's dictionary has the usual reading of the number for such words too, and いちばん is 一番.</summary>
    private void DropMisreadNumbers()
    {
        var words = _items.Where(i => i.Surface is ['一' or '二', _, ..]).Select(i => (i.Surface, i.Reading)).ToHashSet();
        _items.RemoveAll(i => Pos.Kind(i.Lid) == PosKind.Number && (HasOwn(i, '一', "いち", "ひと") || HasOwn(i, '二', "に", "ふた")));

        bool HasOwn(Item word, char numeral, string usual, string own) => word.Surface[0] == numeral && word.Reading.StartsWith(usual, StringComparison.Ordinal)
            && words.Contains((word.Surface, own + word.Reading[usual.Length..]));
    }

    /// <summary>The Mozc data has 切っ (た) and 飲ん、泳い (だ) in one class, so 飲んた was as good as 飲んだ. The second kind gets a
    /// class of its own.</summary>
    internal const string BeforeTa = "動詞,自立,*,*,五段動詞,連用タ接続,*", BeforeDa = "動詞,自立,*,*,五段動詞,連用タ接続,だ";

    private static short[] ReadConnection(string path, PosTable pos)
    {
        using var r = new StreamReader(path);
        int n = pos.Count, size = int.Parse(r.ReadLine()!.Trim(), CultureInfo.InvariantCulture);
        if (size != n - 1) throw new InvalidDataException($"connection matrix size {size} does not match id.def ({n - 1})");
        var m = new short[n * n];
        for (int left = 0; left < size; left++)
            for (int right = 0; right < size; right++)
            {
                var line = r.ReadLine() ?? throw new InvalidDataException("connection matrix is truncated");
                m[left * n + right] = (short)Math.Clamp(int.Parse(line, CultureInfo.InvariantCulture), short.MinValue, short.MaxValue);
            }
        FillUnseen(m, size, pos);
        FillSpoken(m, n, pos);
        int ta = pos.Find(BeforeTa), da = pos.Find(BeforeDa);
        for (int left = 0; left < n; left++) m[left * n + da] = m[left * n + ta];
        Array.Copy(m, ta * n, m, da * n, n);
        for (int left = 0; left < n; left++)
        {
            if (pos.Fields(left) is not [.., var type, "連用タ接続", _]) continue;
            // だ、で、どく、じゃう, or た、て、とく、ちゃう
            var never = left == da || type is "五段・ガ行" or "五段・ナ行" or "五段・バ行" or "五段・マ行" ? "たてとち" : "だでどじ";
            for (int right = 0; right < n; right++)
                if (pos.Fields(right) is [.., [var first, ..]] && never.Contains(first)) m[left * n + right] = short.MaxValue;
        }
        return m;
    }

    /// <summary>After a part of speech that Mozc's texts never had (はず, 第, 捺せ) its table lets every word follow for nothing, so
    /// はず|捺せ|る won against 外さ|せる. What follows it is taken from its nearest relatives, the classes with the most fields in
    /// common.</summary>
    private static void FillUnseen(short[] m, int size, PosTable pos)
    {
        int n = pos.Count;
        var unseen = Enumerable.Range(0, size).Where(left => m.AsSpan(left * n, size).IndexOfAnyExcept((short)0) < 0).ToHashSet();
        foreach (int left in unseen)
        {
            var relatives = Enumerable.Range(0, size).Where(id => !unseen.Contains(id))
                .GroupBy(id => pos.Fields(id).ToArray().Zip(pos.Fields(left).ToArray()).Count(f => f.First == f.Second)).MaxBy(g => g.Key)!.ToArray();
            for (int right = 0; right < size; right++) m[left * n + right] = (short)relatives.Average(id => m[id * n + right]);
        }
    }

    /// <summary>入りゃ says what 入れば does, but the texts that Mozc's table was made from hardly had it: what may come before it is
    /// taken from 入れ(ば).</summary>
    private static void FillSpoken(short[] m, int n, PosTable pos)
    {
        for (int right = 0; right < n; right++)
        {
            if (pos.Fields(right) is not [.., ['仮', '定', '縮', '約', ..] spoken, _]) continue;
            int written = pos.Find(pos.Feature(right).Replace(spoken, "仮定形", StringComparison.Ordinal));
            if (written < 0) continue;
            for (int left = 0; left < n; left++) m[left * n + right] = Math.Min(m[left * n + right], m[left * n + written]);
        }
    }

    /// <summary>Base costs. Mozc's common words are around 2000-5000; a Meltype word should be found when Mozc has
    /// nothing, and should not beat a common word unless it is marked preferred.</summary>
    public static int BaseCost(WordClass cls) => cls switch
    {
        WordClass.ProperNoun => 3800,
        WordClass.Symbol => 7000,
        _ => 3400,
    };

    public static int FlagCost(WordFlags flags) =>
        ((flags & WordFlags.Rare) != 0 ? 2600 : 0) +
        ((flags & WordFlags.Shortened) != 0 ? 1800 : 0) +
        ((flags & WordFlags.Misspelled) != 0 ? 5200 : 0);

    /// <summary>Cost added to every Mozc-UT word, so a word of the Mozc dictionary with the same reading comes first.</summary>
    public const int UtCostOffset = 1000;

    /// <summary>Cost added to a Mozc-UT word as it is written with marks that its reading does not tell.</summary>
    private const int UnreadMarks = 1000;

    /// <summary>Adds a Mozc-UT dictionary (reading, 0000, 0000, cost, surface per line). The POS ids of these files are
    /// placeholders: the words are given <paramref name="posFeature"/> (a noun). Words the Mozc dictionary already has
    /// with the same reading, numbers with a counter, and lines whose reading is not hiragana, are left out. Thousands of
    /// the words are titles that are sentences as well (何それ?美味しいの?): without their marks they come first.</summary>
    public int AddUtDictionary(string path, string posFeature)
    {
        var pos = Pos;
        int id = pos.Find(posFeature);
        if (id < 0) throw new InvalidDataException($"no part of speech {posFeature} in id.def");
        _mozcWords ??= _items.Where(i => (i.Flags & WordFlags.Meltype) == 0).Select(i => (i.Reading, i.Surface)).ToHashSet();
        int added = 0, skipped = 0;
        foreach (var line in File.ReadLines(path))
        {
            var f = line.Split('\t');
            if (f.Length < 5 || !int.TryParse(f[3], CultureInfo.InvariantCulture, out var cost)) { skipped++; continue; }
            string reading = f[0], surface = f[4];
            if (!IsReading(reading) || reading.Length > 32 || surface.Length is 0 or > 48 || surface.Any(char.IsControl)
                || surface.Any(IsForeignScript) || _mozcWords.Contains((reading, surface)) || IsNumberAndCounter(reading, surface))
            {
                skipped++;
                continue;
            }
            cost += UtCostOffset;
            if (WithoutUnreadMarks(surface) is { Length: > 0 } plain && plain != surface)
            {
                if (!_mozcWords.Contains((reading, plain))) Add(plain);
                cost += UnreadMarks;
            }
            Add(surface);

            void Add(string written)
            {
                _items.Add(new Item(reading, written, (ushort)id, (ushort)id, (short)Math.Clamp(cost, 0, short.MaxValue), WordFlags.None));
                added++;
            }
        }
        _info.Add($"{Path.GetFileName(path)}={added}");
        Log?.Invoke($"{Path.GetFileName(path)}: {added} (left out {skipped})");
        return added;
    }

    private HashSet<(string, string)>? _mozcWords;

    /// <summary>The marks after a Latin word stay: they part the words as well (Hey!Say!JUMP).</summary>
    private static string WithoutUnreadMarks(string surface)
    {
        var text = new StringBuilder(surface.Length);
        bool latin = false;
        foreach (char c in surface)
        {
            if (!"!?！？、。".Contains(c)) latin = char.IsAsciiLetterOrDigit(c);
            else if (!latin) continue;
            text.Append(c);
        }
        return text.ToString();
    }

    /// <summary>25日, 二匹: the converter puts it together, and would never do so if it were a word.</summary>
    private bool IsNumberAndCounter(string reading, string surface)
    {
        if (NumberNotation.AfterNumeral(surface) is not { Length: > 0 } counter) return false;
        var numeral = surface[..^counter.Length];
        return Enumerable.Range(1, reading.Length - 1).Any(i => _mozcWords!.Contains((reading[i..], counter))
            && (_mozcWords.Contains((reading[..i], numeral)) || SpokenNumbers.At(reading, 0).Any(n => n.End == i && (n.Digits == numeral || n.Kanji == numeral))));
    }

    /// <summary>Letters of scripts Japanese text does not use (Hangul, Hebrew, Arabic, Devanagari, Thai). Words written
    /// in them come from names and transliterations in the Mozc-UT sources; a Japanese font often cannot draw them (tofu
    /// in the candidate window), and the reading is a guess at the pronunciation. Greek (α, Ω) and Cyrillic stay: names
    /// use them as letters of style (KOЯN).</summary>
    public static bool IsForeignScript(char c) => c is
        >= '\u1100' and <= '\u11FF' or >= '\u3130' and <= '\u318F' or >= '\uAC00' and <= '\uD7AF' or >= '\uA960' and <= '\uA97F' or >= '\uD7B0' and <= '\uD7FF'
        or >= '\u0590' and <= '\u06FF'
        or >= '\u0900' and <= '\u097F'
        or >= '\u0E00' and <= '\u0E7F';

    /// <summary>The Mozc-UT dictionaries Meltype uses and the part of speech of their words.</summary>
    public static readonly (string Name, string PosFeature)[] UtDictionaries =
    [
        ("personal-names", "名詞,固有名詞,人名,一般,*,*,*"),
        ("place-names", "名詞,固有名詞,地域,一般,*,*,*"),
        ("sudachidict", "名詞,一般,*,*,*,*,*"),
        ("neologd", "名詞,一般,*,*,*,*,*"),
        ("edict2", "名詞,一般,*,*,*,*,*"),
        ("skk-jisyo", "名詞,一般,*,*,*,*,*"),
    ];

    /// <summary>Adds Mozc's symbol table (symbol/symbol.tsv: POS, character, readings separated by spaces, …) as
    /// symbols: candidates only, never part of the best path. Readings that are not hiragana are left out.</summary>
    public int AddMozcSymbols(string path)
    {
        var pos = Pos;
        int id = PosIdOf(WordClass.Symbol, pos);
        int added = 0, order = 0;
        foreach (var line in File.ReadLines(path))
        {
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("POS\t", StringComparison.Ordinal)) continue;
            var f = line.Split('\t');
            if (f.Length < 3 || f[1].Length == 0 || f[1].Any(char.IsControl)) continue;
            order++;
            foreach (var reading in f[2].Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct())
            {
                if (!IsReading(reading)) continue;
                // keep the table's order among symbols with the same reading
                int cost = Math.Min(BaseCost(WordClass.Symbol) + order, short.MaxValue);
                _items.Add(new Item(reading, f[1], (ushort)id, (ushort)id, (short)cost, WordFlags.Symbol));
                added++;
            }
        }
        _info.Add($"mozc-symbols={added}");
        Log?.Invoke($"{Path.GetFileName(path)}: {added}");
        return added;
    }

    /// <summary>The (reading, surface, lid, rid) tuples already present in Mozc's OSS dictionary at high (rare) cost.</summary>
    private HashSet<(string, string, ushort, ushort)>? _mozcRareExact;

    /// <summary>Adds the words of a Meltype word dictionary file, for <paramref name="cost"/> instead of that of their class if it is
    /// given. When <paramref name="keepRareMozcCost"/> is true, entries whose exact (reading, surface, POS) already exist in Mozc's
    /// OSS dictionary at rare cost (>= 7500, e.g. 下属調 8077) are skipped so Meltype's flat base cost does not make them beat common words.</summary>
    public int AddWordDictionary(string path, WordFlags extraFlags = WordFlags.None, int? cost = null, bool keepRareMozcCost = false)
    {
        var pos = Pos;
        int added = 0;
        if (keepRareMozcCost) _mozcRareExact ??= _items.Where(i => (i.Flags & WordFlags.Meltype) == 0 && i.Cost >= 7500 && _mozcWords?.Contains((i.Reading, i.Surface)) != false)
            .Select(i => (i.Reading, i.Surface, i.Lid, i.Rid)).ToHashSet();
        foreach (var w in WordDictionaryFile.Parse(File.ReadLines(path), Path.GetFileName(path)))
        {
            var baseFlags = WordFlags.Meltype | extraFlags | (w.Class == WordClass.Symbol ? WordFlags.Symbol : 0);
            // a word written in Latin letters (PEN, GitHub) is typed as English; its kana reading should not beat
            // the katakana word (ぺん → ペン)
            int wordCost = cost ?? BaseCost(w.Class) + (w.Surface.All(char.IsAscii) ? 2500 : 0);
            foreach (var r in w.Readings)
            {
                if (!IsReading(r.Reading)) continue;
                var flags = baseFlags | r.Flags;
                foreach (var (surface, reading, id) in Expand(w.Surface, r.Reading.ToLowerInvariant(), w.Class, pos))
                {
                    if (keepRareMozcCost && _mozcRareExact!.Contains((reading, surface, (ushort)id, (ushort)id))) continue;
                    _items.Add(new Item(reading, surface, (ushort)id, (ushort)id, (short)Math.Min(wordCost + FlagCost(r.Flags), short.MaxValue), flags));
                    added++;
                }
            }
            var isCountries = Path.GetFileName(path).Equals("countries.generated.txt", StringComparison.OrdinalIgnoreCase);
            if (w.Readings.Count == 0) _unread.Add(w.Surface);
            if (w.Class == WordClass.ProperNoun && !isCountries && w.Spellings.Any(s => !s.IsRare)) _spelledNames.Add(w.Surface);
            if (!isCountries)
                foreach (var s in w.Spellings)
                    _spellings.Add((s.Text.ToLowerInvariant(), w.Surface, w.Readings.Count > 0 && w.Readings.All(r => (r.Flags & WordFlags.Rare) != 0) ? baseFlags | WordFlags.Rare : baseFlags));
        }
        Log?.Invoke($"{Path.GetFileName(path)}: {added}");
        return added;
    }

    /// <summary>The cost up to which a word of the Mozc dictionary is a common one: 言の葉, for one, is not (6372).</summary>
    private const int Common = 5800;

    private static bool IsCommon(Item word) => (word.Flags & WordFlags.Meltype) == 0 && word.Cost < Common;

    /// <summary>What a word costs more than the one it is to come after. A word of another part of speech can cost about this much more
    /// to join (堅牢 is an adjective, 賢狼 a noun).</summary>
    private const int After = 1000;

    /// <summary>What a word costs that is listed because it ought to come first and does not (所詮, not 初戦): less than the other listed
    /// words, and enough that the others still win where they belong (矢部さん, 日進市に, not やべさん, 日清氏に).</summary>
    private const int First = 3000;

    /// <summary>What 3月3日 as one word costs more, so that it comes after 三月 and 三日. Names (東京23FC) have nothing to come after.</summary>
    private const int InOneWord = 3000;

    /// <summary>The words of one reading, with the costs that put them in the order they are wanted in.</summary>
    private static List<Item> InOrder(IEnumerable<Item> words)
    {
        var all = words.ToList();
        var common = all.Where(IsCommon).DefaultIfEmpty().MinBy(w => w.Cost);
        // the reading in kana is no other word (もぐる is 潜る)
        if (common.Surface == common.Reading) common = default;
        var asRead = all.Where(IsAsRead).DefaultIfEmpty().MinBy(w => w.Cost);
        for (int i = 0; i < all.Count; i++)
        {
            var w = all[i];
            // Meltype's words all cost the same, how rare they may be: 芽花椰菜 comes after ブロッコリー
            if (common.Surface is not null && (w.Flags & WordFlags.Meltype) != 0 && w.Cost != First && Kana.ToHiragana(w.Surface) != Kana.ToHiragana(common.Surface))
                all[i] = w = w with { Cost = Math.Max(w.Cost, (short)(common.Cost + After)) };
            // what a name is short for comes after the name (ブルアカ, then ブルーアーカイブ)
            if (asRead.Surface is not null && IsListedKana(w) && !IsAsRead(w)) all[i] = w = w with { Cost = Math.Max(w.Cost, (short)(asRead.Cost + After)) };
            // a number in kana is wanted in kanji (十二月, then 12月), like those that SpokenNumbers puts together
            if (!w.Surface.Any(Kana.IsAsciiDigit) || w.Reading.Any(Kana.IsAsciiDigit)) continue;
            int kanji = all.FindIndex(o => o.Lid == w.Lid && o.Surface == NumberNotation.DigitsToKanji(w.Surface));
            if (kanji < 0) all[i] = w with { Cost = (short)Math.Min(w.Cost + InOneWord, short.MaxValue) };
            else if (w.Cost < all[kanji].Cost && NumberNotation.KanjiToDigits(all[kanji].Surface) == w.Surface)
            {
                // one word, which the converter writes either way
                all[kanji] = all[kanji] with { Cost = w.Cost, Flags = all[kanji].Flags | WordFlags.InDigits };
                all.RemoveAt(i--);
            }
            else
            {
                all[kanji] = all[kanji] with { Cost = Math.Min(w.Cost, all[kanji].Cost) };
                all[i] = w with { Cost = Math.Max(w.Cost, (short)(all[kanji].Cost + After)) };
            }
        }
        return all;

        static bool IsListedKana(Item w) => (w.Flags & WordFlags.Meltype) != 0 && w.Surface.All(Kana.IsKana);
        static bool IsAsRead(Item w) => IsListedKana(w) && Kana.ToHiragana(w.Surface) == w.Reading;
    }

    /// <summary>Marks the words that are written like others and read in a less usual way (<see cref="WordFlags.OtherReading"/>). How a
    /// counter is read depends on the number before it.</summary>
    private static void MarkOtherReadings(List<Item> items, PosTable pos)
    {
        var usual = new Dictionary<uint, (string Reading, int Cost)>();
        for (int i = 0; i < items.Count; i++)
        {
            if (Stem(items[i]) is not (var stem and not 0, var reading)) continue;
            ref var first = ref CollectionsMarshal.GetValueRefOrAddDefault(usual, stem, out bool exists);
            if (!exists || items[i].Cost < first.Cost) first = (reading, items[i].Cost);
        }
        for (int i = 0; i < items.Count; i++)
            if (Stem(items[i]) is (var stem and not 0, var reading) && usual[stem].Reading != reading) items[i] = items[i] with { Flags = items[i].Flags | WordFlags.OtherReading };

        (uint Stem, string Reading) Stem(Item item)
        {
            if ((item.Flags & SystemDictionary.NotTheReading) != 0 || pos.IsCounter(item.Lid)) return default;
            var stem = WordNames.Stem(item.Surface, pos.Fields(item.Lid));
            var reading = WordNames.ReadingOfStem(stem, item.Surface, item.Reading);
            return reading.IsEmpty ? default : (WordWeights.Id(stem, WordNames.Letter(pos.Kind(item.Lid))), reading.ToString());
        }
    }

    /// <summary>Digits and kana, or kana with Latin letters and = among them (みとうjr, み=ご).</summary>
    private static bool IsReading(string r) => r.Length > 0 && r.All(c => Kana.IsHiragana(c) || c is 'ー' or '=' || char.IsAsciiLetterOrDigit(c)) && (r.Any(Kana.IsHiragana) || r.All(char.IsAsciiDigit));

    private IEnumerable<(string Surface, string Reading, int Id)> Expand(string surface, string reading, WordClass cls, PosTable pos)
    {
        if (Conjugation.TypesOf(cls, reading) is not null)
        {
            bool any = false;
            foreach (var inf in _conjugation!.Inflect(surface, reading, cls, pos))
            {
                any = true;
                yield return (inf.Surface, inf.Reading, inf.PosId);
            }
            if (any) yield break;
        }
        yield return (surface, reading, PosIdOf(cls, pos));
    }

    public static int PosIdOf(WordClass cls, PosTable pos)
    {
        string feature = cls switch
        {
            WordClass.ProperNoun => "名詞,固有名詞,一般,*,*,*,*",
            WordClass.SuruNoun => "名詞,サ変接続,*,*,*,*,*",
            WordClass.Number => "名詞,数,*,*,*,*,*",
            WordClass.Counter => "名詞,接尾,助数詞,*,*,*,*",
            WordClass.Symbol => "記号,一般,*,*,*,*,*",
            WordClass.Interjection => "感動詞,*,*,*,*,*,*",
            WordClass.Adverb => "副詞,一般,*,*,*,*,*",
            _ => "名詞,一般,*,*,*,*,*",
        };
        int id = pos.Find(feature);
        if (id < 0) id = pos.FindFirst(string.Join(',', feature.Split(',').Take(2)));
        return id < 0 ? 0 : id;
    }

    /// <summary>Writes the dictionary. Duplicate (reading, surface, POS) entries keep the lowest cost.</summary>
    public void Write(string path)
    {
        var pos = Pos;
        int n = pos.Count;
        var (beforeTa, beforeDa) = ((ushort)pos.Find(BeforeTa), (ushort)pos.Find(BeforeDa));
        // dedupe
        var best = new Dictionary<(string, string, ushort, ushort), Item>();
        foreach (var it in _items)
        {
            // Mozc lists each Greek letter as its own reading, which no keys type; without them a character of a reading is one byte
            if (it.Reading.Any(c => c is >= '\u0300' and <= '\u03FF')) continue;
            var key = (it.Reading, it.Surface, it.Lid, it.Rid);
            if (!best.TryGetValue(key, out var old))
            {
                best[key] = it;
                continue;
            }
            var keep = it.Cost < old.Cost ? it : old;
            // a sentence model knows a common word that a list has too (医師 is a qualification)
            if (IsCommon(it) || IsCommon(old)) keep = keep with { Flags = keep.Flags & ~WordFlags.Meltype };
            // ♥ is in the symbol table too
            best[key] = (it.Flags & old.Flags & WordFlags.Emoji) == 0 ? keep with { Flags = keep.Flags & ~WordFlags.Emoji } : keep;
        }
        // a stable sort: entries of the same reading and cost keep the order of the source files (the first written
        // is the first candidate), so every build gives the same dictionary
        var items = best.Values.GroupBy(i => i.Reading, StringComparer.Ordinal).SelectMany(InOrder)
            .OrderBy(i => i.Reading, StringComparer.Ordinal)
            .ThenBy(i => i.Cost)
            .ToList();
        MarkOtherReadings(items, pos);

        var readings = new List<string>();
        var entryStarts = new List<int>();
        var entries = new RawEntry[items.Count];
        var classes = new Dictionary<RawClass, int>();
        // numbered as they come, and in their order once all are known
        var surfaces = new Dictionary<string, int>(StringComparer.Ordinal);

        int Store(string s)
        {
            if (!surfaces.TryGetValue(s, out int number)) surfaces[s] = number = surfaces.Count;
            return number;
        }

        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (readings.Count == 0 || it.Reading != readings[^1])
            {
                readings.Add(it.Reading);
                entryStarts.Add(i);
            }
            var of = new RawClass(it.Lid, it.Rid == beforeTa && it.Reading[^1] != 'っ' ? beforeDa : it.Rid, it.Flags);
            if (!classes.TryGetValue(of, out int number)) classes[of] = number = classes.Count;
            var surface = it.Surface == it.Reading ? RawEntry.AsRead : it.Surface == Kana.ToKatakana(it.Reading) ? RawEntry.InKatakana : new UInt24(Store(it.Surface));
            entries[i] = new RawEntry { Class = checked((ushort)number), Cost = it.Cost, Surface = surface };
        }
        entryStarts.Add(items.Count);

        var spellings = _spellings.Distinct().OrderBy(s => s.Spelling, StringComparer.Ordinal).ThenBy(s => s.Surface, StringComparer.Ordinal).ToList();
        var spellChars = new StringBuilder();
        var spellTable = new List<int>();
        var spellIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (sp, surf, fl) in spellings)
        {
            if (!spellIndex.TryGetValue(sp, out var so))
            {
                so = spellChars.Length;
                spellChars.Append((char)sp.Length).Append(sp);
                spellIndex[sp] = so;
            }
            spellTable.Add(so);
            spellTable.Add(Store(surf));
            spellTable.Add((int)fl);
        }

        var english = CompileEnglish(items, Store);

        string[] written = [.. surfaces.Keys.Order(StringComparer.Ordinal)];
        var places = new int[written.Length];
        for (int i = 0; i < written.Length; i++) places[surfaces[written[i]]] = i;
        int Place(int number) => number < 0 ? number : places[number];
        foreach (ref var entry in entries.AsSpan())
            if (IsStored(entry)) entry.Surface = new UInt24(places[entry.Surface.Value]);
        foreach (ref var row in english.Rows.AsSpan()) (row.Written, row.Japanese) = (Place(row.Written), Place(row.Japanese));
        for (int i = 1; i < spellTable.Count; i += 3) spellTable[i] = Place(spellTable[i]);
        // made here because sorting the words takes seconds, longer than an app waits for a reconversion
        var bySurface = Enumerable.Range(0, items.Count).Where(i => IsStored(entries[i]) && (items[i].Flags & SystemDictionary.NotTheReading) == 0).OrderBy(i => entries[i].Surface.Value).Select(i => new UInt24(i));

        var posOffsets = new List<int> { 0 };
        var posChars = new StringBuilder();
        foreach (var f in pos.Features)
        {
            posChars.Append(f);
            posOffsets.Add(posChars.Length);
        }

        _info.Add($"built={DateTime.UtcNow:yyyy-MM-dd}");
        _info.Add($"entries={items.Count}");
        var sections = new byte[SystemDictionary.SectionCount][];
        sections[(int)SystemDictionary.Section.PosOffsets] = MemoryMarshal.AsBytes(posOffsets.ToArray().AsSpan()).ToArray();
        sections[(int)SystemDictionary.Section.PosChars] = CharsToBytes(posChars.ToString());
        sections[(int)SystemDictionary.Section.Connection] = ConnectionTable.Pack(_connection, n);
        sections[(int)SystemDictionary.Section.Boundary] = _boundary!;
        (sections[(int)SystemDictionary.Section.ReadingBlocks], sections[(int)SystemDictionary.Section.ReadingAlphabet], sections[(int)SystemDictionary.Section.Readings]) = SortedWords.Pack(readings);
        sections[(int)SystemDictionary.Section.EntryStarts] = PackedStarts.Pack(CollectionsMarshal.AsSpan(entryStarts));
        sections[(int)SystemDictionary.Section.Entries] = MemoryMarshal.AsBytes(entries.AsSpan()).ToArray();
        sections[(int)SystemDictionary.Section.Classes] = MemoryMarshal.AsBytes(classes.OrderBy(c => c.Value).Select(c => c.Key).ToArray().AsSpan()).ToArray();
        (sections[(int)SystemDictionary.Section.SurfaceBlocks], sections[(int)SystemDictionary.Section.SurfaceAlphabet], sections[(int)SystemDictionary.Section.Surfaces]) = WrittenForms.Pack(written);
        sections[(int)SystemDictionary.Section.Spellings] = MemoryMarshal.AsBytes(spellTable.ToArray().AsSpan()).ToArray();
        sections[(int)SystemDictionary.Section.SpellingChars] = CharsToBytes(spellChars.ToString());
        sections[(int)SystemDictionary.Section.Info] = CharsToBytes(string.Join(';', _info));
        sections[(int)SystemDictionary.Section.BySurface] = MemoryMarshal.AsBytes(bySurface.ToArray().AsSpan()).ToArray();

        sections[(int)SystemDictionary.Section.Weights] = Weights().Bytes.ToArray();
        (sections[(int)SystemDictionary.Section.EnglishBlocks], sections[(int)SystemDictionary.Section.EnglishAlphabet], sections[(int)SystemDictionary.Section.EnglishWords]) = SortedWords.Pack(english.Words);
        sections[(int)SystemDictionary.Section.EnglishRows] = MemoryMarshal.AsBytes(english.RowOf.AsSpan()).ToArray();
        sections[(int)SystemDictionary.Section.English] = MemoryMarshal.AsBytes(english.Rows.AsSpan()).ToArray();
        sections[(int)SystemDictionary.Section.EnglishMeanings] = MemoryMarshal.AsBytes(english.Meanings.AsSpan()).ToArray();
        sections[(int)SystemDictionary.Section.EnglishLetters] = MemoryMarshal.AsBytes(english.Letters.AsSpan()).ToArray();

        int headerSize = 8 + 4 * 2 + SystemDictionary.SectionCount * 8;
        int offset = Align(headerSize);
        var table = new (int, int)[SystemDictionary.SectionCount];
        for (int i = 0; i < sections.Length; i++)
        {
            table[i] = (offset, sections[i].Length);
            offset = Align(offset + sections[i].Length);
        }
        var output = new byte[offset];
        Encoding.ASCII.GetBytes(SystemDictionary.Magic).CopyTo(output, 0);
        int p = 8;
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(p), n); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(p), spellings.Count); p += 4;
        for (int i = 0; i < sections.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(p), table[i].Item1); p += 4;
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(p), table[i].Item2); p += 4;
            sections[i].CopyTo(output, table[i].Item1);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, output);
        File.Move(tmp, path, overwrite: true);
        Log?.Invoke(string.Join(", ", sections.Select((s, i) => $"{(SystemDictionary.Section)i} {s.Length / 1e6:0.0}")));
        Log?.Invoke($"wrote {path}: {output.Length / 1024 / 1024} MiB, {readings.Count} readings, {items.Count} entries, {spellings.Count} spellings");
    }

    private static bool IsStored(RawEntry entry) => entry.Surface != RawEntry.AsRead && entry.Surface != RawEntry.InKatakana;

    private readonly Dictionary<ulong, int> _weights = [];
    /// <summary>The words that have weights with those near them.</summary>
    private readonly HashSet<uint> _near = [];

    /// <summary>Adds the weights that meltype-devtools train wrote: a word, and after a tab, separated by spaces, the words the
    /// weights are for, each with its weight in tens of cost units (床 [TAB] 掃-210 寝-90). A word with the letter of its
    /// kind before it is weighed with those that come right after it, one without with those near it; a weight without a word is for
    /// the first word itself.</summary>
    public void AddWeights(string path)
    {
        foreach (var line in ReadTextLines(path))
        {
            if (line.StartsWith('#') || line.IndexOf('\t') is not (> 0 and var tab)) continue;
            var word = line.AsSpan(0, tab);
            uint id = WordWeights.Id(word);
            bool inARow = char.IsAscii(word[0]);
            foreach (var range in line.AsSpan(tab + 1).Split(' '))
            {
                var item = line.AsSpan(tab + 1)[range];
                int number = item.IndexOfAny(s_number);
                int weight = int.Parse(item[number..], CultureInfo.InvariantCulture) * 10;
                if (number == 0) _weights[WordWeights.Next(0, id)] = weight;
                else if (inARow) _weights[WordWeights.Next(id, WordWeights.Id(item[..number]))] = weight;
                else AddNear(id, WordWeights.Id(item[..number]), weight);
            }
        }
        Log?.Invoke($"{Path.GetFileName(path)}: {_weights.Count} weights");
    }

    private static IEnumerable<string> ReadTextLines(string path)
    {
        if (!path.EndsWith(".br", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var line in File.ReadLines(path)) yield return line;
            yield break;
        }
        using var file = File.OpenRead(path);
        using var brotli = new BrotliStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(brotli, Encoding.UTF8);
        while (reader.ReadLine() is { } line) yield return line;
    }

    private static readonly SearchValues<char> s_number = SearchValues.Create("-0123456789");

    /// <summary>Adds the pairs of a file of cues (<see cref="WordWeights.ReadCues"/>).</summary>
    public void AddCues(string path)
    {
        var pos = Pos;
        var minCost = new Dictionary<string, int>(StringComparer.Ordinal);
        var minContentCost = new Dictionary<string, int>(StringComparer.Ordinal);
        var wordCost = new Dictionary<(string Reading, string Surface), int>();
        var contentWordCost = new Dictionary<(string Reading, string Surface), int>();
        foreach (var item in _items)
        {
            minCost[item.Reading] = Math.Min(minCost.GetValueOrDefault(item.Reading, int.MaxValue), item.Cost);
            var key = (item.Reading, item.Surface);
            wordCost[key] = Math.Min(wordCost.GetValueOrDefault(key, int.MaxValue), item.Cost);
            if (pos.Kind(item.Lid) is not (PosKind.Suffix or PosKind.Particle or PosKind.AuxVerb))
            {
                minContentCost[item.Reading] = Math.Min(minContentCost.GetValueOrDefault(item.Reading, int.MaxValue), item.Cost);
                contentWordCost[key] = Math.Min(contentWordCost.GetValueOrDefault(key, int.MaxValue), item.Cost);
            }
        }
        var entries = WordWeights.ReadCueEntries(path).ToList();
        // A symmetric Near(word, cue) weight also boosts cue when word appears. When word is already the cheapest
        // content candidate for its reading (e.g. きょく→曲) and cue is a non-default target of another rule
        // (e.g. てんちょう→転調, ひょうし→拍子) that does not list word as a cue, skip the pair so 曲 does not
        // pull 店長の好きな曲 → 転調の好きな曲 or 曲の表紙 → 曲の拍子.
        var nonDefaultTargets = new HashSet<uint>();
        var targetCues = new Dictionary<uint, HashSet<uint>>();
        foreach (var (reading, surface, _, word, cue) in entries)
        {
            if (contentWordCost.TryGetValue((reading, surface), out var c) && minContentCost.TryGetValue(reading, out var best) && c > best)
                nonDefaultTargets.Add(word);
            if (!targetCues.TryGetValue(word, out var set)) targetCues[word] = set = [];
            set.Add(cue);
        }
        var seen = new HashSet<(uint Word, uint Cue)>();
        var phrases = _items.Where(i => (i.Flags & WordFlags.Meltype) != 0 && (i.Flags & WordFlags.Emoji) == 0 && i.Surface.Length >= 4)
            .Select(i => i.Surface).Distinct(StringComparer.Ordinal).ToList();
        foreach (var (reading, surface, cueText, word, cue) in entries)
        {
            if (!seen.Add((word, cue))) continue;
            bool isDefault = contentWordCost.TryGetValue((reading, surface), out var cc) && minContentCost.TryGetValue(reading, out var bestContent) && cc <= bestContent;
            if (isDefault && nonDefaultTargets.Contains(cue) && !(targetCues.TryGetValue(cue, out var reverse) && reverse.Contains(word)))
                continue;
            int cost = wordCost.GetValueOrDefault((reading, surface), 0);
            int gap = cost > 0 && minCost.TryGetValue(reading, out var best) ? Math.Max(0, cost - best) : 0;
            int weight = cost >= 8000 && gap > 2000 ? -(gap + 500) : WordWeights.Cue;
            AddNear(word, cue, weight);
            // A multi-word Meltype phrase (e.g. 長調から短調) collapses its ending cue word (短調) into one node,
            // so also link phrases ending with the cue text so 長調から短調に転調 still fires the cue for 転調.
            if (cueText.Length >= 2)
                foreach (var phrase in phrases)
                    if (phrase.Length > cueText.Length && phrase.EndsWith(cueText, StringComparison.Ordinal))
                        AddNear(word, WordWeights.Id(phrase), weight);
        }
    }

    private void AddNear(uint a, uint b, int weight)
    {
        CollectionsMarshal.GetValueRefOrAddDefault(_weights, WordWeights.Near(a, b), out _) += weight;
        _near.Add(a);
        _near.Add(b);
    }

    internal WordWeights Weights()
    {
        var table = new WordWeights(_weights.Count);
        foreach (var (key, weight) in _weights) table[key] = weight;
        return table;
    }

    private static int Align(int x) => (x + 7) & ~7;

    private static byte[] CharsToBytes(string s) => MemoryMarshal.AsBytes(s.AsSpan()).ToArray();

    /// <summary>Builds the standard dictionary: Mozc data, the Mozc-UT dictionaries in <c>utDir</c> (when given), every file in
    /// dictionaries/words and dictionaries/special, the lists of English words in dictionaries/tables, and the weights of
    /// words.</summary>
    public static void BuildStandard(string mozcDataDir, string dictionariesDir, string outputPath, Action<string>? log = null, string? utDir = null)
    {
        var b = new DictionaryBuilder { Log = log };
        b.LoadMozc(mozcDataDir);
        var symbols = Path.Combine(mozcDataDir, "symbol", "symbol.tsv");
        if (File.Exists(symbols)) b.AddMozcSymbols(symbols);
        if (utDir is not null)
            foreach (var (name, feature) in UtDictionaries)
                b.AddUtDictionary(Path.Combine(utDir, $"mozcdic-ut-{name}.txt"), feature);
        foreach (var f in Directory.GetFiles(Path.Combine(dictionariesDir, "words"), "*.txt").Order(StringComparer.Ordinal))
            b.AddWordDictionary(f, keepRareMozcCost: true);
        var special = Path.Combine(dictionariesDir, "special");
        var engine = Path.Combine(dictionariesDir, "engine");
        foreach (var name in (string[])["latin-compounds.txt", "modern.txt"])
            if (Path.Combine(engine, name) is var extra && File.Exists(extra))
                b.AddWordDictionary(extra);
        b.AddWordDictionary(Path.Combine(special, "cheap-zenzai-clone.txt"), cost: First);
        b.AddWordDictionary(Path.Combine(special, "zenzai-guesses-wrong.txt"));
        b.AddWordDictionary(Path.Combine(special, "emoji.txt"), WordFlags.Emoji);
        var emojiCldr = Path.Combine(special, "emoji-cldr.generated.txt");
        if (!File.Exists(emojiCldr)) emojiCldr = Path.Combine(special, "emoji-cldr.txt");
        b.AddWordDictionary(emojiCldr, WordFlags.Rare | WordFlags.Emoji);
        b.AddEnglishLists(dictionariesDir);
        var weightsPath = new[]
        {
            Path.Combine(engine, "weights.txt.br"),
            Path.Combine(engine, "weights.txt"),
            Path.Combine(special, "weights.txt"),
        }.FirstOrDefault(File.Exists);
        if (weightsPath is not null) b.AddWeights(weightsPath);
        b.AddCues(Path.Combine(special, "contexts.txt"));
        b.Write(outputPath);
    }
}

/// <summary>Bunsetsu boundary rules (rules/segmenter.def): "left right true|false", first match wins.</summary>
public sealed class SegmenterRules
{
    private readonly List<(PosPattern Left, PosPattern Right, bool Boundary)> _rules = [];

    public static SegmenterRules Parse(IEnumerable<string> lines)
    {
        var r = new SegmenterRules();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            r._rules.Add((PosPattern.Parse(parts[0]), PosPattern.Parse(parts[1]), parts[2] == "true"));
        }
        return r;
    }

    /// <summary>Bit matrix [rid * n + lid] → boundary.</summary>
    public byte[] Compile(PosTable pos)
    {
        int n = pos.Count;
        int rc = _rules.Count;
        var left = new bool[rc][];
        var right = new bool[rc][];
        for (int i = 0; i < rc; i++)
        {
            left[i] = new bool[n];
            right[i] = new bool[n];
            for (int id = 0; id < n; id++)
            {
                left[i][id] = _rules[i].Left.Matches(pos.Fields(id));
                right[i][id] = _rules[i].Right.Matches(pos.Fields(id));
            }
        }
        var bits = new byte[((long)n * n + 7) / 8];
        var leftRules = new List<int>();
        for (int l = 0; l < n; l++)
        {
            leftRules.Clear();
            for (int i = 0; i < rc; i++) if (left[i][l]) leftRules.Add(i);
            for (int r = 0; r < n; r++)
            {
                bool boundary = true;
                foreach (var i in leftRules)
                {
                    if (right[i][r])
                    {
                        boundary = _rules[i].Boundary;
                        break;
                    }
                }
                if (boundary)
                {
                    long bit = (long)l * n + r;
                    bits[bit >> 3] |= (byte)(1 << (int)(bit & 7));
                }
            }
        }
        return bits;
    }
}
