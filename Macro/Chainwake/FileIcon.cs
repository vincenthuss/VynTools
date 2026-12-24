using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Chainwake;

/// The icon Windows shows for a file.
static class FileIcon
{
    public static ImageSource? Of(string file)
    {
        // For a missing file: the general icon of its kind.
        uint flags = 0x100u | (File.Exists(file) || Directory.Exists(file) ? 0 : 0x10u);
        var info = new Info();
        if (SHGetFileInfo(file, 0x80, ref info, (uint)Marshal.SizeOf<Info>(), flags) == 0 || info.Icon == 0) return null;
        try
        {
            var pic = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            pic.Freeze();
            return pic;
        }
        finally { DestroyIcon(info.Icon); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Info
    {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path, uint attributes, ref Info info, uint size, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
}
