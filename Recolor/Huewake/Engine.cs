using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Huewake;

/// Talks to Windows and the NVIDIA or AMD driver. Always used from the UI thread.
public class Engine
{
    /// A card level that Huewake has changed: what it was before, and what Huewake made of it.
    public class Level { public int From { get; set; } public int Wrote { get; set; } }

    /// Only what is changed right now. Empty means everything on screen is the user's own.
    public class Saved
    {
        public Dictionary<string, ushort[]> Ramps { get; set; } = [];
        public Dictionary<string, Level> Levels { get; set; } = [];
    }

    /// One monitor on a card.
    record Output(string Key, string Card, int Normal, int Max, int Step, Func<int?> Read, Func<int, bool> Write);

    readonly string sessionFile, logFile;
    Saved saved = new();
    readonly List<Output> outputs = [];
    readonly Dictionary<string, int> seen = []; // last known card levels, to notice changes by others
    string? wantedCard;
    bool magReady, matrixActive, restored;

    readonly Dictionary<string, ushort[]?> sentRamps = [];

    /// Night light: how much of each color to keep.
    public double[] NightGain = [1, 1, 1];

    /// False when a game, a sleep or the driver has reset the curves since they were set.
    public bool RampsIntact() => sentRamps.All(p => p.Value == null || ReadRamp(p.Key) is not { } r || r.SequenceEqual(p.Value));

    /// Right after signing in, the driver may still be loading the user's own curves. Those are the ones to go back to later.
    public void AdoptRamps()
    {
        foreach (var (d, sent) in sentRamps)
            if (sent != null && saved.Ramps.ContainsKey(d) && ReadRamp(d) is { } now && !now.SequenceEqual(sent)) saved.Ramps[d] = now;
        Keep();
    }

    public const string Nvidia = "nvidia", AmdCard = "amd", Default = "default";
    /// What makes the vibrance: a graphics card, or "default" (extra saturation, works everywhere).
    public string VibranceBy { get; private set; } = Default;
    public bool Has(string card) => card == Default || outputs.Exists(o => o.Card == card);

    public bool RampLimited { get; private set; }
    public bool RampFailed { get; private set; }
    public bool MatrixFailed { get; private set; }

    public Engine(string dataDir)
    {
        sessionFile = Path.Combine(dataDir, "restore.json");
        logFile = Path.Combine(dataDir, "card-log.txt");
        // The file only exists if the last run was killed: it holds the true original colors.
        try { if (File.Exists(sessionFile)) saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(sessionFile)) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException) { saved = new(); }
        saved.Ramps ??= [];
        saved.Levels ??= [];
        foreach (var k in saved.Ramps.Where(p => p.Value is not { Length: 768 }).Select(p => p.Key).ToList()) saved.Ramps.Remove(k);
        foreach (var k in saved.Levels.Where(p => p.Value == null).Select(p => p.Key).ToList()) saved.Levels.Remove(k);
        Nv.Init();
        Amd.Init();
        RefreshDisplays();
        Log("Huewake started, found " + string.Join(", ", outputs.Select(o => $"{o.Key} at {o.Read()}")));
        foreach (var o in outputs) Release(o);
    }

    void Keep()
    {
        if (saved.Ramps.Count + saved.Levels.Count > 0) File.WriteAllText(sessionFile, JsonSerializer.Serialize(saved));
        else File.Delete(sessionFile);
    }

    void Log(string what)
    {
        if (outputs.Count == 0) return;
        try
        {
            if (File.Exists(logFile) && new FileInfo(logFile).Length > 100_000) File.Delete(logFile);
            File.AppendAllText(logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {what}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Writes down when something other than Huewake changes the level of the card. Changes nothing.
    public void WatchCard(bool otherTool)
    {
        foreach (var o in outputs)
        {
            if (o.Read() is not { } now) continue;
            if (seen.TryGetValue(o.Key, out var last) && last != now)
                Log($"{o.Key} went from {last} to {now}, not by Huewake{(otherTool ? " (another recolor app is open)" : "")}");
            seen[o.Key] = now;
        }
    }

    public void RefreshDisplays()
    {
        outputs.Clear();
        sentRamps.Clear();
        var displays = Displays();
        foreach (var d in displays)
            if (Nv.Open(d) is { } h && Nv.Read(h) is { } info && info.max > 0)
                outputs.Add(new(Nvidia + " " + d, Nvidia, info.normal, info.max, 1, () => Nv.Read(h)?.current, v => Nv.Write(h, v)));
        foreach (var a in Amd.Screens(displays))
            outputs.Add(new(AmdCard + " " + a.Key, AmdCard, a.Normal, a.Max, a.Step, () => Amd.Read(a), v => Amd.Write(a, v)));
        UseVibrance(wantedCard);
    }

    /// Chooses what makes the vibrance. Null, or a card that is not there, means the best one found.
    public void UseVibrance(string? card)
    {
        wantedCard = card;
        var by = card != null && Has(card) ? card : Has(Nvidia) ? Nvidia : Has(AmdCard) ? AmdCard : Default;
        if (by == VibranceBy) return;
        VibranceBy = by;
    }

    public static Look VibranceAsSaturation(Look look)
    {
        var l = look.Copy();
        l.Saturation *= 1 + l.Vibrance / 100;
        return l;
    }

    /// With colors on, every card starts from its normal level, so a look is the same on every PC. With colors off (null)
    /// they all go back to the level of the user and are not written to.
    void WriteCards(Look? look)
    {
        foreach (var o in outputs)
        {
            if (look == null) { Release(o); continue; }
            if (o.Read() is not { } now) continue;
            double vibrance = o.Card == VibranceBy ? look.Vibrance : 0;
            int level = o.Normal + (int)Math.Round((o.Max - o.Normal) * vibrance / 100 / o.Step) * o.Step;
            // Changed by someone else since: that is the level to go back to.
            bool ours = saved.Levels.TryGetValue(o.Key, out var l) && l.Wrote == now;
            int from = ours ? l!.From : now;
            if (now == level)
            {
                if (!ours && saved.Levels.Remove(o.Key)) Keep();
                continue;
            }
            saved.Levels[o.Key] = new() { From = from, Wrote = level };
            Keep(); // before the change, so a crash can never lose the real level
            if (!o.Write(level)) level = now;
            else if (o.Read() is { } got) level = got; // the driver may round it
            if (level != saved.Levels[o.Key].Wrote) { saved.Levels[o.Key].Wrote = level; Keep(); }
            seen[o.Key] = level;
        }
    }

    /// Puts one monitor back, unless its level was changed by someone else in the meantime.
    bool Release(Output o)
    {
        if (!saved.Levels.TryGetValue(o.Key, out var l)) return true;
        if (o.Read() is not { } now) return false;
        if (now == l.Wrote && now != l.From)
        {
            if (!o.Write(l.From)) return false;
            seen[o.Key] = l.From;
            Log($"{o.Key} put back from {now} to {l.From}");
        }
        else if (now != l.Wrote) Log($"{o.Key} left at {now}: something else set it");
        saved.Levels.Remove(o.Key);
        Keep();
        return true;
    }

    /// The curve of a PC without any color correction.
    static readonly ushort[] standard = [.. Enumerable.Range(0, 768).Select(i => (ushort)(i % 256 * 257))];

    /// Shows a look, or for null the user's own colors with only night light on top.
    public void Apply(Look? wanted)
    {
        var look = wanted ?? new Look();
        var m = ColorMath.Matrix(VibranceBy == Default ? VibranceAsSaturation(look) : look);
        // Windows refuses curves that keep less than half of a color, so the color matrix does what is left.
        var night = NightGain.Select(g => Math.Max(g, .55)).ToArray();
        for (int row = 0; row < 5; row++)
            for (int ch = 0; ch < 3; ch++)
                m[row * 5 + ch] *= (float)(NightGain[ch] / night[ch]);
        if (!ColorMath.IsIdentity(m) || matrixActive)
        {
            if (!magReady) magReady = MagInitialize();
            MatrixFailed = !magReady || !MagSetFullscreenColorEffect(m);
            if (!MatrixFailed) matrixActive = !ColorMath.IsIdentity(m);
        }

        RampLimited = RampFailed = false;
        bool nothing = night.All(g => g == 1) && ColorMath.ToneIsNeutral(look);
        foreach (var d in Displays())
        {
            bool changed = saved.Ramps.TryGetValue(d, out var orig);
            orig ??= ReadRamp(d);
            if (orig == null) continue;
            // A color correction of this PC would change the look. Tiny differences are only rounding.
            bool corrected = wanted != null && orig.Zip(standard, (a, b) => Math.Abs(a - b)).Max() > 300;
            var start = corrected ? standard : orig;
            bool neutral = nothing && !corrected;
            if (!changed)
            {
                if (neutral) continue; // nothing to change: leave the curve alone
                saved.Ramps[d] = orig;
                Keep();
            }
            if (neutral)
            {
                if (!WriteRamp(d, orig)) { RampFailed = true; continue; }
                saved.Ramps.Remove(d);
                sentRamps.Remove(d);
                Keep();
                continue;
            }
            if (WriteRamp(d, ColorMath.Ramp(look, start, 1, night))) { sentRamps[d] = ReadRamp(d); continue; }
            // Windows refuses extreme curves by default: find the strongest version it accepts.
            double lo = 0, hi = 1;
            for (int i = 0; i < 6; i++)
            {
                double mid = (lo + hi) / 2;
                if (WriteRamp(d, ColorMath.Ramp(look, start, mid, night))) lo = mid; else hi = mid;
            }
            if (WriteRamp(d, ColorMath.Ramp(look, start, lo, night))) RampLimited = true; else RampFailed = true;
            sentRamps[d] = ReadRamp(d);
        }

        WriteCards(wanted);
    }

    /// Puts every display back exactly as it was before the app started.
    public void Restore()
    {
        if (restored) return;
        restored = true;
        if (magReady) { MagSetFullscreenColorEffect(ColorMath.Matrix(new Look())); MagUninitialize(); }
        foreach (var d in Displays())
            if (saved.Ramps.TryGetValue(d, out var r) && WriteRamp(d, r)) saved.Ramps.Remove(d);
        foreach (var o in outputs) Release(o);
        Keep(); // whatever could not be put back is tried again at the next start
        Log("Huewake closed, left " + string.Join(", ", outputs.Select(o => $"{o.Key} at {o.Read()}")));
    }

    // ---- Windows ----
    [DllImport("Magnification.dll")] static extern bool MagInitialize();
    [DllImport("Magnification.dll")] static extern bool MagUninitialize();
    [DllImport("Magnification.dll")] static extern bool MagSetFullscreenColorEffect([In] float[] m);
    [DllImport("Magnification.dll")] static extern bool MagGetFullscreenColorEffect([Out] float[] m);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string? driver, string device, string? o, IntPtr i);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc, [In] ushort[] ramp);
    [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr dc, [Out] ushort[] ramp);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string? dev, uint n, ref DisplayDevice d, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    public static List<string> Displays()
    {
        var list = new List<string>();
        var d = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
        for (uint i = 0; EnumDisplayDevices(null, i, ref d, 0); i++)
            if ((d.Flags & 1) != 0) list.Add(d.Name);
        return list;
    }

    public static ushort[]? ReadRamp(string display)
    {
        var dc = CreateDC(null, display, null, 0);
        if (dc == 0) return null;
        var r = new ushort[768];
        bool ok = GetDeviceGammaRamp(dc, r);
        DeleteDC(dc);
        return ok ? r : null;
    }

    internal static bool WriteRamp(string display, ushort[] r)
    {
        var dc = CreateDC(null, display, null, 0);
        if (dc == 0) return false;
        bool ok = SetDeviceGammaRamp(dc, r);
        DeleteDC(dc);
        return ok;
    }

    public static float[]? ReadMatrix()
    {
        var m = new float[25];
        return MagGetFullscreenColorEffect(m) ? m : null;
    }

    public List<int> ReadVibrance() => outputs.Where(o => o.Card == Nvidia).Select(o => o.Read() ?? -1).ToList();
    /// For the self-test: plays the part of the NVIDIA settings.
    public void SetFromOutside(params int[] levels) { int i = 0; foreach (var o in outputs.Where(o => o.Card == Nvidia)) o.Write(levels[i++ % levels.Length]); }
}

/// Digital vibrance through NVIDIA's driver library. Quietly unavailable on other cards.
static class Nv
{
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr Query(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int OpenFn([MarshalAs(UnmanagedType.LPStr)] string name, out IntPtr h);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ReadFn(IntPtr h, uint output, ref Info i);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int WriteFn(IntPtr h, uint output, int level);
    [StructLayout(LayoutKind.Sequential)] struct Info { public uint Version; public int Current, Min, Max; }
    // The newer calls use the same 0 to 100 as the NVIDIA settings. The old ones only know the upper half, so they turn 40 into 50.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ExFn(IntPtr h, uint output, ref InfoEx i);
    [StructLayout(LayoutKind.Sequential)] struct InfoEx { public uint Version; public int Current, Min, Max, Normal; }
    static ExFn? readEx, writeEx;
    static InfoEx NewEx() => new() { Version = 20 | 1 << 16 };

    static OpenFn? open;
    static ReadFn? read;
    static WriteFn? write;

    static T? Get<T>(uint id) where T : Delegate
    {
        var p = Query(id);
        return p == 0 ? null : Marshal.GetDelegateForFunctionPointer<T>(p);
    }

    public static void Init()
    {
        try
        {
            if (Get<InitFn>(0x0150E828) is not { } init || init() != 0) return;
            open = Get<OpenFn>(0x35C29134);
            read = Get<ReadFn>(0x4085DE45);
            write = Get<WriteFn>(0x172409B4);
            readEx = Get<ExFn>(0x0E45002D);
            writeEx = Get<ExFn>(0x4A82C2B1);
            if (writeEx == null) readEx = null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
    }

    public static IntPtr? Open(string display) =>
        open != null && read != null && write != null && open(display, out var h) == 0 ? h : null;

    public static (int current, int max, int normal)? Read(IntPtr h)
    {
        if (readEx != null)
        {
            var x = NewEx();
            return readEx(h, 0, ref x) == 0 ? (x.Current, x.Max, x.Normal > 0 && x.Normal < x.Max ? x.Normal : x.Max / 2) : null;
        }
        var i = new Info { Version = 16 | 1 << 16 };
        return read!(h, 0, ref i) == 0 ? (i.Current, i.Max, 0) : null;
    }

    public static bool Write(IntPtr h, int level)
    {
        if (readEx == null) return write!(h, 0, level) == 0;
        var x = NewEx();
        if (readEx(h, 0, ref x) != 0) return false;
        x.Current = level;
        return writeEx!(h, 0, ref x) == 0;
    }
}
