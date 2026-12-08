// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

using System.Runtime.InteropServices;

namespace Meltype.Composition;

/// <summary>
/// llama.cpp の C API (llama.h) への P/Invoke。Nazuna の候補スコア (各トークン位置の logits) を取るために使う。
/// llama-server の HTTP では生成トークン分の確率しか返らず、候補文字列自体の尤度が取れないため、共有ライブラリを直接呼ぶ。
/// struct は llama.cpp b11719 の llama.h に合わせた mirror (x64: model_params 80 バイト / context_params 160 バイト / batch 56 バイト)。
/// llama.cpp の版を上げるときは llama.h と突き合わせて直すこと (ずれていると、サイズの確認なしに落ちる)。
/// batch は値渡しのマーシャリングで n_tokens が 0 になることがあるため、ポインタで渡す (llama_decode の宣言もポインタ形)。
/// </summary>
internal static partial class LlamaNative
{
    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void llama_backend_init();

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern LlamaModelParams llama_model_default_params();

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr llama_model_load_from_file(byte[] path, LlamaModelParams p);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern LlamaContextParams llama_context_default_params();

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr llama_init_from_model(IntPtr model, LlamaContextParams p);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr llama_model_get_vocab(IntPtr model);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int llama_vocab_bos(IntPtr vocab);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int llama_vocab_eos(IntPtr vocab);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int llama_vocab_n_tokens(IntPtr vocab);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int llama_tokenize(IntPtr vocab, byte[] text, int text_len, int[] tokens, int n_tokens_max, bool add_special, bool parse_special);

    // batch はポインタで渡す (値渡し struct のマーシャリングで n_tokens が 0 になる問題を避けるため)
    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int llama_decode(IntPtr ctx, IntPtr batch);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr llama_get_logits_ith(IntPtr ctx, int i);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr llama_get_memory(IntPtr ctx);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void llama_memory_clear(IntPtr mem, bool data);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void llama_memory_seq_rm(IntPtr mem, int seq_id, int p0, int p1);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr llama_vocab_get_text(IntPtr vocab, int token);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void llama_free(IntPtr ctx);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void llama_model_free(IntPtr model);

    [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void llama_backend_free();

    // ggml.dll の関数。バックエンド DLL (ggml-cpu-*.dll) を指定フォルダーから読み込む
    [DllImport("ggml.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void ggml_backend_load_all_from_path(byte[] dir_path);
}

[StructLayout(LayoutKind.Sequential)]
internal struct LlamaModelParams
{
    public IntPtr devices;
    public IntPtr tensor_buft_overrides;
    public int n_gpu_layers;
    public int split_mode;
    public int load_mode;
    public int lazy_mode;
    public int main_gpu;
    public IntPtr tensor_split;
    public IntPtr progress_callback;
    public IntPtr progress_callback_user_data;
    public IntPtr kv_overrides;
    public byte vocab_only;
    public byte check_tensors;
    public byte use_extra_bufts;
    public byte no_host;
    public byte no_alloc;
    public byte load_mtp;
}

[StructLayout(LayoutKind.Sequential)]
internal struct LlamaContextParams
{
    public uint n_ctx;
    public uint n_batch;
    public uint n_ubatch;
    public uint n_seq_max;
    public uint n_rs_seq;
    public uint n_outputs_max;
    public uint n_outputs_max_per_seq;
    public int n_threads;
    public int n_threads_batch;
    public int ctx_type;
    public int rope_scaling_type;
    public int pooling_type;
    public int attention_type;
    public int flash_attn_type;
    public float rope_freq_base;
    public float rope_freq_scale;
    public float yarn_ext_factor;
    public float yarn_attn_factor;
    public uint yarn_orig_ctx;
    public float defrag_thold;
    public IntPtr cb_eval;
    public IntPtr cb_eval_user_data;
    public int type_k;
    public int type_v;
    public nuint moe_cache_size;
    public IntPtr abort_callback;
    public IntPtr abort_callback_data;
    public byte embeddings;
    public byte offload_kqv;
    public byte no_perf;
    public byte op_offload;
    public byte swa_full;
    public byte kv_unified;
    public IntPtr samplers;
    public nuint n_samplers;
    public IntPtr ctx_other;
}

[StructLayout(LayoutKind.Sequential)]
internal struct LlamaBatch
{
    public int n_tokens;
    public IntPtr token;
    public IntPtr embd;
    public IntPtr pos;
    public IntPtr n_seq_id;
    public IntPtr seq_id;
    public IntPtr logits;
}
