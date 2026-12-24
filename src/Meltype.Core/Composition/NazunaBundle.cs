// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

namespace Meltype.Composition;

/// <summary>
/// 配布物に同梱した Nazuna (llama.cpp の共有ライブラリと Nazuna のモデル) の場所。
/// アプリのフォルダーの <c>nazuna\</c> にあるものを使う。環境変数があればテスト用にそちらを優先する。
/// Meltype.exe だけで読み込むので、TSF の各アプリプロセスはこの場所を使わない。
/// </summary>
internal static class NazunaBundle
{
    /// <summary>同梱のフォルダーの名前 (アプリのフォルダーの中)。</summary>
    public const string FolderName = "nazuna";

    /// <summary>同梱の llama.cpp の共有ライブラリのファイル名。</summary>
    public static string LibraryFileName => OperatingSystem.IsWindows() ? "llama.dll" : OperatingSystem.IsMacOS() ? "libllama.dylib" : "libllama.so";

    /// <summary>同梱の llama.cpp の共有ライブラリの場所。環境変数 MELTYPE_NAZUNA_LIBRARY があればそちらを優先する (テスト用)。</summary>
    public static string LibraryPath(string? baseDirectory = null) =>
        Environment.GetEnvironmentVariable("MELTYPE_NAZUNA_LIBRARY") is { Length: > 0 } configured
            ? configured
            : Path.Combine(baseDirectory ?? AssistBundle.BaseDirectory, FolderName, LibraryFileName);

    /// <summary>
    /// モデルの場所。環境変数 MELTYPE_NAZUNA_MODEL があればそちら、無ければ同梱の nazuna\ にある .gguf
    /// (名前は見ない: 版とファイル名は native/nazuna/nazuna.env だけに書く)。
    /// </summary>
    public static string ModelPath(string? baseDirectory = null) =>
        AssistBundle.ModelPath("MELTYPE_NAZUNA_MODEL", FolderName, baseDirectory);
}
