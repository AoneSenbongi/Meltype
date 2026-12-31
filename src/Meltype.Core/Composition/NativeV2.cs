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

    public IReadOnlyList<CompositionSegment> Split(string raw, bool beforeEnglish, bool final, LanguageMemory? memory)
    {
        var words = detector.ReadWords(raw, new DetectionOptions { BeforeEnglish = beforeEnglish },
            memory is null ? null : new Decisions(memory)).Words;
        var result = new List<CompositionSegment>();
        foreach (var word in words)
        {
            var keys = raw[word.Start..word.End];
            bool latin = word.Kind != SpanKind.Japanese;
            string kana = "";
            if (!latin)
            {
                var converted = detector.Romaji.Convert(keys.ToLowerInvariant(), final || word.End < raw.Length,
                    word.LoneNs.Select(n => n - word.Start).ToArray());
                kana = word.Reading ?? converted.Kana + converted.Pending;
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
