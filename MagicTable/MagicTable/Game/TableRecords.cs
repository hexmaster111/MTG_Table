using System.Text.Json;

namespace MagicTable.Game;

/// <summary>One player's line in a saved game: who, with what deck, and their stats by key (<see cref="GameStats.Stats"/>).</summary>
public sealed record SavedPlayer(int Seat, string Name, string? Deck, bool Lost, int Life, Dictionary<string, int> Stats);

/// <param name="Winner">The one player left; null for a game ended from the menu before it was over.</param>
public sealed record SavedGame(string Id, DateTimeOffset At, int Turns, string Format, string? Winner, SavedPlayer[] Players);

/// <summary>The best anyone has done at one stat in one game at this table. <paramref name="ThisGame"/>: set in the game
/// being looked at.</summary>
public record TableRecord(string Key, string Label, int Value, string Name, string? Deck, DateTimeOffset At, bool ThisGame);

/// <summary>Games played and won by everyone who has played under this name.</summary>
public record PlayerTally(string Name, int Games, int Wins);

public record RecordsView(int Games, TableRecord[] Records, PlayerTally[] Players);

/// <summary>A table record beaten in the game being played: who is ahead of it now (ties share it), by how much, and
/// whose record it was.</summary>
public record RecordBreak(string Key, string Label, int[] Seats, int Value, int Previous, string PreviousName);

/// <summary>
/// Every game played at this table, kept in Storage/records.json, and the records from them: the most anyone has
/// done at each stat in one game. A game is saved when it is over (and again as it changes after that; undoing the
/// last blow takes it back out), or when it is ended from the menu part way through.
/// </summary>
public static class TableRecords
{
    private static readonly Lock Gate = new();
    private static string? _path; // null: kept in memory only (tests)
    private static List<SavedGame> _games = [];

    private sealed record Store(List<SavedGame> Games);

    /// <summary>Keep the games in this file (null: in memory only), loading what is already there.</summary>
    public static void Use(string? path)
    {
        lock (Gate)
        {
            _path = path;
            _games = [];
            if (path == null || !File.Exists(path)) return;
            try
            {
                _games = JsonSerializer.Deserialize<Store>(File.ReadAllText(path), JsonSerializerOptions.Web)?.Games ?? [];
            }
            catch (JsonException ex)
            {
                // Don't lose it: keep the bad file aside and start again.
                Console.WriteLine($"TableRecords: {path} could not be read ({ex.Message}); moved aside");
                File.Move(path, path + $".bad-{DateTime.UtcNow:yyyyMMddHHmmss}", true);
            }
        }
    }

    public static void Save(SavedGame game)
    {
        lock (Gate)
        {
            var i = _games.FindIndex(x => x.Id == game.Id);
            if (i >= 0 && JsonSerializer.Serialize(_games[i]) == JsonSerializer.Serialize(game)) return;
            if (i >= 0) _games[i] = game;
            else _games.Add(game);
            Write();
        }
    }

    public static void Forget(string id)
    {
        lock (Gate)
            if (_games.RemoveAll(x => x.Id == id) > 0) Write();
    }

    public static bool Has(string id)
    {
        lock (Gate) return _games.Any(x => x.Id == id);
    }

    private static void Write()
    {
        if (_path == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new Store(_games), JsonSerializerOptions.Web));
        File.Move(tmp, _path, true);
    }

    /// <summary>The game as it would be saved now.</summary>
    public static SavedGame From(string id, DateTimeOffset at, GameSetup setup, GameState g)
    {
        var left = g.Players.Where(p => !p.Lost).ToList();
        var winner = g.Players.Count > 1 && left is [var w] ? w.Name : null;
        return new SavedGame(id, at, g.Turn, setup.Format.ToString(), winner, g.Players.Select(p => new SavedPlayer(p.Seat, p.Name,
            setup.Seats.FirstOrDefault(s => s.Seat == p.Seat)?.DeckName, p.Lost, p.Life,
            GameStats.Stats.ToDictionary(s => s.Key, s => s.Of(p.Stats)))).ToArray());
    }

    // The record for each stat from the saved games but one: the first to reach the most keeps it (a tie doesn't take it).
    private static Dictionary<string, (int Value, SavedGame Game, SavedPlayer Player)> Best(string? except)
    {
        var best = new Dictionary<string, (int, SavedGame, SavedPlayer)>();
        foreach (var game in _games.Where(x => x.Id != except).OrderBy(x => x.At))
            foreach (var p in game.Players)
                foreach (var (key, _) in GameStats.Stats)
                    if (p.Stats.GetValueOrDefault(key) is var v and > 0 && (!best.TryGetValue(key, out var b) || v > b.Item1))
                        best[key] = (v, game, p);
        return best;
    }

    /// <summary>The records, in the order the stats are shown, and everyone's games and wins.</summary>
    /// <param name="currentId">The game being looked at: its records are marked.</param>
    public static RecordsView View(string? currentId)
    {
        lock (Gate)
        {
            var best = Best(null);
            var records = GameStats.Stats.Where(s => best.ContainsKey(s.Key)).Select(s =>
            {
                var (v, game, p) = best[s.Key];
                return new TableRecord(s.Key, Strings.Get($"stats.{s.Key}"), v, p.Name, p.Deck, game.At, game.Id == currentId);
            }).ToArray();
            var tallies = _games.SelectMany(game => game.Players.Select(p => (Name: p.Name.Trim(), Won: game.Winner == p.Name)))
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Select(x => new PlayerTally(x.First().Name, x.Count(), x.Count(y => y.Won)))
                .OrderByDescending(x => x.Wins).ThenByDescending(x => x.Games).ThenBy(x => x.Name).ToArray();
            return new RecordsView(_games.Count, records, tallies);
        }
    }

    /// <summary>The records the game being played has beaten so far: one per stat, for whoever is ahead of it. Only
    /// records set in earlier games count: with nothing to beat there's nothing to celebrate.</summary>
    public static RecordBreak[] Breaks(string id, GameState g)
    {
        lock (Gate)
        {
            if (_games.Count == 0 || _games.All(x => x.Id == id)) return [];
            var best = Best(id);
            var breaks = new List<RecordBreak>();
            foreach (var (key, of) in GameStats.Stats)
            {
                if (!best.TryGetValue(key, out var b)) continue;
                var top = g.Players.Max(p => of(p.Stats));
                if (top <= b.Value) continue;
                breaks.Add(new RecordBreak(key, Strings.Get($"stats.{key}"), g.Players.Where(p => of(p.Stats) == top).Select(p => p.Seat).ToArray(),
                    top, b.Value, b.Player.Name));
            }
            return breaks.ToArray();
        }
    }
}
