// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using Meltype.Engine.Lexicon;
using Meltype.Engine.Text;

namespace Meltype.Engine.Conversion;

/// <summary>What a sentence model wrote for a reading, in words of the dictionary.</summary>
internal sealed record WrittenSentence(string Reading, List<KanaKanjiConverter.Node> Words);

public sealed partial class KanaKanjiConverter
{
    /// <summary>Finds the words of what a model wrote for the reading after the text, or null when it is not a text of this
    /// reading.</summary>
    internal WrittenSentence? Read(string answer, string reading, string before, IUserWords? user)
    {
        var follows = After(before);
        if (Spell(Build(reading, user, follows), answer, follows) is not { } words) return null;
        words.ForEach(Identify);
        return new WrittenSentence(reading, words);
    }

    /// <summary>Takes over what a model wrote for the reading, or for one that begins like it. The model reads the whole sentence and
    /// learns how the user writes, so the lattice has no say in it: weighing its costs against the model lost as much as it won on
    /// held-out sentences, and turned down half of what the model had learned. What the user chose for a reading stays, and so do
    /// the words that Meltype lists: a model hardly knows them.</summary>
    private List<Node> TakeOver(WrittenSentence written, List<Node> path, Lattice lat)
    {
        int common = lat.Reading.AsSpan().CommonPrefixLength(written.Reading);
        var theirs = written.Words.TakeWhile(w => w.End <= common).ToList();
        path.ForEach(Identify);
        var taken = new List<Node>();
        int i = 0, j = 0;
        while (NextPlace(path, i, theirs, j) is var (a, b))
        {
            var (mine, other) = (path[i..a], theirs[j..b]);
            bool take = !mine.Exists(IsGiven) && TextOf(other, lat.InDigits) != TextOf(mine, lat.InDigits);
            taken.AddRange(take ? other.ConvertAll(w => w.From(WordSource.Zenzai)) : mine);
            (i, j) = (a, b);
        }
        return [.. taken, .. path[i..]];

        static bool IsGiven(Node word) => word.Source == WordSource.UserDictionary || (word.Flags & WordFlags.Meltype) != 0;
    }

    /// <summary>The ends of the words from <paramref name="i"/> and <paramref name="j"/> on up to where a word of either path
    /// ends.</summary>
    internal static (int, int)? NextPlace(List<Node> ours, int i, List<Node> theirs, int j)
    {
        while (i < ours.Count && j < theirs.Count)
        {
            if (ours[i].End == theirs[j].End) return (i + 1, j + 1);
            if (ours[i].End < theirs[j].End) i++;
            else j++;
        }
        return null;
    }

    /// <summary>How the text begins with the word, or null if it does not: a model may write a number in digits.</summary>
    private static string? WrittenAt(ReadOnlySpan<char> text, Node word) =>
        text.StartsWith(word.Surface) ? word.Surface : word.InDigits is { } digits && text.StartsWith(digits) ? digits : null;

    /// <summary>What the text has in katakana for the reading from <paramref name="i"/> on and the dictionary does not list: a model knows
    /// slang and names that it does not (キチゲ).</summary>
    private List<Node> InKatakana(Lattice lat, int i, string text, IEnumerable<int> places)
    {
        var words = new List<Node>();
        foreach (int at in places)
        {
            int length = 0;
            while (i + length < lat.Reading.Length && at + length < text.Length && Kana.IsKatakana(text[at + length]) && Kana.ToHiragana(text[at + length]) == lat.Reading[i + length])
            {
                var written = text.Substring(at, ++length);
                if (length > 1 && !lat.BeginAt[i].Exists(w => w.End == i + length && w.Surface == written))
                    words.Add(new Node { Begin = i, End = i + length, Surface = written, Lid = _nounId, Rid = _nounId, Cost = UnknownCost });
            }
        }
        return words;
    }

    /// <summary>The cheapest words, by the dictionary, that spell <paramref name="target"/>, or null.</summary>
    internal List<Node>? Spell(Lattice lat, string target, TextBefore before)
    {
        int n = lat.Reading.Length;
        // the cheapest way to each word and the place in the text at its end; in the order of the reading
        var best = new Dictionary<(Node Word, int At), (int Cost, (Node, int) From)>();
        var start = (Word: before.Last, At: 0);
        var ends = new List<(Node Word, int At)>?[n + 1];
        ends[0] = [start];
        best[start] = (0, start);
        for (int i = 0; i < n; i++)
        {
            foreach (var word in lat.BeginAt[i].Concat(InKatakana(lat, i, target, (ends[i] ?? []).Select(e => e.At).Distinct())))
            {
                foreach (var from in ends[i] ?? [])
                {
                    if (WrittenAt(target.AsSpan(from.At), word) is not { } written) continue;
                    int cost = best[from].Cost + Connect(lat, from.Word.Rid, word.Lid) + word.Cost;
                    var to = (word, from.At + written.Length);
                    if (!best.TryGetValue(to, out var known)) (ends[word.End] ??= []).Add(to);
                    else if (known.Cost <= cost) continue;
                    best[to] = (cost, from);
                }
            }
        }
        var whole = (ends[n] ?? []).Where(e => e.At == target.Length).ToList();
        if (n == 0 || whole.Count == 0) return null;
        var path = new List<Node>();
        for (var at = whole.MinBy(e => best[e].Cost + _dict.Connection(e.Word.Rid, 0)); at != start; at = best[at].From) path.Add(at.Word);
        path.Reverse();
        return path;
    }
}
