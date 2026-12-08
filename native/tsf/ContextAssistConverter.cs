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
public sealed class ContextAssistConverter(IKanjiConverter inner, Func<string, IReadOnlyList<string>> candidateSource, IContextAssistClient client) : IKanjiConverter, ILearningConverter
{
    // 助詞だけの文節は並べ替えない (文脈で意味が変わらないので、Google の順序のままが自然)
    private static readonly HashSet<string> Particles = new(StringComparer.Ordinal)
    {
        "は", "が", "を", "に", "で", "と", "も", "の", "や", "へ", "から", "まで", "より", "だけ", "など", "しか", "こそ",
        "でも", "ばかり", "ところ", "ので", "のに", "けど", "けれど", "ながら", "たり", "って", "という",
    };

    private readonly object _gate = new();
    private readonly Dictionary<string, IReadOnlyList<string>> _last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<ConversionClause>> _assistCache = new(StringComparer.Ordinal);
    // 文脈を変えて同じ変換を二度聞く場合 (文脈付きと無し) の共有用。短い間だけ使い回す。
    private readonly Dictionary<string, (long At, IReadOnlyList<ConversionClause> Value)> _assistByReading = new(StringComparer.Ordinal);
    private readonly HashSet<string> _assistInflight = new(StringComparer.Ordinal);

    public string? Convert(string hiragana) => ConvertClauses(hiragana) is { Count: > 0 } clauses
        ? string.Concat(clauses.Select(c => c.Text)) : null;

    public IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? context = null) => ConvertClauses(hiragana, context, null);

    public IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? context, string? rightContext)
    {
        var clauses = inner.ConvertClauses(hiragana, context, rightContext);
        if (clauses is null || clauses.Count == 0) return clauses;
        var candidates = new IReadOnlyList<string>[clauses.Count];
        var request = new ContextAssistClause[clauses.Count];
        for (var i = 0; i < clauses.Count; i++)
        {
            candidates[i] = candidateSource(clauses[i].Reading);
            // 候補が 1 つだけの文節と助詞は、補助に並べ替えさせない (候補一覧を空で送る)
            var send = candidates[i].Count > 1 && !Particles.Contains(clauses[i].Reading) ? candidates[i] : [];
            request[i] = new ContextAssistClause(clauses[i].Reading, clauses[i].Text, send);
        }
        var key = (context ?? "") + "\0" + (rightContext ?? "") + "\0" + hiragana + "\0"
            + string.Join("\0", clauses.Select(c => c.Reading + "=" + c.Text))
            + "\0" + string.Join("\0", candidates.SelectMany(c => c));
        var readingKey = hiragana + "\0" + string.Join("\0", clauses.Select(c => c.Reading + "=" + c.Text));

        if (AssistGate.LiveBudgetMs.Value > 0)
        {
            // ライブ変換: キャッシュがあればそれを使い、無ければ裏で計算しながら主変換をそのまま返す (打鍵を止めない)。
            // 答えが揃えば次の表示や確定変換でキャッシュから効く。
            lock (_gate)
            {
                if (_assistCache.TryGetValue(key, out var hit)) return hit;
                if (_assistByReading.TryGetValue(readingKey, out var recent) && Environment.TickCount64 - recent.At < 2000
                    && recent.Value.Select(c => c.Reading).SequenceEqual(clauses.Select(c => c.Reading))) return recent.Value;
                if (!_assistInflight.Add(key)) return clauses;
            }
            var capturedClauses = clauses;
            var capturedCandidates = candidates;
            var capturedRequest = request;
            _ = Task.Run(() =>
            {
                try
                {
                    var changes = client.Rewrite(context, NazunaStyle.Standard, rightContext ?? "", hiragana, capturedRequest, Environment.TickCount64 + ContextAssistClient.TimeoutMs);
                    if (changes is not null && changes.Count == capturedClauses.Count)
                    {
                        var assisted = ApplyChanges(capturedClauses, capturedCandidates, changes, out _);
                        lock (_gate)
                        {
                            if (_assistCache.Count > 256) { _assistCache.Clear(); _assistByReading.Clear(); }
                            _assistCache[key] = assisted;
                            _assistByReading[readingKey] = (Environment.TickCount64, assisted);
                        }
                    }
                }
                catch { /* 裏の計算の失敗は主変換のままに任せる */ }
                finally { lock (_gate) _assistInflight.Remove(key); }
            });
            return clauses;
        }

        lock (_gate)
        {
            if (_assistCache.TryGetValue(key, out var hit)) return hit;
            if (_assistByReading.TryGetValue(readingKey, out var recent) && Environment.TickCount64 - recent.At < 2000
                && recent.Value.Select(c => c.Reading).SequenceEqual(clauses.Select(c => c.Reading))) return recent.Value;
        }
        var changes = client.Rewrite(context, NazunaStyle.Standard, rightContext ?? "", hiragana, request, Environment.TickCount64 + ContextAssistClient.TimeoutMs);
        if (changes is null || changes.Count != clauses.Count)
        {
            lock (_gate) _last.Clear();
            return clauses;
        }
        var assistedFinal = ApplyChanges(clauses, candidates, changes, out var changedFinal);
        lock (_gate)
        {
            if (_assistCache.Count > 256) { _assistCache.Clear(); _assistByReading.Clear(); }
            _assistCache[key] = assistedFinal;
            _assistByReading[readingKey] = (Environment.TickCount64, assistedFinal);
        }
        return changedFinal ? assistedFinal : clauses;
    }

    public void Learn(string? context, IReadOnlyList<ConversionClause> clauses)
    {
        // 補助のラッパーを挟んでも主変換 (Google/Mozc) への学習は届かせる
        if (inner is ILearningConverter learner) learner.Learn(context, clauses);
    }

    private ConversionClause[] ApplyChanges(IReadOnlyList<ConversionClause> clauses, IReadOnlyList<string>[] candidates, IReadOnlyList<ContextAssistChange> changes, out bool changed)
    {
        var result = new ConversionClause[clauses.Count];
        changed = false;
        lock (_gate)
        {
            _last.Clear();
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
                    _last[clauses[i].Reading] = list;
                    changed = true;
                }
                result[i] = new ConversionClause(clauses[i].Reading, text);
            }
        }
        return result;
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
