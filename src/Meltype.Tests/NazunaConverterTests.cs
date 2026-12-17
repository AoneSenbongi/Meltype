// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using Meltype.Config;
using Meltype.Composition;

namespace Meltype.Tests;

/// <summary>
/// Nazuna のリランク。本物のモデルと llama.cpp の共有ライブラリがあるときだけ動かす
/// (環境変数 MELTYPE_NAZUNA_MODEL と MELTYPE_NAZUNA_LIBRARY)。
/// </summary>
internal static class NazunaConverterTests
{
    [Test]
    public static void Rerank_KeepsHalfWidthKanaInOriginalSlots()
    {
        var ranked = NazunaConverter.OrderCandidates(
            [("日本語", 1, 0), ("ﾆﾎﾝｺﾞ", 99, 1), ("にほんご", 3, 2), ("ニホンゴ", 2, 3)]);
        Assert.Equal("にほんご|ﾆﾎﾝｺﾞ|ニホンゴ|日本語", string.Join("|", ranked), "半角カナの元の位置を保つ");
    }

    private static NazunaConverter? Real()
    {
        if (Environment.GetEnvironmentVariable("MELTYPE_NAZUNA_MODEL") is not { Length: > 0 } model ||
            Environment.GetEnvironmentVariable("MELTYPE_NAZUNA_LIBRARY") is not { Length: > 0 } library) return null;
        if (!File.Exists(model) || !File.Exists(library)) return null;
        return new NazunaConverter(model, timeoutMs: 5000);
    }

    private static string First(NazunaConverter nazuna, string left, string? styleTag, string right, string[] candidates) =>
        nazuna.Rerank(left, styleTag, right, candidates, long.MaxValue) is { Count: > 0 } ranked ? ranked[0] : "(並べ替えられなかった)";

    [Test]
    public static void RealNazuna_ReranksByContext()
    {
        using var nazuna = Real();
        if (nazuna is null) return;
        // 「病院でちゅうしゃを打つ」は注射、「スペースを探すために駐車」は駐車 (モデルカードの例)
        Assert.Equal("注射", First(nazuna, "病院で", NazunaConverter.StyleTag(NazunaStyle.Standard), "を打つ", ["駐車", "注釈", "注射"]), "左文脈 (病院で) と右文脈 (を打つ) で注射");
        Assert.Equal("駐車", First(nazuna, "スペースを探すために", NazunaConverter.StyleTag(NazunaStyle.Standard), "", ["注射", "駐車"]), "左文脈 (スペースを探すために) で駐車");
    }

    [Test]
    public static void RealNazuna_StyleTagChangesOrder()
    {
        using var nazuna = Real();
        if (nazuna is null) return;
        // 表記スタイル: 標準では コーヒー、硬めでは 珈琲 が先頭になる (モデルカードの例)
        Assert.Equal("コーヒー", First(nazuna, "朝", NazunaConverter.StyleTag(NazunaStyle.Standard), "を飲む", ["珈琲", "コーヒー"]), "標準ではコーヒー");
        Assert.Equal("珈琲", First(nazuna, "朝", NazunaConverter.StyleTag(NazunaStyle.Hard), "を飲む", ["コーヒー", "珈琲"]), "硬めでは珈琲");
    }

    [Test]
    public static void RealNazuna_NotInstalled_GivesUp()
    {
        // モデルもライブラリも無いパスでは、使えないと答える (並べ替えは元の順序のまま)
        using var nazuna = new NazunaConverter(Path.Combine(Path.GetTempPath(), "meltype-nazuna-missing.gguf"));
        Assert.True(!nazuna.IsAvailable, "存在しないモデルでは使えない");
        Assert.True(nazuna.Rerank("病院で", "[表記:標準]", "を打つ", ["駐車", "注射"], long.MaxValue) is null, "並べ替えられない");
    }
    [Test]
    public static void RealNazuna_ReusesScoredCandidatesWhenTailChanges()
    {
        using var nazuna = Real();
        if (nazuna is null) return;
        string[] head = ["川", "革", "皮", "河", "側", "かわ", "カワ", "過和"];
        var first = nazuna.Rerank("お財布の", null, "", [.. head, "旧候補"], long.MaxValue, out var firstHit);
        var second = nazuna.Rerank("お財布の", null, "", [.. head, "新候補"], long.MaxValue, out var secondHit);
        Assert.True(first is not null && second is not null && !firstHit && secondHit, "評価対象が同じなら再推論しない");
        Assert.True(first!.Take(8).SequenceEqual(second!.Take(8)), "上位候補の評価結果を再利用する");
        Assert.Equal("新候補", second![8], "評価対象外は今回の候補を使う");
    }
}
