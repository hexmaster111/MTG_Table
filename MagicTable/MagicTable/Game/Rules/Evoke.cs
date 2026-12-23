using System.Text.RegularExpressions;

namespace MagicTable.Game;

// Evoke (Lorwyn, Modern Horizons 2): another cost a creature may be cast for; if it was, it's sacrificed when it enters.
// Casting it that way is a CastAction with Evoke set: any extra cost and tax still apply, but not another alternative cost
// (flashback, foretell, "without paying its mana cost").

/// <summary>"Evoke {1}{B}", "Evoke—Exile a green card from your hand", "Evoke—{1}{B}{B}, Pay 3 life".</summary>
/// <param name="Text">The whole cost as written.</param>
/// <param name="Mana">Its mana; "" if none.</param>
/// <param name="Life">The life to pay.</param>
/// <param name="Exile">The cards to exile from the hand, picked as it is cast; null if none.</param>
public sealed record EvokeInfo(string Text, string Mana, int Life = 0, ChoiceSpec? Exile = null);

public static class Evoking
{
    /// <summary>The evoke cost, or throws why <paramref name="card"/> can't be cast for it from <paramref name="zone"/> now
    /// (its mana aside).</summary>
    public static EvokeInfo Check(GameState g, GamePlayer p, Zone zone, GameCard card)
    {
        if (card.Info.Evoke is not { } evoke) throw new GameRuleException(Strings.Get("error.evoke.none", new { card = card.Id.Name }));
        // Cast from there for a cost that is an alternative one already.
        if (card.Foretold || zone == Zone.Library && Rules.TopCastSource(p, card) == null || zone == Zone.Graveyard && (card.Info.Flashback != null || card.EscapeExile > 0 || Rules.GraveyardCastSource(g, p.Seat, card, false) == null))
            throw new GameRuleException(Strings.Get("error.evoke.notFromHere", new { card = card.Id.Name }));
        if (p.Life < evoke.Life || evoke.Exile is { } pick && p.Hand.Count(c => c != card && pick.Filter.Matches(c)) < pick.Min)
            throw new GameRuleException(Strings.Get("error.evoke.cantPay", new { card = card.Id.Name, cost = evoke.Text }));
        return evoke;
    }

    /// <summary>Pays what isn't mana: the life now; the card to exile is picked right away.</summary>
    public static void PayExtra(GameState g, int seat, GameCard card, EvokeInfo evoke)
    {
        if (evoke.Life > 0)
        {
            new LifeEffect(Who.You, -evoke.Life).Apply(new EffectContext { G = g, Seat = seat, Source = card, Answers = [], Seed = 0 });
            g.Notes.Add(Strings.Get("log.rules.paidLife", new { player = g.Name(seat), n = evoke.Life }));
        }
        if (evoke.Exile is { } pick)
            Rules.Custom(g, seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.evokeCost", new { cost = evoke.Text }),
                [new MoveEffect(new CardRef(0), Zone.Exile)], true,
                [pick with { OnlyIds = g.Player(seat).Hand.Where(c => c != card).Select(c => c.CardId).ToArray() }]));
    }

    /// <summary>It entered, cast for its evoke cost: the sacrifice waits like its other enter triggers, to resolve in the
    /// order its controller likes.</summary>
    public static void Entered(GameState g, int seat, GameCard card)
    {
        card.Evoked = true;
        Rules.Custom(g, seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.evokeSacrifice"), [new EvokeSacrificeEffect()], true, []));
    }
}

/// <summary>Evoke's trigger: its controller sacrifices it, if it is still the permanent that was evoked (not blinked since)
/// and still theirs.</summary>
public record EvokeSacrificeEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Source.Evoked && x.Me.Battlefield.Contains(x.Source)) Rules.Sacrifice(x.G, x.Seat, x.Source);
    }
}

public static partial class Parser
{
    /// <summary>An evoke line, or null if it isn't one or its cost isn't understood.</summary>
    private static EvokeInfo? EvokeOf(string line)
    {
        const string mana = @"(?:\{[^}]+\})+";
        if (Regex.Match(line, $"^Evoke (?<cost>{mana})$") is { Success: true } m) return new(m.Groups["cost"].Value, m.Groups["cost"].Value);
        if (Regex.Match(line, $@"^Evoke—(?<cost>(?:(?<mana>{mana}), )?(?:Pay (?<life>\d+) life|Exile (?<what>an? [\w ]*card) from your hand))\.?$") is not { Success: true } x) return null;
        var (text, paid) = (x.Groups["cost"].Value, x.Groups["mana"].Value);
        if (x.Groups["life"].Success) return new(text, paid, int.Parse(x.Groups["life"].Value));
        return CardFilter.Parse(Regex.Replace(x.Groups["what"].Value, "^an? ", "")) is { Loose: false } f
            ? new(text, paid, Exile: new ChoiceSpec(ChoiceKind.Card, x.Groups["what"].Value + " from your hand to exile", f, Zone.Hand, Whose.You, 1, 1))
            : null;
    }
}
