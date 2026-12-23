using System.Text.RegularExpressions;
using MagicTable.API;

namespace MagicTable.Game;

/// <summary>Undying and persist: the creature that died comes back under its owner's control with a <see cref="Kind"/>
/// counter on it, if it is still in the graveyard. <see cref="Stamp"/>: as it was when it died (<see cref="GameCard.Stamp"/>);
/// once it has been back on the battlefield (undying and persist both), it is another creature.</summary>
public record ReturnDiedEffect(string Kind, int Stamp) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Graveyard } f || f.Card.Stamp != Stamp) return;
        var card = f.Card;
        // It enters with the counter: there already for what looks at it entering (evolve).
        var n = Rules.CountersMade(x.G, x.G.Player(card.Owner), 1, Kind, x.Seat);
        card.Counters[Kind] = n;
        x.Move(card, Zone.Battlefield, toSeat: card.Owner);
        if (x.G.TryFind(card.CardId) is not { Zone: Zone.Battlefield })
        {
            card.Counters.Remove(Kind);
            return;
        }
        Rules.CancelCounters(card);
        x.G.Notes.Add(Strings.Get("log.rules.returnedWith", new { card = card.Id.Name, counters = Strings.Plural("log.counters", n, new { counter = Kind }) }));
    }
}

public static partial class Rules
{
    /// <summary>The keywords that bring a creature back as it dies, and the counter it must not have had and comes back with.</summary>
    private static readonly (string Keyword, string Counter)[] DyingReturns = [("undying", "+1/+1"), ("persist", "-1/-1")];

    /// <summary>Those of them <paramref name="card"/> has now, printed, gained or given (<see cref="GameCard.LastReturns"/>).</summary>
    public static string[] ReturnsWhenDying(GameState g, GameCard card) =>
        DyingReturns.Where(r => HasKeyword(g, card, r.Keyword)).Select(r => r.Keyword).ToArray();

    /// <summary>"When this creature dies, if it had no +1/+1 counters on it, return it to the battlefield under its owner's
    /// control with a +1/+1 counter on it": a trigger of whoever controlled it. A token can't come back.</summary>
    private static void ReturnsAfterDying(GameState g, GameCard card, GamePlayer controller)
    {
        if (card.IsToken) return;
        foreach (var (keyword, counter) in DyingReturns)
            if (card.LastReturns.Contains(keyword) && card.LastCounters.GetValueOrDefault(counter) <= 0)
                Custom(g, controller.Seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules." + keyword, new { card = card.Id.Name }),
                    [new ReturnDiedEffect(counter, card.Stamp)], true, []), card.CardId);
    }

    /// <summary>+1/+1 and -1/-1 counters on the same permanent take each other off.</summary>
    public static void CancelCounters(GameCard card)
    {
        var n = Math.Min(card.Counters.GetValueOrDefault("+1/+1"), card.Counters.GetValueOrDefault("-1/-1"));
        if (n <= 0) return;
        foreach (var kind in new[] { "+1/+1", "-1/-1" })
            if ((card.Counters[kind] -= n) <= 0) card.Counters.Remove(kind);
    }
}

public static partial class Parser
{
    /// <summary>Cauldron of Souls: "Choose any number of target creatures. Each of those creatures gains persist until end of turn."</summary>
    private static Effect[]? EachChosenGainsChunk(string t, State st)
    {
        var m = Regex.Match(t, @"^Choose any number of target creatures\. Each of those creatures gains (?<kw>[\w ,]+) until end of turn$", I);
        if (!m.Success || KeywordList(m.Groups["kw"].Value) is not { } kws) return null;
        var slot = st.LastCard = st.Add(new ChoiceSpec(ChoiceKind.Card, "any number of target creatures", CardFilter.Parse("creature"), Zone.Battlefield, Whose.Any, 0, 99));
        return [new GainKeywordsEffect(new CardRef(slot), kws)];
    }
}
