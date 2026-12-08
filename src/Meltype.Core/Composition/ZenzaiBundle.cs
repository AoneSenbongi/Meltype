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

    // Meltype.exe からは AppContext.BaseDirectory がアプリのフォルダーになる。
    // TSF の試作ホスト (PowerShell に Meltype.Core.dll を読み込ませる) では PowerShell のフォルダーになるので、
    // 読み込まれている Meltype.Core.dll の隣をアプリのフォルダーとみなす。
    private static string BaseDirectory => Path.GetDirectoryName(typeof(ZenzaiBundle).Assembly.Location) is { Length: > 0 } dir
        ? dir
        : AppContext.BaseDirectory;

    /// <summary>llama-server の場所。環境変数 MELTYPE_ZENZAI_SERVER があればそちらを優先する (テスト用)。</summary>
    public static string ServerPath(string? baseDirectory = null) =>
        Environment.GetEnvironmentVariable("MELTYPE_ZENZAI_SERVER") is { Length: > 0 } configured
            ? configured
            : Path.Combine(baseDirectory ?? BaseDirectory, FolderName, ServerFileName);

    /// <summary>
    /// モデルの場所。環境変数 MELTYPE_ZENZAI_MODEL があればそちら、無ければ同梱の zenzai\ にある .gguf
    /// (名前は見ない: 版とファイル名は native/zenzai/zenzai.env だけに書く)。
    /// </summary>
    public static string ModelPath(string? baseDirectory = null)
    {
        if (Environment.GetEnvironmentVariable("MELTYPE_ZENZAI_MODEL") is { Length: > 0 } configured) return configured;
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
