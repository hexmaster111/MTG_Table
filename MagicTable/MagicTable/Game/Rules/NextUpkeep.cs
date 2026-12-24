using System.Text.RegularExpressions;
using MagicTable.API;
using MagicTable.Cards;

namespace MagicTable.Game;

/// <summary>Arcane Denial: "Its controller may draw up to two cards at the beginning of the next turn's upkeep": who it is
/// about is settled now; <see cref="Then"/> waits in <see cref="GameState.Delayed"/> until that upkeep (whoever's turn it
/// is), then it is theirs to do, on their phone.</summary>
/// <param name="Slot">The card ("its controller") or player choice.</param>
public record NextUpkeepEffect(Who Who, int Slot, Ability Then) : Effect
{
    /// <summary>The card in <see cref="Slot"/> is a spell: "its controller" is who cast it.</summary>
    public bool Spell { get; init; }

    public override void Apply(EffectContext x)
    {
        // A countered ability's controller is only known to the context.
        var ability = x.Slot(Slot).Any(x.CounteredAbilities.ContainsKey);
        var players = ability ? x.Players(Who, Slot) : ManifestEffect.PlayersOf(x, Who, Slot, Spell);
        foreach (var p in players.Where(p => !p.Lost).Distinct().ToList())
        {
            x.G.Delayed.Add(new PendingTrigger(x.G.NextPendingId++, p.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, x.X, Custom: Then)
                { NextUpkeep = true });
            x.G.Notes.Add(Strings.Get("log.rules.nextUpkeep", new { card = x.Source.Id.Name, player = p.Name, text = Then.Text }));
        }
    }
}

/// <summary>"Draw up to two cards": as many as picked in <see cref="Slot"/> (nothing picked: none).</summary>
public record DrawUpToEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is [> 0 and var n, ..]) Rules.Draw(x, new Draws(x.Seat, n));
    }
}

public static partial class Parser
{
    /// <summary>"[Someone (may)] do something at the beginning of the next turn's upkeep".</summary>
    private static NextUpkeepEffect? NextUpkeepClause(string s, State st)
    {
        var m = Regex.Match(s, @"^(?:(?<who>you|its controller|that player|target player|target opponent|each player|each opponent) )?(?<may>may )?(?<rest>draws? .+) at the beginning of the next turn's upkeep$", I);
        if (!m.Success) return null;
        var rest = Regex.Replace(m.Groups["rest"].Value, "^draws ", "draw ", I);
        var (effects, choices, ok, _, _) = Effects(rest, st.Self, 0, []);
        if (!ok || effects.Any(e => e is ByHandEffect)) return null;
        if (WhoOf(m.Groups["who"].Success ? m.Groups["who"].Value : "you", st) is not { } who) return null;
        var then = new Ability(AbilityKind.Triggered, char.ToUpperInvariant(rest[0]) + rest[1..] + ".", effects, true, choices) { Optional = m.Groups["may"].Success };
        return new NextUpkeepEffect(who.Who, who.Slot, then) { Spell = who.Who == Who.ControllerOf && st.Choices[who.Slot].Kind == ChoiceKind.Spell };
    }
}
