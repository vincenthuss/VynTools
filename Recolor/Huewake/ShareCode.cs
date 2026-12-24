using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Huewake;

/// A preset as a line of text for a chat: "HUE1-" and then a check mark, the name and every slider that is not at its normal value.
static class ShareCode
{
    const int CheckBytes = 3;

    // Plain base64: chats would take the "_" of the other kind for italics.
    public static string From(Look look)
    {
        var text = new StringBuilder(look.Name);
        foreach (var p in Param.All)
            if (p.Get(look) != p.Default) text.Append('\n').Append(p.Label).Append('=').Append(p.Get(look).ToString(CultureInfo.InvariantCulture));
        var body = Encoding.UTF8.GetBytes(text.ToString());
        return "HUE1-" + Convert.ToBase64String([.. SHA256.HashData(body)[..CheckBytes], .. body]).TrimEnd('=');
    }

    /// Finds a code anywhere in the text. Null when there is none, or when a part of it is missing.
    public static Look? Read(string? text)
    {
        var m = Regex.Match(text ?? "", "HUE1-([A-Za-z0-9+/]{8,4000})");
        if (!m.Success) return null;
        var code = m.Groups[1].Value;
        var all = new byte[code.Length];
        if (!Convert.TryFromBase64String(code.PadRight((code.Length + 3) / 4 * 4, '='), all, out int n) || n <= CheckBytes) return null;
        var body = all[CheckBytes..n];
        if (!SHA256.HashData(body)[..CheckBytes].SequenceEqual(all[..CheckBytes])) return null;

        var lines = Encoding.UTF8.GetString(body).Split('\n');
        var look = new Look { Name = CleanName(lines[0]) };
        if (look.Name == "") look.Name = "Preset";
        foreach (var line in lines.Skip(1))
        {
            int at = line.IndexOf('=');
            // A slider this version does not know yet is left out.
            if (at > 0 && Array.Find(Param.All, p => p.Label == line[..at]) is { } p
                && double.TryParse(line[(at + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) p.Set(look, v);
        }
        Param.Clamp(look);
        return look;
    }

    /// One line of at most 40 letters, like in the name box.
    public static string CleanName(string name)
    {
        name = new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        return name.Length <= 40 ? name : name[..(char.IsHighSurrogate(name[39]) ? 39 : 40)].Trim();
    }
}
