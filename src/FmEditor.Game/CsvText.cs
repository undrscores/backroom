namespace FmEditor.Game;

/// <summary>Shared CSV cell escaping for every export.</summary>
public static class CsvText
{
    /// <summary>Escapes CSV syntax and prevents spreadsheet formula evaluation for text cells.</summary>
    public static string Escape(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        int firstNonWhitespace = 0;
        while (firstNonWhitespace < s.Length && char.IsWhiteSpace(s[firstNonWhitespace])) firstNonWhitespace++;
        if (firstNonWhitespace < s.Length && s[firstNonWhitespace] is '=' or '+' or '-' or '@')
            s = "'" + s;
        return s.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}
