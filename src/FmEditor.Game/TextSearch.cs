using System.Globalization;
using System.Text;

namespace FmEditor.Game;

/// <summary>Search ignores case and accents; whitespace-separated terms can match in any order across fields.</summary>
public static class TextSearch
{
    public static string[] SplitTerms(string query) =>
        query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    public static bool ContainsAllTerms(string text, IReadOnlyList<string> terms)
    {
        foreach (var term in terms)
            if (!text.Contains(term, StringComparison.Ordinal)) return false;
        return true;
    }

    public static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            // These letters have no separate accent mark to strip.
            sb.Append(char.ToLowerInvariant(c) switch
            {
                'ø' => "o", 'ł' => "l", 'đ' => "d", 'ð' => "d", 'ß' => "ss", 'æ' => "ae", 'œ' => "oe", 'þ' => "th", 'ı' => "i",
                var other => other.ToString(),
            });
        }
        return sb.ToString();
    }
}
