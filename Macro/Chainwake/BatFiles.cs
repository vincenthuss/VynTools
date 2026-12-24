using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Chainwake;

public enum Kind { File, Folder, Missing, Registry, Link }

/// Something a bat file uses, and what is inside it.
public class Used(Kind kind, string path, string name)
{
    public Kind Kind => kind;
    public string Path => path;
    public string Name => name;
    public List<Used> Inside { get; } = [];
}

/// Reads a bat file, without running it, and finds what it uses.
/// Names that are only put together while it runs can't be found this way.
public class BatFiles
{
    const int Most = 500, Deepest = 6;
    readonly string home;
    readonly HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
    readonly List<Used> links = [], keys = [];
    int count;

    BatFiles(string file) => home = Path.GetDirectoryName(Path.GetFullPath(file))!;

    public static List<Used> Of(string file)
    {
        var x = new BatFiles(file);
        x.seen.Add(Path.GetFullPath(file));
        var found = x.Scan(file, 0);
        return [.. found, .. x.keys, .. x.links];
    }

    static readonly Regex set = new(@"^\s*@?\s*set\s+""?(?<n>[^/=""\s][^=""]*)=(?<v>[^""]*)""?\s*$", RegexOptions.IgnoreCase);
    static readonly Regex skip = new(@"^\s*@?\s*(::|rem\b|title\b|:[^:])", RegexOptions.IgnoreCase);
    static readonly Regex echo = new(@"^\s*@?\s*echo\b[^>|&]*", RegexOptions.IgnoreCase);
    static readonly Regex link = new(@"https?://[^\s""'<>|)^]+", RegexOptions.IgnoreCase);
    static readonly Regex key = new(@"\bHK(LM|CU|CR|U|CC|EY_[A-Z_]+)\\[^""\r\n>|&]*?(?=""|\s+/|\s*$|\s*[>|&])", RegexOptions.IgnoreCase);
    static readonly Regex word = new(@"""(?<w>[^""]+)""|(?<w>[^\s"",;=()<>|&]+)");

    List<Used> Scan(string file, int depth)
    {
        var found = new List<Used>();
        if (depth > Deepest) return found;
        string text;
        try { if (new FileInfo(file).Length > 4_000_000) return found; text = File.ReadAllText(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return found; }
        var dir = Path.GetDirectoryName(file)!;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (skip.IsMatch(line)) continue;
            line = Fill(echo.Replace(line, ""), file, dir, values);
            foreach (Match m in link.Matches(line)) Once(links, Kind.Link, m.Value.TrimEnd('.', ','));
            foreach (Match m in key.Matches(line)) if (!m.Value.Contains('%')) Once(keys, Kind.Registry, m.Value.TrimEnd('\\', ' '));
            if (set.Match(line) is { Success: true } s) values[s.Groups["n"].Value.Trim()] = s.Groups["v"].Value;
            line = key.Replace(link.Replace(line, " "), " ");
            foreach (Match m in word.Matches(line)) if (Find(m.Groups["w"].Value.Trim(), dir, depth) is { } u) found.Add(u);
        }
        return found;
    }

    void Once(List<Used> list, Kind kind, string what) { if (seen.Add(what)) list.Add(new(kind, what, what)); }

    /// Puts in the values that are known without running the bat.
    static string Fill(string line, string file, string dir, Dictionary<string, string> values)
    {
        line = Regex.Replace(line, @"%~dp0\\?|%cd%\\|\$PSScriptRoot\\?", _ => dir.TrimEnd('\\') + "\\", RegexOptions.IgnoreCase);
        line = Regex.Replace(line, "%~f0|%~0|%0", _ => file, RegexOptions.IgnoreCase);
        return Regex.Replace(line, "(?<!%)%(?<n>[^%~*:\"\\s][^%:\"\\s]*)%|!(?<n>[^!:\\s]+)!", m =>
            values.TryGetValue(m.Groups["n"].Value, out var v) ? v : Environment.GetEnvironmentVariable(m.Groups["n"].Value) ?? m.Value);
    }

    Used? Find(string w, string dir, int depth)
    {
        // "scripts\*.bat" and "scripts\%%F" use the folder.
        int open = w.IndexOfAny(['%', '!', '*', '?']);
        if (open >= 0) w = w[..(w.LastIndexOf('\\', Math.Max(0, open - 1)) + 1)];
        if (w.Length is 0 or > 250 || w[0] is '/' or '-' || w.StartsWith(@"\\") || w.Trim('.', '\\') == "") return null;
        string path;
        try { path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(dir, w))); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        if (path.StartsWith(@"\\")) return null; // nul, con and network places
        if (File.Exists(path)) return AddFile(path, depth);
        if (Directory.Exists(path))
            return path.Length <= 3 || Holds(path, home) ? null : AddFolder(path, depth);
        // Not there: worth showing when it clearly is a file next to the bat.
        return open < 0 && w.Contains('\\') && Path.HasExtension(path) && Holds(home, path) && seen.Add(path) ? new(Kind.Missing, path, Short(path)) : null;
    }

    /// True when path is the folder itself or somewhere inside it.
    static bool Holds(string folder, string path) => (path + "\\").StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    string Short(string path) => Holds(home, path) ? Path.GetRelativePath(home, path) : path;

    Used? AddFile(string path, int depth, bool nameOnly = false)
    {
        if (count >= Most || !seen.Add(path)) return null;
        count++;
        var u = new Used(Kind.File, path, nameOnly ? Path.GetFileName(path) : Short(path));
        if (Runner.Is(path, ".bat", ".cmd", ".ps1")) u.Inside.AddRange(Scan(path, depth + 1));
        // A program in its own folder usually reads the files next to it.
        if (!nameOnly && Runner.Is(path, ".exe") && Path.GetDirectoryName(path) is { } dir && dir.Length > home.Length && Holds(home, dir))
            try { foreach (var f in Directory.GetFiles(dir).Order(StringComparer.OrdinalIgnoreCase)) if (AddFile(f, depth + 1, true) is { } x) u.Inside.Add(x); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return u;
    }

    Used? AddFolder(string path, int depth, bool nameOnly = false)
    {
        if (count >= Most || !seen.Add(path)) return null;
        count++;
        var u = new Used(Kind.Folder, path, nameOnly ? Path.GetFileName(path) : Short(path));
        if (depth >= Deepest || !Holds(home, path)) return u; // big folders of Windows are only named
        try
        {
            foreach (var d in Directory.GetDirectories(path).Order(StringComparer.OrdinalIgnoreCase))
                if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0 && AddFolder(d, depth + 1, true) is { } x) u.Inside.Add(x);
            foreach (var f in Directory.GetFiles(path).Order(StringComparer.OrdinalIgnoreCase))
                if (AddFile(f, depth + 1, true) is { } x) u.Inside.Add(x);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return u;
    }

    // ---- looking inside ----
    /// What to show for something that was clicked. Only reads, never starts or changes anything.
    public static string Look(Used u)
    {
        try
        {
            if (u.Kind == Kind.Registry) return LookRegistry(u.Path);
            if (u.Kind == Kind.Missing) return "This file is not there. The bat may create it while it runs.";
            var f = new FileInfo(u.Path);
            using var s = new FileStream(u.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[Math.Min(s.Length, 300_000)];
            int n = s.ReadAtLeast(bytes, bytes.Length, false);
            bool wide = n >= 2 && (bytes[0], bytes[1]) is (0xFF, 0xFE) or (0xFE, 0xFF);
            if (!wide && Array.IndexOf(bytes, (byte)0, 0, n) >= 0)
                return $"This is not a text file.\r\n\r\nSize: {f.Length:N0} bytes\r\nChanged: {f.LastWriteTime:g}" + (System.Diagnostics.FileVersionInfo.GetVersionInfo(u.Path) is { FileDescription: { Length: > 0 } d } v ? $"\r\nDescription: {d}\r\nCompany: {v.CompanyName}\r\nVersion: {v.FileVersion}" : "");
            using var r = new StreamReader(new MemoryStream(bytes, 0, n), Encoding.UTF8, true);
            return r.ReadToEnd() is { Length: > 0 } t ? t + (s.Length > n ? "\r\n\r\n(The rest is not shown.)" : "") : "This file is empty.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return "Can't be read. " + e.Message; }
    }

    static string LookRegistry(string path)
    {
        int at = path.IndexOf('\\');
        RegistryHive? hive = path[..at].ToUpperInvariant() switch
        {
            "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine, "HKCU" or "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
            "HKCR" or "HKEY_CLASSES_ROOT" => RegistryHive.ClassesRoot, "HKU" or "HKEY_USERS" => RegistryHive.Users,
            "HKCC" or "HKEY_CURRENT_CONFIG" => RegistryHive.CurrentConfig, _ => null
        };
        if (hive == null) return "Unknown registry key.";
        using var root = RegistryKey.OpenBaseKey(hive.Value, RegistryView.Registry64);
        using var k = root.OpenSubKey(path[(at + 1)..]);
        if (k == null) return "This registry key is not there.";
        string Say(object? v) => v switch { byte[] b => Convert.ToHexString(b.AsSpan(0, Math.Min(b.Length, 64))) + (b.Length > 64 ? "..." : ""), string[] a => string.Join(", ", a), _ => v?.ToString() ?? "" };
        var lines = k.GetValueNames().Order().Select(n => $"{(n == "" ? "(Default)" : n)} = {Say(k.GetValue(n))}").Concat(k.GetSubKeyNames().Take(200).Select(n => "[" + n + "]")).ToList();
        return "Values right now:\r\n\r\n" + (lines.Count == 0 ? "(none)" : string.Join("\r\n", lines));
    }
}
