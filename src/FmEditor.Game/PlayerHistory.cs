using System.Text.Json;

namespace FmEditor.Game;

public sealed record PlayerHistoryValue(string Group, string Name, int Value);

public sealed record PlayerHistorySnapshot(DateTimeOffset CapturedAt, IReadOnlyList<PlayerHistoryValue> Values);

/// <summary>Local snapshots of values already exposed by the player editor.</summary>
public sealed class PlayerHistoryStore
{
    private const int MaxSnapshotsPerPlayer = 500;
    private readonly object _gate = new();
    private readonly string _file;
    private Dictionary<string, List<PlayerHistorySnapshot>> _players = [];

    public string? LoadWarning { get; }

    public PlayerHistoryStore(string folder)
    {
        _file = Path.Combine(folder, "player-history.json");
        if (!File.Exists(_file)) return;

        try
        {
            var players = JsonSerializer.Deserialize<Dictionary<string, List<PlayerHistorySnapshot>>>(File.ReadAllText(_file))
                ?? throw new JsonException("The player history file must contain an object.");
            Validate(players);
            _players = players;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            string backup = _file + ".bad";
            try
            {
                File.Copy(_file, backup, overwrite: true);
                LoadWarning = $"Could not load player history: {ex.Message}. The file was preserved as player-history.json.bad.";
            }
            catch (Exception backupError) when (backupError is IOException or UnauthorizedAccessException)
            {
                LoadWarning = $"Could not load player history: {ex.Message}. Could not preserve the damaged file: {backupError.Message}";
            }
        }
    }

    public IReadOnlyList<PlayerHistorySnapshot> Get(int personId, string name)
    {
        lock (_gate)
            return _players.TryGetValue(UserSettings.Key(personId, name), out var snapshots)
                ? snapshots.ToList()
                : [];
    }

    public void Capture(Player player, DateTimeOffset capturedAt)
    {
        int personId = player.PersonId;
        string name = player.FullName;
        var values = FieldValues.For(player)
            .Where(value => value.Number is { } number && double.IsFinite(number))
            .Select(value => new PlayerHistoryValue(value.Group, value.Name, (int)Math.Round(value.Number!.Value)))
            .ToList();
        if (values.Count == 0) throw new InvalidOperationException($"No readable values were found for {name}.");

        lock (_gate)
        {
            string key = UserSettings.Key(personId, name);
            var updated = new Dictionary<string, List<PlayerHistorySnapshot>>(_players);
            var snapshots = updated.TryGetValue(key, out var existing)
                ? new List<PlayerHistorySnapshot>(existing)
                : [];
            snapshots.Add(new PlayerHistorySnapshot(capturedAt, values));
            if (snapshots.Count > MaxSnapshotsPerPlayer)
                snapshots.RemoveRange(0, snapshots.Count - MaxSnapshotsPerPlayer);
            updated[key] = snapshots;

            string temp = _file + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(updated, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _file, overwrite: true);
            _players = updated;
        }
    }

    private static void Validate(Dictionary<string, List<PlayerHistorySnapshot>> players)
    {
        foreach (var (key, snapshots) in players)
        {
            int separator = key.IndexOf('|');
            if (separator <= 0 || separator == key.Length - 1 || !int.TryParse(key[..separator], out _))
                throw new JsonException("Player history contains an invalid player identity.");
            if (snapshots is null)
                throw new JsonException("Player history contains a null snapshot list.");

            foreach (var snapshot in snapshots)
            {
                if (snapshot is null || snapshot.CapturedAt == default || snapshot.Values is null || snapshot.Values.Count == 0)
                    throw new JsonException("Player history contains an invalid snapshot.");
                if (snapshot.Values.Any(value =>
                        value is null || string.IsNullOrWhiteSpace(value.Group) || string.IsNullOrWhiteSpace(value.Name)))
                    throw new JsonException("Player history contains an invalid value.");
            }
        }
    }
}
