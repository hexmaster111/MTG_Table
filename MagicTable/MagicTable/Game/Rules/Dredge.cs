using System.Text.Json.Serialization;

namespace MagicTable.Game;

// Dredge N: "If you would draw a card, you may mill N cards instead. If you do, return this card from your graveyard to
// your hand." Every draw goes through Rules.Draw. Where the player has a card to dredge, that one card isn't drawn yet:
// they are asked first (a waiting entry of its own), and everything that comes after the draw, the next cards and the
// rest of the ability ("then discard two cards"), waits for the answer. That is EffectContext.Held: an effect that asks
// sets it, each list of effects it is in (EffectContext.Run) adds what it still had to do and stops, and the answer
// runs it all in the same context (Rules.Resume).

/// <summary>Cards still to be drawn by <paramref name="Seat"/>.</summary>
public readonly record struct Draws(int Seat, int N);

/// <summary>The rest of a draw, after one of its cards was asked about. Made in play.</summary>
public record DrawsEffect(Draws[] Left) : Effect
{
    public override void Apply(EffectContext x) => Rules.Draw(x, Left);
}

/// <summary>The answer to "draw a card, or dredge?": the card picked is dredged; none (or skipped, or it can't be
/// anymore) and the card is drawn. Then what waited for it in <see cref="Waiting"/>, the context of the ability that draws.</summary>
public record DredgeEffect([property: JsonIgnore] EffectContext Waiting, Draws[] Left) : Effect, IHeldQuestion
{
    public override void Apply(EffectContext x)
    {
        var p = x.G.Player(Left[0].Seat);
        if (x.Slot(0) is [var id, ..] && Rules.Dredgers(x.G, p).FirstOrDefault(c => c.CardId == id) is { } card)
        {
            var milled = p.Library.Take(card.Info.Dredge).Select(c => c.Id.Name).ToArray();
            new MillAction(card.Info.Dredge) { Seat = p.Seat }.Apply(x.G);
            new MoveAction(card.CardId, Zone.Hand) { Seat = p.Seat, ByEffect = true }.Apply(x.G);
            x.G.Notes.Add(Strings.Get("log.rules.dredged", new { player = p.Name, card = card.Id.Name, cards = string.Join(Strings.Get("list.comma"), milled) }));
        }
        else
        {
            var n = Rules.DrawNow(x.G, p, 1);
            x.G.Notes.Add(Strings.Get("log.drew", new { player = p.Name, cards = Strings.Plural("log.cards", n) }));
        }
        Rules.Resume(Waiting, new DrawsEffect([Left[0] with { N = Left[0].N - 1 }, .. Left[1..]]));
    }
}

/// <summary>Goes on with the effects held in another context: the ability that these are a part of. Made in play.</summary>
public record ResumeEffect([property: JsonIgnore] EffectContext Waiting) : Effect
{
    public override void Apply(EffectContext x) => Rules.Resume(Waiting);
}

/// <summary>Effects done in a context of their own (<see cref="EffectContext.RunIn"/>), in a list with others. Made in play.</summary>
public record InContextEffect([property: JsonIgnore] EffectContext Own, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x) => x.RunIn(Own, Then);
}

/// <summary>The draw step's triggers, waiting for the turn's draw. Made in play.</summary>
public record DrawStepEffect(int Turn) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.Turn == Turn) Rules.DrawStep(x.G, x.Seat);
    }
}

public static partial class Rules
{
    /// <summary>The cards <paramref name="p"/> could dredge instead of drawing: in the graveyard (a spell being cast isn't
    /// really there), with enough cards in the library to mill.</summary>
    public static IEnumerable<GameCard> Dredgers(GameState g, GamePlayer p) => p.Lost ? [] : p.Graveyard.Where(c =>
        c.Info.Dredge > 0 && c.Info.Dredge <= p.Library.Count && !g.Pending.Any(t => IsOnStack(t) && t.SourceCardId == c.CardId));

    /// <summary>Draw cards, for each player in turn; stops at the first question (<see cref="EffectContext.Held"/>).</summary>
    public static void Draw(EffectContext x, params Draws[] draws)
    {
        for (var i = 0; i < draws.Length; i++)
        {
            if (draws[i].N <= 0) continue;
            var p = x.G.Player(draws[i].Seat);
            var dredgers = Dredgers(x.G, p).ToArray();
            if (dredgers.Length == 0)
            {
                DrawNow(x.G, p, draws[i].N);
                continue;
            }
            var ask = new DredgeEffect(x, draws[i..]);
            var cards = string.Join(Strings.Get("list.comma"), dredgers.Select(c => Strings.Get("rules.dredgeCard", new { card = c.Id.Name, n = c.Info.Dredge })));
            x.Held = [];
            Custom(x.G, p.Seat, dredgers[0], new Ability(AbilityKind.Triggered, Strings.Get("rules.dredge", new { cards }), [ask], true,
                [new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.dredgeWhat"), CardFilter.Any, Zone.Graveyard, Whose.You, 0, 1)
                    { OnlyIds = dredgers.Select(c => c.CardId).ToArray() }]) { OnSkip = [ask] });
            return;
        }
    }

    /// <summary>The cards go to the hand, whatever could be dredged; how many there were.</summary>
    public static int DrawNow(GameState g, GamePlayer p, int n)
    {
        var drawn = p.Library.Take(n).ToList();
        p.Hand.AddRange(drawn);
        p.Library.RemoveRange(0, drawn.Count);
        Drew(g, p.Seat, drawn);
        return drawn.Count;
    }

    /// <summary>What a question held up in <paramref name="x"/>, after <paramref name="first"/>.</summary>
    public static void Resume(EffectContext x, params Effect[] first)
    {
        Effect[] rest = [.. first, .. x.Held ?? []];
        x.Held = null;
        x.Run(rest);
        CheckDeaths(x.G, x.Touched);
    }

    /// <summary>The questions <paramref name="seat"/> won't answer anymore (their turn is over, they are out of the
    /// game): the cards are drawn (the first pile is taken), so that what waits for them (another player's Windfall) isn't lost.</summary>
    public static void DeclineQuestions(GameState g, int seat, Func<PendingTrigger, bool> which)
    {
        while (g.Pending.FirstOrDefault(t => t.Seat == seat && t.Custom?.Effects is [IHeldQuestion] && which(t)) is { } t)
            Resolve(g, seat, t.Id, null, skip: true, 0);
    }
}
