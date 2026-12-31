// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Buffers;
using Meltype.Engine.Conversion;
using Meltype.Engine.Lexicon;
using Meltype.Engine.Romaji;
using Meltype.Engine.Text;
using static Meltype.Engine.Conversion.KanaKanjiConverter;

namespace Meltype.Engine.Detection;

/// <summary>A word of either language at some typed keys.</summary>
internal sealed class KeyNode : Node
{
    public SpanKind Kind;
    /// <summary>For a word of the dictionary, its place there and its reading: most are on no good path, so what they look like is
    /// asked for late.</summary>
    public SystemDictionary? Dictionary;
    public int Entry;
    public string Reading = "";
    /// <summary>The keys n of it that are ん alone (<see cref="LangSpan.LoneNs"/>).</summary>
    public IReadOnlyList<int> LoneNs = [];

    private string? _surface;

    public override string Surface
    {
        get => _surface ??= Dictionary?.Surface(Entry, Reading) ?? "";
        set => _surface = value;
    }

    /// <summary>Resets all fields when reusing a pooled <see cref="KeyNode"/>.</summary>
    public void Reset()
    {
        Begin = 0; End = 0; Lid = 0; Rid = 0; Cost = 0;
        Source = WordSource.Dictionary; Flags = WordFlags.None;
        InDigits = null; OtherReading = null;
        Total = int.MaxValue; Prev = null; Rest = 0;
        Word = 0; Content = 0; Counter = 0;
        IsEnglish = false; Leans = false;
        Kind = SpanKind.Japanese;
        Dictionary = null; Entry = 0; Reading = "";
        LoneNs = []; _surface = null;
    }
}

/// <summary>Thread-local reusable buffers for <see cref="KeyLattice"/> so keystroke detection allocates near-zero GC garbage.</summary>
internal sealed class KeyLatticeScratch
{
    public bool InUse;
    public List<Node>[] Begin = [];
    public List<Node>[] End = [];
    public (bool Known, RomajiUnit? Unit)[] Units = [];
    public KeyNode[] Pool = [];
    public int UsedNodes;
    public int UsedLength;

    public void Prepare(int rawLength)
    {
        int slots = rawLength + 1;
        if (Begin.Length < slots)
        {
            int old = Begin.Length;
            int next = Math.Max(slots, old == 0 ? 64 : old * 2);
            Array.Resize(ref Begin, next);
            Array.Resize(ref End, next);
            for (int i = old; i < next; i++) (Begin[i], End[i]) = (new List<Node>(16), new List<Node>(16));
        }
        for (int i = 0; i < slots; i++) { Begin[i].Clear(); End[i].Clear(); }
        if (Units.Length < rawLength) Units = new (bool, RomajiUnit?)[Math.Max(rawLength, Units.Length == 0 ? 64 : Units.Length * 2)];
        Array.Clear(Units, 0, rawLength);
        UsedNodes = 0;
        UsedLength = slots;
    }

    public KeyNode Rent()
    {
        if (UsedNodes >= Pool.Length)
        {
            int old = Pool.Length;
            Array.Resize(ref Pool, old == 0 ? 512 : old * 2);
            for (int i = old; i < Pool.Length; i++) Pool[i] = new KeyNode();
        }
        var node = Pool[UsedNodes++];
        node.Reset();
        return node;
    }

    public void Release()
    {
        for (int i = 0; i < UsedLength; i++) { Begin[i].Clear(); End[i].Clear(); }
        for (int i = 0; i < UsedNodes; i++) { Pool[i].Prev = null; Pool[i].Dictionary = null; Pool[i].Reading = ""; Pool[i].LoneNs = []; Pool[i].Surface = null!; }
        UsedNodes = 0;
        UsedLength = 0;
        InUse = false;
    }
}

/// <summary>What the words of typed keys are taken from.</summary>
internal sealed record KeyVocabulary(SystemDictionary Dictionary, LanguageLexicon Lexicon, RomajiConverter Romaji,
    KeyConnections Connections, IUserWords? Extra)
{
    public int Noun { get; } = Dictionary.Pos.FindFirst("名詞,一般");
    public int Number { get; } = Dictionary.Pos.FindFirst("名詞,数");
    public int Counter { get; } = Dictionary.Pos.FindFirst("名詞,接尾,助数詞");
    public int Symbol { get; } = Dictionary.Pos.FindFirst("記号,一般");
    public int Comma { get; } = Dictionary.Pos.FindFirst("記号,読点,*,*,*,*,、");
    public int Laugh { get; } = Dictionary.Pos.SentenceEnd("!");
    public int Open { get; } = Dictionary.Pos.FindFirst("記号,括弧開");
    public int Close { get; } = Dictionary.Pos.FindFirst("記号,括弧閉");
}

/// <summary>Lays out every word of either language that typed keys can be. All costs are in the units of the dictionary (500 for a
/// factor of e); those here were fitted to sentences typed with and without English words in them (docs/DEVELOPMENT.md).</summary>
internal sealed class KeyLattice
{
    /// <summary>What an English word that is in no list costs more than its letters, and one that begins with a capital. The names of
    /// files and domains are often in no list.</summary>
    private const int Unknown = 3800, UnknownName = 2800, UnknownFileName = 1000;
    /// <summary>Evidence for a technical word in Latin letters.</summary>
    private const int TechnicalWordBonus = 1800;
    /// <summary>What a file name ends in without the name (拡張子は.json), more than its word: right after a predicate the period ends
    /// the sentence instead (できました。jsonも).</summary>
    private const int EndingAlone = 1850;
    /// <summary>Letters and digits in one word (k8s), and each of them; a number with one letter after it (4o, iPhone16e).</summary>
    private const int Alphanumeric = 2900, AlphanumericCharacter = 3200, Model = 6500;
    /// <summary>A word in capitals, however long; a single one (Tシャツ).</summary>
    private const int Acronym = 6000, OneCapital = 3300;
    /// <summary>A known word that begins with a capital, one with capitals inside where the lists have none, and a word whose
    /// internal capitals match its canonical proper-noun spelling (iPhone, GitHub, TypeScript).</summary>
    private const int Capitalized = 600, MixedCase = 3300, MixedCaseMatch = 2500;
    /// <summary>A Japanese name in Latin letters (Takahashi), more than the name in Japanese.</summary>
    private const int LatinName = 2000;
    /// <summary>What a word of no list costs more when its last letters can be the first of a kana (midium): that is how most keys look on
    /// the way to the next kana (arigat).</summary>
    private const int MaybeUnfinished = 2000;
    /// <summary>One small letter as a word, and w for laughing.</summary>
    private const int OneLetter = 6100, Laugh = 500;
    /// <summary>How much less a listed English word costs that is all there is: Japanese goes on more often, and few of the words that people
    /// convert one by one are also English.</summary>
    private const int Alone = 550;
    /// <summary>What a word of no list costs more than its letters in English text.</summary>
    private const int UnknownInEnglishText = 2400;
    /// <summary>How much less it costs that a text begins with English than that English begins inside of it. One word is no text yet.</summary>
    private const int TextAtStart = 2100;
    /// <summary>A word in -ing whose g is left out (rockin').</summary>
    private const int FormOfSpeech = 1000;
    /// <summary>A unit after a number; a name with symbols (C#).</summary>
    private const int Unit = 4700, SymbolName = 1000;
    /// <summary>A domain whose name is in no list, and each of its letters, which are any (youtu.be).</summary>
    private const int DomainName = 11000, DomainLetter = 1000;
    /// <summary>A capital that cuts a word in capitals, or that is inside Japanese.</summary>
    private const int StrayCapital = 10000;
    /// <summary>Keys that few use for Japanese: cy for ちゃ, x and l for small kana, v, and n' where n is ん by itself (don't).</summary>
    private const int CForT = 3000, SmallKana = 1600, V = 800, NeedlessApostrophe = 4000;
    /// <summary>c for か し く せ こ (cake, ice) is a habit of a few people, who then type all of them so. The cost is that of being one of
    /// them, which the c of the text share.</summary>
    private const int CForK = 5000;
    /// <summary>One n for ん before な or や, where the table wants two: about one in four types so.</summary>
    private const int LoneN = 700;
    /// <summary>A symbol that is spelled with letters (zl → →, z. → …).</summary>
    private const int SpelledSymbol = 4000;
    /// <summary>A Japanese word that is in no list (ぶっぢずむ), and each kana of it. うぇ and すぁ are two.</summary>
    private const int UnknownJapanese = 3900, UnknownKana = 2300;
    /// <summary>The first letters of a kana at the end (kak), and a word that goes on, English (meetin) or Japanese (testsur, ぶっ飛ん), more than
    /// one that is complete. The keys are read the same while typing and after the last one: what is shown is what is committed.</summary>
    private const int UnfinishedKana = 4500, UnfinishedWord = 500, UnfinishedReading = 4000;
    /// <summary>A word that the user chose to have in English or in Japanese: every thousandth word of theirs or so. In English it also
    /// costs that much less than the Japanese noun.</summary>
    private const int ChosenEnglish = 3500, ChosenJapanese = 3000, ThanTheNoun = 1000;
    /// <summary>- as a sign and not as ー, and at the beginning of a word before letters (ls -la); ー that begins the text.</summary>
    private const int Hyphen = 3800, OptionHyphen = 2000, LongVowelAtStart = 5500;

    /// <summary>The longest words looked for, in letters and in kana.</summary>
    private const int LongestWord = 40, LongestReading = 24;

    /// <summary>Words that cost this much more than the cheapest of their reading are left out.</summary>
    private const int Dearer = 6000;
    /// <summary>Bound prefixes of length >= 4 that combine with another English word without a hyphen (protopedia, Kilohearts, Omnisphere).</summary>
    private static readonly HashSet<string> s_compoundPrefixes = new(StringComparer.Ordinal)
    {
        "kilo", "milli", "centi", "deci", "mega", "giga", "tera", "nano", "pico",
        "omni", "multi", "poly", "mono", "micro", "macro",
        "hyper", "ultra", "infra", "inter", "intra", "trans",
        "tele", "electro", "neuro", "cyber", "astro", "aero", "hydro", "thermo",
        "pseudo", "quasi", "semi", "proto", "spectra",
    };

    /// <summary>A 1-kana ichidan verb stem (出, い, ね) at the very end of input is unfinished, not a standalone clause-final word.</summary>
    private const int UnfinishedShortStem = 2500;

    /// <summary>A word that the weights know nothing about.</summary>
    private const uint NoWord = 1;

    private readonly KeyVocabulary _words;
    private readonly string _raw, _lower;
    /// <summary>Where the keys of the composition begin: those before it are typed already.</summary>
    private readonly int _typed;
    /// <summary>The keys begin a sentence.</summary>
    private readonly bool _isStart;
    private readonly DetectionOptions _options;
    private readonly IDetectionMemory? _memory;
    private readonly KeyLatticeScratch? _scratch;
    private readonly List<Node>[] _begin, _end;
    /// <summary>The kana that begins at each key, once asked for.</summary>
    private readonly (bool Known, RomajiUnit? Unit)[] _units;
    /// <summary>The character right before index 0 when building an incremental suffix slice, or '\0' at the start of input.</summary>
    private readonly char _prevChar;
    /// <summary>What each c for か し く せ こ costs in this text.</summary>
    private readonly int _cForK;

    private KeyLattice(KeyVocabulary words, string raw, int typed, bool isStart, DetectionOptions options, IDetectionMemory? memory, KeyLatticeScratch? scratch, char prevChar, int? cForKOverride)
    {
        (_words, _raw, _lower, _typed, _isStart, _options, _memory, _scratch, _prevChar) = (words, raw, raw.ToLowerInvariant(), typed, isStart, options, memory, scratch, prevChar);
        if (scratch is not null)
        {
            scratch.Prepare(raw.Length);
            (_begin, _end, _units) = (scratch.Begin, scratch.End, scratch.Units);
        }
        else
        {
            (_begin, _end) = (new List<Node>[raw.Length + 1], new List<Node>[raw.Length + 1]);
            _units = new (bool, RomajiUnit?)[raw.Length];
            for (int i = 0; i <= raw.Length; i++) (_begin[i], _end[i]) = ([], []);
        }
        // who types ka, ku or ko does not have the habit
        _cForK = cForKOverride ?? ComputeCForK(_lower);
        for (int i = 0; i < raw.Length; i++)
            if (i == 0 || _end[i].Count > 0) WordsAt(i);
    }

    internal static int ComputeCForK(ReadOnlySpan<char> text)
    {
        int cCount = 0;
        for (int k = 0; k < text.Length - 1; k++)
        {
            char a = char.ToLowerInvariant(text[k]);
            char b = char.ToLowerInvariant(text[k + 1]);
            if (a == 'k' && b is 'a' or 'u' or 'o') return CForK;
            if (a == 'c' && b is 'a' or 'i' or 'u' or 'e' or 'o') cCount++;
        }
        return CForK / Math.Max(1, cCount);
    }

    private KeyNode Rent() => _scratch is not null ? _scratch.Rent() : new KeyNode();

    /// <param name="typed">Where the keys of the composition begin in <paramref name="raw"/>: what is before them is typed already,
    /// and is only there to tell what goes on.</param>
    /// <param name="isStart">All of it begins a sentence.</param>
    public static Lattice Build(KeyVocabulary words, string raw, int typed, bool isStart, DetectionOptions options, IDetectionMemory? memory, KeyLatticeScratch? scratch = null, char prevChar = '\0', int? cForKOverride = null)
    {
        var keys = new KeyLattice(words, raw, typed, isStart, options, memory, scratch, prevChar, cForKOverride);
        return new Lattice { Reading = raw, BeginAt = keys._begin, EndAt = keys._end, Connect = words.Connections.Cost, Follows = options.BeforeEnglish ? words.Connections.IdOf(KeyPos.EnglishAfter) : 0 };
    }

    private char PrevChar(int i) => i > 0 ? _raw[i - 1] : _prevChar;

    private void Add(int start, int end, SpanKind kind, int pos, int cost, string surface = "", uint word = NoWord, uint content = 0)
    {
        var node = Rent();
        node.Begin = start; node.End = end; node.Kind = kind; node.Lid = pos; node.Rid = pos;
        node.Cost = cost; node.Surface = surface; node.Word = word; node.Content = content;
        node.IsEnglish = kind == SpanKind.English && word != NoWord;
        Add(node);
    }

    private void Add(int start, int end, SpanKind kind, KeyPos pos, int cost) => Add(start, end, kind, _words.Connections.IdOf(pos), cost);

    private void Add(KeyNode node)
    {
        if (node.Kind == SpanKind.English && node.Begin >= _typed) node.Cost += _options.EnglishBias;
        _begin[node.Begin].Add(node);
        _end[node.End].Add(node);
    }

    private void WordsAt(int i)
    {
        bool typed = i < _typed;
        int limit = typed ? _typed : _raw.Length;
        if (_options.Mode == DetectionMode.JapaneseOnly)
        {
            AllJapanese(i, limit);
            return;
        }
        char c = _raw[i];
        bool beginsJapanese = false;
        if (c == ' ')
        {
            Add(i, i + 1, SpanKind.Space, KeyPos.SpaceAfterEnglish, 0);
            Add(i, i + 1, SpanKind.Space, KeyPos.SpaceInEnglishText, 0);
            Add(i, i + 1, SpanKind.Space, KeyPos.SpaceAfterJapanese, 0);
        }
        else if (VerbatimWords.EndOf(_raw, i, limit, _options) is var end and > 0 && (c != '/' || _options.CommandPrefixVerbatim || !IsAllKana(i, end)))
        {
            Add(i, end, SpanKind.Verbatim, KeyPos.English, 0);
        }
        else
        {
            if (Kana.IsKana(c) || Kana.IsKanji(c)) Add(i, EndOfRun(i, limit, k => Kana.IsKana(k) || Kana.IsKanji(k)), SpanKind.Japanese, _words.Noun, 0);
            else if (char.IsAsciiDigit(c)) Number(i, limit);
            else if (!char.IsAsciiLetter(c)) Sign(i, limit);
            else if (_options.Mode != DetectionMode.Auto) Letters(i, limit);
            else
            {
                Alphanumerics(i, limit);
                if (!typed)
                {
                    RomajiSymbols(i, limit);
                    beginsJapanese = JapaneseWords(i, limit);
                }
            }
            if (_options.Mode != DetectionMode.Auto) return;
            EnglishWords(i, limit, beginsJapanese);
            Domain(i, limit);
            FileName(i, limit);
        }
    }

    /// <summary>A domain that is romaji too (youtu.be): the end of one sentence and the next cost less when they are natural
    /// (すごく。もえ).</summary>
    private void Domain(int i, int limit)
    {
        if (VerbatimWords.RomajiDomain(_raw, i, limit) is not (var name, var end)) return;
        var word = _lower.AsSpan(name);
        Add(i, end, SpanKind.Verbatim, KeyPos.English, _words.Lexicon.Word(word, _words.Lexicon.Listed.Find(word), beforeHyphen: false).Cost ?? DomainName + DomainLetter * word.Length);
    }

    /// <summary>A word and what a file name or a domain ends in (memo.txt, konofairuha|main.py, memo.txt|nikaku). A typed word begins
    /// with such a name also when it is a Japanese one (kakeibo.csv), and all of it is one when the letters are any (tabelog.com).</summary>
    private void FileName(int i, int limit)
    {
        int dot = EndOfRun(i, limit, char.IsAsciiLetter);
        // .NET in kore.NETde is a name by itself
        if (dot == i || dot + 1 >= limit || _raw[dot] != '.' || char.IsAsciiLetterLower(_raw[dot - 1]) && char.IsAsciiLetterUpper(_raw[dot + 1])) return;
        bool begins = i == _typed || VerbatimWords.IsWordStart(_raw, i);
        var nodes = _begin[i];
        int englishCost = int.MaxValue;
        bool hasParticleOrAux = false;
        for (int k = 0; k < nodes.Count; k++)
        {
            var n = (KeyNode)nodes[k];
            if (n.End != dot) continue;
            if (n.Kind == SpanKind.English && n.Cost < englishCost) englishCost = n.Cost;
            if (!begins && n.Dictionary is not null && _words.Dictionary.Pos.Kind(n.Lid) is PosKind.Particle or PosKind.AuxVerb) hasParticleOrAux = true;
        }
        // ha in kakutyousiha.json is no name
        if (!begins && (dot - i < 2 || hasParticleOrAux)) return;
        int? name = englishCost == int.MaxValue ? null : englishCost;
        // hai.pdfwookuru is no hai.pdf
        if (begins && Cheapest(i, dot, k => k is PosKind.Noun or PosKind.Interjection) is { Kind: PosKind.Noun } noun) name = Math.Min(name ?? int.MaxValue, noun.Cost);
        foreach (int end in VerbatimWords.EndsOfName(_raw, dot, limit))
        {
            bool goesOn = end < limit && char.IsAsciiLetter(_raw[end]);
            // test.sonoato, kyouha.hare: the next word
            if (goesOn && IsKanaTo(dot + 1, end, limit)) continue;
            int? cost = begins && !goesOn ? Math.Min(name ?? int.MaxValue, UnknownFileName + Spelling(i, dot)) : name;
            if (cost is { } c) Name(end, c);
        }
        // the other endings only make a name of an English word: those that are kana too, and what is in no list and no kana (Meltype.gcno)
        int stop = EndOfRun(dot + 1, limit, char.IsAsciiLetter);
        if (englishCost == int.MaxValue) return;
        if (VerbatimWords.IsKanaEnding(_raw.AsSpan(dot + 1, stop - dot - 1))) Name(stop, englishCost);
        else if (!IsKanaTo(dot + 1, stop, limit)) Name(stop, englishCost + Spelling(dot + 1, stop));

        void Name(int end, int cost)
        {
            var node = Rent();
            node.Begin = i; node.End = end; node.Kind = SpanKind.Verbatim;
            node.Lid = _words.Connections.IdOf(begins ? KeyPos.English : KeyPos.FileName);
            node.Rid = _words.Connections.IdOf(KeyPos.English);
            node.Cost = cost; node.Word = NoWord;
            Add(node);
        }
    }

    /// <summary>The keys from <paramref name="start"/> are kana at least up to <paramref name="end"/>.</summary>
    private bool IsKanaTo(int start, int end, int limit)
    {
        while (start < end && UnitAt(start, limit) is { IsKana: true } unit) start = unit.RawEnd;
        return start >= end;
    }

    /// <summary>All letters among the keys are kana.</summary>
    private bool IsAllKana(int start, int end)
    {
        for (int at = start; at < end; at++)
        {
            int stop = EndOfRun(at, end, char.IsAsciiLetter);
            if (!IsKanaTo(at, stop, end)) return false;
            at = stop;
        }
        return true;
    }

    /// <summary>What the letters cost as those of a word that is in no list.</summary>
    private int Spelling(int start, int end)
    {
        int state = LetterCosts.Start, cost = 0;
        for (int i = start; i < end; i++) cost += _words.Lexicon.Letters.Next(ref state, _lower[i]);
        return cost + _words.Lexicon.Letters.End(state);
    }

    private int EndOfRun(int i, int limit, Func<char, bool> belongs)
    {
        while (i < limit && belongs(_raw[i])) i++;
        return i;
    }

    /// <summary>The words do not decide the language: letters stay as typed from a capital on.</summary>
    private void Letters(int i, int limit)
    {
        int end = EndOfRun(i, limit, c => char.IsAsciiLetter(c) || c is '-' or '\'');
        if (char.IsAsciiLetterUpper(_raw[i]))
        {
            Add(i, end, SpanKind.English, KeyPos.English, 0);
            return;
        }
        AllJapanese(i, end);
        RomajiSymbols(i, limit);
    }

    /// <summary>Only Japanese words, and the keys that are no romaji one by one.</summary>
    private void AllJapanese(int i, int limit)
    {
        JapaneseWords(i, limit);
        if (_begin[i].Count == 0) Add(i, i + 1, SpanKind.Japanese, _words.Noun, UnknownJapanese + UnknownKana);
    }

    // ---------------------------------------------------------------- digits and symbols

    private void Number(int i, int limit)
    {
        int j = i;
        while (j < limit && (char.IsAsciiDigit(_raw[j]) || _raw[j] is '.' or ',' or ':' && j + 1 < limit && char.IsAsciiDigit(_raw[j + 1]))) j++;
        Add(i, j, SpanKind.Literal, _words.Number, 1500);
        if (_options.Mode == DetectionMode.Auto && j < limit && char.IsAsciiLetter(_raw[j]))
        {
            var node = Rent();
            node.Begin = i; node.End = j + 1; node.Kind = SpanKind.English;
            node.Lid = _words.Connections.IdOf(j + 1 == _raw.Length ? KeyPos.LastModel : KeyPos.Model);
            node.Rid = _words.Connections.IdOf(KeyPos.English);
            node.Cost = Model; node.Word = NoWord;
            Add(node);
        }
    }

    private void Sign(int i, int limit)
    {
        // an escape in text ("\n" in kaigyouha\ndesu): the backslash and one letter stay as typed
        if (_raw[i] == '\\' && i + 1 < limit && char.IsAsciiLetter(_raw[i + 1])) Add(i, i + 2, SpanKind.Verbatim, KeyPos.English, 0);
        bool typed = i < _typed;
        if (!typed && RomajiSymbols(i, limit)) return;
        // -- is one sign (--help), and so is ...
        int end = _raw[i] is '-' or '.' ? EndOfRun(i, limit, c => c == _raw[i]) : i + 1;
        var (pos, cost) = _raw[i] switch
        {
            // no text begins with 。
            '.' or '!' or '?' => (_words.Dictionary.Pos.SentenceEnd(_raw.AsSpan(i, end - i)), 500 + (i == 0 && _isStart && _raw[i] == '.' && end == 1 ? KeyConnections.LooseAffix : 0)),
            ',' => (_words.Comma, 500),
            '(' or '[' or '{' or '"' => (_words.Open, 500),
            ')' or ']' or '}' => (_words.Close, 500),
            '-' => (_words.Symbol, Hyphen),
            _ => (_words.Symbol, 2000),
        };
        Add(i, end, SpanKind.Literal, pos, cost);
        // English text goes on after it (Well, it depends.)
        if (_raw[i] is ',' or '.' or '!' or '?' or ':' or ';' && end < limit && _raw[end] == ' ') Add(i, end, SpanKind.Literal, KeyPos.SpaceInEnglishText, 500);
        // the ending of a file name by itself (.json); one that is kana too (.me) is the next sentence where there was one
        if (_raw[i] == '.')
            foreach (int stop in VerbatimWords.EndsOfName(_raw, i, limit))
                if (i == 0 && _isStart || !IsKanaTo(i + 1, stop, limit)) Add(i, stop, SpanKind.English, KeyPos.English, (_words.Lexicon.Word(_lower[(i + 1)..stop]).Cost ?? UnknownFileName + Spelling(i + 1, stop)) + EndingAlone);
        if (_raw[i] != '-') return;
        Add(i, i + 1, SpanKind.English, KeyPos.EnglishHyphen, 0);
        if (PrevChar(i) is var prev && (prev != '\0' ? prev == ' ' : _isStart))
        {
            var node = Rent();
            node.Begin = i; node.End = end; node.Kind = SpanKind.Literal;
            node.Lid = _words.Symbol; node.Rid = _words.Connections.IdOf(KeyPos.EnglishHyphen);
            node.Cost = OptionHyphen; node.Word = NoWord;
            Add(node);
        }
        // next to a digit it is no long vowel (10-20, -5)
        if (!typed && !(PrevChar(i) is var p && char.IsAsciiDigit(p) || i + 1 < limit && char.IsAsciiDigit(_raw[i + 1]))) JapaneseWords(i, limit);
    }

    /// <summary>Spellings of the romaji table with a symbol in them (z. is …, z/ is ・, and the user's own such as ; for っ). The long
    /// vowel, ~ and the apostrophe of n' are read elsewhere.</summary>
    private bool RomajiSymbols(int i, int limit)
    {
        bool any = false;
        for (int length = Math.Min(_words.Romaji.Table.MaxInputLength, limit - i); length >= 1; length--)
        {
            var spelling = _lower.AsSpan(i, length);
            if (spelling is "-" or "~" || spelling.IndexOfAnyExcept(s_letters) < 0 || !_words.Romaji.Table.Contains(spelling)) continue;
            Add(i, i + length, SpanKind.Japanese, _words.Symbol, spelling.IndexOfAnyInRange('a', 'z') < 0 ? 500 : SpelledSymbol);
            any = true;
        }
        return any;
    }

    private static readonly SearchValues<char> s_letters = SearchValues.Create("abcdefghijklmnopqrstuvwxyz'");

    // ---------------------------------------------------------------- English

    /// <summary>A word of letters and digits (k8s, i18n, gpt4o) ends at most two letters after a digit: more are the next word
    /// (k8sde → k8s + で).</summary>
    private void Alphanumerics(int i, int limit)
    {
        if (PrevChar(i) is var prev && char.IsAsciiLetterOrDigit(prev)) return;
        int digit = EndOfRun(i, limit, char.IsAsciiLetter);
        for (int j = digit, letters = 3; j < limit && char.IsAsciiLetterOrDigit(_raw[j]); j++)
        {
            letters = char.IsAsciiDigit(_raw[j]) ? 0 : letters + 1;
            if (letters <= 2) Add(i, j + 1, SpanKind.English, KeyPos.English, Alphanumeric + AlphanumericCharacter * (j + 1 - i));
        }
    }

    /// <param name="beginsJapanese">A reading of the dictionary begins with the keys from here to the end.</param>
    private void EnglishWords(int i, int limit, bool beginsJapanese)
    {
        // from the first digit or symbol on only names with symbols (C#, .NET)
        bool all = char.IsAsciiLetter(_raw[i]);
        var lexicon = _words.Lexicon;
        var listed = lexicon.Listed.All;
        var mixed = _words.Dictionary.Readings.All;
        var letters = lexicon.Letters;
        char prev = PrevChar(i);
        bool typed = i < _typed, afterNumber = char.IsAsciiDigit(prev);
        // English text does not begin in the middle of letters
        bool text = prev == '\0' || !char.IsAsciiLetter(prev), afterHyphen = prev == '-';
        // up to where the letters are whole kana, how unusual they are, what they cost as the letters of a word, and how many are capitals
        int kana = i, unusual = 0, state = LetterCosts.Start, spelling = 0, capitals = 0;
        for (int j = i + 1; j <= Math.Min(limit, i + LongestWord); j++)
        {
            char c = _lower[j - 1];
            if (listed.First < listed.End) listed = lexicon.Listed.GoingOnWith(listed, j - 1 - i, c);
            if (!typed && mixed.First < mixed.End) mixed = _words.Dictionary.Readings.GoingOnWith(mixed, j - 1 - i, c);
            int index = listed.First < listed.End && lexicon.Listed.Length(listed.First) == j - i ? listed.First : -1;
            var marks = index < 0 ? EnglishMarks.None : lexicon.Marks(index);
            if ((marks & EnglishMarks.Symbols) != 0) Add(i, j, SpanKind.English, KeyPos.English, SymbolName);
            all &= char.IsAsciiLetter(c) || c == '\'';
            if (!all)
            {
                if (listed.First >= listed.End) return;
                continue;
            }
            if (c == '\'')
            {
                // the g of swinging left out
                if (_lower.AsSpan(i, j - 1 - i).EndsWith("in") && lexicon.Word(_lower[i..(j - 1)] + "g") is { Cost: not null } full) Add(i, j, SpanKind.English, KeyPos.English, full.Cost.Value + FormOfSpeech);
                continue;
            }
            spelling += letters.Next(ref state, c);
            // what is typed already is whole words
            if (typed && EndOfRun(j, limit, k => k == '\'') is var next && next < limit && char.IsAsciiLetter(_raw[next])) continue;
            if (char.IsAsciiLetterUpper(_raw[j - 1])) capitals++;
            for (; UnitAt(kana, limit) is { IsKana: true } unit && unit.RawEnd <= j; kana = unit.RawEnd) unusual += Unusual(kana, unit.RawEnd);

            var word = _lower.AsSpan(i, j - i);
            // what is typed already is English
            var asKana = typed ? Kanas.None : KanasOf(kana, j);
            bool isKana = asKana != Kanas.None;
            var chosen = _memory?.Lookup(word) ?? (lexicon.IsOwn(word) || _words.Extra?.IsRegistered(word) == true ? SpanKind.English : null);
            if (chosen == SpanKind.Japanese)
            {
                Add(i, j, SpanKind.Japanese, _words.Noun, ChosenJapanese, _words.Romaji.ToKana(word), word: 0);
                continue;
            }
            if (afterNumber && (marks & EnglishMarks.Unit) != 0) Add(i, j, SpanKind.English, _words.Counter, Unit);
            // the first key of a kana is no word by itself (wakatta, moki, kwo)
            bool beginsKana = !typed && capitals == 0 && j < _raw.Length && _lower[j] is 'a' or 'i' or 'u' or 'e' or 'o';
            if (j == i + 1 && (beginsKana || !typed && capitals == 0 && UnitAt(i, limit) is { IsKana: true } whole && whole.RawEnd > j)) continue;
            if (capitals == 0 && !beginsKana && word.IndexOfAnyExcept('w') < 0) Add(i, j, SpanKind.English, _words.Laugh, Laugh);
            var known = lexicon.Word(word, index, beforeHyphen: j < limit && _raw[j] == '-');
            // the last word may go on (meetin)
            bool unfinished = j == _raw.Length;
            if (unfinished && i == 0 && _isStart && index >= 0) known = known with { Cost = known.Cost - Alone };
            if (unfinished && !(isKana && beginsJapanese)) known = known.OrCheaper(lexicon.Cheapest(listed).Plus(UnfinishedWord));
            int unknown = spelling + (unfinished ? 0 : letters.End(state));
            var (id, content) = _words.Dictionary.English.Ids(index, word);
            int cost = EnglishCost(i, j, index, word, known.Cost, unknown, asKana, unusual > 0, capitals) ?? int.MaxValue;
            // Spelled ん (xn) before a/u/e/o (maxnano = まんあの, boxnaka = ぼんあか) competes with x-ending English + na-row;
            // keep x-ending English + ni (maxnishitara, fixnisuru) untouched.
            if (cost != int.MaxValue && !typed && capitals == 0 && word[^1] == 'x' && j + 1 < limit && _lower[j] == 'n' && _lower[j + 1] is 'a' or 'u' or 'e' or 'o')
                cost += 3500;
            if (cost != int.MaxValue && capitals == 0 && (marks & EnglishMarks.BeforeSuru) != 0 && IsSuruForm(j, limit, word))
                cost -= TechnicalWordBonus;
            // A technical term after another English word is unlikely to begin a Japanese particle (Docker node).
            if (cost != int.MaxValue && capitals == 0 && (marks & EnglishMarks.BeforeSuru) != 0 && i > 0 && _raw[i - 1] == ' ')
            {
                int start = i - 1;
                while (start > 0 && char.IsAsciiLetter(_raw[start - 1])) start--;
                if (i - 1 - start >= 3 && lexicon.Listed.Find(_lower.AsSpan(start, i - 1 - start)) >= 0) cost -= TechnicalWordBonus;
            }
            if (chosen == SpanKind.English)
            {
                // when nothing else is typed, the choice decides, also over particles (node, site)
                cost = Math.Min(cost, i == _typed && j == _raw.Length ? 0 : ChosenEnglish);
                if (isKana && Cheapest(i, j, k => k is PosKind.Noun or PosKind.ProperNoun) is { } japanese)
                    (cost, id, content) = (Math.Min(cost, japanese.Cost - ThanTheNoun), WordWeights.Id(japanese.Surface, 'n'), WordWeights.Id(japanese.Surface));
            }
            if (cost != int.MaxValue) Add(i, j, SpanKind.English, _words.Connections.IdOf(KeyPos.English), cost, "", id, content);
            // Dictionary entries whose reading starts with ASCII letters followed by kana (Windowsアプリ: windowsあぷり, iOSアプリ: iosあぷり)
            if (!typed && j < limit && j - i >= 2 && mixed.First < mixed.End)
                Spell(i, j, limit, _lower[i..j], mixed, 0, []);
            // A bound prefix (proto, kilo, mega, omni) before another ASCII letter joins only an English word (protopedia, Kilohearts)
            if (j < limit && char.IsAsciiLetter(_raw[j]) && j - i >= 4 && ((marks & EnglishMarks.Prefix) != 0 || s_compoundPrefixes.GetAlternateLookup<ReadOnlySpan<char>>().Contains(word))
                && (capitals == 0 || capitals == 1 && char.IsAsciiLetterUpper(_raw[i]) || capitals == j - i))
            {
                int prefixCost = 4500 + (capitals == 1 ? Capitalized : 0);
                var node = Rent();
                node.Begin = i; node.End = j; node.Kind = SpanKind.English;
                node.Lid = _words.Connections.IdOf(KeyPos.English); node.Rid = _words.Connections.IdOf(KeyPos.EnglishPrefix);
                node.Cost = prefixCost; node.Word = id; node.Content = content; node.IsEnglish = true;
                Add(node);
            }
            if (cost == int.MaxValue && known.InText is null) continue;
            // it begins with A, not a: a alone is あ
            if (!text || i == 0 && j == 1 && capitals == 0) continue;
            cost = Math.Min(cost, known.InText ?? UnknownInEnglishText + unknown) - (i == 0 && _isStart && (j < _raw.Length ? !char.IsAsciiLetterOrDigit(_raw[j]) : _options.BeforeEnglish) ? TextAtStart : 0);
            Add(i, j, SpanKind.English, _words.Connections.IdOf(KeyPos.EnglishText), cost, "", id, content);
            if (afterHyphen)
            {
                var node = Rent();
                node.Begin = i; node.End = j; node.Kind = SpanKind.English;
                node.Lid = _words.Connections.IdOf(KeyPos.Hyphened); node.Rid = _words.Connections.IdOf(KeyPos.English);
                node.Cost = cost; node.Word = id; node.Content = content; node.IsEnglish = true;
                Add(node);
            }
        }
    }

    private enum Kanas { None, Whole, Unfinished }

    private bool IsSuruForm(int at, int limit, ReadOnlySpan<char> word)
    {
        if (at >= limit || UnitAt(at, limit) is not { IsKana: true } first || first.RawEnd >= limit ||
            UnitAt(first.RawEnd, limit) is not { IsKana: true } second) return false;
        if ((first.Text, second.Text) is not (("す", "る" or "れ") or ("し", "た" or "て" or "ま" or "な" or "よ" or "と" or "ろ") or ("さ", "れ") or ("せ", "ず"))) return false;
        // 焦らして is a Japanese verb, even though Jira + して is also possible.
        var dict = _words.Dictionary;
        var kana = _words.Romaji.ToKana(word);
        // ので and ごと can precede する as Japanese grammatical words.
        int whole = dict.Readings.Find(kana);
        if (whole >= 0)
        {
            var (a, b) = dict.EntryRange(whole);
            for (int i = a; i < b; i++)
                if (dict.Cost(i) <= 1000 && (dict.Pos.Kind(dict.Lid(i)) is PosKind.Particle or PosKind.Suffix ||
                    dict.Pos.Feature(dict.Lid(i)).StartsWith("名詞,非自立", StringComparison.Ordinal))) return false;
        }
        var reading = kana + first.Text;
        int index = dict.Readings.Find(reading);
        if (index < 0) return true;
        var (start, end) = dict.EntryRange(index);
        for (int i = start; i < end; i++)
            if (dict.Pos.Kind(dict.Lid(i)) == PosKind.Verb) return false;
        return true;
    }

    /// <summary>Whether the letters are kana when those from <paramref name="start"/> to <paramref name="end"/> are left after the last whole
    /// one: none are, or a last n, or at the end of the keys the first of a kana that is still to come.</summary>
    private Kanas KanasOf(int start, int end)
    {
        var rest = _lower.AsSpan(start, end - start);
        if (rest is "" or "n") return Kanas.Whole;
        if (end == _raw.Length) return _words.Romaji.Table.IsPrefix(rest) ? Kanas.Unfinished : Kanas.None;
        return _words.Romaji.Table.TryGet(rest, out var rule) && rule.Remain.Length == 0 ? Kanas.Whole : Kanas.None;
    }

    /// <summary>What it costs that the letters are an English word, or null when nothing says so: small letters of no list that
    /// people type for Japanese.</summary>
    /// <param name="spelling">What the letters cost as those of a word that is in no list.</param>
    /// <param name="japanese">Whether the letters are kana.</param>
    /// <param name="unusual">Few type them for Japanese.</param>
    private int? EnglishCost(int i, int j, int index, ReadOnlySpan<char> lower, int? known, int spelling, Kanas japanese, bool unusual, int capitals)
    {
        int length = j - i, unknown = Unknown + spelling;
        if (length == 1 && capitals == 0) return OneLetter;
        if (capitals == 0) return japanese == Kanas.Whole && !unusual ? known : Math.Min(known ?? int.MaxValue, japanese == Kanas.Unfinished && !unusual ? unknown + MaybeUnfinished : unknown);
        var typed = _raw.AsSpan(i, length);
        if (capitals == length)
        {
            int cost = Math.Min(known ?? int.MaxValue, length == 1 ? OneCapital : Acronym);
            return j < _raw.Length && char.IsAsciiLetterUpper(_raw[j]) ? cost + StrayCapital : cost;
        }
        if (known is not null && typed.SequenceEqual(_words.Lexicon.ProperCase(index, lower)))
            return typed[1..].IndexOfAnyInRange('A', 'Z') >= 0 && !(capitals == length - 1 && capitals > 1 && i > 0 && char.IsAsciiLetter(_raw[i - 1]))
                ? Math.Max(0, known.Value - MixedCaseMatch) : known;
        // one small letter before an acronym (oRPC, iOS)
        if (capitals == length - 1 && capitals > 1 && char.IsAsciiLetterLower(typed[0]) && !(i > 0 && char.IsAsciiLetter(_raw[i - 1])) && !(j < _raw.Length && char.IsAsciiLetterUpper(_raw[j])))
            return Math.Min(known ?? int.MaxValue, Acronym);
        if (capitals > 1 || !char.IsAsciiLetterUpper(typed[0])) return known + MixedCase ?? unknown;
        int word = known + Capitalized ?? UnknownName + spelling;
        return japanese == Kanas.Whole && JapaneseName(i, j) is { } name ? Math.Min(word, name + LatinName) : word;
    }

    /// <summary>What the cheapest Japanese name of a person or a place costs that the letters spell, or null. In names long vowels are left
    /// out (Ryota is りょうた), and one n can be ん before any letter (Junichi).</summary>
    private int? JapaneseName(int start, int end)
    {
        var dict = _words.Dictionary;
        int? best = null;
        Spell(start, dict.Readings.All, 0);
        return best;

        void Spell(int at, (int First, int End) readings, int length)
        {
            if (readings.First >= readings.End) return;
            if (at == end)
            {
                if (dict.Readings.Length(readings.First) != length) return;
                var (first, last) = dict.EntryRange(readings.First);
                for (int e = first; e < last && (best is null || dict.Cost(e) < best); e++)
                    if (dict.Pos.Fields(dict.Lid(e)) is ["名詞", "固有名詞", "人名" or "地域", ..] && !HasTitle(dict.Surface(e, dict.Readings[readings.First]))) best = dict.Cost(e);
                return;
            }
            if (_lower[at] == 'n') Spell(at + 1, FollowedBy(readings, length, "ん"), length + 1);
            if (UnitAt(at, _raw.Length) is not { IsKana: true } unit || unit.RawEnd > end) return;
            var next = FollowedBy(readings, length, unit.Text);
            length += unit.Text.Length;
            Spell(unit.RawEnd, next, length);
            if (_lower[unit.RawEnd - 1] is 'o' or 'u') Spell(unit.RawEnd, FollowedBy(next, length, "う"), length + 1);
        }

        // 田中さん is in the dictionary too, but is written Tanakaさん
        static bool HasTitle(string name) => s_titles.Any(title => name.EndsWith(title, StringComparison.Ordinal));
    }

    private static readonly string[] s_titles = ["さん", "ちゃん", "くん", "君"];

    /// <summary>The cheapest Japanese word that the keys can be.</summary>
    private (int Cost, string Surface, PosKind Kind)? Cheapest(int start, int end, Func<PosKind, bool> of)
    {
        var dict = _words.Dictionary;
        var pos = dict.Pos;
        KeyNode? best = null;
        int bestCost = int.MaxValue;
        var nodes = _begin[start];
        for (int k = 0; k < nodes.Count; k++)
        {
            var n = (KeyNode)nodes[k];
            if (n.End != end || n.Dictionary is null || !of(pos.Kind(n.Lid))) continue;
            int cost = dict.Cost(n.Entry);
            if (cost < bestCost) (best, bestCost) = (n, cost);
        }
        return best is null ? null : (bestCost, best.Surface, pos.Kind(best.Lid));
    }

    // ---------------------------------------------------------------- Japanese

    private RomajiUnit? UnitAt(int at, int limit)
    {
        if (at >= limit) return null;
        ref var unit = ref _units[at];
        if (!unit.Known) unit = (true, _words.Romaji.UnitAt(_lower.AsSpan(0, EndOfRun(at, limit, IsRomajiKey)), at));
        return unit.Unit;
    }

    private static bool IsRomajiKey(char c) => char.IsAsciiLetter(c) || c is '-' or '\'';

    /// <returns>A reading of the dictionary begins with the keys from <paramref name="start"/> to the end.</returns>
    private bool JapaneseWords(int start, int limit)
    {
        int end = EndOfRun(start, limit, IsRomajiKey);
        if (UnitAt(start, limit) is not null) return Spell(start, start, end, "", _words.Dictionary.Readings.All, 0, []);
        if (_lower.AsSpan(start, end - start) is "n") Add(start, end, SpanKind.Japanese, _words.Noun, 3000 + Unusual(start, end), "ん", word: 0);
        else if (end == _raw.Length)
            // with w after another consonant the kana goes on with a small one (ぐぁ), which few words have
            Add(start, end, SpanKind.Japanese, KeyPos.Unfinished, UnfinishedKana + (_lower[start] is 'x' or 'l' || end - start > 1 && _lower[end - 1] == 'w' ? SmallKana : 0) + (char.IsAsciiLetterUpper(_raw[start]) ? StrayCapital : 0));
        return true;
    }

    /// <summary>Adds the words that begin at <paramref name="start"/> and are longer than <paramref name="kana"/>, which the keys up
    /// to <paramref name="at"/> spell.</summary>
    /// <param name="readings">The readings of the dictionary that begin with <paramref name="kana"/>.</param>
    /// <returns>One of them goes on to the last key.</returns>
    private bool Spell(int start, int at, int end, string kana, (int First, int End) readings, int cost, IReadOnlyList<int> loneNs)
    {
        bool begins = false;
        while (kana.Length < LongestReading)
        {
            string more;
            int stop;
            // a reading with letters in it (みとうjr), but not the first key of a sound (the r of jra)
            if (at < end && readings.First < readings.End && !(UnitAt(at, end) is { IsKana: true } sound && sound.RawEnd > at + 1) && _words.Dictionary.Readings.GoingOnWith(readings, kana.Length, _lower[at]) is var typed && typed.First < typed.End)
            {
                // one of letters and symbols alone is no Japanese word (-)
                bool hasKana = false;
                for (int k = 0; k < kana.Length; k++) if (Kana.IsKana(kana[k])) { hasKana = true; break; }
                string nextKana = kana + _raw[at];
                if (hasKana) Words(start, at + 1, nextKana, typed, cost, loneNs);
                begins |= Spell(start, at + 1, end, nextKana, typed, cost, loneNs);
            }
            if (UnitAt(at, end) is { } unit)
            {
                if (!unit.IsKana) return begins;
                (more, stop) = (unit.Text, unit.RawEnd);
                if (CanBeLoneN(at, end, unit, kana))
                {
                    var n = FollowedBy(readings, kana.Length, "ん");
                    IReadOnlyList<int> with = [.. loneNs, at];
                    int alone = cost + LoneN + _options.LoneNBias;
                    Words(start, at + 1, kana + "ん", n, alone, with);
                    begins |= Spell(start, at + 1, end, kana + "ん", n, alone, with);
                }
            }
            // a last n is ん
            else if (kana.Length > 0 && _lower.AsSpan(at, end - at) is "n") (more, stop) = ("ん", end);
            else
            {
                if (end == _raw.Length) Unfinished(start, at, kana.Length, readings, cost);
                return begins || readings.First < readings.End;
            }

            readings = FollowedBy(readings, kana.Length, more);
            cost += Unusual(at, stop);
            bool first = kana.Length == 0;
            kana += more;
            bool any = Words(start, stop, kana, readings, cost, loneNs);
            if (first && !Kana.IsKana(more[0])) Add(start, stop, SpanKind.Japanese, _words.Symbol, SpelledSymbol);
            else if (first) UnknownKanaAt(start, stop, kana, cost, any);
            if (readings.First >= readings.End && kana.Length >= Math.Max(_words.Lexicon.LongestJapanese, _words.Extra?.MaxExtraReadingLength ?? 0)) return begins;
            at = stop;
        }
        return begins;
    }

    /// <summary>The keys are a kana of a word in no list. None begins with a kana that only goes on with others (ん, っ, ょ), unless nothing
    /// else can be made of it.</summary>
    private void UnknownKanaAt(int start, int stop, string kana, int cost, bool known)
    {
        int unknown = _words.Connections.IdOf(KeyPos.UnknownKana);
        if (!known || !"ぁぃぅぇぉっゃゅょゎんー".Contains(kana[0]))
        {
            var n1 = Rent();
            n1.Begin = start; n1.End = stop; n1.Kind = SpanKind.Japanese; n1.Lid = _words.Noun; n1.Rid = unknown;
            n1.Cost = UnknownJapanese + UnknownKana * kana.Length + cost; n1.Surface = kana;
            Add(n1);
        }
        // A trailing small kana (ぃ in でぃ, ゃ in きゃ) forms one mora with the preceding kana rather than two independent morae
        int unitCost = kana.Length == 1 && "ぁぃぅぇぉゃゅょゎ".Contains(kana[0]) ? UnknownKana / 2 : UnknownKana * kana.Length;
        var n2 = Rent();
        n2.Begin = start; n2.End = stop; n2.Kind = SpanKind.Japanese; n2.Lid = unknown; n2.Rid = unknown;
        n2.Cost = unitCost + cost; n2.Surface = kana; n2.Word = NoWord;
        Add(n2);
    }

    /// <summary>The last word goes on after the last key (testsur|u).</summary>
    /// <param name="at">Where the letters begin that are no kana yet.</param>
    private void Unfinished(int start, int at, int length, (int First, int End) readings, int cost)
    {
        var dict = _words.Dictionary;
        if (at < _raw.Length)
            foreach (char next in _words.Romaji.Table.Beginnings(_lower.AsSpan(at))) Longer(dict.Readings.GoingOnWith(readings, length, next), length);
        // more than one kana tells what the word is
        else if (length > 1) Longer(readings, length + 1);

        void Longer((int First, int End) range, int shortest)
        {
            int best = -1, bestCost = int.MaxValue;
            var it = dict.Readings.EnumerateLengths(range);
            while (it.MoveNext(out int i, out int len))
            {
                if (len < shortest) continue;
                var (e, end) = dict.EntryRange(i);
                if (e == end) throw new InvalidDataException("missing dictionary entry");
                int c = dict.Cost(e);
                if (c < bestCost) (best, bestCost) = (e, c);
            }
            if (best < 0) return;
            int loose = start == 0 && _isStart ? _words.Connections.AtStart(dict.Lid(best), opens: false) : 0;
            var node = Rent();
            node.Begin = start; node.End = _raw.Length; node.Kind = SpanKind.Japanese;
            node.Lid = dict.Lid(best); node.Rid = _words.Connections.IdOf(KeyPos.Unfinished);
            node.Cost = dict.Cost(best) + cost + UnfinishedReading + loose; node.Word = NoWord;
            Add(node);
        }
    }

    /// <summary>The n at <paramref name="at"/> can be ん, and the next key begin another kana, though the table reads them together:
    /// many type 専用 as senyou and 日本の as nihonno.</summary>
    /// <param name="kana">What the keys before it spell.</param>
    private bool CanBeLoneN(int at, int end, RomajiUnit unit, string kana) => (unit.Text, unit.RawEnd - at) switch
    {
        ("にゃ" or "にゅ" or "にょ", 3) => kana.Length > 0 && kana[^1] != 'ん', // こんにゃく
        ("ん", 2) => _lower[at] == 'n' && UnitAt(at + 1, end) is { IsKana: true, Text: [>= 'な' and <= 'の', ..] },
        _ => false,
    };

    private (int First, int End) FollowedBy((int First, int End) readings, int length, string more)
    {
        foreach (char c in more)
            if (readings.First < readings.End) readings = _words.Dictionary.Readings.GoingOnWith(readings, length++, c);
        return readings;
    }

    private bool Words(int start, int stop, string kana, (int First, int End) readings, int cost, IReadOnlyList<int> loneNs)
    {
        int count = _begin[start].Count;
        var dict = _words.Dictionary;
        // the first of two same consonants is っ, and the word goes on with the second
        int half = _lower[stop - 1] is var c && kana[^1] == 'っ' && stop < _raw.Length && _lower[stop] == c && c != 'u' ? _words.Connections.BeforeSameConsonant : 0;
        // 本 is ぽん after 1, 6 and 8, never after 2, 5, 7 and 9; no 1-kana p-row counter (ぴ = 日) follows a digit
        bool isNoCounter = kana[0] is 'ぱ' or 'ぴ' or 'ぷ' or 'ぺ' or 'ぽ' && PrevChar(start) is var pc && (pc is '2' or '5' or '7' or '9' || kana.Length == 1 && char.IsAsciiDigit(pc));
        if (readings.First < readings.End && dict.Readings.Length(readings.First) == kana.Length)
        {
            var (first, last) = dict.EntryRange(readings.First);
            for (int e = first; e < last && dict.Cost(e) <= dict.Cost(first) + Dearer; e++)
            {
                var flags = dict.Flags(e);
                if ((flags & (WordFlags.Symbol | WordFlags.Misspelled)) != 0 || isNoCounter && dict.Pos.IsCounter(dict.Lid(e))) continue;
                // Triple identical consonant at start (ttt from tttta⌫) is not a Japanese word; double (cchau) is
                bool tripleConsonantAtStart = start == 0 && _isStart && kana == "っ" && stop - start == 1 && stop + 1 < _raw.Length && _lower[start] == _lower[stop] && _lower[stop] == _lower[stop + 1];
                int loose = start == 0 && _isStart && (kana[0] == 'ー' || tripleConsonantAtStart) ? LongVowelAtStart
                    : start == 0 && _isStart && stop < _raw.Length ? _words.Connections.AtStart(dict.Lid(e), opens: cost == 0 && kana.Length >= 2 && dict.Cost(e) < 4000)
                    : stop == _raw.Length && start > 0 && dict.Pos.Kind(dict.Rid(e)) == PosKind.Prefix ? KeyConnections.LooseAffix : 0;
                if (stop == _raw.Length)
                {
                    if (kana.Length == 1 && dict.Pos.Fields(dict.Rid(e)) is ["動詞", "自立", _, _, "一段", "連用形" or "未然形", ..]) loose += UnfinishedShortStem;
                    else if (dict.Pos.IsStem(dict.Rid(e))) loose += UnfinishedWord;
                }
                var node = Rent();
                node.Begin = start; node.End = stop; node.Kind = SpanKind.Japanese;
                node.Lid = dict.Lid(e); node.Rid = dict.Rid(e) + half;
                node.Cost = dict.Cost(e) + cost + loose; node.Dictionary = dict; node.Entry = e;
                node.Reading = kana; node.OtherReading = (flags & WordFlags.OtherReading) != 0 ? kana : null; node.LoneNs = loneNs;
                if (kana[0] == 'ー') (node.Lid, node.Word) = (_words.Connections.IdOf(KeyPos.LongVowel), NoWord);
                Add(node);
            }
        }
        if (_words.Extra is { } extra && kana.Length <= extra.MaxExtraReadingLength)
            foreach (var w in extra.ExtraWords(kana))
            {
                var node = Rent();
                node.Begin = start; node.End = stop; node.Kind = SpanKind.Japanese;
                node.Lid = w.Lid; node.Rid = w.Rid + half; node.Cost = w.Cost + cost;
                node.Surface = w.Surface; node.Source = WordSource.UserDictionary; node.LoneNs = loneNs;
                Add(node);
            }
        if (_words.Lexicon.IsJapanese(kana))
        {
            var node = Rent();
            node.Begin = start; node.End = stop; node.Kind = SpanKind.Japanese;
            node.Lid = _words.Noun; node.Rid = _words.Noun; node.Cost = ChosenJapanese + cost;
            node.Surface = kana; node.LoneNs = loneNs;
            Add(node);
        }
        return _begin[start].Count > count;
    }

    /// <summary>What it costs that these keys are Japanese though few type it so.</summary>
    private int Unusual(int start, int end)
    {
        int cost = 0;
        for (int i = start; i < end; i++)
        {
            if (char.IsAsciiLetterUpper(_raw[i])) cost += StrayCapital;
            cost += _lower[i] switch
            {
                // not ch, nor the first c of cch
                'c' when i + 1 < _raw.Length => _lower[i + 1] switch { 'a' or 'i' or 'u' or 'e' or 'o' => _cForK, 'y' => CForT, _ => 0 },
                // ディ・ティ are typed dexi/texi; deli/teli is only exempted after a doubled consonant (bureddeli) so English "deli" stays English
                'x' when i >= 2 && i + 1 < _raw.Length && _lower[i - 2] is 't' or 'd' && _lower[i - 1] == 'e' && _lower[i + 1] == 'i' => 0,
                'x' when i + 1 < _raw.Length && _lower[i + 1] == 'n' => 0,
                'l' when i >= 3 && i + 1 < _raw.Length && _lower[i - 3] == _lower[i - 2] && _lower[i - 2] is 't' or 'd' && _lower[i - 1] == 'e' && _lower[i + 1] == 'i' => 0,
                'x' or 'l' => SmallKana,
                'v' => V,
                '\'' when i + 1 < _raw.Length && _lower[i + 1] is not ('a' or 'i' or 'u' or 'e' or 'o' or 'y' or 'n') => NeedlessApostrophe,
                _ => 0,
            };
        }
        return cost;
    }
}
