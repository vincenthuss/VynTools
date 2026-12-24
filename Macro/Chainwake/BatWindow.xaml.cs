using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Chainwake;

/// One line in the list of what a bat uses.
public record Row(Used Used, int Depth, bool Open, bool Picked)
{
    public Thickness Indent => new(Depth * 16, 0, 0, 0);
    public string Mark => Used.Inside.Count == 0 ? "" : Open ? "\uE70D" : "\uE76C";
    public ImageSource? Icon => Used.Kind is Kind.File or Kind.Folder or Kind.Missing ? FileIcon.Of(Used.Path) : null;
    public string Hint => Used.Path + Used.Kind switch
    {
        Kind.Missing => "\nThis file is not there.", Kind.Link => "\nClick to open it in your browser.",
        Kind.Registry => "\nClick to see its values.", Kind.File => "\nClick to look inside. It is not started.", _ => ""
    };
}

/// An answer as a button. The ones of a menu have a tick: it runs with "Run all" or not.
public class Option(Choice choice, bool canTick, bool ticked)
{
    public Choice Choice => choice;
    public bool CanTick => canTick;
    public bool Ticked { get; set; } = ticked;
}

/// A bat file with buttons: what it uses on the left, what it says and asks on the right.
public partial class BatWindow : Window
{
    readonly string file;
    readonly DispatcherTimer look = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly HashSet<Used> open = [];
    List<Used> used = [];
    Used? picked;
    BatConsole? run;
    Wants wants;
    internal bool Quitting;
    internal Task Loaded1 = Task.CompletedTask;
    internal bool Running => run != null;

    public BatWindow(string file, Dictionary<string, bool>? ticks = null)
    {
        this.file = file;
        this.ticks = ticks ?? [];
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Title1.Text = Path.GetFileName(file);
        BarText.Text = "Chainwake - " + Title1.Text;
        look.Tick += (_, _) => Refresh();
        Closing += (_, e) =>
        {
            if (run != null && !Quitting && !Ask.Show(this, Title1.Text + " is still running", "Closing this window stops it. Programs it already opened stay open.", "Stop and close", "Cancel")) e.Cancel = true;
        };
        Closed += (_, _) => End(null);
        Say("Not started yet. Look around first, or click Run.");
        Show([], Wants.Nothing);
        Loaded1 = ReadFiles();
    }

    void Say(string text) => Status.Text = text;

    // ---- what it uses ----
    async Task ReadFiles()
    {
        NoFiles.Text = "Reading...";
        try { used = await Task.Run(() => BatFiles.Of(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { used = []; }
        foreach (var u in used) if (u.Inside.Count > 0) open.Add(u);
        NoFiles.Text = used.Count == 0 ? "No other files found in this bat." : "";
        ShowFiles();
    }

    void ShowFiles()
    {
        var rows = new List<Row>();
        void Add(Used u, int depth)
        {
            rows.Add(new(u, depth, open.Contains(u), u == picked));
            if (open.Contains(u)) foreach (var x in u.Inside) Add(x, depth + 1);
        }
        foreach (var u in used) Add(u, 0);
        Files.ItemsSource = rows;
    }

    async void Row_Click(object o, RoutedEventArgs e)
    {
        var u = ((Row)((FrameworkElement)o).DataContext).Used;
        if (u.Kind == Kind.Link)
        {
            if (Uri.TryCreate(u.Path, UriKind.Absolute, out var link) && link.Scheme is "http" or "https") Open(new ProcessStartInfo(u.Path) { UseShellExecute = true });
            return;
        }
        if (u.Inside.Count > 0 && !open.Remove(u)) open.Add(u);
        if (u.Kind != Kind.Folder)
        {
            picked = u;
            var text = await Task.Run(() => BatFiles.Look(u));
            if (picked != u) return;
            ShowFile.Visibility = u.Kind == Kind.File ? Visibility.Visible : Visibility.Collapsed;
            ShowText(u.Name, text);
        }
        ShowFiles();
    }

    void ShowText(string name, string text)
    {
        PreviewName.Text = name;
        PreviewText.Text = text;
        PreviewText.ScrollToHome();
        Preview.Visibility = Visibility.Visible;
        Screen.Visibility = Visibility.Collapsed;
    }

    void Back_Click(object o, RoutedEventArgs e) => Back();
    void Back()
    {
        picked = null;
        Preview.Visibility = Visibility.Collapsed;
        Screen.Visibility = Visibility.Visible;
        ShowFiles();
    }

    void ShowFile_Click(object o, RoutedEventArgs e) { if (picked != null) Open(new ProcessStartInfo("explorer.exe", $"/select,\"{picked.Path}\"")); }
    void Open(ProcessStartInfo what) { try { Process.Start(what)?.Dispose(); } catch (Win32Exception e) { Say(e.Message); } }

    // ---- running ----
    void Run_Click(object o, RoutedEventArgs e)
    {
        if (run != null) return; // Cancel ends it
        Back();
        Screen.Clear();
        try { run = new BatConsole(file); }
        catch (Exception x) when (x is Win32Exception or InvalidOperationException) { Say("Could not start. " + x.Message); return; }
        finished = null;
        Say("Running");
        Show([], Wants.Nothing);
        look.Start();
    }

    void Cancel_Click(object o, RoutedEventArgs e) { if (run != null) End("Cancelled"); }

    void Refresh()
    {
        if (run == null) return;
        try
        {
            bool ended = run.Ended; // asked first, so the last lines are never missed
            var shot = run.Read();
            if (shot.Text != Screen.Text)
            {
                bool below = Screen.VerticalOffset + Screen.ViewportHeight >= Screen.ExtentHeight - 20;
                Screen.FontSize = Math.Clamp(13 * 120.0 / shot.Width, 8, 13);
                double at = Screen.VerticalOffset;
                Screen.Text = shot.Text;
                if (below) Screen.ScrollToEnd(); else Screen.ScrollToVerticalOffset(at);
            }
            if (plan != null) { Next(shot, ended); return; }
            if (ended) { End(run.ExitCode == 0 ? "Finished" : $"Ended with error {run.ExitCode}"); return; }
            if (finished == null) Say(shot.Wants == Wants.Nothing ? "Running" : "Waiting for you");
            Show(shot.Choices, shot.Wants);
        }
        catch (Exception x) when (x is Win32Exception or InvalidOperationException) { End("Lost the connection to the bat. " + x.Message); }
    }

    // ---- running all steps of a menu ----
    readonly Dictionary<string, bool> ticks; // what the user ticked, kept in the settings
    readonly HashSet<string> done = []; // steps that ran before the row was stopped, so it can go on from there
    List<Choice>? plan;
    readonly List<string> said = [];
    string[] menuKeys = [];
    string menuQuestion = "", before = "", latest = "";
    int step; // the one that runs now, -1 before the first
    bool byLine;

    // Leaving, restarting the PC and undoing are not ticked at first.
    static readonly Regex leftOut = new(@"\b(exit|quit|cancel|main menu|beenden|abbrechen|hauptmen\S*|reboot|shut ?down|log ?off|neustart\w*|herunterfahren|undo|revert|uninstall|original|r\u00fcckg\w*|zur\u00fcck\w*)\b|\bback\b(?!\s*-?up)|\brestore\b(?! point)|\brestart\b(?! explorer)|^close$|^end$|^ende$", RegexOptions.IgnoreCase);
    static string Id(Choice c) => c.Key + " " + c.Label;
    static bool IsMenu(IReadOnlyList<Choice> l) => l.Count > 1 && !l.All(c => c.Label is "" or "Yes" or "No");
    Option Make(Choice c, bool menu) => new(c, menu, menu && !done.Contains(Id(c)) && (ticks.TryGetValue(Id(c), out bool t) ? t : !leftOut.IsMatch(c.Label)));

    void Tick_Click(object o, RoutedEventArgs e)
    {
        var x = (Option)((FrameworkElement)o).DataContext;
        ticks[Id(x.Choice)] = x.Ticked;
        done.Remove(Id(x.Choice));
        ShowRunAll();
    }

    List<Option> Options() => Answers.ItemsSource as List<Option> ?? [];
    void ShowRunAll()
    {
        RunAll.Visibility = run != null ? Visibility.Visible : Visibility.Collapsed;
        RunAll.IsEnabled = plan == null && Options().Exists(x => x.CanTick && x.Ticked);
        RunButton.Visibility = run != null ? Visibility.Collapsed : Visibility.Visible; // "Run all in order" takes its place
    }

    void RunAll_Click(object o, RoutedEventArgs e)
    {
        if (run == null || plan != null) return;
        var options = Options();
        // Top to bottom. By number, because some menus have two columns; a 0 below the others stays last. Letters come after them.
        bool zeroFirst = options[0].Choice.Key == "0";
        var picked = options.Where(x => x.CanTick && x.Ticked).Select(x => x.Choice).OrderBy(c => int.TryParse(c.Key, out int n) ? n == 0 && !zeroFirst ? int.MaxValue - 1 : n : int.MaxValue).ToList();
        if (picked.Count == 0) return;
        menuKeys = [.. options.Select(x => x.Choice.Key)];
        menuQuestion = Question(Screen.Text);
        byLine = wants != Wants.Key;
        (plan, step) = (picked, -1);
        said.Clear();
        Back();
        Show([], Wants.Nothing);
        Refresh();
    }
    static string Question(string text) => text[(text.LastIndexOf('\n') + 1)..];

    /// Looks what the bat does during "Run all", and starts the next step when it is back at its menu.
    void Next(Shot shot, bool ended)
    {
        if (ended)
        {
            int code = run!.ExitCode;
            Note(shot.Text, true);
            if (step < 0) { Finish("The menu did not come back"); return; }
            if (code != 0) { Finish($"Stopped: \"{plan![step].Label}\" ended with error {code}"); return; }
            Done();
            if (step == plan!.Count - 1) { Finish(null); return; }
            // Many bats close after one step. Start again for the next one.
            var left = plan.Skip(step + 1).ToList();
            run.Dispose();
            run = null;
            run = new BatConsole(file);
            (plan, step) = (left, -1);
            return;
        }
        // Only the keys are compared: some menus change their words, like "Sound: on".
        bool atMenu = shot.Wants is Wants.Line or Wants.Key && shot.Question == menuQuestion && shot.Choices.Select(c => c.Key).SequenceEqual(menuKeys);
        if (atMenu)
        {
            if (step >= 0) { Note(shot.Text); Done(); }
            if (step == plan!.Count - 1) { Finish(null); Show(shot.Choices, shot.Wants); return; }
            step++;
            (before, latest) = (shot.Text, "");
            kept.Clear();
            Show([], Wants.Nothing);
            run!.Answer(plan[step].Key, byLine);
            Tell("");
            return;
        }
        Note(shot.Text, shot.Wants != Wants.Nothing);
        if (shot.Wants == Wants.Pause) { Show([], Wants.Nothing); run!.Answer(" ", false); return; }
        bool asks = shot.Wants is Wants.Line or Wants.Key;
        Tell(asks ? " - waiting for you" : "");
        Show(shot.Choices, shot.Wants);
    }

    void Tell(string more) => Say(step < 0 ? "Waiting for the menu" + more : $"Step {done.Count + 1} of {done.Count + plan!.Count - step}: {plan[step].Label}{more}");

    /// Keeps what the step has written, without what was there before it.
    /// Screens the bat stops at are kept for sure. In between it may already be drawing its menu again.
    void Note(string text, bool keep = false)
    {
        if (step < 0) return;
        if (before != "" && text.StartsWith(before)) text = text[before.Length..];
        else if (!keep && BatConsole.Choices(text.Split("\r\n"), Wants.Line) is { Count: > 0 } l && l[0].Key == menuKeys[0]) return; // the menu, or the first part of it
        if (text.Trim() is { Length: > 0 } t && t != plan![step].Key) latest = text.Trim('\r', '\n'); else return;
        if (!keep) return;
        if (kept.Count > 0 && latest.StartsWith(kept[^1])) kept[^1] = latest; else kept.Add(latest);
    }

    readonly List<string> kept = [];

    void Done() { done.Add(Id(plan![step])); Record("Done"); }
    void Record(string how)
    {
        var text = kept.Count > 0 ? string.Join("\r\n\r\n", kept) : latest == "" ? "(It wrote nothing.)" : latest;
        said.Add($"===== {plan![step].Key}  {plan[step].Label}: {how}\r\n\r\n{text}");
    }

    /// Ends "Run all". Without a problem the ticks start fresh, otherwise the finished steps stay unticked.
    void Finish(string? problem)
    {
        if (problem != null && step >= 0) Record("Failed");
        int count = done.Count;
        if (problem == null) done.Clear();
        plan = null;
        var result = problem ?? (count == 1 ? "The step is done" : $"All {count} steps are done");
        if (run is { Ended: true }) End(result); else Say(result);
        finished = result;
        picked = null;
        ShowFile.Visibility = Visibility.Collapsed;
        ShowText("What the steps said", string.Join("\r\n\r\n\r\n", said));
    }
    string? finished; // stays in the title line until something else happens

    void End(string? how)
    {
        look.Stop();
        run?.Dispose();
        run = null;
        plan = null;
        finished = null;
        if (how == null) return;
        Say(how);
        RunButton.Content = "Run again";
        Show([], Wants.Nothing);
        Loaded1 = ReadFiles(); // it may have made new files
    }

    // ---- answering ----
    void Show(IReadOnlyList<Choice> choices, Wants w)
    {
        bool menu = plan == null && w is Wants.Line or Wants.Key && IsMenu(choices);
        if (!Options().Select(x => x.Choice).SequenceEqual(choices) || Options().Any(x => x.CanTick != menu)) Answers.ItemsSource = choices.Select(x => Make(x, menu)).ToList();
        ShowRunAll();
        AnswerBox.Visibility = run == null ? Visibility.Collapsed : Visibility.Visible;
        Hint.Text = w switch
        {
            Wants.Pause => "The bat waits for a key", Wants.AnyKey => "Goes on by itself, or with a key", Wants.Key => choices.Count > 0 ? "Click one, or type the key" : "Type the key",
            Wants.Line => choices.Count > 0 ? (plan == null && Options().Exists(x => x.CanTick) ? "Click one, or \"Run all in order\" for all ticked ones" : "Click one, or type an answer") : "The bat asks for an answer. Type it here", _ => "Nothing to answer right now"
        };
        if (w != wants && w is Wants.Line or Wants.Key && Preview.Visibility != Visibility.Visible) Typed.Focus();
        wants = w;
    }

    void Answer_Click(object o, RoutedEventArgs e) => Answer(((Option)((FrameworkElement)o).DataContext).Choice.Key);
    void Send_Click(object o, RoutedEventArgs e) => Answer(Typed.Text);
    void Typed_Key(object o, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; Answer(Typed.Text); } }

    void Answer(string text)
    {
        if (run == null) return;
        if (wants is Wants.AnyKey or Wants.Pause && text == "") text = " ";
        bool line = wants is not (Wants.Key or Wants.AnyKey or Wants.Pause);
        try { if (text != "" || line) run.Answer(text, line); }
        catch (Win32Exception x) { Say("The answer did not arrive. " + x.Message); return; }
        Typed.Clear();
        finished = null;
        Show([], Wants.Nothing);
    }

    void CloseBar_Click(object o, RoutedEventArgs e) => Close();
    void MinBar_Click(object o, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        int dark = 1;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4);
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}
