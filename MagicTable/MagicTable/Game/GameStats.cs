namespace MagicTable.Game;

/// <summary>What a player did over the whole game, for the end-of-game screen. Counted as actions apply, so undo and
/// redo (which replay the actions) keep it right.</summary>
public sealed class PlayerStats
{
    public int SpellsCast, LandsPlayed, PutOntoBattlefield, CardsDrawn, Turns;
    public int DamageToPlayers, BiggestHit, LifeGained, TokensCreated, Attackers, CreaturesLost;

    /// <summary>Times this player pressed undo. Not an action, so the replay doesn't count it: <see cref="TableGame"/>
    /// keeps it and puts it back after each replay.</summary>
    public int Undos;

    public int Mulligans, LifeLost, CommanderDamage, TopRolls;

    /// <summary>Minutes of this player's longest turn (finished turns; timed by <see cref="TableGame"/>).</summary>
    public int LongestTurn;

    /// <summary>Mana this player made on their own first turn: sources tapped for mana (by hand or to pay) and mana
    /// added to the pool (<see cref="GameStats.ManaMade"/>).</summary>
    public int FirstTurnMana;

    /// <summary>Most actions this player took in one of their own turns (<see cref="GameStats.Acted"/>).</summary>
    public int MostActions;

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
/// <param name="Records">The table's all-time records (<see cref="TableRecords"/>), this game's included.</param>
public record GameStatsView(int Turn, bool Over, int? Winner, PlayerStatsView[] Players, Award[] Awards, RecordsView? Records = null);

public static class GameStats
{
    // The stats shown, in order, and the award each one gives (stats.{key} / award.{key}.title / award.{key}.text).
    public static readonly (string Key, Func<PlayerStats, int> Of)[] Stats =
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
        ("lifeLost", s => s.LifeLost),
        ("commanderDamage", s => s.CommanderDamage),
        ("mulligans", s => s.Mulligans),
        ("topRolls", s => s.TopRolls),
        ("longestTurn", s => s.LongestTurn),
        ("firstTurnMana", s => s.FirstTurnMana),
        ("mostActions", s => s.MostActions),
        ("undos", s => s.Undos),
    ];

    /// <summary><paramref name="action"/> was just applied; <paramref name="turn"/> and <paramref name="active"/> are the
    /// turn and active seat from before it. Counts it toward <see cref="PlayerStats.MostActions"/> when the active player
    /// did it on their own turn. Ending the turn isn't counted.</summary>
    public static void Acted(GameState g, GameAction action, int turn, int active)
    {
        if (g.Turn != turn || action.Seat != active || action is NextTurnAction) return;
        if (g.ActionsTurn != turn) (g.ActionsTurn, g.ActionsThisTurn) = (turn, 0);
        var s = g.Player(active).Stats;
        s.MostActions = Math.Max(s.MostActions, ++g.ActionsThisTurn);
    }

    /// <summary><paramref name="p"/> made <paramref name="n"/> mana: counted for <see cref="PlayerStats.FirstTurnMana"/>
    /// when it's their first turn.</summary>
    public static void ManaMade(GameState g, GamePlayer p, int n)
    {
        if (n > 0 && IsFirstTurn(g, p)) p.Stats.FirstTurnMana += n;
    }

    /// <summary>It's <paramref name="p"/>'s turn and their first one of the game.</summary>
    public static bool IsFirstTurn(GameState g, GamePlayer p) => g.ActiveSeat == p.Seat && p.Stats.Turns == 1;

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
