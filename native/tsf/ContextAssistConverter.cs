// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Meltype.Config;

namespace Meltype.Composition;

/// <summary>
/// 主変換 (Google 日本語入力) の結果を、Meltype.exe の文脈補助で並べ替える。
/// 主変換が失敗したとき・補助が使えないとき・150ms を超えたときは、主変換の結果をそのまま返す。
/// 差し替えた候補列は <see cref="Candidates"/> でも返す (候補ウィンドウに反映する)。
/// ライブ変換中は待たず、裏で計算してキャッシュする (次の表示や確定変換で効く)。
/// </summary>
public sealed class ContextAssistConverter(IKanjiConverter inner, Func<string, IReadOnlyList<string>> candidateSource, IContextAssistClient client, Func<bool>? diagnosticsAllowed = null, Func<string>? assistMode = null) : IKanjiConverter, ILearningConverter
{
    private readonly Func<bool> _diagnosticsAllowed = diagnosticsAllowed ?? (() => false);
    // 助詞だけの文節は並べ替えない (文脈で意味が変わらないので、Google の順序のままが自然)
    private static readonly HashSet<string> Particles = new(StringComparer.Ordinal)
    {
        "は", "が", "を", "に", "で", "と", "も", "の", "や", "へ", "から", "まで", "より", "だけ", "など", "しか", "こそ",
        "でも", "ばかり", "ところ", "ので", "のに", "けど", "けれど", "ながら", "たり", "って", "という",
    };

    private sealed record CachedAssist(
        IReadOnlyList<ConversionClause> Clauses,
        (string Reading, IReadOnlyList<string> Candidates)[] Ranked,
        NazunaClauseDiagnostic[] Details);

    private readonly object _gate = new();
    private readonly Dictionary<string, IReadOnlyList<string>> _last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CachedAssist> _assistCache = new(StringComparer.Ordinal);
    // 文脈を変えて同じ変換を二度聞く場合 (文脈付きと無し) の共有用。短い間だけ使い回す。
    private readonly Dictionary<string, (long At, CachedAssist Value)> _assistByReading = new(StringComparer.Ordinal);
    private readonly HashSet<string> _assistInflight = new(StringComparer.Ordinal);

    public string? Convert(string hiragana) => ConvertClauses(hiragana) is { Count: > 0 } clauses
        ? string.Concat(clauses.Select(c => c.Text)) : null;

    public IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? context = null) => ConvertClauses(hiragana, context, null);

    public IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? context, string? rightContext)
    {
        var clauses = inner.ConvertClauses(hiragana, context, rightContext);
        if (clauses is null || clauses.Count == 0) return clauses;
        var mode = assistMode?.Invoke();
        if (mode == "None")
        {
            lock (_gate) _last.Clear();
            return clauses;
        }
        var recordDiagnostics = _diagnosticsAllowed();
        var candidates = new IReadOnlyList<string>[clauses.Count];
        var request = new ContextAssistClause[clauses.Count];
        for (var i = 0; i < clauses.Count; i++)
        {
            candidates[i] = candidateSource(clauses[i].Reading);
            // 候補が 1 つだけの文節と助詞は、補助に並べ替えさせない (候補一覧を空で送る)
            var send = candidates[i].Count > 1 && !Particles.Contains(clauses[i].Reading) ? candidates[i] : [];
            request[i] = new ContextAssistClause(clauses[i].Reading, clauses[i].Text, send);
        }
        var key = mode + "\0" + (context ?? "") + "\0" + (rightContext ?? "") + "\0" + hiragana + "\0"
            + string.Join("\0", clauses.Select(c => c.Reading + "=" + c.Text))
            + "\0" + string.Join("\0", candidates.SelectMany(c => c));
        var readingKey = mode + "\0" + hiragana + "\0" + string.Join("\0", clauses.Select(c => c.Reading + "=" + c.Text));

        if (AssistGate.LiveBudgetMs.Value > 0)
        {
            // ライブ変換: キャッシュがあればそれを使い、無ければ裏で計算しながら主変換をそのまま返す (打鍵を止めない)。
            // 答えが揃えば次の表示や確定変換でキャッシュから効く。
            CachedAssist? cached;
            string? cacheStatus;
            lock (_gate)
            {
                if (!TryGetCachedAssist(key, readingKey, clauses, out cached, out cacheStatus) && !_assistInflight.Add(key))
                    return clauses;
            }
            if (cached is not null) { RecordDiagnostic(cacheStatus!, cached.Details, allow: recordDiagnostics); return cached.Clauses; }
            var capturedClauses = clauses;
            var capturedCandidates = candidates;
            var capturedRequest = request;
            _ = Task.Run(() =>
            {
                try
                {
                    var response = client.Rewrite(context, NazunaStyle.Standard, rightContext ?? "", hiragana, capturedRequest, Environment.TickCount64 + ContextAssistClient.TimeoutMs);
                    if (response.Changes is { } changes && changes.Count == capturedClauses.Count)
                    {
                        var assisted = ApplyChanges(capturedClauses, capturedCandidates, changes, out _, out var ranked, out var rankedPairs, publishCandidates: false);
                        var details = BuildDetails(capturedClauses, capturedCandidates, ranked);
                        RecordApplied(details, response.Outcome.StartsWith("learning_", StringComparison.Ordinal)
                            ? "学習による候補順変更（次回変換で適用）" : "Nazunaの順位計算完了（次回変換で適用）", recordDiagnostics, response);
                        var entry = new CachedAssist(assisted, rankedPairs, details);
                        lock (_gate)
                        {
                            if (_assistCache.Count > 256) { _assistCache.Clear(); _assistByReading.Clear(); }
                            _assistCache[key] = entry;
                            _assistByReading[readingKey] = (Environment.TickCount64, entry);
                        }
                    }
                    else RecordDiagnostic("Nazuna候補を維持", allow: recordDiagnostics, result: response);
                }
                catch { RecordDiagnostic("Nazuna処理エラー。Google候補を維持", allow: recordDiagnostics); }
                finally { lock (_gate) _assistInflight.Remove(key); }
            });
            return clauses;
        }

        CachedAssist? cachedResult;
        string? cachedStatus;
        lock (_gate)
        {
            if (!TryGetCachedAssist(key, readingKey, clauses, out cachedResult, out cachedStatus) &&
                !_assistInflight.Add(key))
            {
                _last.Clear();
                return clauses;
            }
        }
        if (cachedResult is not null) { RecordDiagnostic(cachedStatus!, cachedResult.Details, allow: recordDiagnostics); return cachedResult.Clauses; }
        try
        {
            var response = client.Rewrite(context, NazunaStyle.Standard, rightContext ?? "", hiragana, request, Environment.TickCount64 + ContextAssistClient.TimeoutMs);
            if (response.Changes is not { } changes || changes.Count != clauses.Count)
            {
                lock (_gate) _last.Clear();
                RecordDiagnostic("Nazuna候補を維持", allow: recordDiagnostics, result: response);
                return clauses;
            }
            var assistedFinal = ApplyChanges(clauses, candidates, changes, out var changedFinal, out var rankedFinal, out var rankedPairsFinal);
            var detailsFinal = BuildDetails(clauses, candidates, rankedFinal);
            var entryFinal = new CachedAssist(assistedFinal, rankedPairsFinal, detailsFinal);
            lock (_gate)
            {
                if (_assistCache.Count > 256) { _assistCache.Clear(); _assistByReading.Clear(); }
                _assistCache[key] = entryFinal;
                _assistByReading[readingKey] = (Environment.TickCount64, entryFinal);
            }
            if (changedFinal) RecordApplied(detailsFinal, response.Outcome.StartsWith("learning_", StringComparison.Ordinal)
                ? "学習による候補順変更を適用" : "Nazunaの並べ替えを適用", recordDiagnostics, response);
            else RecordDiagnostic("Nazuna応答あり。候補順の変更なし", allow: recordDiagnostics, result: response);
            return changedFinal ? assistedFinal : clauses;
        }
        finally { lock (_gate) _assistInflight.Remove(key); }
    }

    public void Learn(string? context, IReadOnlyList<ConversionClause> clauses)
    {
        // 補助のラッパーを挟んでも主変換 (Google/Mozc) への学習は届かせる
        if (inner is ILearningConverter learner) learner.Learn(context, clauses);
        var selected = new List<Meltype.Composition.NazunaClauseDiagnostic>();
        lock (_gate)
        {
            foreach (var clause in clauses)
            {
                var ranked = _last.TryGetValue(clause.Reading, out var list) ? list.ToArray() : [];
                selected.Add(new Meltype.Composition.NazunaClauseDiagnostic(clause.Reading, ranked, [clause.Text]));
            }
        }
        RecordDiagnostic("確定時の選択（前=表示候補順、後=確定文節）", selected);
    }

    private bool TryGetCachedAssist(string key, string readingKey, IReadOnlyList<ConversionClause> clauses,
        out CachedAssist? cached, out string? status)
    {
        cached = null;
        status = null;
        if (_assistCache.TryGetValue(key, out var hit))
        {
            cached = hit;
            status = "キャッシュ済みNazuna結果を変換に適用";
        }
        else if (_assistByReading.TryGetValue(readingKey, out var recent) && Environment.TickCount64 - recent.At < 2000
            && recent.Value.Clauses.Select(c => c.Reading).SequenceEqual(clauses.Select(c => c.Reading)))
        {
            cached = recent.Value;
            status = "直近のNazuna結果を変換に適用";
        }
        if (cached is null) return false;
        if (cached.Ranked.Length > 0)
        {
            _last.Clear();
            foreach (var (reading, list) in cached.Ranked) _last[reading] = list;
        }
        return true;
    }

    private ConversionClause[] ApplyChanges(IReadOnlyList<ConversionClause> clauses, IReadOnlyList<string>[] candidates, IReadOnlyList<ContextAssistChange> changes,
        out bool changed, out IReadOnlyList<string>[] rankedCandidates, out (string Reading, IReadOnlyList<string> Candidates)[] rankedPairs, bool publishCandidates = true)
    {
        var result = new ConversionClause[clauses.Count];
        rankedCandidates = new IReadOnlyList<string>[clauses.Count];
        var pairs = new List<(string Reading, IReadOnlyList<string> Candidates)>();
        changed = false;
        lock (_gate)
        {
            if (publishCandidates) _last.Clear();
            for (var i = 0; i < clauses.Count; i++)
            {
                var text = clauses[i].Text;
                IReadOnlyList<string>? list = null;
                if (changes[i].Candidates is { Count: > 0 } reranked)
                {
                    list = reranked;
                    text = reranked[0];
                }
                else if (changes[i].Text.Length > 0 && changes[i].Text != text)
                {
                    // 生成で差し替えた文節 (Zenzai)。候補一覧の先頭も新しい第一候補にそろえる
                    text = changes[i].Text;
                    list = [text, .. candidates[i].Where(c => c != text)];
                }
                if (list is not null)
                {
                    if (publishCandidates) _last[clauses[i].Reading] = list;
                    pairs.Add((clauses[i].Reading, list));
                    changed |= text != clauses[i].Text || !list.SequenceEqual(candidates[i]);
                }
                rankedCandidates[i] = list ?? candidates[i];
                result[i] = new ConversionClause(clauses[i].Reading, text);
            }
        }
        rankedPairs = pairs.ToArray();
        return result;
    }

    private static NazunaClauseDiagnostic[] BuildDetails(IReadOnlyList<ConversionClause> before, IReadOnlyList<string>[] candidates, IReadOnlyList<string>[] after)
    {
        var details = new List<NazunaClauseDiagnostic>();
        for (var i = 0; i < Math.Min(before.Count, after.Length); i++)
        {
            var original = candidates[i];
            var reordered = after[i];
            if (reordered.SequenceEqual(original)) continue;
            details.Add(new NazunaClauseDiagnostic(before[i].Reading, original.ToArray(), reordered.ToArray()));
        }
        return details.ToArray();
    }

    private void RecordApplied(NazunaClauseDiagnostic[] details, string status, bool allow, ContextAssistResult? result = null)
    {
        if (result?.Outcome == "nazuna_model_cache_applied")
            status = "Nazunaの文節別キャッシュを再利用";
        RecordDiagnostic(details.Length == 0 ? "Nazuna応答あり。候補順の変更なし" : status, details, allow, result);
    }

    private void RecordDiagnostic(string status, IReadOnlyList<Meltype.Composition.NazunaClauseDiagnostic>? details = null, bool allow = true, ContextAssistResult? result = null)
    {
        if (allow && _diagnosticsAllowed()) Meltype.Composition.NazunaDiagnostics.Record(status, details,
            result?.Outcome, result?.ElapsedMs, result?.ServerElapsedMs, result?.ClauseCount, result?.CandidateCount,
            result?.EligibleClauseCount, result?.ProcessedClauseCount, result?.ChangedClauseCount);
    }

    /// <summary>文節の候補一覧。補助が並べ替えたならその順、そうでなければ主変換の候補。</summary>
    public IReadOnlyList<string> Candidates(string reading)
    {
        lock (_gate)
        {
            if (_last.TryGetValue(reading, out var replaced)) return replaced;
        }
        return candidateSource(reading);
    }
}

public sealed class NativeContextEvaluator(IContextEvaluator? zenz, IContextAssistClient client, Func<bool> useNazuna) : IContextEvaluator
{
    public async Task<string?> EvaluateAsync(ContextRequest request, System.Threading.CancellationToken cancellation)
    {
        if (request.EnglishChoice is { } word && useNazuna() && request.Left.TrimEnd() is { Length: > 0 } left &&
            request.Candidates.Count >= 2 && request.Candidates.All(c => ZenzContextEvaluator.AllowsCandidate(request, c)))
        {
            var deadline = Environment.TickCount64 + 75;
            var result = await Task.Run(() => client.Rewrite(request.Left, NazunaStyle.Standard, request.Right,
                request.Reading, [new ContextAssistClause(request.Reading, word, request.Candidates)], deadline), cancellation)
                .ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            var choice = result.Changes is { Count: 1 } changes ? changes[0].Text : null;
            if (string.IsNullOrEmpty(choice) && result.Outcome == "no_candidate_order_change") choice = word;
            if (choice is not null && request.Candidates.Contains(choice) && (choice == word) == char.IsAsciiLetter(left[^1]))
                return choice;
        }
        return zenz is null ? null : await zenz.EvaluateAsync(request, cancellation).ConfigureAwait(false);
    }
}
