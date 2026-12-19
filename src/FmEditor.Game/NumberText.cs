using System.Globalization;
using System.Text;

namespace FmEditor.Game;

/// <summary>Reads numbers the way people type them: 5000000, 5,000,000, 5.000.000, €5M, 1.5m, 250k.</summary>
public static class NumberText
{
    public static bool TryParse(string? text, out long value)
    {
        value = 0;
        var kept = new StringBuilder();
        foreach (char c in text ?? "")
            if (!char.IsWhiteSpace(c) && char.GetUnicodeCategory(c) != UnicodeCategory.CurrencySymbol && c is not ('\'' or '%')) kept.Append(c);
        string s = kept.ToString().ToLowerInvariant();
        if (s.StartsWith("kr")) s = s[2..];
        else if (s.EndsWith("kr")) s = s[..^2];

        decimal scale = 1;
        if (s.EndsWith('k')) scale = 1_000;
        else if (s.EndsWith('m')) scale = 1_000_000;
        else if (s.EndsWith('b')) scale = 1_000_000_000;
        if (scale > 1) s = s[..^1];

        // A single comma or dot is a decimal sign in "1.5m"; everywhere else it separates thousands.
        string[] parts = s.Split(',', '.');
        bool isDecimal = scale > 1 && parts.Length == 2;
        if (!isDecimal && parts.Skip(1).Any(p => p.Length != 3)) return false;
        string plain = isDecimal ? $"{parts[0]}.{parts[1]}" : string.Concat(parts);

        if (!decimal.TryParse(plain, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return false;
        if (Math.Abs(number) > long.MaxValue / scale) return false;
        value = (long)Math.Round(number * scale);
        return true;
    }
}
