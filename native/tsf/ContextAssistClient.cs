// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Diagnostics;
using Meltype.Config;

namespace Meltype.Composition;

internal static class ContextAssistProtocol
{
    internal const int Version = 2;
    internal const int MaxClauses = 100;
    internal const int MaxCandidates = 1000;
    internal static string PipeName(bool nativeBroker) =>
        "Meltype.ContextAssist." + WindowsIdentity.GetCurrent().User!.Value + (nativeBroker ? ".Native" : "");
}

/// <summary>文脈補助に渡す文節。Candidates が空なら、その文節は並べ替えない (主変換の候補のまま)。</summary>
public readonly record struct ContextAssistClause(string Reading, string Text, IReadOnlyList<string> Candidates);

/// <summary>文脈補助が返した文節の変更。Text が空なら第一候補はそのまま。Candidates が null なら候補一覧もそのまま。</summary>
public readonly record struct ContextAssistChange(string Text, IReadOnlyList<string>? Candidates);

public sealed record ContextAssistResult(IReadOnlyList<ContextAssistChange>? Changes, string Outcome,
    long ElapsedMs, long ServerElapsedMs = 0, int ClauseCount = 0, int CandidateCount = 0,
    int EligibleClauseCount = 0, int ProcessedClauseCount = 0, int ChangedClauseCount = 0);

/// <summary>
/// 文脈補助サービスへの問い合わせ。テストでは偽の相手に差し替える。
/// </summary>
public interface IContextAssistClient
{
    ContextAssistResult Rewrite(string? leftContext, NazunaStyle style, string? rightContext, string reading,
        IReadOnlyList<ContextAssistClause> clauses, long deadline);
}

/// <summary>
/// Meltype.exe の文脈補助サービスに名前付きパイプで問い合わせる。TSF の各アプリプロセスと Meltype キーボードが使う。
/// Meltype.exe が動いていない・応答しないときは null (主変換の結果をそのまま使う)。
/// 待つのは最大 <see cref="TimeoutMs"/> ミリ秒。モデルは Meltype.exe 側に 1 つだけ載せる。
/// </summary>
public sealed class ContextAssistClient(bool nativeBroker = false) : IContextAssistClient
{
    /// <summary>補助を待つ時間。変換キーを押してから結果を出すまでをこれ以上遅らせない。</summary>
    public const int TimeoutMs = 150;

    /// <summary>文脈補助サービスのパイプ名 (ログオンのユーザーごと)。</summary>
    public static string PipeName => ContextAssistProtocol.PipeName(false);

    // Core の Deadline と同じ計算 (TickCount64 基準)。このファイルは別アセンブリとして
    // コンパイルされるため internal な Deadline を参照できない。
    private static int RemainingMs(long deadline)
    {
        var left = deadline - Environment.TickCount64;
        return left <= 0 ? 0 : left >= int.MaxValue ? int.MaxValue : (int)left;
    }

    /// <summary>
    /// 文節を文脈で補助する。補助が無い・使えない・時間切れなら null。
    /// 返す列は clauses と同じ長さで、変更が無い文節は Text が空・Candidates が null。
    /// </summary>
    public ContextAssistResult Rewrite(string? leftContext, NazunaStyle style, string? rightContext, string reading,
        IReadOnlyList<ContextAssistClause> clauses, long deadline)
    {
        var timer = Stopwatch.StartNew();
        var stage = "connect";
        var remaining = RemainingMs(deadline);
        if (remaining <= 0) return new(null, "client_deadline_before_connect", timer.ElapsedMilliseconds, ClauseCount: clauses.Count);
        try
        {
            // ReadTimeout/WriteTimeout の設定はこの実行環境では例外になるため、非同期読み取りを
            // キャンセルトークンで打ち切る (期限までしか待たない)。サーバーは応答後に切断するので、読み切りで終わる。
            using var timeout = new CancellationTokenSource(remaining);
            using var pipe = ConnectWithRetry(timeout, deadline);

            var writer = new BinaryWriter(pipe, Encoding.UTF8, leaveOpen: true);
            stage = "write";
            writer.Write(ContextAssistProtocol.Version);
            writer.Write(leftContext ?? "");
            // 第3フィールドは表記スタイルの代わりに残り時間 (ms) を送る (サーバーは設定のスタイルを使う)。
            // ライブ中の短い制限をサーバー側の計算にも効かせ、切れたあとの無駄な生成を止める。
            writer.Write(RemainingMs(deadline));
            writer.Write(rightContext ?? "");
            writer.Write(reading);
            writer.Write(clauses.Count);
            foreach (var clause in clauses)
            {
                writer.Write(clause.Reading);
                writer.Write(clause.Text);
                writer.Write(clause.Candidates.Count);
                foreach (var candidate in clause.Candidates) writer.Write(candidate);
            }
            writer.Flush();
            stage = "response";
            // 送信バッファはここで流し切る。破棄をスコープの出口に任せると、相手が切断したあとの
            // 書き込みで例外になり、読み取った答えまで null になってしまうため、ここで握りつぶして閉じる。
            try { writer.Dispose(); } catch (IOException) { }

            using var received = new MemoryStream();
            var buffer = new byte[8192];
            while (true)
            {
                var read = pipe.ReadAsync(buffer, timeout.Token).AsTask().GetAwaiter().GetResult();
                if (read == 0) break;
                received.Write(buffer, 0, read);
                if (received.Length > 1024 * 1024) return new(null, "response_too_large", timer.ElapsedMilliseconds, ClauseCount: clauses.Count);
            }
            received.Position = 0;
            using var reader = new BinaryReader(received, Encoding.UTF8);
            var hasChanges = reader.ReadInt32() != 0;
            var outcome = reader.ReadString();
            var serverMs = reader.ReadInt32();
            var clauseCount = reader.ReadInt32();
            var totalCandidateCount = reader.ReadInt32();
            var eligibleCount = reader.ReadInt32();
            var processedCount = reader.ReadInt32();
            var changedCount = reader.ReadInt32();
            if (!hasChanges) return new(null, outcome, timer.ElapsedMilliseconds, serverMs, clauseCount, totalCandidateCount, eligibleCount, processedCount, changedCount);
            var count = reader.ReadInt32();
            if (count < 0 || count > ContextAssistProtocol.MaxClauses) return new(null, "invalid_response_clause_count", timer.ElapsedMilliseconds, serverMs, clauseCount, totalCandidateCount, eligibleCount, processedCount, changedCount);
            var changes = new ContextAssistChange[count];
            for (var i = 0; i < count; i++)
            {
                var text = reader.ReadString();
                var responseCandidateCount = reader.ReadInt32();
                if (responseCandidateCount < 0 || responseCandidateCount > ContextAssistProtocol.MaxCandidates) return new(null, "invalid_response_candidate_count", timer.ElapsedMilliseconds, serverMs, clauseCount, totalCandidateCount, eligibleCount, processedCount, changedCount);
                string[]? candidates = responseCandidateCount == 0 ? null : new string[responseCandidateCount];
                for (var j = 0; j < responseCandidateCount; j++) candidates![j] = reader.ReadString();
                changes[i] = new ContextAssistChange(text, candidates);
            }
            return new(changes, outcome, timer.ElapsedMilliseconds, serverMs, clauseCount, totalCandidateCount, eligibleCount, processedCount, changedCount);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException or UnauthorizedAccessException or InvalidOperationException)
        {
            var outcome = ex switch
            {
                OperationCanceledException or TimeoutException => stage == "connect" ? "client_connect_timeout" : "client_response_timeout",
                UnauthorizedAccessException => "client_pipe_access_denied",
                InvalidOperationException => "client_pipe_unavailable",
                EndOfStreamException => "server_disconnected_before_response",
                IOException => stage == "connect" ? "client_pipe_unavailable" : stage == "write" ? "client_request_write_failed" : "server_disconnected_before_response",
                _ => "client_error",
            };
            return new(null, outcome, timer.ElapsedMilliseconds, ClauseCount: clauses.Count);
        }
    }

    /// <summary>
    /// サーバーは1接続ずつ受け付けるため、直前の接続の片付けと重なると一瞬見つからないことがある。
    /// 失敗したストリームは使い回せないので、試行ごとに作り直す。
    /// </summary>
    private NamedPipeClientStream ConnectWithRetry(CancellationTokenSource timeout, long deadline)
    {
        for (var attempt = 0; ; attempt++)
        {
            var pipe = new NamedPipeClientStream(".", ContextAssistProtocol.PipeName(nativeBroker), PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                pipe.ConnectAsync(timeout.Token).GetAwaiter().GetResult();
                return pipe;
            }
            catch (IOException) when (attempt < 4 && RemainingMs(deadline) > 30)
            {
                pipe.Dispose();
                Thread.Sleep(15);
            }
            catch
            {
                pipe.Dispose();
                throw;
            }
        }
    }
}
