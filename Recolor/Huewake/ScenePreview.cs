using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Huewake;

/// The sample game picture, recolored by the app itself so it reacts even while screen colors are off.
class ScenePreview
{
    byte[] original = [], shown = [];
    int width, height, stride;
    bool plain;
    public WriteableBitmap Bitmap { get; private set; } = null!;
    /// The user's own image, or null for the built-in scene.
    public string? File { get; private set; }

    /// Reads the image scaled down to at most this size. The file is not kept open.
    static BitmapSource Read(string? file, int max)
    {
        using var s = file == null
            ? Application.GetResourceStream(new Uri("pack://application:,,,/" + (max <= 960 ? "SceneSmall.png" : "Scene.png"))).Stream
            : System.IO.File.OpenRead(file);
        var size = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        int w = size.PixelWidth, h = size.PixelHeight;
        s.Position = 0;
        var img = new BitmapImage();
        img.BeginInit();
        img.StreamSource = s;
        if (Math.Max(w, h) > max) { if (w >= h) img.DecodePixelWidth = max; else img.DecodePixelHeight = max; }
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.EndInit();
        img.Freeze();
        return img;
    }

    public BitmapSource Full() => Read(File, 3840);

    /// Loads an image, or the built-in scene for null. False when it cannot be read; the old picture then stays.
    public bool Load(string? file)
    {
        BitmapSource img;
        try { img = Read(file, 800); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FormatException
            or ArgumentException or OverflowException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return false; }
        File = file;
        plain = false;
        var bgr = new FormatConvertedBitmap(img, PixelFormats.Bgr24, null, 0);
        (width, height) = (bgr.PixelWidth, bgr.PixelHeight);
        stride = width * 3;
        original = new byte[stride * height];
        shown = new byte[original.Length];
        bgr.CopyPixels(original, stride, 0);
        Bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr24, null);
        return true;
    }

    /// All hues around, white in the middle. Not quite full strength, so there is room to see colors get stronger.
    public static ScenePreview ColorWheel(int size)
    {
        var w = new ScenePreview { width = size, height = size, stride = size * 3, original = new byte[size * size * 3], shown = new byte[size * size * 3] };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double dx = (x + .5) / size * 2 - 1, dy = (y + .5) / size * 2 - 1;
                double hue = Math.Atan2(dy, dx) / Math.PI * 3 + 6, strength = Math.Min(1, Math.Sqrt(dx * dx + dy * dy)) * .8;
                for (int ch = 0; ch < 3; ch++) // red, green, blue
                {
                    double away = Math.Abs((hue - ch * 2 + 9) % 6 - 3); // 0 at this hue, 3 opposite
                    w.original[(y * size + x) * 3 + 2 - ch] = (byte)Math.Round(242 * (1 - strength * Math.Clamp(away - 1, 0, 1)));
                }
            }
        w.Bitmap = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgr24, null);
        w.Show(null);
        return w;
    }

    /// Draws the picture with this look, or untouched for null.
    public void Show(Look? look, double[]? night = null)
    {
        if (look == null)
        {
            if (!plain) Write(original);
            plain = true;
            return;
        }
        plain = false;
        Recolor(original, shown, look, night);
        Write(shown);
    }

    void Write(byte[] px) => Bitmap.WritePixels(new Int32Rect(0, 0, width, height), px, stride, 0);

    /// Night: how much of red, green and blue to keep on top of that.
    public static void Recolor(byte[] from, byte[] to, Look look, double[]? night = null)
    {
        // Vibrance mostly happens inside the graphics card; extra saturation is a close stand-in.
        var l = Engine.VibranceAsSaturation(look);
        var m = ColorMath.Matrix(l);
        var tone = new byte[3][];
        for (int ch = 0; ch < 3; ch++)
            tone[ch] = Enumerable.Range(0, 1024).Select(i => (byte)Math.Min(255, Math.Round(ColorMath.Tone(l, ch, i / 1023.0) * (night?[ch] ?? 1) * 255))).ToArray();
        const float k = 1023f / 255f;
        for (int i = 0; i < from.Length; i += 3)
        {
            float b = from[i], g = from[i + 1], r = from[i + 2];
            for (int ch = 0; ch < 3; ch++)
            {
                float v = (r * m[ch] + g * m[5 + ch] + b * m[10 + ch]) * k + m[20 + ch] * 1023f;
                to[i + 2 - ch] = tone[ch][(int)Math.Clamp(v + .5f, 0, 1023)];
            }
        }
    }
}
