// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

namespace Meltype.Composition;

/// <summary>
/// 配布物に同梱した Zenzai (llama-server と zenz のモデル) の場所。
/// アプリのフォルダーの <c>zenzai\</c> にあるものを使う。環境変数があればテスト用にそちらを優先する。
/// Meltype.exe だけで読み込むので、TSF の各アプリプロセスはこの場所を使わない。
/// </summary>
internal static class ZenzaiBundle
{
    /// <summary>同梱のフォルダーの名前 (アプリのフォルダーの中)。</summary>
    public const string FolderName = "zenzai";

    /// <summary>同梱の llama-server のファイル名。</summary>
    public static string ServerFileName => OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server";

    /// <summary>llama-server の場所。環境変数 MELTYPE_ZENZAI_SERVER があればそちらを優先する (テスト用)。</summary>
    public static string ServerPath(string? baseDirectory = null) =>
        Environment.GetEnvironmentVariable("MELTYPE_ZENZAI_SERVER") is { Length: > 0 } configured
            ? configured
            : Path.Combine(baseDirectory ?? AssistBundle.BaseDirectory, FolderName, ServerFileName);

    /// <summary>
    /// モデルの場所。環境変数 MELTYPE_ZENZAI_MODEL があればそちら、無ければ同梱の zenzai\ にある .gguf
    /// (名前は見ない: 版とファイル名は native/zenzai/zenzai.env だけに書く)。
    /// </summary>
    public static string ModelPath(string? baseDirectory = null) =>
        AssistBundle.ModelPath("MELTYPE_ZENZAI_MODEL", FolderName, baseDirectory);
}
