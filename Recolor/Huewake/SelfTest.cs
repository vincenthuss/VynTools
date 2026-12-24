using System.IO;

namespace Huewake;

/// Huewake.exe --selftest <report file>: checks the math, then briefly the real displays.
static class SelfTest
{
    public static int Run(Engine engine, string report)
    {
        var log = new List<string>();
        int bad = 0;
        void Check(string what, bool ok) { log.Add((ok ? "ok    " : "FAIL  ") + what); if (!ok) bad++; }

        double[] Px(Look l, double r, double g, double b)
        {
            var m = ColorMath.Matrix(l);
            return Enumerable.Range(0, 3).Select(o => r * m[o] + g * m[5 + o] + b * m[10 + o] + m[20 + o]).ToArray();
        }
        bool Near(double a, double b, double e = .002) => Math.Abs(a - b) < e;

        Check("neutral matrix is identity", ColorMath.IsIdentity(ColorMath.Matrix(new Look())));
        var grey = Px(new Look { Saturation = 0 }, 1, .2, .4);
        Check("saturation 0 gives grey", Near(grey[0], grey[1]) && Near(grey[1], grey[2]));
        Check("hue and saturation keep grey neutral", Px(new Look { Hue = 90, Saturation = 250 }, .5, .5, .5).All(v => Near(v, .5)));
        var hue = Px(new Look { Hue = 120 }, .6, .2, .2);
        Check("hue +120 turns red to green", hue[1] > hue[0] && hue[1] > hue[2]);
        var warm = Px(new Look { Temperature = 100 }, 1, 1, 1);
        Check("warm has more red than blue", warm[0] > warm[2]);

        var line = Enumerable.Range(0, 768).Select(i => (ushort)(i % 256 * 257)).ToArray();
        Check("neutral ramp equals original", ColorMath.Ramp(new Look(), line).SequenceEqual(line));
        Check("shadows up brightens darks", ColorMath.Tone(new Look { Shadows = 50 }, 1, .2) > .25);
        bool mono = true;
        foreach (var p in Param.All)
            foreach (var v in new[] { p.Min, p.Max })
            {
                var l = new Look(); p.Set(l, v);
                var r = ColorMath.Ramp(l, line);
                for (int i = 1; i < 768; i++) if (i % 256 != 0 && r[i] < r[i - 1]) mono = false;
            }
        Check("ramps never fold back at any slider end", mono);
        var broken = new Look { Gamma = 0, Brightness = double.NaN }; Param.Clamp(broken);
        Check("damaged settings are repaired", broken.Gamma == .5 && broken.Brightness == 100);

        var old = System.Text.Json.JsonSerializer.Deserialize<Look>("{\"Name\":\"old\",\"Gamma\":1.2}")!; Param.Clamp(old);
        var nightRow = Param.All.Single(p => p.Label == "Night light");
        Check("older presets use the normal night light", old.NightLight == -1 && old.NightLight.ToString(nightRow.Format) == "Normal");
        Check("night light 0% and 25% are shown as numbers", 0.0.ToString(nightRow.Format) == "0%" && 25.0.ToString(nightRow.Format) == "25%");
        Check("night light slider reaches every step", Enumerable.Range(-1, 102).All(v => nightRow.FromPosition(nightRow.ToPosition(v)) == v));

        var mine = new Look { Name = "Süß & blau 🌊", Saturation = 220, Hue = -8, Gamma = .7, NightLight = 25, ShadowTint = -10 };
        var code = ShareCode.From(mine);
        bool Equal(Look? a, Look b) => a != null && a.Name == b.Name && Param.All.All(p => p.Get(a) == p.Get(b));
        Check($"a code gives the same preset back ({code.Length} letters)", Equal(ShareCode.Read(code), mine));
        Check("a code is found inside a message", Equal(ShareCode.Read($"try this: {code}\r\nlooks good"), mine));
        Check("a code with a missing or changed part is refused", Enumerable.Range(1, code.Length - 1).All(i => ShareCode.Read(code[..i]) == null)
            && ShareCode.Read(code[..20] + (code[20] == 'A' ? 'B' : 'A') + code[21..]) == null);
        Check("other text is refused", new[] { null, "", "hello", "HUE1-", "HUE1-!!!!", "HUE1-AAAAAAAAAAAA" }.All(x => ShareCode.Read(x) == null));
        var wild = ShareCode.Read(ShareCode.From(new Look { Name = new string('x', 90) + "\n", Brightness = -5000, Gamma = 99 }));
        Check("a code cannot make the screen unreadable", wild is { Brightness: 40, Gamma: 2 } && wild.Name.Length == 40);
        var words = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new("de-DE");
        Check("codes work with every language of Windows", ShareCode.From(mine) == code && Equal(ShareCode.Read(code), mine));
        System.Globalization.CultureInfo.CurrentCulture = words;
        log.Add("example: " + code);

        byte[] px = [30, 60, 200, 8, 8, 8, 128, 128, 128], res = new byte[9];
        ScenePreview.Recolor(px, res, new Look());
        Check("picture is unchanged with neutral sliders", px.SequenceEqual(res));
        ScenePreview.Recolor(px, res, new Look { Shadows = 100, Gamma = 1.4 });
        Check("picture shows brighter shadows", res[4] > 30);
        ScenePreview.Recolor(px, res, new Look { Saturation = 0 });
        Check("picture shows grey at saturation 0", res[0] == res[1] && res[1] == res[2]);
        var big = new byte[800 * 500 * 3]; var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 10; i++) ScenePreview.Recolor(big, big, new Look { Saturation = 150 });
        log.Add($"picture update: {clock.ElapsedMilliseconds / 10.0} ms");

        string[] known = ["cs2.exe", "robloxstudiobeta.exe"];
        Check("known game is a game", GameFinder.IsGame(@"X:\Any\CS2.exe", known));
        Check("Steam folder is a game", GameFinder.IsGame(@"D:\Steam\steamapps\common\New Game\new.exe", known));
        Check("launchers and editors are not games", !GameFinder.IsGame(@"D:\Epic Games\Launcher\EpicGamesLauncher.exe", known)
            && !GameFinder.IsGame(@"C:\Riot Games\Riot Client\RiotClientServices.exe", known)
            && !GameFinder.IsGame(@"C:\x\RobloxStudioBeta.exe", known) && !GameFinder.IsGame(@"C:\Windows\explorer.exe", known));

        Check("night light 50% is 3850 K", Night.Kelvin(50) == 3850);
        var warmer = Night.Gain(50); var warmest = Night.Gain(100);
        Check("night light cuts blue most, then green", warmer[0] == 1 && warmer[1] < 1 && warmer[2] < warmer[1] && warmest[2] < warmer[2]);
        Check("night light 0% changes nothing", ColorMath.Ramp(new Look(), line, 1, Night.Gain(0)).SequenceEqual(line));
        Check("times across midnight", Night.InTime(23 * 60, 1260, 420) && Night.InTime(60, 1260, 420) && !Night.InTime(720, 1260, 420) && !Night.InTime(420, 1260, 420));
        Check("times within a day", Night.InTime(600, 540, 1020) && !Night.InTime(1020, 540, 1020) && Night.InTime(5, 60, 60));
        Check("Windows Night light state is understood", Night.StateIsOn(Convert.FromHexString("434201000A0201002A06C5ADA8D9062A2B0E15434201001000D00A02C614"))
            && !Night.StateIsOn(Convert.FromHexString("434201000A0201002A06C5ADA8D9062A2B0E1343420100D00A02C614EAD0")));
        log.Add($"Windows Night light on: {Night.WindowsIsOn()}, gain at 50%: {string.Join(" / ", warmer.Select(v => v.ToString("0.00")))}");

        var displays = Engine.Displays();
        log.Add("displays: " + string.Join(", ", displays));
        var before = displays.Select(Engine.ReadRamp).ToList();
        var vibBefore = engine.ReadVibrance();
        var look = new Look { Saturation = 130, Shadows = 20, Vibrance = 20 };
        engine.Apply(look);
        Check("Windows accepted color matrix", !engine.MatrixFailed);
        var back = Engine.ReadMatrix(); var want = ColorMath.Matrix(look);
        Check("color matrix reads back", back != null && back.Zip(want).All(p => Near(p.First, p.Second)));
        Check("Windows accepted tone curve", !engine.RampFailed && !engine.RampLimited);
        Check("tone curve reads back changed on every display",
            displays.Select(Engine.ReadRamp).Zip(before).All(p => p.First != null && p.Second != null && !p.First.SequenceEqual(p.Second)));
        log.Add($"vibrance available: {engine.Has(Engine.Nvidia)}, before [{string.Join(",", vibBefore)}] during [{string.Join(",", engine.ReadVibrance())}]");
        Check("vibrance changed", engine.Has(Engine.Nvidia) && !engine.ReadVibrance().SequenceEqual(vibBefore));
        engine.UseVibrance(Engine.Default);
        engine.Apply(look);
        back = Engine.ReadMatrix(); want = ColorMath.Matrix(new Look { Saturation = 156 });
        Check("default vibrance goes into the color matrix", back != null && back.Zip(want).All(p => Near(p.First, p.Second)));
        Check("default vibrance leaves the card alone", engine.ReadVibrance().SequenceEqual(vibBefore));
        engine.UseVibrance(null);
        Check("a layout for AMD matches its SDK", System.Runtime.InteropServices.Marshal.SizeOf<Amd.AdapterInfo>() == 1572
            && System.Runtime.InteropServices.Marshal.SizeOf<Amd.DisplayInfo>() == 552);
        engine.Apply(new Look { Gamma = 2, Shadows = 100, Blacks = 100 });
        log.Add($"extreme curve: limited={engine.RampLimited} failed={engine.RampFailed}");
        Check("extreme curve handled", !engine.RampFailed);
        foreach (var st in new[] { 50, 75, 100 })
        {
            engine.NightGain = Night.Gain(st);
            engine.Apply(new Look());
            var top = Engine.ReadRamp(displays[0])!;
            var mx = Engine.ReadMatrix();
            double blue = top[767] / (double)top[255] * (mx?[12] ?? 1), green = top[511] / (double)top[255] * (mx?[6] ?? 1);
            log.Add($"night light {st}%: green kept {green:0.00} (wanted {engine.NightGain[1]:0.00}), blue kept {blue:0.00} (wanted {engine.NightGain[2]:0.00})");
            Check($"night light {st}% works on every display", !engine.RampFailed && !engine.RampLimited && !engine.MatrixFailed && engine.RampsIntact()
                && Near(blue, engine.NightGain[2], .01) && Near(green, engine.NightGain[1], .01));
        }
        engine.NightGain = [1, 1, 1];
        engine.Apply(null);
        Check("neutral colors give the curves back", displays.Select(Engine.ReadRamp).Zip(before).All(p => p.First!.SequenceEqual(p.Second!)));
        if (vibBefore.Count > 0)
            try
            {
                bool All(int v) => engine.ReadVibrance().All(x => x == v);
                engine.SetFromOutside(75); // like the user moving the slider in the NVIDIA settings
                engine.Apply(null);
                Check("a level set in the NVIDIA settings stays with colors off", All(75));
                engine.Apply(new Look { Saturation = 200 });
                Check($"with colors on the card is at normal ({engine.ReadVibrance()[0]})", All(50));
                engine.Apply(new Look { Vibrance = 50 });
                Check($"boost starts from normal on every PC ({engine.ReadVibrance()[0]})", All(75));
                engine.Apply(new Look { Vibrance = 20 });
                Check($"also with another boost ({engine.ReadVibrance()[0]})", All(60));
                engine.Apply(null);
                Check("colors off gives the level back", All(75));
                engine.SetFromOutside(0);
                engine.Apply(new Look()); bool normal = All(50); engine.Apply(null);
                Check($"a level of 0 becomes normal and comes back ({engine.ReadVibrance()[0]})", normal && All(0));
                engine.Apply(new Look { Vibrance = 50 });
                engine.SetFromOutside(60);
                engine.Apply(null);
                Check("a level changed while colors are on is kept", All(60));
                engine.SetFromOutside(30);
                engine.Apply(new Look()); engine.SetFromOutside(65); engine.Apply(new Look { Saturation = 120 });
                normal = All(50); engine.Apply(null);
                Check("a level changed while colors are on goes to normal and is kept", normal && All(65));
            }
            finally { engine.SetFromOutside([.. vibBefore]); }
        // A PC with its own color correction, like from a monitor profile.
        var profile = line.Select((v, i) => (ushort)(65535 * Math.Pow(v / 65535.0, i < 256 ? 1.15 : i < 512 ? 1.05 : .95))).ToArray();
        try
        {
            foreach (var d in displays) Engine.WriteRamp(d, profile);
            var own = displays.Select(Engine.ReadRamp).ToList();
            bool Same(ushort[] want) => displays.Select(Engine.ReadRamp).All(r => r!.Zip(want, (a, b) => Math.Abs(a - b)).Max() <= 300);
            engine.Apply(new Look { Saturation = 200 });
            Check("with colors on the correction of the PC is out of the way", !Same(profile) && Same(line));
            var toned = new Look { Gamma = 1.2, Shadows = 30 };
            engine.Apply(toned);
            Check("a look is the same as on a PC without correction", Same(ColorMath.Ramp(toned, line)));
            engine.Apply(null);
            Check("colors off gives the correction back", displays.Select(Engine.ReadRamp).Zip(own).All(p => p.First!.SequenceEqual(p.Second!)));
        }
        finally { engine.Apply(null); foreach (var (d, r) in displays.Zip(before)) Engine.WriteRamp(d, r!); }
        engine.Restore();
        Check("tone curves restored exactly", displays.Select(Engine.ReadRamp).Zip(before).All(p => p.First!.SequenceEqual(p.Second!)));
        Check("vibrance restored", engine.ReadVibrance().SequenceEqual(vibBefore));
        File.WriteAllLines(report, log);
        return bad;
    }
}
