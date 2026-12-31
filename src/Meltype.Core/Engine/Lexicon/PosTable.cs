// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Globalization;
using System.Text.RegularExpressions;

namespace Meltype.Engine.Lexicon;

/// <summary>Parts of speech by id (the ids of the Mozc OSS data, id.def). Each id has an IPAdic style feature
/// string such as 名詞,一般,*,*,*,* or 動詞,自立,*,*,五段・カ行イ音便,連用形,*.</summary>
public sealed class PosTable
{
    private readonly string[] _features;
    private readonly string[][] _fields;
    private readonly Dictionary<string, int> _byFeature = new(StringComparer.Ordinal);
    private readonly PosKind[] _kinds;

    public PosTable(IReadOnlyList<string> features)
    {
        _features = features.ToArray();
        _fields = new string[_features.Length][];
        _kinds = new PosKind[_features.Length];
        for (int i = 0; i < _features.Length; i++)
        {
            _fields[i] = _features[i].Split(',');
            _byFeature.TryAdd(_features[i], i);
            _kinds[i] = Classify(_fields[i]);
        }
    }

    public int Count => _features.Length;
    public string Feature(int id) => (uint)id < (uint)_features.Length ? _features[id] : "";
    public ReadOnlySpan<string> Fields(int id) => _fields[id];

    /// <summary>A word that only follows another: 〜側, 〜てきた, の, は, 〜万. Not こと and もの (ことがある begins a sentence).</summary>
    public bool NeedsWordBefore(int id)
    {
        var f = Feature(id);
        return Kind(id) == PosKind.Particle || Kind(id) == PosKind.Suffix && !f.StartsWith("名詞,非自立", StringComparison.Ordinal)
            || f.EndsWith(",の", StringComparison.Ordinal) || IsLargeUnit(id);
    }

    /// <summary>万 in 三万. 10000 is 一万, while 100 and 1000 are 百 and 千.</summary>
    private bool IsLargeUnit(int id) => _fields[id] is ["名詞", "数", "漢数字", .., "万" or "億" or "兆"];

    /// <summary>The part of a verb or an adjective that only goes on: 買っ, 買わ, 高けれ. Not 行こ, 高 and なきゃ: people say so.</summary>
    public bool IsStem(int id) => Kind(id) is PosKind.Verb or PosKind.Adjective
        && _fields[id][5] is "連用タ接続" or "未然形" or "未然ヌ接続" or "未然レル接続" or "仮定形";

    /// <summary>本 in 三本.</summary>
    public bool IsCounter(int id) => Feature(id).StartsWith("名詞,接尾,助数詞", StringComparison.Ordinal);

    /// <summary>What a mark that ends a sentence is to the words before it. Mozc's data have the ASCII period after Latin letters only:
    /// in Japanese it is typed for 。, and several in a row for ….</summary>
    public int SentenceEnd(ReadOnlySpan<char> mark) => Find("記号,句点,*,*,*,*," + mark switch
    {
        ['!' or '！'] => '!',
        ['?' or '？'] => '?',
        [_] => '。',
        _ => '…',
    });

    public PosKind Kind(int id) => (uint)id < (uint)_kinds.Length ? _kinds[id] : PosKind.Other;
    public IReadOnlyList<string> Features => _features;

    public int Find(string feature) => _byFeature.TryGetValue(feature, out var id) ? id : -1;

    /// <summary>Finds the first id whose feature matches a pattern (see <see cref="PosPattern"/>).</summary>
    public int FindFirst(string pattern)
    {
        var p = PosPattern.Parse(pattern);
        for (int i = 0; i < _features.Length; i++) if (p.Matches(_fields[i])) return i;
        return -1;
    }

    public static PosTable ParseIdDef(IEnumerable<string> lines)
    {
        var list = new List<string>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            int sp = line.IndexOf(' ');
            int id = int.Parse(line.AsSpan(0, sp), CultureInfo.InvariantCulture);
            while (list.Count <= id) list.Add("");
            list[id] = line[(sp + 1)..];
        }
        return new PosTable(list);
    }

    private static PosKind Classify(string[] f)
    {
        if (f.Length == 0) return PosKind.Other;
        return f[0] switch
        {
            "BOS/EOS" => PosKind.BosEos,
            "助詞" => PosKind.Particle,
            "助動詞" => PosKind.AuxVerb,
            "名詞" when f.Length > 1 && f[1] is "接尾" or "非自立" => PosKind.Suffix,
            "名詞" when f.Length > 1 && f[1] == "数" => PosKind.Number,
            "名詞" when f.Length > 1 && f[1] == "固有名詞" => PosKind.ProperNoun,
            "名詞" => PosKind.Noun,
            "動詞" when f.Length > 1 && f[1] is "非自立" or "接尾" => PosKind.Suffix,
            "動詞" => PosKind.Verb,
            "形容詞" when f.Length > 1 && f[1] is "非自立" or "接尾" => PosKind.Suffix,
            "形容詞" => PosKind.Adjective,
            "接頭詞" => PosKind.Prefix,
            "記号" => PosKind.Symbol,
            "副詞" => PosKind.Adverb,
            "連体詞" => PosKind.Adnominal,
            "接続詞" => PosKind.Conjunction,
            "感動詞" or "フィラー" or "その他" => PosKind.Interjection,
            _ => PosKind.Other,
        };
    }
}

public enum PosKind : byte
{
    Other,
    BosEos,
    Noun,
    ProperNoun,
    Number,
    Verb,
    Adjective,
    Adverb,
    Adnominal,
    Conjunction,
    Interjection,
    Prefix,
    Suffix,
    Particle,
    AuxVerb,
    Symbol,
}

/// <summary>A feature pattern of the Mozc rule files: comma separated fields, each a regular expression that must
/// match the whole field, '*' for any field. A leading '^' and trailing '$' are anchors and are ignored, and a
/// pattern with fewer fields matches by prefix.</summary>
public sealed class PosPattern
{
    private readonly Regex?[] _fields;
    private readonly bool _any;

    private PosPattern(Regex?[] fields, bool any)
    {
        _fields = fields;
        _any = any;
    }

    public static PosPattern Parse(string pattern)
    {
        var p = pattern.Trim();
        if (p == "*") return new PosPattern([], true);
        if (p.StartsWith('^')) p = p[1..];
        var parts = p.Split(',');
        var fields = new Regex?[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            var f = parts[i].Trim();
            if (f.EndsWith('$')) f = f[..^1];
            if (f.Length == 0 || f == "*") fields[i] = null;
            else fields[i] = new Regex("^(?:" + f + ")$", RegexOptions.CultureInvariant);
        }
        return new PosPattern(fields, false);
    }

    public bool Matches(ReadOnlySpan<string> fields)
    {
        if (_any) return true;
        for (int i = 0; i < _fields.Length; i++)
        {
            var r = _fields[i];
            if (r is null) continue;
            if (i >= fields.Length) return false;
            if (!r.IsMatch(fields[i])) return false;
        }
        return true;
    }
}
