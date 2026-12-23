namespace MagicTable.Game;

// Buyback: "You may pay an additional {3} as you cast this spell. If you do, put this card into your hand as it resolves."
// It is paid like a kicker (KickerInfo.Buyback, CastAction.Kicks), and the spell waiting to resolve remembers it
// (PendingTrigger.Buyback): a countered spell, or a copy, doesn't come back.
public static class Buybacks
{
    /// <summary>The part of the spell's buyback cost that is still to be picked ("Sacrifice a land"), or null.</summary>
    public static PendingTrigger? Unpaid(GameState g, PendingTrigger spell) =>
        spell.Buyback ? g.Pending.FirstOrDefault(t => t.SourceCardId == spell.SourceCardId && t.Custom?.OnSkip is [ForgoBuybackEffect]) : null;

    /// <summary>The spell resolved: with its buyback paid it goes from the stack (it waits in the graveyard) to its owner's
    /// hand. Not from exile (flashback), nor when its own effect put it somewhere else.</summary>
    public static void Resolved(GameState g, PendingTrigger spell)
    {
        if (!spell.Buyback || g.TryFind(spell.SourceCardId) is not { Zone: Zone.Graveyard } f) return;
        g.FromStack.Add(f.Card.CardId);
        new MoveAction(f.Card.CardId, Zone.Hand) { Seat = spell.Seat }.Apply(g);
        g.Notes.Add(Strings.Get("log.rules.boughtBack", new { card = spell.Name, player = g.Name(f.Card.Owner) }));
    }
}

/// <summary>The buyback's other cost was skipped instead of paid: the spell isn't bought back.</summary>
public record ForgoBuybackEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        for (var i = 0; i < x.G.Pending.Count; i++)
            if (x.G.Pending[i] is { Buyback: true } t && t.SourceCardId == x.Source.CardId) x.G.Pending[i] = t with { Buyback = false };
        x.G.Notes.Add(Strings.Get("log.rules.buybackForgone", new { card = x.Source.Id.Name }));
    }
}
