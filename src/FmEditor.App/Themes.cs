using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace FmEditor.App;

/// <summary>One colour scheme. Every colour in the app comes from these nine values.</summary>
public sealed record AppTheme(string Name, bool Dark, string Bg, string Panel, string PanelAlt, string Border,
    string Text, string Muted, string Accent, string OnAccent, string Good);

/// <summary>The colour schemes and the code that switches between them while the app runs.</summary>
public static class Themes
{
    public const string Default = "Backroom Dark";

    public static IReadOnlyList<AppTheme> All { get; } =
    [
        new(Default, true, "#14161F", "#1C1F2B", "#232736", "#2E3345", "#E6E8EF", "#8C92A6", "#E6007E", "#FFFFFF", "#3DD68C"),
        new("Backroom Light", false, "#F1F3F8", "#FFFFFF", "#EDF0F6", "#D3D8E4", "#1F2430", "#5F6679", "#D6006F", "#FFFFFF", "#17824C"),
        new("Gruvbox Dark", true, "#1D2021", "#282828", "#32302F", "#504945", "#EBDBB2", "#A89984", "#FE8019", "#1D2021", "#B8BB26"),
        new("Gruvbox Light", false, "#F2E5BC", "#FBF1C7", "#EBDBB2", "#D5C4A1", "#3C3836", "#7C6F64", "#AF3A03", "#FBF1C7", "#79740E"),
        new("Tokyo Night", true, "#16161E", "#1A1B26", "#24283B", "#3B4261", "#C0CAF5", "#787C99", "#7AA2F7", "#16161E", "#9ECE6A"),
        new("Rosé Pine", true, "#191724", "#1F1D2E", "#26233A", "#403D52", "#E0DEF4", "#908CAA", "#EB6F92", "#191724", "#9CCFD8"),
        new("Rosé Pine Dawn", false, "#FAF4ED", "#FFFAF3", "#F2E9E1", "#DFDAD9", "#575279", "#797593", "#B4637A", "#FFFAF3", "#286983"),
        new("Catppuccin Mocha", true, "#181825", "#1E1E2E", "#313244", "#45475A", "#CDD6F4", "#9399B2", "#CBA6F7", "#1E1E2E", "#A6E3A1"),
        new("Nord", true, "#2B303B", "#2E3440", "#3B4252", "#4C566A", "#ECEFF4", "#A3ADC0", "#88C0D0", "#2E3440", "#A3BE8C"),
    ];

    public static IReadOnlyList<string> Names { get; } = All.Select(t => t.Name).ToList();

    public static AppTheme Find(string? name) => All.FirstOrDefault(t => t.Name == name) ?? All[0];

    /// <summary>Recolours the brushes every style refers to. Windows already open change at once.</summary>
    public static void Apply(string? name)
    {
        var t = Find(name);
        var resources = Application.Current.Resources;
        void Set(string key, Color color)
        {
            // Replaced, not recoloured: styles freeze the brushes they use, and DynamicResource picks up the new object.
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            resources[key] = brush;
        }

        Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        var panel = Parse(t.Panel);
        var muted = Parse(t.Muted);
        Set("Bg", Parse(t.Bg));
        Set("Panel", panel);
        Set("PanelAlt", Parse(t.PanelAlt));
        Set("Border", Parse(t.Border));
        Set("Text", Parse(t.Text));
        Set("Muted", muted);
        Set("Accent", Parse(t.Accent));
        Set("OnAccent", Parse(t.OnAccent));
        Set("Good", Parse(t.Good));
        Set("Thumb", Blend(muted, panel, 0.35));
        Set("ThumbHover", Blend(muted, panel, 0.7));

        foreach (Window window in Application.Current.Windows) StyleTitleBar(window);
    }

    private static Color Blend(Color top, Color bottom, double amount) => Color.FromRgb(
        (byte)(bottom.R + (top.R - bottom.R) * amount),
        (byte)(bottom.G + (top.G - bottom.G) * amount),
        (byte)(bottom.B + (top.B - bottom.B) * amount));

    // ---- Title bar -------------------------------------------------------------------------------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private const int ImmersiveDarkMode = 20, CaptionColor = 35, TextColor = 36;

    /// <summary>Makes the window's title bar match the theme (Windows 11; harmlessly ignored where unsupported).</summary>
    public static void StyleTitleBar(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).EnsureHandle();
            var t = Find(CurrentName);
            int dark = t.Dark ? 1 : 0;
            DwmSetWindowAttribute(handle, ImmersiveDarkMode, ref dark, sizeof(int));
            int caption = ToColorRef(t.Panel), text = ToColorRef(t.Text);
            DwmSetWindowAttribute(handle, CaptionColor, ref caption, sizeof(int));
            DwmSetWindowAttribute(handle, TextColor, ref text, sizeof(int));
        }
        catch (Exception) { /* cosmetic only */ }
    }

    /// <summary>Gives a new window the theme's title bar once it has a handle.</summary>
    public static void Style(Window window)
    {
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
