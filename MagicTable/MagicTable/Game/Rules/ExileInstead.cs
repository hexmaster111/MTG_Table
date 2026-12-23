using System.Text.RegularExpressions;

namespace MagicTable.Game;

// "If a creature would die this turn, exile it instead" (Flaying Tendrils) and "If a permanent you control would be put
// into a graveyard from the battlefield this turn, exile it instead. Return it to the battlefield under its owner's control
// at the beginning of the next end step" (Cosmic Intervention): a replacement effect for the rest of the turn, also for
// permanents that weren't there yet. MoveAction asks ExileInstead.For.

/// <summary>Permanents matching <see cref="Filter"/> controlled by <see cref="Whose"/> (relative to <see cref="Seat"/>, who
/// cast it) that would go to a graveyard on <see cref="Turn"/> are exiled instead. <see cref="Return"/>: they come back at
/// the beginning of the next end step.</summary>
public sealed record ExileInstead(int Turn, int Seat, CardFilter Filter, Whose Whose, bool Return, int SourceCardId, string Name, CardInfo Info)
{
    /// <summary>The one that applies to <paramref name="card"/>, about to go from <paramref name="controller"/>'s
    /// battlefield to a graveyard. One that brings it back goes first, as its controller would choose.</summary>
    public static ExileInstead? For(GameState g, GamePlayer controller, GameCard card) =>
        g.ExileInsteads.Where(e => e.Turn == g.Turn && Rules.IsWhose(e.Whose, controller.Seat, e.Seat) && e.Filter.Matches(card))
            .OrderByDescending(e => e.Return).FirstOrDefault();

    /// <summary>The card was exiled: one trigger brings back all the cards of this effect.</summary>
    public void ReturnLater(GameState g, GameCard card)
    {
        g.Notes.Add(Strings.Get("log.rules.delayed", new { card = card.Id.Name }));
        var at = g.Delayed.FindIndex(d => d.SourceCardId == SourceCardId && d.Seat == Seat && d.Custom?.Effects is [ReturnIdsEffect { Together: true }]);
        int[] ids = at >= 0 ? [.. ((ReturnIdsEffect)g.Delayed[at].Custom!.Effects[0]).Ids, card.CardId] : [card.CardId];
        var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.returnAllAtEnd"), [new ReturnIdsEffect(ids) { Together = true }], true, []);
        if (at >= 0) g.Delayed[at] = g.Delayed[at] with { Custom = ab };
        else g.Delayed.Add(new PendingTrigger(g.NextPendingId++, Seat, SourceCardId, Name, Info, -1, null, Custom: ab));
    }
}

/// <summary>Makes an <see cref="ExileInstead"/> for this turn.</summary>
/// <param name="What">Which permanents, as written ("a permanent you control"), for the log.</param>
public record ExileInsteadEffect(CardFilter Filter, Whose Whose, bool Return, string What) : Effect
{
    public override void Apply(EffectContext x)
    {
        x.G.ExileInsteads.RemoveAll(e => e.Turn != x.G.Turn);
        x.G.ExileInsteads.Add(new ExileInstead(x.G.Turn, x.Seat, Filter, Whose, Return, x.Source.CardId, x.Source.Id.Name, x.Source.Info));
        x.G.Notes.Add(Strings.Get(Return ? "log.rules.exileAndReturnThisTurn" : "log.rules.exileThisTurn", new { what = What }));
    }
}

public static partial class Parser
{
    private static Effect[]? ExileInsteadChunk(string text)
    {
        var m = Regex.Match(text, @"^if (?<what>an? (?<f>[\w ]+?)(?<w> you control| an opponent controls| your opponents control)?) would (?<how>die|be put into a graveyard from the battlefield) this turn, exile it instead(?<r>\. Return it to the battlefield under its owner's control at the beginning of the next end step)?$", I);
        if (!m.Success || CardFilter.Parse(m.Groups["f"].Value) is not { Loose: false } f) return null;
        // Only creatures (and planeswalkers) die.
        if (m.Groups["how"].Value == "die" && !m.Groups["f"].Value.Contains("creature")) return null;
        var whose = m.Groups["w"].Value switch { "" => Whose.Any, " you control" => Whose.You, _ => Whose.Opponents };
        return [new ExileInsteadEffect(f, whose, m.Groups["r"].Success, m.Groups["what"].Value)];
    }
}
