using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace FmEditor.App;

/// <summary>
/// One colour scheme, in the terms of the house style (bg3lo's docs/style.md): a page with text and lines on it, a side
/// panel, and colours for filling blocks. Text on a filled block is always Ink; Link and Good are for text on the page.
/// </summary>
public sealed record AppTheme(string Name, bool Dark, string Bg, string Panel, string Text, string Muted, string Ink,
    string Lead, string Link, string Good, string Red, string Yellow, string Pink, string Blue, string Green);

/// <summary>The colour schemes and the code that switches between them while the app runs.</summary>
public static class Themes
{
    public const string Default = "Backroom Dark";

    public static IReadOnlyList<AppTheme> All { get; } =
    [
        // The house colours. Blue is Backroom's lead colour.
        new(Default, true, "#1A1023", "#2A1A38", "#FFF1D0", "#B9A5AE", "#1A1023",
            "#6F8CFF", "#8FA4FF", "#2FD6A4", "#F2412B", "#FFB400", "#FF7AB8", "#6F8CFF", "#00B884"),
        new("Backroom Light", false, "#FFF1D0", "#FFE3A6", "#1A1023", "#6A5566", "#1A1023",
            "#6F8CFF", "#2B45C9", "#00664A", "#F2412B", "#FFB400", "#FF7AB8", "#6F8CFF", "#00B884"),
        new("Gruvbox Dark", true, "#1D2021", "#32302F", "#EBDBB2", "#A89984", "#1D2021",
            "#FE8019", "#FE8019", "#B8BB26", "#FB4934", "#FABD2F", "#D3869B", "#83A598", "#B8BB26"),
        new("Gruvbox Light", false, "#FBF1C7", "#EBDBB2", "#3C3836", "#665C54", "#1D2021",
            "#FE8019", "#AF3A03", "#5F5B00", "#FB4934", "#FABD2F", "#D3869B", "#83A598", "#B8BB26"),
        new("Tokyo Night", true, "#16161E", "#24283B", "#C0CAF5", "#8F94B8", "#16161E",
            "#7AA2F7", "#7AA2F7", "#9ECE6A", "#F7768E", "#E0AF68", "#BB9AF7", "#7AA2F7", "#9ECE6A"),
        new("Rosé Pine", true, "#191724", "#26233A", "#E0DEF4", "#908CAA", "#191724",
            "#EB6F92", "#EB6F92", "#9CCFD8", "#EB6F92", "#F6C177", "#EBBCBA", "#C4A7E7", "#9CCFD8"),
        new("Rosé Pine Dawn", false, "#FAF4ED", "#F2E9E1", "#575279", "#6E6A86", "#1F1B33",
            "#D7827E", "#A04B64", "#286983", "#D7827E", "#EA9D34", "#E6B4B0", "#B8A5CC", "#7FB5BC"),
        new("Catppuccin Mocha", true, "#181825", "#313244", "#CDD6F4", "#A6ADC8", "#1E1E2E",
            "#CBA6F7", "#CBA6F7", "#A6E3A1", "#F38BA8", "#F9E2AF", "#F5C2E7", "#89B4FA", "#A6E3A1"),
        new("Nord", true, "#2E3440", "#3B4252", "#ECEFF4", "#B4BDCE", "#2E3440",
            "#88C0D0", "#88C0D0", "#A3BE8C", "#D8917B", "#EBCB8B", "#C79FC0", "#88C0D0", "#A3BE8C"),
    ];

    public static IReadOnlyList<string> Names { get; } = All.Select(t => t.Name).ToList();

    public static AppTheme Find(string? name) => All.FirstOrDefault(t => t.Name == name) ?? All[0];

    /// <summary>Recolours the brushes every style refers to. Windows already open change at once.</summary>
    public static void Apply(string? name)
    {
        var t = Find(name);
        var resources = Application.Current.Resources;
        void Set(string key, string hex)
        {
            // Replaced, not recoloured: styles freeze the brushes they use, and DynamicResource picks up the new object.
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            resources[key] = brush;
        }

        Set("Bg", t.Bg);
        Set("Panel", t.Panel);
        Set("Text", t.Text);
        Set("Muted", t.Muted);
        Set("Ink", t.Ink);
        Set("Lead", t.Lead);
        Set("Link", t.Link);
        Set("Good", t.Good);
        Set("Red", t.Red);
        Set("Yellow", t.Yellow);
        Set("Pink", t.Pink);
        Set("Blue", t.Blue);
        Set("Green", t.Green);

        foreach (Window window in Application.Current.Windows) StyleTitleBar(window);
    }

    // ---- Title bar -------------------------------------------------------------------------------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private const int ImmersiveDarkMode = 20, Corners = 33, BorderColor = 34, CaptionColor = 35, TextColor = 36;

    /// <summary>Square corners, and a title bar in the page's colours (Windows 11; harmlessly ignored where unsupported).</summary>
    public static void StyleTitleBar(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).EnsureHandle();
            var t = Find(CurrentName);
            int dark = t.Dark ? 1 : 0;
            DwmSetWindowAttribute(handle, ImmersiveDarkMode, ref dark, sizeof(int));
            int square = 1;
            DwmSetWindowAttribute(handle, Corners, ref square, sizeof(int));
            int caption = ToColorRef(t.Bg), text = ToColorRef(t.Text);
            DwmSetWindowAttribute(handle, CaptionColor, ref caption, sizeof(int));
            DwmSetWindowAttribute(handle, TextColor, ref text, sizeof(int));
            DwmSetWindowAttribute(handle, BorderColor, ref text, sizeof(int));
        }
        catch (Exception) { /* cosmetic only */ }
    }

    /// <summary>Gives a new window the typeface, and the theme's title bar once it has a handle.</summary>
    public static void Style(Window window)
    {
        window.SetResourceReference(Control.FontFamilyProperty, "Body");
        window.FontSize = 40.0 / 3; // 10 pt
        window.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        window.SourceInitialized += (_, _) => StyleTitleBar(window);
        // Secondary windows close with Esc; the main window uses it to clear filters.
        if (window.GetType() != typeof(MainWindow))
            window.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Escape) return;
                window.Close();
                e.Handled = true;
            };
    }

    public static string CurrentName { get; private set; } = Default;

    private static int ToColorRef(string hex)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        return c.R | c.G << 8 | c.B << 16;
    }

    /// <summary>Applies a theme and remembers which one it was.</summary>
    public static void Use(string? name)
    {
        CurrentName = Find(name).Name;
        Apply(CurrentName);
    }
}
