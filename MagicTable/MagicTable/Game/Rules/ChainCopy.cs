using System.Text.RegularExpressions;

namespace MagicTable.Game;

// The Chains (Chain Lightning, Chain of Vapor, ...): "Then that player or that permanent's controller may pay {R}{R}. If
// the player does, they may copy this spell and may choose a new target for that copy." The one who was hit is asked on
// their phone; the copy waits like a cast spell, theirs, and asks the next one in turn when it resolves.

/// <summary>The player picked in <see cref="Slot"/>, or the controller of the permanent picked there (as it last was, if
/// it's gone), may do <see cref="Cost"/> to copy this spell.</summary>
/// <param name="Cost">What it costs them, with its own choices (<see cref="Picks"/>); empty: nothing.</param>
/// <param name="CostText">The cost as asked: "pay {R}{R}", "sacrifice a land".</param>
public record OfferCopyEffect(int Slot, Effect[] Cost, ChoiceSpec[] Picks, string CostText) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who.Target, Slot).Concat(x.Players(Who.ControllerOf, Slot)).Where(p => !p.Lost).Distinct().ToList())
        {
            // No land to sacrifice, no card to discard: nothing to ask.
            if (Picks.Any(c => Rules.Options(x.G, p.Seat, c, x.Source).Count < c.Min)) continue;
            var text = CostText == "" ? Strings.Get("rules.copyThis", new { card = x.Source.Id.Name })
                : Strings.Get("rules.copyThisFor", new { card = x.Source.Id.Name, cost = CostText });
            Rules.Custom(x.G, p.Seat, x.Source, new Ability(AbilityKind.Triggered, text, [.. Cost, new CopyThisSpellEffect()], true, Picks, Optional: true), x: x.X);
        }
    }
}

/// <summary>A copy of the source, a spell that has just resolved, for this ability's controller. Its targets are picked as
/// it resolves, so a new one comes for free (as with <see cref="CopySpellEffect"/>).</summary>
public record CopyThisSpellEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        var info = x.Source.Info;
        var i = Array.FindIndex(info.Abilities, a => a.Kind == AbilityKind.Spell);
        if (i < 0) return;
        x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, x.Seat, x.Source.CardId, x.Source.Id.Name, info, i, null, x.X) { Turn = x.G.Turn });
        x.G.Triggered.Add(x.Source.Id.Name);
        x.G.Notes.Add(Strings.Get("log.rules.spellCopied", new { player = x.Me.Name, card = x.Source.Id.Name }));
    }
}

public static partial class Parser
{
    /// <summary>"That creature's controller may pay {2}{U}. If the player does, they may copy this spell and may choose a new
    /// target for that copy"; Chain of Acid: "... may copy this spell and ...", at no cost.</summary>
    private static Effect[]? ChainCopyChunk(string t, State st)
    {
        var m = Regex.Match(t, @"^that (?:(?<any>player or that permanent's controller)|(?<card>creature|permanent)'s controller|player) may "
            + @"(?:(?:pay (?<mana>(?:\{[^}]+\})+)|(?<discard>discard a card)|sacrifice (?<sac>an? (?<what>[\w ]+?)) of their choice)\. If the player does, they may )?"
            + @"copy this spell and may choose a new target for that copy$", I);
        if (!m.Success) return null;
        var slot = m.Groups["any"].Success || m.Groups["card"].Success ? st.LastCard : st.LastPlayer;
        if (slot < 0 || m.Groups["any"].Success && st.Choices[slot].Kind != ChoiceKind.AnyTarget) return null;
        if (m.Groups["mana"].Success)
            return [new OfferCopyEffect(slot, [new PayEffect(m.Groups["mana"].Value)], [], $"pay {m.Groups["mana"].Value}")];
        if (m.Groups["discard"].Success)
            return [new OfferCopyEffect(slot, [new DiscardChosenEffect(0)],
                [new ChoiceSpec(ChoiceKind.Card, "card to discard", CardFilter.Any, Zone.Hand, Whose.You, 1, 1)], "discard a card")];
        if (!m.Groups["sac"].Success) return [new OfferCopyEffect(slot, [], [], "")];
        if (CardFilter.Parse(m.Groups["what"].Value) is not { Loose: false } f) return null;
        return [new OfferCopyEffect(slot, [new SacrificeEffect(new CardRef(0), StopIfNone: true)],
            [new ChoiceSpec(ChoiceKind.Card, $"{m.Groups["what"].Value} to sacrifice", f, Zone.Battlefield, Whose.You, 1, 1)], $"sacrifice {m.Groups["sac"].Value}")];
    }
}
