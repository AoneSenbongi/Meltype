// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using Meltype.Engine.Lexicon;
using Meltype.Engine.Text;

namespace Meltype.Engine.Conversion;

/// <summary>The words of the user's dictionary.</summary>
public interface IUserWords
{
    /// <summary>Words to add for a reading.</summary>
    IEnumerable<ExtraWord> ExtraWords(string reading);

    /// <summary>The user does not want this word of the dictionary.</summary>
    bool IsUnwanted(ReadOnlySpan<char> reading, string surface);

    /// <summary>The user registered a word under these letters, as they are typed (mtg).</summary>
    bool IsRegistered(ReadOnlySpan<char> letters);

    /// <summary>Longest reading length any extra word can have (bounds the lattice search).</summary>
    int MaxExtraReadingLength { get; }

    /// <summary>Monotonically incremented whenever the user dictionary contents change.</summary>
    int Version => 0;
}

public readonly record struct ExtraWord(string Surface, int Lid, int Rid, int Cost);

/// <summary>The kana-kanji converter: builds a word lattice over the reading from the system dictionary, finds the best path
/// by word costs, costs between parts of speech and what sentences say about the words (<see cref="WordWeights"/>), groups the
/// words into bunsetsu with the segmenter rules, and lists N-best candidates for a bunsetsu with an A* search over the
/// same lattice.</summary>
public sealed partial class KanaKanjiConverter
{
    private const int MaxWordLength = 24;
    private const int UnknownCost = 12000;
    private readonly SystemDictionary _dict;
    private readonly WordWeights _weights;
    private Dictionary<ulong, int>? _more;
    private readonly int _nounId;
    private readonly int _numberId, _kanjiNumberId;
    private readonly int _symbolId;
    private readonly int _commaId;
    private readonly int _openId;
    private readonly int _closeId;
    private readonly int _alphabetId;

    /// <summary><paramref name="cues"/> is a file like dictionaries/special/contexts.txt, for what the user adds to it.</summary>
    public KanaKanjiConverter(SystemDictionary dict, string? cues = null) : this(dict, dict.Weights)
    {
        if (!File.Exists(cues)) return;
        _more = [];
        foreach (var (word, cue) in WordWeights.ReadCues(cues)) _more[WordWeights.Near(word, cue)] = 2 * WordWeights.Cue; // also over what the sentences say of the two
    }

    /// <summary>With other weights than those of the dictionary.</summary>
    internal KanaKanjiConverter(SystemDictionary dict, WordWeights weights)
    {
        (_dict, _weights, English) = (dict, weights, new EnglishConnections(dict));
        var pos = dict.Pos;
        int F(string p, int fallback) { int id = pos.FindFirst(p); return id < 0 ? fallback : id; }
        _nounId = F("名詞,一般", 1);
        _numberId = F("名詞,数", _nounId);
        _kanjiNumberId = F("名詞,数,漢数字", _numberId);
        _symbolId = F("記号,一般", _nounId);
        _commaId = F("記号,読点,*,*,*,*,、", _symbolId);
        _openId = F("記号,括弧開", _symbolId);
        _closeId = F("記号,括弧閉", _symbolId);
        _alphabetId = F("記号,アルファベット", _symbolId);
    }

    /// <summary>The same converter with <paramref name="more"/> added to the weights.</summary>
    internal KanaKanjiConverter With(Dictionary<ulong, int> more)
    {
        var other = (KanaKanjiConverter)MemberwiseClone();
        other._more = more;
        return other;
    }

    private int Weight(ulong key) => _more is null ? _weights[key] : _weights[key] + _more.GetValueOrDefault(key);

    public SystemDictionary Dictionary => _dict;
    internal EnglishConnections English { get; }

    internal class Node
    {
        public int Begin;
        public int End;
        public virtual string Surface { get; set; } = "";
        /// <summary>The other way to write a word with a number: 25 for 二十五, 8日 for 八日.</summary>
        public string? InDigits;
        public int Lid;
        public int Rid;
        public int Cost;
        public WordSource Source;
        public WordFlags Flags;
        /// <summary>The reading of a word with <see cref="WordFlags.OtherReading"/>: the weights know it as a word of its own.</summary>
        public string? OtherReading;
        // Viterbi
        public int Total = int.MaxValue;
        public Node? Prev;
        // Search
        public int Rest;
        public uint Word;
        public uint Content;
        /// <summary>The 回 of 三回: the weights see the two words that 3回 has, and Word is the number.</summary>
        public uint Counter;
        /// <summary>The word that the next one comes right after.</summary>
        public uint Last => Counter != 0 ? Counter : Word;
        /// <summary>An English word: what comes right after one (版, ファイル) holds for all of them. Particles do after any noun, and what
        /// the weights had to say against those (側 is no が) would speak against the English word too.</summary>
        public bool IsEnglish;
        /// <summary>An auxiliary verb (the いる of 飼っている): weighed with the words before it, but nothing to those after it.</summary>
        public bool Leans;
        /// <summary>What the word is weighed as with those near it, or 0.</summary>
        public uint Near => Content != 0 ? Content : Leans ? Word : 0;

        public Node From(WordSource source)
        {
            var copy = (Node)MemberwiseClone();
            copy.Source = source;
            return copy;
        }
    }

    internal sealed class Lattice
    {
        public required string Reading;
        /// <summary>A number was typed in digits: the others are wanted so too (2泊3日).</summary>
        public bool InDigits;
        public required List<Node>[] BeginAt;
        public required List<Node>[] EndAt;
        /// <summary>The left side of what comes after the reading: 0 when that is nothing.</summary>
        public int Follows;
        /// <summary>What it costs to put a word after another when one has a part of speech that the dictionary does not (numbered
        /// after its own).</summary>
        public required Func<int, int, int> Connect;
    }

    private int Connect(Lattice lat, int right, int left) =>
        right < _dict.Pos.Count && left < _dict.Pos.Count ? _dict.Connection(right, left) : lat.Connect(right, left);

    /// <summary>In dictionary cost units (500 for a factor of e), for a word with nothing to join: a suffix or a particle that starts a
    /// sentence (側に for 川に, が茶 for ガチャ) or a prefix that ends the input (店が悪 for 店が開く). The connection table alone lets
    /// them win, against a rare word by 2000 (で + フォーカス for デフォーカス).
    /// Half of it where people do type so: an auxiliary verb at the start (な気がする, だし, but not な鳥 for 名取), a particle alone (から),
    /// and a stem at the end, of which more may follow (飲ん, but not 抱い for 偉大).</summary>
    private const int LooseCost = 2500;

    /// <summary>The same for a word that ends in っ only before another (思っ, 引っ, 一 in 一個, 決 in 決する), when nothing follows: with
    /// った the t would still wait for its vowel. People do end with 重っ, 痛っ and よっ.</summary>
    private const int CutCost = 5800;

    private int Loose(Node word, string reading, bool starts, bool ends)
    {
        var pos = _dict.Pos;
        bool prefix = ends && pos.Kind(word.Rid) == PosKind.Prefix, stem = ends && pos.IsStem(word.Rid);
        if (ends && reading[^1] == 'っ' && (prefix || stem || word.Surface[^1] is not ('っ' or 'ッ'))) return CutCost;
        bool particle = pos.Kind(word.Lid) == PosKind.Particle && word.End - word.Begin == reading.Length;
        if (prefix || starts && pos.NeedsWordBefore(word.Lid) && !particle) return LooseCost;
        return stem || starts && (particle || pos.Kind(word.Lid) == PosKind.AuxVerb) ? LooseCost / 2 : 0;
    }

    /// <summary>In dictionary cost units, for a number in kana and for each of its digits, which is one of ten: 二十 costs 2461.</summary>
    private const int NumberCost = 1350, DigitCost = 1150;

    internal Lattice Build(string reading, IUserWords? user, TextBefore before) =>
        BuildSlice(reading, user, startsAtSentenceStart: before.IsNothing, endsAtSentenceEnd: true, inDigits: reading.Any(Kana.IsAsciiDigit));

    private Lattice BuildSlice(string reading, IUserWords? user, bool startsAtSentenceStart, bool endsAtSentenceEnd, bool inDigits)
    {
        int n = reading.Length;
        var begin = new List<Node>[n + 1];
        var end = new List<Node>[n + 1];
        for (int i = 0; i <= n; i++)
        {
            begin[i] = [];
            end[i] = [];
        }
        int maxLen = Math.Max(MaxWordLength, user?.MaxExtraReadingLength ?? 0);
        for (int i = 0; i < n; i++)
        {
            int limit = Math.Min(n, i + maxLen);
            bool hasOneChar = false;
            var readings = _dict.Readings.All;
            for (int j = i + 1; j <= limit; j++)
            {
                var sub = reading.AsSpan(i, j - i);
                readings = _dict.Readings.GoingOnWith(readings, j - 1 - i, AsListed(reading[j - 1]));
                int ri = readings.First < readings.End && _dict.Readings.Length(readings.First) == sub.Length ? readings.First : -1;
                string? subStr = null;
                if (ri >= 0)
                {
                    var (s, e) = _dict.EntryRange(ri);
                    for (int k = s; k < e; k++)
                    {
                        var flags = _dict.Flags(k);
                        if ((flags & WordFlags.Symbol) != 0) continue;
                        if ((flags & WordFlags.Misspelled) != 0) continue;
                        var surface = _dict.Surface(k, sub);
                        if (user?.IsUnwanted(sub, surface) == true) continue;
                        var lid = _dict.Lid(k);
                        var digits = _dict.Pos.Kind(lid) == PosKind.Number || (flags & WordFlags.InDigits) != 0 ? NumberNotation.KanjiToDigits(surface) : null;
                        string? otherReading = null;
                        if ((flags & WordFlags.OtherReading) != 0) otherReading = subStr ??= sub.ToString();
                        var word = new Node { Begin = i, End = j, Surface = surface, InDigits = digits, Lid = lid, Rid = _dict.Rid(k), Cost = _dict.Cost(k), Flags = flags, OtherReading = otherReading };
                        word.Cost += Loose(word, reading, starts: i == 0 && startsAtSentenceStart, ends: j == n && endsAtSentenceEnd);
                        Add(begin, end, word);
                        if (j == i + 1) hasOneChar = true;
                    }
                }
                bool extraPossible = user is not null && j - i <= user.MaxExtraReadingLength;
                if (extraPossible)
                {
                    subStr ??= sub.ToString();
                    foreach (var w in user!.ExtraWords(subStr))
                    {
                        Add(begin, end, new Node { Begin = i, End = j, Surface = w.Surface, Lid = w.Lid, Rid = w.Rid, Cost = w.Cost, Source = WordSource.UserDictionary });
                        if (j == i + 1) hasOneChar = true;
                    }
                }
                // no reading starts with this: longer ones cannot match either
                if (readings.First >= readings.End && !extraPossible) break;
            }
            foreach (var (stop, kanji, digits, length) in SpokenNumbers.At(reading, i))
            {
                if (stop > limit) continue;
                Add(begin, end, new Node { Begin = i, End = stop, Surface = kanji, InDigits = digits, Lid = _kanjiNumberId, Rid = _kanjiNumberId, Cost = NumberCost + DigitCost * length });
            }
            AddOthers(begin, end, reading, i, hasOneChar);
        }
        return new Lattice { Reading = reading, InDigits = inDigits, BeginAt = begin, EndAt = end, Connect = (_, left) => English.After(left) };
    }

    /// <summary>What the dictionary has for a character of a reading: small letters (iggそがいやく) and = (み=ご).</summary>
    private static char AsListed(char c) => c == '＝' ? '=' : char.ToLowerInvariant(c);

    /// <summary>The words at <paramref name="i"/> that no dictionary lists: digits and Latin letters in a row, and any other character
    /// that is no word by itself.</summary>
    private void AddOthers(List<Node>[] begin, List<Node>[] end, string reading, int i, bool hasOneChar)
    {
        int n = reading.Length;
        // runs of digits / ASCII form one node
        char c = reading[i];
        if (Kana.IsAsciiDigit(c) || c is >= '０' and <= '９')
        {
            int j = i;
            while (j < n && (Kana.IsAsciiDigit(reading[j]) || reading[j] is >= '０' and <= '９' or '.' or ',')) j++;
            Add(begin, end, new Node { Begin = i, End = j, Surface = reading[i..j], Lid = _numberId, Rid = _numberId, Cost = 1500 });
            hasOneChar |= j == i + 1;
        }
        else if (c < 0x80 && char.IsAsciiLetter(c))
        {
            int j = i;
            while (j < n && char.IsAsciiLetterOrDigit(reading[j])) j++;
            Add(begin, end, new Node { Begin = i, End = j, Surface = reading[i..j], Lid = _alphabetId, Rid = _alphabetId, Cost = 2000 });
            hasOneChar |= j == i + 1;
        }
        else if (c == '.')
        {
            int j = i;
            while (j < n && reading[j] == '.') j++;
            int id = _dict.Pos.SentenceEnd(reading.AsSpan(i, j - i));
            Add(begin, end, new Node { Begin = i, End = j, Surface = reading[i..j], Lid = id, Rid = id, Cost = 500 });
        }
        if (!hasOneChar)
        {
            var (id, cost) = SymbolPos(c);
            Add(begin, end, new Node { Begin = i, End = i + 1, Surface = c.ToString(), Lid = id, Rid = id, Cost = cost });
        }
    }

    private (int Id, int Cost) SymbolPos(char c) => c switch
    {
        '。' or '．' or '.' or '！' or '？' or '!' or '?' => (_dict.Pos.SentenceEnd([c]), 500),
        '、' or '，' or ',' => (_commaId, 500),
        '「' or '『' or '（' or '(' or '［' or '[' or '【' or '｛' or '{' or '〈' or '《' => (_openId, 500),
        '」' or '』' or '）' or ')' or '］' or ']' or '】' or '｝' or '}' or '〉' or '》' => (_closeId, 500),
        _ when Kana.IsHiragana(c) || Kana.IsKatakana(c) => (_nounId, UnknownCost),
        _ when char.IsLetterOrDigit(c) => (_nounId, UnknownCost / 2),
        _ => (_symbolId, 2000),
    };

    private static void Add(List<Node>[] begin, List<Node>[] end, Node node)
    {
        begin[node.Begin].Add(node);
        end[node.End].Add(node);
    }

    /// <summary>Thread-local reusable flat stamp-indexed scratch arrays for Viterbi and CostOfRest (avoids Dictionary hashing and per-call allocations).</summary>
    private sealed class SearchScratch
    {
        public int Stamp;
        public int[] RidStamp = [];
        public Node[] RidNode = [];
        public int[] RidCost = [];
        public int[] ActiveRids = [];
        public int[] LidStamp = [];
        public int[] LidTotal = [];
        public Node?[] LidPrev = [];
        public int[] ActiveLids = [];
        public Hypothesis[] Beam = [];
        public int[] BeamCount = [];

        public void EnsurePosCapacity(int id)
        {
            if (id < RidStamp.Length) return;
            int size = Math.Max(id + 64, RidStamp.Length == 0 ? 4096 : RidStamp.Length * 2);
            Array.Resize(ref RidStamp, size);
            Array.Resize(ref RidNode, size);
            Array.Resize(ref RidCost, size);
            Array.Resize(ref ActiveRids, size);
            Array.Resize(ref LidStamp, size);
            Array.Resize(ref LidTotal, size);
            Array.Resize(ref LidPrev, size);
            Array.Resize(ref ActiveLids, size);
        }

        public void NextStamp()
        {
            if (++Stamp == int.MaxValue)
            {
                Array.Clear(RidStamp);
                Array.Clear(LidStamp);
                Stamp = 1;
            }
        }

        public void EnsureBeam(int places)
        {
            int needed = places * BeamWidth;
            if (Beam.Length < needed) Beam = new Hypothesis[Math.Max(needed, Beam.Length * 2)];
            if (BeamCount.Length < places) BeamCount = new int[Math.Max(places, BeamCount.Length * 2)];
        }
    }

    [ThreadStatic]
    private static SearchScratch? t_scratch;

    private static SearchScratch Scratch => t_scratch ??= new SearchScratch();

    /// <summary>Forward Viterbi from <paramref name="from"/> to <paramref name="to"/>; returns the best path's last node.</summary>
    private Node? Viterbi(Lattice lat, int from, int to, int leftRid, int rightLid)
    {
        for (int i = from; i <= to; i++)
            foreach (var nd in lat.BeginAt[i]) { nd.Total = int.MaxValue; nd.Prev = null; }
        // the words are thousands and their parts of speech a few dozen: only the cheapest word of each counts
        var scratch = Scratch;
        scratch.EnsurePosCapacity(Math.Max(Math.Max(leftRid, rightLid), _dict.Pos.Count));
        var startNode = new Node { Begin = from, End = from, Rid = leftRid, Total = 0 };
        for (int i = from; i <= to; i++)
        {
            scratch.NextStamp();
            int stamp = scratch.Stamp;
            int activeRids = 0;
            if (i == from)
            {
                scratch.EnsurePosCapacity(leftRid);
                scratch.RidStamp[leftRid] = stamp;
                scratch.RidNode[leftRid] = startNode;
                scratch.ActiveRids[activeRids++] = leftRid;
            }
            else
            {
                var ends = lat.EndAt[i];
                for (int e = 0; e < ends.Count; e++)
                {
                    var node = ends[e];
                    if (node.Begin < from || node.Total == int.MaxValue) continue;
                    int rid = node.Rid;
                    scratch.EnsurePosCapacity(rid);
                    if (scratch.RidStamp[rid] != stamp)
                    {
                        scratch.RidStamp[rid] = stamp;
                        scratch.RidNode[rid] = node;
                        scratch.ActiveRids[activeRids++] = rid;
                    }
                    else if (node.Total < scratch.RidNode[rid].Total)
                    {
                        scratch.RidNode[rid] = node;
                    }
                }
            }
            if (i == to) return Best(rightLid).Prev;
            if (activeRids == 0) continue;
            var begins = lat.BeginAt[i];
            for (int b = 0; b < begins.Count; b++)
            {
                var node = begins[b];
                if (node.End > to) continue;
                int lid = node.Lid;
                scratch.EnsurePosCapacity(lid);
                int bestTotal;
                Node? bestPrev;
                if (scratch.LidStamp[lid] != stamp)
                {
                    (bestTotal, bestPrev) = Best(lid);
                    scratch.LidStamp[lid] = stamp;
                    scratch.LidTotal[lid] = bestTotal;
                    scratch.LidPrev[lid] = bestPrev;
                }
                else
                {
                    bestTotal = scratch.LidTotal[lid];
                    bestPrev = scratch.LidPrev[lid];
                }
                if (bestTotal != int.MaxValue) (node.Total, node.Prev) = (bestTotal + node.Cost, bestPrev);
            }

            (int Total, Node? Prev) Best(int lid)
            {
                int bestTotal = int.MaxValue;
                Node? bestPrev = null;
                var rids = scratch.ActiveRids;
                var ridNodes = scratch.RidNode;
                for (int r = 0; r < activeRids; r++)
                {
                    int rid = rids[r];
                    var node = ridNodes[rid];
                    int total = node.Total + Connect(lat, rid, lid);
                    if (total < bestTotal) (bestTotal, bestPrev) = (total, node);
                }
                return (bestTotal, bestPrev);
            }
        }
        return null;
    }

    /// <summary>Converts the whole reading. <paramref name="written"/> is what a model wrote for the reading or its beginning.</summary>
    internal List<Segment> Convert(string reading, IUserWords? user, int candidateLimit, TextBefore before, WrittenSentence? written = null)
    {
        if (reading.Length == 0) return [];
        var lat = Build(reading, user, before);
        var path = Search(lat, before, 1)[0].Words;
        if (written is not null) path = TakeOver(written, path, lat);
        var segments = new List<Segment>();
        path.ForEach(Identify);
        // words that together are one of the dictionary (地位 and 側 for ちいかわ) stay in one bunsetsu, which then has that word among
        // its candidates
        bool isWord = lat.BeginAt[0].Exists(w => w.End == reading.Length) && !path.Exists(w => _dict.Pos.Kind(w.Lid) is PosKind.Particle or PosKind.AuxVerb);
        // group into bunsetsu
        var spans = new List<(int Start, int End, int Lid, int Rid)>();
        for (int i = 0; i < path.Count; i++)
        {
            var nd = path[i];
            if (i == 0 || !isWord && _dict.IsBoundary(path[i - 1].Rid, nd.Lid)) spans.Add((nd.Begin, nd.End, nd.Lid, nd.Rid));
            else spans[^1] = (spans[^1].Start, nd.End, spans[^1].Lid, nd.Rid);
        }
        for (int s = 0; s < spans.Count; s++)
        {
            var (start, endPos, lid, rid) = spans[s];
            int rightLid = s == spans.Count - 1 ? 0 : spans[s + 1].Lid;
            var words = path.Where(p => p.Begin >= start && p.End <= endPos).ToList();
            var source = words.Select(p => p.Source).LastOrDefault(s => s != WordSource.Dictionary);
            var follows = s == 0 ? before : Following([.. path.TakeWhile(p => p.End <= start)], before.Content);
            var after = path.Where(p => p.Begin >= endPos).Take(WordsAfter).ToList();
            var best = new Candidate(TextOf(words, lat.InDigits, follows.Last, after.FirstOrDefault()), 0, source);
            var clauseReading = reading[start..endPos];
            bool startsAtStart = start == 0 && before.IsNothing;
            bool endsAtEnd = endPos == reading.Length;
            bool inDigits = lat.InDigits;
            // the lattice is not kept for the candidates: only this clause's slice is rebuilt on demand
            segments.Add(new Segment(clauseReading, best, () => Candidates(BuildSlice(clauseReading, user, startsAtStart, endsAtEnd, inDigits), user, 0, clauseReading.Length, follows, rightLid, candidateLimit, best, after)));
        }
        return segments;
    }

    private const int JunkSplitMargin = 5000;
    private const int MinCandidates = 5;
    /// <summary>In dictionary cost units, 500 for a factor of e: about 1/50 as likely as the best.</summary>
    private const int UnlikelyMargin = 2000;
    /// <summary>かっこ and やじるし have dozens of symbols; the words after them must stay on the first page.</summary>
    private const int MaxEarly = 3;

    /// <summary>The candidates of a bunsetsu are weighed with the words after it, as far as one of them can be near it.</summary>
    private const int WordsAfter = 4;

    /// <param name="best">What the search found with the real neighbours: it comes first.</param>
    private List<Candidate> Candidates(Lattice lat, IUserWords? user, int start, int end, TextBefore before, int rightLid, int limit, Candidate best, List<Node> after)
    {
        var result = new List<Candidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var reading = lat.Reading[start..end];
        string Text(List<Node> words, bool inDigits) => TextOf(words, inDigits, before.Last, after.FirstOrDefault());
        var paths = NBest(lat, start, end, before.Last.Rid, rightLid, limit * 3)
            .Select(p => (p.Words, Surface: Text(p.Words, lat.InDigits), Cost: p.Cost + Weigh(p.Words.Concat(after), before))).ToList();
        int bestCost = paths.Select(p => p.Cost).DefaultIfEmpty().Min();
        foreach (var (words, surface, cost) in paths.OrderBy(p => p.Surface != best.Surface).ThenBy(p => p.Cost))
        {
            var source = words.Exists(n => n.Source == WordSource.UserDictionary) ? WordSource.UserDictionary : WordSource.Dictionary;
            // splits far costlier than the best (胃う, 位雨 for いう) are noise: they push real words, emoji and
            // keigo off the first pages. A few candidates are always kept.
            if (words.Count >= 2 && cost - bestCost > JunkSplitMargin && result.Count >= MinCandidates && source == WordSource.Dictionary) continue;
            // 二十五 and 25
            foreach (var text in (IEnumerable<string>)[surface, Text(words, !lat.InDigits)])
                if (seen.Add(text)) result.Add(new Candidate(text, cost, source));
            if (result.Count >= limit) break;
        }
        if (seen.Add(best.Surface)) result.Insert(0, best);
        else result[0] = result[0] with { Source = best.Source };
        int ri = _dict.Readings.Find(string.Concat(reading.Select(AsListed)));
        if (ri >= 0)
        {
            // What is written down for exactly this reading (Σ, ℃, a name of a domain dictionary) comes before the
            // spellings that are much less likely than the best (四熊, しグマ for しぐま); emoji go after the words.
            int unlikely = result.FindIndex(Math.Min(1, result.Count), c => c.Cost - bestCost > UnlikelyMargin);
            int early = unlikely < 0 ? 0 : MaxEarly;
            var (s, e) = _dict.EntryRange(ri);
            for (int k = s; k < e; k++)
            {
                if ((_dict.Flags(k) & (WordFlags.Symbol | WordFlags.Misspelled | WordFlags.Meltype)) == 0) continue;
                var surface = _dict.Surface(k, reading);
                if (user?.IsUnwanted(reading, surface) == true) continue;
                bool isNew = seen.Add(surface);
                if (early > 0 && (_dict.Flags(k) & (WordFlags.Emoji | WordFlags.Misspelled)) == 0)
                {
                    int at = isNew ? result.Count : result.FindIndex(c => c.Surface == surface);
                    if (at < unlikely) continue; // likely enough by itself
                    var c = isNew ? new Candidate(surface, _dict.Cost(k), WordSource.Dictionary) : result[at];
                    if (!isNew) result.RemoveAt(at);
                    result.Insert(unlikely++, c);
                    early--;
                }
                else if (isNew) result.Add(new Candidate(surface, _dict.Cost(k), WordSource.Dictionary));
            }
            // and every other word of this reading, however unlikely: 妖狐 for ようこ is on none of the paths
            for (int k = s; k < e; k++)
                if (_dict.Surface(k, reading) is var surface && user?.IsUnwanted(reading, surface) != true && seen.Add(surface)) result.Add(new Candidate(surface, _dict.Cost(k), WordSource.Dictionary));
        }
        // When a bunsetsu is a content word followed by particles (まいくらを, べーたを, かちで),
        // also surface Symbol/Misspelled/Meltype entries for the head word with the trailing particles kept.
        if (paths.FirstOrDefault(p => p.Surface == best.Surface).Words is { Count: >= 2 } bestWords)
        {
            int contentEnd = bestWords[0].End;
            if (contentEnd > start && contentEnd < end
                && bestWords.Skip(1).All(w => _dict.Pos.Kind(w.Lid) == PosKind.Particle))
            {
                var head = lat.Reading[start..contentEnd];
                var tail = string.Concat(bestWords.Skip(1).Select(w => w.Surface));
                int hri = _dict.Readings.Find(string.Concat(head.Select(AsListed)));
                if (hri >= 0)
                {
                    var (hs, he) = _dict.EntryRange(hri);
                    for (int k = hs; k < he; k++)
                    {
                        var flags = _dict.Flags(k);
                        if ((flags & (WordFlags.Symbol | WordFlags.Misspelled | WordFlags.Meltype)) == 0 || (flags & WordFlags.Emoji) != 0) continue;
                        var headSurface = _dict.Surface(k, head);
                        if (user?.IsUnwanted(head, headSurface) == true) continue;
                        var combined = headSurface + tail;
                        if (seen.Add(combined)) result.Add(new Candidate(combined, _dict.Cost(k), WordSource.Dictionary));
                    }
                }
            }
        }
        // hiragana, katakana and half-width katakana go last, as in other IMEs
        foreach (var kana in (IEnumerable<string>)[Kana.ToHiragana(reading), Kana.ToKatakana(reading), Kana.ToHalfWidthKatakana(reading)])
            if (seen.Add(kana)) result.Add(new Candidate(kana, UnknownCost, WordSource.Dictionary));
        return result;
    }

    /// <summary>A* N-best over the sub-lattice [start, end).</summary>
    private IEnumerable<(int Cost, List<Node> Words)> NBest(Lattice lat, int start, int end, int leftRid, int rightLid, int maxPaths)
    {
        // forward costs restricted to the span
        var alpha = new Dictionary<Node, int>(ReferenceEqualityComparer.Instance);
        for (int i = start; i < end; i++)
        {
            foreach (var node in lat.BeginAt[i])
            {
                if (node.End > end) continue;
                int best = int.MaxValue;
                if (i == start) best = Connect(lat, leftRid, node.Lid);
                else
                {
                    foreach (var p in lat.EndAt[i])
                    {
                        if (p.Begin < start || !alpha.TryGetValue(p, out var a)) continue;
                        int t = a + _dict.Connection(p.Rid, node.Lid);
                        if (t < best) best = t;
                    }
                }
                if (best == int.MaxValue) continue;
                alpha[node] = best + node.Cost;
            }
        }
        var queue = new PriorityQueue<(Node Node, int G, ImmutablePath? Path), int>();
        foreach (var node in lat.EndAt[end])
        {
            if (node.Begin < start || !alpha.TryGetValue(node, out var a)) continue;
            int g = _dict.Connection(node.Rid, rightLid);
            queue.Enqueue((node, g, new ImmutablePath(node, null)), a + g);
        }
        int pops = 0;
        int produced = 0;
        while (queue.TryDequeue(out var item, out var f) && pops++ < 4000 && produced < maxPaths)
        {
            var (node, g, path) = item;
            if (node.Begin == start)
            {
                produced++;
                yield return (f, [.. path!.Nodes()]);
                continue;
            }
            int g2 = g + node.Cost;
            foreach (var p in lat.EndAt[node.Begin])
            {
                if (p.Begin < start || !alpha.TryGetValue(p, out var ap)) continue;
                int gp = g2 + _dict.Connection(p.Rid, node.Lid);
                queue.Enqueue((p, gp, new ImmutablePath(p, path)), ap + gp);
            }
        }
    }

    private sealed class ImmutablePath(Node node, ImmutablePath? next)
    {
        public Node Node { get; } = node;
        public ImmutablePath? Next { get; } = next;

        public IEnumerable<Node> Nodes()
        {
            for (var p = this; p is not null; p = p.Next) yield return p.Node;
        }
    }
}
