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

/// Starts Huewake with a Windows task, because Windows lets normal startup programs wait about 10 seconds after signing in.
/// The normal startup list is only used when the task cannot be made.
static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Blocked = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string TaskPath = @"\VynTools\Huewake";
    static readonly object one = new();

    public static void Set(bool on)
    {
        lock (one)
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            bool task = false;
            // Turned off in Task Manager: stay in that list, so it stays off.
            if (!on || !IsBlocked())
                try { task = SetTask(on); }
                catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException
                    or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
            if (on && !task) k.SetValue("Huewake", $"\"{Environment.ProcessPath}\" --background");
            else k.DeleteValue("Huewake", false);
        }
    }

    static bool IsBlocked()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Blocked);
        return k?.GetValue("Huewake") is byte[] { Length: > 0 } b && (b[0] & 1) == 1;
    }

    static bool SetTask(bool on)
    {
        if (Type.GetTypeFromProgID("Schedule.Service") is not { } type) return false;
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        dynamic root = service.GetFolder(@"\");
        dynamic? old = null;
        try { old = root.GetTask(TaskPath); }
        catch (Exception e) when (e is IOException or System.Runtime.InteropServices.COMException) { } // there is none yet
        if (!on)
        {
            if (old != null) root.DeleteTask(TaskPath, 0);
            return true;
        }
        string exe = Environment.ProcessPath!;
        if (old != null && ((string)old!.Xml).Contains($"<Command>{System.Security.SecurityElement.Escape(exe)}</Command>")) return true;
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        // Priority 4 is normal. Tasks get a low one by default, also for reading from the disk.
        root.RegisterTask(TaskPath, $"""
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Starts Huewake when you sign in.</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{me}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Me"><UserId>{me}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Me"><Exec><Command>{System.Security.SecurityElement.Escape(exe)}</Command><Arguments>--background</Arguments></Exec></Actions>
            </Task>
            """, 6, null, null, 3, null);
        return true;
    }

    /// Ticking the box also undoes a "Disabled" set for Huewake in Task Manager.
    public static void ClearBlock()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Blocked, true);
        k?.DeleteValue("Huewake", false);
    }
}
