// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Text;

namespace Meltype.Engine.Romaji;

/// <summary>One converted unit: raw keys [RawStart, RawEnd) produced <see cref="Text"/>.
/// <see cref="IsKana"/> is false when the keys could not be read as romaji and are kept as typed.</summary>
public readonly record struct RomajiUnit(int RawStart, int RawEnd, string Text, bool IsKana);

public sealed class RomajiResult
{
    public required IReadOnlyList<RomajiUnit> Units { get; init; }
    /// <summary>Keys that are still waiting for more input (the "k" of "kyouk").</summary>
    public required string Pending { get; init; }

    public string Kana
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var u in Units) sb.Append(u.Text);
            return sb.ToString();
        }
    }
}

/// <summary>Converts typed keys to kana with a <see cref="RomajiTable"/>, remembering which keys made which kana.</summary>
public sealed class RomajiConverter
{
    private readonly RomajiTable _table;

    public RomajiConverter(RomajiTable table) => _table = table;

    public RomajiTable Table => _table;

    /// <summary>Converts <paramref name="raw"/>. With <paramref name="flush"/>, pending keys that form a full rule
    /// (and a final "n") are converted too, as when the text is committed.</summary>
    /// <param name="loneNs">Keys n that are ん, whatever follows them.</param>
    public RomajiResult Convert(ReadOnlySpan<char> raw, bool flush = false, params ReadOnlySpan<int> loneNs)
    {
        var units = new List<RomajiUnit>();
        var lower = raw.ToString().ToLowerInvariant();
        int at = 0;
        for (; (loneNs.Contains(at) ? new RomajiUnit(at, at + 1, "ん", true) : UnitAt(lower, at)) is { } unit; at = unit.RawEnd)
            units.Add(unit.IsKana ? unit : unit with { Text = raw.Slice(at, 1).ToString() });
        if (flush && at < lower.Length) at += FlushRest(units, at, lower[at..], raw);
        return new RomajiResult { Units = units, Pending = raw[at..].ToString() };
    }

    /// <summary>The unit that begins at <paramref name="start"/>, or null when there are no keys or more of them could still
    /// change it.</summary>
    /// <param name="lower">Small letters.</param>
    public RomajiUnit? UnitAt(ReadOnlySpan<char> lower, int start)
    {
        // the longest rule, once no longer one can begin like the keys
        RomajiRule? longest = null;
        for (int end = start + 1; end <= lower.Length; end++)
        {
            var typed = lower[start..end];
            if (_table.TryGet(typed, out var rule)) longest = rule;
            if (_table.IsPrefix(typed)) continue;
            return longest is { } r ? Unit(start, r) : new RomajiUnit(start, start + 1, lower.Slice(start, 1).ToString(), false);
        }
        return null;
    }

    private int FlushRest(List<RomajiUnit> units, int start, string rest, ReadOnlySpan<char> raw)
    {
        int pos = 0;
        while (pos < rest.Length)
        {
            var sub = rest[pos..];
            if (_table.TryGet(sub, out var rule) && rule.Remain.Length == 0)
            {
                units.Add(Unit(start + pos, rule));
                return rest.Length;
            }
            if (sub == "n")
            {
                units.Add(new RomajiUnit(start + pos, start + pos + 1, "ん", true));
                return rest.Length;
            }
            // try the longest complete rule
            bool found = false;
            for (int len = sub.Length - 1; len >= 1; len--)
            {
                if (_table.TryGet(sub.AsSpan(0, len), out var r2))
                {
                    units.Add(Unit(start + pos, r2));
                    pos += len - r2.Remain.Length;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                units.Add(new RomajiUnit(start + pos, start + pos + 1, raw.Slice(start + pos, 1).ToString(), false));
                pos++;
            }
        }
        return rest.Length;
    }

    // the keys that remain are the first of the next unit
    private static RomajiUnit Unit(int start, RomajiRule rule) => new(start, start + rule.Input.Length - rule.Remain.Length, rule.Output, true);

    /// <summary>True when the whole of <paramref name="raw"/> reads as romaji.</summary>
    public bool IsRomaji(ReadOnlySpan<char> raw) => Convert(raw, flush: true).Units.All(u => u.IsKana);

    /// <summary>Converts all of it. Keys that are not romaji stay as typed.</summary>
    public string ToKana(ReadOnlySpan<char> raw) => Convert(raw, flush: true).Kana;
}
