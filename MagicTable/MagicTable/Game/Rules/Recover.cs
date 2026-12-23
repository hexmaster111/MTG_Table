using System.Text.RegularExpressions;
using MagicTable.API;

namespace MagicTable.Game;

/// <summary>Recover: "When a creature is put into your graveyard from the battlefield, you may pay the cost. If you do,
/// return this card from your graveyard to your hand. Otherwise, exile this card." Resolving it pays; skipping it, or
/// leaving it until the turn is over, is <see cref="RecoverDeclineEffect"/>.</summary>
/// <param name="Cost">Its mana cost; "" for half the player's life, rounded up (<see cref="HalfLife"/>).</param>
public record RecoverEffect(string Cost) : Effect, IHeldQuestion
{
    /// <summary>"Recover—Pay half your life, rounded up."</summary>
    public bool HalfLife { get; init; }
    /// <summary>The card as it was in the graveyard when this triggered (<see cref="GameCard.GraveyardStamp"/>).</summary>
    public int Stamp { get; init; }

    public override void Apply(EffectContext x)
    {
        // Gone in the meantime (another creature's recover was paid, say): nothing to pay for.
        if (Rules.StillInGraveyard(x.G, x.Source, Stamp) is not { } card) return;
        if (HalfLife) x.Me.Life -= Rules.HalfLife(x.Me);
        else new PayEffect(Cost).Apply(x);
        x.Move(card, Zone.Hand);
    }
}

/// <summary>A recover cost that wasn't paid: the card is exiled, if it is still there.</summary>
public record RecoverDeclineEffect(int Stamp) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (Rules.StillInGraveyard(x.G, x.Source, Stamp) is not { } card) return;
        x.Move(card, Zone.Exile);
        x.G.Notes.Add(Strings.Get("log.rules.recoverUnpaid", new { card = card.Id.Name }));
    }
}

public static partial class Rules
{
    public static GameCard? StillInGraveyard(GameState g, GameCard card, int stamp) =>
        g.TryFind(card.CardId) is { Zone: Zone.Graveyard } f && f.Card.GraveyardStamp == stamp ? f.Card : null;

    public static int HalfLife(GamePlayer p) => Math.Max(0, (p.Life + 1) / 2);

    /// <summary><paramref name="died"/> was put into its owner's graveyard from the battlefield: the recover cards there trigger.</summary>
    private static void Recovers(GameState g, GameCard died)
    {
        foreach (var c in g.Player(died.Owner).Graveyard.ToList())
        {
            // On the battlefield until the same moment (itself, or a Wrath of God): it wasn't in the graveyard to see it.
            if (c == died || c.GraveyardFromField && c.GraveyardStamp >= g.TogetherSince) continue;
            // A spell on the stack isn't in the graveyard yet, though the game keeps it there.
            if (g.ResolvingSpell == c.CardId || g.Pending.Any(t => t.SourceCardId == c.CardId && t.Of.Kind == AbilityKind.Spell)) continue;
            foreach (var e in Abilities(c).SelectMany(a => a.Effects).OfType<RecoverEffect>())
            {
                var cost = e.HalfLife ? Strings.Get("rules.recoverHalfLife") : e.Cost;
                Custom(g, died.Owner, c, new Ability(AbilityKind.Triggered, Strings.Get("rules.recover", new { cost, card = c.Id.Name }),
                    [e with { Stamp = c.GraveyardStamp }], true, [], Optional: true) { OnSkip = [new RecoverDeclineEffect(c.GraveyardStamp)] }, died.CardId);
            }
        }
    }
}

public static partial class Parser
{
    /// <summary>"Recover {2}{B}", "Recover—Pay half your life, rounded up."; null for anything else, other costs included.
    /// It is <see cref="Rules.Recovers"/> that makes it trigger, from the graveyard.</summary>
    private static Ability? Recover(string line)
    {
        var m = Regex.Match(line.Trim(), @"^Recover(?: (?<cost>(?:\{(?:\d+|[WUBRGC](?:/[WUBRGP])?)\})+)|—(?<half>Pay half your life, rounded up)\.?)$", I);
        if (!m.Success) return null;
        var trigger = new TriggerSpec(TriggerEvent.Dies, false, true, CardFilter.Parse("creature"), Whose.Any) { OwnerGraveyard = true };
        return new Ability(AbilityKind.Triggered, line, [new RecoverEffect(m.Groups["cost"].Value) { HalfLife = m.Groups["half"].Success }], true, [],
            Trigger: trigger, Optional: true) { FromGraveyard = true };
    }
}
