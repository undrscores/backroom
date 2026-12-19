using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FmEditor.App;

// The house style's own shapes (bg3lo's docs/style.md). How the ordinary controls look is in App.xaml.

/// <summary>Checks (0), diagonal stripes (1) or zigzags (2) in ink on a colour. Never goes behind text.</summary>
public sealed class Pattern : FrameworkElement
{
    private static DependencyProperty Register<T>(string name, T initial) => DependencyProperty.Register(name, typeof(T), typeof(Pattern),
        new FrameworkPropertyMetadata(initial, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = Register<Brush?>(nameof(Fill), null);
    public static readonly DependencyProperty InkProperty = Register<Brush?>(nameof(Ink), null);
    public static readonly DependencyProperty KindProperty = Register(nameof(Kind), 0);
    public static readonly DependencyProperty CheckProperty = Register(nameof(Check), 9.0);

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Ink { get => (Brush?)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public int Kind { get => (int)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    /// <summary>The width of one check.</summary>
    public double Check { get => (double)GetValue(CheckProperty); set => SetValue(CheckProperty, value); }

    public Pattern() => ClipToBounds = true;

    protected override void OnRender(DrawingContext drawing)
    {
        double w = ActualWidth, h = ActualHeight, s = Check;
        if (w <= 0 || h <= 0 || s <= 0) return;
        drawing.DrawRectangle(Fill, null, new Rect(0, 0, w, h));

        var shapes = new StreamGeometry();
        using (var g = shapes.Open())
        {
            void Shape(params Point[] points)
            {
                g.BeginFigure(points[0], isFilled: true, isClosed: true);
                g.PolyLineTo(points[1..], isStroked: false, isSmoothJoin: false);
            }

            if (Kind == 0)
            {
                for (int row = 0; row * s < h; row++)
                    for (int column = row % 2; column * s < w; column += 2)
                    {
                        double x = column * s, y = row * s;
                        Shape(new(x, y), new(x + s, y), new(x + s, y + s), new(x, y + s));
                    }
            }
            else if (Kind == 1)
            {
                for (double x = -h; x < w; x += s * 2)
                    Shape(new(x, h), new(x + s, h), new(x + s + h, 0), new(x + h, 0));
            }
            else
            {
                for (double y = 0; y < h; y += s * 2)
                    for (double x = 0; x < w; x += s * 2)
                        Shape(new(x, y + s), new(x + s, y), new(x + s * 2, y + s), new(x + s * 2, y + s * 2), new(x + s, y + s), new(x, y + s * 2));
            }
        }
        shapes.Freeze();
        drawing.DrawGeometry(Ink, null, shapes);
    }
}

/// <summary>The band across the top of a window: its name on a colour, a pattern, and for the main window a count.</summary>
public sealed class Band : Control
{
    private static DependencyProperty Register<T>(string name, T initial) =>
        DependencyProperty.Register(name, typeof(T), typeof(Band), new FrameworkPropertyMetadata(initial));

    public static readonly DependencyProperty TitleProperty = Register(nameof(Title), "");
    public static readonly DependencyProperty KindProperty = Register(nameof(Kind), 1);
    public static readonly DependencyProperty CheckProperty = Register(nameof(Check), 12.0);
    public static readonly DependencyProperty NumberProperty = Register(nameof(Number), "");
    public static readonly DependencyProperty UnderProperty = Register(nameof(Under), "");

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public int Kind { get => (int)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Check { get => (double)GetValue(CheckProperty); set => SetValue(CheckProperty, value); }
    /// <summary>The count at the right; left out when empty.</summary>
    public string Number { get => (string)GetValue(NumberProperty); set => SetValue(NumberProperty, value); }
    public string Under { get => (string)GetValue(UnderProperty); set => SetValue(UnderProperty, value); }

    public Band() => Focusable = false;
}

/// <summary>The colour and pattern of a section's heading. Neighbouring sections should not share a colour.</summary>
public static class Section
{
    public static readonly DependencyProperty FillProperty =
        DependencyProperty.RegisterAttached("Fill", typeof(Brush), typeof(Section), new FrameworkPropertyMetadata(null));
    public static readonly DependencyProperty KindProperty =
        DependencyProperty.RegisterAttached("Kind", typeof(int), typeof(Section), new FrameworkPropertyMetadata(0));

    public static Brush? GetFill(DependencyObject o) => (Brush?)o.GetValue(FillProperty);
    public static void SetFill(DependencyObject o, Brush? value) => o.SetValue(FillProperty, value);
    public static int GetKind(DependencyObject o) => (int)o.GetValue(KindProperty);
    public static void SetKind(DependencyObject o, int value) => o.SetValue(KindProperty, value);
}
