using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FmEditor.App.ViewModels;
using FmEditor.Game;

namespace FmEditor.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _model;
    private ChangesWindow? _changes;

    public MainWindow()
    {
        InitializeComponent();
        Themes.Style(this);
        _model = (MainViewModel)DataContext;

        RestoreWindow();
        ApplyZoom();
        KeepSorting(PlayerList, "Players");
        KeepSorting(StaffList, "Staff");
        KeepSorting(ClubList, "Clubs");
        Closing += (_, _) => RememberWindow();
        Closed += (_, _) => _model.Dispose();
        WatchGame();
        KeepFrozen();
        SetUpTools();
        StartSnapshotHook();
    }

    private void WatchGame()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += async (_, _) => await _model.WatchGameAsync();
        Loaded += async (_, _) => { timer.Start(); await _model.WatchGameAsync(); };
        Closed += (_, _) => timer.Stop();
    }

    /// <summary>Puts back locked values the game has changed, a couple of times a second.</summary>
    private void KeepFrozen()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) => _model.EnforceFreezes();
        Loaded += (_, _) => timer.Start();
        Closed += (_, _) => timer.Stop();
    }

    private void RestoreWindow()
    {
        var s = _model.Settings;
        if (s.WindowWidth >= MinWidth && s.WindowHeight >= MinHeight)
        {
            Width = Math.Min(s.WindowWidth, SystemParameters.VirtualScreenWidth);
            Height = Math.Min(s.WindowHeight, SystemParameters.VirtualScreenHeight);
        }
        // Only reopen where it was if the title bar would still be reachable (a monitor may have been unplugged).
        if (s.WindowLeft is { } left && s.WindowTop is { } top
            && left > SystemParameters.VirtualScreenLeft - Width + 100 && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100
            && top >= SystemParameters.VirtualScreenTop && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 50)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top) = (left, top);
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void RememberWindow()
    {
        var s = _model.Settings;
        s.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            (s.WindowWidth, s.WindowHeight) = (ActualWidth, ActualHeight);
            (s.WindowLeft, s.WindowTop) = (Left, Top);
        }
        _model.SaveSettings();
    }

    private static readonly HashSet<string> HighestFirst = ["Mark.Star", "CA", "PA", "Wage", "RoleScore", "Balance", "Reputation"];

    /// <summary>The model sorts the lists (a DataGrid sort stalls on 56,000 rows); the grid only shows the arrow.</summary>
    private void KeepSorting(DataGrid grid, string list)
    {
        grid.Sorting += (_, e) =>
        {
            e.Handled = true;
            // Nobody sorts wages to see the lowest: number columns start with the highest.
            bool descending = e.Column.SortDirection is { } now ? now == ListSortDirection.Ascending : HighestFirst.Contains(e.Column.SortMemberPath);
            foreach (var c in grid.Columns) c.SortDirection = null;
            e.Column.SortDirection = descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
            _model.SetSort(list, e.Column.SortMemberPath, descending);
        };

        void Apply()
        {
            foreach (var c in grid.Columns) c.SortDirection = null;
            var sort = _model.CurrentSort(list);
            var column = grid.Columns.FirstOrDefault(c => c.SortMemberPath == sort.Column);
            if (column is not null) column.SortDirection = sort.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        }

        DependencyPropertyDescriptor.FromProperty(ItemsControl.ItemsSourceProperty, typeof(DataGrid))
            .AddValueChanged(grid, (_, _) => Apply());
        Loaded += (_, _) => Apply();
    }

    private void ShowChanges(object sender, RoutedEventArgs e)
    {
        if (_changes is null)
        {
            _changes = new ChangesWindow(_model) { Owner = this };
            _changes.Closed += (_, _) => _changes = null;
            _changes.Show();
        }
        _changes.Activate();
        _changes.Reload();
    }

    private void ShowPlayerHistory(object sender, RoutedEventArgs e)
    {
        if (_model.SelectedPlayer is not { } player) return;
        new PlayerHistoryWindow(player.Name, () => _model.PlayerHistory(player)) { Owner = this }.Show();
    }

    private FrozenWindow? _frozen;

    private void ShowFrozen(object sender, RoutedEventArgs e)
    {
        if (_frozen is null)
        {
            _frozen = new FrozenWindow(_model) { Owner = this };
            _frozen.Closed += (_, _) => _frozen = null;
            _frozen.Show();
        }
        _frozen.Activate();
        _frozen.Reload();
    }

    private void ShowComparison(object sender, RoutedEventArgs e)
    {
        if (_model.BuildComparison() is { } c) new CompareWindow(c.Left, c.Right, c.Rows) { Owner = this }.Show();
    }

    /// <summary>
    /// Developer aid for automated UI checks. Only active when FMEDITOR_SNAPSHOT_DIR is set: the window opens off screen
    /// (so nothing can click it by accident) and creating "&lt;dir&gt;\snap.request" makes the newest window render itself
    /// to "&lt;dir&gt;\snap.png". The request file may hold lines such as theme=Nord, mode=Staff, select=first, settings=open.
    /// (Normal screen capture can't see GPU-rendered WPF content reliably.)
    /// </summary>
    private void StartSnapshotHook()
    {
        var dir = Environment.GetEnvironmentVariable("FMEDITOR_SNAPSHOT_DIR");
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (-4000, 0);
        ShowActivated = false;
        ShowInTaskbar = false;

        var request = Path.Combine(dir, "snap.request");
        bool rendering = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) =>
        {
            if (rendering)
            {
                rendering = false;
                Render(dir);
                return;
            }
            if (!File.Exists(request)) return;
            var lines = File.ReadAllLines(request);
            File.Delete(request);
            foreach (var line in lines)
            {
                var parts = line.Split('=', 2);
                if (parts.Length != 2) continue;
                switch (parts[0].Trim(), parts[1].Trim())
                {
                    case ("theme", var name): _model.SelectedTheme = name; break;
                    case ("mode", var mode) when Enum.TryParse(mode, out ViewMode m): _model.Mode = m; break;
                    case ("settings", var s): _model.SettingsOpen = s == "open"; break;
                    case ("select", "first"):
                        if (_model.Mode == ViewMode.Staff) _model.SelectedStaff = _model.Staff.FirstOrDefault();
                        else if (_model.Mode == ViewMode.Players) _model.SelectedPlayer = _model.Players.FirstOrDefault();
                        else _model.SelectedClub = _model.Clubs.FirstOrDefault();
                        break;
                    case ("search", var text): _model.SearchText = text; break;
                    case ("open", "changes"): ShowChanges(this, new RoutedEventArgs()); break;
                    case ("open", "frozen"): ShowFrozen(this, new RoutedEventArgs()); break;
                    case ("open", "squad"): ShowSquad(this, new RoutedEventArgs()); break;
                    case ("close", "windows"):
                        foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w != this).ToList()) w.Close();
                        break;
                }
            }
            rendering = true; // give the window a moment to lay out, then draw it on the next tick
        };
        timer.Start();
    }

    private static void Render(string dir)
    {
        var window = Application.Current.Windows.OfType<Window>().Last(w => w.IsVisible);
        var content = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(window);
        var bitmap = new RenderTargetBitmap(
            (int)(content.ActualWidth * dpi.DpiScaleX), (int)(content.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(content);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(dir, "snap.png"));
        encoder.Save(file);
    }
}
