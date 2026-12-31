using Meltype.Engine.Conversion;
using Meltype.Engine.Detection;
using Meltype.Engine.Lexicon;
using Meltype.Engine.Romaji;

namespace Meltype.Composition;

internal sealed class NativeV2
{
    private static readonly Lazy<SystemDictionary> Dictionary = new(() =>
        SystemDictionary.Load(Path.Combine(Path.GetDirectoryName(typeof(NativeV2).Assembly.Location)!, "meltype.dic")));

    private readonly KanaKanjiConverter converter = new(Dictionary.Value);
    private readonly LanguageDetector detector;

    public NativeV2()
    {
        var romaji = new RomajiConverter(RomajiTable.CreateStandard());
        detector = new LanguageDetector(LanguageLexicon.Load(Dictionary.Value, romaji), romaji, converter);
    }

    private sealed class Decisions(LanguageMemory memory) : IDetectionMemory
    {
        public SpanKind? Lookup(ReadOnlySpan<char> word) => memory.Get(word.ToString()) switch
        {
            true => SpanKind.English, false => SpanKind.Japanese, _ => null
        };
    }

    public IReadOnlyList<CompositionSegment> Split(string raw, bool beforeEnglish, LanguageMemory? memory,
        int[] rawOffsets, int[] kanaOffsets, string preparedKana)
    {
        var words = detector.ReadWords(raw, new DetectionOptions { BeforeEnglish = beforeEnglish },
            memory is null ? null : new Decisions(memory)).Words;
        var result = new List<CompositionSegment>();
        for (int i = 0; i < words.Count;)
        {
            var word = words[i];
            var start = word.Start;
            bool latin = word.Kind is SpanKind.English or SpanKind.Verbatim;
            var first = i++;
            // 促音の子音を次の語とまとめて読む。入力途中の子音は表示側が一度だけ足す。
            if (!latin && word.Reading is null)
                while (i < words.Count && words[i].Kind == SpanKind.Japanese && words[i].Reading is null) i++;
            int end = words[i - 1].End;
            var keys = raw[start..end];
            string kana = "";
            int complete = Math.Min(end, rawOffsets[^1]);
            if (!latin && start < complete)
            {
                if (word.Reading is { } reading)
                    kana = reading[..Math.Max(0, reading.Length - (end - complete))];
                else
                {
                    var from = Array.BinarySearch(rawOffsets, start);
                    var to = Array.BinarySearch(rawOffsets, complete);
                    List<int>? loneNs = null;
                    for (int j = first; j < i; j++)
                        foreach (int n in words[j].LoneNs) (loneNs ??= []).Add(n - start);
                    kana = from >= 0 && to >= 0 && loneNs is null
                        ? preparedKana[kanaOffsets[from]..kanaOffsets[to]]
                        : detector.Romaji.Convert(raw.AsSpan(start, complete - start), true, loneNs?.ToArray() ?? []).Kana;
                }
            }
            if (result.Count > 0 && result[^1].IsEnglish == latin)
            {
                var prev = result[^1];
                result[^1] = new(latin, prev.Kana + kana, prev.Raw + keys);
            }
            else result.Add(new(latin, kana, keys));
        }
        return result;
    }

    public IReadOnlyList<ConversionClause> Convert(string reading, string? context) =>
        converter.Convert(reading, null, 10, string.IsNullOrEmpty(context) ? TextBefore.Nothing : converter.After(context))
            .Select(s => new ConversionClause(s.Reading, s.Current.Surface)).ToArray();

    public string Reading(string text) => converter.ReadingOf(text);

    public IEnumerable<string> Candidates(string reading)
    {
        var parts = converter.Convert(reading, null, 10, TextBefore.Nothing);
        if (parts.Count == 1) return parts[0].Candidates.Select(c => c.Surface);
        return parts.Count == 0 ? [] : [string.Concat(parts.Select(s => s.Current.Surface))];
    }
}
