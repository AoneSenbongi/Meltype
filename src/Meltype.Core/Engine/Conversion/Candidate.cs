// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
namespace Meltype.Engine.Conversion;

public enum WordSource : byte
{
    Dictionary,
    UserDictionary,
    Zenzai,
}

/// <summary>One way to write a segment.</summary>
public sealed record Candidate(string Surface, int Cost, WordSource Source);

/// <summary>A bunsetsu and what it is converted to. All its candidates are made when they are asked for: they take several times as
/// long as the conversion, and while a sentence is typed each key brings another conversion whose candidates nobody sees.</summary>
public sealed class Segment(string reading, Candidate current, Func<List<Candidate>> candidates)
{
    private readonly Lazy<List<Candidate>> _candidates = new(candidates);

    public string Reading { get; } = reading;
    public Candidate Current { get; } = current;
    /// <summary>The first is <see cref="Current"/>.</summary>
    public IReadOnlyList<Candidate> Candidates => _candidates.Value;

    public override string ToString() => $"{Reading}→{Current.Surface}";
}
