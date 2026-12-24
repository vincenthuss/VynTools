using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Chainwake;

public class Settings
{
    public int ShortcutMods { get; set; } = 3; // 1 Alt, 2 Ctrl, 4 Shift, 8 Windows
    public int ShortcutKey { get; set; } = 0x52; // R
    public Chain Current { get; set; } = new(); // its name is the preset it came from
    public List<Chain> Presets { get; set; } = [];
    public Dictionary<string, Dictionary<string, bool>> Ticks { get; set; } = []; // bat file, menu entry: runs with "Run all" or not
}

public partial class MainWindow : Window
{
    readonly string file;
    readonly Settings s;
    readonly ObservableCollection<Step> steps = [];
    readonly DispatcherTimer saveSoon = new() { Interval = TimeSpan.FromMilliseconds(600) };
    CancellationTokenSource? run; // not null while the chain runs
    bool loading, hotkey;
    public bool Quitting;
    public string? ShotTo;

    public MainWindow(string dataDir)
    {
        file = Path.Combine(dataDir, "settings.json");
        s = Load();
        InitializeComponent();
        VersionText.Text = "Version " + typeof(App).Assembly.GetName().Version!.ToString(2);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Steps.ItemsSource = steps;
        Repeat.ItemsSource = new[] { "Once", "Several times", "Until I stop it" };
        OnError.ItemsSource = new[] { "Stop the chain", "Go on with the next step" };
        ShowChain(s.Current);
        RefreshPresets();
        NewName.Text = s.Current.Name;

        Repeat.SelectionChanged += Option_Changed;
        OnError.SelectionChanged += Option_Changed;
        Rounds.TextChanged += Option_Changed;
        Rounds.LostFocus += (_, _) => Rounds.Text = s.Current.Rounds.ToString();
        Root.PreviewDragOver += Files_Over;
        Root.PreviewDragLeave += (_, _) => ShowTarget(false, null);
        Root.PreviewDrop += Files_Drop;
        Activated += (_, _) => { if (run == null) CheckFiles(); };
        Deactivated += (_, _) => StopKeys();
        PreviewMouseDown += (_, e) => { if (waiting && !KeyButton.IsMouseOver) StopKeys(); };
        PreviewKeyDown += Keys_Down;
        PreviewKeyUp += (_, e) => { if (waiting) e.Handled = true; };
        saveSoon.Tick += (_, _) => { saveSoon.Stop(); Save(); };
        ContentRendered += (_, _) => { if (ShotTo != null) { CheckFiles(); UpdateLayout(); Shot(ShotTo); Close(); } };
        Closing += (_, e) =>
        {
            if (run != null && !Quitting && !Ask.Show(this, "The chain is still running", "Closing Chainwake stops it. Programs it already started stay open.", "Close", "Cancel")) e.Cancel = true;
        };
        Closed += (_, _) => { run?.Cancel(); saveSoon.Stop(); if (ShotTo == null) Save(); };
        ShowRun();
    }

    /// Closes without asking, also when a bat file is open.
    public void Quit()
    {
        Quitting = true;
        foreach (var x in OwnedWindows.OfType<BatWindow>().ToList()) { x.Quitting = true; x.Close(); }
    }

    /// Shows a bat file in its own window. The chain waits meanwhile, because both would need the same files.
    void OpenBat_Click(object o, RoutedEventArgs e)
    {
        var x = StepOf(o);
        if (run != null) return;
        if (!File.Exists(x.File)) { CheckFiles(); return; }
        if (!s.Ticks.TryGetValue(x.File, out var ticks)) ticks = [];
        new BatWindow(x.File, ticks) { Owner = this }.ShowDialog();
        if (ticks.Count > 0) { s.Ticks[x.File] = ticks; SaveSoon(); }
        CheckFiles();
    }

    public void Reveal() { Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); }

    // ---- settings ----
    Settings Load()
    {
        Settings r;
        try { r = File.Exists(file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)) ?? new() : new(); }
        catch (JsonException) { File.Copy(file, file + ".broken", true); r = new(); }
        if (r.ShortcutKey is < 1 or > 254 || r.ShortcutMods is < 0 or > 15) (r.ShortcutMods, r.ShortcutKey) = (3, 0x52);
        r.Current ??= new();
        r.Ticks = (r.Ticks ?? []).Where(x => x.Value != null).ToDictionary(x => x.Key, x => x.Value);
        r.Presets = [.. (r.Presets ?? []).Where(p => p != null)];
        r.Current.Repair();
        r.Presets.ForEach(p => p.Repair());
        return r;
    }

    void Save()
    {
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, true);
    }

    void SaveSoon() { saveSoon.Stop(); saveSoon.Start(); }

    // ---- the chain ----
    void ShowChain(Chain c)
    {
        s.Current = c;
        loading = true;
        foreach (var x in steps) x.PropertyChanged -= Step_Changed;
        steps.Clear();
        foreach (var x in c.Steps) { x.PropertyChanged += Step_Changed; steps.Add(x); }
        Repeat.SelectedIndex = c.Repeat;
        Rounds.Text = c.Rounds.ToString();
        OnError.SelectedIndex = c.GoOnAfterError ? 1 : 0;
        loading = false;
        StepScroll.ScrollToTop();
        StepsChanged();
    }

    /// After steps were added, moved or removed.
    void StepsChanged()
    {
        s.Current.Steps = [.. steps];
        for (int i = 0; i < steps.Count; i++) { steps[i].Number = i + 1; steps[i].First = i == 0; steps[i].Last = i == steps.Count - 1; }
        CheckFiles();
        Edited();
    }

    /// The results of the last run no longer fit once the chain changes.
    void Edited()
    {
        Notice.Visibility = Visibility.Collapsed;
        finished = null;
        RoundsPanel.Visibility = s.Current.Repeat == Chain.Times ? Visibility.Visible : Visibility.Collapsed;
        ShowRun();
        SaveSoon();
    }

    void Step_Changed(object? o, PropertyChangedEventArgs e)
    {
        if (!loading && run == null && e.PropertyName is nameof(Step.Then) or nameof(Step.SecondsText)) SaveSoon();
    }

    /// Marks files that were moved or deleted before the chain needs them.
    void CheckFiles()
    {
        foreach (var x in steps)
        {
            x.ReadFolder();
            bool there = x.Exists();
            if (!there) x.Show("Failed", "File not found");
            else if (x is { State: "Failed", Detail: "File not found" }) x.Show("");
        }
    }

    void Option_Changed(object o, RoutedEventArgs e)
    {
        if (loading) return;
        s.Current.Repeat = Repeat.SelectedIndex;
        s.Current.GoOnAfterError = OnError.SelectedIndex == 1;
        if (int.TryParse(Rounds.Text, out int n)) s.Current.Rounds = Math.Clamp(n, 1, 9999);
        Edited();
    }

    void Seconds_Left(object o, RoutedEventArgs e) => (((FrameworkElement)o).DataContext as Step)?.Tidy();

    internal void Add(IEnumerable<string> files)
    {
        foreach (var f in files)
        {
            var x = Step.For(f);
            x.PropertyChanged += Step_Changed;
            steps.Add(x);
        }
        StepsChanged();
        StepScroll.ScrollToEnd();
    }

    void Add_Click(object o, RoutedEventArgs e)
    {
        // Shortcuts are kept as they are, because they can hold start options.
        var d = new OpenFileDialog { Title = "Choose files for the chain", Multiselect = true, DereferenceLinks = false, Filter = "All files|*.*|Programs and scripts|*.exe;*.lnk;*.url;*.bat;*.cmd;*.ps1;*.py;*.vbs;*.msi" };
        if (d.ShowDialog(this) == true && run == null) Add(d.FileNames);
    }

    void Files_Over(object o, DragEventArgs e)
    {
        bool ok = run == null && e.Data.GetDataPresent(DataFormats.FileDrop);
        // Only effects the source allows count, and some offer just a link.
        e.Effects = !ok ? DragDropEffects.None : (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : e.AllowedEffects & DragDropEffects.Link;
        ShowTarget(ok, ok ? SectionAt(e) : null);
        e.Handled = true;
    }

    /// Lights up the place where the files would go.
    void ShowTarget(bool ok, Section? into)
    {
        AddFiles.Tag = ok && into == null ? "Drop" : null;
        foreach (var x in steps.SelectMany(x => x.Sections)) x.Over = x == into;
    }

    /// The scripts or tools folder under the mouse. Over the bat file itself: the first one that takes one of the files.
    static Section? SectionAt(DragEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is FrameworkElement { DataContext: Section s }) return s;
            if (d is FrameworkElement { DataContext: Step { HasFolder: true } x })
                return x.Sections.FirstOrDefault(s => e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Any(s.Fits)) ?? x.Sections[0];
        }
        return null;
    }

    void Files_Drop(object o, DragEventArgs e)
    {
        ShowTarget(false, null);
        e.Handled = true;
        if (run != null || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        if (SectionAt(e) is { } x) AddInside(x, files); else Add(files);
    }

    // ---- the scripts and tools folders of a bat file ----
    internal void AddInside(Section x, string[] files)
    {
        ChangeFolder(x, _ => x.Add(files));
        var wrong = files.Where(f => !x.Fits(f)).Select(f => Path.GetFileName(f)).ToList();
        if (wrong.Count > 0 && Notice.Visibility != Visibility.Visible) Tell((x.Tools ? "Only files can go in there, no folders. Left out: " : "Only .bat, .cmd and .ps1 files can go in there. Left out: ") + string.Join(", ", wrong));
    }

    void ChangeFolder(Section x, Action<string> change)
    {
        if (run != null) return;
        string? problem = null;
        try { change(x.Folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { problem = e.Message; }
        x.Read();
        Edited();
        if (problem != null) Tell($"The {x.Title.ToLowerInvariant()} folder could not be changed. " + problem);
    }

    void Tell(string text) { NoticeText.Text = text; Notice.Visibility = Visibility.Visible; }

    void AddInside_Click(object o, RoutedEventArgs e)
    {
        var x = (Section)((FrameworkElement)o).DataContext;
        var d = new OpenFileDialog { Title = x.Tools ? "Choose tools and their files" : "Choose scripts", Multiselect = true, Filter = x.Tools ? "All files|*.*" : "Scripts|*.bat;*.cmd;*.ps1" };
        if (d.ShowDialog(this) == true) AddInside(x, d.FileNames);
    }

    static Inner InnerOf(object o) => (Inner)((FrameworkElement)o).DataContext;
    void InnerUp_Click(object o, RoutedEventArgs e) => MoveInside(InnerOf(o), -1);
    void InnerDown_Click(object o, RoutedEventArgs e) => MoveInside(InnerOf(o), 1);
    internal void MoveInside(Inner i, int by) => ChangeFolder(i.Owner, f => ScriptFolder.Move(f, i.Name, by));
    void InnerRemove_Click(object o, RoutedEventArgs e) { var i = InnerOf(o); ChangeFolder(i.Owner, f => ScriptFolder.Remove(f, i.Name)); }

    static Step StepOf(object o) => (Step)((FrameworkElement)o).DataContext;
    void Up_Click(object o, RoutedEventArgs e) => MoveStep(steps.IndexOf(StepOf(o)), -1);
    void Down_Click(object o, RoutedEventArgs e) => MoveStep(steps.IndexOf(StepOf(o)), 1);
    void MoveStep(int at, int by)
    {
        if (at < 0 || at + by < 0 || at + by >= steps.Count) return;
        steps.Move(at, at + by);
        StepsChanged();
    }

    void Remove_Click(object o, RoutedEventArgs e)
    {
        var x = StepOf(o);
        x.PropertyChanged -= Step_Changed;
        steps.Remove(x);
        StepsChanged();
    }

    void Clear_Click(object o, RoutedEventArgs e)
    {
        if (!MayReplace("Clear the chain?")) return;
        NewName.Text = "";
        ShowChain(new());
        ShowPreset();
    }

    // ---- dragging a step: it moves along with the mouse ----
    const double RowHeight = 50;
    Step? held;
    Point heldAt;
    bool dragging;

    void Steps_Down(object o, MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d != null && d != Steps; d = VisualTreeHelper.GetParent(d))
            if (d is Button or ComboBox or TextBox) return;
        held = (e.OriginalSource as FrameworkElement)?.DataContext as Step;
        heldAt = e.GetPosition(Steps);
    }

    void Steps_Move(object o, MouseEventArgs e)
    {
        if (held == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { held = null; return; }
        double y = e.GetPosition(Steps).Y;
        if (!dragging)
        {
            if (Math.Abs(y - heldAt.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragging = true;
            Steps.CaptureMouse();
            Mouse.OverrideCursor = Cursors.SizeNS;
        }
        double inView = e.GetPosition(StepScroll).Y;
        if (inView < 0) StepScroll.LineUp(); else if (inView > StepScroll.ActualHeight) StepScroll.LineDown();
        // Steps can differ in height. One moves on only when it then ends up under the mouse, so it never jumps back and forth.
        for (int at = steps.IndexOf(held); at >= 0; at = steps.IndexOf(held))
        {
            Steps.UpdateLayout();
            FrameworkElement? Row(int i) => Steps.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement;
            double Top(FrameworkElement r) => r.TranslatePoint(new Point(), Steps).Y;
            if (Row(at) is not { } me) break;
            if (Row(at + 1) is { } next && y >= Top(me) + next.ActualHeight) MoveStep(at, 1);
            else if (Row(at - 1) is { } before && y < Top(me) && y < Top(before) + me.ActualHeight) MoveStep(at, -1);
            else break;
        }
    }

    void Steps_Up(object o, MouseButtonEventArgs e) { held = null; if (dragging) Steps.ReleaseMouseCapture(); }
    void Steps_Lost(object o, MouseEventArgs e)
    {
        if (!dragging || Steps.IsMouseCaptured) return;
        dragging = false;
        held = null;
        Mouse.OverrideCursor = null;
    }

    /// The wheel always scrolls the list, and never changes a choice by accident.
    void Steps_Wheel(object o, MouseWheelEventArgs e)
    {
        if (Mouse.Captured is ComboBox) return; // an open list scrolls itself
        StepScroll.ScrollToVerticalOffset(StepScroll.VerticalOffset - e.Delta / 120.0 * RowHeight);
        e.Handled = true;
    }

    // ---- running ----
    string? finished; // how the last run ended
    int round, done;

    void Run_Click(object o, RoutedEventArgs e) => Toggle();
    async void Toggle()
    {
        if (run != null) { run.Cancel(); return; }
        if (steps.Count == 0 || OwnedWindows.Count > 0) return;
        foreach (var x in steps) x.Tidy();
        Notice.Visibility = Visibility.Collapsed;
        run = new();
        (round, done) = (1, 0);
        ShowRun();
        try
        {
            bool good = await Runner.Run(s.Current, (r, n) =>
            {
                (round, done) = (r, n);
                ShowRun();
                if (n < steps.Count) (Steps.ItemContainerGenerator.ContainerFromIndex(n) as FrameworkElement)?.BringIntoView();
            }, run.Token);
            finished = good ? "done" : "failed";
            if (!good)
            {
                var broken = steps.Where(x => x.State == "Failed").ToList();
                NoticeText.Text = broken.Count == 0 ? "A step failed in an earlier round."
                    : (s.Current.GoOnAfterError ? "Some steps did not work. " : "The chain stopped. ") + string.Join("  ", broken.Select(x => $"{x.Name}: {x.Detail.TrimEnd('.')}."));
                Notice.Visibility = Visibility.Visible;
            }
        }
        catch (OperationCanceledException) { finished = "stopped"; }
        finally
        {
            run.Dispose();
            run = null;
            ShowRun();
        }
    }

    void ShowRun()
    {
        bool on = run != null;
        int count = steps.Count;
        RunButton.Content = on ? "Stop" : "Run chain";
        RunButton.IsEnabled = count > 0;
        RunButton.Background = count > 0 ? (Brush)FindResource("Accent") : new SolidColorBrush(Color.FromRgb(0x3A, 0x4D, 0x47));
        RunButton.Foreground = (Brush)FindResource(count > 0 ? "Bg" : "Ink");
        ClearChain.IsEnabled = !on && count > 0;
        Steps.IsEnabled = Options.IsEnabled = Side.IsEnabled = AddFiles.IsEnabled = !on;
        Empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool result = on || finished != null;
        RingBig.Text = result ? $"{done}/{count}" : count.ToString();
        RingSmall.Text = on ? s.Current.Repeat == Chain.Once ? "running" : $"round {round}" : finished ?? (count == 1 ? "step" : "steps");
        Ring.Data = Arc(result && count > 0 ? (double)done / count : 0);
        Ring.Stroke = (Brush)FindResource(finished == "failed" && !on ? "Bad" : "Accent");
        ShowKeys();
    }

    /// Part of a circle, clockwise from the top.
    static Geometry Arc(double part)
    {
        const double c = 62, r = 56;
        if (part <= 0) return Geometry.Empty;
        if (part >= 1) return new EllipseGeometry(new Point(c, c), r, r);
        double a = part * 2 * Math.PI;
        return new PathGeometry([new PathFigure(new Point(c, c - r), [new ArcSegment(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)), new Size(r, r), 0, part > .5, SweepDirection.Clockwise, true)], false)]);
    }

    // ---- presets ----
    Chain? LoadedPreset() => s.Current.Name == "" ? null : s.Presets.Find(p => p.Name == s.Current.Name);

    /// Asks before a chain that is not saved anywhere gets lost.
    bool MayReplace(string question)
    {
        if (steps.Count == 0 || s.Presets.Exists(p => p.Same(s.Current))) return true;
        return Ask.Show(this, question, LoadedPreset() is { } l ? $"Your changes to \"{l.Name}\" are not saved." : "This chain is not saved as a preset.", "Don't save", "Cancel");
    }

    void RefreshPresets()
    {
        Presets.ItemsSource = null;
        Presets.ItemsSource = s.Presets;
        NoPresets.Visibility = s.Presets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowPreset();
    }

    /// Keeps the loaded preset highlighted.
    void ShowPreset()
    {
        Presets.SelectedItem = LoadedPreset();
        if (Presets.SelectedItem != null) Presets.ScrollIntoView(Presets.SelectedItem);
        DeletePreset.IsEnabled = Presets.SelectedItem != null;
        ShowSave();
    }

    bool SavesOver() => LoadedPreset() is { } l && l.Name.Equals(NewName.Text.Trim(), StringComparison.OrdinalIgnoreCase);
    void ShowSave()
    {
        SavePreset.Content = SavesOver() ? "Save changes" : "Save preset";
        SaveHint.Text = SavesOver() ? "Type another name to save a new one" : "Save the current chain as";
    }
    void Name_Changed(object o, TextChangedEventArgs e) => ShowSave();
    void Name_Key(object o, KeyEventArgs e) { if (e.Key == Key.Enter) Save_Click(o, e); }

    void Presets_Click(object o, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Presets, (DependencyObject)e.OriginalSource) is ListBoxItem) PickPreset();
    }
    void Presets_Key(object o, KeyEventArgs e) { if (e.Key is Key.Up or Key.Down or Key.Enter or Key.Home or Key.End) PickPreset(); }

    void PickPreset()
    {
        if (Presets.SelectedItem is not Chain p) return;
        if (p == LoadedPreset() && p.Same(s.Current)) return;
        if (MayReplace($"Open \"{p.Name}\"?"))
        {
            ShowChain(p.Copy());
            NewName.Text = p.Name;
        }
        ShowPreset();
    }

    void Save_Click(object o, RoutedEventArgs e)
    {
        var name = NewName.Text.Trim();
        if (name == "") { NewName.Focus(); return; }
        if (SavesOver())
        {
            var old = LoadedPreset()!;
            s.Presets[s.Presets.IndexOf(old)] = s.Current.Copy(old.Name);
        }
        else
        {
            s.Current.Name = FreeName(name);
            s.Presets.Add(s.Current.Copy());
        }
        NewName.Text = s.Current.Name;
        RefreshPresets();
        saveSoon.Stop();
        Save();
    }

    /// A name that is already taken gets a number: "test", "test 2", "test 3".
    string FreeName(string name)
    {
        bool Taken(string n) => s.Presets.Exists(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(name)) return name;
        int space = name.LastIndexOf(' ');
        if (space > 0 && int.TryParse(name[(space + 1)..], out _) && Taken(name[..space])) name = name[..space];
        int number = 2;
        while (Taken($"{name} {number}")) number++;
        return $"{name} {number}";
    }

    void Delete_Click(object o, RoutedEventArgs e)
    {
        if (LoadedPreset() is not { } p || !Ask.Show(this, $"Delete the preset \"{p.Name}\"?", "Your files stay where they are.", "Delete", "Cancel")) return;
        s.Presets.Remove(p);
        s.Current.Name = "";
        RefreshPresets();
        SaveSoon();
    }

    // ---- title bar ----
    void CloseBar_Click(object o, RoutedEventArgs e) => Close();
    void MinBar_Click(object o, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    // ---- shortcut ----
    bool waiting; // for the user to press new keys
    string? keyNote;

    bool Register(int mods, int key)
    {
        if (ShotTo != null) return true;
        var h = new WindowInteropHelper(this).Handle;
        UnregisterHotKey(h, 1);
        return RegisterHotKey(h, 1, 0x4000 | (uint)mods, (uint)key); // 0x4000: holding the keys does not repeat
    }

    void Key_Click(object o, RoutedEventArgs e)
    {
        if (waiting) { StopKeys(); return; }
        waiting = true;
        keyNote = null;
        UnregisterHotKey(new WindowInteropHelper(this).Handle, 1); // or pressing the current keys would run the chain
        KeyButton.Focus();
        ShowKeys();
    }

    void StopKeys()
    {
        if (!waiting) return;
        waiting = false;
        hotkey = Register(s.ShortcutMods, s.ShortcutKey);
        ShowKeys();
    }

    void Keys_Down(object o, KeyEventArgs e)
    {
        if (!waiting) return;
        e.Handled = true;
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, _ => e.Key };
        int mods = (int)Keyboard.Modifiers; // same numbers as Windows uses
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None) return;
        if (key == Key.Escape) { StopKeys(); return; }
        int vk = KeyInterop.VirtualKeyFromKey(key);
        string name = KeysName(mods, vk);
        // Plain keys would stop working everywhere else, and so would the ones everybody needs.
        if ((mods & ~4) == 0 && key is < Key.F1 or > Key.F24) keyNote = "Add Ctrl or Alt to that key.";
        else if (mods == 1 && key is Key.F4 or Key.Tab || mods == 2 && key is Key.A or Key.C or Key.V or Key.X or Key.Y or Key.Z or Key.S)
            keyNote = name + " is needed elsewhere.";
        else if (!Register(mods, vk)) keyNote = name + " is taken. Try another.";
        else
        {
            (s.ShortcutMods, s.ShortcutKey) = (mods, vk);
            waiting = false;
            hotkey = true;
            SaveSoon();
        }
        ShowKeys();
    }

    void ShowKeys()
    {
        KeyButton.Content = waiting ? "Press keys" : KeysName(s.ShortcutMods, s.ShortcutKey);
        KeyButton.Tag = waiting ? "Waiting" : null;
        KeyNote.Text = waiting ? keyNote ?? "" : hotkey ? "" : "Taken by another program:";
        KeyNote.Visibility = KeyNote.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        KeyText.Text = waiting ? "Esc cancels" : run != null ? "stops it" : "runs the chain";
    }

    static string KeysName(int mods, int vk)
    {
        var key = KeyInterop.KeyFromVirtualKey(vk);
        uint letter = MapVirtualKey((uint)vk, 2) & 0xFFFF;
        string name = key is >= Key.NumPad0 and <= Key.NumPad9 ? "Num " + (key - Key.NumPad0)
            : key == Key.PageUp ? "Page Up" : key == Key.PageDown ? "Page Down" : key == Key.Return ? "Enter" : key == Key.Back ? "Backspace"
            : letter > 32 ? char.ToUpper((char)letter).ToString() : key.ToString();
        return ((mods & 2) != 0 ? "Ctrl+" : "") + ((mods & 1) != 0 ? "Alt+" : "") + ((mods & 4) != 0 ? "Shift+" : "") + ((mods & 8) != 0 ? "Win+" : "") + name;
    }

    // ---- Windows ----
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        int dark = 1;
        DwmSetWindowAttribute(h, 20, ref dark, 4);
        hotkey = Register(s.ShortcutMods, s.ShortcutKey);
        ShowKeys();
        HwndSource.FromHwnd(h)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg == 0x0312) { Toggle(); handled = true; }
            return 0;
        });
    }

    void Shot(string path)
    {
        var bmp = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(Background, null, new Rect(0, 0, ActualWidth, ActualHeight));
        bmp.Render(bg);
        bmp.Render((FrameworkElement)Content);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
    }

    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint kind);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint key);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}
