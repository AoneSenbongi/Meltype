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
}
