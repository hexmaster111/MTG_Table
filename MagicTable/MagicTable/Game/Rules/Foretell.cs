using System.Text.RegularExpressions;

namespace MagicTable.Game;

// Foretell (Kaldheim): during your turn you may pay {2} and exile a card with foretell from your hand face down. On a
// later turn you may cast it from exile for its foretell cost. A foretold card is in its owner's exile with
// GameCard.ForetoldTurn set: only its owner sees what it is. Casting it is an ordinary CastAction.

public static class Foretelling
{
    /// <summary>What <paramref name="card"/> can be foretold for: its own foretell cost, or what Dream Devourer gives it ("Its
    /// foretell cost is equal to its mana cost reduced by {2}": <c>Less</c>). Null: it has no foretell.</summary>
    public static (string? Own, int? Less)? Of(GamePlayer owner, GameCard card)
    {
        if (card.Info.Foretell is { } own) return (own, null);
        if (card.IsToken || card.Info.FrontType.Contains("Land")) return null;
        return Rules.StaticsOf<ForetellGrantEffect>(owner).Select(e => (int?)e.Less).Max() is { } less ? (null, less) : null;
    }

    /// <summary>A mana cost with <paramref name="less"/> less generic mana: "{4}{U}{U}" reduced by {2} is "{2}{U}{U}".</summary>
    public static string Reduced(string cost, int less)
    {
        var reduced = Regex.Replace(cost, @"\{(\d+)\}", m =>
        {
            var n = int.Parse(m.Groups[1].Value);
            var off = Math.Min(n, less);
            less -= off;
            return n > off ? $"{{{n - off}}}" : "";
        });
        return reduced == "" ? "{0}" : reduced;
    }

    /// <summary>What casting a foretold card costs (of a split card, the half its info is swapped to). With a printed foretell
    /// cost and one an effect gave it, the lower one. Null: it isn't foretold, or can't be cast (a land).</summary>
    public static string? CastCost(GameCard card) => card.Foretold ? CastCost(card, card.Info) : null;

    public static string? CastCost(GameCard card, CardInfo info)
    {
        if (!card.Foretold || info.FrontType.Contains("Land")) return null;
        var given = card.ForetoldLess is { } less && info.ManaCost is { } mc ? Reduced(mc, less) : null;
        if (given == null || info.Foretell == null) return given ?? info.Foretell;
        return Total(given) < Total(info.Foretell) ? given : info.Foretell;

        static int Total(string cost) => ManaPayment.Parse(cost) is var c ? c.Generic + c.Pips.Length : 0;
    }

    /// <summary>Throws why <paramref name="seat"/> can't cast this foretold card now, whatever its cost and timing.</summary>
    public static void CheckCast(GameState g, int seat, GameCard card)
    {
        if (card.Owner != seat) throw new GameRuleException(Strings.Get("error.cast.notYours", new { card = Strings.Get("card.aFaceDownStart") }));
        if (card.ForetoldTurn >= g.Turn) throw new GameRuleException(Strings.Get("error.foretell.thisTurn", new { card = card.Id.Name }));
        if (CastCost(card) == null) throw new GameRuleException(Strings.Get("error.cast.noCost", new { card = card.Id.Name }));
    }

    /// <summary>What foretelling a card from the hand costs now: {2}, less with Cosmos Charger, nothing for the first one each
    /// turn with Ranar.</summary>
    public static string Cost(GameState g, GamePlayer p)
    {
        var rules = Rules.StaticsOf<ForetellRuleEffect>(p).ToList();
        if (rules.Any(r => r.FirstFree) && p.ForetellTurn != g.Turn) return "{0}";
        return $"{{{Math.Max(0, 2 - rules.Sum(r => r.Less))}}}";
    }

    /// <summary>The mana to tap to foretell <paramref name="card"/> now, or throws why it can't be. A special action: it doesn't
    /// use the stack, and can be done with something waiting on it.</summary>
    public static ManaPayment.Payment Check(GameState g, int seat, GameCard card, int[]? only = null)
    {
        var p = g.Player(seat);
        if (!p.Hand.Contains(card)) throw new GameRuleException(Strings.Get("error.foretell.notInHand"));
        if (Of(p, card) == null) throw new GameRuleException(Strings.Get("error.foretell.none", new { card = card.Id.Name }));
        if (g.ActiveSeat != seat && !Rules.StaticsOf<ForetellRuleEffect>(p).Any(r => r.AnyTurn))
            throw new GameRuleException(Strings.Get("error.foretell.notYourTurn"));
        var cost = Cost(g, p);
        var sources = ManaPayment.Sources(g, p, card, foretelling: true);
        return ManaPayment.Pay(ManaPayment.Parse(cost), ManaPayment.Only(sources, only), p.Life)
            ?? throw new GameRuleException(Strings.Get("error.foretell.cantAfford", new { cost, mana = ManaPayment.Amount(sources) }));
    }

    /// <summary>Exile it face down, foretold. <paramref name="less"/>: its foretell cost is its mana cost reduced by this much
    /// (null: only the one it has).</summary>
    public static void Exile(GameState g, int seat, GameCard card, int? less)
    {
        // A commander stays there: its owner wants to cast it from exile.
        new MoveAction(card.CardId, Zone.Exile, KeepCommander: true) { Seat = seat, ByEffect = true }.Apply(g);
        if (g.TryFind(card.CardId) is not { Zone: Zone.Exile }) return; // a token
        card.ForetoldTurn = g.Turn;
        card.ForetoldLess = less;
    }
}

/// <summary>Foretell a card from the hand: pay {2}, exile it face down.</summary>
/// <param name="Sources">The mana sources picked to pay with; null: the game picks.</param>
public record ForetellAction(int CardId, int[]? Sources = null) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.Find(CardId).Card;
        var p = g.Player(Seat);
        var payment = Foretelling.Check(g, Seat, card, Sources);
        var less = Foretelling.Of(p, card)!.Value.Less;
        ManaPayment.TapFor(g, Seat, payment);
        Foretelling.Exile(g, Seat, card, less);
        p.ForetellTurn = g.Turn;
        Rules.Foretold(g, Seat);
        return Strings.Get("log.foretold", new { player = p.Name });
    }
}

/// <summary>Static: "Each nonland card in your hand without foretell has foretell. Its foretell cost is equal to its mana cost
/// reduced by {2}" (<see cref="Less"/>).</summary>
public record ForetellGrantEffect(int Less) : Effect;

/// <summary>Static, about foretelling cards from the hand: "costs {1} less" (<see cref="Less"/>), "can be done on any player's
/// turn", "The first card you foretell each turn costs {0} to foretell".</summary>
public record ForetellRuleEffect(int Less = 0, bool AnyTurn = false, bool FirstFree = false) : Effect;

/// <summary>"Exile it face down. It becomes foretold." (<see cref="Less"/>: "Its foretell cost is its mana cost reduced by {2}").</summary>
public record BecomeForetoldEffect(CardRef Who, int? Less = null) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).ToList())
        {
            Foretelling.Exile(x.G, x.Seat, c, Less);
            if (c.Foretold) x.G.Notes.Add(Strings.Get("log.rules.becameForetold"));
        }
    }
}

/// <summary>Ethereal Valkyrie: "exile a card from your hand face down. It becomes foretold": picked once what came before
/// (a draw) is done.</summary>
public record ForetellFromHandEffect(int Less) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Me.Hand.Count == 0) return;
        Rules.Custom(x.G, x.Seat, x.Source, new Ability(AbilityKind.Triggered, Strings.Get("rules.foretellFromHand"), [new BecomeForetoldEffect(new CardRef(0), Less)], true,
            [new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.foretellWhat"), CardFilter.Any, Zone.Hand, Whose.You, 1, 1)]));
    }
}

/// <summary>"... If this spell was foretold, ... instead": <see cref="Else"/> when the condition doesn't hold.</summary>
public record IfStateElseEffect(StateCond Cond, Effect[] Then, Effect[] Else) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var e in Cond.Holds(x.G, x.Seat, x.Source) ? Then : Else)
        {
            e.Apply(x);
            if (x.Stopped) return;
        }
    }
}

public static partial class Rules
{
    /// <summary>"Whenever you foretell a card": foretelling it from the hand, not an effect that makes a card foretold.</summary>
    public static void Foretold(GameState g, int seat)
    {
        RefreshGrants(g);
        foreach (var c in g.Player(seat).Battlefield.ToList())
        {
            var abilities = Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.Foretells } && ModeOk(c, abilities[i])) Queue(g, seat, c, i, null, eventSeat: seat);
        }
    }
}

public static partial class Parser
{
    private static TriggerSpec? ForetellTrigger(string when) =>
        when == "Whenever you foretell a card" ? new(TriggerEvent.Foretells, true, Whose: Whose.You) : null;

    private static Ability? ForetellStatic(string line, string s)
    {
        Ability S(Effect e) => new(AbilityKind.Static, line, [e], true, []);
        if (Regex.Match(s, @"^Each nonland card in your hand without foretell has foretell\. Its foretell cost is equal to its mana cost reduced by \{(?<n>\d+)\}$") is { Success: true } gm)
            return S(new ForetellGrantEffect(int.Parse(gm.Groups["n"].Value)));
        if (Regex.Match(s, @"^Foretelling cards from your hand costs \{(?<n>\d+)\} less(?<any> and can be done on any player's turn)?$") is { Success: true } cm)
            return S(new ForetellRuleEffect(int.Parse(cm.Groups["n"].Value), AnyTurn: cm.Groups["any"].Success));
        if (s == "The first card you foretell each turn costs {0} to foretell") return S(new ForetellRuleEffect(FirstFree: true));
        return null;
    }

    /// <summary>Sentences that make a card foretold, read together.</summary>
    private static Effect[]? ForetellChunk(string text, State st)
    {
        if (Regex.Match(text, @"^(?:draw (?<d>\w+) cards?, then )?exile a card from your hand face down\. It becomes foretold\. Its foretell cost is its mana cost reduced by \{(?<n>\d+)\}$", I) is { Success: true } hm)
        {
            var exile = new ForetellFromHandEffect(int.Parse(hm.Groups["n"].Value));
            if (!hm.Groups["d"].Success) return [exile];
            return Number(hm.Groups["d"].Value) is { } d and > 0 ? [new DrawEffect(Who.You, d), exile] : null;
        }
        if (Regex.Match(text, @"^exile (?<who>.+?) face down\. It becomes foretold$", I) is { Success: true } em && CardRefOf(em.Groups["who"].Value, st) is { } who)
            return [new BecomeForetoldEffect(who)];
        return null;
    }

    /// <summary>"If this spell was foretold", "If this spell was cast from exile".</summary>
    private const string CastHow = "this spell was (?:foretold|cast from exile)";

    /// <summary>"If this spell was foretold, create X of those tokens instead", "If this spell was cast from exile, it deals 5
    /// damage to ... instead": in place of <paramref name="before"/>, the sentence before it. Null: not read.</summary>
    private static Effect? InsteadIfCast(string sentence, Effect[] before, State st)
    {
        if (before.Length == 0 || Regex.Match(sentence, $"^If (?<c>{CastHow}), (?<rest>.+) instead$", I) is not { Success: true } m
            || StateCondOf(m.Groups["c"].Value, st.Self) is not { } cond) return null;
        if (Regex.Match(m.Groups["rest"].Value, @"^create (?<n>\w+) of those tokens$", I) is { Success: true } tm)
            return before is [TokenEffect te] && Number(tm.Groups["n"].Value) is { } n ? new IfStateElseEffect(cond, [te with { N = n }], before) : null;
        // Nothing new to pick: it would be asked either way.
        var choices = st.Choices.Count;
        var then = Sentence(m.Groups["rest"].Value, st);
        if (then != null && st.Choices.Count == choices && then.All(e => e is not ByHandEffect)) return new IfStateElseEffect(cond, [.. then], before);
        st.Choices.RemoveRange(choices, st.Choices.Count - choices);
        return null;
    }
}
