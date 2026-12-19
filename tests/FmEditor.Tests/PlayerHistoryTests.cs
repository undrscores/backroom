using FmEditor.Game;
using Xunit;

namespace FmEditor.Tests;

public class PlayerHistoryTests
{
    [Fact]
    public void Captures_existing_player_values_locally_and_reloads_them_by_identity()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fmeditor-history-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (_, player) = PlayerTests.Build();
            player.CurrentAbility.Set(123);
            player.PotentialAbility.Set(167);
            player.Condition.Set(8400);
            var store = new PlayerHistoryStore(folder);
            var first = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
            var second = first.AddMinutes(15);

            store.Capture(player, first);
            player.CurrentAbility.Set(126);
            store.Capture(player, second);

            var snapshots = new PlayerHistoryStore(folder).Get(player.PersonId, player.FullName);
            Assert.Equal([first, second], snapshots.Select(snapshot => snapshot.CapturedAt));
            Assert.Equal(123, Assert.Single(snapshots[0].Values, value => value.Group == "Ability" && value.Name == "Current Ability").Value);
            Assert.Equal(126, Assert.Single(snapshots[1].Values, value => value.Group == "Ability" && value.Name == "Current Ability").Value);
            Assert.Equal(8400, Assert.Single(snapshots[0].Values, value => value.Name == "Fitness").Value);
            Assert.Empty(new PlayerHistoryStore(folder).Get(player.PersonId + 1, player.FullName));
            Assert.True(File.Exists(Path.Combine(folder, "player-history.json")));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Player_history_recording_is_opt_in_and_remembered()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fmeditor-history-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.False(new UserSettings().RecordPlayerHistory);
            new UserSettings { RecordPlayerHistory = true }.Save(folder);

            Assert.True(UserSettings.Load(folder).RecordPlayerHistory);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_null_history_root_is_preserved_as_bad_and_reported()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fmeditor-history-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "player-history.json");
        File.WriteAllText(file, "null");
        try
        {
            var store = new PlayerHistoryStore(folder);

            Assert.NotNull(store.LoadWarning);
            Assert.Equal("null", File.ReadAllText(file + ".bad"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Invalid_history_records_are_preserved_as_bad_and_reported()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fmeditor-history-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "player-history.json");
        string contents = """{"123|Known":[{"CapturedAt":"2026-12-01T10:00:00+00:00","Values":null}]}""";
        File.WriteAllText(file, contents);
        try
        {
            var store = new PlayerHistoryStore(folder);

            Assert.NotNull(store.LoadWarning);
            Assert.Equal(contents, File.ReadAllText(file + ".bad"));
            Assert.Empty(store.Get(123, "Known"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Failed_history_save_does_not_expose_an_unsaved_snapshot()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fmeditor-history-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "player-history.json"));
        try
        {
            var (_, player) = PlayerTests.Build();
            player.CurrentAbility.Set(123);
            var store = new PlayerHistoryStore(folder);

            Exception? error = Record.Exception(() => store.Capture(player, DateTimeOffset.UtcNow));
            Assert.NotNull(error);
            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Empty(store.Get(player.PersonId, player.FullName));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
