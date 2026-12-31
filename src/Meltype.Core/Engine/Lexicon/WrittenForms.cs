// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Runtime.InteropServices;

namespace Meltype.Engine.Lexicon;

/// <summary>How words are written, in ordinal order, where they lie in the mapped dictionary. The most frequent characters are one byte,
/// the others two.</summary>
internal readonly unsafe struct WrittenForms
{
    private readonly FrontCoded _words;
    private readonly char* _alphabet;
    private readonly int _letters;

    /// <summary>From this byte on, it is the first of two.</summary>
    private readonly int _firstOfTwo;

    /// <param name="alphabet">The characters, the most frequent first.</param>
    public WrittenForms(ReadOnlySpan<int> blocks, ReadOnlySpan<char> alphabet, ReadOnlySpan<byte> bytes)
    {
        if (alphabet.Length > char.MaxValue + 1) throw new InvalidDataException("corrupt alphabet");
        fixed (char* a = alphabet) _alphabet = a;
        (_letters, _firstOfTwo) = (alphabet.Length, FirstOfTwo(alphabet.Length));
        _words = new FrontCoded(blocks, bytes);
    }

    public int Count => _words.Count;

    public string this[int index]
    {
        get
        {
            Span<byte> word = stackalloc byte[FrontCoded.Longest];
            Span<char> text = stackalloc char[FrontCoded.Longest];
            word = word[.._words.Read(index, word)];
            var alphabet = new ReadOnlySpan<char>(_alphabet, _letters);
            int length = 0;
            for (int i = 0; i < word.Length; i++)
            {
                int letter = word[i];
                if (letter >= _firstOfTwo)
                {
                    if (++i >= word.Length) throw new InvalidDataException("truncated written form");
                    letter = _firstOfTwo + (letter - _firstOfTwo << 8 | word[i]);
                }
                if (letter >= alphabet.Length) throw new InvalidDataException("corrupt written form");
                text[length++] = alphabet[letter];
            }
            return text[..length].ToString();
        }
    }

    /// <summary>The place of the word, or -1.</summary>
    public int Find(ReadOnlySpan<char> word)
    {
        int low = 0, high = _words.Count;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            int order = this[middle].AsSpan().SequenceCompareTo(word);
            if (order == 0) return middle;
            if (order < 0) low = middle + 1;
            else high = middle;
        }
        return -1;
    }

    /// <summary>As many characters as possible are one byte, with enough bytes left to begin the others.</summary>
    private static int FirstOfTwo(int letters)
    {
        int first = byte.MaxValue + 1;
        while (first + (byte.MaxValue + 1 - first) * (byte.MaxValue + 1) < letters) first--;
        return first;
    }

    /// <param name="words">Distinct words in ordinal order.</param>
    public static (byte[] Blocks, byte[] Alphabet, byte[] Bytes) Pack(IReadOnlyList<string> words)
    {
        char[] alphabet = [.. words.SelectMany(w => w).CountBy(c => c).OrderByDescending(c => c.Value).ThenBy(c => c.Key).Select(c => c.Key)];
        var letters = alphabet.Index().ToDictionary(c => c.Item, c => c.Index);
        int firstOfTwo = FirstOfTwo(alphabet.Length);
        var (blocks, bytes) = FrontCoded.Pack(words.Select(w => w.SelectMany(Encode).ToArray()));
        return (blocks, [.. MemoryMarshal.AsBytes(alphabet.AsSpan())], bytes);

        byte[] Encode(char c) => letters[c] is var letter && letter < firstOfTwo ? [(byte)letter] : [(byte)(firstOfTwo + (letter - firstOfTwo >> 8)), (byte)(letter - firstOfTwo)];
    }
}
