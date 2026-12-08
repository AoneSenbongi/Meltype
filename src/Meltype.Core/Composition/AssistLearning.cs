// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using System.Text;
using System.Text.Json;

namespace Meltype.Composition;

/// <summary>
/// ユーザーが選び直した変換を補助 (Nazuna/Zenzai) の学習用に記録する (assist-learning.jsonl)。
/// 1 行に読み・選んだ語・候補・左右の文脈を JSON で書く。記録に失敗しても変換は止めない。
/// </summary>
public static class AssistLearningLog
{
    private static readonly object _gate = new();

    public static void Append(string path, string reading, string chosen, IReadOnlyList<string> candidates, string left, string right)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("r", reading);
                writer.WriteString("t", chosen);
                writer.WriteString("l", left);
                writer.WriteString("g", right);
                writer.WritePropertyName("c");
                writer.WriteStartArray();
                foreach (var c in candidates.Take(8)) writer.WriteStringValue(c);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            var line = Encoding.UTF8.GetString(stream.ToArray());
            lock (_gate) File.AppendAllText(path, line + "\n", Encoding.UTF8);
        }
        catch { /* 学習の記録に失敗しても変換は止めない */ }
    }
}

/// <summary>
/// 選び直しの記録 (assist-learning.jsonl) を読み、補助の結果に学習を反映する。
/// 文脈付きで一致した選び直しを強く、読みだけの繰り返しを弱く効かせる。
/// </summary>
public sealed class AssistLearning
{
    private const int ReloadIntervalMs = 5000;
    private const int MaxLines = 5000;

    private readonly string? _path;
    private readonly object _gate = new();
    private Dictionary<string, int> _byReading = new(StringComparer.Ordinal);
    private Dictionary<string, int> _byContext = new(StringComparer.Ordinal);
    private long _loadedAt;
    private DateTime _loadedMtime = DateTime.MinValue;

    public AssistLearning(string? path)
    {
        _path = path;
        Reload();
    }

    /// <summary>並べ替え済みの候補に学習を反映して返す (文脈一致なら先頭へ、読みだけなら繰り返しで先頭へ、1 回だけなら 1 つ上へ)。</summary>
    public IReadOnlyList<string> Boost(string left, string reading, IReadOnlyList<string> ranked)
    {
        ReloadIfStale();
        if (ranked.Count <= 1) return ranked;
        var suffix = LeftSuffix(left);
        string? best = null;
        var bestKind = -1;
        var bestIndex = -1;
        lock (_gate)
        {
            for (var i = 0; i < ranked.Count; i++)
            {
                var candidate = ranked[i];
                var ctx = _byContext.GetValueOrDefault(reading + "\0" + suffix + "\0" + candidate);
                var all = _byReading.GetValueOrDefault(reading + "\0" + candidate);
                var kind = ctx > 0 ? 2 : all >= 2 ? 1 : all == 1 ? 0 : -1;
                if (kind > bestKind)
                {
                    bestKind = kind;
                    best = candidate;
                    bestIndex = i;
                }
            }
        }
        if (best is null || bestKind < 0 || bestIndex <= 0) return ranked;
        var list = ranked.ToList();
        list.RemoveAt(bestIndex);
        list.Insert(bestKind >= 1 ? 0 : bestIndex - 1, best);
        return list;
    }

    /// <summary>文脈一致 (無ければ読みで 2 回以上) の学習済みの語を返す。生成系の補助で、生成結果より優先するのに使う。</summary>
    public string? PickLearned(string left, string reading)
    {
        ReloadIfStale();
        var suffix = LeftSuffix(left);
        lock (_gate)
        {
            string? best = null;
            var bestCount = 0;
            foreach (var (key, count) in _byContext)
            {
                var parts = key.Split('\0');
                if (parts.Length == 3 && parts[0] == reading && parts[1] == suffix && count > bestCount)
                {
                    best = parts[2];
                    bestCount = count;
                }
            }
            if (best is not null) return best;
            foreach (var (key, count) in _byReading)
            {
                if (count < 2) continue;
                var parts = key.Split('\0');
                if (parts.Length == 2 && parts[0] == reading && count > bestCount)
                {
                    best = parts[1];
                    bestCount = count;
                }
            }
            return best;
        }
    }

    private static string LeftSuffix(string left) => left.Length <= 8 ? left : left[^8..];

    private void ReloadIfStale()
    {
        if (_path is null) return;
        var now = Environment.TickCount64;
        lock (_gate)
        {
            if (now - _loadedAt < ReloadIntervalMs) return;
            _loadedAt = now;
        }
        try
        {
            var mtime = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue;
            lock (_gate)
            {
                if (mtime == _loadedMtime) return;
            }
            Reload();
        }
        catch { /* 読み直しに失敗しても前回の内容で続ける */ }
    }

    private void Reload()
    {
        var byReading = new Dictionary<string, int>(StringComparer.Ordinal);
        var byContext = new Dictionary<string, int>(StringComparer.Ordinal);
        try
        {
            if (_path is not null && File.Exists(_path))
            {
                var lines = File.ReadAllLines(_path, Encoding.UTF8);
                var start = Math.Max(0, lines.Length - MaxLines);
                for (var i = start; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (line.Length == 0) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var root = doc.RootElement;
                        var r = root.GetProperty("r").GetString();
                        var t = root.GetProperty("t").GetString();
                        var l = root.TryGetProperty("l", out var lv) ? lv.GetString() ?? "" : "";
                        if (string.IsNullOrEmpty(r) || string.IsNullOrEmpty(t)) continue;
                        var rk = r + "\0" + t;
                        byReading[rk] = byReading.GetValueOrDefault(rk) + 1;
                        var ck = r + "\0" + LeftSuffix(l) + "\0" + t;
                        byContext[ck] = byContext.GetValueOrDefault(ck) + 1;
                    }
                    catch { /* 壊れた行は飛ばす */ }
                }
                lock (_gate) _loadedMtime = File.GetLastWriteTimeUtc(_path);
            }
        }
        catch { /* 読めなくても前回の内容で続ける */ }
        lock (_gate)
        {
            _byReading = byReading;
            _byContext = byContext;
            _loadedAt = Environment.TickCount64;
        }
    }
}
