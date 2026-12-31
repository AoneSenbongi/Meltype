// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Collections.Frozen;
using Meltype.Engine.Lexicon;
using Meltype.Engine.Romaji;

namespace Meltype.Engine.Detection;

/// <summary>What an English word costs in Japanese, and at most in English text, in the units of the dictionary (500 for a factor
/// of e); null for one that is not known there.</summary>
internal readonly record struct EnglishWord(int? Cost, int? InText)
{
    public EnglishWord Plus(int cost) => new(Cost + cost, InText + cost);

    public EnglishWord OrCheaper(EnglishWord other) => new(Min(Cost, other.Cost), Min(InText, other.InText));

    private static int? Min(int? a, int? b) => a is null || b < a ? b : a;
}

/// <summary>The English words that the detection knows: those of the dictionary file and of the user's own lists.</summary>
public sealed class LanguageLexicon
{
    private const int CommonCost = 5000, AmbiguousCost = 6000, RareCost = 6700, InText = 7600, RareInText = 9700;

    /// <summary>What a word costs more in Latin letters than the dictionary says, for a word that the dictionary writes like that
    /// (it was made for kana) and for one it has in katakana.</summary>
    private const int LatinCost = 1600, LoanCost = 2500;

    /// <summary>More for a form of a word (buttons), and for a word that the dictionary writes with capitals: they are only sometimes
    /// left out (usb for USB, but seldom gw for GW).</summary>
    private const int FormCost = 1900, SmallLettersCost = 1000;

    private readonly SystemDictionary _dictionary;
    /// <summary>The user's English words in small letters, and how they are written, or "" when that is in small letters.</summary>
    private readonly FrozenDictionary<string, string> _own;
    /// <summary>The readings of the user's Japanese words.</summary>
    private readonly FrozenSet<string> _japanese;

    private LanguageLexicon(SystemDictionary dictionary, Dictionary<string, string> own, IReadOnlyCollection<string> japanese)
    {
        (_dictionary, _own, _japanese) = (dictionary, own.ToFrozenDictionary(StringComparer.Ordinal), japanese.ToFrozenSet(StringComparer.Ordinal));
        LongestJapanese = japanese.Select(kana => kana.Length).DefaultIfEmpty().Max();
    }

    /// <param name="userDir">The folder with the user's lists: english.txt, propernouns.txt, japanese.txt.</param>
    public static LanguageLexicon Load(SystemDictionary dictionary, RomajiConverter romaji, string? userDir = null)
    {
        var own = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in (string[])["english.txt", "propernouns.txt"])
            foreach (var word in Words(name)) own[word.ToLowerInvariant()] = word.Any(char.IsAsciiLetterUpper) ? word : "";
        var japanese = Words("japanese.txt").ToList();
        foreach (var word in japanese) own.Remove(word.ToLowerInvariant());
        return new LanguageLexicon(dictionary, own, [.. japanese.Select(word => romaji.ToKana(word))]);

        IEnumerable<string> Words(string name) => userDir is not null && Path.Combine(userDir, name) is var path && File.Exists(path) ? File.ReadLines(path).SelectMany(DictionaryBuilder.ListedWords) : [];
    }

    internal SortedWords Listed => _dictionary.English.Words;
    internal LetterCosts Letters => _dictionary.English.Letters;
    internal EnglishMarks Marks(int index) => _dictionary.English[index].Marks;

    /// <param name="index">Its place in <see cref="Listed"/>, or below 0.</param>
    internal EnglishWord Word(ReadOnlySpan<char> lower, int index, bool beforeHyphen = false) =>
        IsOwn(lower) ? new EnglishWord(CommonCost, InText) : index < 0 ? default : Word(index, beforeHyphen);

    internal EnglishWord Word(string lower) => Word(lower, Listed.Find(lower));

    /// <summary>The cheapest of the words of <paramref name="range"/> in <see cref="Listed"/>.</summary>
    internal EnglishWord Cheapest((int First, int End) range)
    {
        var cheapest = new EnglishWord();
        for (int i = range.First; i < range.End; i++) cheapest = cheapest.OrCheaper(Word(i, false));
        return cheapest;
    }

    private EnglishWord Word(int index, bool beforeHyphen)
    {
        ref readonly var word = ref _dictionary.English[index];
        int cost = word.List switch
        {
            _ when beforeHyphen && (word.Marks & EnglishMarks.Prefix) != 0 => CommonCost,
            EnglishList.Common => CommonCost,
            EnglishList.Ambiguous => AmbiguousCost,
            EnglishList.Rare => RareCost,
            _ => int.MaxValue,
        };
        if (word.LatinCost != RawEnglish.NoCost) cost = Math.Min(cost, word.LatinCost + LatinCost + ((word.Marks & EnglishMarks.Capitals) != 0 ? SmallLettersCost : 0));
        if (word.KatakanaCost != RawEnglish.NoCost) cost = Math.Min(cost, word.KatakanaCost + LoanCost);
        cost = Math.Min(cost, word.SeenCost);
        // of some words only how to write them is known
        bool known = cost < RawEnglish.NoCost;
        return new EnglishWord(known ? cost + ((word.Marks & EnglishMarks.Form) != 0 ? FormCost : 0) : null,
            word.TextCost != RawEnglish.NoCost ? word.TextCost : known ? word.List == EnglishList.Rare ? RareInText : InText : null);
    }

    /// <summary>A word of the user's own lists of English.</summary>
    internal bool IsOwn(ReadOnlySpan<char> lower) => _own.Count > 0 && _own.GetAlternateLookup<ReadOnlySpan<char>>().ContainsKey(lower);

    /// <summary>A word of a list of English, not only a name that the dictionary writes in Latin letters (KONO).</summary>
    internal bool IsEnglish(ReadOnlySpan<char> lower) => IsOwn(lower) || Listed.Find(lower) is >= 0 and var index && _dictionary.English[index].List != EnglishList.None;

    /// <summary>How a word is written (GitHub), or null when nothing is known or it is in small letters.</summary>
    public string? ProperCase(string lower) =>
        _own.GetValueOrDefault(lower) is { Length: > 0 } own ? own : Listed.Find(lower) is >= 0 and var index ? _dictionary.WrittenEnglish(index) : null;

    /// <summary>Allocation-free overload when the word's index in <see cref="Listed"/> is already known.</summary>
    internal string? ProperCase(int index, ReadOnlySpan<char> lower)
    {
        if (_own.Count > 0 && _own.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(lower, out var own) && own.Length > 0) return own;
        return index >= 0 ? _dictionary.WrittenEnglish(index) : null;
    }

    /// <summary>How a name typed in small letters is written (GitHub, NEC), or null for other words.</summary>
    public string? Name(string lower)
    {
        if (_own.TryGetValue(lower, out var own)) return own.Length > 0 ? own : null;
        return Listed.Find(lower) is >= 0 and var index && (Marks(index) & EnglishMarks.Name) != 0 ? _dictionary.WrittenEnglish(index) : null;
    }

    /// <summary>How long the longest of the user's Japanese words is.</summary>
    internal int LongestJapanese { get; }

    /// <summary>The user's list says that these keys, read as <paramref name="kana"/>, are a Japanese word.</summary>
    internal bool IsJapanese(ReadOnlySpan<char> kana) => _japanese.Count > 0 && _japanese.GetAlternateLookup<ReadOnlySpan<char>>().Contains(kana);
}
