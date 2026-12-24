using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace Chainwake;

/// One file in the chain, and when the next one may start.
public class Step : INotifyPropertyChanged
{
    public const int WhenClosed = 0, AtOnce = 1, AfterTime = 2;
    public static string[] Choices { get; } = ["Wait until it closes", "Go on right away", "Go on after"];
    public const double MaxSeconds = 86400;

    int then;
    double seconds = 2;
    string secondsText = "2", state = "";
    string? note;
    int number;
    bool first, last;
    ImageSource? icon;

    public string File { get; set; } = "";
    public int Then { get => then; set { then = value is >= 0 and <= 2 ? value : 0; Tell(nameof(Then)); } }
    public double Seconds
    {
        get => seconds;
        set { seconds = double.IsFinite(value) ? Math.Clamp(value, 0, MaxSeconds) : 2; Tidy(); }
    }

    /// What is in the text box. Half-typed text leaves the last good number in place.
    [JsonIgnore] public string SecondsText
    {
        get => secondsText;
        set
        {
            secondsText = value;
            if (double.TryParse(value.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
                seconds = Math.Clamp(v, 0, MaxSeconds);
            Tell(nameof(SecondsText));
        }
    }
    public void Tidy() { secondsText = seconds.ToString("0.##"); Tell(nameof(SecondsText)); }

    [JsonIgnore] public string Name => Path.GetFileName(Path.TrimEndingDirectorySeparator(File)) is { Length: > 0 } n ? n : File;
    [JsonIgnore] public string Detail => note ?? Path.GetDirectoryName(File) ?? "";
    [JsonIgnore] public ImageSource? Icon => icon ??= FileIcon.Of(File);
    [JsonIgnore] public string State { get => state; private set { state = value; Tell(nameof(State)); } } // "", Running, Done or Failed
    [JsonIgnore] public int Number { get => number; set { number = value; Tell(nameof(Number)); } }
    [JsonIgnore] public bool First { get => first; set { first = value; Tell(nameof(First)); } }
    [JsonIgnore] public bool Last { get => last; set { last = value; Tell(nameof(Last)); } }

    // The scripts folder next to a bat file. Read from disk each time, never saved.
    IReadOnlyList<Inner> inside = [];
    bool over;
    [JsonIgnore] public string? Folder { get; private set; }
    [JsonIgnore] public bool HasFolder => Folder != null;
    [JsonIgnore] public IReadOnlyList<Inner> Inside => inside;
    [JsonIgnore] public bool Over { get => over; set { if (over != value) { over = value; Tell(nameof(Over)); } } } // files are held over it
    public void ReadFolder()
    {
        Folder = ScriptFolder.Of(File);
        var names = ScriptFolder.List(Folder);
        Tell(nameof(HasFolder));
        if (names.SequenceEqual(inside.Select(x => x.Name))) return;
        inside = [.. names.Select((n, i) => new Inner(this, n, i == 0, i == names.Count - 1))];
        Tell(nameof(Inside));
    }

    public void Show(string newState, string? newNote = null) { note = newNote; State = newState; Tell(nameof(Detail)); }
    public bool Exists() => System.IO.File.Exists(File) || Directory.Exists(File);
    public Step Copy() => new() { File = File, Then = Then, Seconds = Seconds };

    /// Scripts and installers do a job and end, so waiting for them makes sense. Everything else stays open.
    public static Step For(string file) => new() { File = file, Then = Runner.IsScript(file) || Runner.Is(file, ".msi") ? WhenClosed : AfterTime };

    public event PropertyChangedEventHandler? PropertyChanged;
    void Tell(string what) => PropertyChanged?.Invoke(this, new(what));
}

/// A full set: the steps and how they run. This is what a preset stores.
public class Chain
{
    public const int Once = 0, Times = 1, Endless = 2;
    public string Name { get; set; } = "";
    public List<Step> Steps { get; set; } = [];
    public int Repeat { get; set; }
    public int Rounds { get; set; } = 2;
    public bool GoOnAfterError { get; set; }

    public Chain Copy(string? name = null) => new()
    {
        Name = name ?? Name, Steps = [.. Steps.Select(s => s.Copy())], Repeat = Repeat, Rounds = Rounds, GoOnAfterError = GoOnAfterError
    };

    public bool Same(Chain other) => JsonSerializer.Serialize(Copy("")) == JsonSerializer.Serialize(other.Copy(""));

    /// Hand-edited or damaged settings must not break the window.
    public void Repair()
    {
        Name ??= "";
        Steps = [.. (Steps ?? []).Where(s => !string.IsNullOrWhiteSpace(s?.File))];
        if (Repeat is < 0 or > 2) Repeat = Once;
        Rounds = Math.Clamp(Rounds, 1, 9999);
    }
}

public static class Runner
{
    /// Runs the steps in order. True when every step worked. Throws OperationCanceledException when stopped.
    /// progress gets the round and how many steps of it are finished.
    public static async Task<bool> Run(Chain chain, Action<int, int> progress, CancellationToken stop)
    {
        bool good = true;
        for (int round = 1; ; round++)
        {
            var clock = Stopwatch.StartNew();
            foreach (var s in chain.Steps) s.Show("");
            for (int i = 0; i < chain.Steps.Count; i++)
            {
                progress(round, i);
                if (await RunStep(chain.Steps[i], stop)) continue;
                good = false;
                if (!chain.GoOnAfterError) return false;
            }
            progress(round, chain.Steps.Count);
            if (chain.Repeat == Chain.Once || (chain.Repeat == Chain.Times && round >= chain.Rounds)) return good;
            // Never flood the PC with windows: a round takes at least a second.
            if (clock.ElapsedMilliseconds < 1000) await Task.Delay(1000 - (int)clock.ElapsedMilliseconds, stop);
        }
    }

    static async Task<bool> RunStep(Step step, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        step.Show("Running", "Starting");
        try
        {
            if (!await Task.Run(step.Exists)) { step.Show("Failed", "File not found"); return false; }
            using var p = await Task.Run(() => Start(step.File)); // off the window's thread: an admin prompt can take a while
            stop.ThrowIfCancellationRequested();
            if (step.Then == Step.AfterTime)
            {
                step.Show("Running", $"Next step in {step.Seconds:0.##} s");
                await Task.Delay(TimeSpan.FromSeconds(step.Seconds), stop);
            }
            else if (step.Then == Step.WhenClosed)
            {
                // No process: Windows handed the file to a program that was already open.
                if (p == null) { step.Show("Done", "Opened in a program that can't be waited for"); return true; }
                step.Show("Running", "Waiting until it closes");
                await p.WaitForExitAsync(stop);
                if (IsScript(step.File) && p.ExitCode != 0) { step.Show("Failed", $"Ended with error {p.ExitCode}"); return false; }
            }
            step.Show("Done");
            return true;
        }
        catch (OperationCanceledException) { step.Show("", "Stopped"); throw; }
        catch (Win32Exception e)
        {
            step.Show("Failed", e.NativeErrorCode switch
            {
                1223 => "The admin prompt was declined",
                1155 => "No program is set up to open this kind of file",
                _ => e.Message
            });
            return false;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            step.Show("Failed", e.Message);
            return false;
        }
    }

    static Process? Start(string file)
    {
        // A double-click only opens PowerShell scripts in an editor, so these are run on purpose.
        var info = Is(file, ".ps1") ? new ProcessStartInfo("powershell.exe") { ArgumentList = { "-ExecutionPolicy", "Bypass", "-File", file } } : new ProcessStartInfo(file);
        info.UseShellExecute = true;
        info.WorkingDirectory = Path.GetDirectoryName(file) ?? "";
        return Process.Start(info);
    }

    public static bool Is(string file, params string[] endings) => endings.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);
    public static bool IsScript(string file) => Is(file, ".bat", ".cmd", ".ps1", ".py", ".vbs");
}
