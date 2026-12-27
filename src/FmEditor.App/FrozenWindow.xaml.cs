using System.Windows;
using FmEditor.App.ViewModels;

namespace FmEditor.App;

/// <summary>Every locked value, including those waiting for a person who is not in this save, each with its own Unfreeze.</summary>
public partial class FrozenWindow : Window
{
    private readonly MainViewModel _model;

    public FrozenWindow(MainViewModel model)
    {
        InitializeComponent();
        Themes.Style(this);
        _model = model;
    }

    public void Reload()
    {
        var items = _model.ListFrozen();
        List.ItemsSource = items;
        Count.Text = items.Count == 0 ? "Nothing is frozen." : $"{Plural.Of(items.Count, "frozen value")}.";
        Empty.Text = "Tick the padlock beside any value, or use Freeze attributes on a person, and it appears here.";
        Empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshList(object sender, RoutedEventArgs e) => Reload();

    private void UnfreezeOne(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FrozenItem item) return;
        _model.Unfreeze(item);
        Reload();
    }
}
