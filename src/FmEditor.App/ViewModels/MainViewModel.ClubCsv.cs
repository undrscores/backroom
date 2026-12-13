using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using FmEditor.Game;
using Microsoft.Win32;

namespace FmEditor.App.ViewModels;

/// <summary>CSV export of whichever list is on screen, as filtered.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Asks where to save, builds the text only if a file was chosen, and reports the outcome in the status bar.</summary>
    private void SaveCsv(string kind, int count, Func<string> build)
    {
        if (_layout is null || count == 0)
        {
            Status = $"Nothing to export. Attach and pick some {kind} first.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "CSV file (*.csv)|*.csv",
            FileName = $"fm27-{kind}-{DateTime.Now:yyyyMMdd-HHmm}.csv",
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            File.WriteAllText(dialog.FileName, build(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Status = $"Exported {count:N0} {kind} to {dialog.FileName}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"Export failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ExportCsv()
    {
        if (IsClubsMode) SaveCsv("clubs", Clubs.Count, BuildClubCsv);
        else if (IsStaffMode) SaveCsv("staff", Staff.Count, () => StaffCsv.Build(_layout!, Staff.Select(r => (r.Summary, r.Age))));
        else SaveCsv("players", Players.Count, BuildPlayerCsv);
    }

    private string BuildClubCsv()
    {
        var sb = new StringBuilder("Club,Nation,Currency,Balance,Reputation\r\n");
        foreach (var c in Clubs)
            sb.Append($"{CsvText.Escape(c.Name)},{CsvText.Escape(c.Nation)},{CsvText.Escape(c.Currency)},{c.Balance},{c.Reputation}\r\n");
        return sb.ToString();
    }

    /// <summary>Every attribute on the 1–20 scale, plus the 15 position ratings and the chosen role's score.</summary>
    private string BuildPlayerCsv()
    {
        var layout = _layout!;
        var attributeNames = layout.Attributes.Fields.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToArray();
        var positionNames = layout.Positions.Fields.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToArray();
        var scale = layout.Attributes.Scale;
        var inv = System.Globalization.CultureInfo.InvariantCulture;

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", new[] { "Name", "Club", "Nation", "Born", "Age", "CA", "PA", "Best positions", $"Wage {CurrencyInfo.Preferred?.Symbol ?? "GBP"}/wk", "Contract expires", "Role", "Role %" }
            .Concat(attributeNames).Concat(positionNames.Select(n => "Pos " + n))));
        foreach (var r in Players)
        {
            var cells = new List<string>
            {
                CsvText.Escape(r.Name), CsvText.Escape(r.Club), CsvText.Escape(r.Nation),
                r.Summary.DateOfBirth?.ToString("yyyy-MM-dd", inv) ?? "",
                r.Age?.ToString(inv) ?? "",
                r.CA.ToString(inv), r.PA.ToString(inv),
                CsvText.Escape(r.Positions),
                r.Wage.ToString(inv),
                r.Summary.ContractExpiry?.ToString("yyyy-MM-dd", inv) ?? "",
                CsvText.Escape(r.RoleName),
                r.RoleScore.ToString("F1", inv),
            };
            cells.AddRange(r.Summary.Attributes.Select(b => Math.Clamp((b + scale / 2) / scale, 1, 20).ToString(inv)));
            cells.AddRange(r.Summary.Positions.Select(b => b.ToString(inv)));
            sb.AppendLine(string.Join(",", cells));
        }
        return sb.ToString();
    }
}
