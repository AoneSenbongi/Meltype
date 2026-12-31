// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using Meltype.Engine.Lexicon;
using Meltype.Engine.Text;

namespace Meltype.Engine.Conversion;

public sealed partial class KanaKanjiConverter
{
    /// <summary>In dictionary cost units, for a word that is read like this only when nothing else fits: a suffix that begins the text
    /// (箱 is はこ there, though ばこ is the cheaper word), or a name from the lists of names, many of which are read by machine
    /// (机の上 きのじょう).</summary>
    private const int UnlikelyCost = 5000;

    /// <summary>The most likely reading of a written text (今日は晴れ → きょうははれ), for reconversion. A kanji that no word has stays.</summary>
    public string ReadingOf(string text) => string.Concat(BestPath(BuildWritten(text)).Select(w => w.Surface));

    /// <summary>What the weights add for this reading of the word: 頭 is あたま and hardly ever かしら, but to the dictionary they are the
    /// same. How a counter is read depends on the number before it (<see cref="SpokenNumbers"/>).</summary>
    private int ForReading(DictEntry word) => _dict.Pos.IsCounter(word.Lid) ? 0
        : Weight(WordWeights.Next(WordWeights.Id(word.Surface, WordNames.Letter(_dict.Pos.Kind(word.Lid))), WordWeights.Id(word.Reading, WordNames.ReadingLetter)));

    /// <summary>The cheapest words by the dictionary alone.</summary>
    internal List<Node> BestPath(Lattice lat)
    {
        var path = new List<Node>();
        for (var word = Viterbi(lat, 0, lat.Reading.Length, 0, 0); word is { End: > 0 }; word = word.Prev) path.Add(word);
        path.Reverse();
        return path;
    }

    /// <summary>The lattice of a written text: its places are those of the text, and its words have their readings as surfaces.</summary>
    internal Lattice BuildWritten(string text)
    {
        int n = text.Length;
        var begin = new List<Node>[n + 1];
        var end = new List<Node>[n + 1];
        for (int i = 0; i <= n; i++) (begin[i], end[i]) = ([], []);
        var kana = Kana.ToHiragana(text);
        for (int i = 0; i < n; i++)
        {
            // letters and digits are typed as they are, also those of Tシャツ and 3月
            for (int j = i + 1; j <= Math.Min(n, i + MaxWordLength) && !char.IsAsciiLetterOrDigit(text[j - 1]); j++)
                foreach (var word in _dict.WrittenAs(text[i..j]))
                {
                    // 4がつ for 四月
                    if (word.Reading.Any(char.IsAsciiDigit)) continue;
                    bool unlikely = i == 0 && _dict.Pos.NeedsWordBefore(word.Lid) || (word.Flags & WordFlags.Rare) != 0;
                    int cost = word.Cost + ForReading(word) + (unlikely ? UnlikelyCost : 0);
                    Add(begin, end, new Node { Begin = i, End = j, Surface = word.Reading, OtherReading = (word.Flags & WordFlags.OtherReading) != 0 ? word.Reading : null, Lid = word.Lid, Rid = word.Rid, Cost = cost });
                }
            foreach (var (stop, reading, counter) in CountedAt(text, i))
                Add(begin, end, new Node { Begin = i, End = stop, Surface = reading, Lid = _numberId, Rid = counter.Rid, Cost = counter.Cost + NumberBefore });
            AddOthers(begin, end, kana, i, begin[i].Exists(w => w.End == i + 1));
        }
        return new Lattice { Reading = kana, BeginAt = begin, EndAt = end, Connect = (_, left) => English.After(left) };
    }

    /// <summary>In dictionary cost units, for a number and its counter said together: less than the two cost apart, which do not know of
    /// each other (いちほん), and than the names that are written so (三本 みつもと).</summary>
    private const int NumberBefore = 500;

    /// <summary>The number (or 何 and 数) at <paramref name="i"/> with each of the counters after it, as they are said together.</summary>
    internal IEnumerable<(int End, string Reading, DictEntry Counter)> CountedAt(string text, int i)
    {
        int j = i;
        while (j < text.Length && IsNumeral(text[j])) j++;
        if (j == i && text[i] is '何' or '数') j++;
        if (j == i || i > 0 && IsNumeral(text[i - 1])) yield break;
        for (int k = j + 1; k <= Math.Min(text.Length, j + LongestCounter); k++)
        {
            var counters = _dict.WrittenAs(text[j..k]).FindAll(w => _dict.Pos.IsCounter(w.Lid));
            var readings = counters.ConvertAll(w => w.Reading);
            foreach (var counter in counters)
                if (SpokenNumbers.Read(text[i..j], text[j..k], counter.Reading, readings) is { } reading
                    // 一組 is ひとくみ
                    && !(text[i..j] is "一" or "二" && _dict.WrittenAs(text[i..k]).Exists(w => w.Reading == (text[i] == '一' ? "ひと" : "ふた") + counter.Reading)))
                    yield return (k, reading, counter);
        }

        static bool IsNumeral(char c) => char.IsAsciiDigit(c) || "一二三四五六七八九十百千万".Contains(c);
    }

    private const int LongestCounter = 4;
}
