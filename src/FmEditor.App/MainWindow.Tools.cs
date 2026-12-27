using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using FmEditor.App.ViewModels;
using FmEditor.Game;

namespace FmEditor.App;

/// <summary>Keyboard shortcuts, row menus, multiple selection, the divider and column choice.</summary>
public partial class MainWindow
{
    private const double EditorMinimum = 440;

    private void SetUpTools()
    {
        PreviewKeyDown += OnShortcut;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && e.OriginalSource is TextBox box && CommitText(box)) e.Handled = true; };
        // Also raised when another window (the game) is brought to the front, which LostFocus is not.
        AddHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => { if (e.OriginalSource is TextBox box) CommitText(box); }));
        SearchBox.PreviewKeyDown += FocusListFromSearch;

        PlayerList.SelectionChanged += (_, _) => _model.SetSelection(PlayerList.SelectedItems.OfType<PlayerRow>().ToList());
        StaffList.SelectionChanged += (_, _) => _model.SetSelection(StaffList.SelectedItems.OfType<StaffRow>().ToList());
        AddRowMenu(PlayerList);
        AddRowMenu(StaffList);

        RememberColumns(PlayerList, "Players");
        RememberColumns(StaffList, "Staff");
        RememberColumns(ClubList, "Clubs");
        RememberDivider();
    }

    // ---- Keyboard -------------------------------------------------------------------------------

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        bool control = Keyboard.Modifiers == ModifierKeys.Control;
        if (control && e.Key == Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
        else if (control && e.Key is Key.D1 or Key.D2 or Key.D3)
            _model.Mode = e.Key switch { Key.D1 => ViewMode.Players, Key.D2 => ViewMode.Staff, _ => ViewMode.Clubs };
        else if (control && e.Key == Key.OemComma)
            _model.SettingsOpen = !_model.SettingsOpen;
        // A text box that still has typing to take back keeps its own Ctrl+Z.
        else if (control && e.Key == Key.Z && e.OriginalSource is not TextBox { CanUndo: true })
            _model.UndoLastEdit();
        else if ((control && e.Key == Key.Y || Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z)
                 && e.OriginalSource is not TextBox { CanRedo: true })
            _model.RedoLastEdit();
        else if (control && e.Key is Key.OemPlus or Key.Add) Zoom(0.1);
        else if (control && e.Key is Key.OemMinus or Key.Subtract) Zoom(-0.1);
        else if (control && e.Key is Key.D0 or Key.NumPad0) Zoom(0, reset: true);
        else if (e.Key == Key.F5)
            _model.RefreshEditor();
        else if (e.Key == Key.Escape && _model.SettingsOpen)
            _model.SettingsOpen = false;
        else if (e.Key == Key.Escape && e.OriginalSource is not (ComboBox or ComboBoxItem))
            _model.ClearFiltersCommand.Execute(null);
        else
            return;
        e.Handled = true;
    }


    // ---- Drop-down menus on the list toolbar ------------------------------------------------------

    private UIElement? _menuAnchor;

    private void OpenMenu(object sender, params (string Header, Action Action, string? Tip)[] items)
    {
        var anchor = (UIElement)sender;
        _menuAnchor = anchor;
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (var (header, action, tip) in items)
        {
            var item = MenuAction(header, action);
            if (tip is not null) item.ToolTip = tip;
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void ShowShortlistMenu(object sender, RoutedEventArgs e) => OpenMenu(sender,
        ("Shortlist all shown", () => _model.ShortlistAllShownCommand.Execute(null), "Add everyone currently in the list to your shortlist"),
        ("Clear shortlist", () => _model.ClearShortlistCommand.Execute(null), null),
        ("Export shortlist…", () => _model.ExportShortlistCommand.Execute(null), null),
        ("Import shortlist…", () => _model.ImportShortlistCommand.Execute(null), null));

    private void ShowToolsMenu(object sender, RoutedEventArgs e) => OpenMenu(sender,
        ("Columns…", () => ChooseColumns(_menuAnchor!, new RoutedEventArgs()), "Choose which columns the list shows"),
        ("Squad overview…", () => ShowSquad(this, new RoutedEventArgs()), "Wage bill, ages, expiring contracts and cover for your club"),
        ("Mass edit…", () => _model.ToggleMassEditCommand.Execute(null), "Change one thing for everyone in the list, e.g. +1 to all technical attributes of the players you filtered"),
        ("Export list to CSV…", () => _model.ExportCsvCommand.Execute(null), "Export this list, with all attributes, to a spreadsheet"));

    private DataGrid ActiveGrid => _model.Mode switch { ViewMode.Staff => StaffList, ViewMode.Clubs => ClubList, _ => PlayerList };

    /// <summary>
    /// Saves what was typed in a box that would otherwise wait until something else in this window is clicked.
    /// Returns false for boxes that save while typing (search and filters).
    /// </summary>
    private bool CommitText(TextBox box)
    {
        if (box.GetBindingExpression(TextBox.TextProperty) is not { ParentBinding.UpdateSourceTrigger: UpdateSourceTrigger.LostFocus } binding) return false;
        string typed = box.Text;
        if (binding.IsDirty) binding.UpdateSource();
        if (Validation.GetHasError(box)) _model.Status = $"\"{typed}\" isn't a number, so nothing was changed. Type it like 5000000, 5,000,000 or 5M.";
        return true;
    }

    /// <summary>Down or Enter in the search box moves into the list, so you can search and then pick with the arrow keys.</summary>
    private void FocusListFromSearch(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.Enter)) return;
        var grid = ActiveGrid;
        if (grid.Items.Count == 0) return;
        if (grid.SelectedIndex < 0) grid.SelectedIndex = 0;
        grid.ScrollIntoView(grid.SelectedItem);
        grid.Focus();
        e.Handled = true;
    }

    // ---- Right-click menu -----------------------------------------------------------------------

    private void AddRowMenu(DataGrid grid)
    {
        grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (Ancestor<DataGridRow>(e.OriginalSource) is not { } row) return;
            // Right-clicking outside the highlighted rows selects that row; inside them, keep them all.
            if (!row.IsSelected)
            {
                grid.SelectedItems.Clear();
                grid.SelectedItem = row.Item;
            }
        };
        // One menu per list, refilled each time: swapping in a new one while it opens is unreliable.
        var menu = new ContextMenu();
        grid.ContextMenuOpening += (_, e) =>
        {
            if (Ancestor<DataGridRow>(e.OriginalSource) is null) { e.Handled = true; return; }
            FillRowMenu(menu, grid);
        };
        grid.ContextMenu = menu;
    }

    private void FillRowMenu(ContextMenu menu, DataGrid grid)
    {
        menu.Items.Clear();
        void Add(string header, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        int count = grid.SelectedItems.Count;
        string name = grid.SelectedItem switch { PlayerRow p => p.Name, StaffRow s => s.Name, _ => "" };
        bool players = grid == PlayerList;

        Add(count > 1 ? $"Shortlist / unshortlist {count:N0} rows" : "Shortlist / unshortlist", () => _model.ToggleShortlistCommand.Execute(null));
        Add("Set as my club", () => _model.SetAsMyClubCommand.Execute(null));
        Add("Copy name", () => TryCopyText(name));
        if (players)
        {
            menu.Items.Add(new Separator());
            Add("Pick for compare", () => _model.PickForCompareCommand.Execute(null));
            Add(_model.CompareLabel, () => ShowComparison(this, new RoutedEventArgs()), _model.CanCompare);
            menu.Items.Add(new Separator());
            Add("Copy attributes, positions and personality", _model.CopyPlayer, count == 1);
            if (_model.CopiedFrom is { } from)
            {
                string onto = count > 1 ? $" onto {count:N0} players" : "";
                Add($"Paste everything from {from}{onto}", () => _model.PasteOntoSelection(CopyParts.All));
                Add($"Paste only attributes{onto}", () => _model.PasteOntoSelection(CopyParts.Attributes));
                Add($"Paste only positions{onto}", () => _model.PasteOntoSelection(CopyParts.Positions));
                Add($"Paste only personality{onto}", () => _model.PasteOntoSelection(CopyParts.Personality));
            }
            menu.Items.Add(new Separator());
            Add("Save as template", () => _model.SaveTemplate(), count == 1);
            if (_model.TemplateNames.Count > 0)
            {
                string onto = count > 1 ? $" onto {count:N0} players" : "";
                var apply = new MenuItem { Header = $"Apply template{onto}" };
                var delete = new MenuItem { Header = "Delete template" };
                foreach (var template in _model.TemplateNames)
                {
                    var item = new MenuItem { Header = template };
                    item.Items.Add(MenuAction("Everything", () => _model.ApplyTemplate(template, CopyParts.All)));
                    item.Items.Add(MenuAction("Only attributes", () => _model.ApplyTemplate(template, CopyParts.Attributes)));
                    item.Items.Add(MenuAction("Only positions", () => _model.ApplyTemplate(template, CopyParts.Positions)));
                    item.Items.Add(MenuAction("Only personality", () => _model.ApplyTemplate(template, CopyParts.Personality)));
                    apply.Items.Add(item);
                    delete.Items.Add(MenuAction(template, () => _model.DeleteTemplate(template)));
                }
                menu.Items.Add(apply);
                menu.Items.Add(delete);
            }
        }
        menu.Items.Add(new Separator());
        Add("Show changes…", () => ShowChanges(this, new RoutedEventArgs()));
    }

    /// <summary>Scales the whole interface (Ctrl + / Ctrl - / Ctrl 0) and remembers it.</summary>
    private void Zoom(double change, bool reset = false)
    {
        double zoom = reset ? 1 : Math.Round(Math.Clamp(_model.Settings.Zoom + change, 0.7, 1.8), 1);
        _model.Settings.Zoom = zoom;
        ApplyZoom();
        _model.Status = $"Zoom {zoom:P0}. Ctrl+0 resets it.";
    }

    private void ZoomIn(object sender, RoutedEventArgs e) => Zoom(0.1);
    private void ZoomOut(object sender, RoutedEventArgs e) => Zoom(-0.1);
    private void ZoomReset(object sender, RoutedEventArgs e) => Zoom(0, reset: true);

    private void ApplyZoom()
    {
        ((FrameworkElement)Content).LayoutTransform = new System.Windows.Media.ScaleTransform(_model.Settings.Zoom, _model.Settings.Zoom);
        // Crisp letters at normal size; spacing that scales evenly at any other.
        TextOptions.SetTextFormattingMode(this, _model.Settings.Zoom == 1 ? TextFormattingMode.Display : TextFormattingMode.Ideal);
        ZoomLabel.Text = _model.Settings.Zoom.ToString("P0");
        _fitList?.Invoke();
    }

    private static MenuItem MenuAction(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private void TryCopyText(string text)
    {
        try { Clipboard.SetText(text); }
        catch (Exception ex) { _model.Status = $"Could not copy: {ex.Message}"; }
    }

    private static T? Ancestor<T>(object source) where T : DependencyObject
    {
        var node = source as DependencyObject;
        while (node is not null and not T)
            node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node as T;
    }

    // ---- Columns and divider --------------------------------------------------------------------

    private void RememberColumns(DataGrid grid, string list)
    {
        foreach (var column in grid.Columns)
            if (_model.Settings.HiddenColumns.Contains($"{list}:{column.Header}"))
                column.Visibility = Visibility.Collapsed;
    }

    private void ChooseColumns(object sender, RoutedEventArgs e)
    {
        var (grid, list) = _model.Mode switch
        {
            ViewMode.Staff => (StaffList, "Staff"),
            ViewMode.Clubs => (ClubList, "Clubs"),
            _ => (PlayerList, "Players"),
        };

        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        foreach (var column in grid.Columns.Where(c => c.Header is string h && h.Length > 0 && h is not ("Name" or "Club" or "★") || c.Header is "Club" && list != "Clubs"))
        {
            var item = new MenuItem
            {
                Header = column.Header, IsCheckable = true, StaysOpenOnClick = true,
                IsChecked = column.Visibility == Visibility.Visible,
            };
            item.Click += (_, _) =>
            {
                column.Visibility = item.IsChecked ? Visibility.Visible : Visibility.Collapsed;
                string key = $"{list}:{column.Header}";
                if (item.IsChecked) _model.Settings.HiddenColumns.Remove(key);
                else _model.Settings.HiddenColumns.Add(key);
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private Action? _fitList;

    private void RememberDivider()
    {
        double wanted = _model.Settings.ListWidth > 0 ? _model.Settings.ListWidth : ListColumn.Width.Value;

        // Keep room for the editor when the window is narrower than last time.
        void Fit()
        {
            // From the window: anything inside it, once zoomed, never reports less than its columns ask for. 16 is the frame.
            double room = (ActualWidth - 16) / _model.Settings.Zoom - 3 - EditorMinimum;
            ListColumn.Width = new GridLength(Math.Max(ListColumn.MinWidth, Math.Min(wanted, room)));
        }

        SizeChanged += (_, _) => Fit();
        _fitList = Fit;
        Divider.DragCompleted += (_, _) => _model.Settings.ListWidth = wanted = ListColumn.ActualWidth;
    }

    private void ShowSquad(object sender, RoutedEventArgs e)
    {
        if (_model.BuildSquad() is { } s) new SquadWindow(s.Title, s.Report, s.Symbol, s.Rate) { Owner = this }.Show();
    }
}
