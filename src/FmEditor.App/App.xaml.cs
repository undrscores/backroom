using System.Windows;
using System.Windows.Threading;
using FmEditor.Game;

namespace FmEditor.App;

public partial class App : Application
{
    public App() => DispatcherUnhandledException += OnUnhandled;

    // The saved colour scheme is applied before the first window exists, so there is no flash of the wrong colours.
    protected override void OnStartup(StartupEventArgs e)
    {
        Themes.Use(UserSettings.Load(UserSettings.DefaultFolder).Theme);
        base.OnStartup(e);
    }

    // Last line of defence: a failed read or write should show a message, not close the editor and lose its Revert data.
    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Backroom", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
