using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Chainwake;

/// What a bat file is waiting for.
/// Pause is the bat's own "press any key". AnyKey is a countdown or a program that takes single keys.
public enum Wants { Nothing, Line, Key, AnyKey, Pause }

/// What the console shows right now.
public record Shot(string Text, int Width, Wants Wants, IReadOnlyList<Choice> Choices)
{
    public string Question => Text[(Text.LastIndexOf('\n') + 1)..];
}

/// One thing to click: what it says and what it types.
public record Choice(string Key, string Label);

/// Runs a bat file in a real console that nobody sees, reads its screen and types into it.
/// A real one, because choice, timeout, pause and cls don't work through pipes.
/// A program can only be attached to one console, so only one of these can exist at a time.
public sealed class BatConsole : IDisposable
{
    static BatConsole? current;
    static readonly CtrlHandler ignore = _ => true; // a Ctrl+C in that console must not close Chainwake
    readonly Process bat;
    readonly Stopwatch quiet = Stopwatch.StartNew();
    string last = "\0";
    bool answered; // nothing to click until the bat reacts to the last answer
    bool closed;

    public bool Ended => bat.HasExited;
    public int ExitCode => bat.ExitCode;

    public BatConsole(string file)
    {
        if (current != null) throw new InvalidOperationException("Another bat file is still running.");
        // A hidden helper brings the console. Chainwake joins it before the bat starts, so not a single line gets lost.
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        using (var helper = Launch(cmd, "/d /c pause >nul", Environment.SystemDirectory, 0x10, 0, 0)) // 0x10: new console
        {
            try
            {
                var wait = Stopwatch.StartNew();
                while (!AttachConsole((uint)helper.Id))
                {
                    if (wait.ElapsedMilliseconds > 5000) throw new Win32Exception();
                    Thread.Sleep(15);
                }
            }
            finally { helper.Kill(); helper.WaitForExit(); }
        }
        SetConsoleCtrlHandler(ignore, true);
        nint input = 0, output = 0;
        try
        {
            (input, output) = (Open("CONIN$"), Open("CONOUT$"));
            bat = Launch(cmd, $"/c \"\"{file}\"\"", Path.GetDirectoryName(file) ?? "", 0, input, output);
            current = this;
        }
        catch { FreeConsole(); throw; }
        finally { Close(input); Close(output); }
    }

    /// The screen as text, and what can be clicked on it.
    public Shot Read()
    {
        nint output = Open("CONOUT$"), input = Open("CONIN$");
        try
        {
            if (!GetConsoleScreenBufferInfo(output, out var info)) throw new Win32Exception();
            int width = info.Size.X, end = Math.Max(info.Cursor.Y, info.Bottom), start = Math.Max(0, end - 1500);
            var rows = new List<string>();
            const int step = 20;
            var chars = new char[width * step];
            for (int y = start; y <= end; y += step)
            {
                int n = Math.Min(step, end - y + 1);
                if (!ReadConsoleOutputCharacterW(output, chars, (uint)(width * n), new Coord { Y = (short)y }, out uint got)) break;
                for (int i = 0; i < n && (i + 1) * width <= got; i++) rows.Add(new string(chars, i * width, width).Replace('\0', ' ').TrimEnd());
            }
            while (rows.Count > 0 && rows[^1] == "") rows.RemoveAt(rows.Count - 1);
            var text = string.Join("\r\n", rows);
            if (text != last) { last = text; quiet.Restart(); answered = false; }
            // A bat that clears the screen and shows the same menu again looks as if nothing happened.
            else if (answered && quiet.ElapsedMilliseconds > 1000 && GetNumberOfConsoleInputEvents(input, out uint waiting) && waiting == 0) answered = false;
            GetConsoleMode(input, out uint mode);
            var wants = Ended || answered ? Wants.Nothing : Asks(mode, info.Cursor.X, rows);
            return new(text, width, wants, wants == Wants.Nothing ? [] : Choices(rows, wants));
        }
        finally { Close(input); Close(output); }
    }

    Wants Asks(uint mode, int cursor, List<string> rows)
    {
        if (quiet.ElapsedMilliseconds < 150) return Wants.Nothing; // still writing
        var running = Others().Select(NameOf).ToList();
        bool Is(string name) => running.Contains(name, StringComparer.OrdinalIgnoreCase);
        if (Is("choice")) return Wants.Key;
        if (Is("timeout")) return rows.Count > 0 && rows[^1].Contains("CTRL+C", StringComparison.OrdinalIgnoreCase) ? Wants.Nothing : Wants.AnyKey;
        // "set /p" can't be told from a bat that is busy, so a quiet screen that ends in a question has to do.
        bool onlyCmd = running.All(n => n.Equals("cmd", StringComparison.OrdinalIgnoreCase));
        if ((mode & 2) == 0) return onlyCmd ? Wants.Pause : Wants.AnyKey; // not reading whole lines
        if (quiet.ElapsedMilliseconds < (onlyCmd ? 350 : 1000)) return Wants.Nothing;
        return cursor > 0 || onlyCmd && Menu(rows).Count > 0 ? Wants.Line : Wants.Nothing;
    }

    // ---- finding the things to click ----
    static readonly Regex item = new(@"(?:^\s*|\s{2,}|[|\u2551\u2502]\s*)(?:[\[(]\s*(?<k>\d{1,3}|[A-Za-z])\s*[\])]\s*[-.:=>]*|(?<k>\d{1,3})\s*(?:[.):=>]|-+>?)(?![\\/\d])|(?<k>[A-Za-z])\s*(?:[.)=>]|\s-+>?)(?=\s))\s*(?<t>[^\s|\u2551\u2502].*?)(?=\s{2,}|\s*[|\u2551\u2502]|$)");
    static readonly Regex allowed = new(@"\[(?<k>\w(?:,\w)*)\]\?\s*$");
    static readonly Regex yesNo = new(@"[\[(]\s*(?<y>[YyJj])\w*\s*[/,|]\s*(?<n>[Nn])\w*\s*[\])]");

    public static IReadOnlyList<Choice> Choices(IReadOnlyList<string> rows, Wants wants)
    {
        if (wants is Wants.AnyKey or Wants.Pause) return [new(" ", "Continue")];
        var question = rows.LastOrDefault(r => r != "") ?? "";
        if (wants == Wants.Key && allowed.Match(question) is { Success: true } m)
        {
            // choice lists the keys it takes. The menu above says what they mean.
            var menu = Menu(rows);
            return [.. m.Groups["k"].Value.Split(',').Select(k => menu.Find(c => c.Key.Equals(k, StringComparison.OrdinalIgnoreCase)) ?? new(k, YesNo(k)))];
        }
        if (yesNo.Match(question) is { Success: true } q) return [new(q.Groups["y"].Value, "Yes"), new(q.Groups["n"].Value, "No")];
        return wants == Wants.Key ? [.. Menu(rows).Where(c => c.Key.Length == 1)] : Menu(rows);
    }
    static string YesNo(string k) => k.ToUpperInvariant() switch { "Y" or "J" => "Yes", "N" => "No", _ => "" };

    /// The lowest menu on the screen: "[1] Start", "2. Stop", "X) Exit". An older one above it doesn't count.
    static List<Choice> Menu(IReadOnlyList<string> rows)
    {
        var found = new List<Choice>();
        int gap = 0, lowest = int.MaxValue;
        for (int i = rows.Count - 1; i >= 0 && gap < 8; i--)
        {
            var here = item.Matches(rows[i]).Select(x => new Choice(x.Groups["k"].Value, x.Groups["t"].Value.Trim())).ToList();
            if (here.Count == 0) { gap++; continue; }
            if (here.Exists(h => found.Exists(f => f.Key.Equals(h.Key, StringComparison.OrdinalIgnoreCase)))) break;
            // Going up, the numbers must get smaller. Only "0. Back" often stands at the end.
            if (int.TryParse(here[0].Key, out int first) && first > 0)
            {
                if (first > lowest) break;
                lowest = first;
            }
            found.InsertRange(0, here);
            gap = 0;
        }
        return found;
    }

    // ---- answering ----
    public void Answer(string text, bool enter)
    {
        if (enter) text += "\r";
        var keys = new List<Input>();
        foreach (char c in text)
            foreach (int down in new[] { 1, 0 })
                keys.Add(new Input { Type = 1, Down = down, Repeat = 1, Key = (ushort)(VkKeyScanW(c) & 0xFF), Char = c });
        nint input = Open("CONIN$");
        try { if (!WriteConsoleInputW(input, [.. keys], (uint)keys.Count, out _)) throw new Win32Exception(); }
        finally { Close(input); }
        answered = true;
        quiet.Restart();
    }

    /// Ends everything that runs in the console. Windows programs the bat has opened stay open.
    public void Stop()
    {
        for (int tries = 0; tries < 5 && !closed; tries++)
        {
            var list = Others();
            if (list.Count == 0) break;
            foreach (int id in list)
                try { using var p = Process.GetProcessById(id); p.Kill(); p.WaitForExit(1000); }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
        }
    }

    static List<int> Others()
    {
        var ids = new uint[256];
        uint n = GetConsoleProcessList(ids, (uint)ids.Length);
        return [.. ids.Take((int)Math.Min(n, ids.Length)).Select(x => (int)x).Where(x => x != Environment.ProcessId)];
    }

    static string NameOf(int id)
    {
        try { using var p = Process.GetProcessById(id); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return "cmd"; } // just ended
    }

    public void Dispose()
    {
        if (closed) return;
        if (!Ended) Stop();
        closed = true;
        FreeConsole();
        bat.Dispose();
        current = null;
    }

    // ---- Windows ----
    static Process Launch(string exe, string args, string folder, uint flags, nint input, nint output)
    {
        var start = new Startup { Size = Marshal.SizeOf<Startup>(), Flags = 1 }; // 1: use Show, which stays 0 (hidden)
        if (input != 0) (start.Flags, start.Input, start.Output, start.Error) = (0x100, input, output, output);
        if (!CreateProcessW(exe, new StringBuilder($"\"{exe}\" {args}"), 0, 0, input != 0, flags, 0, folder == "" ? null : folder, ref start, out var made)) throw new Win32Exception();
        try { var p = Process.GetProcessById(made.Id); _ = p.SafeHandle; return p; } // the open handle keeps the exit code
        finally { Close(made.Thread); Close(made.Process); }
    }

    static nint Open(string name)
    {
        var security = new Security { Size = Marshal.SizeOf<Security>(), Inherit = 1 };
        nint h = CreateFileW(name, 0xC0000000, 3, ref security, 3, 0, 0);
        return h == -1 ? throw new Win32Exception() : h;
    }
    static void Close(nint h) { if (h is not 0 and not -1) CloseHandle(h); }

    delegate bool CtrlHandler(uint kind);
    [StructLayout(LayoutKind.Sequential)] struct Coord { public short X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct BufferInfo { public Coord Size, Cursor; public ushort Colors; public short Left, Top, Right, Bottom; public Coord Max; }
    [StructLayout(LayoutKind.Sequential)] struct Security { public int Size; public nint Descriptor; public int Inherit; }
    [StructLayout(LayoutKind.Sequential)] struct Made { public nint Process, Thread; public int Id, ThreadId; }
    [StructLayout(LayoutKind.Sequential)]
    struct Startup
    {
        public int Size; public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, More; public nint MoreData, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Explicit, Size = 20)]
    struct Input
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(4)] public int Down;
        [FieldOffset(8)] public ushort Repeat;
        [FieldOffset(10)] public ushort Key;
        [FieldOffset(12)] public ushort Scan;
        [FieldOffset(14)] public ushort Char; // a number, so that the layout stays the one Windows uses
        [FieldOffset(16)] public uint Control;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string exe, StringBuilder line, nint process, nint thread, bool inherit, uint flags, nint environment, string? folder, ref Startup start, out Made made);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint CreateFileW(string name, uint access, uint share, ref Security security, uint how, uint flags, nint template);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(uint id);
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(CtrlHandler handler, bool add);
    [DllImport("kernel32.dll")] static extern uint GetConsoleProcessList(uint[] ids, uint count);
    [DllImport("kernel32.dll")] static extern bool GetNumberOfConsoleInputEvents(nint h, out uint count);
    [DllImport("kernel32.dll")] static extern bool GetConsoleMode(nint h, out uint mode);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetConsoleScreenBufferInfo(nint h, out BufferInfo info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool ReadConsoleOutputCharacterW(nint h, [Out] char[] text, uint length, Coord from, out uint got);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteConsoleInputW(nint h, Input[] keys, uint count, out uint written);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScanW(char c);
}
