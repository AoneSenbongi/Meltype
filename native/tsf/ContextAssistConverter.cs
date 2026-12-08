// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using System;
using System.Collections.Generic;
using System.Linq;
using Meltype.Config;

namespace Meltype.Composition;

/// <summary>
/// 主変換 (Google 日本語入力) の結果を、Meltype.exe の文脈補助で並べ替える。
/// 主変換が失敗したとき・補助が使えないとき・150ms を超えたときは、主変換の結果をそのまま返す。
/// 差し替えた候補列は <see cref="Candidates"/> でも返す (候補ウィンドウに反映する)。
/// </summary>
public sealed class ContextAssistConverter(IKanjiConverter inner, Func<string, IReadOnlyList<string>> candidateSource, IContextAssistClient client) : IKanjiConverter
{
    // 助詞だけの文節は並べ替えない (文脈で意味が変わらないので、Google の順序のままが自然)
    private static readonly HashSet<string> Particles = new(StringComparer.Ordinal)
    {
        "は", "が", "を", "に", "で", "と", "も", "の", "や", "へ", "から", "まで", "より", "だけ", "など", "しか", "こそ",
        "でも", "ばかり", "ところ", "ので", "のに", "けど", "けれど", "ながら", "たり", "って", "という",
    };

    private readonly object _gate = new();
    private readonly Dictionary<string, IReadOnlyList<string>> _last = new(StringComparer.Ordinal);

    public string? Convert(string hiragana) => ConvertClauses(hiragana) is { Count: > 0 } clauses
        ? string.Concat(clauses.Select(c => c.Text)) : null;

    public IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? context = null)
    {
        var clauses = inner.ConvertClauses(hiragana, context);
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
        // ライブ変換では制限を短く区切る (AssistGate)。確定変換では既定の制限まで待つ。
        var budgetMs = AssistGate.LiveBudgetMs.Value > 0 ? AssistGate.LiveBudgetMs.Value : ContextAssistClient.TimeoutMs;
        var changes = client.Rewrite(context, NazunaStyle.Standard, "", hiragana, request, Environment.TickCount64 + budgetMs);
        if (changes is null || changes.Count != clauses.Count)
        {
            lock (_gate) _last.Clear();
            return clauses;
        }
        var result = new ConversionClause[clauses.Count];
        var changed = false;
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
        return changed ? result : clauses;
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
