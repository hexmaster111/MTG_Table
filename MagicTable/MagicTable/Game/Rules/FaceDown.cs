using System.Text.RegularExpressions;

namespace MagicTable.Game;

// Face-down permanents. A card on the battlefield with GameCard.FaceDown is a 2/2 creature with no name, colors, mana cost
// or abilities (GameCard.Info gives CardInfo.FaceDown; GameCard.Real what is on the other side); what other cards give it
// (counters, "enchanted creature has flying") works as usual. Manifesting puts one there (GameCard.Manifested): it can be
// turned face up at any time for its mana cost if it's a creature card. A card with morph can be cast face down for {3} (a
// CastAction with FaceDown set) and turned face up for its morph cost. Other ways of getting there (disguise, cloak) only
// need their own cost in FaceDownCards.CostsOf. Illusionary Mask casts any creature card face down (CastMaskedEffect), and
// what it becomes is turned face up when it would deal damage, be dealt damage or become tapped (GameCard.Masked, Rules.Unmask).

/// <summary>"Morph {1}{U}"; <paramref name="Mega"/>: megamorph, which also puts a +1/+1 counter on it as it is turned face up.</summary>
public sealed record MorphInfo(string Cost, bool Mega = false);

/// <summary>A way to turn a face-down permanent face up: what it costs, and whether that is its megamorph cost.</summary>
public sealed record FaceUpCost(string Mana, bool Mega = false);

public static class FaceDownCards
{
    /// <summary>What casting a card face down costs.</summary>
    public const string CastCost = "{3}";

    /// <summary>What turning <paramref name="c"/> face up can be paid with: its morph cost, however it got face down, and
    /// the mana cost of a manifested creature card. Empty when it can't be done by paying.</summary>
    public static FaceUpCost[] CostsOf(GameCard c)
    {
        if (!c.FaceDown) return [];
        List<FaceUpCost> costs = [];
        if (c.Real.Morph is { } morph) costs.Add(new(morph.Cost, morph.Mega));
        if (c.Manifested && c.Real.FrontType.Contains("Creature") && c.Real.ManaCost is { Length: > 0 } cost) costs.Add(new(cost));
        return costs.Distinct().ToArray();
    }

    /// <summary>The first of <see cref="CostsOf"/>, or null.</summary>
    public static string? CostOf(GameCard c) => CostsOf(c).FirstOrDefault()?.Mana;

    /// <summary>Run <paramref name="body"/> with <paramref name="card"/> face down, as it is while it's cast that way: what
    /// looks at the spell (its timing, cost reductions, mana with conditions) sees a colorless 2/2 creature.</summary>
    public static T AsFaceDown<T>(GameState g, GameCard card, Func<T> body)
    {
        card.FaceDown = true;
        try { return body(); }
        finally { if (g.TryFind(card.CardId) is not { Zone: Zone.Battlefield }) card.FaceDown = false; }
    }

    /// <summary>Throws why <paramref name="card"/> can't be cast face down from <paramref name="zone"/> (its mana and timing aside).</summary>
    public static void CheckCast(GameState g, int seat, Zone zone, GameCard card)
    {
        if (card.Real.Morph == null) throw new GameRuleException(Strings.Get("error.morph.none", new { card = card.Id.Name }));
        // Cast from there for a cost that is an alternative one already.
        if (card.Foretold || zone == Zone.Library && Rules.TopCastSource(g.Player(seat), card) == null || zone == Zone.Graveyard && (card.EscapeExile > 0 || Rules.GraveyardCastSource(g, seat, card, false) == null))
            throw new GameRuleException(Strings.Get("error.morph.notFromHere", new { card = card.Id.Name }));
    }

    /// <summary>The mana <paramref name="seat"/> would pay to turn <paramref name="card"/> face up, or throws why it can't.
    /// It's a special action: at any time, also with split second on the stack. An X in the cost is 0.</summary>
    public static ManaPayment.Payment Check(GameState g, int seat, GameCard card, int[]? sources = null, int option = 0)
    {
        if (g.TryFind(card.CardId) is not { Zone: Zone.Battlefield } f || f.Player.Seat != seat || CostsOf(card).ElementAtOrDefault(option)?.Mana is not { } cost)
            throw new GameRuleException(Strings.Get("error.cantTurnFaceUp"));
        var p = f.Player;
        return ManaPayment.Pay(Rules.AnyColor(g, p, ManaPayment.Parse(cost, 0)), ManaPayment.Only(ManaPayment.Sources(g, p, card), sources), p.Life)
            ?? throw new GameRuleException(Strings.Get(sources != null ? "error.rules.pickedMana" : "error.rules.mana", new { cost }));
    }

    /// <summary>A creature card with a mana cost, that Illusionary Mask could cast (for enough X).</summary>
    public static bool CanMask(GameCard c) => c.Real.FrontType.Contains("Creature") && c.Real.ManaCost is { Length: > 0 };

    /// <summary>{X} paid so that some of the mana, or all of it, could pay <paramref name="creature"/>'s mana cost (an X in it
    /// is 0, and no life for Phyrexian symbols); null if that can't be done.</summary>
    public static ManaPayment.Payment? MaskPayment(GameState g, GamePlayer p, GameCard mask, GameCard creature, int x, int[]? sources = null)
    {
        var cost = ManaPayment.Parse(creature.Real.ManaCost, 0);
        var from = ManaPayment.Only(ManaPayment.Sources(g, p, mask), sources);
        // {2/W}: with a {W}, or with two of any.
        List<(int Generic, ManaPayment.Pip[] Pips)> ways = [(cost.Generic, [])];
        foreach (var pip in cost.Pips)
            ways = ways.SelectMany(w => pip.OrGeneric > 0
                ? new[] { (w.Generic, (ManaPayment.Pip[])[.. w.Pips, new(pip.Colors)]), (w.Generic + pip.OrGeneric, w.Pips) }
                : [(w.Generic, [.. w.Pips, new(pip.Colors)])]).ToList();
        return ways.Where(w => w.Generic + w.Pips.Length <= x)
            .Select(w => ManaPayment.Pay(new ManaPayment.Cost(x - w.Pips.Length, w.Pips, 0), from, 0)).FirstOrDefault(pay => pay != null);
    }

    /// <summary>An effect turns it face up. An instant or sorcery card stays face down: it is only shown (rule 701.40g).</summary>
    public static bool TurnUp(GameState g, GameCard c)
    {
        if (!c.FaceDown) return false;
        if (c.Real.IsSpell)
        {
            g.Notes.Add(Strings.Get("log.rules.staysFaceDown", new { card = c.Id.Name }));
            return false;
        }
        c.FaceDown = c.Manifested = false;
        g.Notes.Add(Strings.Get("log.rules.turnedFaceUp", new { card = c.Id.Name }));
        return true;
    }

    /// <summary><paramref name="seat"/> manifests these cards, wherever they are. They are "it" / "those creatures" for the
    /// rest of the ability (<see cref="EffectContext.Created"/>).</summary>
    public static void Manifest(EffectContext x, int seat, IReadOnlyList<GameCard> cards)
    {
        if (cards.Count == 0) return;
        foreach (var c in cards)
        {
            new MoveAction(c.CardId, Zone.Battlefield, seat, FaceDown: true) { Seat = seat, ByEffect = true }.Apply(x.G);
            if (x.G.TryFind(c.CardId) is not { Zone: Zone.Battlefield }) continue;
            c.Manifested = true;
            x.Created.Add(c);
        }
        x.G.Notes.Add(Strings.Get("log.rules.manifested", new { player = x.G.Name(seat), cards = Strings.Plural("log.cards", cards.Count) }));
    }
}

/// <summary>Turn a face-down card face up, paying its morph cost or (a manifested creature card) its mana cost.</summary>
/// <param name="Option">Which of <see cref="FaceDownCards.CostsOf"/> is paid.</param>
public record TurnFaceUpAction(int CardId, int[]? Sources = null, int Option = 0) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        var payment = FaceDownCards.Check(g, Seat, card, Sources, Option);
        var cost = FaceDownCards.CostsOf(card)[Option];
        ManaPayment.TapFor(g, Seat, payment);
        card.FaceDown = card.Manifested = false;
        if (cost.Mega)
        {
            var p = g.Player(Seat);
            var made = Rules.CountersMade(g, p, 1, "+1/+1", Seat);
            new CounterAction(card.CardId, "+1/+1", made) { Seat = Seat }.Apply(g);
            Rules.CountersPut(g, card, p, made);
        }
        // Damage it survived as a 2/2 may be too much now.
        if (card.Boosts.Count > 0) Rules.CheckDeaths(g, [card.CardId]);
        return Strings.Get("log.turnedFaceUpFor", new { player = g.Name(Seat), card = card.Id.Name, cost = cost.Mana });
    }
}

/// <summary>"Manifest the top card of your library", "Its controller manifests the top card of their library", "You
/// manifest the top card of that player's library" (<see cref="Library"/>).</summary>
/// <param name="N">How many cards; −1 = X.</param>
public record ManifestEffect(int N, Who Who = Who.You, int Slot = -1) : Effect
{
    /// <summary>Whose library, when it isn't the manifesting player's own.</summary>
    public Who? Library { get; init; }

    public override void Apply(EffectContext x)
    {
        foreach (var p in PlayersOf(x, Who, Slot).ToList())
            foreach (var from in Library is { } lib ? x.Players(lib, Slot).ToList() : [p])
                FaceDownCards.Manifest(x, p.Seat, from.Library.Take(N < 0 ? x.X : N).ToList());
    }

    /// <summary>The players meant; "its controller" of a card that is gone by now is who controlled it last (or cast it,
    /// for a spell just countered).</summary>
    public static IEnumerable<GamePlayer> PlayersOf(EffectContext x, Who who, int slot, bool spell = false)
    {
        if (who != Who.ControllerOf) return x.Players(who, slot);
        return x.Slot(slot).Where(id => id > 0)
            .Select(id => x.G.TryFind(id) is { } f ? (f.Card, On: f.Zone == Zone.Battlefield ? f.Player : null)
                : (Card: x.G.GoneTokens.GetValueOrDefault(id), On: null))
            .Where(f => f.Card != null)
            .Select(f => f.On ?? x.G.Player(spell ? f.Card!.CastTurn == x.G.Turn ? f.Card.CastSeat : f.Card.Owner : f.Card!.LastController ?? f.Card.Owner));
    }
}

/// <summary>Manifest dread: "Look at the top two cards of your library. Manifest one of them (choice <see cref="Slot"/>)
/// and put the other into your graveyard."</summary>
public record ManifestDreadEffect(int Slot) : Effect
{
    public static ChoiceSpec Choice => new(ChoiceKind.Top, "a card to manifest (the other goes into your graveyard)", CardFilter.Any,
        Zone.Library, Whose.You, 1, 1, Look: 2);

    public override void Apply(EffectContext x)
    {
        var top = x.Me.Library.Take(2).ToList();
        var id = x.Slot(Slot).FirstOrDefault();
        var pick = top.FirstOrDefault(c => c.CardId == id) ?? top.FirstOrDefault();
        if (pick != null) FaceDownCards.Manifest(x, x.Seat, [pick]);
        var other = top.FirstOrDefault(c => c != pick);
        if (other != null)
        {
            x.Move(other, Zone.Graveyard);
            x.G.Notes.Add(Strings.Get("log.rules.dreadOther", new { card = other.Id.Name }));
        }
        Rules.ManifestedDread(x.G, x.Seat, other);
    }
}

/// <summary>Manifest dread done by someone else ("Its controller manifests dread") or more than once ("twice", "X times"):
/// each time waits on that player's phone to pick the card, then does <see cref="Then"/>.</summary>
/// <param name="Times">−1 = X.</param>
public record ManifestDreadByEffect(int Times, Who Who = Who.You, int Slot = -1) : Effect
{
    /// <summary>"Its controller" is a countered spell's.</summary>
    public bool Spell { get; init; }
    public Effect[] Then { get; init; } = [];

    public override void Apply(EffectContext x)
    {
        foreach (var p in ManifestEffect.PlayersOf(x, Who, Slot, Spell).ToList())
            for (var i = 0; i < (Times < 0 ? x.X : Times); i++)
                // An ability of its own each time: they aren't resolved together, each has its own two cards.
                Rules.Custom(x.G, p.Seat, x.Source, new Ability(AbilityKind.Triggered, Strings.Get("rules.manifestDread"),
                    [new ManifestDreadEffect(0), .. Then], true, [ManifestDreadEffect.Choice]), x: x.X);
    }
}

/// <summary>"Manifest a card from your hand" (choice <see cref="Slot"/>); with <see cref="RestSlot"/>, one of the top two
/// cards of the library, and the other goes on the top (1) or bottom (2) (Write into Being).</summary>
public record ManifestChosenEffect(int Slot, int? RestSlot = null) : Effect
{
    public override void Apply(EffectContext x)
    {
        var from = RestSlot == null ? x.Me.Hand : x.Me.Library.Take(2).ToList();
        var pick = from.FirstOrDefault(c => x.Slot(Slot).Contains(c.CardId)) ?? (RestSlot == null ? null : from.FirstOrDefault());
        if (pick == null) return;
        var other = RestSlot == null ? null : from.FirstOrDefault(c => c != pick);
        FaceDownCards.Manifest(x, x.Seat, [pick]);
        if (other == null || x.Slot(RestSlot!.Value) is not [2, ..]) return;
        x.Me.Library.Remove(other);
        x.Me.Library.Add(other);
    }
}

/// <summary>Illusionary Mask: the creature card picked from the hand (choice <see cref="Slot"/>; none: it isn't used) is cast
/// face down without paying its mana cost, and becomes a <see cref="GameCard.Masked"/> creature.</summary>
public record CastMaskedEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot).FirstOrDefault() is not (> 0 and var id) || x.G.TryFind(id) is not { Zone: Zone.Hand } f || f.Player.Seat != x.Seat) return;
        var c = f.Card;
        if (FaceDownCards.AsFaceDown(x.G, c, () => Rules.WardOfBones(x.G, x.Me, c)) != null)
        {
            x.G.Notes.Add(Strings.Get("log.rules.maskedCant", new { player = x.Me.Name }));
            return;
        }
        x.G.Notes.Add(new CastAction(id, FaceDown: true) { Seat = x.Seat, Masked = true }.Apply(x.G));
        if (x.G.TryFind(id) is { Zone: Zone.Battlefield } && c.FaceDown) c.Masked = true;
    }
}

/// <summary>Cards exiled in a face-down pile, shuffled and manifested: all creature cards in the graveyard of the player
/// in <see cref="GraveyardSlot"/> (Ghastly Conscription), or this creature and the top card of your library (Jeskai
/// Infiltrator).</summary>
public record ManifestPileEffect(int? GraveyardSlot = null) : Effect
{
    private static readonly CardFilter Creatures = CardFilter.Parse("creature");

    public override void Apply(EffectContext x)
    {
        var cards = GraveyardSlot is { } slot
            ? x.Players(Who.Target, slot).SelectMany(p => p.Graveyard).Where(Creatures.Matches).ToList()
            : x.Cards(new CardRef(Self: true)).Concat(x.Me.Library.Take(1)).ToList();
        foreach (var c in cards) new MoveAction(c.CardId, Zone.Exile, KeepCommander: true) { Seat = x.Seat, ByEffect = true }.Apply(x.G);
        var rng = new Random(x.Seed);
        FaceDownCards.Manifest(x, x.Seat, cards.Where(c => x.G.TryFind(c.CardId) is { Zone: Zone.Exile }).OrderBy(_ => rng.Next()).ToList());
    }
}

/// <summary>"Turn target face-down creature you control face up"; <see cref="Reveal"/>: "Reveal target face-down permanent.
/// If it's a creature card, you may turn it face up."</summary>
public record TurnFaceUpEffect(CardRef Who, bool Reveal = false) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).Where(c => c.FaceDown && x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield }).ToList())
        {
            if (Reveal && !c.Real.FrontType.Contains("Creature")) x.G.Notes.Add(Strings.Get("log.rules.staysFaceDown", new { card = c.Id.Name }));
            else if (FaceDownCards.TurnUp(x.G, c)) x.Touched.Add(c.CardId);
        }
    }
}

/// <summary>"... then attach this Equipment to that creature": the one this ability manifested. An Aura with nothing to be
/// attached to goes to the graveyard.</summary>
public record AttachToMadeEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f) return;
        if (x.Cards(new CardRef { Created = true }).LastOrDefault() is { } host) new AttachAction(f.Card.CardId, host.CardId) { Seat = x.Seat }.Apply(x.G);
        else if (f.Card.Type.Contains("Aura")) x.Move(f.Card, Zone.Graveyard);
    }
}

/// <summary>Paranormal Analyst: "put a card you put into your graveyard this way into your hand": the event's card.</summary>
public record EventCardToHandEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.EventCardId is not { } id || x.G.TryFind(id) is not { Zone: Zone.Graveyard } f) return;
        x.Move(f.Card, Zone.Hand);
        x.G.Notes.Add(Strings.Get("log.rules.returnedToHand", new { card = f.Card.Id.Name }));
    }
}

public static partial class Rules
{
    /// <summary><paramref name="c"/> would assign or deal damage, be dealt damage or become tapped: if it was cast with
    /// Illusionary Mask and is still face down, it's turned face up first. True if it was.</summary>
    public static bool Unmask(GameState g, GameCard c)
    {
        if (g.TryFind(c.CardId) is not { Zone: Zone.Battlefield } || !c.Unmask()) return false;
        TurnedUpUnmasked(g, c);
        return true;
    }

    /// <summary>Its "when this creature is turned face up" triggers now: it may be gone by the end of the action.</summary>
    private static void TurnedUpUnmasked(GameState g, GameCard c)
    {
        g.Unmasked.Add(c.CardId);
        g.Notes.Add(Strings.Get("log.rules.turnedFaceUp", new { card = c.Id.Name }));
        RefreshGrants(g);
        if (g.TryFind(c.CardId) is { Zone: Zone.Battlefield } f) Fire(g, TriggerEvent.TurnedFaceUp, c, f.Player);
    }

    /// <summary>"Whenever you manifest dread": <paramref name="other"/> is the card that went into the graveyard.</summary>
    public static void ManifestedDread(GameState g, int seat, GameCard? other)
    {
        foreach (var c in g.Player(seat).Battlefield.ToList())
        {
            var abilities = Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.ManifestsDread } && ModeOk(c, abilities[i])) Queue(g, seat, c, i, other?.CardId, eventSeat: seat);
        }
    }
}

public static partial class Parser
{
    /// <summary>"Morph {1}{U}", "Megamorph {4}{G}". Not the costs with {X} (what it was is used later) or without mana
    /// ("Morph—Discard a card."): the game can't take those.</summary>
    private static MorphInfo? MorphOf(string line) =>
        Regex.Match(line, @"^(?<kind>Morph|Megamorph) (?<cost>(?:\{[^}X]+\})+)$") is { Success: true } m
            ? new(m.Groups["cost"].Value, m.Groups["kind"].Value == "Megamorph") : null;

    private const string MadeOnes = @"^(?:it|that creature|them|those creatures|each of (?:them|those creatures))$";

    private static TriggerSpec? FaceDownTrigger(string when, string self)
    {
        if (when == "Whenever you manifest dread") return new(TriggerEvent.ManifestsDread, true, Whose: Whose.You);
        // Disturbing Mirth.
        if (Regex.IsMatch(when, $"^When you sacrifice {self}$")) return new(TriggerEvent.Sacrificed, true);
        if (Regex.Match(when, @"^Whenever you turn an? (?<f>permanent|creature) face up$") is { Success: true } m)
            return new(TriggerEvent.TurnedFaceUp, true, true, CardFilter.Parse(m.Groups["f"].Value), Whose.You);
        if (Regex.IsMatch(when, $"^Whenever {self} deals combat damage to one or more blocking creatures$"))
            return new(TriggerEvent.DealsDamage, true) { ToCreature = true, CombatOnly = true, ToBlocker = true, OneOrMore = true };
        return null;
    }

    /// <summary>Several sentences or clauses read together; null if it isn't one of these.</summary>
    private static Effect[]? FaceDownChunk(string t, State st)
    {
        Match m;
        // Ghastly Conscription.
        if (Regex.IsMatch(t, @"^exile all creature cards from target player's graveyard in a face-down pile, shuffle that pile, then manifest those cards$", I))
            return [new ManifestPileEffect(WhoOf("target player", st)!.Value.Slot)];
        // Jeskai Infiltrator.
        if (Regex.IsMatch(t, @"^exile it and the top card of your library in a face-down pile, shuffle that pile, then manifest those cards$", I) && st.LastCard < 0)
            return [new ManifestPileEffect()];
        // Illusionary Mask ("you may" is read already).
        if (Regex.IsMatch(t, @"^choose a creature card in your hand whose mana cost could be paid by some amount of, or all of, the mana you spent on \{X\}\. "
                + @"if you do, you may cast that card face down as a 2/2 creature spell without paying its mana cost\. "
                + @"if the creature that spell becomes as it resolves has not been turned face up and would assign or deal damage, be dealt damage, or become tapped, "
                + @"instead it's turned face up and assigns or deals damage, is dealt damage, or becomes tapped$", I))
            return [new CastMaskedEffect(st.Add(new ChoiceSpec(ChoiceKind.Card, "a creature card in your hand that the mana for X could pay for (cast face down)",
                CardFilter.Parse("creature"), Zone.Hand, Whose.You, 0, 1) { PaidWithX = true }))];
        // Write into Being.
        if (Regex.IsMatch(t, @"^look at the top two cards of your library\. manifest one of those cards, then put the other on the top or bottom of your library$", I))
        {
            var pick = st.Add(new ChoiceSpec(ChoiceKind.Top, "a card to manifest", CardFilter.Any, Zone.Library, Whose.You, 1, 1, Look: 2));
            var rest = st.Add(new ChoiceSpec(ChoiceKind.Mode, "where the other card goes", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)
                { Labels = ["top of your library", "bottom of your library"] });
            return [new ManifestChosenEffect(pick, rest)];
        }
        // Hauntwoods Shrieker.
        if ((m = Regex.Match(t, @"^reveal (?<t>target face-down (?:permanent|creature)(?: you control)?)\. if it's a creature card, you may turn it face up$", I)).Success
            && Target(m.Groups["t"].Value, st) is { } slot)
            return [new TurnFaceUpEffect(new CardRef(slot), Reveal: true)];
        // Experimental Lab: "... then put two +1/+1 counters and a trample counter on that creature".
        if ((m = Regex.Match(t, @"^(?<a>manifest [^.]+?), then put (?<c1>\S+ \S+ counters?) and (?<c2>\S+ \S+ counters?) on (?<who>it|that creature)$", I)).Success)
            return Sentence($"{m.Groups["a"].Value}, then put {m.Groups["c1"].Value} on {m.Groups["who"].Value}, then put {m.Groups["c2"].Value} on {m.Groups["who"].Value}", st)?.ToArray();
        return null;
    }

    private static Effect? FaceDownClause(string s, State st)
    {
        Match m;
        static int? Count(string w) => w == "X" ? -1 : Number(w);
        // Manifest dread, by you or someone else, once or more.
        if ((m = Regex.Match(s, @"^(?:(?<who>you|its controller|that player|each player|each opponent|target player|target opponent) )?manifests? dread(?: (?:(?<n>twice)|(?<n>\w+) times))?(?:, then (?<then>put .+ on each of those creatures))?$", I)).Success)
        {
            var who = m.Groups["who"] is { Success: true } wg ? WhoOf(wg.Value, st) : (Who.You, -1);
            var n = m.Groups["n"].Value switch { "" => 1, "twice" => 2, var w => Count(w) };
            if (who is not { } by || n is not { } times) return null;
            if (by.Item1 == Who.You && times == 1 && !m.Groups["then"].Success)
            {
                var slot = st.Add(ManifestDreadEffect.Choice);
                st.LastMade = true;
                return new ManifestDreadEffect(slot);
            }
            Effect[] then = [];
            if (m.Groups["then"].Success)
            {
                st.LastMade = true;
                if (Clause(m.Groups["then"].Value, st) is not { } te) return null;
                then = [te];
            }
            // They are made later, each on its own: nothing after this can be about them.
            st.LastMade = false;
            return new ManifestDreadByEffect(times, by.Item1, by.Item2)
                { Then = then, Spell = by.Item1 == Who.ControllerOf && st.Choices[by.Item2].Kind == ChoiceKind.Spell };
        }
        // The top card(s) of a library.
        if ((m = Regex.Match(s, @"^(?:(?<who>you|its controller|that player|each player|each opponent|target player|target opponent) )?manifests? the top (?:(?<n>\w+) cards|card) of (?<lib>your|their|that player's) library$", I)).Success
            && (m.Groups["n"].Success ? Count(m.Groups["n"].Value) : 1) is { } top
            && (m.Groups["who"] is { Success: true } mw ? WhoOf(mw.Value, st) : (Who.You, -1)) is { } mb)
        {
            var e = new ManifestEffect(top, mb.Item1, mb.Item2);
            if (m.Groups["lib"].Value.Equals("that player's", I2))
            {
                if (mb.Item1 != Who.You || WhoOf("that player", st) is not { } lib) return null;
                e = e with { Library = lib.Who, Slot = lib.Slot };
            }
            st.LastMade = true;
            return e;
        }
        if (Regex.IsMatch(s, @"^manifest a card from your hand$", I))
        {
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Card, "a card from your hand to manifest", CardFilter.Any, Zone.Hand, Whose.You, 1, 1));
            st.LastMade = true;
            return new ManifestChosenEffect(slot);
        }
        // Cloudform; Cursed Windbreaker.
        if (Regex.IsMatch(s, $"^(?:it|{st.Self}) becomes an Aura with enchant creature$", I) && st.LastCard < 0) return new AddTypeEffect(new CardRef(Self: true), "Aura");
        if (st.LastMade && Regex.IsMatch(s, $"^attach (?:{st.Self}) to (?:it|that creature)$", I)) return new AttachToMadeEffect();
        // Turning face up by an effect.
        if ((m = Regex.Match(s, @"^turn (?<t>.+?) face up$", I)).Success)
        {
            var what = m.Groups["t"].Value;
            if (Regex.Match(what, @"^an? (?:face-down )?(?<f>permanent|creature) you control$", I) is { Success: true } one)
                return new TurnFaceUpEffect(new CardRef(st.LastCard = st.Add(new ChoiceSpec(ChoiceKind.Card, $"face-down {one.Groups["f"].Value} you control",
                    CardFilter.Parse("face-down " + one.Groups["f"].Value), Zone.Battlefield, Whose.You, 1, 1))));
            return CardRefOf(what, st) is { } r ? new TurnFaceUpEffect(r) : null;
        }
        if (Regex.IsMatch(s, @"^put a card you put into your graveyard this way into your hand$", I)) return new EventCardToHandEffect();
        return null;
    }

    private const StringComparison I2 = StringComparison.OrdinalIgnoreCase;
}
