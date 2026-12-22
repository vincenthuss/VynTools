using Microsoft.Win32;

namespace Huewake;

/// Warm screen colors, on the same strength scale as Night light in Windows.
static class Night
{
    public static double Kelvin(double strength) => 6500 - 53 * Math.Clamp(strength, 0, 100);

    /// How much red, green and blue to keep (0..1). Strength 0 changes nothing.
    public static double[] Gain(double strength)
    {
        if (strength <= 0) return [1, 1, 1];
        double[] now = White(Kelvin(strength)), day = White(6500);
        return [now[0] / day[0], now[1] / day[1], now[2] / day[2]];
    }

    // Common approximation of the color of a glowing body, 1200 to 6500 K.
    static double[] White(double kelvin)
    {
        double t = kelvin / 100;
        double g = 99.4708 * Math.Log(t) - 161.1196;
        double b = t <= 19 ? 0 : 138.5177 * Math.Log(t - 10) - 305.0448;
        return [1, Math.Clamp(g, 0, 255) / 255, Math.Clamp(b, 0, 255) / 255];
    }

    /// Whether a time (minutes since midnight) lies between from and to, also across midnight.
    public static bool InTime(int now, int from, int to) =>
        from == to || (from < to ? now >= from && now < to : now >= from || now < to);

    /// Whether Night light in Windows itself is on right now. False when that cannot be read.
    public static bool WindowsIsOn()
    {
        const string name = "windows.data.bluelightreduction.bluelightreductionstate";
        using var k = Registry.CurrentUser.OpenSubKey(
            $@"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default${name}\{name}");
        return k?.GetValue("Data") is byte[] d && StateIsOn(d);
    }

    // The "on" mark is an extra 10 00 right after the inner header.
    public static bool StateIsOn(byte[] d)
    {
        for (int i = 8; i + 5 < d.Length; i++)
            if (d[i] == 0x43 && d[i + 1] == 0x42 && d[i + 2] == 1 && d[i + 3] == 0) return d[i + 4] == 0x10 && d[i + 5] == 0;
        return false;
    }
}
