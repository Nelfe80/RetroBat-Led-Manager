using System.Drawing;
using System.Globalization;

namespace Gp2040CommandSender;

public sealed class Panel
{
    // B1..B4, L1, R1, L2, R2, Select (S1), Start (S2).
    public Dictionary<short,int> Colors { get; } = new();

    public bool Apply(string line)
    {
        line = line.Trim().ToUpperInvariant();
        if (line.StartsWith("BATCH ")) line = line[6..];
        bool changed = false;
        foreach (var item in line.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool clear = parts is ["CLEAR"];
            if (clear) parts = ["ALL","BLACK"];
            if (parts is ["SET" or "SLOT" or "SLOTPWM",_,_]) parts = parts[1..];
            if (parts.Length != 2 || !TryColor(parts[1], out int rgb))
            {
                Console.Error.WriteLine($"Unsupported HLP command: {item}");
                continue;
            }
            if (parts[0] == "ALL")
            {
                for (short i = 5; i <= (clear ? 14 : 12); i++) Colors[i] = rgb;
            }
            else
            {
                short action = parts[0] switch
                {
                    "START" => 14, "SELECT" => 13,
                    _ when int.TryParse(parts[0], out int slot) && slot is >=1 and <=8 => (short)(slot+4),
                    _ => 0
                };
                if (action == 0) { Console.Error.WriteLine($"Unmapped: {item}"); continue; }
                Colors[action] = rgb;
            }
            changed = true;
        }
        return changed;
    }

    private static bool TryColor(string name, out int rgb)
    {
        rgb = 0;
        if (name is "OFF" or "0") return true;
        if (name is "ON" or "1") name = "WHITE";
        if (name.Length == 7 && name[0] == '#')
            return int.TryParse(name.AsSpan(1), NumberStyles.AllowHexSpecifier, null, out rgb);
        var color = Color.FromName(name);
        if (!color.IsKnownColor || color.IsSystemColor) return false;
        rgb = color.ToArgb() & 0xFFFFFF;
        return true;
    }
}
