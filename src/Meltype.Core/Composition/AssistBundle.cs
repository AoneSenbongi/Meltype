// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Yukishiro

namespace Meltype.Composition;

internal static class AssistBundle
{
    // Meltype.exe からは AppContext.BaseDirectory がアプリのフォルダーになる。
    // TSF の試作ホスト (PowerShell に Meltype.Core.dll を読み込ませる) では PowerShell のフォルダーになるので、
    // 読み込まれている Meltype.Core.dll の隣をアプリのフォルダーとみなす。
    internal static string BaseDirectory => Path.GetDirectoryName(typeof(AssistBundle).Assembly.Location) is { Length: > 0 } dir
        ? dir
        : AppContext.BaseDirectory;

    internal static string ModelPath(string variable, string folderName, string? baseDirectory)
    {
        if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } configured) return configured;
        var folder = Path.Combine(baseDirectory ?? BaseDirectory, folderName);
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
