namespace MagicTable.Game;

// Flip cards (Nezumi Graverobber // Nighteyes the Desecrator): both halves are on the front, the other one upside down.
// Everywhere the card is only its normal half; flipped on the battlefield (GameCard.Flipped) it has the name, types, power,
// toughness and text of the other (CardInfo.Flip), with the same mana cost and colors. It stays the same permanent: its
// counters, damage and attachments stay. Being flipped isn't copied, and ends when it leaves.

public static partial class Rules
{
    /// <summary>The name of a flip card's other half.</summary>
    public static string FlipName(GameCard c) => c.Id.Name.Split(" // ") is [_, var name, ..] ? name : c.Id.Name;

    /// <summary>Flip a flip card on the battlefield, or (by hand only) turn it back. False if there is nothing to do.</summary>
    public static bool SetFlipped(GameState g, GameCard c, bool flipped = true)
    {
        if (c.FaceDown || c.Flipped == flipped || c.Unflipped.Flip == null) return false;
        c.Flipped = flipped;
        // Its abilities are others now.
        c.OnceTurns.Clear();
        c.Activations.Clear();
        RefreshGrants(g);
        return true;
    }
}

/// <summary>"Flip this creature": see <see cref="Rules.SetFlipped"/>. A flipped one can't be flipped again.</summary>
public record FlipEffect(CardRef Who) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).Where(c => x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield }).ToList())
        {
            if (!Rules.SetFlipped(x.G, c)) continue;
            x.G.Notes.Add(Strings.Get("log.rules.flips", new { card = c.Id.Name, name = Rules.FlipName(c) }));
            x.Touched.Add(c.CardId); // less toughness than its damage
        }
    }
}

/// <summary>"If no cards are in that graveyard, ...": the graveyard <paramref name="Of"/>, exiled just before, was in.</summary>
public record IfGraveyardEmptyEffect(CardRef Of, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        // A card is only ever in its owner's graveyard.
        if (x.Cards(Of).FirstOrDefault() is { } card && x.G.Player(card.Owner).Graveyard.Count == 0) x.Run(Then);
    }
}
