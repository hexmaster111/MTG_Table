using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MagicTable.Game;

// Piles: "Reveal the top five cards of your library. An opponent separates those cards into two piles. Put one pile into
// your hand and the other into your graveyard." (Fact or Fiction), and with the roles swapped, "... separate them into two
// piles. An opponent chooses one of those piles." (Steam Augury), or with a face-down and a face-up pile (Fortune's Favor).
// Two questions, one after the other: a waiting entry for the player who separates (they pick the first pile, the rest is
// the other one), then one for the player who chooses. The cards stay in the library meanwhile, and the rest of the
// ability waits (EffectContext.Held, see Dredge.cs).

/// <summary>A question the rest of an ability waits for: when nobody will answer it anymore, it is skipped (its
/// <see cref="Ability.OnSkip"/>) instead of dropped, so the rest isn't lost (<see cref="Rules.DeclineQuestions"/>).</summary>
public interface IHeldQuestion;

/// <summary>The top cards of the library in two piles: one goes into the hand, the other to <paramref name="RestTo"/>.</summary>
/// <param name="N">How many cards; -1: X.</param>
/// <param name="PlayerSlot">The choice with the opponent who separates the cards or chooses the pile.</param>
/// <param name="OpponentSeparates">The opponent separates and you choose; else the other way around.</param>
public record PilesEffect(int N, int PlayerSlot, bool OpponentSeparates, Zone RestTo) : Effect
{
    /// <summary>"the top X plus one cards".</summary>
    public int Plus { get; init; }
    /// <summary>Only the one who separates looks at the cards, and one of the piles is face down.</summary>
    public bool FaceDown { get; init; }

    public override void Apply(EffectContext x)
    {
        var cards = x.Me.Library.Take((N < 0 ? x.X : N) + Plus).ToArray();
        if (cards.Length == 0) return;
        var opponent = x.Slot(PlayerSlot) is [var id, ..] ? -id : x.Seat;
        if (!FaceDown)
        {
            x.G.Played = new PlayedCards(x.Seat, cards.Select(c => c.Clone()).ToArray(), ++x.G.RevealCount, "revealed");
            x.G.Notes.Add(Strings.Get("log.rules.revealedTop", new { card = Piles.Names(cards) }));
        }
        var ids = cards.Select(c => c.CardId).ToArray();
        var ask = new SeparateEffect(x, this, OpponentSeparates ? x.Seat : opponent, ids);
        x.Held = [];
        Rules.Custom(x.G, OpponentSeparates ? opponent : x.Seat, x.Source,
            new Ability(AbilityKind.Triggered, Strings.Get(FaceDown ? "rules.separateFaceDown" : "rules.separate", new { player = x.Me.Name, n = ids.Length }), [ask], true,
                [new ChoiceSpec(ChoiceKind.Card, Strings.Get(FaceDown ? "rules.faceUpPile" : "rules.firstPile"), CardFilter.Any, Zone.Library, Whose.Any, 0, ids.Length)
                    { OnlySeat = x.Seat, OnlyIds = ids }]) { OnSkip = [ask] });
    }
}

/// <summary>The cards are separated: the ones picked are the first (the face-up) pile. Then <paramref name="Chooser"/>
/// chooses one. Made in play.</summary>
public record SeparateEffect([property: JsonIgnore] EffectContext Waiting, PilesEffect How, int Chooser, int[] Cards) : Effect, IHeldQuestion
{
    public override void Apply(EffectContext x)
    {
        var first = x.Slot(0);
        var second = Cards.Except(first).ToArray();
        string[] labels = [Piles.Label(Piles.Still(Waiting, first), false), Piles.Label(Piles.Still(Waiting, second), How.FaceDown)];
        x.G.Notes.Add(Strings.Get("log.rules.separated", new { first = labels[0], second = labels[1] }));
        var ask = new TakePileEffect(Waiting, How, first, second);
        Rules.Custom(x.G, Chooser, Waiting.Source, new Ability(AbilityKind.Triggered,
            Strings.Get(How.RestTo == Zone.Graveyard ? "rules.choosePile" : "rules.choosePileBottom", new { player = Waiting.Me.Name }), [ask], true,
            [new ChoiceSpec(ChoiceKind.Mode, Strings.Get("rules.pileToHand", new { player = Waiting.Me.Name }), CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)
                { Labels = labels }]) { OnSkip = [ask] });
    }
}

/// <summary>The pile is chosen (skipped: the first one): it goes into the hand, the other one where it belongs, and the
/// ability goes on. Made in play.</summary>
public record TakePileEffect([property: JsonIgnore] EffectContext Waiting, PilesEffect How, int[] First, int[] Second) : Effect, IHeldQuestion
{
    public override void Apply(EffectContext x)
    {
        var second = x.Slot(0) is [2, ..];
        var hand = Piles.Still(Waiting, second ? Second : First);
        var rest = Piles.Still(Waiting, second ? First : Second);
        x.G.Notes.Add(Strings.Get(How.RestTo == Zone.Graveyard ? "log.rules.tookPile" : "log.rules.tookPileBottom", new
        {
            player = Waiting.Me.Name,
            hand = Piles.Label(hand, How.FaceDown && second),
            // Cards in a graveyard are seen by everyone.
            rest = Piles.Label(rest, How.FaceDown && !second && How.RestTo != Zone.Graveyard),
        }));
        foreach (var c in hand) Waiting.Move(c, Zone.Hand);
        foreach (var c in rest)
        {
            if (How.RestTo == Zone.Graveyard) Waiting.Milled.Add(c);
            new MoveAction(c.CardId, How.RestTo, Bottom: How.RestTo == Zone.Library) { Seat = Waiting.Seat, ByEffect = true }.Apply(x.G);
        }
        Rules.Resume(Waiting);
    }
}

public static class Piles
{
    public static string Names(IEnumerable<GameCard> cards) => string.Join(Strings.Get("list.comma"), cards.Select(c => c.Id.Name));

    /// <summary>A pile as everyone may see it.</summary>
    public static string Label(GameCard[] pile, bool faceDown) =>
        pile.Length == 0 ? Strings.Get("rules.emptyPile")
        : faceDown ? Strings.Get("rules.faceDownPile", new { cards = Strings.Plural("log.cards", pile.Length) })
        : Names(pile);

    /// <summary>The ones still in the library (something may have moved them while the question waited).</summary>
    public static GameCard[] Still(EffectContext x, int[] ids) =>
        ids.Select(id => x.Me.Library.FirstOrDefault(c => c.CardId == id)).OfType<GameCard>().ToArray();
}

public static partial class Parser
{
    private const string PileCards = @"the top (?<n>\w+?)(?<plus> plus one)? cards of your library";
    private const string PileRest = @"into your hand and the other (?<rest>into your graveyard|on the bottom of your library in any order)$";

    private static Effect[]? PilesChunk(string t, State st)
    {
        Match m;
        // Fact or Fiction, Sphinx of Uthuun, Jace, Architect of Thought.
        var opponent = (m = Regex.Match(t, $@"^reveal {PileCards}\. An opponent separates those cards into two piles\. Put one pile {PileRest}", I)).Success;
        var hidden = false;
        // Fortune's Favor, Sauron's Ransom.
        if (!opponent)
            opponent = hidden = (m = Regex.Match(t, $@"^(?:(?<target>target) opponent looks|Choose an opponent\. They look) at {PileCards} and separates? them into a face-down pile and a face-up pile\. Put one pile {PileRest}", I)).Success;
        // Steam Augury; Riddles in the Dark.
        if (!opponent)
        {
            m = Regex.Match(t, $@"^(?:reveal {PileCards} and separate them into two piles|(?<look>look) at {PileCards} and separate them into a face-down pile and a face-up pile)\. An opponent chooses one of (?:those|the) piles\. Put that pile {PileRest}", I);
            hidden = m.Groups["look"].Success;
        }
        if (!m.Success || Number(m.Groups["n"].Value) is not { } n || n == 0) return null;
        var who = st.LastPlayer = st.Add(new ChoiceSpec(ChoiceKind.Player,
            m.Groups["target"].Success ? "target opponent" : opponent ? "an opponent to separate the cards" : "an opponent to choose a pile",
            CardFilter.Any, Zone.Battlefield, Whose.Opponents, 1, 1));
        return [new PilesEffect(n, who, opponent, m.Groups["rest"].Value.EndsWith("graveyard", StringComparison.OrdinalIgnoreCase) ? Zone.Graveyard : Zone.Library)
            { Plus = m.Groups["plus"].Success ? 1 : 0, FaceDown = hidden }];
    }
}
