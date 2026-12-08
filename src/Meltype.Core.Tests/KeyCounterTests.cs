// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using Meltype.Config;
using Meltype.Input;

namespace Meltype.Tests;

internal static class KeyCounterTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 10, 30, 0);

    private static KeyEvent Down(int vk, int scan = 0) => new(vk, scan, false, false, false, 0);
    private static KeyEvent Up(int vk, int scan = 0) => new(vk, scan, false, true, false, 0);

    [Test]
    public static void Count_DownCountsOnce_UpReleases()
    {
        var counter = new KeyCounter(null);
        counter.Count(Down(0x41, 0x1E), Now, allowed: true);
        counter.Count(Down(0x41, 0x1E), Now, allowed: true); // 押しっぱなしの繰り返し
        Assert.Equal(1L, counter.Total, "押しっぱなしは 1 回だけ");
        counter.Count(Up(0x41, 0x1E), Now, allowed: true);
        counter.Count(Down(0x41, 0x1E), Now, allowed: true);
        Assert.Equal(2L, counter.Total, "離してから押したら数える");
    }

    [Test]
    public static void Count_NotAllowed_DoesNotCount()
    {
        var counter = new KeyCounter(null);
        counter.Count(Down(0x41, 0x1E), Now, allowed: false);
        counter.Count(Up(0x41, 0x1E), Now, allowed: false);
        Assert.Equal(0L, counter.Total, "数えないときは数えない");
        counter.Count(Down(0x41, 0x1E), Now, allowed: true);
        Assert.Equal(1L, counter.Total, "許可されたら数える (離したことが覚えてある)");
    }

    [Test]
    public static void SaveLoad_RoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), "meltype-keycount-test-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var counter = new KeyCounter(path);
            counter.Count(Down(0x41, 0x1E), Now, allowed: true);
            counter.Count(Up(0x41, 0x1E), Now, allowed: true);
            counter.Count(Down(0x42, 0x30), Now, allowed: true);
            counter.Save();

            var loaded = new KeyCounter(path);
            Assert.Equal(2L, loaded.Total);
            Assert.Equal(2L, loaded.OnDay(Now));
            Assert.Equal("A", loaded.TopKeys()[0].Key);
            Assert.Equal(10, loaded.Analyze(Now.Date).PeakHour);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Test]
    public static void Import_TextAndDuplicate()
    {
        var counter = new KeyCounter(null);
        var result = counter.Import("A,123\nB\t10\n合計 1000\n");
        Assert.Equal(1000L, result.Total, "合計がキーごとの和より大きければ合計を使う");
        Assert.Equal(1000L, counter.Total);
        var again = counter.Import("A,123\nB\t10\n合計 1000\n");
        Assert.True(again.Duplicate, "同じ内容は 2 回取り込まない");
        Assert.Equal(1000L, counter.Total);
    }

    [Test]
    public static void LegacyMode_MovesOldFields()
    {
        var path = Path.Combine(Path.GetTempPath(), "meltype-keycount-legacy-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{\"Total\":5,\"Enabled\":true,\"DiscordPresence\":false}");
            Assert.Equal(KeyCountMode.Count, KeyCounter.LegacyMode(path));
            var counter = new KeyCounter(path);
            Assert.Equal(5L, counter.Total);
            counter.Count(Down(0x41, 0x1E), Now, allowed: true);
            counter.Save();
            Assert.True(!File.ReadAllText(path).Contains("Enabled"), "旧項目は保存しない");
            Assert.True(KeyCounter.LegacyMode(path) is null, "移行後は旧項目が無いので移行しない");
            File.WriteAllText(path, "{\"Total\":5}");
            Assert.True(KeyCounter.LegacyMode(path) is null, "旧項目が無ければ移行しない");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Test]
    public static void Analyze_Days()
    {
        var counter = new KeyCounter(null);
        counter.Import("2026/12/01,100\n2026/12/02,50\n");
        var analysis = counter.Analyze(new DateTime(2026, 12, 2));
        Assert.Equal(2, analysis.ActiveDays);
        Assert.Equal("2026-12-01", analysis.BestDay);
        Assert.Equal(100L, analysis.BestDayCount);
        Assert.Equal(2, analysis.Streak);
        Assert.Equal(150L, analysis.Last7Days);
    }
}
