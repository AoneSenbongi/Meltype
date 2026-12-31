// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace Meltype.Engine.Lexicon;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct RawEntry
{
    /// <summary>In place of a written form: the word is written like its reading, or like that in katakana.</summary>
    public static readonly UInt24 AsRead = new(UInt24.MaxValue), InKatakana = new(UInt24.MaxValue - 1);

    /// <summary>Its <see cref="RawClass"/>.</summary>
    public ushort Class;
    public short Cost;
    /// <summary>Its place among the <see cref="WrittenForms"/>, or one of the two above.</summary>
    public UInt24 Surface;
}

/// <summary>A number in three bytes: there are millions of them.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal readonly record struct UInt24
{
    public const int MaxValue = (1 << 24) - 1;

    private readonly ushort _low;
    private readonly byte _high;

    public UInt24(int value)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)value, (uint)MaxValue, nameof(value));
        (_low, _high) = ((ushort)value, (byte)(value >> 16));
    }

    public int Value => _high << 16 | _low;
}

/// <summary>What many words have in common.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal readonly record struct RawClass(ushort Lid, ushort Rid, WordFlags Flags);

/// <summary>A word of the system dictionary.</summary>
public readonly record struct DictEntry(string Reading, string Surface, int Lid, int Rid, int Cost, WordFlags Flags);

/// <summary>The compiled dictionary (meltype.dic): words by reading, the connection costs between parts of speech and
/// the bunsetsu boundary rules. Built by <see cref="DictionaryBuilder"/> from the Mozc OSS data, the Mozc-UT
/// dictionaries and the Meltype word dictionaries. The file is mapped into memory (read only, shared by every session):
/// only the pages needed for startup and conversion are loaded, and the system may drop them under memory pressure.</summary>
public sealed unsafe class SystemDictionary : IDisposable
{
    internal const string Magic = "MLTDIC08";
    internal const int SectionCount = 25;

    private readonly byte* _base;
    private readonly int _length;
    private readonly MemoryMappedFile? _map;
    private readonly MemoryMappedViewAccessor? _view;
    private GCHandle _pinned;
    private int _disposed;
    private readonly int _posCount;
    private readonly int _spellingCount;
    private readonly (int Offset, int Length)[] _sections;
    private readonly ConnectionTable _connections;
    private readonly PackedStarts _entryStarts;
    private readonly WrittenForms _surfaces;
    public PosTable Pos { get; }
    public WordWeights Weights { get; }
    /// <summary>The readings of the words, in hiragana.</summary>
    internal SortedWords Readings { get; }
    internal EnglishWords English { get; }

    private SystemDictionary(byte* data, int length, MemoryMappedFile? map, MemoryMappedViewAccessor? view, GCHandle pinned)
    {
        _base = data;
        _length = length;
        _map = map;
        _view = view;
        _pinned = pinned;
        try
        {
            (_posCount, _spellingCount, _sections) = ReadHeader(Data);
            Pos = ReadPos();
            var weights = _sections[(int)Section.Weights];
            Weights = new WordWeights(_base + weights.Offset, weights.Length);
            _connections = new ConnectionTable(Bytes(Section.Connection), _posCount);
            Readings = new SortedWords(Ints(Section.ReadingBlocks), Chars(Section.ReadingAlphabet), Bytes(Section.Readings));
            _entryStarts = new PackedStarts(Bytes(Section.EntryStarts), Readings.Count, Entries.Length);
            _surfaces = new WrittenForms(Ints(Section.SurfaceBlocks), Chars(Section.SurfaceAlphabet), Bytes(Section.Surfaces));
            ValidateClasses();
            ValidateSpellings();
            English = new EnglishWords(new SortedWords(Ints(Section.EnglishBlocks), Chars(Section.EnglishAlphabet), Bytes(Section.EnglishWords)),
                Ints(Section.EnglishRows), MemoryMarshal.Cast<byte, RawEnglish>(Bytes(Section.English)), MemoryMarshal.Cast<byte, uint>(Bytes(Section.EnglishMeanings)),
                MemoryMarshal.Cast<byte, short>(Bytes(Section.EnglishLetters)));
        }
        catch
        {
            Release();
            throw;
        }
    }

    private ReadOnlySpan<byte> Data => new(_base, _length);

    private static (int PosCount, int SpellingCount, (int Offset, int Length)[] Sections) ReadHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length < 64 || Encoding.ASCII.GetString(data[..8]) != Magic)
            throw new InvalidDataException("not a Meltype dictionary (bad magic)");
        int p = 8;
        int posCount = BinaryPrimitives.ReadInt32LittleEndian(data[p..]); p += 4;
        int spellingCount = BinaryPrimitives.ReadInt32LittleEndian(data[p..]); p += 4;
        if (data.Length < p + SectionCount * 8) throw new InvalidDataException("corrupt section table");
        var sections = new (int, int)[SectionCount];
        for (int i = 0; i < SectionCount; i++)
        {
            int off = BinaryPrimitives.ReadInt32LittleEndian(data[p..]); p += 4;
            int len = BinaryPrimitives.ReadInt32LittleEndian(data[p..]); p += 4;
            // MemoryMarshal.Cast silently drops an incomplete final element.
            int size = (Section)i switch
            {
                Section.PosOffsets or Section.ReadingBlocks or Section.SurfaceBlocks or Section.Spellings
                    or Section.EnglishBlocks or Section.EnglishRows => sizeof(int),
                Section.EnglishMeanings => sizeof(uint),
                Section.PosChars or Section.ReadingAlphabet or Section.SurfaceAlphabet or Section.SpellingChars
                    or Section.EnglishAlphabet => sizeof(char),
                Section.EnglishLetters => sizeof(short),
                Section.Entries => sizeof(RawEntry),
                Section.Classes => sizeof(RawClass),
                Section.BySurface => sizeof(UInt24),
                Section.English => sizeof(RawEnglish),
                _ => 1,
            };
            if (off < 0 || len < 0 || (long)off + len > data.Length || off % 4 != 0 || len % size != 0)
                throw new InvalidDataException("corrupt section table");
            sections[i] = (off, len);
        }
        if (posCount <= 0 || spellingCount < 0) throw new InvalidDataException("corrupt header");
        return (posCount, spellingCount, sections);
    }

    private PosTable ReadPos()
    {
        var posOffsets = Ints(Section.PosOffsets);
        var posChars = Chars(Section.PosChars);
        if (posOffsets.Length != _posCount + 1L) throw new InvalidDataException("corrupt part-of-speech table");
        if (Bytes(Section.Boundary).Length < ((long)_posCount * _posCount + 7) / 8) throw new InvalidDataException("corrupt boundary table");
        var features = new List<string>(_posCount);
        for (int i = 0; i < _posCount; i++)
        {
            int a = posOffsets[i], b = posOffsets[i + 1];
            if (a < 0 || b < a || b > posChars.Length) throw new InvalidDataException("corrupt part-of-speech table");
            features.Add(posChars[a..b].ToString());
        }
        return new PosTable(features);
    }

    private void ValidateClasses()
    {
        foreach (var c in Classes)
            if (c.Lid >= _posCount || c.Rid >= _posCount) throw new InvalidDataException("corrupt word class");
    }

    private void ValidateSpellings()
    {
        var table = Ints(Section.Spellings);
        var chars = Chars(Section.SpellingChars);
        if (table.Length != (long)_spellingCount * 3) throw new InvalidDataException("corrupt spelling table");
        for (int i = 0; i < table.Length; i += 3)
        {
            int offset = table[i];
            if ((uint)offset >= (uint)chars.Length || chars[offset] > chars.Length - offset - 1 || (uint)table[i + 1] >= (uint)_surfaces.Count)
                throw new InvalidDataException("corrupt spelling");
        }
    }

    internal enum Section
    {
        PosOffsets,
        PosChars,
        Connection,
        Boundary,
        /// <summary><see cref="SortedWords"/>.</summary>
        ReadingBlocks,
        ReadingAlphabet,
        Readings,
        /// <summary><see cref="PackedStarts"/>: the first entry of each reading.</summary>
        EntryStarts,
        Entries,
        Classes,
        /// <summary><see cref="WrittenForms"/>.</summary>
        SurfaceBlocks,
        SurfaceAlphabet,
        Surfaces,
        Spellings,
        SpellingChars,
        Info,
        /// <summary>The entries sorted by how they are written (for reconversion).</summary>
        BySurface,
        /// <summary><see cref="WordWeights"/>.</summary>
        Weights,
        /// <summary><see cref="EnglishWords"/>.</summary>
        EnglishBlocks,
        EnglishAlphabet,
        EnglishWords,
        /// <summary>For each word, its row in the next section: many words have the same.</summary>
        EnglishRows,
        English,
        EnglishMeanings,
        EnglishLetters,
    }

    /// <summary>Maps the dictionary file (read only; the file may be renamed while mapped, as an update does).</summary>
    public static SystemDictionary Load(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        long length = fs.Length;
        if (length < 64 || length > int.MaxValue) throw new InvalidDataException("not a Meltype dictionary (size)");
        var map = MemoryMappedFile.CreateFromFile(fs, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);
        MemoryMappedViewAccessor? view = null;
        try
        {
            view = map.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read);
            byte* ptr = null;
            view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            return new SystemDictionary(ptr + view.PointerOffset, (int)length, map, view, default);
        }
        catch
        {
            view?.Dispose();
            map.Dispose();
            throw;
        }
    }

    /// <summary>Load in place. The caller must keep the bytes unchanged until disposal.</summary>
    public static SystemDictionary Load(byte[] data)
    {
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        return new SystemDictionary((byte*)pin.AddrOfPinnedObject(), data.Length, null, null, pin);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Release();
        GC.SuppressFinalize(this);
    }

    // a dictionary that was never disposed: the pinned array must not stay pinned (the mapping is released by its own
    // safe handle when the process ends)
    ~SystemDictionary()
    {
        if (_pinned.IsAllocated) _pinned.Free();
    }

    private void Release()
    {
        if (_view is not null)
        {
            _view.SafeMemoryMappedViewHandle.ReleasePointer();
            _view.Dispose();
        }
        _map?.Dispose();
        if (_pinned.IsAllocated) _pinned.Free();
    }

    private ReadOnlySpan<byte> Bytes(Section s)
    {
        var sec = _sections[(int)s];
        return Data.Slice(sec.Offset, sec.Length);
    }
    private ReadOnlySpan<int> Ints(Section s) => MemoryMarshal.Cast<byte, int>(Bytes(s));
    private ReadOnlySpan<char> Chars(Section s) => MemoryMarshal.Cast<byte, char>(Bytes(s));
    private ReadOnlySpan<RawClass> Classes => MemoryMarshal.Cast<byte, RawClass>(Bytes(Section.Classes));
    private ReadOnlySpan<RawEntry> Entries => MemoryMarshal.Cast<byte, RawEntry>(Bytes(Section.Entries));

    /// <summary>Cost of putting a word with right id <paramref name="rid"/> before one with left id <paramref name="lid"/>.</summary>
    public int Connection(int rid, int lid) => _connections[rid, lid];

    /// <summary>True when a bunsetsu boundary is placed between the two words (segmenter.def).</summary>
    public bool IsBoundary(int rid, int lid)
    {
        if ((uint)rid >= (uint)_posCount || (uint)lid >= (uint)_posCount)
            throw new ArgumentOutOfRangeException(nameof(rid), $"no parts of speech {rid}, {lid}");
        long bit = (long)rid * _posCount + lid;
        return (Bytes(Section.Boundary)[(int)(bit >> 3)] & (1 << (int)(bit & 7))) != 0;
    }

    public (int Start, int End) EntryRange(int readingIndex)
    {
        int start = _entryStarts[readingIndex], end = _entryStarts[readingIndex + 1];
        if (start > end) throw new InvalidDataException("corrupt entry index");
        return (start, end);
    }

    private RawClass Class(int e)
    {
        var classes = Classes;
        int index = Entries[e].Class;
        if ((uint)index >= (uint)classes.Length) throw new InvalidDataException("corrupt entry class");
        return classes[index];
    }

    public int Lid(int e) => Class(e).Lid;
    public int Rid(int e) => Class(e).Rid;
    public int Cost(int e) => Entries[e].Cost;
    public WordFlags Flags(int e) => Class(e).Flags;

    public string Surface(int e, ReadOnlySpan<char> reading)
    {
        var surface = Entries[e].Surface;
        if (surface == RawEntry.AsRead) return reading.ToString();
        if (surface == RawEntry.InKatakana) return Text.Kana.ToKatakana(reading);
        if (surface.Value >= _surfaces.Count) throw new InvalidDataException("corrupt entry surface");
        return _surfaces[surface.Value];
    }

    public DictEntry Entry(int e, int readingIndex)
    {
        var (reading, c) = (Readings[readingIndex], Class(e));
        return new DictEntry(reading, Surface(e, reading), c.Lid, c.Rid, Cost(e), c.Flags);
    }

    public IEnumerable<DictEntry> Lookup(string reading)
    {
        int ri = Readings.Find(reading);
        if (ri < 0) yield break;
        var (s, end) = EntryRange(ri);
        for (int e = s; e < end; e++) yield return Entry(e, ri);
    }

    private ReadOnlySpan<char> SpellingAt(int i)
    {
        // table: [spellingOffset, surface, flags] per row
        var table = MemoryMarshal.Cast<byte, int>(Bytes(Section.Spellings));
        var chars = Chars(Section.SpellingChars);
        int o = table[i * 3];
        return chars.Slice(o + 1, chars[o]);
    }

    /// <summary>The word as it is written (GitHub) for its place in <see cref="English"/>, or null for small letters.</summary>
    internal string? WrittenEnglish(int index) => EnglishSurface(English[index].Written);

    /// <summary>The most usual Japanese word (犬 for dog) for its place in <see cref="English"/>, or null.</summary>
    internal string? JapaneseFor(int index) => EnglishSurface(English[index].Japanese);

    private string? EnglishSurface(int index)
    {
        if (index < -1 || index >= _surfaces.Count) throw new InvalidDataException("corrupt English surface");
        return index == -1 ? null : _surfaces[index];
    }

    /// <summary>Words written with a typed spelling (ray → Ray, github → GitHub).</summary>
    public IReadOnlyList<(string Surface, WordFlags Flags)> LookupSpelling(string spelling)
    {
        var key = spelling.ToLowerInvariant();
        var list = new List<(string, WordFlags)>();
        int lo = 0, hi = _spellingCount;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (SpellingAt(mid).SequenceCompareTo(key) < 0) lo = mid + 1;
            else hi = mid;
        }
        var table = MemoryMarshal.Cast<byte, int>(Bytes(Section.Spellings));
        for (int i = lo; i < _spellingCount && SpellingAt(i).SequenceEqual(key); i++)
            list.Add((_surfaces[table[i * 3 + 1]], (WordFlags)table[i * 3 + 2]));
        return list;
    }

    // ---------------------------------------------------------------- how a written text is read (reconversion)

    /// <summary>Words whose reading is not how the word is read: an alias, a mistake, a symbol.</summary>
    internal const WordFlags NotTheReading = WordFlags.Shortened | WordFlags.Misspelled | WordFlags.Symbol;

    /// <summary>The minimum unigram cost of a written surface in the dictionary, or null if unknown.</summary>
    public int? MinSurfaceCost(string surface)
    {
        var entries = WrittenAs(surface);
        if (entries.Count == 0) return null;
        var min = int.MaxValue;
        foreach (var e in entries)
            if (e.Cost < min) min = e.Cost;
        return min;
    }

    /// <summary>The words written like this, with their readings.</summary>
    internal List<DictEntry> WrittenAs(string surface)
    {
        if (Text.Kana.IsAllHiragana(surface) || Text.Kana.IsAllKatakana(surface))
            return [.. Lookup(Text.Kana.ToHiragana(surface)).Where(e => e.Surface == surface && (e.Flags & NotTheReading) == 0)];
        int written = _surfaces.Find(surface);
        if (written < 0) return [];
        var index = MemoryMarshal.Cast<byte, UInt24>(Bytes(Section.BySurface));
        int lo = 0, hi = index.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (IndexedSurface(index[mid].Value) < written) lo = mid + 1;
            else hi = mid;
        }
        var found = new List<DictEntry>();
        for (; lo < index.Length; lo++)
        {
            int e = index[lo].Value;
            if (IndexedSurface(e) != written) break;
            found.Add(Entry(e, _entryStarts.PieceAt(e)));
        }
        return found;
    }

    private int IndexedSurface(int e)
    {
        var entries = Entries;
        if (e >= entries.Length) throw new InvalidDataException("corrupt surface index");
        int surface = entries[e].Surface.Value;
        if (surface >= _surfaces.Count) throw new InvalidDataException("corrupt entry surface");
        return surface;
    }
}
