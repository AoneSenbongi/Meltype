// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
using System.Buffers;

namespace Meltype.Engine.Detection;

/// <summary>Finds words that stay exactly as typed, whatever is around them: /command, $skill, @file, URLs, paths, identifiers,
/// file names and :emoji_code:.</summary>
internal static class VerbatimWords
{
    /// <summary>The end of the verbatim word that begins at <paramref name="i"/>, or -1. A word ends at a space or at
    /// <paramref name="limit"/>, before what ends a sentence (memo.txt?).</summary>
    public static int EndOf(string raw, int i, int limit, DetectionOptions options)
    {
        if (!IsWordStart(raw, i)) return -1;
        int space = raw.IndexOf(' ', i, limit - i);
        int end = space < 0 ? limit : space;
        while (end > i && raw[end - 1] is '.' or ',' or '!' or '?') end--;
        return end - i >= 2 && IsVerbatim(raw.AsSpan(i, end - i), options) ? end : -1;
    }

    public static bool IsWordStart(string raw, int i) => i == 0 || raw[i - 1] == ' ';

    private static bool IsVerbatim(ReadOnlySpan<char> w, DetectionOptions options)
    {
        char c = w[0];
        // a stylized name: A$AP, T.M.R
        if (char.IsAsciiLetterUpper(c) && (w.IndexOf('$') > 0 || w.Length >= 5 && w[1] == '.' && w[3] == '.')
            && w.IndexOfAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ$.".AsSpan()) < 0) return true;
        if (options.CommandPrefixVerbatim && c is '/' or '$' && char.IsAsciiLetter(w[1])) return true;
        if (c == '/' && char.IsAsciiLetter(w[1]) && w[1..].Contains('/')) return true;
        if (options.AtSignVerbatim && c == '@' && (char.IsAsciiLetterOrDigit(w[1]) || w[1] is '.' or '/' or '_')) return true;
        if (c == ':' && IsEmojiCode(w)) return true;
        if (w.IndexOf("://") > 0 || w.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) return true;
        if (w.Contains('_')) return true;
        // C:\path, \\server, a\b\c, \frac: backslashes of paths and commands (not an escape inside text, not ¥ before a number)
        if (w.Contains('\\') && (w.Contains(':') || w.Count('\\') >= 2 || c == '\\' && char.IsAsciiLetter(w[1]))) return true;
        // a file name with more than letters (img-001a.png, test.spec.ts)
        int dot = w.LastIndexOf('.');
        return dot > 0 && char.IsAsciiLetter(w[dot - 1]) && w[..dot].IndexOfAnyExcept(s_letters) >= 0 && s_suffixes.GetAlternateLookup<ReadOnlySpan<char>>().Contains(w[(dot + 1)..]);
    }

    private static bool IsEmojiCode(ReadOnlySpan<char> w)
    {
        int close = w[1..].IndexOf(':') + 1;
        if (close < 2) return false;
        foreach (var ch in w[1..close]) if (!(char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or '+')) return false;
        return true;
    }

    /// <summary>The ends of what follows the period at <paramref name="dot"/> and is what a file name or a domain ends in.</summary>
    public static IEnumerable<int> EndsOfName(string raw, int dot, int limit)
    {
        for (int end = dot + 2; end <= limit && char.IsAsciiLetterOrDigit(raw[end - 1]); end++)
            if (s_suffixes.GetAlternateLookup<ReadOnlySpan<char>>().Contains(raw.AsSpan(dot + 1, end - dot - 1)) && (end == limit || !char.IsAsciiDigit(raw[end]))) yield return end;
    }

    /// <summary>A domain at <paramref name="i"/> whose end can be read as romaji (youtu.be): where its name is, and its end.</summary>
    public static (Range Name, int End)? RomajiDomain(string raw, int i, int limit)
    {
        if (!IsWordStart(raw, i)) return null;
        int end = i, dot = -1, name = i;
        for (; end < limit && (char.IsAsciiLetterOrDigit(raw[end]) || (raw[end] is '.' or '-') && end + 1 < limit && char.IsAsciiLetterOrDigit(raw[end + 1])); end++)
            if (raw[end] == '.') (name, dot) = (dot < 0 ? i : dot + 1, end);
        return dot - name >= 2 && s_romajiSuffixes.GetAlternateLookup<ReadOnlySpan<char>>().Contains(raw.AsSpan(dot + 1, end - dot - 1)) ? (name..dot, end) : null;
    }

    private static readonly SearchValues<char> s_letters = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ");

    /// <summary>What a file name or a domain ends in.</summary>
    private static readonly HashSet<string> s_suffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "com", "net", "org", "io", "dev", "app", "jp", "co", "ai", "me", "info", "edu", "gov", "us", "uk", "tv", "gg", "xyz",
        "txt", "md", "json", "yml", "yaml", "toml", "xml", "html", "htm", "css", "js", "ts", "tsx", "jsx", "cs", "py", "rs",
        "go", "java", "kt", "swift", "c", "h", "cpp", "hpp", "sh", "ps1", "bat", "exe", "dll", "so", "png", "jpg", "jpeg",
        "gif", "svg", "pdf", "zip", "gz", "csv", "log", "lock", "sln", "slnx", "csproj", "vue", "rb", "php", "sql", "ini", "cfg",
        "doc", "docx", "xls", "xlsx", "ppt", "pptx", "mp3", "mp4", "wav", "mov", "webp", "psd", "ttf", "otf", "tar", "apk", "iso", "msi",
        "env", "conf", "config", "bak", "tmp", "ipynb", "tex", "scss", "lua",
    };

    /// <summary>File names end in these too, but they can be read as kana: only right after an English word (Meltype.ann).</summary>
    public static bool IsKanaEnding(ReadOnlySpan<char> letters) => s_kanaEndings.GetAlternateLookup<ReadOnlySpan<char>>().Contains(letters);

    private static readonly HashSet<string> s_kanaEndings = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "ace", "ada", "ado", "ann", "ape", "ase", "dae", "di", "do", "fifo", "fon", "geo", "ifo", "ii", "ino", "ipa", "jade", "ko", "ma",
        "metadata", "midi", "mime", "mo", "mobi", "o", "oga", "ora", "oso", "otio", "po", "pyo", "ra", "re", "rego", "rei", "resi", "ru", "sami",
        "suo", "tese", "ufo",
    };

    private static readonly HashSet<string> s_romajiSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "be", "moe", "to", "fm", "ly", "gl", "tokyo", "osaka", "kyoto", "nagoya", "yokohama", "page", "blog", "site", "link",
        "online", "ac", "ne", "or", "ad", "ed", "gr", "lg",
    };
}
