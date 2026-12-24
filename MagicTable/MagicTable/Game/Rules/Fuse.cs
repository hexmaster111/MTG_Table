namespace MagicTable.Game;

// Fuse (Dragon's Maze): "You may cast one or both halves of this card from your hand."
// Casting both (CastAction.Half: 2) is casting one spell with the characteristics of the two halves together, for both mana
// costs: CardInfo.AsFused. It resolves as one spell, whose ability (CardInfo.Fused) asks for the targets of both halves, then
// does what the left half says and then what the right one says.
public static class Fusing
{
    /// <summary>The <see cref="CastAction.Half"/> that casts both.</summary>
    public const int Both = 2;

    /// <summary>The split card with what casting both its halves does, if it has fuse.</summary>
    public static CardInfo WithFuse(CardInfo info, string name) =>
        info is { HasHalves: true, Other: { } right } && info.Keywords.Contains("fuse") && right.Keywords.Contains("fuse")
        && SpellOf(info) is { } a && SpellOf(right) is { } b && name.Split(" // ") is [var first, var second]
            ? info with { Fused = Parser.Fuse((first, a), (second, b)) } : info;

    private static Ability? SpellOf(CardInfo half) => half.Abilities.FirstOrDefault(a => a.Kind == AbilityKind.Spell);

    /// <summary>The spell cast when both halves are, or null for a card without fuse.</summary>
    public static CardInfo? AsFused(CardInfo card)
    {
        if (card is not { Fused: { } fused, Other: { } right }) return null;
        return card with
        {
            ManaCost = card.ManaCost != null && right.ManaCost != null ? card.ManaCost + right.ManaCost : null,
            // An instant and a sorcery together are cast as a sorcery.
            Flash = card.Flash && right.Flash,
            Abilities = [fused, .. card.Abilities.Concat(right.Abilities).Where(a => a.Kind != AbilityKind.Spell)],
            Keywords = card.Keywords.Union(right.Keywords).ToArray(),
            Other = null, Fused = null,
        };
    }
}

/// <summary>One half of a fused spell, done as the spell it would be by itself: "it", "if you do" and X (counted now, after
/// the half before it) are its own.</summary>
public record FusedHalfEffect(Effect[] Effects, XCount? XFrom = null) : Effect
{
    public override void Apply(EffectContext x) => x.RunIn(new EffectContext
    {
        G = x.G, Seat = x.Seat, Source = x.Source, Answers = x.Answers, Seed = x.Seed, TriggerTurn = x.TriggerTurn,
        X = XFrom is { FromCost: false } from ? Rules.CountX(x.G, x.Seat, from, x.Source) : x.X,
    }, Effects);
}

public static partial class Parser
{
    /// <summary>The ability of two halves cast together: the choices of both, then the effects of each. A half the game can't
    /// do (or whose choices only work by themselves) is left to do by hand, in its place.</summary>
    public static Ability Fuse((string Name, Ability Spell) left, (string Name, Ability Spell) right)
    {
        var choices = new List<ChoiceSpec>();
        var effects = new List<Effect>();
        foreach (var (name, spell) in new[] { left, right })
        {
            // Read again, for the numbers of its choices to follow the ones of the half before.
            if (spell.Supported && !spell.Optional && Effects(spell.Text, SelfPattern(name), choices.Count, choices) is { Ok: true, Optional: false } half
                && half.X is not { Sacrificed: true } && !half.Choices.Skip(choices.Count).Any(c => c.MaxIsX || c.PaidWithX))
            {
                choices = [.. half.Choices];
                effects.Add(new FusedHalfEffect(half.Effects, half.X));
            }
            else effects.Add(new ByHandEffect(spell.Text));
        }
        return new Ability(AbilityKind.Spell, $"{left.Spell.Text} {right.Spell.Text}", effects.ToArray(), effects.Any(e => e is not ByHandEffect), choices.ToArray());
    }
}
