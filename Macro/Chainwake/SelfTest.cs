using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Chainwake;

/// Chainwake.exe --selftest <report file>: runs real little scripts next to the report and checks their order.
static class SelfTest
{
    public static async Task<int> Run(string report)
    {
        var log = new List<string>();
        int bad = 0;
        void Check(string what, bool ok) { log.Add((ok ? "ok    " : "FAIL  ") + what); if (!ok) bad++; }
        var dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!, "self test & files");
        Directory.CreateDirectory(dir);
        var result = Path.Combine(dir, "out.txt");
        string Script(string name, string text) { var f = Path.Combine(dir, name); File.WriteAllText(f, text); return f; }
        string Out() => File.Exists(result) ? string.Concat(File.ReadAllText(result).Where(char.IsLetterOrDigit)) : "";
        void Clear() => File.Delete(result);
        const string pause = "ping -n 2 127.0.0.1 >nul\r\n";
        try
        {
            var a = Step.For(Script("a slow.bat", "@echo off\r\n" + pause + "echo A>>out.txt\r\n"));
            var b = Step.For(Script("b.cmd", "@echo B>>out.txt\r\n"));
            var c = Step.For(Script("c.ps1", "Add-Content out.txt C"));
            var fails = Step.For(Script("bad.bat", "@exit /b 3\r\n"));
            var gone = Step.For(Path.Combine(dir, "gone.bat"));
            var strange = Step.For(Script("x.chainwaketest", ""));

            Clear();
            int most = 0;
            bool good = await Runner.Run(new Chain { Steps = [a, b, c] }, (_, n) => most = n, default);
            Check($"scripts run in order, each waits for the one before ({Out()})", good && Out() == "ABC" && most == 3);
            Check("steps are shown as done", new[] { a, b, c }.All(s => s.State == "Done"));

            Clear();
            var quick = a.Copy(); quick.Then = Step.AtOnce;
            await Runner.Run(new Chain { Steps = [quick, b] }, (_, _) => { }, default);
            await Task.Delay(2500);
            Check($"go on right away does not wait ({Out()})", Out() == "BA");

            var timed = b.Copy(); timed.Then = Step.AfterTime; timed.Seconds = .7;
            var clock = Stopwatch.StartNew();
            await Runner.Run(new Chain { Steps = [timed] }, (_, _) => { }, default);
            Check($"go on after a time ({clock.ElapsedMilliseconds} ms)", clock.ElapsedMilliseconds is >= 690 and < 2500);

            Clear();
            good = await Runner.Run(new Chain { Steps = [fails, b] }, (_, _) => { }, default);
            Check($"a script error stops the chain ({fails.Detail})", !good && Out() == "" && fails.State == "Failed");
            good = await Runner.Run(new Chain { Steps = [gone, b], GoOnAfterError = true }, (_, _) => { }, default);
            Check($"a missing file is skipped if wanted ({gone.Detail})", !good && Out() == "B" && gone.State == "Failed");

            Clear();
            await Runner.Run(new Chain { Steps = [b], Repeat = Chain.Times, Rounds = 3 }, (_, _) => { }, default);
            Check($"repeats 3 times ({Out()})", Out() == "BBB");

            Clear();
            using (var stop = new CancellationTokenSource(2500))
            {
                bool stopped = false;
                try { await Runner.Run(new Chain { Steps = [b], Repeat = Chain.Endless }, (_, _) => { }, stop.Token); }
                catch (OperationCanceledException) { stopped = true; }
                Check($"endless repeat ends with stop, one round a second at most ({Out()})", stopped && Out().Length is >= 2 and <= 3);
            }
            Clear();
            using (var stop = new CancellationTokenSource(300))
            {
                bool stopped = false;
                try { await Runner.Run(new Chain { Steps = [a, b] }, (_, _) => { }, stop.Token); }
                catch (OperationCanceledException) { stopped = true; }
                await Task.Delay(2000);
                Check($"stop while waiting starts nothing more ({Out()})", stopped && Out() == "A");
            }

            var chain = new Chain { Name = "x", Steps = [timed, c], Repeat = 1, Rounds = 4, GoOnAfterError = true };
            var back = JsonSerializer.Deserialize<Chain>(JsonSerializer.Serialize(chain))!;
            Check("a preset survives saving", back.Same(chain) && back.Name == "x" && back.Steps[0].Seconds == .7 && back.Steps[0].Then == Step.AfterTime);
            timed.SecondsText = "1,5"; Check("1,5 and 1.5 both work", timed.Seconds == 1.5);
            timed.SecondsText = "abc"; timed.Tidy(); Check("nonsense keeps the last number", timed.Seconds == 1.5 && timed.SecondsText != "abc");
            Check("a copy is independent", !chain.Same(back));
            Check("programs do not block the chain by default", Step.For(@"C:\x\game.exe").Then == Step.AfterTime);
            Check("files have an icon", a.Icon != null && gone.Icon != null && strange.Icon != null);
        }
        catch (Exception e) { Check("no crash: " + e, false); }
        File.WriteAllLines(report, log);
        return bad;
    }

    /// Chainwake.exe --selftest-window <report file>: builds, runs, saves and reopens a chain in a real window with its own settings.
    public static async Task<int> Window(string report)
    {
        var log = new List<string>();
        int bad = 0;
        void Check(string what, bool ok) { log.Add((ok ? "ok    " : "FAIL  ") + what); if (!ok) bad++; }
        void Click(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!, "window test " + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        string one = Path.Combine(dir, "one.bat"), two = Path.Combine(dir, "two.bat"), result = Path.Combine(dir, "out.txt");
        File.WriteAllText(two, "@echo B>>out.txt\r\n");
        File.WriteAllText(one, "@echo A>>out.txt\r\n");
        try
        {
            MainWindow Open() { var n = new MainWindow(dir) { ShowActivated = false }; n.Show(); return n; }
            var w = Open();
            void Pick(int i)
            {
                w.Presets.SelectedIndex = i;
                w.Presets.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, Key.Enter) { RoutedEvent = UIElement.KeyUpEvent });
            }
            string Names() => string.Join(",", w.Steps.Items.Cast<Step>().Select(s => s.Name));
            Check("nothing to run at first", !w.RunButton.IsEnabled);
            w.Add([one, two]);
            Click(w.RunButton);
            Check("running locks the chain", !w.Steps.IsEnabled && !w.Side.IsEnabled && (string)w.RunButton.Content == "Stop");
            for (int i = 0; i < 100 && !w.Steps.IsEnabled; i++) await Task.Delay(100);
            var got = string.Concat(File.ReadAllText(result).Where(char.IsLetter));
            Check($"the chain ran in order ({got}, {w.RingBig.Text} {w.RingSmall.Text})", got == "AB" && w.RingBig.Text == "2/2" && w.RingSmall.Text == "done");

            w.NewName.Text = "First"; Click(w.SavePreset);
            Check("preset is saved and highlighted", w.Presets.Items.Count == 1 && w.Presets.SelectedIndex == 0);
            Click(w.ClearChain);
            Check("a saved chain clears without a question", w.Steps.Items.Count == 0 && w.Presets.SelectedIndex == -1);
            w.Add([two]); w.NewName.Text = "Second"; Click(w.SavePreset);
            Pick(0);
            Check($"picking a preset loads it ({Names()})", Names() == "one.bat,two.bat" && w.NewName.Text == "First");
            w.Repeat.SelectedIndex = 1; w.Rounds.Text = "5"; w.Add([one]); Click(w.SavePreset);
            Pick(1); Pick(0);
            Check($"changes are saved into the same preset ({Names()})", w.Presets.Items.Count == 2 && Names() == "one.bat,two.bat,one.bat" && w.Rounds.Text == "5" && w.Repeat.SelectedIndex == 1);
            w.Close();
            w = Open();
            Check($"everything is back after a restart ({Names()})", w.Presets.Items.Count == 2 && w.Presets.SelectedIndex == 0 && Names() == "one.bat,two.bat,one.bat");
            // A copy of the real run-all.bat's idea: a bat with a scripts folder next to it.
            var sub = Path.Combine(dir, "scripts");
            Directory.CreateDirectory(sub);
            var all = Path.Combine(dir, "all.bat");
            File.WriteAllText(all, "@echo off\r\nfor /f \"delims=\" %%F in ('dir /b /a-d /on \"%~dp0scripts\"') do cmd /c \"\"%~dp0scripts\\%%F\"\"\r\n");
            w.ClearChain.IsEnabled = true;
            w.Add([all]);
            var step = w.Steps.Items.Cast<Step>().Last();
            var scripts = step.Sections[0];
            string Inside() => string.Join(",", scripts.Inside.Select(x => x.Name));
            Check("a bat with a scripts folder shows it", step.Sections.Count == 1 && !scripts.Tools && scripts.Inside.Count == 0);
            w.AddInside(scripts, [two, one, two, result]);
            Check($"scripts are copied in order, other files are not ({Inside()})", Inside() == "01-two.bat,02-one.bat,03-two.bat" && File.Exists(one) && File.Exists(two) && w.Notice.IsVisible);
            w.MoveInside(scripts.Inside[2], -1);
            Check($"scripts can be moved ({Inside()})", Inside() == "01-two.bat,02-two.bat,03-one.bat");
            using (File.Open(Path.Combine(sub, "02-two.bat"), FileMode.Open, FileAccess.Read, FileShare.None)) w.MoveInside(scripts.Inside[0], 2);
            Check($"a locked file changes nothing ({Inside()})", Inside() == "01-two.bat,02-two.bat,03-one.bat" && Directory.GetFiles(sub).Length == 3 && w.Notice.IsVisible);
            File.Delete(result);
            bool ran = await Runner.Run(new Chain { Steps = [step] }, (_, _) => { }, default);
            got = string.Concat(File.ReadAllText(result).Where(char.IsLetter));
            Check($"the bat runs them one by one ({got})", ran && got == "BBA");
            ScriptFolder.Remove(sub, "01-two.bat"); step.ReadFolder();
            Check($"a script can be removed ({Inside()})", Inside() == "02-two.bat,03-one.bat");

            var toolDir = Path.Combine(dir, "tools");
            Directory.CreateDirectory(toolDir);
            step.ReadFolder();
            Check("a tools folder the bat does not use is not shown", step.Sections.Count == 1);
            File.AppendAllText(all, "for %%F in (\"%~dp0tools\\*.bat\") do cmd /c \"\"%%F\"\"\r\n");
            step.ReadFolder();
            Check("a tools folder the bat uses is shown", step.Sections.Count == 2 && step.Sections[1].Tools);
            var tools = step.Sections[1];
            string InTools() => string.Join(",", tools.Inside.Select(x => x.Name));
            string json = Path.Combine(dir, "a.json"), sys = Path.Combine(dir, "b.sys"), exe = Path.Combine(dir, "z.exe");
            foreach (var f in new[] { json, sys, exe }) File.WriteAllText(f, "x");
            w.AddInside(tools, [json, sys, two, exe]);
            Check($"tools keep their names, started ones come first ({InTools()})", InTools() == "two.bat,z.exe,a.json,b.sys" && !tools.Inside[1].Helper && tools.Inside[2].Helper && !w.Notice.IsVisible);
            File.WriteAllText(json, "changed");
            w.AddInside(tools, [json, one]);
            Check("a file that is already there is never overwritten", File.ReadAllText(Path.Combine(toolDir, "a.json")) == "x" && InTools() == "two.bat,z.exe,a.json,b.sys" && w.Notice.IsVisible);
            ScriptFolder.Remove(toolDir, "b.sys"); step.ReadFolder();
            Check($"a tool file can be removed ({InTools()})", InTools() == "two.bat,z.exe,a.json" && Inside() == "02-two.bat,03-one.bat");
            w.Close();
        }
        catch (Exception e) { Check("no crash: " + e, false); }
        File.WriteAllLines(report, log);
        return bad;
    }
}
