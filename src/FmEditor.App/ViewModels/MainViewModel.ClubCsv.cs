using System.IO;
using System.Text;
using FmEditor.Game;
using Microsoft.Win32;

namespace FmEditor.App.ViewModels;

public sealed partial class MainViewModel
{
    /// <summary>Exports the clubs as filtered: name, nation, balance in the shown currency and reputation.</summary>
    private void ExportClubCsv()
    {
        if (Clubs.Count == 0)
        {
            Status = "Nothing to export. Attach first.";
            return;
        }
        var dialog = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = $"fm27-clubs-{DateTime.Now:yyyyMMdd-HHmm}.csv" };
        if (dialog.ShowDialog() != true) return;

        static string Esc(string s) => s.Contains(',') || s.Contains('"') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        try
        {
            var sb = new StringBuilder("Club,Nation,Currency,Balance,Reputation\r\n");
            foreach (var c in Clubs)
                sb.Append($"{Esc(c.Name)},{Esc(c.Nation)},{Esc(c.Currency)},{c.Balance},{c.Reputation}\r\n");
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
            Status = $"Exported {Clubs.Count:N0} clubs to {dialog.FileName}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"Export failed: {ex.Message}";
        }
    }
}
