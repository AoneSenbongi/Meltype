// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;

namespace Meltype.Composition;

/// <summary>Each TSF connection owns its selected engine and Microsoft COM apartment.</summary>
public sealed class NativeEngineConverter : IKanjiConverter, ILearningConverter, IDisposable
{
    public IReadOnlyList<string> CachedCandidates(string reading) => _google?.CachedCandidates(reading) ?? [];
    private readonly GoogleImeConverter? _google;
    private BlockingCollection<Action>? _work;
    private Thread? _thread;
    private MsImeKanjiConverter? _microsoft;
    private WinRtCandidates? _candidates;

    public NativeEngineConverter(string engine, bool learning, Func<bool> learningEnabled, Func<bool>? fineClauses = null)
    {
        if (engine == "CoreV2")
        {
            _v2 = new NativeV2();
            return;
        }
        if (engine != "Microsoft")
        {
            _google = new GoogleImeConverter(learning) { LearningEnabled = learningEnabled, FineClauses = fineClauses ?? (() => false) };
            return;
        }
        EnsureMicrosoft();
    }
    private void EnsureMicrosoft()
    {
        if (_work is not null) return;
        _work = new BlockingCollection<Action>();
        _thread = new Thread(() =>
        {
            using var converter = new MsImeKanjiConverter();
            using var candidates = new WinRtCandidates();
            _microsoft = converter; _candidates = candidates;
            foreach (var action in _work.GetConsumingEnumerable()) action();
        }) { IsBackground = true, Name = "Meltype Microsoft conversion" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }
    private T OnMicrosoft<T>(Func<T> action)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work!.Add(() =>
        {
            try { result.SetResult(action()); }
            catch (Exception ex) { result.SetException(ex); }
        });
        return result.Task.GetAwaiter().GetResult();
    }
    private readonly NativeV2? _v2;

    public string? Convert(string reading) => _v2 is not null
        ? string.Concat(_v2.Convert(reading, null).Select(c => c.Text))
        : _google is not null ? _google.Convert(reading) : OnMicrosoft(() => _microsoft!.Convert(reading));

    public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) =>
        _v2 is not null ? _v2.Convert(reading, context) : _google is not null
            ? _google.ConvertClauses(reading, context) : OnMicrosoft(() => _microsoft!.ConvertClauses(reading, context));

    public IReadOnlyList<string> Candidates(string reading) => _v2 is not null
        ? _v2.Candidates(reading).ToArray() : _google is not null
            ? _google.Candidates(reading) : OnMicrosoft(() => _candidates!.Get(reading));

    public string? Reading(string text)
    {
        if (text.All(c => c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヶ' or 'ー'))
            return new string(text.Select(c => c is >= 'ァ' and <= 'ヶ' ? (char)(c - 0x60) : c).ToArray());
        if (_v2 is not null) return _v2.Reading(text);
        EnsureMicrosoft();
        return OnMicrosoft(() => _microsoft!.Reading(text));
    }
    public void Learn(string? context, IReadOnlyList<ConversionClause> clauses) => _google?.Learn(context, clauses);
    public void Dispose()
    {
        if (_work is null) return;
        _work.CompleteAdding();
        _thread!.Join();
        _work.Dispose();
    }
}
