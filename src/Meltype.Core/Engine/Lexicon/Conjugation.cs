// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
namespace Meltype.Engine.Lexicon;

/// <summary>Inflects verbs and adjectives with the conjugation table of the Mozc data (rules/cforms.def), so a word
/// given in its dictionary form (落とす) is found in every form (落とし, 落とさ, 落とせ …).</summary>
public sealed class Conjugation
{
    public readonly record struct Form(string Name, string SurfaceSuffix, string ReadingSuffix);
    public readonly record struct Inflected(string Surface, string Reading, int PosId);

    private readonly Dictionary<string, List<Form>> _types = new(StringComparer.Ordinal);

    public static Conjugation Parse(IEnumerable<string> lines)
    {
        var c = new Conjugation();
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            var f = line.Split('\t');
            if (f.Length < 4) continue;
            static string S(string s) => s == "*" ? "" : s;
            if (!c._types.TryGetValue(f[0], out var list)) c._types[f[0]] = list = [];
            list.Add(new Form(f[1], S(f[2]), S(f[3])));
        }
        return c;
    }

    public IReadOnlyList<Form> FormsOf(string type) => _types.TryGetValue(type, out var l) ? l : [];

    /// <summary>The conjugation type in cforms.def and the type name used in the POS feature for a class.</summary>
    public static (string CformType, string PosType, string Head)? TypesOf(WordClass cls, string reading) => cls switch
    {
        WordClass.VerbGodanK => ("五段・カ行イ音便", "五段動詞", "動詞,自立"),
        WordClass.VerbGodanG => ("五段・ガ行", "五段動詞", "動詞,自立"),
        WordClass.VerbGodanS => ("五段・サ行", "五段動詞", "動詞,自立"),
        WordClass.VerbGodanT => ("五段・タ行", "五段動詞", "動詞,自立"),
        WordClass.VerbGodanN => ("五段・ナ行", "五段動詞", "動詞,自立"),
        WordClass.VerbGodanB => ("五段・バ行", "五段動詞", "動詞,自立"),
        WordClass.VerbGodanM => ("五段・マ行", "五段動詞", "動詞,自立"),
        WordClass.VerbGodanR => ("五段・ラ行", "五段動詞", "動詞,自立"),
        WordClass.VerbGodanW => ("五段・ワ行促音便", "五段・ワ行促音便", "動詞,自立"),
        WordClass.VerbIchidan => ("一段", "一段", "動詞,自立"),
        WordClass.AdjectiveI => (IsIRow(reading) ? "形容詞・イ段" : "形容詞・アウオ段", "形容詞・アウオ段", "形容詞,自立"),
        _ => null,
    };

    private static bool IsIRow(string reading)
    {
        // しい / じい adjectives (美しい) use the イ段 table
        if (reading.Length < 2) return false;
        char before = reading[^2];
        return "いきしちにひみりぎじぢびぴ".Contains(before);
    }

    public IEnumerable<Inflected> Inflect(string surface, string reading, WordClass cls, PosTable pos) =>
        TypesOf(cls, reading) is var (type, posType, head) ? Inflect(surface, reading, type, $"{head},*,*,{posType},{FormName},*", pos) : [];

    /// <summary>Stands for the name of the form in a feature.</summary>
    public const string FormName = "<cform>";

    /// <summary>All inflected forms with their POS ids. <paramref name="feature"/> names the POS of the forms of several types together
    /// (五段動詞); a type that has its own for a form gets it (書い, that た follows and not だ). Forms whose POS is not in
    /// <paramref name="pos"/> are skipped.</summary>
    public IEnumerable<Inflected> Inflect(string surface, string reading, string type, string feature, PosTable pos)
    {
        var forms = FormsOf(type);
        var basic = forms.FirstOrDefault(f => f.Name == "基本形");
        if (basic.Name is null) yield break;
        if (!surface.EndsWith(basic.SurfaceSuffix, StringComparison.Ordinal) || !reading.EndsWith(basic.ReadingSuffix, StringComparison.Ordinal))
            yield break;
        var surfaceStem = surface[..^basic.SurfaceSuffix.Length];
        var readingStem = reading[..^basic.ReadingSuffix.Length];
        var seen = new HashSet<(string, int)>();
        foreach (var f in forms)
        {
            var r = readingStem + f.ReadingSuffix;
            if (r.Length == 0) continue;
            var shared = feature.Replace(FormName, f.Name, StringComparison.Ordinal);
            var own = shared.Split(',');
            own[4] = type;
            int id = pos.Find(string.Join(',', own));
            if (id < 0) id = pos.Find(shared == DictionaryBuilder.BeforeTa && r[^1] != 'っ' ? DictionaryBuilder.BeforeDa : shared);
            if (id < 0) continue;
            if (!seen.Add((r, id))) continue;
            yield return new Inflected(surfaceStem + f.SurfaceSuffix, r, id);
        }
    }
}
