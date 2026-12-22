using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Huewake;

/// Finds out whether a game is open. Only looks at window titles and program paths, never inside a game.
static class GameFinder
{
    static readonly string[] Folders = [@"\steamapps\common\", @"\epic games\", @"\riot games\", @"\xboxgames\", @"\fivem\"];
    static readonly string[] NotGames =
        ["launcher", "crash", "setup", "install", "redist", "webhelper", "riot client", "riotclient", "easyanticheat", "battleye",
         "robloxstudio", "wallpaper", "sourcesdk", "steamworks shared", "steamvr", "soundpad", "blender", "huewake"];

    /// Name of an open game's exe, or "" when none is open. Linked games always count.
    public static string Find(ICollection<string> linked)
    {
        var known = WindowsList();
        string found = "";
        var seen = new HashSet<uint>();
        EnumWindows((w, _) =>
        {
            if (!IsWindowVisible(w)) return true;
            GetWindowThreadProcessId(w, out uint pid);
            var path = PathOf(pid);
            var exe = Path.GetFileName(path);
            if (exe == "") return true;
            // Java runs many programs, so there the window title decides.
            bool hit = linked.Contains(exe) || (exe == "javaw.exe"
                ? Title(w).StartsWith("Minecraft", StringComparison.OrdinalIgnoreCase) && !Title(w).Contains("Launcher")
                : seen.Add(pid) && IsGame(path, known));
            if (hit) found = exe;
            return !hit;
        }, 0);
        return found;
    }

    public static bool IsGame(string path, ICollection<string> known)
    {
        path = path.ToLowerInvariant();
        if (NotGames.Any(path.Contains)) return false;
        return known.Contains(Path.GetFileName(path)) || Folders.Any(path.Contains);
    }

    /// Exe names Windows itself has recorded as games (used by its Game Bar).
    static HashSet<string> WindowsList()
    {
        var set = new HashSet<string>();
        using var root = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
        foreach (var name in root?.GetSubKeyNames() ?? [])
        {
            using var k = root!.OpenSubKey(name);
            if (k?.GetValue("MatchedExeFullPath") is string p && p != "") set.Add(Path.GetFileName(p).ToLowerInvariant());
        }
        set.Remove("javaw.exe");
        return set;
    }

    public static string ExeOf(IntPtr window)
    {
        if (window == 0) return "";
        GetWindowThreadProcessId(window, out uint pid);
        return Path.GetFileName(PathOf(pid));
    }

    static string PathOf(uint pid)
    {
        var p = OpenProcess(0x1000, false, pid);
        if (p == 0) return "";
        var sb = new StringBuilder(1024);
        int n = sb.Capacity;
        bool ok = QueryFullProcessImageName(p, 0, sb, ref n);
        CloseHandle(p);
        return ok ? sb.ToString().ToLowerInvariant() : "";
    }

    static string Title(IntPtr w)
    {
        var sb = new StringBuilder(256);
        GetWindowText(w, sb, sb.Capacity);
        return sb.ToString();
    }

    delegate bool EnumProc(IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, uint flags, StringBuilder name, ref int size);
}

static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        if (on) k.SetValue("Huewake", $"\"{Environment.ProcessPath}\" --background");
        else k.DeleteValue("Huewake", false);
    }

    /// Ticking the box also undoes a "Disabled" set for Huewake in Task Manager.
    public static void ClearBlock()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", true);
        k?.DeleteValue("Huewake", false);
    }
}
