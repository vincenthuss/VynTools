using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Huewake;

/// Talks to Windows and the NVIDIA or AMD driver. Always used from the UI thread.
public class Engine
{
    public class Saved
    {
        public Dictionary<string, ushort[]> Ramps { get; set; } = [];
        public Dictionary<string, int> Vibrance { get; set; } = [];
        public Dictionary<string, int> Amd { get; set; } = [];
    }

    readonly string sessionFile;
    Saved saved = new();
    readonly Dictionary<string, (IntPtr handle, int max)> nv = [];
    readonly List<Amd.Screen> amd = [];
    readonly Dictionary<string, int> sentVibrance = [];
    string? wantedCard;
    bool magReady, matrixActive, restored;

    readonly Dictionary<string, ushort[]?> sentRamps = [];

    /// Night light: how much of each color to keep.
    public double[] NightGain = [1, 1, 1];

    /// False when a game, a sleep or the driver has reset the curves since they were set.
    public bool RampsIntact() => sentRamps.All(p => p.Value == null || ReadRamp(p.Key) is not { } r || r.SequenceEqual(p.Value));

    public const string Nvidia = "nvidia", AmdCard = "amd", Default = "default";
    /// What makes the vibrance: a graphics card, or "default" (extra saturation, works everywhere).
    public string VibranceBy { get; private set; } = Default;
    public bool Has(string card) => card == Nvidia ? nv.Count > 0 : card == AmdCard ? amd.Count > 0 : card == Default;
    public bool RampLimited { get; private set; }
    public bool RampFailed { get; private set; }
    public bool MatrixFailed { get; private set; }

    public Engine(string dataDir)
    {
        sessionFile = Path.Combine(dataDir, "restore.json");
        // The file only exists if the last run was killed: it holds the true original colors.
        try { if (File.Exists(sessionFile)) saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(sessionFile)) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException) { saved = new(); }
        foreach (var k in saved.Ramps.Where(p => p.Value is not { Length: 768 }).Select(p => p.Key).ToList()) saved.Ramps.Remove(k);
        bool killed = saved.Vibrance.Count + saved.Amd.Count > 0;
        Nv.Init();
        Amd.Init();
        RefreshDisplays();
        if (killed) { WriteCard(Nvidia, 0); WriteCard(AmdCard, 0); }
    }

    public void RefreshDisplays()
    {
        nv.Clear();
        sentVibrance.Clear();
        sentRamps.Clear();
        foreach (var d in Displays())
        {
            if (!saved.Ramps.ContainsKey(d) && ReadRamp(d) is { } r) saved.Ramps[d] = r;
            if (Nv.Open(d) is { } h && Nv.Read(h) is { } info && info.max > 0)
            {
                nv[d] = (h, info.max);
                saved.Vibrance.TryAdd(d, info.current);
            }
        }
        amd.Clear();
        amd.AddRange(Amd.Screens(Displays()));
        foreach (var a in amd) saved.Amd.TryAdd(a.Key, a.Current);
        File.WriteAllText(sessionFile, JsonSerializer.Serialize(saved));
        UseVibrance(wantedCard);
    }

    /// Chooses what makes the vibrance. Null, or a card that is not there, means the best one found.
    public void UseVibrance(string? card)
    {
        wantedCard = card;
        var by = card != null && Has(card) ? card : Has(Nvidia) ? Nvidia : Has(AmdCard) ? AmdCard : Default;
        if (by == VibranceBy) return;
        WriteCard(VibranceBy, 0); // the old one goes back to its own level
        VibranceBy = by;
    }

    public static Look VibranceAsSaturation(Look look)
    {
        var l = look.Copy();
        l.Saturation *= 1 + l.Vibrance / 100;
        return l;
    }

    void WriteCard(string card, double vibrance)
    {
        if (card == Nvidia)
            foreach (var (d, (h, max)) in nv)
            {
                int from = saved.Vibrance[d], level = (int)Math.Round(from + (max - from) * vibrance / 100);
                if (sentVibrance.TryGetValue(d, out var s) && s == level) continue;
                if (Nv.Write(h, level)) sentVibrance[d] = level;
            }
        if (card == AmdCard)
            foreach (var a in amd)
            {
                int from = saved.Amd[a.Key], level = from + (int)Math.Round((a.Max - from) * vibrance / 100 / a.Step) * a.Step;
                if (sentVibrance.TryGetValue(a.Key, out var s) && s == level) continue;
                if (Amd.Write(a, level)) sentVibrance[a.Key] = level;
            }
    }

    public void Apply(Look look)
    {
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
        foreach (var d in Displays())
        {
            if (!saved.Ramps.TryGetValue(d, out var orig)) continue;
            if (WriteRamp(d, ColorMath.Ramp(look, orig, 1, night))) { sentRamps[d] = ReadRamp(d); continue; }
            // Windows refuses extreme curves by default: find the strongest version it accepts.
            double lo = 0, hi = 1;
            for (int i = 0; i < 6; i++)
            {
                double mid = (lo + hi) / 2;
                if (WriteRamp(d, ColorMath.Ramp(look, orig, mid, night))) lo = mid; else hi = mid;
            }
            if (WriteRamp(d, ColorMath.Ramp(look, orig, lo, night))) RampLimited = true; else RampFailed = true;
            sentRamps[d] = ReadRamp(d);
        }

        WriteCard(VibranceBy, look.Vibrance);
    }

    /// Puts every display back exactly as it was before the app started.
    public void Restore()
    {
        if (restored) return;
        restored = true;
        bool ok = true;
        if (magReady) { MagSetFullscreenColorEffect(ColorMath.Matrix(new Look())); MagUninitialize(); }
        foreach (var d in Displays())
        {
            if (saved.Ramps.TryGetValue(d, out var r)) ok &= WriteRamp(d, r);
            if (nv.TryGetValue(d, out var n)) ok &= Nv.Write(n.handle, saved.Vibrance[d]);
        }
        foreach (var a in amd) ok &= Amd.Write(a, saved.Amd[a.Key]);
        if (ok) File.Delete(sessionFile);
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

    static bool WriteRamp(string display, ushort[] r)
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

    public List<int> ReadVibrance() => nv.Values.Select(n => Nv.Read(n.handle)?.current ?? -1).ToList();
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
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
    }

    public static IntPtr? Open(string display) =>
        open != null && read != null && write != null && open(display, out var h) == 0 ? h : null;

    public static (int current, int max)? Read(IntPtr h)
    {
        var i = new Info { Version = 16 | 1 << 16 };
        return read!(h, 0, ref i) == 0 ? (i.Current, i.Max) : null;
    }

    public static bool Write(IntPtr h, int level) => write!(h, 0, level) == 0;
}
