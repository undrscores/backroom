using System.Globalization;
using FmEditor.App;
using Xunit;

namespace FmEditor.Tests;

/// <summary>Every colour scheme has to stay readable: text on the page and the side panel, and ink on every filled block.</summary>
public class ThemeTests
{
    public static TheoryData<string> Names => [.. Themes.Names];

    [Theory]
    [MemberData(nameof(Names))]
    public void Text_is_readable_on_the_page_and_the_panel(string name)
    {
        var t = Themes.Find(name);
        foreach (var page in new[] { t.Bg, t.Panel })
        {
            AtLeast(4.5, t.Text, page);
            AtLeast(3.5, t.Muted, page);
            AtLeast(3.5, t.Link, page);
        }
        AtLeast(4.5, t.Good, t.Bg); // only used in tables, which are on the page
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Ink_is_readable_on_every_block(string name)
    {
        var t = Themes.Find(name);
        foreach (var fill in new[] { t.Lead, t.Red, t.Yellow, t.Pink, t.Blue, t.Green }) AtLeast(4.5, t.Ink, fill);
    }

    private static void AtLeast(double wanted, string a, string b)
    {
        double x = Light(a), y = Light(b), contrast = (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        Assert.True(contrast >= wanted, $"{a} on {b} is {contrast:N2}, wanted {wanted}");
    }

    /// <summary>Relative luminance, as WCAG defines it.</summary>
    private static double Light(string hex)
    {
        double Part(int at)
        {
            double v = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber) / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Part(1) + 0.7152 * Part(3) + 0.0722 * Part(5);
    }
}
