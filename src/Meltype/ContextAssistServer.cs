// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using System.IO.Pipes;
using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using Meltype.Composition;
using Meltype.Config;

namespace Meltype;

/// <summary>
/// TSF と Meltype キーボードに、文脈補助 (Nazuna / Zenzai) の答えを返す。モデルは Meltype.exe に 1 つだけ載せる。
/// 名前付きパイプで 1 要求 1 応答。設定で選ばれている補助だけを読み込み、応答が 150ms を超えたら主変換の結果のまま (状態 0) を返す。
/// </summary>
public sealed class ContextAssistServer : IDisposable
{
    private const int ProtocolVersion = 2;
    private const int WaitMs = 150;

    private readonly Func<Settings> _settings;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly AssistLearning _assistLearning;
    private NazunaConverter? _nazuna;
    private ZenzaiHolder? _zenzai;
    private Task? _loop;

    public ContextAssistServer(Func<Settings> settings, bool nativeBroker = false)
    {
        _settings = settings;
        _pipeName = nativeBroker ? PipeName + ".Native" : PipeName;
        _assistLearning = new AssistLearning(Path.Combine(AppPaths.DataDirectory, "assist-learning.jsonl"));
    }

    /// <summary>文脈補助サービスのパイプ名 (ログオンのユーザーごと)。</summary>
    public static string PipeName => "Meltype.ContextAssist." + WindowsIdentity.GetCurrent().User!.Value;

    public void Start()
    {
        lock (_gate)
        {
            if (_loop is not null) return;
            _loop = Task.Run(Loop);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _loop?.Wait(1000); } catch (AggregateException) { }
        lock (_gate)
        {
            _nazuna?.Dispose();
            _nazuna = null;
            _zenzai?.Dispose();
            _zenzai = null;
        }
        _stop.Dispose();
    }

    private async Task Loop()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
                var connected = pipe;
                pipe = null;
                await Task.Run(() => Handle(connected), _stop.Token);
                connected.Dispose();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 別のプロセスが同じ名前を使っている・一時的な失敗。少し待って作り直す
                try { await Task.Delay(200, _stop.Token); } catch (OperationCanceledException) { break; }
            }
            finally
            {
                pipe?.Dispose();
            }
        }
    }

    private void Handle(NamedPipeServerStream pipe)
    {
        var timer = Stopwatch.StartNew();
        var startedAt = Environment.TickCount64;
        long deadline;
        int clauseCount = 0, eligibleCount = 0, processedCount = 0, changedCount = 0;
        var outcome = "invalid_request";
        try
        {
            // 非同期パイプでは ReadTimeout/WriteTimeout の設定自体が例外になるため設定しない。
            // 壊れた相手はクライアント側のタイムアウトで切れるので、読み取りはその切断で終わる。
            using var reader = new BinaryReader(pipe, Encoding.UTF8, leaveOpen: true);
            using var writer = new BinaryWriter(pipe, Encoding.UTF8, leaveOpen: true);
            if (reader.ReadInt32() != ProtocolVersion) { WriteResponse(writer, false, "protocol_version_mismatch", timer, 0, 0, 0, 0, 0); return; }
            var left = reader.ReadString();
            // 第3フィールドは以前は表記スタイルだったが、現在はクライアントの残り時間 (ms)。
            // 大きすぎる生成を裏で続けさせないよう、クライアントの制限をそのまま期限にする。
            var budgetMs = reader.ReadInt32();
            deadline = startedAt + (budgetMs is > 0 and <= 1500 ? budgetMs : WaitMs);
            var right = reader.ReadString();
            var reading = reader.ReadString();
            var count = reader.ReadInt32();
            if (count < 0 || count > 100) { WriteResponse(writer, false, "invalid_clause_count", timer, 0, 0, 0, 0, 0); return; }
            clauseCount = count;
            var totalCandidates = 0;
            var clauses = new ConversionClause[count];
            var candidates = new IReadOnlyList<string>[count];
            for (var i = 0; i < count; i++)
            {
                var clauseReading = reader.ReadString();
                var text = reader.ReadString();
                var itemCandidateCount = reader.ReadInt32();
                if (itemCandidateCount < 0 || itemCandidateCount > 1000) { WriteResponse(writer, false, "invalid_candidate_count", timer, clauseCount, totalCandidates, eligibleCount, processedCount, changedCount); return; }
                var list = new string[itemCandidateCount];
                for (var j = 0; j < itemCandidateCount; j++) list[j] = reader.ReadString();
                clauses[i] = new ConversionClause(clauseReading, text);
                candidates[i] = list;
                totalCandidates += list.Length;
                if (list.Length > 1) eligibleCount++;
            }

            var settings = _settings();
            (string?[] Texts, IReadOnlyList<string>?[] Lists) result = settings.ContextAssist switch
            {
                ContextAssist.Nazuna => Rerank(settings, left, right, clauses, candidates, deadline, out outcome, out processedCount, out changedCount),
                ContextAssist.Zenzai => Generate(left, reading, clauses, deadline),
                _ => None,
            };
            var (texts, lists) = result;
            if (texts.Length == 0) { WriteResponse(writer, false, outcome == "invalid_request" ? "no_result" : outcome, timer, clauseCount, totalCandidates, eligibleCount, processedCount, changedCount); return; }
            WriteResponse(writer, true, outcome == "invalid_request" ? "applied" : outcome, timer, clauseCount, totalCandidates, eligibleCount, processedCount, changedCount);
            writer.Write(texts.Length);
            for (var i = 0; i < texts.Length; i++)
            {
                writer.Write(texts[i] ?? "");
                var list = lists.Length > i ? lists[i] : null;
                writer.Write(list?.Count ?? 0);
                if (list is not null) foreach (var candidate in list) writer.Write(candidate);
            }
            writer.Flush();
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or TimeoutException or ObjectDisposedException or InvalidOperationException)
        {
            // 相手が待つのをやめた・パイプが壊れた。次の要求は別の接続で来る
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"文脈補助の要求を処理できませんでした: {ex}");
        }
    }

    private static void WriteResponse(BinaryWriter writer, bool hasChanges, string outcome, Stopwatch timer,
        int clauses, int candidates, int eligible, int processed, int changed)
    {
        writer.Write(hasChanges ? 1 : 0);
        writer.Write(outcome);
        writer.Write((int)Math.Min(int.MaxValue, timer.ElapsedMilliseconds));
        writer.Write(clauses);
        writer.Write(candidates);
        writer.Write(eligible);
        writer.Write(processed);
        writer.Write(changed);
        writer.Flush();
    }

    private static (string?[] Texts, IReadOnlyList<string>?[] Lists) None => ([], []);

    private (string?[] Texts, IReadOnlyList<string>?[] Lists) Rerank(Settings settings, string left, string right,
        IReadOnlyList<ConversionClause> clauses, IReadOnlyList<IReadOnlyList<string>> candidates, long deadline,
        out string outcome, out int processed, out int changedClauses)
    {
        processed = 0;
        changedClauses = 0;
        var nazuna = GetNazuna();
        if (nazuna is null) { outcome = "nazuna_model_unavailable"; return None; }
        var style = NazunaConverter.StyleTag(settings.NazunaStyle);
        var texts = new string?[clauses.Count];
        var lists = new IReadOnlyList<string>?[clauses.Count];
        var changed = false;
        var modelAnswered = 0;
        var nazunaChanged = 0;
        var cachedChanges = 0;
        var learningChanged = 0;
        for (var i = 0; i < clauses.Count; i++)
        {
            // 期限を過ぎたら残りの文節は並べ替えずに返す (長い文で応答が伸びないようにする)
            if (Environment.TickCount64 > deadline) { outcome = "server_deadline_exceeded"; break; }
            var list = candidates[i];
            if (list.Count <= 1) continue;
            processed++;
            var reranked = nazuna.Rerank(left, style, right, list, deadline, out var cacheHit);
            if (reranked is { Count: > 0 }) modelAnswered++;

            // 選び直しの学習を反映する (モデルが間に合わなくても、学習だけは効かせる)
            var boosted = _assistLearning.Boost(left, clauses[i].Reading, reranked is { Count: > 0 } ? reranked : list);
            if (boosted.Count == 0) continue;
            if (boosted.SequenceEqual(list) && boosted[0] == clauses[i].Text) continue;
            if (reranked is { Count: > 0 } && !reranked.SequenceEqual(list))
            {
                nazunaChanged++;
                if (cacheHit) cachedChanges++;
            }
            if (!boosted.SequenceEqual(reranked ?? list)) learningChanged++;
            texts[i] = boosted[0];
            lists[i] = boosted;
            changed = true;
            changedClauses++;
        }
        if (changed) outcome = nazunaChanged > 0 ? (nazunaChanged == cachedChanges ? "nazuna_model_cache_applied" : "nazuna_rerank_applied")
            : learningChanged > 0 ? "learning_applied_without_nazuna_order_change" : "applied";
        else if (Environment.TickCount64 > deadline) outcome = "server_deadline_exceeded";
        else if (processed == 0) outcome = "no_eligible_clauses";
        else outcome = modelAnswered == 0 ? "nazuna_no_candidate_scores" : "no_candidate_order_change";
        return changed ? (texts, lists) : None;
    }

    private (string?[] Texts, IReadOnlyList<string>?[] Lists) Generate(string left, string reading,
        IReadOnlyList<ConversionClause> clauses, long deadline)
    {
        var zenzai = GetZenzai();
        if (zenzai is null) return None;
        IReadOnlyList<string> converted = zenzai.Convert(reading, left, clauses, deadline) ?? [];
        if (converted.Count != clauses.Count)
        {
            // 生成できなくても学習済みの選び直しだけは効かせる
            var fallback = new List<string>(clauses.Count);
            foreach (var clause in clauses) fallback.Add(clause.Text);
            converted = fallback;
        }
        var texts = new string?[clauses.Count];
        var lists = new IReadOnlyList<string>?[clauses.Count];
        var changed = false;
        for (var i = 0; i < clauses.Count; i++)
        {
            // 学習済みの選び直しは生成結果より優先する
            var learned = _assistLearning.PickLearned(left, clauses[i].Reading);
            var chosen = learned is not null && learned != clauses[i].Text ? learned
                : converted[i] != clauses[i].Text ? converted[i] : null;
            if (chosen is null) continue;
            texts[i] = chosen;
            changed = true;
        }
        return changed ? (texts, lists) : None;
    }

    private NazunaConverter? GetNazuna()
    {
        lock (_gate)
        {
            Reset(ContextAssist.Nazuna);
            if (_nazuna is not null) return _nazuna;
            var converter = new NazunaConverter(NazunaBundle.ModelPath());
            if (!converter.IsInstalled)
            {
                converter.Dispose();
                return null;
            }
            _nazuna = converter;
            return _nazuna;
        }
    }

    private ZenzaiConverter? GetZenzai()
    {
        lock (_gate)
        {
            Reset(ContextAssist.Zenzai);
            _zenzai ??= new ZenzaiHolder();
            return _zenzai.Get(ZenzaiBundle.ServerPath(), ZenzaiBundle.ModelPath());
        }
    }

    /// <summary>選ばれていない補助のモデルを止める (Nazuna と Zenzai を同時に持たない)。</summary>
    private void Reset(ContextAssist keep)
    {
        if (keep != ContextAssist.Nazuna)
        {
            _nazuna?.Dispose();
            _nazuna = null;
        }
        if (keep != ContextAssist.Zenzai)
        {
            _zenzai?.Dispose();
            _zenzai = null;
        }
    }
}
