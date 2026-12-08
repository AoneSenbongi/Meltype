// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using Meltype.Composition;

namespace Meltype.Tests;

/// <summary>Zenzai の生成結果を、主変換 (Google) の文節へ当てはめる処理。</summary>
internal static class ZenzaiConverterTests
{
    private static readonly ConversionClause[] Clauses =
    [
        new("きょう", "今日"),
        new("は", "は"),
        new("はれ", "晴れ"),
    ];

    [Test]
    public static void Align_SplitsAnswerByClauseReadings()
    {
        var aligned = ZenzaiConverter.Align("きょうははれ", "今日は晴れ", Clauses);
        Assert.True(aligned is not null, "読みが合えば当てはめる");
        Assert.Equal("今日|は|晴れ", string.Join("|", aligned!));
    }

    [Test]
    public static void Align_RejectsAnswerWithDifferentKana()
    {
        Assert.True(ZenzaiConverter.Align("きょうははれ", "今日は雨でした", Clauses) is null, "読みに無いかながある答えは使わない");
        Assert.True(ZenzaiConverter.Align("きょうははれ", "きょうは", Clauses) is null, "短い答えは使わない");
    }

    [Test]
    public static void Align_RejectsClauseReadingsThatDoNotMatchInput()
    {
        var clauses = new[] { new ConversionClause("きょう", "今日"), new ConversionClause("あめ", "雨") };
        Assert.True(ZenzaiConverter.Align("きょうはれ", "今日晴れ", clauses) is null, "文節の読みの合計が入力と違えば使わない");
    }

    [Test]
    public static void Clean_StopsAtEndMarkerAndTrims()
    {
        Assert.Equal("今日は晴れ", ZenzaiConverter.Clean("今日は晴れ\uEE01余分"));
        Assert.Equal("今日は晴れ", ZenzaiConverter.Clean("  今日は晴れ\n"));
        Assert.True(ZenzaiConverter.Clean("   ") is null, "空の答えは null");
        Assert.True(ZenzaiConverter.Clean(null) is null, "答えが無ければ null");
    }
}
