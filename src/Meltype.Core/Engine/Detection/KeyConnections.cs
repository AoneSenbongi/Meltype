// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using Meltype.Engine.Conversion;
using Meltype.Engine.Lexicon;

namespace Meltype.Engine.Detection;

/// <summary>Parts of speech that only typed keys have.</summary>
internal enum KeyPos
{
    /// <summary>An English word in Japanese text.</summary>
    English,
    /// <summary>A bound English prefix (proto, kilo, mega, omni) that only joins another English word or hyphen.</summary>
    EnglishPrefix,
    /// <summary>A word of English text.</summary>
    EnglishText,
    /// <summary>The left side of an English word after a hyphen (the take of re-take): the first word tells as much about it as English
    /// text does.</summary>
    Hyphened,
    /// <summary>- between two English words, or a number and one (lo-fi, 1.4.1-beta).</summary>
    EnglishHyphen,
    /// <summary>The left side of a number with a letter after it (4o, iPhone16e), and of one that nothing follows: after Japanese that
    /// is the beginning of more (この4お of この4億).</summary>
    Model,
    LastModel,
    /// <summary>The left side of a file name after Japanese (konofairuha|main.py).</summary>
    FileName,
    SpaceAfterEnglish,
    SpaceInEnglishText,
    SpaceAfterJapanese,
    /// <summary>ー as a word (すごーい): it goes on with a kana, never with an English word (pre-made).</summary>
    LongVowel,
    /// <summary>The English that is in the text already after the keys, and the space before it.</summary>
    EnglishAfter,
    /// <summary>A kana of a Japanese word that is in no list, which goes on with more of them. Everything else comes after it like after a
    /// noun.</summary>
    UnknownKana,
    /// <summary>The first letters of a kana, at the end.</summary>
    Unfinished,
}

/// <summary>What it costs to put two words next to each other when one of them is not a word of the dictionary.</summary>
internal sealed class KeyConnections
{
    private const int Never = 1_000_000;

    /// <summary>Two English words without a space between them.</summary>
    private const int Glued = 0;

    /// <summary>What - costs between two English words, or a number and one.</summary>
    private const int Hyphenated = 0;

    /// <summary>Space converts Japanese, so few type one after it. After an English word in Japanese, some do.</summary>
    private const int SpaceAfterJapanese = 4600, JapaneseAfterSpace = 0;

    /// <summary>A file name begins right after Japanese, and after a noun: most of those are one name (nicovideo.jp is not 二個 and video.jp).</summary>
    private const int NameInside = 1500, NameAfterNoun = 4500;

    /// <summary>English text begins, and Japanese follows it.</summary>
    private const int EnterText = 3300, LeaveText = 3900;

    /// <summary>A second English word after a space: most of those are English text.</summary>
    private const int AnotherEnglish = 900;

    /// <summary>A particle or the suffix of a noun that begins a sentence, of which more follows, ー at the beginning (-verbose), or a
    /// prefix at the end (4お), and the ending of a verb at the beginning.</summary>
    public const int LooseAffix = 4000, LooseEnding = 1100;

    /// <summary>How much less a word costs that people begin a sentence with (まあ, あと, それ, あの, 今) than Mozc's data say, which are of
    /// written text: they begin 400 to 1900 too dear, counted in 80000 sentences of Tatoeba by part of speech. Nouns and verbs do not.</summary>
    private const int Opening = 1400;

    private readonly SystemDictionary _dict;
    private readonly EnglishConnections _english;
    private readonly int _noun, _longVowel, _glued;

    public KeyConnections(SystemDictionary dict, EnglishConnections english)
    {
        (_dict, _english) = (dict, english);
        _noun = dict.Pos.FindFirst("名詞,一般");
        (_longVowel, _glued) = (dict.Pos.FindFirst("記号,句点,*,*,*,*,ー"), dict.Connection(_noun, _noun) + Glued);
    }

    /// <summary>The number of a part of speech: they come after those of the dictionary.</summary>
    public int IdOf(KeyPos pos) => _dict.Pos.Count + (int)pos;

    /// <summary>What is added to the right side of a word of the dictionary that ends in っ because the next consonant was typed
    /// twice (the first t of itta): no English word begins there.</summary>
    public int BeforeSameConsonant => IdOf(KeyPos.Unfinished) + 1;

    /// <param name="right">The right side of the first word.</param>
    /// <param name="left">The left side of the second word.</param>
    public int Cost(int right, int left)
    {
        int count = _dict.Pos.Count, unknown = IdOf(KeyPos.UnknownKana);
        if (right == unknown) return left == unknown ? 0 : left < count ? _dict.Connection(_noun, left) : Cost(_noun, left);
        if (right >= BeforeSameConsonant)
            return left < count ? _dict.Connection(right - BeforeSameConsonant, left) : left == IdOf(KeyPos.Unfinished) ? 0 : Never;
        if (right >= count && left >= count) return Between((KeyPos)(right - count), (KeyPos)(left - count));
        if (left >= count)
            return (KeyPos)(left - count) switch
            {
                KeyPos.LastModel when _dict.Pos.Kind(right) is not (PosKind.BosEos or PosKind.Symbol or PosKind.Number) => Never,
                KeyPos.English or KeyPos.EnglishPrefix or KeyPos.Model or KeyPos.LastModel => _english.Before(right),
                KeyPos.EnglishText => _english.Before(right) + EnterText,
                KeyPos.FileName => _english.Before(right) + (_dict.Pos.Kind(right) is PosKind.Noun or PosKind.ProperNoun or PosKind.Number ? NameAfterNoun : NameInside),
                KeyPos.SpaceAfterJapanese => SpaceAfterJapanese,
                KeyPos.LongVowel => _dict.Connection(right, _longVowel),
                KeyPos.EnglishHyphen when _dict.Pos.Kind(right) == PosKind.Number => Hyphenated,
                KeyPos.Unfinished => 0,
                KeyPos.EnglishAfter => _dict.Connection(right, 0) + Japanese(right, SpaceAfterJapanese),
                _ => Never,
            };
        return (KeyPos)(right - count) switch
        {
            KeyPos.English => _english.After(left),
            KeyPos.EnglishText => _english.After(left) + Japanese(left, LeaveText),
            // GitHub の, or the next sentence
            KeyPos.SpaceAfterEnglish => Math.Min(Begins(left), _english.After(left)) + Japanese(left, JapaneseAfterSpace),
            KeyPos.SpaceInEnglishText => Math.Min(Begins(left), _english.After(left)) + Japanese(left, LeaveText),
            KeyPos.SpaceAfterJapanese => Begins(left),
            KeyPos.Unfinished when left == 0 => 0,
            _ => Never,
        };
    }

    private int Between(KeyPos from, KeyPos to) => (from, to) switch
    {
        // like a number after an English word
        (KeyPos.English or KeyPos.EnglishText or KeyPos.EnglishHyphen or KeyPos.SpaceAfterEnglish or KeyPos.SpaceInEnglishText, KeyPos.Model or KeyPos.LastModel) => 0,
        (KeyPos.SpaceAfterJapanese, KeyPos.Model or KeyPos.LastModel) => _english.Before(0),
        (KeyPos.English or KeyPos.SpaceAfterEnglish, KeyPos.SpaceAfterEnglish) => 0,
        (KeyPos.SpaceAfterEnglish, KeyPos.English) => AnotherEnglish,
        (KeyPos.SpaceAfterEnglish, KeyPos.EnglishText) => EnterText,
        (KeyPos.EnglishText or KeyPos.SpaceInEnglishText, KeyPos.SpaceInEnglishText) or (KeyPos.SpaceInEnglishText, KeyPos.EnglishText) => 0,
        (KeyPos.SpaceAfterJapanese, KeyPos.SpaceAfterJapanese) => SpaceAfterJapanese,
        (KeyPos.SpaceAfterJapanese, KeyPos.English) => _english.Before(0),
        (KeyPos.SpaceAfterJapanese, KeyPos.EnglishText) => _english.Before(0) + EnterText,
        (KeyPos.English or KeyPos.EnglishText, KeyPos.EnglishHyphen) => Hyphenated,
        (KeyPos.EnglishPrefix, KeyPos.English or KeyPos.EnglishHyphen) => 0,
        (KeyPos.EnglishHyphen, KeyPos.Hyphened or KeyPos.EnglishText) => 0,
        (KeyPos.English, KeyPos.English) => _glued,
        // the words of a text have spaces between them, and what is no kana yet begins Japanese
        (KeyPos.EnglishText, KeyPos.English) => _glued + LeaveText,
        (KeyPos.EnglishText or KeyPos.SpaceInEnglishText, KeyPos.Unfinished) => LeaveText,
        (_, KeyPos.EnglishAfter) => 0,
        (not (KeyPos.Unfinished or KeyPos.EnglishHyphen), KeyPos.Unfinished) => 0,
        _ => Never,
    };

    /// <summary>A sentence begins with the word.</summary>
    private int Begins(int left) => _dict.Connection(0, left) + AtStart(left, opens: true);

    /// <summary>What it costs more to begin a sentence with a word that follows others, and less with one that begins them.</summary>
    /// <param name="opens">It is a whole word, typed as most do (core is not これ), that others follow.</param>
    public int AtStart(int pos, bool opens)
    {
        var table = _dict.Pos;
        if (table.Kind(pos) == PosKind.AuxVerb || table.Kind(pos) == PosKind.Suffix && table.Fields(pos)[0] != "名詞") return LooseEnding;
        if (table.NeedsWordBefore(pos)) return LooseAffix;
        return opens && table.Fields(pos) is ["感動詞" or "フィラー" or "副詞" or "連体詞", ..] or ["名詞", "代名詞" or "副詞可能", ..] or ["名詞", "一般", "あと", ..] ? -Opening : 0;
    }

    /// <summary><paramref name="cost"/> if this is Japanese: numbers and signs are in English text too.</summary>
    private int Japanese(int left, int cost) => _dict.Pos.Kind(left) is PosKind.BosEos or PosKind.Symbol or PosKind.Number ? 0 : cost;
}
