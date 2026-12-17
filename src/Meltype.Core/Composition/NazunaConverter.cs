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
    public IReadOnlyList<string>? Rerank(string leftContext, string? styleTag, string rightContext, IReadOnlyList<string> candidates, long deadline) =>
        Rerank(leftContext, styleTag, rightContext, candidates, deadline, out _);

    public IReadOnlyList<string>? Rerank(string leftContext, string? styleTag, string rightContext,
        IReadOnlyList<string> candidates, long deadline, out bool cacheHit)
    {
        cacheHit = false;
        if (candidates.Count <= 1 || !IsAvailable || Environment.TickCount64 < Interlocked.Read(ref _pausedUntil)) return null;
        var left = ClipLeft(leftContext, MaxLeftChars);
        var right = ClipRight(rightContext, MaxRightChars);
        // 評価対象だけをキャッシュし、残りは呼び出し時点の候補順を保つ。
        var evaluated = candidates.Take(MaxCandidates).ToArray();
        IReadOnlyList<string>? WithTail(IReadOnlyList<string>? ranked) =>
            ranked is null || candidates.Count == evaluated.Length
                ? ranked : [.. ranked, .. candidates.Skip(evaluated.Length)];
        var key = (styleTag ?? "") + "\0" + left + "\0" + right + "\0" + string.Join("\0", evaluated);
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var cached))
            {
                cacheHit = true;
                return WithTail(cached);
            }
            if (_disposed) return null;
        }
        var live = new LiveRequest(key, left, styleTag ?? "", right, evaluated, deadline);
        var remaining = Deadline.RemainingMs(deadline);
        if (remaining is > 0 and <= 250 && _loaded)
        {
            // 沈静化待ち (SettleMs) では短い制限 (TSF 経由の応答制限など 250ms 以下) 内に間に合わないため、
            // モデルの読み込みが済んでいれば呼び出しスレッドでそのまま評価する。読み込み前はワーカーに任せる。
            // 別の評価が走っているときは、期限まで待ってから評価する (待たずに諦めると並べ替えが効かなくなる)
            if (!Monitor.TryEnter(_processGate, remaining)) return null;
            try
            {
                lock (_gate)
                {
                    if (_cache.TryGetValue(key, out var cachedWhileWaiting))
                    {
                        cacheHit = true;
                        return WithTail(cachedWhileWaiting);
                    }
                }
                ProcessBackgroundInner(live);
            }
            finally { Monitor.Exit(_processGate); }
            lock (_gate) return _cache.TryGetValue(key, out var answered) ? WithTail(answered) : null;
        }
        _worker.Submit(live);
        if (!_worker.Wait(live, remaining)) return null;
        lock (_gate) return _cache.TryGetValue(key, out var answered) ? WithTail(answered) : null;
    }

    internal static List<string> OrderCandidates(IReadOnlyList<(string Text, double Score, int Index)> candidates)
    {
        static bool ContainsHalfWidthKana(string text) => text.Any(c => c is >= '\uff66' and <= '\uff9d');
        var sorted = new Queue<string>(candidates.Where(c => !ContainsHalfWidthKana(c.Text))
            .OrderByDescending(c => c.Score).ThenBy(c => c.Index).Select(c => c.Text));
        return candidates.Select(c => ContainsHalfWidthKana(c.Text) ? c.Text : sorted.Dequeue()).ToList();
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
            lock (_gate) if (_cache.ContainsKey(request.Key)) return;
            var started = Environment.TickCount64;
            if (!EnsureLoaded()) return;
            var prefix = PrefixTokens(request.StyleTag, request.Left);
            int evaluated = Math.Min(MaxCandidates, request.Candidates.Count);
            var candTokens = new int[evaluated][];
            for (int i = 0; i < evaluated; i++)
            {
                if (request.Deadline > 0 && Environment.TickCount64 > request.Deadline) return;
                var candidate = request.Candidates[i];
                candTokens[i] = request.Left.Length == 0
                    ? TokenizeLeading(candidate + request.Right)
                    : TokenizePlain(candidate + request.Right);
            }
            // prefix を共有して評価する (ScoreAll)。まとめられなかったときは候補ごとの評価に落とす。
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
            var ordered = OrderCandidates(ranked);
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
            for (int i = prefixTokens.Length; i < n; i++)
            {
                var lp = LlamaNative.llama_get_logits_ith(_ctx, i - 1);
                if (lp == IntPtr.Zero) return double.NaN;
                score += LogProb(lp, tokens[i], _nVocab);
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
    /// prefix を 1 回だけ評価し、候補ごとに続きだけを評価して KV を切り落とす (公式推奨の Shared-Prefix 方式)。
    /// まとめられなかったときは null (呼び出し側が候補ごとの評価に落とす)。
    /// </summary>
    private unsafe double[]? ScoreAll(int[] prefixTokens, IReadOnlyList<int[]> candTokensList, long deadline)
    {
        if (deadline > 0 && Environment.TickCount64 > deadline) return null;
        int seqCount = candTokensList.Count;
        if (seqCount == 0 || prefixTokens.Length == 0) return null;
        var mem = LlamaNative.llama_get_memory(_ctx);
        LlamaNative.llama_memory_clear(mem, true);

        // prefix を評価し、最後の位置の logits を控える (候補の先頭トークンの予測に全候補共通で使う)
        if (DecodeTokens(prefixTokens, 0, 0, i => i == prefixTokens.Length - 1) != 0)
        {
            Diagnostics.Log.Warn("Nazuna のまとめ評価 (prefix) に失敗したため、候補ごとの評価に落とします。");
            return null;
        }
        var lp0 = LlamaNative.llama_get_logits_ith(_ctx, prefixTokens.Length - 1);
        if (lp0 == IntPtr.Zero) return null;
        var scores = new double[seqCount];
        for (var s = 0; s < seqCount; s++)
        {
            if (deadline > 0 && Environment.TickCount64 > deadline) return null;
            var cand = candTokensList[s];
            if (cand.Length == 0) return null;
            scores[s] = LogProb(lp0, cand[0], _nVocab);
        }
        for (var s = 0; s < seqCount; s++)
        {
            if (deadline > 0 && Environment.TickCount64 > deadline) return null;
            var cand = candTokensList[s];
            double score = scores[s];
            if (cand.Length > 1)
            {
                // 候補の続きを prefix の後ろに続けて評価する
                if (DecodeTokens(cand, prefixTokens.Length, 0, i => i < cand.Length - 1) != 0)
                {
                    Diagnostics.Log.Warn($"Nazuna のまとめ評価 (候補 {s}) に失敗したため、候補ごとの評価に落とします。");
                    return null;
                }
                for (var j = 0; j < cand.Length - 1; j++)
                {
                    var lp = LlamaNative.llama_get_logits_ith(_ctx, j);
                    if (lp == IntPtr.Zero) return null;
                    score += LogProb(lp, cand[j + 1], _nVocab);
                }
                // 候補分の KV を切り落とす (prefix は残す)。次の候補は同じ位置に書き込む。
                if (s < seqCount - 1) LlamaNative.llama_memory_seq_rm(mem, 0, prefixTokens.Length, -1);
            }
            if (double.IsNaN(score)) return null;
            scores[s] = score;
        }
        return scores;
    }

    /// <summary>tokens を系列 seq・開始位置 posOffset で decode する。logits が要る位置は needLogits で示す。戻り値は llama_decode の戻り値。</summary>
    private unsafe int DecodeTokens(int[] tokens, int posOffset, int seq, Func<int, bool> needLogits)
    {
        void* batchMem = NativeMemory.Alloc((nuint)Marshal.SizeOf<LlamaBatch>());
        void* tokMem = NativeMemory.Alloc((nuint)(tokens.Length * 4));
        void* posMem = NativeMemory.Alloc((nuint)(tokens.Length * 4));
        void* nseqMem = NativeMemory.Alloc((nuint)(tokens.Length * 4));
        void* seqPtrMem = NativeMemory.Alloc((nuint)(tokens.Length * 8));
        void* seqIdMem = NativeMemory.Alloc(4);
        void* logitsMem = NativeMemory.Alloc((nuint)tokens.Length);
        try
        {
            var tokPtr = (int*)tokMem;
            var posPtr = (int*)posMem;
            var nseqPtr = (int*)nseqMem;
            var seqPtrPtr = (int**)seqPtrMem;
            var logitsPtr = (sbyte*)logitsMem;
            *(int*)seqIdMem = seq;
            for (var i = 0; i < tokens.Length; i++)
            {
                tokPtr[i] = tokens[i];
                posPtr[i] = posOffset + i;
                nseqPtr[i] = 1;
                seqPtrPtr[i] = (int*)seqIdMem;
                logitsPtr[i] = needLogits(i) ? (sbyte)1 : (sbyte)0;
            }
            *(int*)batchMem = tokens.Length;
            *(IntPtr*)((byte*)batchMem + 8) = (IntPtr)tokMem;
            *(IntPtr*)((byte*)batchMem + 16) = IntPtr.Zero;
            *(IntPtr*)((byte*)batchMem + 24) = (IntPtr)posMem;
            *(IntPtr*)((byte*)batchMem + 32) = (IntPtr)nseqMem;
            *(IntPtr*)((byte*)batchMem + 40) = (IntPtr)seqPtrMem;
            *(IntPtr*)((byte*)batchMem + 48) = (IntPtr)logitsMem;
            return LlamaNative.llama_decode(_ctx, (IntPtr)batchMem);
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

    private static unsafe double LogProb(IntPtr logits, int token, int vocabSize)
    {
        // llama.cpp の logits を直接走査し、語彙分の配列コピーと配列割り当てを避ける。
        if (logits == IntPtr.Zero || (uint)token >= (uint)vocabSize) return double.NaN;
        var values = (float*)logits;
        float max = float.NegativeInfinity;
        for (var i = 0; i < vocabSize; i++) if (values[i] > max) max = values[i];
        double sum = 0;
        for (var i = 0; i < vocabSize; i++) sum += MathF.Exp(values[i] - max);
        return values[token] - max - Math.Log(sum);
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
        // 推論中の llama context/model を解放しないよう、処理ロックを先に取る。
        lock (_processGate)
        {
            lock (_gate)
            {
                _disposed = true;
                if (_ctx != IntPtr.Zero) { LlamaNative.llama_free(_ctx); _ctx = IntPtr.Zero; }
                if (_model != IntPtr.Zero) { LlamaNative.llama_model_free(_model); _model = IntPtr.Zero; }
                _loaded = false;
            }
        }
    }
}
