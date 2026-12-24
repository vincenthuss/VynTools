using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace Chainwake;

/// The "scripts" and "tools" folders next to a bat file. The bat runs what is in them in name order.
/// In "scripts" the names carry the order: 01-, 02-, 03-. Tools keep their names, because a renamed program may no longer find its own files.
public static class ScriptFolder
{
    /// The folders that belong to a bat file, in the order they run.
    public static List<(string Folder, bool Tools)> Of(string file)
    {
        var found = new List<(string, bool)>();
        if (!Runner.Is(file, ".bat", ".cmd") || Path.GetDirectoryName(file) is not { Length: > 0 } dir) return found;
        string scripts = Path.Combine(dir, "scripts"), tools = Path.Combine(dir, "tools");
        if (Directory.Exists(scripts)) found.Add((scripts, false));
        if (Directory.Exists(tools) && Mentions(file, "tools")) found.Add((tools, true));
        return found;
    }

    /// Many folders are called "tools", so it only counts when the bat uses it.
    static bool Mentions(string file, string word)
    {
        try { return Regex.IsMatch(File.ReadAllText(file), $"(?<![a-z]){word}(?![a-z])", RegexOptions.IgnoreCase); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool Fits(string file) => Runner.Is(file, ".bat", ".cmd", ".ps1") && File.Exists(file);

    public static List<string> List(string? folder)
    {
        try { return folder == null ? [] : [.. Directory.GetFiles(folder).Where(Fits).Select(f => Path.GetFileName(f)).Order(StringComparer.OrdinalIgnoreCase)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static bool Starts(string name) => Runner.Is(name, ".bat", ".cmd", ".ps1", ".exe");

    /// Everything in a tools folder: first what the bat starts, then the files that belong to it, like .json or .sys.
    public static List<string> ListTools(string folder)
    {
        try { return [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).OrderBy(n => !Starts(n)).ThenBy(n => n, StringComparer.OrdinalIgnoreCase)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// Copies files into a tools folder under their own names. Never overwrites one.
    public static void AddTools(string folder, IEnumerable<string> files)
    {
        var copies = files.Where(File.Exists).Select(f => (From: Path.GetFullPath(f), To: Path.GetFullPath(Path.Combine(folder, Path.GetFileName(f)))))
            .Where(x => !x.From.Equals(x.To, StringComparison.OrdinalIgnoreCase)).ToList();
        if (copies.Where(x => File.Exists(x.To)).Select(x => Path.GetFileName(x.To)).ToList() is { Count: > 0 } taken)
            throw new IOException("Already in there: " + string.Join(", ", taken));
        foreach (var x in copies) File.Copy(x.From, x.To);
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

/// One of the folders of a bat file, as shown under its step.
public class Section(string folder, bool tools) : INotifyPropertyChanged
{
    bool over;
    public string Folder => folder;
    public bool Tools => tools;
    public string Title => tools ? "Tools" : "Scripts";
    public string DropText => tools ? "Drop tools and their files here" : "Drop scripts here for this bat to run";
    public string Hint => tools ? "Files are copied into the tools folder next to this bat file and keep their names. The bat starts the programs and scripts in name order."
        : "Scripts are copied into the scripts folder next to this bat file. The bat runs them from top to bottom.";
    public IReadOnlyList<Inner> Inside { get; private set; } = [];
    public bool Over { get => over; set { if (over != value) { over = value; Tell(nameof(Over)); } } } // files are held over it

    public bool Fits(string file) => tools ? File.Exists(file) : ScriptFolder.Fits(file);
    public void Add(IEnumerable<string> files) { if (tools) ScriptFolder.AddTools(folder, files); else ScriptFolder.Add(folder, files); }
    public void Read()
    {
        var names = tools ? ScriptFolder.ListTools(folder) : ScriptFolder.List(folder);
        if (names.SequenceEqual(Inside.Select(x => x.Name))) return;
        Inside = [.. names.Select((n, i) => new Inner(this, n, i == 0, i == names.Count - 1))];
        Tell(nameof(Inside));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void Tell(string what) => PropertyChanged?.Invoke(this, new(what));
}

/// One file inside a bat's folder.
public record Inner(Section Owner, string Name, bool First, bool Last)
{
    public bool Helper => Owner.Tools && !ScriptFolder.Starts(Name);
    public string? Note => Helper ? "The bat does not start this file. It is there for the tools." : null;
}
