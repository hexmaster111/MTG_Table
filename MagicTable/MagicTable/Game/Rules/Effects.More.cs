namespace MagicTable.Game;

// More effects, for the cards Parser.More.cs reads.

/// <summary>Static: "Master of Etherium's power and toughness are each equal to the number of artifacts you control"
/// (power / toughness printed as *). <see cref="PlusT"/>: Lhurgoyf's "that number plus 1".</summary>
public record BaseStatEffect(XCount Count, bool Power, bool Toughness) : Effect
{
    public int PlusT { get; init; }
}

/// <summary>Static, on the attacker: "This creature can't be blocked"; "... by creatures with power 2 or less"
/// (<see cref="Power"/>, <see cref="Less"/>); Den Protector: "Creatures with power less than this creature's power
/// can't block it" (<see cref="ThanSelf"/>).</summary>
public record EvasionEffect : Effect
{
    public int? Power { get; init; }
    public bool Less { get; init; }
    public bool ThanSelf { get; init; }
}

/// <summary>Static: Doubling Season, Parallel Lives: twice as many tokens (<see cref="AnyPlayer"/>: whoever makes them).</summary>
public record TokenDoubleEffect(bool AnyPlayer) : Effect;

/// <summary>Static: +1/+1 counters put on creatures: twice as many (Doubling Season) or one more (Hardened Scales).</summary>
public record CounterBoostEffect(bool Twice, bool AnyPlayer) : Effect;

/// <summary>Static: "If you would gain life, you gain twice that much life instead" (<see cref="Times"/>) or "... plus 1" (<see cref="Plus"/>).</summary>
public record LifeBoostEffect(int Times, int Plus) : Effect;

/// <summary>Static: "You may play an additional land on each of your turns".</summary>
public record ExtraLandEffect : Effect;

/// <summary>"You may play an additional land this turn".</summary>
public record ExtraLandTurnEffect(int N) : Effect
{
    public override void Apply(EffectContext x) => x.Me.ExtraLands += N;
}

/// <summary>Several effects as one clause ("deals 1 damage to each creature without flying and each player").</summary>
public record AllEffect(Effect[] Effects) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var e in Effects) e.Apply(x);
    }
}

/// <summary>"Shuffle your library" ("Then shuffle").</summary>
public record ShuffleEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        var rng = new Random(x.Seed ^ 0x5eed);
        var lib = x.Me.Library.OrderBy(_ => rng.Next()).ToList();
        x.Me.Library.Clear();
        x.Me.Library.AddRange(lib);
    }
}

/// <summary>Proliferate: one more of each kind of counter on the permanents picked.</summary>
public record ProliferateEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(new CardRef(Slot)).ToList())
        {
            if (x.G.TryFind(c.CardId) is not { } f) continue;
            foreach (var kind in c.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList())
            {
                var n = kind == "+1/+1" ? Rules.CountersMade(x.G, f.Player, 1) : 1;
                new CounterAction(c.CardId, kind, n) { Seat = x.Seat }.Apply(x.G);
                if (kind == "+1/+1") Rules.CountersPut(x.G, c, f.Player);
            }
        }
    }
}

/// <summary>Bolster N: N +1/+1 counters on the creature you control with the least toughness (the first, if tied).</summary>
public record BolsterEffect(int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        var least = x.Me.Battlefield.Where(Rules.IsCreature).OrderBy(c => Rules.Toughness(x.G, x.Me, c, true) ?? 0).FirstOrDefault();
        if (least == null) return;
        var n = Rules.CountersMade(x.G, x.Me, N < 0 ? x.X : N);
        if (n <= 0) return;
        new CounterAction(least.CardId, "+1/+1", n) { Seat = x.Seat }.Apply(x.G);
        Rules.CountersPut(x.G, least, x.Me);
    }
}

/// <summary>A Class's "{cost}: Level N": it becomes level N (if it is level N - 1).</summary>
public record LevelUpEffect(int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f || f.Card.Level != N - 1) return;
        f.Card.Level = N;
        Rules.LeveledUp(x.G, f.Card, f.Player, N);
    }
}

/// <summary>Monstrosity N: if it isn't monstrous, N +1/+1 counters on it and it becomes monstrous.</summary>
public record MonstrosityEffect(int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f || f.Card.Monstrous) return;
        var n = Rules.CountersMade(x.G, f.Player, N < 0 ? x.X : N);
        if (n > 0) new CounterAction(f.Card.CardId, "+1/+1", n) { Seat = x.Seat }.Apply(x.G);
        f.Card.Monstrous = true;
        Rules.CountersPut(x.G, f.Card, f.Player);
        Rules.BecameMonstrous(x.G, f.Card, f.Player);
    }
}

/// <summary>"You get an experience counter" (a counter on the player).</summary>
public record PlayerCounterEffect(string Kind, int N) : Effect
{
    public override void Apply(EffectContext x) => x.Me.Counters[Kind] = x.Me.Counters.GetValueOrDefault(Kind) + N;
}

/// <summary>Man-lands: "This land becomes a 3/3 red and green Elemental creature with trample until end of turn. It's still a land."</summary>
public record AnimateEffect(CardRef Who, int P, int T, string Types, string[] Keywords) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who))
        {
            (c.Animated, c.AnimatedP, c.AnimatedT) = (Types, P, T);
            c.TempKeywords.UnionWith(Keywords);
        }
    }
}

/// <summary>"Create a token that's a copy of target creature": a copy under the ability's controller.</summary>
public record CopyTokenEffect(CardRef What, int N = 1) : Effect
{
    /// <summary>Rite of Replication: "If this spell was kicked, create five of those tokens instead".</summary>
    public int KickedN { get; init; }

    public override void Apply(EffectContext x)
    {
        var n = KickedN > 0 && x.Source.Kicked > 0 ? KickedN : N;
        foreach (var c in x.Cards(What).ToList())
            for (var i = 0; i < Rules.TokensMade(x.G, x.Seat, n); i++)
            {
                var before = x.Me.Battlefield.Count;
                new CopyAction(c.CardId) { Seat = x.Seat, ToSeat = x.Seat }.Apply(x.G);
                x.Created.AddRange(x.Me.Battlefield.Skip(before).Take(1));
            }
    }
}

/// <summary>Twincast: "Copy target instant or sorcery spell. You may choose new targets for the copy." The copy waits
/// like a cast spell, controlled by this ability's controller; its targets are picked as it resolves, so new targets
/// come for free. <see cref="Event"/>: the spell that set off the trigger ("Whenever you cast an instant or sorcery
/// spell, copy that spell").</summary>
public record CopySpellEffect(int Slot, int N = 1) : Effect
{
    public bool Event { get; init; }
    /// <summary>Narset's Reversal: "then return it to its owner's hand": the spell itself doesn't resolve.</summary>
    public bool ThenReturn { get; init; }

    public override void Apply(EffectContext x)
    {
        int[] ids = Event ? x.EventCardId is { } e ? [e] : [] : x.Slot(Slot);
        foreach (var id in ids)
        {
            var spell = x.G.Pending.FirstOrDefault(t => t.SourceCardId == id && t.Custom == null && t.Of.Kind == AbilityKind.Spell);
            if (spell == null) continue;
            for (var i = 0; i < N; i++)
                x.G.Pending.Add(spell with { Id = x.G.NextPendingId++, Seat = x.Seat, Chooser = null });
            x.G.Notes.Add(Strings.Get("log.rules.spellCopied", new { player = x.Me.Name, card = spell.Name }));
            if (!ThenReturn) continue;
            x.G.Pending.Remove(spell);
            if (x.G.TryFind(id) is { Zone: Zone.Graveyard or Zone.Exile } f)
            {
                x.Move(f.Card, Zone.Hand);
                x.G.Notes.Add(Strings.Get("log.rules.spellReturned", new { card = spell.Name }));
            }
        }
    }
}

/// <summary>"Each player discards their hand" (Wheel of Fortune).</summary>
public record DiscardHandEffect(Who Who, int Slot = -1) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot).ToList())
        {
            var n = p.Hand.Count;
            foreach (var c in p.Hand.ToList()) new MoveAction(c.CardId, Zone.Graveyard) { Seat = p.Seat }.Apply(x.G);
            for (var i = 0; i < n; i++) Rules.Discarded(x.G, p.Seat);
        }
    }
}

/// <summary>"Return all nonland permanents to their owners' hands" (Evacuation, Cyclonic Rift overloaded).</summary>
public record BounceAllEffect(CardFilter Filter, Whose Whose) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.G.Players.Where(p => Rules.IsWhose(Whose, p.Seat, x.Seat)).SelectMany(p => p.Battlefield).Where(Filter.Matches).ToList())
            new MoveAction(c.CardId, Zone.Hand) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>"Return this card from your graveyard to your hand" (an ability used from the graveyard).</summary>
public record ReturnSelfToHandEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Graveyard } f) x.Move(f.Card, Zone.Hand);
    }
}

/// <summary>"Double the number of +1/+1 counters on target creature".</summary>
public record DoubleCountersEffect(CardRef Who, string Kind) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).ToList())
            if (c.Counters.GetValueOrDefault(Kind) is var n and > 0 && x.G.TryFind(c.CardId) is { } f)
            {
                new CounterAction(c.CardId, Kind, Kind == "+1/+1" ? Rules.CountersMade(x.G, f.Player, n) : n) { Seat = x.Seat }.Apply(x.G);
                if (Kind == "+1/+1") Rules.CountersPut(x.G, c, f.Player);
            }
    }
}

/// <summary>"Double the power of target creature until end of turn": +X/+0, X its power.</summary>
public record DoublePowerEffect(CardRef Who) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).ToList())
            if (x.G.TryFind(c.CardId) is { } f && Rules.Power(x.G, f.Player, c) is { } p and > 0)
                c.Boosts.Add(new Boost(p, 0, null));
    }
}

/// <summary>Fight: each deals damage equal to its power to the other.</summary>
public record FightEffect(CardRef A, CardRef B) : Effect
{
    /// <summary>Fall of the Hammer: "Target creature you control deals damage equal to its power to another target
    /// creature": A hits B, B doesn't hit back.</summary>
    public bool OneSided { get; init; }

    public override void Apply(EffectContext x)
    {
        if (x.Cards(A).FirstOrDefault() is not { } a || x.Cards(B).FirstOrDefault() is not { } b || a == b) return;
        if (x.G.TryFind(a.CardId) is not { } fa || x.G.TryFind(b.CardId) is not { } fb) return;
        var (pa, pb) = (Math.Max(0, Rules.Power(x.G, fa.Player, a) ?? 0), Math.Max(0, Rules.Power(x.G, fb.Player, b) ?? 0));
        Hurt(b, pa, a);
        if (!OneSided) Hurt(a, pb, b);

        void Hurt(GameCard c, int n, GameCard by)
        {
            if (n <= 0) return;
            x.Touched.Add(c.CardId);
            if (Rules.PreventDamage(x.G, c, by)) return;
            Rules.DamagedBy(x.G, c, by);
            if (c.Type.Contains("Planeswalker")) c.Counters["loyalty"] = Math.Max(0, c.Counters.GetValueOrDefault("loyalty") - n);
            else c.Boosts.Add(new Boost(0, -n, null, Damage: true));
            Rules.Damaged(x.G, by, c, 0, n, false);
            // Deathtouch: any damage is enough.
            if (Rules.HasKeyword(x.G, by, "deathtouch") && Rules.IsCreature(c) && !Rules.HasKeyword(x.G, c, "indestructible")
                && !Rules.Regenerated(x.G, c) && x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield })
                x.Move(c, Zone.Graveyard);
        }
    }
}

/// <summary>"Reveal cards from the top of your library until you reveal a creature card. Put that card onto the
/// battlefield and the rest on the bottom of your library in a random order." <see cref="RestTo"/>: Library (bottom,
/// random order), Graveyard or Hand ("then put all cards revealed this way into your hand").</summary>
public record RevealUntilEffect(CardFilter Filter, Zone To, Zone RestTo) : Effect
{
    public override void Apply(EffectContext x)
    {
        var lib = x.Me.Library;
        var i = lib.FindIndex(c => Filter.Matches(c.Info, false));
        var revealed = (i < 0 ? lib : lib.Take(i + 1)).ToList();
        var hit = i >= 0 ? lib[i] : null;
        x.G.Notes.Add(Strings.Get("log.rules.revealedUntil", new { n = revealed.Count, card = hit?.Id.Name ?? "—" }));
        if (hit != null) x.Move(hit, To, false, To == Zone.Battlefield ? x.Seat : null);
        var rest = revealed.Where(c => c != hit).ToList();
        if (RestTo == Zone.Library)
        {
            foreach (var c in rest) lib.Remove(c);
            var rng = new Random(x.Seed);
            lib.AddRange(rest.OrderBy(_ => rng.Next()));
        }
        else foreach (var c in rest) x.Move(c, RestTo);
        x.X = revealed.Count;
    }
}

/// <summary>"Reveal the top card of your library and put that card into your hand": X becomes its mana value
/// ("You gain life equal to its mana value").</summary>
public record RevealTopToHandEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Me.Library.FirstOrDefault() is not { } top) return;
        x.G.Notes.Add(Strings.Get("log.rules.revealedTop", new { card = top.Id.Name }));
        x.X = (int)top.Info.ManaValue;
        x.Move(top, Zone.Hand);
    }
}

/// <summary>A condition on the game as it is ("if you control five or more lands", "if you have 40 or more life"):
/// checked when the trigger would trigger and again as it resolves.</summary>
/// <param name="Kind">"control" (at least <see cref="N"/> of <see cref="Filter"/>), "controlNone", "life" (at least N),
/// "handEmpty", "selfCounters" (at least N of <see cref="Counter"/> on the source), "untapped" (the source),
/// "opponentMore" (an opponent controls more of Filter than you), "always".</param>
public sealed record StateCond(string Kind, int N = 0, CardFilter? Filter = null, string? Counter = null)
{
    public bool Holds(GameState g, int seat, GameCard source)
    {
        var p = g.Player(seat);
        var here = g.TryFind(source.CardId) is { Zone: Zone.Battlefield } f ? f.Card : null;
        return Kind switch
        {
            "control" => Filter != null && p.Battlefield.Count(Filter.Matches) >= N,
            "controlNone" => Filter != null && !p.Battlefield.Any(Filter.Matches),
            "life" => p.Life >= N,
            "handEmpty" => p.Hand.Count == 0,
            "selfCounters" => (here?.Counters.GetValueOrDefault(Counter ?? "") ?? 0) >= N,
            "untapped" => here is { Tapped: false },
            "opponentMore" => Filter != null && g.Players.Any(o => o.Seat != seat && !o.Lost && o.Battlefield.Count(Filter.Matches) > p.Battlefield.Count(Filter.Matches)),
            "castFromHand" => source.CastFromHandTurn == g.Turn,
            "gainedLife" => p.LifeGainedTurn == g.Turn && p.LifeGainedThisTurn >= Math.Max(N, 1),
            "handExactly" => p.Hand.Count == N,
            "always" => true,
            _ => false,
        };
    }
}

/// <summary>A triggered ability's "if ..." (<see cref="StateCond"/>), then what it does.</summary>
public record IfStateEffect(StateCond Cond, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (!Cond.Holds(x.G, x.Seat, x.Source))
        {
            x.G.Notes.Add(Strings.Get("log.rules.conditionGone", new { card = x.Source.Id.Name }));
            return;
        }
        foreach (var e in Then)
        {
            e.Apply(x);
            if (x.Stopped) return;
        }
    }
}

/// <summary>"You win the game": said in the log (the players end the game).</summary>
public record WinEffect : Effect
{
    public override void Apply(EffectContext x) => x.G.Notes.Add(Strings.Get("log.rules.wins", new { player = x.Me.Name, card = x.Source.Id.Name }));
}

/// <summary>"Target creature can't block this turn".</summary>
public record CantBlockTurnEffect(CardRef Who) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who)) c.CantBlockTurn = x.G.Turn;
    }
}

/// <summary>Aether Snap: "Remove all counters from all permanents".</summary>
public record RemoveAllCountersEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.G.Players.SelectMany(p => p.Battlefield).Where(c => c.Counters.Count > 0))
        {
            c.Counters.Clear();
            x.Touched.Add(c.CardId);
        }
    }
}

/// <summary>All Is Dust: "Each player sacrifices all permanents they control that are one or more colors".</summary>
public record SacrificeColoredEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.G.Players)
        foreach (var c in p.Battlefield.Where(c => !c.FaceDown && ((c.Info.Colors ?? "") + c.ExtraColors).Any("WUBRG".Contains)).ToList())
            if (x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield }) Rules.Sacrifice(x.G, p.Seat, c);
    }
}

/// <summary>Insurrection: "Untap all creatures and gain control of them until end of turn".</summary>
public record GainControlAllEffect(CardRef Who) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).ToList())
        {
            c.Tapped = false;
            if (x.G.TryFind(c.CardId) is { } f && f.Player.Seat != x.Seat) Rules.TakeControl(x.G, x.Seat, c, null);
        }
    }
}

/// <summary>Wake the Dead: "Sacrifice those creatures at the beginning of the next end step": the ones picked in
/// <see cref="Slot"/>, as they are now.</summary>
public record DelayedSacrificeEffect(int Slot, string Text) : Effect
{
    public override void Apply(EffectContext x)
    {
        var ids = x.Slot(Slot).Where(id => id > 0 && x.G.TryFind(id) is { Zone: Zone.Battlefield }).ToArray();
        if (ids.Length > 0) new DelayedEffect([new SacrificeIdsEffect(ids)], Text).Apply(x);
    }
}

/// <summary>Soul's Majesty: "Draw cards equal to the power of target creature you control": X is its power.</summary>
public record SetXPowerEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is [var id, ..] && id > 0 && x.G.TryFind(id) is { Zone: Zone.Battlefield } f)
            x.X = Math.Max(0, Rules.Power(x.G, f.Player, f.Card) ?? 0);
    }
}

/// <summary>Mulch: "Reveal the top four cards of your library. Put all land cards revealed this way into your hand and
/// the rest into your graveyard."</summary>
public record RevealTopSplitEffect(int N, CardFilter Filter, Zone MatchTo, Zone RestTo) : Effect
{
    public override void Apply(EffectContext x)
    {
        var top = x.Me.Library.Take(N).ToList();
        if (top.Count == 0) return;
        x.G.Notes.Add(Strings.Get("log.rules.revealedTop", new { card = string.Join(Strings.Get("list.comma"), top.Select(c => c.Id.Name)) }));
        foreach (var c in top)
        {
            var to = Filter.Matches(c.Info, false) ? MatchTo : RestTo;
            if (to == Zone.Graveyard) x.Milled.Add(c);
            new MoveAction(c.CardId, to, Bottom: to == Zone.Library) { Seat = x.Seat }.Apply(x.G);
        }
    }
}

/// <summary>Telling Time: "Look at the top three cards of your library. Put one of those cards into your hand, one on
/// top of your library, and one on the bottom of your library." The ones picked for the hand and the bottom; the one
/// left stays on top.</summary>
public record HandTopBottomEffect(int HandSlot, int BottomSlot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var hand = x.Slot(HandSlot).FirstOrDefault();
        var bottom = x.Slot(BottomSlot).FirstOrDefault(id => id != hand);
        if (hand > 0 && x.G.TryFind(hand) is { Zone: Zone.Library }) new MoveAction(hand, Zone.Hand) { Seat = x.Seat }.Apply(x.G);
        if (bottom > 0 && x.G.TryFind(bottom) is { Zone: Zone.Library }) new MoveAction(bottom, Zone.Library, Bottom: true) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>Turn to Frog: "Until end of turn, target creature loses all abilities and becomes a blue Frog with base
/// power and toughness 1/1"; Polymorphist's Jest: each creature the player in <see cref="PlayerSlot"/> controls.</summary>
public record BecomeFrogEffect(CardRef? Card, int PlayerSlot = -1) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = PlayerSlot >= 0 ? x.Players(Who.Target, PlayerSlot).SelectMany(p => p.Battlefield.Where(Rules.IsCreature)).ToList()
            : Card != null ? x.Cards(Card).ToList() : [];
        foreach (var c in cards)
        {
            var real = c.TrueInfo ?? c.Info;
            // Its card types and supertypes stay; its creature types become Frog.
            var types = real.FrontType.Split(" — ")[0];
            c.TrueInfo = real;
            c.Info = new CardInfo(types + " — Frog", "1", "1") { Colors = "U", ManaValue = real.ManaValue };
            c.TempKeywords.Clear();
            c.ExtraColors = "";
            x.G.Notes.Add(Strings.Get("log.rules.frog", new { card = c.Id.Name }));
        }
    }
}

/// <summary>Goad: "Goad target creature", "goad all creatures you don't control" (<see cref="What"/>); "goad each
/// creature target player / that player controls" (<see cref="PlayerWho"/>, <see cref="PlayerSlot"/>). Each is
/// goaded by this ability's controller until their next turn (<see cref="GameCard.GoadedBy"/>).</summary>
public record GoadEffect(CardRef? What, Who PlayerWho = Who.Target, int PlayerSlot = -1) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = What is { } w ? x.Cards(w)
            : x.Players(PlayerWho, PlayerSlot).SelectMany(p => p.Battlefield).Where(Rules.IsCreature).ToList();
        foreach (var c in cards.Where(Rules.IsCreature)) c.GoadedBy.Add(x.Seat);
    }
}

/// <summary>Static, Ghoulish Impetus: "Enchanted creature is goaded" (by the aura's controller, while it's attached).</summary>
public record GoadedAttachedEffect : Effect;

/// <summary>Static, the Vows: "Enchanted creature ... can't attack you or planeswalkers you control" (the aura's controller).</summary>
public record CantAttackYouEffect : Effect;

/// <summary>Chaos Warp, Oblation: "The owner of target permanent shuffles it into their library"; then Chaos Warp
/// "reveals the top card of their library. If it's a permanent card, they put it onto the battlefield"
/// (<see cref="RevealPermanent"/>); Oblation "then draws two cards" (<see cref="Draw"/>).</summary>
public record ShuffleIntoLibraryEffect(CardRef What, bool RevealPermanent = false, int Draw = 0) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(What).ToList())
        {
            var owner = x.G.Player(c.Owner);
            x.Move(c, Zone.Library);
            GameState.Shuffle(owner.Library, x.Seed ^ 0x5bd1 ^ c.CardId);
            if (RevealPermanent && owner.Library.FirstOrDefault() is { } top)
            {
                x.G.Notes.Add(Strings.Get("log.rules.revealedTop", new { card = top.Id.Name }));
                if (!top.Info.FrontType.Contains("Instant") && !top.Info.FrontType.Contains("Sorcery"))
                    new MoveAction(top.CardId, Zone.Battlefield, owner.Seat) { Seat = x.Seat, ByEffect = true }.Apply(x.G);
            }
            if (Draw > 0)
            {
                var take = Math.Min(Draw, owner.Library.Count);
                owner.Hand.AddRange(owner.Library.Take(take));
                owner.Library.RemoveRange(0, take);
                Rules.Drew(x.G, owner.Seat, take);
            }
        }
    }
}

/// <summary>Brainstorm: "put two cards from your hand on top of your library in any order": picked as it resolves,
/// on the phone (the first picked ends up on top).</summary>
public record HandToTopEffect(int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = Math.Min(N, x.Me.Hand.Count);
        if (n == 0) return;
        var choice = new ChoiceSpec(ChoiceKind.Card, Strings.Plural("rules.cardsToTop", n), CardFilter.Any, Zone.Hand, Whose.You, n, n);
        var ab = new Ability(AbilityKind.Triggered, Strings.Plural("rules.toTop", n), [new HandToTopChosenEffect(0)], true, [choice]);
        x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, x.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
        x.G.Triggered.Add(x.Source.Id.Name);
    }
}

/// <summary>The cards picked for <see cref="HandToTopEffect"/>: on top of the library, the first picked on top.</summary>
public record HandToTopChosenEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot).Reverse())
            if (x.G.TryFind(id) is { Zone: Zone.Hand } f) new MoveAction(id, Zone.Library) { Seat = f.Player.Seat, ByEffect = true }.Apply(x.G);
    }
}

/// <summary>Syphon Mind: "Each other player discards a card. You draw a card for each card discarded this way."
/// Everyone with a card has to discard one, so the draw is the number of them.</summary>
public record SyphonMindEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = x.G.Players.Count(p => p.Seat != x.Seat && !p.Lost && p.Hand.Count > 0);
        new DiscardEffect(Who.EachOpponent, -1, 1, false).Apply(x);
        new DrawEffect(Who.You, n).Apply(x);
    }
}

/// <summary>Windfall: "Each player discards their hand, then draws cards equal to the greatest number of cards a
/// player discarded this way."</summary>
public record WindfallEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = x.G.Players.Where(p => !p.Lost).Max(p => p.Hand.Count);
        new DiscardHandEffect(Who.EachPlayer).Apply(x);
        new DrawEffect(Who.EachPlayer, n).Apply(x);
    }
}

/// <summary>Static, Fog Bank: "Prevent all combat damage that would be dealt to and dealt by this creature".</summary>
public record PreventCombatDamageSelfEffect : Effect;

/// <summary>Curse of Disturbance: "Each opponent attacking that player does the same": the attacking player (the
/// trigger's <see cref="EffectContext.EventSeat"/>) does it too, when that's an opponent.</summary>
public record AttackerTooEffect(Effect[] Inner) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.EventSeat is { } a && a != x.Seat && !x.G.Player(a).Lost) new AsSeatEffect(a, Inner).Apply(x);
    }
}

/// <summary>Curse of Inertia: "tap or untap target permanent": tapped if it's untapped, untapped if tapped.</summary>
public record ToggleTapEffect(CardRef What) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(What)) c.Tapped = !c.Tapped;
    }
}
