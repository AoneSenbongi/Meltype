// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using System.Runtime.InteropServices;
using System.Text;
using Meltype.Config;

namespace Meltype.Composition;

/// <summary>
/// Nazuna (端末内リランカーモデル) で主変換 (Google 日本語入力) の候補を並べ替える。モデルは llama.cpp の共有ライブラリを直接呼ぶ。
/// llama-server (HTTP) では生成トークン分の確率しか返らず、候補文字列自体の尤度が取れないため、同一プロセスで C API を呼ぶ。
/// 候補の評価はモデルカードの PROSE スコア: score(c) = logP(c + 右文脈 | BOS, 表記スタイル, 左文脈)。
/// prefix ([BOS] + 表記スタイル + 左文脈) は候補ごとに評価し直す (モデルが小さいので数 ms で済む)。
/// 起動 (モデル読み込み) は初回利用時に行い、失敗したらそれからは使わない (主変換の順序のまま変換する)。
/// </summary>
public sealed class NazunaConverter : IDisposable
{
    // モデルカードの評価条件 (K=8 候補) に合わせる。超える候補は元の順序のまま後ろに残す
    private const int MaxCandidates = 8;
    // モデルカードの仕様: 左文脈 最大 64 文字、右文脈 最大 24 文字
    private const int MaxLeftChars = 64;
    private const int MaxRightChars = 24;
    private const int DefaultTimeoutMs = 1500;
    private const int MaxCache = 256;
    // 打鍵が続く間は最後の要求だけ推論する (ZenzaiConverter と同じ)
    private const int SettleMs = 60;
    // 応答が遅かったときは、しばらく使わず主変換の順序に任せる (ZenzaiConverter と同じ)
    private const int BackoffMs = 5000;

    private static bool s_resolverRegistered;
    private static readonly object s_resolverGate = new();

    private readonly string _modelPath;
    private readonly int _timeoutMs;
    private readonly object _gate = new();
    // 推論は 1 件ずつ (同期呼び出しとバックグラウンドワーカーを同時に走らせない)
    private readonly object _processGate = new();
    private readonly Dictionary<string, IReadOnlyList<string>?> _cache = new(StringComparer.Ordinal);
    private readonly LatestRequestWorker<LiveRequest> _worker;
    private IntPtr _model;
    private IntPtr _ctx;
    private IntPtr _vocab;
    private int _bos;
    private int _nVocab;
    private bool _loaded;
    private bool _loadFailed;
    private volatile int _failures;
    private volatile bool _hasAnswered;
    private long _pausedUntil;
    private volatile bool _disposed;

    /// <param name="modelPath">Nazuna の GGUF ファイル。</param>
    /// <param name="timeoutMs">1 回のリランクを待つ時間。</param>
    public NazunaConverter(string modelPath, int timeoutMs = DefaultTimeoutMs)
    {
        _modelPath = modelPath;
        _timeoutMs = timeoutMs;
        _worker = new LatestRequestWorker<LiveRequest>(ProcessBackground, SettleMs);
    }

    /// <summary>設定の表記スタイルを、モデルカードのスタイルタグ文字列にする。</summary>
    public static string StyleTag(NazunaStyle style) => style switch
    {
        NazunaStyle.Standard => "[表記:標準]",
        NazunaStyle.Hard => "[表記:硬め]",
        NazunaStyle.Kana => "[表記:かな]",
        _ => "",
    };

    /// <summary>モデルファイルと共有ライブラリがあるか (読み込めるかは使ってみるまで分からない)。</summary>
    public bool IsInstalled => File.Exists(_modelPath) && File.Exists(NazunaBundle.LibraryPath());

    /// <summary>使えるか。読み込みに失敗した・何度も失敗したら諦める。</summary>
    public bool IsAvailable => IsInstalled && !_loadFailed && _failures < 3;

    /// <summary>一度でも答えたか (NazunaHolder が、使えていたあとの失敗を一時的なものと見るのに使う)。</summary>
    public bool HasAnswered => _hasAnswered;

    /// <summary>読み込みに失敗したか (NazunaHolder が作り直す判断に使う)。</summary>
    public bool LoadFailed => _loadFailed;

    /// <summary>
    /// 候補を、左文脈・右文脈・表記スタイルで評価した順に並べ替えた列を返す。使えない・答えが無いときは null (元の順序を使う)。
    /// 評価するのは先頭 <see cref="MaxCandidates"/> 件までで、それより後は元の順序のまま。候補が 1 件だけのときも null。
    /// </summary>
    public IReadOnlyList<string>? Rerank(string leftContext, string? styleTag, string rightContext, IReadOnlyList<string> candidates, long deadline)
    {
        if (candidates.Count <= 1 || !IsAvailable || Environment.TickCount64 < Interlocked.Read(ref _pausedUntil)) return null;
        var left = ClipLeft(leftContext, MaxLeftChars);
        var right = ClipRight(rightContext, MaxRightChars);
        var key = (styleTag ?? "") + "\0" + left + "\0" + right + "\0" + string.Join("\0", candidates);
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var cached)) return cached;
            if (_disposed) return null;
        }
        var live = new LiveRequest(key, left, styleTag ?? "", right, candidates, deadline);
        var remaining = Deadline.RemainingMs(deadline);
        if (remaining is > 0 and <= 250 && _loaded)
        {
            // 沈静化待ち (SettleMs) では短い制限 (TSF 経由の応答制限など 250ms 以下) 内に間に合わないため、
            // モデルの読み込みが済んでいれば呼び出しスレッドでそのまま評価する。読み込み前はワーカーに任せる。
            // 別の評価が走っているときは、期限まで待ってから評価する (待たずに諦めると並べ替えが効かなくなる)
            if (!Monitor.TryEnter(_processGate, remaining)) return null;
            try { ProcessBackgroundInner(live); }
            finally { Monitor.Exit(_processGate); }
            lock (_gate) return _cache.TryGetValue(key, out var answered) ? answered : null;
        }
        _worker.Submit(live);
        if (!_worker.Wait(live, remaining)) return null;
        lock (_gate) return _cache.TryGetValue(key, out var answered) ? answered : null;
    }

    private void ProcessBackground(LiveRequest request)
    {
        // 同期呼び出しとバックグラウンドワーカーで同時に推論しないよう、処理全体を直列化する
        lock (_processGate) ProcessBackgroundInner(request);
    }

    private void ProcessBackgroundInner(LiveRequest request)
    {
        try
        {
            var started = Environment.TickCount64;
            if (!EnsureLoaded()) return;
            var prefix = PrefixTokens(request.StyleTag, request.Left);
            int evaluated = Math.Min(MaxCandidates, request.Candidates.Count);
            var candTokens = new int[evaluated][];
            for (int i = 0; i < evaluated; i++)
            {
                var candidate = request.Candidates[i];
                candTokens[i] = request.Left.Length == 0
                    ? TokenizeLeading(candidate + request.Right)
                    : TokenizePlain(candidate + request.Right);
            }
            // 全候補を 1 回の decode でまとめて評価する (候補ごとに共通の prefix も含めて計算し直すより速い)。
            // まとめられなかったときは従来の候補ごとの評価に落とす。
            var scores = ScoreAll(prefix, candTokens, request.Deadline);
            var ranked = new List<(string Text, double Score, int Index)>();
            if (scores is not null)
            {
                for (int i = 0; i < evaluated; i++) ranked.Add((request.Candidates[i], scores[i], i));
            }
            else
            {
                for (int i = 0; i < evaluated; i++)
                {
                    // 期限を過ぎた要求は途中で捨てる (古いライブ変換の評価で CPU を使い続けない)
                    if (request.Deadline > 0 && Environment.TickCount64 > request.Deadline) return;
                    var score = Score(prefix, candTokens[i]);
                    if (double.IsNaN(score))
                    {
                        Diagnostics.Log.Warn("Nazuna の評価で異常なスコアが返ったため、主変換の順序で変換します。");
                        return;
                    }
                    ranked.Add((request.Candidates[i], score, i));
                }
            }
            var ordered = ranked.OrderByDescending(r => r.Score).ThenBy(r => r.Index).Select(r => r.Text).ToList();
            for (int i = evaluated; i < request.Candidates.Count; i++) ordered.Add(request.Candidates[i]);
            var slow = Environment.TickCount64 - started >= _timeoutMs;
            if (slow) Diagnostics.Log.Warn($"Nazuna の評価に {_timeoutMs}ms 以上かかったため、少しの間使わないようにします。");
            lock (_gate)
            {
                if (slow) Interlocked.Exchange(ref _pausedUntil, Environment.TickCount64 + BackoffMs);
                _failures = 0;
                _hasAnswered = true;
                if (_cache.Count >= MaxCache) _cache.Clear();
                if (!slow) _cache[request.Key] = ordered;
            }
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _failures);
            Diagnostics.Log.Error($"Nazuna で並べ替えられないので、主変換の順序で変換します: {ex}");
        }
    }

    private readonly record struct LiveRequest(string Key, string Left, string StyleTag, string Right, IReadOnlyList<string> Candidates, long Deadline = 0)
    {
        // LatestRequestWorker の同一性はキー文字列で比べる (候補リストは毎回新しいインスタンスのため)
        public bool Equals(LiveRequest other) => string.Equals(Key, other.Key, StringComparison.Ordinal);
        public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);
    }

    /// <summary>[BOS] + 表記スタイル (先頭 ▁ 付き) + 左文脈 (先頭 ▁ 付き) のトークン列。</summary>
    private int[] PrefixTokens(string styleTag, string left)
    {
        var list = new List<int> { _bos };
        if (styleTag.Length > 0) list.AddRange(TokenizeLeading(styleTag));
        if (left.Length > 0) list.AddRange(TokenizeLeading(left));
        return [.. list];
    }

    /// <summary>先頭に ▁ が付く形でトークナイズする (llama_tokenize は先頭の ▁ を自動では付けないため、半角スペースを前置する)。</summary>
    private int[] TokenizeLeading(string text) => Tokenize(" " + text);

    /// <summary>先頭に ▁ が付かない形でトークナイズする (左文脈があるときの候補部)。</summary>
    private int[] TokenizePlain(string text) => Tokenize(text);

    private int[] Tokenize(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var tokens = new int[Math.Max(16, bytes.Length * 2 + 16)];
        int n = LlamaNative.llama_tokenize(_vocab, bytes, bytes.Length, tokens, tokens.Length, false, false);
        if (n < 0)
        {
            tokens = new int[-n];
            n = LlamaNative.llama_tokenize(_vocab, bytes, bytes.Length, tokens, tokens.Length, false, false);
            if (n < 0) throw new InvalidOperationException($"Nazuna のトークナイズに失敗しました: {n}");
        }
        return tokens[..n];
    }

    /// <summary>prefix の続きとして candTokens を decode し、candTokens の各トークンの logprob 合計を返す。</summary>
    private unsafe double Score(int[] prefixTokens, int[] candTokens)
    {
        var tokens = prefixTokens.Concat(candTokens).ToArray();
        int n = tokens.Length;
        LlamaNative.llama_memory_clear(LlamaNative.llama_get_memory(_ctx), true);
        void* batchMem = NativeMemory.Alloc((nuint)Marshal.SizeOf<LlamaBatch>());
        void* tokMem = NativeMemory.Alloc((nuint)(n * 4));
        void* posMem = NativeMemory.Alloc((nuint)(n * 4));
        void* nseqMem = NativeMemory.Alloc((nuint)(n * 4));
        void* seqPtrMem = NativeMemory.Alloc((nuint)(n * 8));
        void* seq0Mem = NativeMemory.Alloc(4);
        void* logitsMem = NativeMemory.Alloc((nuint)n);
        try
        {
            *(int*)seq0Mem = 0;
            var tokPtr = (int*)tokMem;
            var posPtr = (int*)posMem;
            var nseqPtr = (int*)nseqMem;
            var seqPtrPtr = (int**)seqPtrMem;
            var logitsPtr = (sbyte*)logitsMem;
            for (int i = 0; i < n; i++)
            {
                tokPtr[i] = tokens[i];
                posPtr[i] = i;
                nseqPtr[i] = 1;
                seqPtrPtr[i] = (int*)seq0Mem;
                logitsPtr[i] = 1;
            }
            *(int*)batchMem = n;
            *(IntPtr*)((byte*)batchMem + 8) = (IntPtr)tokMem;
            *(IntPtr*)((byte*)batchMem + 16) = IntPtr.Zero;
            *(IntPtr*)((byte*)batchMem + 24) = (IntPtr)posMem;
            *(IntPtr*)((byte*)batchMem + 32) = (IntPtr)nseqMem;
            *(IntPtr*)((byte*)batchMem + 40) = (IntPtr)seqPtrMem;
            *(IntPtr*)((byte*)batchMem + 48) = (IntPtr)logitsMem;
            int rc = LlamaNative.llama_decode(_ctx, (IntPtr)batchMem);
            if (rc != 0) return double.NaN;
            double score = 0;
            var logits = new float[_nVocab];
            for (int i = prefixTokens.Length; i < n; i++)
            {
                var lp = LlamaNative.llama_get_logits_ith(_ctx, i - 1);
                if (lp == IntPtr.Zero) return double.NaN;
                Marshal.Copy(lp, logits, 0, _nVocab);
                score += LogProb(logits, tokens[i]);
            }
            return score;
        }
        finally
        {
            NativeMemory.Free(batchMem);
            NativeMemory.Free(tokMem);
            NativeMemory.Free(posMem);
            NativeMemory.Free(nseqMem);
            NativeMemory.Free(seqPtrMem);
            NativeMemory.Free(seq0Mem);
            NativeMemory.Free(logitsMem);
        }
    }

    /// <summary>
    /// 全候補を 1 回の decode で評価する (系列ごとに prefix + 候補 を並べ、候補トークンの logits だけを読む)。
    /// まとめられなかったときは null (呼び出し側が候補ごとの評価に落とす)。
    /// </summary>
    private unsafe double[]? ScoreAll(int[] prefixTokens, IReadOnlyList<int[]> candTokensList, long deadline)
    {
        if (deadline > 0 && Environment.TickCount64 > deadline) return null;
        int seqCount = candTokensList.Count;
        if (seqCount == 0) return null;
        var lengths = new int[seqCount];
        var total = 0;
        for (var s = 0; s < seqCount; s++)
        {
            lengths[s] = prefixTokens.Length + candTokensList[s].Length;
            total += lengths[s];
        }
        if (total == 0 || total > 1024) return null;

        var tokens = new int[total];
        var positions = new int[total];
        var seqOf = new int[total];
        var logitsFlag = new sbyte[total];
        // 候補トークンを予測する logits の位置 (バッチ内のトークン位置) とトークンの対応。
        // llama_get_logits_ith は logits=1 のトークンの順位ではなくバッチ内の位置で引く。
        var needed = new List<(int BatchIndex, int Token)>[seqCount];
        var batchIndex = 0;
        for (var s = 0; s < seqCount; s++)
        {
            needed[s] = [];
            var len = lengths[s];
            for (var p = 0; p < len; p++)
            {
                tokens[batchIndex] = p < prefixTokens.Length ? prefixTokens[p] : candTokensList[s][p - prefixTokens.Length];
                positions[batchIndex] = p;
                seqOf[batchIndex] = s;
                // 次のトークンが候補トークンなら、この位置の logits が要る
                var needLogits = p + 1 >= prefixTokens.Length && p + 1 < len;
                logitsFlag[batchIndex] = needLogits ? (sbyte)1 : (sbyte)0;
                if (needLogits) needed[s].Add((batchIndex, candTokensList[s][p + 1 - prefixTokens.Length]));
                batchIndex++;
            }
        }

        LlamaNative.llama_memory_clear(LlamaNative.llama_get_memory(_ctx), true);
        void* batchMem = NativeMemory.Alloc((nuint)Marshal.SizeOf<LlamaBatch>());
        void* tokMem = NativeMemory.Alloc((nuint)(total * 4));
        void* posMem = NativeMemory.Alloc((nuint)(total * 4));
        void* nseqMem = NativeMemory.Alloc((nuint)(total * 4));
        void* seqPtrMem = NativeMemory.Alloc((nuint)(total * 8));
        void* seqIdMem = NativeMemory.Alloc((nuint)(seqCount * 4));
        void* logitsMem = NativeMemory.Alloc((nuint)total);
        try
        {
            var tokPtr = (int*)tokMem;
            var posPtr = (int*)posMem;
            var nseqPtr = (int*)nseqMem;
            var seqPtrPtr = (int**)seqPtrMem;
            var seqIdPtr = (int*)seqIdMem;
            var logitsPtr = (sbyte*)logitsMem;
            for (var s = 0; s < seqCount; s++) seqIdPtr[s] = s;
            for (var i = 0; i < total; i++)
            {
                tokPtr[i] = tokens[i];
                posPtr[i] = positions[i];
                nseqPtr[i] = 1;
                seqPtrPtr[i] = seqIdPtr + seqOf[i];
                logitsPtr[i] = logitsFlag[i];
            }
            *(int*)batchMem = total;
            *(IntPtr*)((byte*)batchMem + 8) = (IntPtr)tokMem;
            *(IntPtr*)((byte*)batchMem + 16) = IntPtr.Zero;
            *(IntPtr*)((byte*)batchMem + 24) = (IntPtr)posMem;
            *(IntPtr*)((byte*)batchMem + 32) = (IntPtr)nseqMem;
            *(IntPtr*)((byte*)batchMem + 40) = (IntPtr)seqPtrMem;
            *(IntPtr*)((byte*)batchMem + 48) = (IntPtr)logitsMem;
            if (LlamaNative.llama_decode(_ctx, (IntPtr)batchMem) != 0)
            {
                Diagnostics.Log.Warn("Nazuna のまとめ評価に失敗したため、候補ごとの評価に落とします。");
                return null;
            }
            var scores = new double[seqCount];
            var logits = new float[_nVocab];
            for (var s = 0; s < seqCount; s++)
            {
                double score = 0;
                foreach (var (logitsRow, token) in needed[s])
                {
                    var lp = LlamaNative.llama_get_logits_ith(_ctx, logitsRow);
                    if (lp == IntPtr.Zero)
                    {
                        Diagnostics.Log.Warn($"Nazuna のまとめ評価で logits が得られませんでした (batch={logitsRow}, seq={s})。");
                        return null;
                    }
                    Marshal.Copy(lp, logits, 0, _nVocab);
                    score += LogProb(logits, token);
                }
                if (double.IsNaN(score))
                {
                    Diagnostics.Log.Warn($"Nazuna のまとめ評価で異常なスコアが返りました (seq={s})。");
                    return null;
                }
                scores[s] = score;
            }
            return scores;
        }
        finally
        {
            NativeMemory.Free(batchMem);
            NativeMemory.Free(tokMem);
            NativeMemory.Free(posMem);
            NativeMemory.Free(nseqMem);
            NativeMemory.Free(seqPtrMem);
            NativeMemory.Free(seqIdMem);
            NativeMemory.Free(logitsMem);
        }
    }

    private static double LogProb(float[] logits, int token)
    {
        float max = logits.Max();
        double sum = 0;
        foreach (var v in logits) sum += Math.Exp(v - max);
        return logits[token] - max - Math.Log(sum);
    }

    private bool EnsureLoaded()
    {
        lock (_gate)
        {
            if (_loaded) return true;
            if (_loadFailed || _disposed) return false;
            EnsureResolver();
            try
            {
                LlamaNative.llama_backend_init();
                var libFolder = Path.GetDirectoryName(NazunaBundle.LibraryPath());
                if (libFolder is not null)
                    LlamaNative.ggml_backend_load_all_from_path(Encoding.UTF8.GetBytes(libFolder + "\0"));
                var mp = LlamaNative.llama_model_default_params();
                mp.n_gpu_layers = 0;
                _model = LlamaNative.llama_model_load_from_file(Encoding.UTF8.GetBytes(_modelPath + "\0"), mp);
                if (_model == IntPtr.Zero) throw new InvalidOperationException("モデルの読み込みに失敗しました");
                var cp = LlamaNative.llama_context_default_params();
                cp.n_ctx = 1024;
                cp.n_seq_max = (uint)MaxCandidates;
                cp.n_batch = 1024;
                int threads = Math.Min(Environment.ProcessorCount, 4);
                cp.n_threads = threads;
                cp.n_threads_batch = threads;
                _ctx = LlamaNative.llama_init_from_model(_model, cp);
                if (_ctx == IntPtr.Zero) throw new InvalidOperationException("コンテキストの作成に失敗しました");
                _vocab = LlamaNative.llama_model_get_vocab(_model);
                _bos = LlamaNative.llama_vocab_bos(_vocab);
                _nVocab = LlamaNative.llama_vocab_n_tokens(_vocab);
                _loaded = true;
                Diagnostics.Log.Info("Nazuna を読み込みました。");
                return true;
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or InvalidOperationException or EntryPointNotFoundException)
            {
                _loadFailed = true;
                Diagnostics.Log.Error($"Nazuna を読み込めないので、主変換の順序で変換します: {ex}");
                return false;
            }
        }
    }

    private static void EnsureResolver()
    {
        lock (s_resolverGate)
        {
            if (s_resolverRegistered) return;
            s_resolverRegistered = true;
            NativeLibrary.SetDllImportResolver(typeof(NazunaConverter).Assembly, (name, assembly, searchPath) =>
            {
                var fileName = name switch
                {
                    "llama" or "llama.dll" => NazunaBundle.LibraryFileName,
                    "ggml" or "ggml.dll" => OperatingSystem.IsWindows() ? "ggml.dll" : OperatingSystem.IsMacOS() ? "libggml.dylib" : "libggml.so",
                    _ => null,
                };
                if (fileName is null) return IntPtr.Zero;
                var path = Path.Combine(Path.GetDirectoryName(NazunaBundle.LibraryPath()) ?? ".", fileName);
                return File.Exists(path) && NativeLibrary.TryLoad(path, out var handle) ? handle : IntPtr.Zero;
            });
        }
    }

    private static string ClipLeft(string text, int maxChars) => text.Length <= maxChars ? text : text[^maxChars..];

    private static string ClipRight(string text, int maxChars) => text.Length <= maxChars ? text : text[..maxChars];

    public void Dispose()
    {
        _worker.Dispose();
        lock (_gate)
        {
            _disposed = true;
            if (_ctx != IntPtr.Zero) { LlamaNative.llama_free(_ctx); _ctx = IntPtr.Zero; }
            if (_model != IntPtr.Zero) { LlamaNative.llama_model_free(_model); _model = IntPtr.Zero; }
            _loaded = false;
        }
    }
}
