using System.Reflection;
using FmEditor.App.ViewModels;
using FmEditor.Game;
using Xunit;

namespace FmEditor.Tests;

public class FreezePersistenceTests
{
    [Fact]
    public void Releasing_a_waiting_lock_removes_it_from_saved_settings()
    {
        var waiting = new SavedFreeze("P:7|Alex", "Mental/Pace", [12]);
        var unrelated = new SavedFreeze("S:8|Jordan", "Mental/Determination", [16]);
        var (viewModel, folder) = CreateWithPendingFreezes([waiting, unrelated], [waiting]);
        try
        {
            Assert.Equal(2, viewModel.Settings.Freezes.Count);

            viewModel.Unfreeze(Assert.Single(viewModel.ListFrozen()));

            var remaining = Assert.Single(UserSettings.Load(folder).Freezes);
            Assert.Equal((unrelated.Owner, unrelated.Key), (remaining.Owner, remaining.Key));
            Assert.Equal(unrelated.Value, remaining.Value);
        }
        finally
        {
            viewModel.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Unfreeze_everything_removes_waiting_locks_from_saved_settings()
    {
        var saved = new[]
        {
            new SavedFreeze("P:7|Alex", "Mental/Pace", [12]),
            new SavedFreeze("S:8|Jordan", "Mental/Determination", [16]),
        };
        var (viewModel, folder) = CreateWithPendingFreezes(saved, saved);
        try
        {
            viewModel.UnfreezeEverythingCommand.Execute(null);

            Assert.Empty(UserSettings.Load(folder).Freezes);
        }
        finally
        {
            viewModel.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    private static (MainViewModel ViewModel, string Folder) CreateWithPendingFreezes(SavedFreeze[] savedFreezes, SavedFreeze[] pendingFreezes)
    {
        var folder = Path.Combine(Path.GetTempPath(), "fmeditor-freeze-viewmodel-" + Guid.NewGuid().ToString("N"));
        new UserSettings { Freezes = [.. savedFreezes] }.Save(folder);

        string? previous = Environment.GetEnvironmentVariable("FMEDITOR_SETTINGS_DIR");
        MainViewModel viewModel;
        try
        {
            Environment.SetEnvironmentVariable("FMEDITOR_SETTINGS_DIR", folder);
            viewModel = new MainViewModel();
        }
        finally
        {
            Environment.SetEnvironmentVariable("FMEDITOR_SETTINGS_DIR", previous);
        }

        var pending = (List<SavedFreeze>)typeof(MainViewModel)
            .GetField("_pendingFreezes", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(viewModel)!;
        pending.AddRange(pendingFreezes);
        return (viewModel, folder);
    }
}
