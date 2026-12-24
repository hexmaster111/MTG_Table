using System.Text.RegularExpressions;

namespace MagicTable.Game;

/// <summary>Wake the Dead: "Cast this spell only during combat on an opponent's turn." Berserk: "Cast this spell only
/// before the combat damage step." Checked as it is cast (<see cref="CastAction.Check"/>). Only the times the game keeps
/// track of: it has no declare attackers or blockers step, so wordings with those aren't read.</summary>
/// <param name="Line">The line as printed, which is also the reason given when it can't be cast.</param>
/// <param name="From">The first phase of the turn it can be cast in.</param>
/// <param name="To">The last one.</param>
/// <param name="YourTurn">Only on the caster's own turn (true) or only on an opponent's (false).</param>
/// <param name="BeforeDamage">Not once this turn's combat damage has been dealt.</param>
public record CastTiming(string Line, TurnPhase From = TurnPhase.Upkeep, TurnPhase To = TurnPhase.End, bool? YourTurn = null, bool BeforeDamage = false)
{
    public static CastTiming? Parse(string line)
    {
        if (Regex.Match(line, @"^Cast this spell only (?<when>[^.]+)\.?$") is not { Success: true } m) return null;
        return m.Groups["when"].Value switch
        {
            "before the combat damage step" => new(line, To: TurnPhase.Combat, BeforeDamage: true),
            "during combat" => new(line, TurnPhase.Combat, TurnPhase.Combat),
            "during combat on your turn" => new(line, TurnPhase.Combat, TurnPhase.Combat, true),
            "during combat on an opponent's turn" => new(line, TurnPhase.Combat, TurnPhase.Combat, false),
            "after combat" => new(line, TurnPhase.Main2),
            "during your turn" => new(line, YourTurn: true),
            "during an opponent's turn" => new(line, YourTurn: false),
            "during an opponent's upkeep" => new(line, TurnPhase.Upkeep, TurnPhase.Upkeep, false),
            "during your end step" => new(line, TurnPhase.End, TurnPhase.End, true),
            _ => null,
        };
    }

    /// <summary>Whether <paramref name="seat"/> can cast it now.</summary>
    public bool Met(GameState g, int seat) =>
        g.Phase >= From && g.Phase <= To
        && (YourTurn is not { } yours || yours == (g.ActiveSeat == seat))
        && !(BeforeDamage && g.CombatDoneTurn == g.Turn);
}
