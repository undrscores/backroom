using System.IO;
using CommunityToolkit.Mvvm.Input;
using FmEditor.Game;
using Microsoft.Win32;

namespace FmEditor.App.ViewModels;

/// <summary>Shortlist actions that work on many people at once, for the list currently shown (players or staff).</summary>
public sealed partial class MainViewModel
{
    private HashSet<string> CurrentShortlist => IsStaffMode ? Settings.StaffShortlist : Settings.PlayerShortlist;
    private string ShortlistNoun => IsStaffMode ? "staff" : "players";

    /// <summary>Shortlists everyone the filters currently show.</summary>
    [RelayCommand]
    private void ShortlistAllShown()
    {
        var shown = IsStaffMode
            ? Staff.Select(r => (r.Mark, Key: UserSettings.Key(r.PersonId, r.Name))).ToList()
            : Players.Select(r => (r.Mark, Key: UserSettings.Key(r.PersonId, r.Name))).ToList();
        if (shown.Count == 0)
        {
            Status = "Nothing is shown to shortlist.";
            return;
        }
        foreach (var (mark, key) in shown)
        {
            CurrentShortlist.Add(key);
            mark.Set(true);
        }
        SaveSettings();
        OnPropertyChanged(nameof(ShortlistLabel));
        Status = $"Shortlisted {shown.Count:N0} {ShortlistNoun}.";
    }

    /// <summary>Removes everyone from the shortlist (players or staff, whichever tab is open).</summary>
    [RelayCommand]
    private void ClearShortlist()
    {
        int count = CurrentShortlist.Count;
        if (count == 0)
        {
            Status = $"The {ShortlistNoun} shortlist is already empty.";
            return;
        }
        if (System.Windows.MessageBox.Show($"Remove all {count:N0} {ShortlistNoun} from the shortlist?", "Clear shortlist",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;

        CurrentShortlist.Clear();
        foreach (var r in _allPlayers) if (!IsStaffMode) r.Mark.Set(false);
        foreach (var r in _allStaff) if (IsStaffMode) r.Mark.Set(false);
        SaveSettings();
        OnPropertyChanged(nameof(ShortlistLabel));
        ApplyFilter();
        Status = $"Cleared the {ShortlistNoun} shortlist.";
    }

    [RelayCommand]
    private void ExportShortlist()
    {
        if (CurrentShortlist.Count == 0)
        {
            Status = $"The {ShortlistNoun} shortlist is empty.";
            return;
        }
        var dialog = new SaveFileDialog { Filter = "Shortlist (*.txt)|*.txt", FileName = $"fm27-shortlist-{ShortlistNoun}.txt" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.WriteAllLines(dialog.FileName, CurrentShortlist.Order(StringComparer.CurrentCultureIgnoreCase));
            Status = $"Exported {CurrentShortlist.Count:N0} {ShortlistNoun} to {dialog.FileName}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"Export failed: {ex.Message}";
        }
    }

    /// <summary>Adds the people in a file written by Export. Entries from another database simply match nobody.</summary>
    [RelayCommand]
    private void ImportShortlist()
    {
        var dialog = new OpenFileDialog { Filter = "Shortlist (*.txt)|*.txt" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var keys = File.ReadAllLines(dialog.FileName).Select(l => l.Trim()).Where(l => l.Contains('|')).ToList();
            foreach (var key in keys) CurrentShortlist.Add(key);
            MarkShortlisted();
            SaveSettings();
            OnPropertyChanged(nameof(ShortlistLabel));
            ApplyFilter();
            Status = $"Imported {keys.Count:N0} {ShortlistNoun} from {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"Import failed: {ex.Message}";
        }
    }
}
