// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using Meltype.Config;
using Meltype.Composition;

namespace Meltype.Tests;

/// <summary>文脈補助の答えを、主変換 (Google) の文節と候補へ反映する処理。偽の相手で確かめる。</summary>
internal static class ContextAssistConverterTests
{
    private sealed class FakeConverter(IReadOnlyList<ConversionClause> clauses, Dictionary<string, string[]> candidates) : IKanjiConverter
    {
        public string? Convert(string hiragana) => string.Concat(clauses.Select(c => c.Text));
        public IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? context = null) => clauses;
        public IReadOnlyList<string> Candidates(string reading) => candidates.TryGetValue(reading, out var found) ? found : [reading];
    }

    private sealed class FakeClient(ContextAssistChange[]? changes) : IContextAssistClient
    {
        public IReadOnlyList<ContextAssistClause>? Sent { get; private set; }
        public int Calls { get; private set; }
        public Action? OnRewrite { get; set; }

        public ContextAssistResult Rewrite(string? leftContext, NazunaStyle style, string? rightContext, string reading,
            IReadOnlyList<ContextAssistClause> clauses, long deadline)
        {
            Calls++;
            Sent = clauses;
            OnRewrite?.Invoke();
            return new ContextAssistResult(changes, changes is null ? "no_result" : "applied", 0);
        }
    }

    [Test]
    public static void AssistBundles_KeepModelDirectoriesAndOverridesSeparate()
    {
        var root = Directory.CreateTempSubdirectory("meltype-assist-");
        var nazuna = Environment.GetEnvironmentVariable("MELTYPE_NAZUNA_MODEL");
        var zenzai = Environment.GetEnvironmentVariable("MELTYPE_ZENZAI_MODEL");
        try
        {
            Environment.SetEnvironmentVariable("MELTYPE_NAZUNA_MODEL", null);
            Environment.SetEnvironmentVariable("MELTYPE_ZENZAI_MODEL", null);
            foreach (var name in new[] { "nazuna", "zenzai" })
            {
                var dir = root.CreateSubdirectory(name);
                File.WriteAllText(Path.Combine(dir.FullName, "b.gguf"), "");
                File.WriteAllText(Path.Combine(dir.FullName, "a.gguf"), "");
            }
            Assert.Equal(Path.Combine(root.FullName, "nazuna", "a.gguf"), NazunaBundle.ModelPath(root.FullName));
            Assert.Equal(Path.Combine(root.FullName, "zenzai", "a.gguf"), ZenzaiBundle.ModelPath(root.FullName));
            Environment.SetEnvironmentVariable("MELTYPE_NAZUNA_MODEL", "custom-n.gguf");
            Environment.SetEnvironmentVariable("MELTYPE_ZENZAI_MODEL", "custom-z.gguf");
            Assert.Equal("custom-n.gguf", NazunaBundle.ModelPath(root.FullName));
            Assert.Equal("custom-z.gguf", ZenzaiBundle.ModelPath(root.FullName));
        }
        finally
        {
            Environment.SetEnvironmentVariable("MELTYPE_NAZUNA_MODEL", nazuna);
            Environment.SetEnvironmentVariable("MELTYPE_ZENZAI_MODEL", zenzai);
            root.Delete(recursive: true);
        }
    }

    [Test]
    public static void Rerank_NazunaComparesRawEnglishAndJapaneseWithoutZenz()
    {
        var client = new FakeClient([new ContextAssistChange("負け", ["負け", "make"])]);
        var model = new NativeContextEvaluator(null, client, () => true);
        var request = new ContextRequest("まけ", "勝負に", "", ["make", "負け"], EnglishChoice: "make");
        Assert.Equal("負け", model.EvaluateAsync(request, default).GetAwaiter().GetResult());
        Assert.True(client.Sent![0].Candidates.Contains("make"), "raw candidate");
        var disabled = new NativeContextEvaluator(null, client, () => false);
        Assert.True(disabled.EvaluateAsync(request, default).GetAwaiter().GetResult() is null, "disabled");
        Assert.Equal(1, client.Calls);
    }

    private static (FakeConverter Inner, FakeClient Client, ContextAssistConverter Assist) Make(ContextAssistChange[]? changes)
    {
        var inner = new FakeConverter(
            [new ConversionClause("はし", "橋"), new ConversionClause("を", "を")],
            new() { ["はし"] = ["橋", "箸"], ["を"] = ["を"] });
        var client = new FakeClient(changes);
        return (inner, client, new ContextAssistConverter(inner, inner.Candidates, client));
    }

    [Test]
    public static void Rerank_ChangesFirstCandidateAndCandidateList()
    {
        var (_, client, assist) = Make([new ContextAssistChange("箸", ["箸", "橋"]), new ContextAssistChange("", null)]);

        var clauses = assist.ConvertClauses("はしを")!;

        Assert.Equal("箸を", string.Concat(clauses.Select(c => c.Text)), "並べ替えた第一候補を文節に反映する");
        Assert.Equal("箸|橋", string.Join("|", assist.Candidates("はし")), "候補一覧も並べ替えた順にする");
        Assert.Equal("を", assist.Candidates("を").Single(), "助詞の候補はそのまま");
        Assert.Equal(1, client.Calls, "1 回だけ問い合わせる");
        // 助詞 (を) と候補が 1 つだけの文節は、並べ替えさせない (候補一覧を空で送る)
        Assert.Equal(2, client.Sent![0].Candidates.Count, "候補が複数ある文節は送る");
        Assert.Equal(0, client.Sent[1].Candidates.Count, "助詞は送らない");
    }

    [Test]
    public static void Rerank_WithoutAnswer_KeepsGoogle()
    {
        var (_, _, assist) = Make(null);

        var clauses = assist.ConvertClauses("はしを")!;

        Assert.Equal("橋を", string.Concat(clauses.Select(c => c.Text)), "答えが無ければ Google のまま");
        Assert.Equal("橋|箸", string.Join("|", assist.Candidates("はし")), "候補一覧も Google のまま");
    }

    [Test]
    public static void Rerank_WrongCount_KeepsGoogle()
    {
        var (_, _, assist) = Make([new ContextAssistChange("箸", ["箸", "橋"])]);

        var clauses = assist.ConvertClauses("はしを")!;

        Assert.Equal("橋を", string.Concat(clauses.Select(c => c.Text)), "文節の数が合わない答えは使わない");
    }

    [Test]
    public static void Generate_ReplacesTextAndPrependsItToCandidates()
    {
        // Zenzai は候補一覧ではなく、生成した第一候補だけを返す
        var (_, _, assist) = Make([new ContextAssistChange("箸", null), new ContextAssistChange("", null)]);

        var clauses = assist.ConvertClauses("はしを")!;

        Assert.Equal("箸を", string.Concat(clauses.Select(c => c.Text)), "生成した文節に差し替える");
        Assert.Equal("箸|橋", string.Join("|", assist.Candidates("はし")), "元の第一候補も候補に残す");
        Assert.Equal("箸を", assist.Convert("はしを"), "全体の変換は文節を連結する");
    }

    [Test]
    public static void CacheHit_KeepsRankedCandidates()
    {
        var inner = new FakeConverter(
            [new ConversionClause("はし", "橋"), new ConversionClause("を", "を")],
            new() { ["はし"] = ["橋", "箸"], ["を"] = ["を"] });
        var client = new FakeClient([new ContextAssistChange("箸", ["箸", "橋"]), new ContextAssistChange("", null)]);
        var assist = new ContextAssistConverter(inner, inner.Candidates, client);

        var first = assist.ConvertClauses("はしを")!;
        var second = assist.ConvertClauses("はしを")!;

        Assert.Equal("箸を", string.Concat(first.Select(c => c.Text)), "初回は Nazuna 結果を適用する");
        Assert.Equal("箸を", string.Concat(second.Select(c => c.Text)), "2回目はキャッシュから適用する");
        Assert.Equal("箸|橋", string.Join("|", assist.Candidates("はし")), "キャッシュ適用時も並べ替えた候補一覧を維持する");
        Assert.Equal(1, client.Calls, "キャッシュヒット時はサーバーへ再問い合わせしない");
    }
    [Test]
    public static void Rerank_WhileLiveRequestIsPending_DoesNotSendSameRequest()
    {
        var (_, client, assist) = Make([new ContextAssistChange("箸", ["箸", "橋"]), new ContextAssistChange("", null)]);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        client.OnRewrite = () => { entered.Set(); release.Wait(TimeSpan.FromSeconds(5)); };
        try
        {
            AssistGate.LiveBudgetMs.Value = 60;
            assist.ConvertClauses("はしを");
            AssistGate.LiveBudgetMs.Value = 0;
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)), "ライブ要求が始まる");
            var clauses = assist.ConvertClauses("はしを")!;
            Assert.Equal("橋", clauses[0].Text, "待機中は主変換を表示する");
            Assert.Equal(1, client.Calls, "確定変換から同じ要求を送らない");
        }
        finally
        {
            AssistGate.LiveBudgetMs.Value = 0;
            release.Set();
        }
    }
}
