namespace MagicTable.Game;

/// <summary>What a player did over the whole game, for the end-of-game screen. Counted as actions apply, so undo and
/// redo (which replay the actions) keep it right.</summary>
public sealed class PlayerStats
{
    public int SpellsCast, LandsPlayed, PutOntoBattlefield, CardsDrawn, Turns;
    public int DamageToPlayers, BiggestHit, LifeGained, TokensCreated, Attackers, CreaturesLost;

    /// <summary>Cards played from the hand or command zone: spells cast, lands played and cards put out by hand.</summary>
    public int CardsPlayed => SpellsCast + LandsPlayed + PutOntoBattlefield;

    /// <summary>Damage dealt to another player: <see cref="DamageToPlayers"/> and the biggest single blow.</summary>
    public void Dealt(int n)
    {
        if (n <= 0) return;
        DamageToPlayers += n;
        BiggestHit = Math.Max(BiggestHit, n);
    }
}

/// <summary>One line of a player's stats on the end screen.</summary>
public record StatLine(string Key, string Label, int Value);

/// <summary>An award: the stat it is for, who has the most of it (ties share it), and how much.</summary>
public record Award(string Key, string Title, string Description, int[] Seats, int Value);

public record PlayerStatsView(int Seat, string Name, int Life, bool Lost, StatLine[] Lines);

/// <param name="Over">Only one player (or none) is still in the game.</param>
/// <param name="Winner">The one player left, when <paramref name="Over"/>.</param>
public record GameStatsView(int Turn, bool Over, int? Winner, PlayerStatsView[] Players, Award[] Awards);

public static class GameStats
{
    // The stats shown, in order, and the award each one gives (stats.{key} / award.{key}.title / award.{key}.text).
    private static readonly (string Key, Func<PlayerStats, int> Of)[] Stats =
    [
        ("cardsPlayed", s => s.CardsPlayed),
        ("spellsCast", s => s.SpellsCast),
        ("landsPlayed", s => s.LandsPlayed),
        ("cardsDrawn", s => s.CardsDrawn),
        ("damage", s => s.DamageToPlayers),
        ("biggestHit", s => s.BiggestHit),
        ("attackers", s => s.Attackers),
        ("tokens", s => s.TokensCreated),
        ("lifeGained", s => s.LifeGained),
        ("creaturesLost", s => s.CreaturesLost),
    ];

    public static GameStatsView For(GameState g)
    {
        var left = g.Players.Where(p => !p.Lost).ToList();
        var over = g.Players.Count > 1 && left.Count <= 1;
        var players = g.Players.Select(p => new PlayerStatsView(p.Seat, p.Name, p.Life, p.Lost,
            Stats.Select(s => new StatLine(s.Key, Strings.Get($"stats.{s.Key}"), s.Of(p.Stats))).ToArray())).ToArray();
        var awards = new List<Award>();
        if (over && left is [var winner])
            awards.Add(new Award("winner", Strings.Get("award.winner.title"), Strings.Get("award.winner.text"), [winner.Seat], winner.Life));
        // One award per stat someone has any of; with one player there's no one to beat.
        if (g.Players.Count > 1)
            foreach (var (key, of) in Stats)
            {
                var best = g.Players.Max(p => of(p.Stats));
                if (best <= 0) continue;
                var seats = g.Players.Where(p => of(p.Stats) == best).Select(p => p.Seat).ToArray();
                awards.Add(new Award(key, Strings.Get($"award.{key}.title"), Strings.Get($"award.{key}.text", new { n = best }), seats, best));
            }
        return new GameStatsView(g.Turn, over, over && left is [var w] ? w.Seat : null, players, awards.ToArray());
    }
}
