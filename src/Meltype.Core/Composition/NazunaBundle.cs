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

    // Meltype.exe からは AppContext.BaseDirectory がアプリのフォルダーになる。
    // TSF の試作ホスト (PowerShell に Meltype.Core.dll を読み込ませる) では PowerShell のフォルダーになるので、
    // 読み込まれている Meltype.Core.dll の隣をアプリのフォルダーとみなす。
    private static string BaseDirectory => Path.GetDirectoryName(typeof(NazunaBundle).Assembly.Location) is { Length: > 0 } dir
        ? dir
        : AppContext.BaseDirectory;

    /// <summary>同梱の llama.cpp の共有ライブラリの場所。環境変数 MELTYPE_NAZUNA_LIBRARY があればそちらを優先する (テスト用)。</summary>
    public static string LibraryPath(string? baseDirectory = null) =>
        Environment.GetEnvironmentVariable("MELTYPE_NAZUNA_LIBRARY") is { Length: > 0 } configured
            ? configured
            : Path.Combine(baseDirectory ?? BaseDirectory, FolderName, LibraryFileName);

    /// <summary>
    /// モデルの場所。環境変数 MELTYPE_NAZUNA_MODEL があればそちら、無ければ同梱の nazuna\ にある .gguf
    /// (名前は見ない: 版とファイル名は native/nazuna/nazuna.env だけに書く)。
    /// </summary>
    public static string ModelPath(string? baseDirectory = null)
    {
        if (Environment.GetEnvironmentVariable("MELTYPE_NAZUNA_MODEL") is { Length: > 0 } configured) return configured;
        var folder = Path.Combine(baseDirectory ?? BaseDirectory, FolderName);
        try
        {
            if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.gguf").Order(StringComparer.Ordinal).FirstOrDefault() is { } bundled) return bundled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return Path.Combine(folder, "model.gguf");
    }
}
