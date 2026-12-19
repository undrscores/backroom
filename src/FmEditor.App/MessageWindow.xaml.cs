using System.Windows;

namespace FmEditor.App;

/// <summary>Windows' message box, in the house style.</summary>
public partial class MessageWindow : Window
{
    private MessageWindow(string text, string title, string yes, string? no, bool noIsDefault)
    {
        InitializeComponent();
        Themes.Style(this);
        Title = Heading.Title = title;
        Message.Text = text;
        Yes.Content = yes;
        if (no is null) No.Visibility = Visibility.Collapsed;
        else No.Content = no;

        var first = no is not null && noIsDefault ? No : Yes;
        first.IsDefault = true;
        Loaded += (_, _) => first.Focus();

        var windows = Application.Current.Windows.OfType<Window>().Where(w => w != this && w.IsLoaded && w.IsVisible).ToList();
        Owner = windows.FirstOrDefault(w => w.IsActive) ?? windows.FirstOrDefault(w => w is MainWindow);
        ShowInTaskbar = Owner is null;
        WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
    }

    private void Accept(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>Asks a yes or no question. Closing the window or pressing Esc means no.</summary>
    /// <param name="noIsDefault">True when Enter should mean no, for something that can do harm.</param>
    public static bool Ask(string text, string title, bool noIsDefault = false) =>
        new MessageWindow(text, title, "Yes", "No", noIsDefault).ShowDialog() == true;

    public static void Tell(string text, string title) => new MessageWindow(text, title, "OK", null, false).ShowDialog();
}
