// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Runtime.InteropServices;

namespace Meltype.Engine.Lexicon;

/// <summary>Sorted words of bytes, where they lie in the mapped dictionary. A word has only what is not at the start of the word before
/// it; every 16th is whole, so that one is read without those of other blocks.</summary>
internal readonly unsafe struct FrontCoded
{
    private const int BlockBits = 4, InBlock = (1 << BlockBits) - 1;

    /// <summary>A word begins with a byte: how many bytes it shares with the one before, and how many follow. If those are this many,
    /// another byte says how many more.</summary>
    private const int Many = 15;

    /// <summary>The length of the longest word that can be written.</summary>
    public const int Longest = Many + byte.MaxValue;

    private readonly int* _blocks;
    private readonly byte* _bytes;
    private readonly int _length;

    /// <param name="blocks">Where each block starts, and after them how many words there are.</param>
    public FrontCoded(ReadOnlySpan<int> blocks, ReadOnlySpan<byte> bytes)
    {
        if (blocks.Length == 0 || blocks[^1] < 0 || (blocks[^1] + (long)InBlock) >> BlockBits != blocks.Length - 1
            || blocks[0] != 0 || blocks[^1] == 0 && !bytes.IsEmpty || blocks[..^1].ContainsAnyExceptInRange(0, bytes.Length))
            throw new InvalidDataException("corrupt words");
        fixed (int* b = blocks) _blocks = b;
        fixed (byte* b = bytes) _bytes = b;
        (Count, _length) = (blocks[^1], bytes.Length);
    }

    public int Count { get; }

    /// <summary>Writes the word to <paramref name="word"/>, which has room for <see cref="Longest"/>, and returns its length.</summary>
    public int Read(int index, Span<byte> word)
    {
        var words = From(index & ~InBlock);
        for (int i = index & ~InBlock; i <= index; i++)
        {
            words.MoveNext();
            words.Rest.CopyTo(word[words.Shared..]);
        }
        return words.Length;
    }

    public int Length(int index)
    {
        var words = From(index & ~InBlock);
        for (int i = index & ~InBlock; i <= index; i++) words.MoveNext();
        return words.Length;
    }

    public LengthEnumerator EnumerateLengths((int First, int End) range) => new(this, range);

    public ref struct LengthEnumerator
    {
        private readonly FrontCoded _owner;
        private readonly int _start, _end;
        private int _index;
        private Reader _reader;

        internal LengthEnumerator(FrontCoded owner, (int First, int End) range)
        {
            _owner = owner;
            _start = range.First;
            _end = range.End;
            _index = range.First;
            _reader = default;
            if (_index < _end)
            {
                int blockStart = _index & ~InBlock;
                _reader = _owner.From(blockStart);
                for (int i = blockStart; i < _index; i++) _reader.MoveNext();
            }
        }

        public bool MoveNext(out int index, out int length)
        {
            if (_index >= _end) { index = 0; length = 0; return false; }
            if (_index > _start && (_index & InBlock) == 0) _reader = _owner.From(_index);
            _reader.MoveNext();
            index = _index++;
            length = _reader.Length;
            return true;
        }
    }

    /// <summary>The first of the range, words that share their first <paramref name="place"/> bytes, whose byte there comes after
    /// <paramref name="value"/>.</summary>
    public int After((int First, int End) range, int place, int value)
    {
        if (range.First >= range.End) return range.First;
        // the last block whose first word is in the range and does not come after; the one with the start of the range if there is none
        int low = range.First >> BlockBits, high = (range.End - 1) >> BlockBits;
        while (low < high)
        {
            int middle = (low + high + 1) >> 1;
            var first = From(middle << BlockBits);
            first.MoveNext();
            if (first.At(place, 0) <= value) low = middle;
            else high = middle - 1;
        }
        var words = From(low << BlockBits);
        int end = low == (range.End - 1) >> BlockBits ? range.End : (low + 1) << BlockBits;
        for (int i = low << BlockBits, found = 0; i < end; i++)
        {
            words.MoveNext();
            found = words.At(place, found);
            if (i >= range.First && found > value) return i;
        }
        return end;
    }

    /// <summary>The subrange of <paramref name="range"/> whose byte at <paramref name="place"/> equals <paramref name="value"/>.
    /// Avoids a second block search when the range fits inside one block.</summary>
    public (int First, int End) EqualRange((int First, int End) range, int place, int value)
    {
        if (range.First >= range.End) return (range.First, range.First);
        int startBlock = range.First >> BlockBits, endBlock = (range.End - 1) >> BlockBits;
        if (startBlock == endBlock)
        {
            var words = From(startBlock << BlockBits);
            int first = range.End, found = 0;
            for (int i = startBlock << BlockBits; i < range.End; i++)
            {
                words.MoveNext();
                found = words.At(place, found);
                if (i < range.First) continue;
                if (first == range.End)
                {
                    if (found == value) first = i;
                    else if (found > value) return (i, i);
                }
                else if (found > value) return (first, i);
            }
            return first == range.End ? (range.End, range.End) : (first, range.End);
        }
        int firstIdx = After(range, place, value - 1);
        return (firstIdx, After((firstIdx, range.End), place, value));
    }

    private Reader From(int first)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)first, (uint)Count, nameof(first));
        int block = first >> BlockBits;
        int start = _blocks[block], end = block == (Count - 1) >> BlockBits ? _length : _blocks[block + 1];
        if (end < start) throw new InvalidDataException("corrupt word block");
        return new Reader(new ReadOnlySpan<byte>(_bytes, _length)[start..end], Math.Min(Count - first, InBlock + 1));
    }

    /// <summary>Reads the words of a block one after another.</summary>
    private ref struct Reader(ReadOnlySpan<byte> bytes, int count)
    {
        private ReadOnlySpan<byte> _bytes = bytes;
        private int _remaining = count;

        public int Shared { get; private set; }

        /// <summary>What the word has after the bytes that it shares.</summary>
        public ReadOnlySpan<byte> Rest { get; private set; }

        public readonly int Length => Shared + Rest.Length;

        public void MoveNext()
        {
            if (_bytes.IsEmpty) throw new InvalidDataException("truncated word");
            int head = 1, more = _bytes[0] & Many, shared = _bytes[0] >> 4;
            if (more == Many)
            {
                if (_bytes.Length < 2) throw new InvalidDataException("truncated word");
                more += _bytes[head++];
            }
            // Length starts at zero for each block, so its first word cannot share a prefix.
            if (head + more > _bytes.Length || shared > Length || shared + more > Longest)
                throw new InvalidDataException("corrupt word");
            if (--_remaining == 0 && head + more != _bytes.Length) throw new InvalidDataException("corrupt word block");
            Shared = shared;
            Rest = _bytes.Slice(head, more);
            _bytes = _bytes[(head + more)..];
        }

        /// <summary>The byte at a place, or -1 after the end of the word.</summary>
        /// <param name="before">That of the word before.</param>
        public readonly int At(int place, int before) => place < Shared ? before : place < Length ? Rest[place - Shared] : -1;
    }

    /// <param name="words">Distinct words in ascending order.</param>
    public static (byte[] Blocks, byte[] Bytes) Pack(IEnumerable<byte[]> words)
    {
        var (blocks, bytes, count) = (new List<int>(), new List<byte>(), 0);
        byte[] before = [];
        foreach (var word in words)
        {
            int shared = 0;
            if ((count++ & InBlock) == 0) blocks.Add(bytes.Count);
            else shared = Math.Min(Many, before.AsSpan().CommonPrefixLength(word));
            int more = word.Length - shared;
            if (word.Length > Longest) throw new InvalidDataException($"a word of {word.Length} bytes is too long for the dictionary");
            bytes.Add((byte)(shared << 4 | Math.Min(more, Many)));
            if (more >= Many) bytes.Add((byte)(more - Many));
            bytes.AddRange(word.AsSpan(shared));
            before = word;
        }
        blocks.Add(count);
        return ([.. MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(blocks))], [.. bytes]);
    }
}
