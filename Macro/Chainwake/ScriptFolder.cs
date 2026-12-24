using System.IO;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace Chainwake;

/// The "scripts" folder next to a bat file. The bat runs what is in it in name order, so the names carry the order: 01-, 02-, 03-.
public static class ScriptFolder
{
    /// The folder that belongs to a bat file, or null when it has none.
    public static string? Of(string file)
    {
        if (!Runner.Is(file, ".bat", ".cmd") || Path.GetDirectoryName(file) is not { Length: > 0 } dir) return null;
        var folder = Path.Combine(dir, "scripts");
        return Directory.Exists(folder) ? folder : null;
    }

    public static bool Fits(string file) => Runner.Is(file, ".bat", ".cmd", ".ps1") && File.Exists(file);

    public static List<string> List(string? folder)
    {
        try { return folder == null ? [] : [.. Directory.GetFiles(folder).Where(Fits).Select(f => Path.GetFileName(f)).Order(StringComparer.OrdinalIgnoreCase)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// Copies scripts in behind the ones already there. The originals stay where they are.
    public static void Add(string folder, IEnumerable<string> files)
    {
        var names = Number(folder, List(folder));
        foreach (var f in files.Where(Fits))
        {
            if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(f)), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)) continue;
            // A free name first, so nothing in the folder is ever overwritten; Number then gives it its place.
            var name = $"new-{Guid.NewGuid():N}-{Path.GetFileName(f)}";
            File.Copy(f, Path.Combine(folder, name));
            names.Add(name);
        }
        Number(folder, names);
    }

    public static void Move(string folder, string name, int by)
    {
        var names = List(folder);
        int at = names.IndexOf(name);
        if (at < 0 || at + by < 0 || at + by >= names.Count) return;
        names.RemoveAt(at);
        names.Insert(at + by, name);
        Number(folder, names);
    }

    public static void Remove(string folder, string name) =>
        FileSystem.DeleteFile(Path.Combine(folder, name), UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);

    /// Renames the files so that name order is the given order. Puts every name back if one can't be changed.
    static List<string> Number(string folder, List<string> names)
    {
        int digits = Math.Max(2, names.Count.ToString().Length);
        var wanted = names.Select((n, i) => (i + 1).ToString("D" + digits) + "-" + Regex.Replace(n, @"^(new-[0-9a-f]{32}-)?(\d+-)?(?=[^.])", "")).ToList();
        var done = new List<(string From, string To)>();
        void Rename(string from, string to) { File.Move(Path.Combine(folder, from), Path.Combine(folder, to)); done.Add((from, to)); }
        try
        {
            // Through names nobody uses, because the new name of one file can be the old name of another.
            var steps = Enumerable.Range(0, names.Count).Where(i => names[i] != wanted[i]).Select(i => (Old: names[i], Between: $"{Guid.NewGuid():N}.tmp", New: wanted[i])).ToList();
            foreach (var x in steps) Rename(x.Old, x.Between);
            foreach (var x in steps) Rename(x.Between, x.New);
        }
        catch
        {
            for (int i = done.Count - 1; i >= 0; i--)
                try { File.Move(Path.Combine(folder, done[i].To), Path.Combine(folder, done[i].From)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
        return wanted;
    }
}

/// One script inside a bat's folder, as shown under its step.
public record Inner(Step Owner, string Name, bool First, bool Last);
