using System.Runtime.InteropServices;

namespace Huewake;

/// Display saturation through AMD's driver library (ADL). Quietly unavailable on other cards.
/// Layouts and signatures follow adl_structures.h and the ADL reference from AMD's display-library SDK.
static class Amd
{
    public record Screen(string Key, int Adapter, int Display, int Current, int Normal, int Max, int Step);

    const string Dll = "atiadlxx.dll";
    const int Saturation = 1 << 2, ConnectedAndMapped = 3;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr Malloc(int size);
    [DllImport(Dll)] static extern int ADL2_Main_Control_Create(Malloc malloc, int onlyConnected, out IntPtr context);
    [DllImport(Dll)] static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr c, out int count);
    [DllImport(Dll)] static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr c, IntPtr list, int size);
    [DllImport(Dll)] static extern int ADL2_Display_DisplayInfo_Get(IntPtr c, int adapter, out int count, out IntPtr list, int detect);
    [DllImport(Dll)] static extern int ADL2_Display_Color_Get(IntPtr c, int adapter, int display, int type, out int current, out int normal, out int min, out int max, out int step);
    [DllImport(Dll)] static extern int ADL2_Display_Color_Set(IntPtr c, int adapter, int display, int type, int value);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    internal struct AdapterInfo
    {
        public int Size, Index;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Udid;
        public int Bus, Device, Function, Vendor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DisplayName; // \\.\DISPLAY1
        public int Present, Exist;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DriverPath;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DriverPathExt;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Pnp;
        public int OsDisplay;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    internal struct DisplayInfo
    {
        public int Logical, Physical, LogicalAdapter, PhysicalAdapter, Controller;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Maker;
        public int Type, Output, Connector, Mask, Value;
    }

    static readonly Malloc malloc = Marshal.AllocCoTaskMem; // kept here so it is never collected while the driver holds it
    static IntPtr context;

    public static void Init()
    {
        try { if (ADL2_Main_Control_Create(malloc, 1, out context) != 0) context = 0; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { context = 0; }
    }

    /// Every connected monitor on an AMD card whose saturation can be changed.
    public static List<Screen> Screens(List<string> displays)
    {
        var found = new List<Screen>();
        if (context == 0) return found;
        try
        {
            if (ADL2_Adapter_NumberOfAdapters_Get(context, out int count) != 0 || count <= 0) return found;
            int size = Marshal.SizeOf<AdapterInfo>();
            var list = Marshal.AllocCoTaskMem(size * count);
            try
            {
                for (int i = 0; i < count; i++) Marshal.WriteInt32(list, i * size, size);
                if (ADL2_Adapter_AdapterInfo_Get(context, list, size * count) != 0) return found;
                for (int i = 0; i < count; i++)
                {
                    var a = Marshal.PtrToStructure<AdapterInfo>(list + i * size);
                    if (a.Present != 0 && displays.Contains(a.DisplayName)) AddScreens(a, found);
                }
            }
            finally { Marshal.FreeCoTaskMem(list); }
        }
        catch (EntryPointNotFoundException) { } // a very old driver
        return found;
    }

    static void AddScreens(AdapterInfo a, List<Screen> found)
    {
        if (ADL2_Display_DisplayInfo_Get(context, a.Index, out int count, out var list, 0) != 0 || list == 0) return;
        try
        {
            for (int i = 0; i < count; i++)
            {
                var d = Marshal.PtrToStructure<DisplayInfo>(list + i * Marshal.SizeOf<DisplayInfo>());
                var key = $"{a.DisplayName}|{d.Logical}";
                if ((d.Value & ConnectedAndMapped) != ConnectedAndMapped || d.LogicalAdapter != a.Index || found.Any(f => f.Key == key)) continue;
                if (ADL2_Display_Color_Get(context, a.Index, d.Logical, Saturation, out int now, out int normal, out _, out int max, out int step) == 0 && max > 0)
                    found.Add(new(key, a.Index, d.Logical, now, normal, max, Math.Max(1, step)));
            }
        }
        finally { Marshal.FreeCoTaskMem(list); }
    }

    public static int? Read(Screen s) =>
        ADL2_Display_Color_Get(context, s.Adapter, s.Display, Saturation, out int now, out _, out _, out _, out _) == 0 ? now : null;

    public static bool Write(Screen s, int level) => ADL2_Display_Color_Set(context, s.Adapter, s.Display, Saturation, level) == 0;
}