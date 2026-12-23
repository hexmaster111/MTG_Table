using System.Text.RegularExpressions;

namespace MagicTable.Game;

// "As an additional cost to cast this spell, pay X life." (Toxic Deluge, Hatred) / "pay 3 life" (Withering Boon). It is paid
// as the spell is cast, on top of whatever else it is cast for (CastAction.Check, CastAction.X). A spell an effect casts for
// free costs it too: X is then picked right after, and the spell waits for that.

/// <param name="Life">The life to pay; 0 when it is X.</param>
/// <param name="X">"pay X life": the X the player picks as they cast it, which the spell's effects use too.</param>
public sealed record SpellLifeCost(int Life, bool X = false)
{
    public static SpellLifeCost? Parse(string line) =>
        Regex.Match(line, @"^As an additional cost to cast this spell, pay (?:(?<x>X)|(?<n>\d+)) life\.?$") is { Success: true } m
            ? m.Groups["x"].Success ? new(0, true) : new(int.Parse(m.Groups["n"].Value))
            : null;

    public int For(int x) => X ? x : Life;
}

public static class SpellLife
{
    /// <summary>The life casting <paramref name="card"/> costs, or throws if <paramref name="p"/> doesn't have it next to the
    /// <paramref name="other"/> life the cast costs.</summary>
    public static int Check(GamePlayer p, GameCard card, int x, int other = 0)
    {
        var life = card.Info.LifeCost?.For(x) ?? 0;
        if (life > 0 && p.Life < life + other)
            throw new GameRuleException(Strings.Get("error.cast.life", new { card = card.Id.Name, n = life + other, life = p.Life }));
        return life;
    }

    public static void Pay(GameState g, int seat, GameCard card, int x)
    {
        if (card.Info.LifeCost?.For(x) is not (> 0 and var life)) return;
        new LifeEffect(Who.You, -life).Apply(new EffectContext { G = g, Seat = seat, Source = card, Answers = [], Seed = 0 });
        g.Notes.Add(Strings.Get("log.rules.paidLife", new { player = g.Name(seat), n = life }));
    }

    /// <summary>An effect casts the instant or sorcery without paying its mana cost: {X} is 0, but life it costs is still
    /// paid. How much, for "pay X life", is a pick the spell waits for (<see cref="Flashbacks.Unpaid"/>); skipped, X is 0.</summary>
    public static void CastFree(GameState g, int seat, GameCard card)
    {
        var p = g.Player(seat);
        Check(p, card, 0);
        Pay(g, seat, card, 0);
        var before = g.NextPendingId;
        Rules.SpellCast(g, seat, card, 0);
        // With {X} in its mana cost too, X can only be 0 (Bond of Agony).
        if (card.Info.LifeCost is not { X: true } || card.Info.ManaCost?.Contains("{X}") == true || p.Life <= 0) return;
        var spells = g.Pending.Where(t => t.Id >= before && t.SourceCardId == card.CardId).Select(t => t.Id).ToArray();
        if (spells.Length == 0) return;
        var pick = new ChoiceSpec(ChoiceKind.Mode, Strings.Get("choice.payLifeX"), CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)
            { Labels = Enumerable.Range(0, Math.Min(99, p.Life) + 1).Select(n => Strings.Get("choice.xIs", new { x = n })).ToArray() };
        Rules.Custom(g, seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.payLifeX"), [new PaySpellLifeEffect(0, spells)], true, [pick]) { SpellCost = true });
    }
}

/// <summary>Pays the X life (option id = X + 1) of a spell already cast: that is the X of the waiting
/// <paramref name="Spells"/> (it, and its storm copies).</summary>
public record PaySpellLifeEffect(int Slot, int[] Spells) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is not [> 0 and var id, ..] || !x.G.Pending.Any(t => Spells.Contains(t.Id))) return; // countered by now
        var n = id - 1;
        SpellLife.Check(x.Me, x.Source, n);
        SpellLife.Pay(x.G, x.Seat, x.Source, n);
        for (var i = 0; i < x.G.Pending.Count; i++)
            if (Spells.Contains(x.G.Pending[i].Id)) x.G.Pending[i] = x.G.Pending[i] with { X = n };
    }
}
