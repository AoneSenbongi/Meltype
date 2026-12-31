// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Runtime.InteropServices;

namespace Meltype.Engine.Lexicon;

/// <summary>Where an English word comes from.</summary>
internal enum EnglishList : byte
{
    None,
    /// <summary>People type it in Japanese text (github, commit).</summary>
    Common,
    /// <summary>It is also a Japanese word or reads like one (sushi, make).</summary>
    Ambiguous,
    /// <summary>The rest of an English dictionary.</summary>
    Rare,
}

[Flags]
internal enum EnglishMarks : byte
{
    None = 0,
    /// <summary>The dictionary writes it with capitals only (GW).</summary>
    Capitals = 1,
    /// <summary>It is written right after a number (mm).</summary>
    Unit = 2,
    /// <summary>A name with digits or symbols in it (n8n, C#).</summary>
    Symbols = 4,
    /// <summary>A form of another word, which has the costs and the meaning (buttons).</summary>
    Form = 8,
    /// <summary>It goes before another word with a hyphen (re-make).</summary>
    Prefix = 16,
    /// <summary>A name (GitHub, NEC): few press Shift for one, so it is written like this when it is typed in small letters. Not one that
    /// is an ordinary word too (Apple, Zoom), unless it has capitals inside (TypeScript).</summary>
    Name = 32,
    /// <summary>Often written in Latin letters before a form of する.</summary>
    BeforeSuru = 64,
}

/// <summary>What the dictionary file says about an English word.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal record struct RawEnglish // compared by value, to keep each row once
{
    public const short NoCost = short.MaxValue;

    /// <summary>What the words that Japanese has too (sushi) cost in English text.</summary>
    public const short JapaneseInText = 6200;

    /// <summary>What the weights of words in a row know it by when that is its katakana word (note = ノート), or 0.</summary>
    public uint Word;
    /// <summary>Where its <see cref="EnglishWords.Meanings"/> start, and how many there are.</summary>
    public int FirstMeaning;
    public byte MeaningCount;
    /// <summary>How it is written (GitHub), or -1 for small letters.</summary>
    public int Written;
    /// <summary>The most usual of its Japanese words (犬 for dog), or -1.</summary>
    public int Japanese;
    /// <summary>The lowest cost of the dictionary's own word in Latin letters, and of the katakana word.</summary>
    public short LatinCost, KatakanaCost;
    /// <summary>For the words often seen in Japanese text (api) and the most frequent words of English text (the, to), what they cost
    /// there.</summary>
    public short SeenCost, TextCost;
    public EnglishList List;
    public EnglishMarks Marks;
}

/// <summary>The English words of the dictionary in the order of their letters, all in small letters.</summary>
internal readonly unsafe struct EnglishWords
{
    private readonly int* _rowOf;
    private readonly RawEnglish* _rows;
    private readonly int _rowCount;
    private readonly uint* _meanings;
    private readonly int _meaningCount;
    private readonly short* _letters;

    /// <param name="rowOf">The row of each word.</param>
    public EnglishWords(SortedWords words, ReadOnlySpan<int> rowOf, ReadOnlySpan<RawEnglish> rows, ReadOnlySpan<uint> meanings, ReadOnlySpan<short> letters)
    {
        if (rowOf.Length != words.Count || letters.Length != LetterCosts.Size) throw new InvalidDataException("corrupt English words");
        (Words, _rowCount, _meaningCount) = (words, rows.Length, meanings.Length);
        fixed (int* r = rowOf) _rowOf = r;
        fixed (RawEnglish* r = rows) _rows = r;
        fixed (uint* m = meanings) _meanings = m;
        fixed (short* l = letters) _letters = l;
    }

    public SortedWords Words { get; }

    public ref readonly RawEnglish this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Words.Count, nameof(index));
            int row = _rowOf[index];
            if ((uint)row >= (uint)_rowCount) throw new InvalidDataException("corrupt English row");
            return ref _rows[row];
        }
    }

    /// <summary>What the weights know a word (in small letters) by: in a row with others, and among the content words.</summary>
    public (uint Word, uint Content) Ids(ReadOnlySpan<char> word) => Ids(Words.Find(word), word);

    /// <param name="index">Its place here, or below 0.</param>
    public (uint Word, uint Content) Ids(int index, ReadOnlySpan<char> word) =>
        (index >= 0 && this[index].Word is not 0 and var katakana ? katakana : WordWeights.Id(word, 'n'), index < 0 ? WordWeights.Id(word) : IsEnglish | (uint)index);

    /// <summary>Set in the number of a content word that is English.</summary>
    public const uint IsEnglish = 1u << 31;

    /// <summary>The Japanese words that a content word can be, by their numbers in the weights: those of an English word (dog is 犬 and
    /// ドッグ; none when the weights know nothing about them), or the word itself.</summary>
    public ReadOnlySpan<uint> Meanings(in uint content)
    {
        if ((content & IsEnglish) == 0) return new ReadOnlySpan<uint>(in content);
        ref readonly var row = ref this[(int)(content & ~IsEnglish)];
        if (row.FirstMeaning < 0 || row.FirstMeaning > _meaningCount - row.MeaningCount)
            throw new InvalidDataException("corrupt English meanings");
        return new ReadOnlySpan<uint>(_meanings, _meaningCount).Slice(row.FirstMeaning, row.MeaningCount);
    }

    public LetterCosts Letters => new(new ReadOnlySpan<short>(_letters, LetterCosts.Size));
}

/// <summary>How much letters look like an English word that is in no list: what each costs after the two before it, in the units of
/// the dictionary, counted over the words that are (kaggle looks like one, jstohtml does not).</summary>
internal readonly ref struct LetterCosts(ReadOnlySpan<short> costs)
{
    /// <summary>a-z, and 0 for the start and the end of the word.</summary>
    private const int Letters = 27;

    public const int Size = Letters * Letters * Letters;

    private readonly ReadOnlySpan<short> _costs = costs;

    /// <summary>The state before the first letter of a word.</summary>
    public const int Start = 0;

    /// <summary>The cost of a small letter; <paramref name="state"/> is for the one after it.</summary>
    public int Next(ref int state, char letter)
    {
        int cost = _costs[state * Letters + (letter - 'a' + 1)];
        state = state % Letters * Letters + (letter - 'a' + 1);
        return cost;
    }

    /// <summary>What it costs that the word ends here.</summary>
    public int End(int state) => _costs[state * Letters];

    public static short[] Count(IEnumerable<string> words)
    {
        var three = new int[Size];
        foreach (var word in words)
        {
            int before = 0;
            foreach (char c in word)
                if (char.IsAsciiLetterLower(c)) Add(c - 'a' + 1);
            Add(0);

            void Add(int letter)
            {
                three[before * Letters + letter]++;
                before = before % Letters * Letters + letter;
            }
        }
        // the letters after one letter smooth those after two
        var two = new int[Letters * Letters];
        for (int k = 0; k < Size; k++) two[k % (Letters * Letters)] += three[k];
        var costs = new short[Size];
        for (int before = 0; before < Letters * Letters; before++)
        {
            int last = before % Letters;
            double afterTwo = 0, afterOne = 0;
            for (int c = 0; c < Letters; c++) (afterTwo, afterOne) = (afterTwo + three[before * Letters + c], afterOne + two[last * Letters + c]);
            for (int c = 0; c < Letters; c++)
            {
                double one = (two[last * Letters + c] + 1.0) / (afterOne + Letters);
                costs[before * Letters + c] = (short)(-500 * Math.Log((three[before * Letters + c] + Letters * one) / (afterTwo + Letters)));
            }
        }
        return costs;
    }
}
