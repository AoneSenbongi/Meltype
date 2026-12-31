// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Runtime.InteropServices;

namespace Meltype.Engine.Lexicon;

/// <summary>Where each of many short pieces starts, in two bytes each: counted from the start of its block, whose own place is
/// kept once.</summary>
internal readonly unsafe struct PackedStarts
{
    private const int BlockBits = 8;

    private readonly int* _blocks;
    private readonly ushort* _within;
    private readonly int _end;

    /// <param name="bytes">What <see cref="Pack"/> gave, which must stay where it is.</param>
    /// <param name="count">How many pieces there are.</param>
    /// <param name="end">Where the last piece ends.</param>
    public PackedStarts(ReadOnlySpan<byte> bytes, int count, int end)
    {
        int blocks = (count >> BlockBits) + 1;
        if (count < 0 || end < 0 || bytes.Length != blocks * sizeof(int) + (count + 1L) * sizeof(ushort)) throw new InvalidDataException("corrupt index");
        fixed (byte* b = bytes)
        {
            _blocks = (int*)b;
            _within = (ushort*)(b + blocks * sizeof(int));
        }
        Count = count;
        _end = end;
        if (this[0] != 0 || this[count] != end) throw new InvalidDataException("corrupt index");
    }

    /// <summary>How many pieces there are.</summary>
    public int Count { get; }

    /// <summary>The start of a piece, or for <see cref="Count"/> the end of the last.</summary>
    public int this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)index, (uint)Count, nameof(index));
            long value = (long)_blocks[index >> BlockBits] + _within[index];
            if ((ulong)value > (ulong)_end) throw new InvalidDataException("corrupt index");
            return (int)value;
        }
    }

    /// <summary>The piece that <paramref name="place"/> is in.</summary>
    public int PieceAt(int place)
    {
        int low = 0, high = Count;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (this[middle + 1] <= place) low = middle + 1;
            else high = middle;
        }
        if (low >= Count || this[low] > place || place >= this[low + 1]) throw new InvalidDataException("corrupt index");
        return low;
    }

    /// <param name="starts">The starts in ascending order, and after them the end of the last piece.</param>
    public static byte[] Pack(ReadOnlySpan<int> starts)
    {
        var blocks = new int[(starts.Length + (1 << BlockBits) - 1) >> BlockBits];
        var within = new ushort[starts.Length];
        for (int i = 0; i < starts.Length; i++)
        {
            if ((i & ((1 << BlockBits) - 1)) == 0) blocks[i >> BlockBits] = starts[i];
            within[i] = checked((ushort)(starts[i] - blocks[i >> BlockBits]));
        }
        return [.. MemoryMarshal.AsBytes(blocks.AsSpan()), .. MemoryMarshal.AsBytes(within.AsSpan())];
    }
}
