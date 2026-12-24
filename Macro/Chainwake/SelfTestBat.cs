using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Chainwake;

/// Chainwake.exe --selftest-bat <report file> (and --selftest-steps for "Run all"): runs real bats that ask things in a real bat window, and clicks the answers.
static class SelfTestBat
{
    public static async Task<int> Run(string report, bool steps)
    {
        var log = new List<string>();
        int bad = 0;
        void Check(string what, bool ok) { log.Add((ok ? "ok    " : "FAIL  ") + what); if (!ok) bad++; }
        void Click(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!, "bat test & " + Environment.ProcessId);
        string Put(string name, string text) { var f = Path.Combine(dir, name); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text.ReplaceLineEndings("\r\n")); return f; }
        BatWindow Open(string f) { var n = new BatWindow(f) { ShowActivated = false, WindowStartupLocation = WindowStartupLocation.CenterScreen }; n.Show(); return n; }
        async Task<bool> Until(Func<bool> what, int ms = 8000) { var t = Stopwatch.StartNew(); while (!what()) { if (t.ElapsedMilliseconds > ms) return false; await Task.Delay(40); } return true; }
        List<Choice> Now(BatWindow w) => [.. w.Answers.Items.Cast<Option>().Select(x => x.Choice)];
        string Say(BatWindow w) => string.Join(",", Now(w).Select(c => c.Key.Trim() + "=" + c.Label));
        void Pick(BatWindow w, string key)
        {
            w.UpdateLayout();
            var c = w.Answers.Items.Cast<Option>().First(x => x.Choice.Key == key);
            Button? Find(DependencyObject d) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var x = VisualTreeHelper.GetChild(d, i); if (x is Button b) return b; if (Find(x) is { } y) return y; } return null; }
            Click(Find(w.Answers.ItemContainerGenerator.ContainerFromItem(c))!);
        }
        try
        {
            if (!steps)
            {
            // ---- what it uses ----
            Put(@"data\deep\info.json", "{ \"hello\": 1 }"); Put(@"data\list.txt", "one"); Put(@"parts\sub.bat", "type \"%~dp0..\\extra.ini\"\ncall \"%~f0\""); Put("extra.ini", "x=1"); Put("unused.txt", ""); Put(@"kit\a.exe", "x"); Put(@"kit\a.json", "{}");
            var menu = Put("menu.bat", """
                @echo off
                rem uses unused.txt
                set "ROOT=%~dp0"
                :menu
                cls
                echo   [1] Say hello      [2] Ask a name
                echo   [3] Choose
                echo   [X] Exit
                echo.
                set "pick="
                set /p "pick=Your choice: "
                if "%pick%"=="1" (echo HELLO & pause & goto menu)
                if "%pick%"=="2" goto name
                if "%pick%"=="3" goto choose
                if /i "%pick%"=="x" exit /b 7
                goto menu
                :name
                set /p "who=Name: "
                echo Hi %who%!
                timeout /t 30
                goto menu
                :choose
                choice /c YN /m "Sure"
                echo LEVEL %errorlevel%
                pause
                goto menu
                for %%F in ("%ROOT%data\*.txt") do type "%%F"
                call parts\sub.bat
                "%~dp0kit\a.exe" /quiet
                copy "%~dp0gone.cfg" nul
                reg query "HKCU\Control Panel\Desktop" /v Wallpaper
                curl https://example.com/file.txt -o nul
                """);
            var found = BatFiles.Of(menu);
            string Tree(IEnumerable<Used> l) => string.Join(" ", l.Select(u => u.Kind.ToString()[0] + ":" + u.Name + (u.Inside.Count > 0 ? "(" + Tree(u.Inside) + ")" : "")));
            var tree = Tree(found);
            Check($"finds what a bat uses ({tree})", tree == @"F:data(F:deep(F:info.json) F:list.txt) F:parts\sub.bat(F:extra.ini) F:kit\a.exe(F:a.json) M:gone.cfg R:HKCU\Control Panel\Desktop L:https://example.com/file.txt");
            Check("looks inside a file", BatFiles.Look(found[1].Inside[0]) == "x=1");
            Check("looks inside a registry key", BatFiles.Look(found.First(u => u.Kind == Kind.Registry)).Contains("Wallpaper"));

            // ---- finding buttons ----
            string Buttons(Wants w, params string[] rows) => string.Join(",", BatConsole.Choices(rows, w).Select(c => c.Key + "=" + c.Label));
            Check("menus in other styles", Buttons(Wants.Line, " 1. Clean up", " 2) Repair all", " 10 - Back", " Q. Quit", "", "Pick: ") == "1=Clean up,2=Repair all,10=Back,Q=Quit");
            Check("boxes around menus", Buttons(Wants.Line, "\u2551  1. One   \u2551", "\u2551  2. Two   \u2551", "> ") == "1=One,2=Two");
            Check("an older menu does not count", Buttons(Wants.Line, "[1] Old", "[2] Old too", "[1] New", "> ") == "1=New");
            Check("paths and times are no menu", Buttons(Wants.Line, @"C:\Users\x", "12:30 done", "3.5 GB", "Name: ") == "");
            Check("0 at the end of a menu", Buttons(Wants.Line, " 1. One", " 2. Two", " 0. Back", "> ") == "1=One,2=Two,0=Back");
            Check("yes or no", Buttons(Wants.Line, "Go on? (Y/N) ") == "Y=Yes,N=No");

            // ---- a real one, clicked through ----
            var w = Open(menu);
            await w.Loaded1;
            Check("shows the files before anything runs", w.Files.Items.Count >= 6 && !w.Running && w.Screen.Text == "");
            Click(w.RunButton);
            Check("the menu turns into buttons", await Until(() => Now(w).Count == 4) && Say(w) == "1=Say hello,2=Ask a name,3=Choose,X=Exit");
            Pick(w, "1");
            Check("pause turns into a button", await Until(() => Say(w) == "=Continue") && w.Screen.Text.Contains("HELLO"));
            Pick(w, " ");
            await Until(() => Now(w).Count == 4);
            Check("cls clears the screen", !w.Screen.Text.Contains("HELLO"));
            Pick(w, "2");
            await Until(() => w.Screen.Text.EndsWith("Name:") && w.Hint.Text.StartsWith("The bat asks") || Now(w).Count > 0 && w.Screen.Text.EndsWith("Name:"));
            w.Typed.Text = "J\u00f6rg & Co"; Click(w.Send);
            Check("typed text arrives, timeout can be skipped", await Until(() => w.Screen.Text.Contains("Hi J\u00f6rg") && Say(w) == "=Continue"));
            Pick(w, " ");
            await Until(() => Now(w).Count == 4);
            Pick(w, "3");
            Check("choice turns into buttons", await Until(() => Say(w) == "Y=Yes,N=No"));
            Pick(w, "N");
            Check("choice gets the key", await Until(() => w.Screen.Text.Contains("LEVEL 2") && Say(w) == "=Continue"));
            Pick(w, " ");
            await Until(() => Now(w).Count == 4);
            Pick(w, "X");
            Check("the end is noticed", await Until(() => !w.Running) && w.Status.Text == "Ended with error 7");

            // ---- stopping ----
            Click(w.RunButton);
            await Until(() => Now(w).Count == 4);
            Check("only Cancel is there while it runs", !w.RunButton.IsVisible && w.Cancel.IsVisible);
            Click(w.Cancel);
            Check("cancel ends it", !w.Running && w.Status.Text == "Cancelled" && w.RunButton.IsVisible && !w.Cancel.IsVisible);
            Click(w.RunButton);
            Check("runs again after a cancel", await Until(() => Now(w).Count == 4));
            w.Quitting = true; w.Close();

            var quick = Open(Put("quick & short.bat", "@echo FIRST\n@for /l %%i in (1,1,400) do @echo line %%i\n@echo LAST"));
            Click(quick.RunButton);
            await Until(() => !quick.Running);
            Check($"nothing is lost from a quick bat ({quick.Status.Text})", quick.Screen.Text.StartsWith("FIRST") && quick.Screen.Text.TrimEnd().EndsWith("LAST") && quick.Screen.Text.Contains("line 200\r") && quick.Status.Text == "Finished");
            quick.Close();

            }
            else
            {
            // ---- all steps by themselves ----
            string Ran() { var f = Path.Combine(dir, "ran.txt"); var t = File.Exists(f) ? string.Join(" ", File.ReadAllLines(f).Select(x => x.Trim())) : ""; File.Delete(f); return t; }
            string Ticks(BatWindow b) => string.Join(",", b.Answers.Items.Cast<Option>().Where(x => x.Ticked).Select(x => x.Choice.Key));
            // 0 to 10 with pause and cls, a silent step, a countdown and words that change
            var many = Open(Put("many.bat", "@echo off\nset n=0\n:menu\ncls\nset /a n+=1\nfor /l %%i in (0,1,10) do echo  [%%i] Step %%i (seen %n%)\necho  [11] Undo it\necho  [R] Restart PC\necho  [X] Exit\nset p=\nset /p \"p=Pick: \"\nif /i \"%p%\"==\"x\" exit /b\n>>\"%~dp0ran.txt\" echo %p%\nif \"%p%\"==\"4\" goto menu\nif \"%p%\"==\"5\" timeout /t 1 & goto menu\necho OUT%p%\npause\ngoto menu"));
            Check("no Run all before Run", !many.RunAll.IsVisible);
            Click(many.RunButton);
            Check("Run all is there right after Run", many.RunAll.IsVisible);
            await Until(() => Now(many).Count == 14);
            Check($"leaving, undoing and restarting are not ticked ({Ticks(many)})", Ticks(many) == "0,1,2,3,4,5,6,7,8,9,10" && many.RunAll.IsEnabled);
            Click(many.RunAll);
            bool all = await Until(() => many.Status.Text == "All 11 steps are done", 40000);
            var ran = Ran();
            Check($"steps 0 to 10 run by themselves ({ran}; {many.Status.Text})", all && ran == "0 1 2 3 4 5 6 7 8 9 10");
            Check("shows what every step said" + (many.PreviewText.Text.Contains("Undo it") ? ": " + many.PreviewText.Text : ""), many.PreviewText.IsVisible && many.PreviewText.Text.Contains("OUT0") && many.PreviewText.Text.Contains("OUT10") && !many.PreviewText.Text.Contains("Undo it") && many.PreviewText.Text.Split("=====").Length == 12);
            many.Quitting = true; many.Close();

            // 1 to 5, with a real step 0 at the bottom, in two columns
            var five = Open(Put("five.bat", "@echo off\n:menu\ncls\necho 1. One     4. Four\necho 2. Two     5. Five\necho 3. Three   0. Zero\nset p=\nset /p \"p=Pick: \"\n>>\"%~dp0ran.txt\" echo %p%\npause\ngoto menu"));
            Click(five.RunButton);
            await Until(() => five.RunAll.IsEnabled);
            Click(five.RunAll);
            await Until(() => five.Status.Text == "All 6 steps are done", 20000);
            ran = Ran();
            Check($"1 to 5 run in order, a 0 at the bottom comes last ({ran})", ran == "1 2 3 4 5 0");
            five.Quitting = true; five.Close();

            // cancelled in the middle: nothing more runs, and it can go on from there
            var long1 = Open(Put("long.bat", "@echo off\n:menu\ncls\necho 1. One\necho 2. Two\necho 3. Three\nset p=\nset /p \"p=Pick: \"\n>>\"%~dp0ran.txt\" echo %p%\nif %p%==2 ping -n 30 127.0.0.1 >nul\ngoto menu"));
            Click(long1.RunButton);
            await Until(() => long1.RunAll.IsEnabled);
            Click(long1.RunAll);
            await Until(() => long1.Status.Text.StartsWith("Step 2") && File.Exists(Path.Combine(dir, "ran.txt")) && File.ReadAllLines(Path.Combine(dir, "ran.txt")).Length == 2);
            Click(long1.Cancel);
            await Task.Delay(1200);
            ran = Ran();
            Check($"cancel stops the row at once ({ran}; {long1.Status.Text})", ran == "1 2" && !long1.Running && long1.Status.Text == "Cancelled");
            Click(long1.RunButton);
            await Until(() => long1.RunAll.IsEnabled);
            Check($"after a cancel only the rest is ticked ({Ticks(long1)})", Ticks(long1) == "2,3");
            long1.Quitting = true; long1.Close();

            // closes after every step, one asks something, one fails; not ticked by the user: 2
            var ticks = new Dictionary<string, bool> { ["2 Two"] = false };
            var once = new BatWindow(Put("once.bat", "@echo off\necho 1. One\necho 2. Two\necho 3. Three\necho 4. Four\necho 5. Five\nchoice /c 12345 /n /m \"Pick: \"\nset p=%errorlevel%\n>>\"%~dp0ran.txt\" echo %p%\nif %p%==3 choice /c YN /m \"Sure\"\nif %p%==4 exit /b 9\nexit /b 0"), ticks) { ShowActivated = false };
            once.Show();
            Click(once.RunButton);
            await Until(() => Now(once).Count == 5);
            Check($"ticks are remembered ({Ticks(once)})", Ticks(once) == "1,3,4,5");
            Click(once.RunAll);
            Check("a question waits for the user", await Until(() => Say(once) == "Y=Yes,N=No" && once.Status.Text.EndsWith("waiting for you")) && !once.RunAll.IsEnabled);
            await Task.Delay(700);
            Check("and is not answered by itself", Say(once) == "Y=Yes,N=No");
            Pick(once, "Y");
            await Until(() => !once.Running && once.Status.Text.StartsWith("Stopped"));
            ran = Ran();
            Check($"an error stops the row ({ran}; {once.Status.Text})", ran == "1 3 4" && once.Status.Text == "Stopped: \"Four\" ended with error 9");
            Click(once.RunButton);
            await Until(() => Now(once).Count == 5);
            Check($"it can go on from there ({Ticks(once)})", Ticks(once) == "4,5");
            once.Quitting = true; once.Close();

            }
            if (steps) goto end;
            // A program the bat opens must be visible and must survive a stop.
            var mark = Path.Combine(dir, "seen.txt");
            Put("win.ps1", $"Add-Type -AssemblyName System.Windows.Forms\n$f=New-Object Windows.Forms.Form\n$f.ShowInTaskbar=$false\n$f.Add_Shown({{ [IO.File]::WriteAllText('{mark}', [string]$f.Visible + $f.WindowState); $t.Start() }})\n$t=New-Object Windows.Forms.Timer\n$t.Interval=300\n$t.Add_Tick({{ $f.Close() }})\n[void]$f.ShowDialog()");
            var opens = Open(Put("opens.bat", "@powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0win.ps1\""));
            Click(opens.RunButton);
            await Until(() => !opens.Running, 15000);
            Check("windows opened by a bat can be seen", File.Exists(mark) && File.ReadAllText(mark) == "TrueNormal");
            opens.Close();
            end:;
        }
        catch (Exception e) { Check("no crash: " + e, false); }
        File.WriteAllLines(report, log);
        return bad;
    }

    /// Chainwake.exe --shot-bat <picture> <bat file>: runs the bat until it asks something and takes a picture. Only for bats that are known.
    public static async Task Picture(string picture, string bat)
    {
        var w = new BatWindow(bat) { WindowStartupLocation = WindowStartupLocation.CenterScreen, Quitting = true };
        w.Show();
        await w.Loaded1;
        w.RunButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        for (int i = 0; i < 100 && w.Answers.Items.Count == 0; i++) await Task.Delay(100);
        await Task.Delay(300);
        Save(w, picture);
        if (w.RunAll.IsVisible && Path.GetFileName(bat) == "steps.bat")
        {
            w.RunAll.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            for (int i = 0; i < 300 && !w.Preview.IsVisible; i++) await Task.Delay(100);
            await Task.Delay(700);
            Save(w, Path.ChangeExtension(picture, ".done.png"));
        }
        // and one with a file opened
        if (w.Files.Items.Count > 1)
        {
            Button? Find(DependencyObject d) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var x = VisualTreeHelper.GetChild(d, i); if (x is Button b) return b; if (Find(x) is { } y) return y; } return null; }
            Find(w.Files.ItemContainerGenerator.ContainerFromIndex(1))!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Task.Delay(500);
            Save(w, Path.ChangeExtension(picture, ".file.png"));
        }
        w.Close();
    }

    static void Save(Window w, string picture)
    {
        var bmp = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (var dc = back.RenderOpen()) dc.DrawRectangle(w.Background, null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
        bmp.Render(back);
        bmp.Render((FrameworkElement)w.Content);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(picture);
        enc.Save(f);
    }
}
