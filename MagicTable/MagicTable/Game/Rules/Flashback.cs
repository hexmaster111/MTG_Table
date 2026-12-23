using System.Text.RegularExpressions;

namespace MagicTable.Game;

// Flashback with a cost that isn't only mana: "Flashback—{1}{U}, Pay 3 life", "Flashback—Sacrifice three creatures".
// CardInfo.Flashback is its mana ("" if none), and what is said here is about the rest (CardInfo.FlashbackExtra). It is paid
// as the card is cast: the life at once; cards to sacrifice, discard or tap are picked right away, and the spell waits for that.

/// <param name="Text">The whole cost as written ("{1}{U}, Pay 3 life").</param>
/// <param name="Life">The life to pay.</param>
/// <param name="Pick">The cards to sacrifice (battlefield), tap (untapped ones) or discard (hand); null if none.</param>
public sealed record FlashbackExtra(string Text, int Life = 0, ChoiceSpec? Pick = null);

public static class Flashbacks
{
    /// <summary>Throws if <paramref name="p"/> can't pay the part that isn't mana now.</summary>
    public static void Check(GameState g, GamePlayer p, GameCard card, FlashbackExtra extra)
    {
        if (p.Life < extra.Life || extra.Pick is { } pick && Rules.Options(g, p.Seat, pick, card).Count < pick.Min)
            throw new GameRuleException(Strings.Get("error.cast.flashbackExtra", new { card = card.Id.Name, cost = extra.Text }));
    }

    public static void Pay(GameState g, int seat, GameCard card, FlashbackExtra extra)
    {
        if (extra.Life > 0)
        {
            new LifeEffect(Who.You, -extra.Life).Apply(new EffectContext { G = g, Seat = seat, Source = card, Answers = [], Seed = 0 });
            g.Notes.Add(Strings.Get("log.rules.paidLife", new { player = g.Name(seat), n = extra.Life }));
        }
        if (extra.Pick is not { } pick) return;
        Effect pay = pick.Zone == Zone.Hand ? new DiscardChosenEffect(0)
            : pick.Untapped ? new TapEffect(new CardRef(0), true)
            : new SacrificeEffect(new CardRef(0));
        Rules.Custom(g, seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.flashbackCost", new { cost = extra.Text }), [pay], true, [pick]) { SpellCost = true });
    }

    /// <summary>The part of the spell's flashback cost that is still to be picked, or null.</summary>
    public static PendingTrigger? Unpaid(GameState g, PendingTrigger spell) =>
        Rules.IsOnStack(spell) && spell.Activated == null
            ? g.Pending.FirstOrDefault(t => t.SourceCardId == spell.SourceCardId && t.Custom is { SpellCost: true }) : null;
}

public static partial class Parser
{
    /// <summary>A flashback line whose cost isn't only mana, or null if it isn't one or its cost isn't understood.</summary>
    private static (string Mana, FlashbackExtra Extra)? FlashbackExtraOf(string line)
    {
        if (Regex.Match(line, @"^Flashback—(?<cost>(?:(?<mana>(?:\{[^}]+\})+), )?(?<extra>[^{},]+?))\.?$") is not { Success: true } m) return null;
        var (text, mana, extra) = (m.Groups["cost"].Value, m.Groups["mana"].Value, m.Groups["extra"].Value);
        // Only without mana: a creature tapped for the mana couldn't be tapped for this too.
        if (mana == "" && Regex.Match(extra, @"^Tap (?<n>an|two|three|four) (?<f>untapped (?<what>[\w ]+)) you control$") is { Success: true } tap)
            return Number(tap.Groups["n"].Value) is { } n && CardFilter.Parse(tap.Groups["what"].Value) is { Loose: false } f
                ? (mana, new(text, Pick: new ChoiceSpec(ChoiceKind.Card, $"{tap.Groups["n"].Value} {tap.Groups["f"].Value} to tap", f, Zone.Battlefield, Whose.You, n, n, Untapped: true)))
                : null;
        // Life, sacrificing and discarding are written (and read) like a kicker's.
        return KickerExtra(extra) is { ExtraReturn: false } k ? (mana, new(text, k.ExtraLife, k.ExtraPick)) : null;
    }
}
