namespace Huewake;

/// One complete set of slider values.
public class Look
{
    public string Name { get; set; } = "";
    public double Saturation { get; set; } = 100;
    public double Vibrance { get; set; }
    public double Hue { get; set; }
    public double Temperature { get; set; }
    public double Brightness { get; set; } = 100;
    public double Contrast { get; set; } = 100;
    public double Gamma { get; set; } = 1;
    /// Night light strength while this look is on. Below 0: the normal one.
    public double NightLight { get; set; } = -1;
    public double Blacks { get; set; }
    public double Shadows { get; set; }
    public double Highlights { get; set; }
    public double Whites { get; set; }
    public double ShadowTint { get; set; }
    public double HighlightTint { get; set; }

    public Look Copy(string? name = null)
    {
        var c = (Look)MemberwiseClone();
        if (name != null) c.Name = name;
        return c;
    }
}

public record Param(string Group, string Label, double Min, double Max, double Default, string Format,
    Func<Look, double> Get, Action<Look, double> Set, string Help)
{
    public double Step => Max <= 2 ? .01 : 1;

    /// Where a value sits on its slider: -1 is the left end, 0 the middle, 1 the right end. The normal value is
    /// always in the middle, except when it is the lowest one (vibrance), which starts at the left end.
    public double ToPosition(double v)
    {
        if (OnlyUp) return (v - Min) / (Max - Min) * 2 - 1;
        double d = v - Default;
        return d == 0 ? 0 : Math.Sign(d) * (Snap + (1 - Snap) * Math.Abs(d) / (d < 0 ? Default - Min : Max - Default));
    }

    /// Close to the normal value the handle sticks to it; right outside that zone comes the very next step.
    public double FromPosition(double x)
    {
        if (OnlyUp) return Math.Clamp(Math.Round(Math.Round((Min + (x + 1) / 2 * (Max - Min)) / Step) * Step, 2), Min, Max);
        if (Math.Abs(x) <= Snap) return Default;
        double range = x < 0 ? Default - Min : Max - Default;
        double d = Math.Max(Step, Math.Round((Math.Abs(x) - Snap) / (1 - Snap) * range / Step) * Step);
        return Math.Clamp(Math.Round(x < 0 ? Default - d : Default + d, 2), Min, Max);
    }

    const double Snap = .035; // about 5 pixels
    public bool OnlyUp => Default <= Min;

    public static readonly Param[] All =
    [
        new("Color", "Saturation", 0, 300, 100, "0'%'", l => l.Saturation, (l, v) => l.Saturation = v,
            "Makes all colors stronger or weaker."),
        new("Color", "Vibrance boost", 0, 100, 0, "0'%'", l => l.Vibrance, (l, v) => l.Vibrance = v,
            "Makes colors pop more. The box chooses what does it: your graphics card, or Default."),
        new("Color", "Hue shift", -180, 180, 0, "+0°;-0°;0°", l => l.Hue, (l, v) => l.Hue = v,
            "Swaps colors, like red to green."),
        new("Color", "Temperature", -100, 100, 0, "+0;-0;0", l => l.Temperature, (l, v) => l.Temperature = v,
            "Left is cooler and bluer, right is warmer and more orange."),
        new("Light", "Brightness", 40, 200, 100, "0'%'", l => l.Brightness, (l, v) => l.Brightness = v,
            "Makes everything darker or brighter."),
        new("Light", "Contrast", 50, 200, 100, "0'%'", l => l.Contrast, (l, v) => l.Contrast = v,
            "Makes the difference between dark and bright bigger or smaller."),
        new("Light", "Gamma", 0.5, 2, 1, "0.00", l => l.Gamma, (l, v) => l.Gamma = v,
            "Makes dark scenes easier to see without changing pure black or white."),
        new("Light", "Night light", -1, 100, -1, "0'%';'Normal'", l => l.NightLight, (l, v) => l.NightLight = v,
            "How warm the screen is with this preset, while night light is on. Far left uses your normal strength, the one you set with colors off."),
        new("Tone", "Blacks", -100, 100, 0, "+0;-0;0", l => l.Blacks, (l, v) => l.Blacks = v,
            "Makes the very darkest spots deeper or lighter."),
        new("Tone", "Shadows", -100, 100, 0, "+0;-0;0", l => l.Shadows, (l, v) => l.Shadows = v,
            "Move right to see more in dark corners."),
        new("Tone", "Highlights", -100, 100, 0, "+0;-0;0", l => l.Highlights, (l, v) => l.Highlights = v,
            "Makes bright areas softer or brighter."),
        new("Tone", "Whites", -100, 100, 0, "+0;-0;0", l => l.Whites, (l, v) => l.Whites = v,
            "Makes the very brightest spots softer or brighter."),
        new("Tone", "Shadow tint", -100, 100, 0, "+0;-0;0", l => l.ShadowTint, (l, v) => l.ShadowTint = v,
            "Gives dark areas a blue or orange touch."),
        new("Tone", "Highlight tint", -100, 100, 0, "+0;-0;0", l => l.HighlightTint, (l, v) => l.HighlightTint = v,
            "Gives bright areas a blue or orange touch."),
    ];

    /// Hand-edited or damaged settings must never produce an unreadable screen.
    public static void Clamp(Look l)
    {
        foreach (var p in All)
        {
            var v = p.Get(l);
            p.Set(l, double.IsFinite(v) ? Math.Clamp(v, p.Min, p.Max) : p.Default);
        }
    }
}

public static class ColorMath
{
    static readonly double[] Lum = [0.213, 0.715, 0.072];

    /// 5x5 matrix, row-vector convention (rows = input channel, last row = offset).
    public static float[] Matrix(Look l)
    {
        double h = l.Hue * Math.PI / 180, c = Math.Cos(h), s = Math.Sin(h);
        // hueM[outChannel, inChannel]: brightness-preserving hue rotation
        double[,] hueM =
        {
            { .213 + c * .787 - s * .213, .715 - c * .715 - s * .715, .072 - c * .072 + s * .928 },
            { .213 - c * .213 + s * .143, .715 + c * .285 + s * .140, .072 - c * .072 - s * .283 },
            { .213 - c * .213 - s * .787, .715 - c * .715 + s * .715, .072 + c * .928 + s * .072 },
        };
        double sat = l.Saturation / 100, con = l.Contrast / 100, bri = l.Brightness / 100, t = l.Temperature / 100;
        double[] gain = [1 - Math.Max(0, -t) * .35, 1 - Math.Abs(t) * .08, 1 - Math.Max(0, t) * .35];

        var m = new float[25];
        for (int o = 0; o < 3; o++)
        {
            for (int i = 0; i < 3; i++)
            {
                double v = 0;
                for (int k = 0; k < 3; k++)
                    v += ((1 - sat) * Lum[k] + (k == o ? sat : 0)) * hueM[k, i];
                m[i * 5 + o] = (float)(v * con * bri * gain[o]);
            }
            m[20 + o] = (float)(.5 * (1 - con) * bri * gain[o]);
        }
        m[18] = 1;
        m[24] = 1;
        return m;
    }

    public static bool IsIdentity(float[] m)
    {
        for (int i = 0; i < 25; i++)
            if (Math.Abs(m[i] - (i % 6 == 0 ? 1 : 0)) > 1e-4) return false;
        return true;
    }

    /// Tone curve for one channel (0 red, 1 green, 2 blue), input and output 0..1.
    public static double Tone(Look l, int ch, double x)
    {
        double q = 1 - x, y = x;
        double sh = l.Shadows / 100, hi = l.Highlights / 100;
        y += sh * (sh > 0 ? .20 : .10) * x * q * q * q / .10547;
        y += hi * (hi > 0 ? .10 : .20) * x * x * x * q / .10547;
        y += l.Blacks / 100 * .12 * q * q * q * q;
        y += l.Whites / 100 * .12 * x * x * x * x;
        // Tints: positive is warm (less blue), negative is cool (less red).
        double Cut(double t) => ch == 0 ? Math.Max(0, -t) : ch == 2 ? Math.Max(0, t) : Math.Abs(t) * .2;
        y *= 1 - .45 * Cut(l.ShadowTint / 100) * q * q - .30 * Cut(l.HighlightTint / 100) * x * x;
        return Math.Pow(Math.Clamp(y, 0, 1), 1 / l.Gamma);
    }

    public static bool ToneIsNeutral(Look l) =>
        l is { Gamma: 1, Blacks: 0, Shadows: 0, Highlights: 0, Whites: 0, ShadowTint: 0, HighlightTint: 0 };

    /// Hardware ramp: the look's curve on top of the monitor's own calibration.
    public static ushort[] Ramp(Look l, ushort[] original, double strength = 1, double[]? night = null)
    {
        var r = new ushort[768];
        for (int ch = 0; ch < 3; ch++)
        {
            ushort last = 0;
            double keep = night == null ? 1 : 1 + (night[ch] - 1) * strength;
            for (int i = 0; i < 256; i++)
            {
                double x = i / 255.0, pos = (x + (Tone(l, ch, x) - x) * strength) * 255;
                int a = Math.Clamp((int)pos, 0, 255), b = Math.Min(a + 1, 255);
                double lo = original[ch * 256 + a], up = original[ch * 256 + b];
                last = Math.Max(last, (ushort)Math.Round((lo + (up - lo) * (pos - a)) * keep));
                r[ch * 256 + i] = last;
            }
        }
        return r;
    }
}
