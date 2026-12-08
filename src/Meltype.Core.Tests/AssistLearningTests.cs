// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using Meltype.Composition;

namespace Meltype.Tests;

/// <summary>補助 (Nazuna/Zenzai) の学習: 選び直しの記録を並べ替えと生成への優先に効かせる。</summary>
internal static class AssistLearningTests
{
    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), "meltype-assist-learning-" + Guid.NewGuid().ToString("N") + ".jsonl");

    [Test]
    public static void Boost_ContextMatchMovesToFront()
    {
        var path = TempPath();
        try
        {
            AssistLearningLog.Append(path, "あつい", "厚い", ["暑い", "熱い", "厚い"], "分厚い本が", "");
            var learning = new AssistLearning(path);
            var boosted = learning.Boost("分厚い本が", "あつい", ["暑い", "熱い", "厚い"]);
            Assert.Equal("厚い", boosted[0], "文脈一致の選び直しを先頭へ");
            Assert.Equal("暑い", boosted[1]);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    public static void Boost_ReadingOnlyOnceMovesUpOne()
    {
        var path = TempPath();
        try
        {
            AssistLearningLog.Append(path, "かわ", "皮", ["川", "皮", "革"], "川のせせらぎ", "");
            var learning = new AssistLearning(path);
            var boosted = learning.Boost("お財布の", "かわ", ["川", "皮", "革"]);
            Assert.Equal("皮", boosted[0], "読みだけ 1 回なら 1 つ上へ");
            Assert.Equal("川", boosted[1]);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Test]
    public static void Boost_NoLearningKeepsOrder()
    {
        var learning = new AssistLearning(null);
        var boosted = learning.Boost("お財布の", "かわ", ["川", "皮", "革"]);
        Assert.Equal("川", boosted[0]);
        Assert.Equal("革", boosted[2]);
    }

    [Test]
    public static void PickLearned_PrefersContextMatch()
    {
        var path = TempPath();
        try
        {
            AssistLearningLog.Append(path, "あつい", "暑い", ["暑い", "厚い"], "気温が", "");
            AssistLearningLog.Append(path, "あつい", "厚い", ["暑い", "厚い"], "分厚い本が", "");
            AssistLearningLog.Append(path, "あつい", "厚い", ["暑い", "厚い"], "分厚い本が", "");
            var learning = new AssistLearning(path);
            Assert.Equal("暑い", learning.PickLearned("気温が", "あつい"));
            Assert.Equal("厚い", learning.PickLearned("分厚い本が", "あつい"));
            Assert.Equal("厚い", learning.PickLearned("別の文脈", "あつい"), "読みで 2 回以上ならそれ");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
