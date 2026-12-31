// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using Meltype.Engine.Text;

namespace Meltype.Engine.Conversion;

/// <summary>What a reading follows: the last word, and the content words, the nearest last.</summary>
internal sealed record TextBefore(KanaKanjiConverter.Node Last, IReadOnlyList<uint> Content)
{
    /// <summary>The start of a sentence.</summary>
    public static TextBefore Nothing { get; } = new(new KanaKanjiConverter.Node(), []);

    public bool IsNothing => Last.Rid == 0;
}

public sealed partial class KanaKanjiConverter
{
    /// <summary>In characters: more than the words that count (the last one, and as many content words as there are in s_near).</summary>
    private const int Reach = 24;

    /// <summary>The right side of an English word: it comes after those of the dictionary.</summary>
    private int AfterEnglish => _dict.Pos.Count;

    private sealed record TextRead(string Text, TextBefore Before);

    /// <summary>The text that was read last: every key asks for the same one or two.</summary>
    private TextRead? _read;

    /// <summary>What a reading follows after <paramref name="text"/>, whose words nobody told us: 会議を is typed and committed, and then
    /// ひらく. They are found like those of any written text.</summary>
    internal TextBefore After(string text)
    {
        if (_read is { } read && read.Text == text) return read.Before;
        var before = Read(text);
        _read = new TextRead(text, before);
        return before;
    }

    private TextBefore Read(string text)
    {
        // Space after an English word goes on with the sentence (GitHub の)
        if (text is [.., var letter, ' '] && char.IsAsciiLetter(letter)) text = text[..^1];
        int from = text.Length;
        while (from > 0 && text.Length - from < Reach && !EndsSentence(text[from - 1])) from--;
        if (from == text.Length) return TextBefore.Nothing;
        var words = BestPath(BuildWritten(text[from..])).ConvertAll(w =>
        {
            var written = text[(from + w.Begin)..(from + w.End)];
            if (!char.IsAsciiLetter(written[0])) return new Node { Surface = written, OtherReading = w.OtherReading, Lid = w.Lid, Rid = w.Rid };
            var (word, content) = _dict.English.Ids(written.ToLowerInvariant());
            return new Node { Surface = written, Rid = AfterEnglish, Word = word, Content = content, IsEnglish = true };
        });
        words.ForEach(Identify);
        return Following(words, []);
    }

    /// <summary>What comes after <paramref name="words"/>, themselves after the content words <paramref name="content"/>.</summary>
    private static TextBefore Following(IReadOnlyList<Node> words, IEnumerable<uint> content) =>
        new(words[^1], [.. content, .. words.Where(w => w.Content != 0).Select(w => w.Content)]);

    private static bool EndsSentence(char c) => char.IsWhiteSpace(c) || "。．.！？!?「『（([【".Contains(c);
}
