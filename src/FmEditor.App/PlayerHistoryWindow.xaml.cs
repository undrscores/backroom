using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using FmEditor.Game;

namespace FmEditor.App;

public partial class PlayerHistoryWindow : Window
{
    private sealed record Metric(string Group, string Name)
    {
        public string Label => $"{Group} · {NameFormat.Humanize(Name)}";
    }

    private sealed record HistoryPoint(DateTimeOffset CapturedAt, int Value)
    {
        public string LocalTime => CapturedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    }

    private readonly Func<IReadOnlyList<PlayerHistorySnapshot>> _readSnapshots;
    private IReadOnlyList<PlayerHistorySnapshot> _snapshots = [];

    public PlayerHistoryWindow(string playerName, Func<IReadOnlyList<PlayerHistorySnapshot>> readSnapshots)
    {
        InitializeComponent();
        Themes.Style(this);
        Heading.Title = playerName;
        _readSnapshots = readSnapshots;
        Reload();
    }

    private void Reload()
    {
        var selectedMetric = MetricSelector.SelectedItem as Metric;
        _snapshots = _readSnapshots().OrderBy(snapshot => snapshot.CapturedAt).ToList();
        var metrics = _snapshots.SelectMany(snapshot => snapshot.Values)
            .Where(value => value.Group != "Contract")
            .Select(value => (value.Group, value.Name))
            .Distinct()
            .OrderBy(value => value.Group, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(value => value.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(value => new Metric(value.Group, value.Name))
            .ToList();
        MetricSelector.ItemsSource = metrics;
        MetricSelector.SelectedItem = metrics.FirstOrDefault(metric => metric == selectedMetric)
                                      ?? metrics.FirstOrDefault(metric => metric is { Group: "Ability", Name: "Current Ability" })
                                      ?? metrics.FirstOrDefault();
        UpdateChart();
    }

    private void ReloadHistory(object sender, RoutedEventArgs e) => Reload();

    private void MetricSelector_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateChart();

    private void ChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateChart();

    private void UpdateChart()
    {
        var metric = MetricSelector.SelectedItem as Metric;
        var points = metric is null
            ? []
            : _snapshots.Select(snapshot =>
            {
                var value = snapshot.Values.FirstOrDefault(v => v.Group == metric.Group && v.Name == metric.Name);
                return value is null ? null : new HistoryPoint(snapshot.CapturedAt, value.Value);
            }).OfType<HistoryPoint>().ToList();

        HistoryGrid.ItemsSource = points;
        ((DataGridTextColumn)HistoryGrid.Columns[1]).Header = metric?.Label ?? "Value";
        HistoryCount.Text = $"{Plural.Of(points.Count, "snapshot")} · kept on this PC only";
        EmptyMessage.Visibility = points.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ChartCanvas.Children.Clear();
        if (points.Count == 0 || ChartCanvas.ActualWidth < 100 || ChartCanvas.ActualHeight < 80) return;

        double left = 48, right = ChartCanvas.ActualWidth - 12;
        double top = 14, bottom = ChartCanvas.ActualHeight - 28;
        int min = points.Min(point => point.Value), max = points.Max(point => point.Value);
        if (min == max) { min--; max++; }

        // References, not the brushes themselves, so an open chart follows a theme change.
        var axes = new Polyline
        {
            Points = new PointCollection { new(left, top), new(left, bottom), new(right, bottom) },
            StrokeThickness = 2,
        };
        axes.SetResourceReference(Shape.StrokeProperty, "Text");
        ChartCanvas.Children.Add(axes);

        var line = new Polyline { StrokeThickness = 3 };
        line.SetResourceReference(Shape.StrokeProperty, "Link");
        for (int i = 0; i < points.Count; i++)
        {
            double x = points.Count == 1 ? (left + right) / 2 : left + (right - left) * i / (points.Count - 1);
            double y = bottom - (bottom - top) * (points[i].Value - min) / (max - min);
            line.Points.Add(new Point(x, y));
            var dot = new Rectangle { Width = 9, Height = 9 };
            dot.SetResourceReference(Shape.FillProperty, "Link");
            ChartCanvas.Children.Add(dot);
            Canvas.SetLeft(dot, x - 4.5);
            Canvas.SetTop(dot, y - 4.5);
        }
        ChartCanvas.Children.Add(line);

        AddLabel(max.ToString(), 4, top - 7);
        AddLabel(min.ToString(), 4, bottom - 7);
        AddLabel(points[0].CapturedAt.ToLocalTime().ToString("MMM d HH:mm"), left, bottom + 6);
        if (points.Count > 1)
            AddLabel(points[^1].CapturedAt.ToLocalTime().ToString("MMM d HH:mm"), Math.Max(left, right - 90), bottom + 6);
    }

    private void AddLabel(string text, double left, double top)
    {
        var label = new TextBlock { Text = text, FontSize = 10 };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        ChartCanvas.Children.Add(label);
        Canvas.SetLeft(label, left);
        Canvas.SetTop(label, top);
    }
}
