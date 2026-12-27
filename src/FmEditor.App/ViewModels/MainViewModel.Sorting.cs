namespace FmEditor.App.ViewModels;

/// <summary>
/// Sorts the lists here instead of in the DataGrid. The grid sorts through reflection on the UI thread, which stalls
/// for a second or more on 56,000 players every time a filter changes.
/// </summary>
public sealed partial class MainViewModel
{
    private static readonly Dictionary<string, Func<PlayerRow, object?>> PlayerKeys = new()
    {
        ["Mark.Star"] = r => r.Mark.Star, ["Name"] = r => r.Name, ["Age"] = r => r.Age, ["Sex"] = r => r.Sex, ["Club"] = r => r.Club,
        ["Positions"] = r => r.Positions, ["CA"] = r => r.CA, ["PA"] = r => r.PA, ["Wage"] = r => r.Wage,
        ["Expires"] = r => r.Summary.ContractExpiry, ["RoleName"] = r => r.RoleName, ["RoleScore"] = r => r.RoleScore,
    };

    private static readonly Dictionary<string, Func<StaffRow, object?>> StaffKeys = new()
    {
        ["Mark.Star"] = r => r.Mark.Star, ["Name"] = r => r.Name, ["Age"] = r => r.Age, ["Sex"] = r => r.Sex,
        ["Nation"] = r => r.Nation, ["Club"] = r => r.Club, ["PersonId"] = r => r.PersonId,
    };

    private static readonly Dictionary<string, Func<ClubRow, object?>> ClubKeys = new()
    {
        ["Name"] = r => r.Name, ["Nation"] = r => r.Nation, ["Currency"] = r => r.Currency,
        ["Balance"] = r => r.Summary.BaseBalance /* one currency, so €, £ and SR compare */, ["Reputation"] = r => r.Reputation,
    };

    private static bool HasSortColumn(ViewMode mode, string column) => mode switch
    {
        ViewMode.Players => PlayerKeys.ContainsKey(column),
        ViewMode.Staff => StaffKeys.ContainsKey(column),
        ViewMode.Clubs => ClubKeys.ContainsKey(column),
        _ => false,
    };

    private sealed class KeyComparer : IComparer<object?>
    {
        public static readonly KeyComparer Instance = new();

        public int Compare(object? a, object? b)
        {
            if (a is null) return b is null ? 0 : -1;
            if (b is null) return 1;
            if (a is string x && b is string y) return StringComparer.CurrentCultureIgnoreCase.Compare(x, y);
            return ((IComparable)a).CompareTo(b);
        }
    }

    /// <summary>The user's chosen column order for a list, or the incoming order when none (or an unknown column) is chosen.</summary>
    private List<T> Sorted<T>(List<T> rows, string list, Dictionary<string, Func<T, object?>> keys)
    {
        if (!Settings.Sorting.TryGetValue(list, out var sort) || !keys.TryGetValue(sort.Column, out var key)) return rows;
        return sort.Descending
            ? rows.OrderByDescending(key, KeyComparer.Instance).ToList()
            : rows.OrderBy(key, KeyComparer.Instance).ToList();
    }

    /// <summary>The order a list is in, for the arrow in its header: the one chosen, or the list's own.</summary>
    public FmEditor.Game.SortChoice CurrentSort(string list) => Settings.Sorting.TryGetValue(list, out var chosen) ? chosen : list switch
    {
        "Staff" => new("Name", false),
        "Clubs" => new("Balance", true),
        _ => new(SelectedRole == BestRoleOption ? "CA" : "RoleScore", true),
    };

    /// <summary>Called by the view when a column header is clicked.</summary>
    public void SetSort(string list, string column, bool descending)
    {
        Settings.Sorting[list] = new FmEditor.Game.SortChoice(column, descending);
        ApplyFilter();
    }
}
