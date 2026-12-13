namespace FmEditor.Game;

/// <summary>Shared CSV cell escaping for every export.</summary>
public static class CsvText
{
    /// <summary>Quotes a cell when it holds a comma, quote or line break, doubling any quotes inside it.</summary>
    public static string Escape(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}
