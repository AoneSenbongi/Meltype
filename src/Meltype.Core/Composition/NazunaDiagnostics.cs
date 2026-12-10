// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using System.Text.Json;
using Meltype.Config;

namespace Meltype.Composition;

public sealed record NazunaClauseDiagnostic(string Reading, string[] Before, string[] After);
public sealed record NazunaDiagnosticEntry(DateTime Time, string Status, NazunaClauseDiagnostic[] Clauses)
{
    public string? Outcome { get; init; }
    public long? ElapsedMs { get; init; }
    public long? ServerElapsedMs { get; init; }
    public int? ClauseCount { get; init; }
    public int? CandidateCount { get; init; }
    public int? EligibleClauseCount { get; init; }
    public int? ProcessedClauseCount { get; init; }
    public int? ChangedClauseCount { get; init; }
}

/// <summary>TSF 側と Meltype 本体の両方から読める、直近の文脈補助結果。</summary>
public static class NazunaDiagnostics
{
    private const int MaxEntries = 300;
    private static readonly string FilePath = Path.Combine(AppPaths.DataDirectory, "nazuna-diagnostics.jsonl");
    private static readonly Mutex FileMutex = new(false, "Local\\Meltype.NazunaDiagnostics");

    public static void Record(string status, IReadOnlyList<NazunaClauseDiagnostic>? clauses = null,
        string? outcome = null, long? elapsedMs = null, long? serverElapsedMs = null, int? clauseCount = null,
        int? candidateCount = null, int? eligibleClauseCount = null, int? processedClauseCount = null, int? changedClauseCount = null)
    {
        try
        {
            if (!FileMutex.WaitOne(TimeSpan.FromSeconds(1))) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var entry = new NazunaDiagnosticEntry(DateTime.Now, status, clauses?.ToArray() ?? [])
                {
                    Outcome = outcome, ElapsedMs = elapsedMs, ServerElapsedMs = serverElapsedMs,
                    ClauseCount = clauseCount, CandidateCount = candidateCount,
                    EligibleClauseCount = eligibleClauseCount, ProcessedClauseCount = processedClauseCount,
                    ChangedClauseCount = changedClauseCount,
                };
                File.AppendAllText(FilePath, JsonSerializer.Serialize(entry) + Environment.NewLine);
                if (new FileInfo(FilePath).Length > 2 * 1024 * 1024)
                {
                    var recent = File.ReadLines(FilePath).TakeLast(MaxEntries).ToArray();
                    File.WriteAllLines(FilePath, recent);
                }
            }
            finally { FileMutex.ReleaseMutex(); }
        }
        catch { /* 診断記録の失敗で変換を止めない */ }
    }

    public static NazunaDiagnosticEntry[] ReadRecent()
    {
        try
        {
            if (!FileMutex.WaitOne(TimeSpan.FromSeconds(1))) return [];
            try
            {
                if (!File.Exists(FilePath)) return [];
                return File.ReadLines(FilePath).TakeLast(MaxEntries)
                    .Select(line => JsonSerializer.Deserialize<NazunaDiagnosticEntry>(line))
                    .Where(entry => entry is not null).Cast<NazunaDiagnosticEntry>().ToArray();
            }
            finally { FileMutex.ReleaseMutex(); }
        }
        catch { return []; }
    }

    public static void Clear()
    {
        try
        {
            if (!FileMutex.WaitOne(TimeSpan.FromSeconds(1))) return;
            try { if (File.Exists(FilePath)) File.Delete(FilePath); }
            finally { FileMutex.ReleaseMutex(); }
        }
        catch { }
    }
}
