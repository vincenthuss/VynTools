using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Huewake;

public class Settings
{
    public bool On { get; set; } = true;
    public bool AutoGames { get; set; } = true;
    public bool StartWithPc { get; set; } = true;
    public int ShortcutMods { get; set; } = 3; // 1 Alt, 2 Ctrl, 4 Shift, 8 Windows
    public int ShortcutKey { get; set; } = 0x48; // H
    public bool PanelLeft { get; set; } // full screen: sliders on the left
    public bool NightOn { get; set; }
    public double NightStrength { get; set; } = 50;
    public bool NightTimed { get; set; }
    public int NightFrom { get; set; } = 21 * 60; // minutes since midnight
    public int NightTo { get; set; } = 7 * 60;
    public string? VibranceBy { get; set; } // nvidia, amd or default; null: the best one found
    public string? GamePreset { get; set; } // null: the sliders
    public string? IdlePreset { get; set; } // null: colors off
    public Look Current { get; set; } = new();
    public List<Look> Looks { get; set; } = [new() { Name = "170% saturation", Saturation = 170 }]; // what a new install starts with
    public Dictionary<string, string> Games { get; set; } = []; // exe name -> look name
}

public record TimeChoice(string Label, int Minutes) { public override string ToString() => Label; }

public record Choice(string Label, string? Preset) { public override string ToString() => Label; }

public partial class MainWindow : Window
{
    readonly Engine engine;
    readonly string file;
    readonly Settings s;
    readonly ScenePreview picture, wheel = ScenePreview.ColorWheel(320);
    readonly List<(Param p, Slider slider, TextBlock value)> rows = [];
    readonly DispatcherTimer applySoon = new() { Interval = TimeSpan.FromMilliseconds(20) };
    readonly DispatcherTimer saveSoon = new() { Interval = TimeSpan.FromMilliseconds(600) };
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(300) };
    bool loading, hotkey, otherTool;
    bool editing; // the user is changing sliders right now, so show those instead of the automatic preset
    string front = "", running = "";
    int missing;
    System.Windows.Forms.NotifyIcon? tray;
    public bool Quitting;
    int ticks;
    public string? ShotTo;

    public MainWindow(Engine engine, string dataDir)
    {
        this.engine = engine;
        file = Path.Combine(dataDir, "settings.json");
        s = Load();
        InitializeComponent();
        VersionText.Text = "Version " + typeof(App).Assembly.GetName().Version!.ToString(2);
        engine.UseVibrance(s.VibranceBy);
        cardName.Text = CardName(engine.VibranceBy);
        BuildSliders(Sliders, 2);
        Wheel.Fill = new ImageBrush(wheel.Bitmap);
        picture = new ScenePreview();
        picture.Load(null); // every start begins with the built-in scene
        ShowPicture();
        AutoGames.IsChecked = s.AutoGames;
        StartPc.IsChecked = s.StartWithPc;
        StartPc.Checked += StartPc_Click;
        StartPc.Unchecked += StartPc_Click;
        AutoGames.Checked += AutoGames_Click;
        AutoGames.Unchecked += AutoGames_Click;
        RefreshLooks(null);
        RefreshGames();
        ShowValues();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        SetUpNight();
        GameChoice.SelectionChanged += Choice_Changed;
        IdleChoice.SelectionChanged += Choice_Changed;
        Deactivated += (_, _) => StopKeys();
        PreviewMouseDown += (_, e) => { if (waiting && !KeyButton.IsMouseOver) StopKeys(); };
        PreviewKeyDown += Keys_Down;
        PreviewKeyUp += (_, e) => { if (waiting) e.Handled = true; };
        Deactivated += (_, _) => { if (editing) { editing = false; applySoon.Start(); } };

        applySoon.Tick += (_, _) => { applySoon.Stop(); ApplyNow(); };
        saveSoon.Tick += (_, _) => { saveSoon.Stop(); Save(); };
        watch.Tick += (_, _) => WatchFront();
        SystemEvents.DisplaySettingsChanged += DisplaysChanged;
        ContentRendered += (_, _) => { if (ShotTo != null) { Shot(ShotTo); Quit(); } };
        IsVisibleChanged += (_, _) => { if (IsVisible) ApplyNow(); else test?.Close(); };
        Closing += (_, e) =>
        {
            // When Huewake has a job in the background, closing the window only hides it.
            if (Quitting || !(s.AutoGames || s.StartWithPc || s.NightOn)) return;
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) =>
        {
            SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
            watch.Stop();
            tray?.Dispose();
            applySoon.Stop();
            Save();
            engine.Restore();
        };
    }

    /// Starts the work that also runs while the window is hidden.
    public void Begin()
    {
        new WindowInteropHelper(this).EnsureHandle();
        if (ShotTo == null)
        {
            bool withPc = s.StartWithPc;
            Task.Run(() => Autostart.Set(withPc));
            MakeTray();
            if (s.AutoGames) { running = GameFinder.Find(s.Games.Keys); s.On = running != "" || Preset(s.IdlePreset) != null; }
        }
        FindOtherTool();
        UpdateNight(true);
        ApplyNow();
        watch.Start();
    }

    public void Reveal() { Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); }
    void Quit() { Quitting = true; Close(); }

    void MakeTray()
    {
        using var ico = Application.GetResourceStream(new Uri("pack://application:,,,/Huewake.ico")).Stream;
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open Huewake", null, (_, _) => Reveal());
        menu.Items.Add("Quit", null, (_, _) => Quit());
        tray = new() { Icon = new System.Drawing.Icon(ico, System.Windows.Forms.SystemInformation.SmallIconSize), Text = "Huewake", ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) Reveal(); };
    }

    void WatchGames()
    {
        var now = GameFinder.Find(s.Games.Keys);
        if (now == "")
        {
            // Games often swap a splash screen for the real window, so wait for two empty looks.
            if (running == "" || ++missing < 2) return;
            running = "";
            s.On = Preset(s.IdlePreset) != null;
        }
        else
        {
            missing = 0;
            if (now == running) return;
            if (running == "") s.On = true;
            editing = false;
            running = now;
        }
        missing = 0;
        Changed();
    }

    void DisplaysChanged(object? o, EventArgs e) =>
        Dispatcher.BeginInvoke(() => { engine.RefreshDisplays(); cardName.Text = CardName(engine.VibranceBy); ApplyNow(); });

    // ---- settings ----
    Settings Load()
    {
        Settings r;
        try { r = File.Exists(file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)) ?? new() : new(); }
        catch (JsonException)
        {
            File.Copy(file, file + ".broken", true);
            r = new();
        }
        r.NightStrength = double.IsFinite(r.NightStrength) ? Math.Clamp(r.NightStrength, 0, 100) : 50;
        r.NightFrom = Math.Clamp(r.NightFrom, 0, 1439) / 15 * 15;
        r.NightTo = Math.Clamp(r.NightTo, 0, 1439) / 15 * 15;
        if (r.ShortcutKey is < 1 or > 254 || r.ShortcutMods is < 0 or > 15) (r.ShortcutMods, r.ShortcutKey) = (3, 0x48);
        r.Current ??= new(); r.Looks ??= []; r.Games ??= [];
        Param.Clamp(r.Current);
        r.Looks.ForEach(Param.Clamp);
        return r;
    }

    void Save()
    {
        if (test != null) return; // trying things out must not overwrite the real sliders

        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, true);
    }

    void Changed()
    {
        applySoon.Start();
        saveSoon.Stop();
        saveSoon.Start();
    }

    // ---- applying ----
    Look? Preset(string? name) => name == null ? null : s.Looks.Find(l => l.Name == name);

    /// The preset the sliders came from.
    Look? SliderPreset() => Preset(s.Current.Name) ?? s.Looks.Find(l => Param.All.All(p => p.Get(l) == p.Get(s.Current)));

    /// The picture gives up height when a warning or the night light times need room, so nothing has to scroll.
    void Main_SizeChanged(object o, SizeChangedEventArgs e)
    {
        double rest = MainContent.ActualHeight - PictureRow.ActualHeight;
        // As big as fits in 16:9 next to the name and status.
        double widest = (PictureRow.ActualWidth - 208) * 9 / 16;
        double height = Math.Clamp(Math.Floor(Math.Min(Main.ActualHeight - rest, widest)), 90, 400);
        if (Math.Abs(PictureRow.Height - height) < 1) return;
        PictureRow.Height = height;
        PictureBox.Width = Math.Round(height * 16 / 9);
    }

    /// Rounded corners for the picture.
    void Picture_SizeChanged(object o, SizeChangedEventArgs e) =>
        ((UIElement)o).Clip = new RectangleGeometry(new Rect(e.NewSize), 6, 6);

    /// The preset list takes all the room the rest of the panel leaves, but always fits four.
    void Side_SizeChanged(object o, SizeChangedEventArgs e)
    {
        double rest = SideContent.ActualHeight - Looks.ActualHeight;
        double height = Math.Max(100, Math.Floor(Side.ActualHeight - rest));
        if (Math.Abs(Looks.Height - height) < 1) return;
        Looks.Height = height;
        if (Looks.SelectedItem != null) Dispatcher.BeginInvoke(() => Looks.ScrollIntoView(Looks.SelectedItem));
    }

    /// Keeps the preset in use highlighted in the list.
    void Highlight(Look? used)
    {
        if (Looks.SelectedItem != used)
        {
            Looks.SelectedItem = used;
            if (used != null) Looks.ScrollIntoView(used);
        }
        DeleteLook.IsEnabled = CopyCode.IsEnabled = AddGame.IsEnabled = used != null;
    }

    /// The preset that should be on screen right now, or null for the sliders.
    Look? ActivePreset()
    {
        if (s.Games.TryGetValue(front, out var n) || (s.AutoGames && s.Games.TryGetValue(running, out n))) return Preset(n);
        return s.AutoGames ? Preset(running != "" ? s.GamePreset : s.IdlePreset) : null;
    }

    /// The look that is on screen, or null while the colors are off.
    Look? LookOnScreen() => !s.On || ShowNormal ? null : (editing || test != null ? null : ActivePreset()) ?? s.Current;

    /// A preset can have its own night light strength.
    double WantedStrength() => LookOnScreen() is { NightLight: >= 0 } l ? l.NightLight : s.NightStrength;

    public void ApplyNow()
    {
        var game = ActivePreset();
        if (editing || test != null) game = null;
        Highlight((s.On ? game : null) ?? SliderPreset());
        // Another preset brings its night light right away. Only the set times fade.
        if (WantedStrength() != strength) UpdateNight(true);
        ShowNight();
        ShowOverwrite();
        engine.Apply(LookOnScreen());

        Power.Content = s.On ? "Colors are on" : "Colors are off";
        Power.Background = s.On ? (Brush)FindResource("Accent") : new SolidColorBrush(Color.FromRgb(0x2F, 0x5B, 0xC0));
        Power.Foreground = s.On ? (Brush)FindResource("Bg") : (Brush)FindResource("Ink");
        ShowKeys();

        string? note = otherTool && engine.MatrixFailed ? "Another recolor app is open and is holding the screen colors. Close it and Huewake takes over."
            : engine.MatrixFailed ? "Something else is holding the screen colors. Close other recolor apps or the Windows Magnifier."
            : engine.RampFailed ? "This display refused the tone curve. HDR or another color tool may be blocking it."
            : engine.RampLimited ? "Windows only allows part of this tone curve. Unlocking needs admin rights and a restart of Windows."
            : otherTool ? "Another recolor app is open. Close it while you use Huewake, or the colors get mixed up."
            : s.NightOn && windowsNight ? "Night light in Windows is still on. Turn it off there and Huewake's night light takes over by itself."
            : s.On && windowsNight ? "Night light in Windows is on, so your colors look warmer than they should."
            : null;
        NightOpen.Visibility = note != null && note.StartsWith("Night light") ? Visibility.Visible : Visibility.Collapsed;
        NoticeText.Text = note ?? "";
        Unlock.Visibility = engine.RampLimited ? Visibility.Visible : Visibility.Collapsed;
        Notice.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
        // With colors on, Windows already recolors the picture along with the rest of the screen.
        if (!IsVisible) return;
        var shown = s.On && !ShowNormal ? null : s.Current;
        // The screen already has its night light, so the picture only shows the difference.
        var night = shown is { NightLight: >= 0 } && nightShown > 0
            ? Night.Gain(shown.NightLight).Zip(engine.NightGain, (own, now) => now > 0 ? own / now : 1).ToArray() : null;
        picture.Show(shown, night);
        wheel.Show(shown, night);
    }

    static readonly HashSet<string> RecolorApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "PlexusX", "vibranceGUI", "VibrantDeck", "flux", "f.lux", "LightBulb", "Iris", "Iris mini", "redshift", "redshift-gtk",
        "CareUEyes", "SunsetScreen", "NegativeScreen", "Gammy", "GammaControl", "Gamma Panel", "Magnify"
    };

    void FindOtherTool()
    {
        otherTool = false;
        foreach (var p in Process.GetProcesses())
            using (p) otherTool |= RecolorApps.Contains(p.ProcessName);
    }

    void WatchFront()
    {
        bool before = otherTool;
        if (++ticks % 20 == 0) FindOtherTool();
        if (s.AutoGames && test == null && ticks % 5 == 0) WatchGames();
        if (ticks % 20 == 0) engine.WatchCard(otherTool);
        bool settling = App.StartedWithWindows && ticks < 150; // about 45 seconds
        if (nightShown > 0 && ticks % (settling ? 4 : 20) == 0 && !engine.RampsIntact())
        {
            if (settling && running == "") engine.AdoptRamps();
            ApplyNow();
        }
        if (UpdateNight(false)) ApplyNow();
        var now = GameFinder.ExeOf(GetForegroundWindow());
        if (now == front && before == otherTool) return;
        front = now;
        ApplyNow();
    }

    // ---- sliders ----
    /// Icon, name and a line across, so the groups are easy to tell apart.
    DockPanel GroupHeading(string name, bool white)
    {
        var ink = white ? Brushes.White : (SolidColorBrush)FindResource("LogoDisc"); // white on top of the full screen picture
        var icon = new Viewbox
        {
            Width = 18, Height = 18, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new Canvas { Width = 256, Height = 256, Children = { new System.Windows.Shapes.Path { Data = (Geometry)FindResource("Icon" + name), Fill = ink } } }
        };
        return new DockPanel
        {
            Margin = new Thickness(0, 0, 0, 6),
            Children =
            {
                icon,
                new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = ink, VerticalAlignment = VerticalAlignment.Center },
                new Border { Height = 1, Background = white ? ink : (Brush)FindResource("Line"), Opacity = white ? .5 : 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 2, 0, 0) }
            }
        };
    }

    public void BuildSliders(Panel target, int columns)
    {
        foreach (var group in Param.All.GroupBy(p => p.Group))
        {
            target.Children.Add(GroupHeading(group.Key, columns == 1));
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns, Margin = new Thickness(-10, 0, -10, columns == 1 ? 13 : 15) };
            foreach (var p in group)
            {
                var value = new TextBlock { FontWeight = FontWeights.SemiBold };
                DockPanel.SetDock(value, Dock.Right);
                var top = new DockPanel { Background = Brushes.Transparent, ToolTip = p.Help, Children = { value, new TextBlock { Text = p.Label } } };
                var slider = new Slider
                {
                    Minimum = -1, Maximum = 1, Value = p.ToPosition(p.Get(s.Current)), LargeChange = .1, ToolTip = p.Help,
                    Tag = p.OnlyUp ? "NoMark" : null
                };
                System.Windows.Automation.AutomationProperties.SetName(slider, p.Label);
                slider.ValueChanged += (_, e) =>
                {
                    if (loading) return;
                    double v = p.FromPosition(e.NewValue);
                    if (!p.OnlyUp && v == p.Default && e.NewValue != p.ToPosition(v)) { slider.Value = p.ToPosition(v); return; } // snap
                    value.Text = v.ToString(p.Format);
                    System.Windows.Automation.AutomationProperties.SetItemStatus(slider, value.Text);
                    p.Set(s.Current, v);
                    editing = true;
                    test?.SliderMoved();
                    Changed();
                };
                slider.PreviewMouseDoubleClick += (_, e) => { slider.Value = p.ToPosition(p.Default); e.Handled = true; };
                // Arrow keys move by exactly one step of the value.
                slider.PreviewKeyDown += (_, e) =>
                {
                    int by = e.Key is Key.Right or Key.Up ? 1 : e.Key is Key.Left or Key.Down ? -1 : 0;
                    if (by == 0) return;
                    slider.Value = p.ToPosition(Math.Clamp(p.Get(s.Current) + by * p.Step, p.Min, p.Max));
                    e.Handled = true;
                };
                if (p.Label == "Vibrance boost") top.Children.Add(CardButton());
                grid.Children.Add(new StackPanel { Margin = new Thickness(10, 0, 10, columns == 1 ? 10 : 8), Children = { top, slider } });
                rows.Add((p, slider, value));
            }
            target.Children.Add(grid);
        }
    }

    // ---- what makes the vibrance ----
    readonly TextBlock cardName = new(); // every card button shows this text

    static string CardName(string card) => card == Engine.Nvidia ? "NVIDIA" : card == Engine.AmdCard ? "AMD" : "Default";

    Button CardButton()
    {
        var b = new Button
        {
            Style = (Style)FindResource("KeyBox"), FontSize = 11, Padding = new Thickness(6, 0, 6, 1), Height = 18, Margin = new Thickness(8, 1, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Your graphics card. Default works with every card."
        };
        b.SetBinding(ContentProperty, new System.Windows.Data.Binding("Text") { Source = cardName });
        System.Windows.Automation.AutomationProperties.SetName(b, "Graphics card");
        b.Click += (_, _) =>
        {
            var menu = new ContextMenu { Style = (Style)FindResource("DarkMenu"), PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 3 };
            foreach (var card in new[] { Engine.Nvidia, Engine.AmdCard, Engine.Default })
            {
                var i = new MenuItem
                {
                    Style = (Style)FindResource("DarkItem"), Header = CardName(card) + (engine.Has(card) ? "" : " (not found)"),
                    IsEnabled = engine.Has(card), IsChecked = card == engine.VibranceBy
                };
                i.Click += (_, _) =>
                {
                    s.VibranceBy = card;
                    engine.UseVibrance(card);
                    cardName.Text = CardName(engine.VibranceBy);
                    Changed();
                };
                menu.Items.Add(i);
            }
            menu.IsOpen = true;
        };
        return b;
    }

    void ShowValues()
    {
        loading = true;
        foreach (var (p, slider, value) in rows)
        {
            slider.Value = p.ToPosition(p.Get(s.Current));
            value.Text = p.Get(s.Current).ToString(p.Format);
            System.Windows.Automation.AutomationProperties.SetItemStatus(slider, value.Text);
        }
        loading = false;
    }

    // ---- title bar ----
    void CloseBar_Click(object o, RoutedEventArgs e) => Close();
    void MinBar_Click(object o, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    // ---- shortcut ----
    bool waiting; // for the user to press new keys
    string? keyNote;

    bool Register(int mods, int key)
    {
        var h = new WindowInteropHelper(this).Handle;
        UnregisterHotKey(h, 1);
        return RegisterHotKey(h, 1, 0x4000 | (uint)mods, (uint)key); // 0x4000: holding the keys does not repeat
    }

    void Key_Click(object o, RoutedEventArgs e)
    {
        if (waiting) { StopKeys(); return; }
        waiting = true;
        keyNote = null;
        UnregisterHotKey(new WindowInteropHelper(this).Handle, 1); // or pressing the current keys would switch the colors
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
            saveSoon.Stop();
            saveSoon.Start();
        }
        ShowKeys();
    }

    void ShowKeys()
    {
        KeyButton.Content = waiting ? "Press keys" : KeysName(s.ShortcutMods, s.ShortcutKey);
        KeyButton.Tag = waiting ? "Waiting" : null;
        KeyNote.Text = waiting ? keyNote ?? "" : hotkey ? "" : "Taken by another program:";
        KeyNote.Visibility = KeyNote.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        GameMode.Inlines.Clear();
        GameMode.Visibility = waiting || s.AutoGames ? Visibility.Visible : Visibility.Collapsed;
        GameMode.Inlines.Add(waiting ? "Esc cancels" : "Game mode ");
        if (!waiting) GameMode.Inlines.Add(new System.Windows.Documents.Run(running == "" ? "OFF" : "ON") { FontWeight = FontWeights.Bold });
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

    // ---- buttons ----
    void Toggle() { s.On = !s.On; Changed(); }
    void Power_Click(object o, RoutedEventArgs e) => Toggle();
    void Unlock_Click(object o, RoutedEventArgs e) => App.AskUnlock();
    void Reset_Click(object o, RoutedEventArgs e) => ResetSliders();
    public void ResetSliders() { s.Current = new(); Looks.SelectedItem = null; NewName.Text = ""; UseCurrent(); test?.SliderMoved(); }

    // ---- picture ----
    void ShowPicture()
    {
        Preview.Source = picture.Bitmap;
        // The user's own image is shown whole, the built-in scene fills the frame.
        Preview.Stretch = picture.File == null ? Stretch.UniformToFill : Stretch.Uniform;
        OwnScene.Visibility = picture.File == null ? Visibility.Collapsed : Visibility.Visible;
    }

    void Upload_Click(object o, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Title = "Choose an image", Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.jxr|All files|*.*" };
        if (d.ShowDialog(this) != true) return;
        if (!picture.Load(d.FileName))
        {
            Ask.Show(this, "This file could not be opened as an image", "PNG and JPG always work.", "OK");
            return;
        }
        PictureChanged();
    }

    void OwnScene_Click(object o, RoutedEventArgs e) { picture.Load(null); PictureChanged(); }
    void PictureChanged() { ShowPicture(); ApplyNow(); }

    // ---- test mode ----
    TestWindow? test;
    public bool ShowNormal;
    public bool PanelLeft { get => s.PanelLeft; set => s.PanelLeft = value; }

    void Test_Click(object o, RoutedEventArgs e)
    {
        var before = s.Current.Copy();
        bool wasOn = s.On;
        int mainRows = rows.Count;
        Save();
        s.On = true;
        BitmapSource full;
        try { full = picture.Full(); }
        catch (IOException) { picture.Load(null); PictureChanged(); full = picture.Full(); } // image was moved or deleted
        test = new TestWindow(this, full, picture.File != null) { Owner = this, WindowStartupLocation = WindowStartupLocation.Manual, Left = Left, Top = Top };
        var w = test;
        ShowValues();
        w.Loaded += (_, _) => w.WindowState = WindowState.Maximized;
        ApplyNow();
        w.ShowDialog();

        rows.RemoveRange(mainRows, rows.Count - mainRows);
        test = null;
        ShowNormal = false;
        s.On = wasOn;
        if (!w.Keep) s.Current = before;
        ShowValues();
        Changed();
    }
    void AutoGames_Click(object o, RoutedEventArgs e)
    {
        s.AutoGames = AutoGames.IsChecked == true;
        running = "";
        editing = false;
        if (s.AutoGames && Preset(s.IdlePreset) != null) s.On = true;
        ShowChoices();
        Changed();
    }

    // ---- night light ----
    /// Set by a test, to try night light while the Windows one is on.
    public static bool IgnoreWindowsNight;
    double nightShown;
    double strength; // what the look on screen asks for
    bool windowsNight;

    void SetUpNight()
    {
        NightBox.IsChecked = s.NightOn;
        NightWhen.ItemsSource = new[] { "All the time", "At set times" };
        NightWhen.SelectedIndex = s.NightTimed ? 1 : 0;
        var times = Enumerable.Range(0, 96).Select(i => new TimeChoice(DateTime.Today.AddMinutes(i * 15).ToString("t"), i * 15)).ToList();
        NightFrom.ItemsSource = times;
        NightTo.ItemsSource = times;
        NightFrom.SelectedItem = times.Find(t => t.Minutes == s.NightFrom);
        NightTo.SelectedItem = times.Find(t => t.Minutes == s.NightTo);
        ShowNight();
        NightBox.Checked += Night_Changed;
        NightBox.Unchecked += Night_Changed;
        NightSlider.ValueChanged += NightSlider_Changed;
        NightWhen.SelectionChanged += Night_Changed;
        NightFrom.SelectionChanged += Night_Changed;
        NightTo.SelectionChanged += Night_Changed;
    }

    void ShowNight()
    {
        bool was = loading;
        loading = true;
        NightSlider.Value = WantedStrength(); // what is on screen now
        loading = was;
        NightValue.Text = $"{NightSlider.Value:0}%";
        NightPanel.IsEnabled = s.NightOn;
        NightPanel.Opacity = s.NightOn ? 1 : .45;
        NightTimes.Visibility = s.NightTimed ? Visibility.Visible : Visibility.Collapsed;
    }

    /// With colors on, this only changes the sliders in use. The normal strength stays, to go back to when they are off.
    void NightSlider_Changed(object o, RoutedPropertyChangedEventArgs<double> e)
    {
        if (loading) return;
        if (LookOnScreen() == null) s.NightStrength = e.NewValue;
        else
        {
            editing = true;
            s.Current.NightLight = e.NewValue;
            ShowValues();
        }
        ShowNight();
        UpdateNight(true);
        Changed();
    }

    void Night_Changed(object o, RoutedEventArgs e)
    {
        s.NightOn = NightBox.IsChecked == true;
        s.NightTimed = NightWhen.SelectedIndex == 1;
        if (NightFrom.SelectedItem is TimeChoice from) s.NightFrom = from.Minutes;
        if (NightTo.SelectedItem is TimeChoice to) s.NightTo = to.Minutes;
        ShowNight();
        UpdateNight(true);
        Changed();
    }

    /// Moves night light towards where it should be now: at once, or in a soft fade. True when something changed.
    bool UpdateNight(bool atOnce)
    {
        bool before = windowsNight;
        if (atOnce || ticks % 5 == 0) windowsNight = !IgnoreWindowsNight && Night.WindowsIsOn();
        var t = DateTime.Now;
        bool wanted = s.NightOn && !windowsNight && (!s.NightTimed || Night.InTime(t.Hour * 60 + t.Minute, s.NightFrom, s.NightTo));
        if (atOnce) strength = WantedStrength();
        double goal = wanted ? strength : 0;
        if (nightShown == goal) return before != windowsNight;
        nightShown = atOnce ? goal : nightShown < goal ? Math.Min(goal, nightShown + 5) : Math.Max(goal, nightShown - 5);
        engine.NightGain = Night.Gain(nightShown);
        return true;
    }

    void NightOpen_Click(object o, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("ms-settings:nightlight") { UseShellExecute = true });

    // ---- automatic presets ----
    void ShowChoices()
    {
        loading = true;
        void Fill(ComboBox box, string first, string? chosen)
        {
            var items = s.Looks.Select(l => new Choice(l.Name, l.Name)).Prepend(new Choice(first, null)).ToList();
            box.ItemsSource = items;
            box.SelectedItem = items.Find(c => c.Preset == chosen) ?? items[0];
            box.IsEnabled = s.AutoGames;
        }
        Fill(GameChoice, "My sliders", s.GamePreset);
        Fill(IdleChoice, "Off (normal colors)", s.IdlePreset);
        loading = false;
    }

    void Choice_Changed(object o, SelectionChangedEventArgs e)
    {
        if (loading) return;
        s.GamePreset = (GameChoice.SelectedItem as Choice)?.Preset;
        s.IdlePreset = (IdleChoice.SelectedItem as Choice)?.Preset;
        editing = false;
        if (o == IdleChoice && running == "") s.On = s.IdlePreset != null;
        Changed();
    }

    void StartPc_Click(object o, RoutedEventArgs e)
    {
        s.StartWithPc = StartPc.IsChecked == true;
        if (s.StartWithPc) Autostart.ClearBlock();
        Autostart.Set(s.StartWithPc);
        Changed();
    }

    void UseCurrent()
    {
        editing = true;
        ShowValues();
        DeleteLook.IsEnabled = CopyCode.IsEnabled = AddGame.IsEnabled = Looks.SelectedItem != null;
        Changed();
    }

    void Looks_Click(object o, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Looks, (DependencyObject)e.OriginalSource) is ListBoxItem) PickLook();
    }
    void Looks_Key(object o, KeyEventArgs e) { if (e.Key is Key.Up or Key.Down or Key.Enter or Key.Home or Key.End) PickLook(); }

    void PickLook()
    {
        if (Looks.SelectedItem is not Look l) return;
        s.Current = l.Copy();
        NewName.Text = l.Name;
        UseCurrent();
    }

    void RefreshLooks(Look? select)
    {
        Looks.ItemsSource = null;
        Looks.ItemsSource = s.Looks;
        Looks.SelectedItem = select;
        ShowChoices();
        DeleteLook.IsEnabled = CopyCode.IsEnabled = AddGame.IsEnabled = select != null;
    }

    void Save_Click(object o, RoutedEventArgs e)
    {
        var name = NewName.Text.Trim();
        if (name == "") { NewName.Focus(); return; }
        name = FreeName(name);
        var look = s.Current.Copy(name);
        s.Current.Name = name;
        s.Looks.Add(look);
        RefreshLooks(look);
        Changed();
    }

    /// Only the preset the sliders came from can be overwritten, and only when something is different.
    void ShowOverwrite()
    {
        var from = Preset(s.Current.Name);
        OverwriteLook.IsEnabled = from != null && Param.All.Any(p => p.Get(from) != p.Get(s.Current));
        OverwriteLook.ToolTip = from == null ? "Select a preset and change it first."
            : OverwriteLook.IsEnabled ? $"Saves your changes in \"{from.Name}\"." : $"Nothing has changed in \"{from.Name}\".";
    }

    void Overwrite_Click(object o, RoutedEventArgs e)
    {
        int at = s.Looks.FindIndex(l => l.Name == s.Current.Name);
        if (at < 0) return;
        s.Looks[at] = s.Current.Copy();
        RefreshLooks(s.Looks[at]);
        Changed();
    }

    // ---- rename ----
    static Look? LookAt(ListBox list, MouseButtonEventArgs e) =>
        (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) as ListBoxItem)?.Content as Look;

    // A right click must not select another preset.
    void Looks_RightDown(object o, MouseButtonEventArgs e) => e.Handled = true;

    void Looks_RightUp(object o, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (LookAt(Looks, e) is not { } look) return;
        var rename = new MenuItem { Style = (Style)FindResource("DarkItem"), Header = "Rename" };
        rename.Click += (_, _) => { if (Ask.Name(this, $"Rename \"{look.Name}\"", look.Name, "Rename") is { } name) Rename(look, name); };
        new ContextMenu { Style = (Style)FindResource("DarkMenu"), PlacementTarget = Looks, Items = { rename } }.IsOpen = true;
    }

    /// Everything that uses the preset keeps using it under the new name.
    void Rename(Look look, string name)
    {
        string old = look.Name;
        name = FreeName(ShareCode.CleanName(name), look);
        if (name == old || name == "") return;
        look.Name = name;
        if (s.Current.Name == old) { s.Current.Name = name; NewName.Text = name; }
        if (s.GamePreset == old) s.GamePreset = name;
        if (s.IdlePreset == old) s.IdlePreset = name;
        foreach (var exe in s.Games.Where(g => g.Value == old).Select(g => g.Key).ToList()) s.Games[exe] = name;
        RefreshLooks(Looks.SelectedItem as Look);
        RefreshGames();
        Changed();
    }

    // ---- share ----
    async void CopyCode_Click(object o, RoutedEventArgs e)
    {
        if (Looks.SelectedItem is not Look l) return;
        // What the sliders show, also when it is not saved yet.
        var look = (l.Name == s.Current.Name ? s.Current : l).Copy();
        // "Normal" means something else on another PC, so the real strength goes along.
        if (look.NightLight < 0) look.NightLight = s.NightOn ? s.NightStrength : 0;
        try { Clipboard.SetText(ShareCode.From(look)); }
        catch (COMException)
        {
            Ask.Show(this, "The code could not be copied", "Another program is using the clipboard. Try again.", "OK");
            return;
        }
        CopyCode.Content = "Copied";
        await Task.Delay(1500);
        CopyCode.Content = "Copy code";
    }

    void PasteCode_Click(object o, RoutedEventArgs e)
    {
        string text = "";
        try { text = Clipboard.GetText(); }
        catch (COMException) { }
        if (ShareCode.Read(text) is not { } look)
        {
            Ask.Show(this, "No working code found", "Copy the whole code first. It starts with HUE1-. Then click Paste code.", "OK");
            return;
        }
        look.Name = FreeName(look.Name);
        s.Looks.Add(look);
        RefreshLooks(look);
        PickLook();
        Looks.ScrollIntoView(look);
        if (look.NightLight > 0 && !s.NightOn
            && Ask.Show(this, "Turn on night light?", $"\"{look.Name}\" is made with {look.NightLight:0}% night light. Without it, the colors look different.", "Turn on", "Not now"))
            NightBox.IsChecked = true;
    }

    /// A name that is already taken gets a number: "test", "test 2", "test 3".
    string FreeName(string name, Look? self = null)
    {
        bool Taken(string n) => s.Looks.Exists(l => l != self && l.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(name)) return name;
        // Saving "test 2" again gives "test 3", not "test 2 2".
        int space = name.LastIndexOf(' ');
        if (space > 0 && int.TryParse(name[(space + 1)..], out _) && Taken(name[..space])) name = name[..space];
        int number = 2;
        while (Taken($"{name} {number}")) number++;
        return $"{name} {number}";
    }
    void Delete_Click(object o, RoutedEventArgs e)
    {
        if (Looks.SelectedItem is not Look l) return;
        var used = s.Games.Where(g => g.Value == l.Name).Select(g => g.Key).ToList();
        var from = used.ToList();
        if (s.GamePreset == l.Name) from.Add("If a game is open");
        if (s.IdlePreset == l.Name) from.Add("If no game is open");
        if (!Ask.Show(this, $"Delete the preset \"{l.Name}\"?", from.Count > 0 ? "This also removes it from: " + string.Join(", ", from) : null, "Delete", "Cancel")) return;
        used.ForEach(g => s.Games.Remove(g));
        if (s.GamePreset == l.Name) s.GamePreset = null;
        if (s.IdlePreset == l.Name)
        {
            s.IdlePreset = null;
            if (s.AutoGames && running == "") s.On = false;
        }
        s.Looks.Remove(l);
        RefreshLooks(null);
        RefreshGames();
        Changed();
    }

    // ---- games ----
    void AddGame_Click(object o, RoutedEventArgs e)
    {
        if (Looks.SelectedItem is not Look look) return;
        var menu = new ContextMenu { PlacementTarget = AddGame };
        void Item(string text, Action act)
        {
            var i = new MenuItem { Header = new TextBlock { Text = text } };
            i.Click += (_, _) => act();
            menu.Items.Add(i);
        }
        var open = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                var exe = p.MainWindowHandle != 0 ? GameFinder.ExeOf(p.MainWindowHandle) : "";
                if (exe != "" && exe != "huewake.exe") open.Add(exe);
            }
        foreach (var exe in open) Item(exe, () => Link(exe, look));
        menu.Items.Add(new Separator());
        Item("Browse for a program…", () =>
        {
            var d = new OpenFileDialog { Filter = "Programs|*.exe" };
            if (d.ShowDialog(this) == true) Link(Path.GetFileName(d.FileName).ToLowerInvariant(), look);
        });
        menu.IsOpen = true;
    }

    void Link(string exe, Look look) { s.Games[exe] = look.Name; RefreshGames(); Changed(); }

    void RefreshGames()
    {
        Games.Children.Clear();
        NoGames.Visibility = s.Games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (exe, look) in s.Games)
        {
            var x = new Button { Content = "Remove", Padding = new Thickness(8, 3, 8, 3), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            x.Click += (_, _) => { s.Games.Remove(exe); RefreshGames(); Changed(); };
            DockPanel.SetDock(x, Dock.Right);
            var text = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = exe, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = look, FontSize = 12, Foreground = (Brush)FindResource("Soft"), TextTrimming = TextTrimming.CharacterEllipsis }
                }
            };
            Games.Children.Add(new DockPanel { Margin = new Thickness(2, 0, 4, 8), Children = { x, text } });
        }
    }

    // ---- Windows ----
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        int dark = 1;
        DwmSetWindowAttribute(h, 20, ref dark, 4);
        hotkey = Register(s.ShortcutMods, s.ShortcutKey);
        HwndSource.FromHwnd(h)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg == 0x0312) { Toggle(); handled = true; }
            return 0;
        });
    }

    void Shot(string path)
    {
        var v = (FrameworkElement)Content;
        var bmp = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(Background, null, new Rect(0, 0, ActualWidth, ActualHeight));
        bmp.Render(bg);
        bmp.Render(v);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
    }

    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint kind);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint key);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}
