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

/// <summary>Static, on the blocker: "This creature can block creatures with shadow as though it had shadow" (Heartwood Dryad),
/// "... as though they didn't have shadow" (Aetherflame Wall). <see cref="Attached"/>: the enchanted creature can (Aether Web).</summary>
public record BlocksShadowEffect(bool Attached) : Effect;

/// <summary>Static: Doubling Season, Parallel Lives: twice as many tokens (<see cref="AnyPlayer"/>: whoever makes them).</summary>
public record TokenDoubleEffect(bool AnyPlayer) : Effect;

/// <summary>Static: +1/+1 counters put on creatures: twice as many (Doubling Season) or one more (Hardened Scales).</summary>
public record CounterBoostEffect(bool Twice, bool AnyPlayer) : Effect
{
    /// <summary>Innkeeper's Talent: "If you would put one or more counters on a permanent or player, put twice that many
    /// of each of those kinds of counters ...": every kind, on anything, when its controller is the one putting them.</summary>
    public bool ByYouAnyKind { get; init; }
}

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
        x.Run(Effects);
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

/// <summary>Proliferate: one more of each kind of counter on the permanents and players picked.</summary>
public record ProliferateEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who.Target, Slot).ToList())
        foreach (var kind in p.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList())
            Rules.AddPlayerCounters(x.G, p, kind, 1);
        foreach (var c in x.Cards(new CardRef(Slot)).ToList())
        {
            if (x.G.TryFind(c.CardId) is not { } f) continue;
            foreach (var kind in c.Counters.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList())
            {
                if (kind == "-1/-1" && Rules.CantHaveMinusCounters(x.G, c)) continue;
                if (kind.StartsWith('-')) x.Touched.Add(c.CardId);
                var n = Rules.CountersMade(x.G, f.Player, 1, kind, x.Seat);
                new CounterAction(c.CardId, kind, n) { Seat = x.Seat }.Apply(x.G);
                if (kind == "+1/+1") Rules.CountersPut(x.G, c, f.Player, n);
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
        var n = Rules.CountersMade(x.G, x.Me, N < 0 ? x.X : N, "+1/+1", x.Seat);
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
        var n = Rules.CountersMade(x.G, f.Player, N < 0 ? x.X : N, "+1/+1", x.Seat);
        if (n > 0) new CounterAction(f.Card.CardId, "+1/+1", n) { Seat = x.Seat }.Apply(x.G);
        f.Card.Monstrous = true;
        Rules.CountersPut(x.G, f.Card, f.Player);
        Rules.BecameMonstrous(x.G, f.Card, f.Player);
    }
}

/// <summary>"You get an experience counter", "each opponent gets a poison counter" (counters on players). N -1: X.</summary>
public record PlayerCounterEffect(string Kind, int N) : Effect
{
    public Who Who { get; init; } = Who.You;
    public int Slot { get; init; } = -1;

    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot).ToList()) Rules.AddPlayerCounters(x.G, p, Kind, N < 0 ? x.X : N);
    }
}

/// <summary>Man-lands: "This land becomes a 3/3 red and green Elemental creature with trample until end of turn. It's still a land."</summary>
public record AnimateEffect(CardRef Who, int P, int T, string Types, string[] Keywords) : Effect
{
    /// <summary>Ride the Shoopuf: "This enchantment becomes a 7/7 Beast creature in addition to its other types": for good.</summary>
    public bool Forever { get; init; }

    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who))
        {
            (c.Animated, c.AnimatedP, c.AnimatedT) = (Types, P, T);
            // Newer than what it was given before, for good or for now.
            if (Forever) c.BasePtForNow = c.BasePtForGood = null;
            else c.BasePtForNow = c.BasePtForGood != null ? (P, T) : null;
            if (c.AllCreatureTypes == false && (Types != "" || Keywords.Contains("changeling"))) c.AllCreatureTypes = null;
            if (Forever)
            {
                c.AnimatedForever = true;
                c.AnimatedKeywords = [.. c.AnimatedKeywords.Union(Keywords)];
            }
            else c.TempKeywords.UnionWith(Keywords);
        }
    }
}

/// <summary>"Create a token that's a copy of target creature": a copy under the ability's controller. It may be of a card
/// that isn't on the battlefield: "that creature" that died (as it last was there), a card in a graveyard or in exile.</summary>
public record CopyTokenEffect(CardRef What, int N = 1) : Effect
{
    /// <summary>Rite of Replication: "If this spell was kicked, create five of those tokens instead".</summary>
    public int KickedN { get; init; }
    /// <summary>"except it's a 1/1 Food Golem artifact creature in addition to its other types and it has ...".</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CopyException[]? Except { get => field; init => field = value is { Length: 0 } ? null : value; }

    public override void Apply(EffectContext x)
    {
        var n = KickedN > 0 && x.Source.Kicked > 0 ? KickedN : N;
        // The source or the card that set it off: also when it's gone by now.
        int? one = What.Self ? x.Source.CardId : What.Event ? x.EventCardId : null;
        List<GameCard> of = one is not { } id ? x.Cards(What).ToList() : (x.G.TryFind(id)?.Card ?? x.G.GoneTokens.GetValueOrDefault(id)) is { } c1 ? [c1] : [];
        foreach (var c in of)
        {
            var last = one != null && x.G.TryFind(c.CardId) is not { Zone: Zone.Battlefield };
            for (var i = 0; i < Rules.TokensMade(x.G, x.Seat, n); i++)
            {
                x.Created.Add(Rules.CopyToken(x.G, x.Me, c, Except ?? [], last));
                x.G.Notes.Add(Strings.Get("log.tokenCopy", new { player = x.Me.Name, card = last && c.LastCopiable is { FaceDown: true } ? Strings.Get("card.aFaceDown") : Rules.Shown(c) }));
            }
        }
    }
}

/// <summary>Twincast: "Copy target instant or sorcery spell. You may choose new targets for the copy." The copy waits
/// like a cast spell, controlled by this ability's controller; its targets are picked as it resolves, so new targets
/// come for free. <see cref="Event"/>: the spell that set off the trigger ("Whenever you cast an instant or sorcery
/// spell, copy that spell"). A copy of a permanent spell is a token (<see cref="PermanentSpell"/>).</summary>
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
            if (spell == null)
            {
                // A permanent spell doesn't wait: the card is on the battlefield already, or has even left it again.
                if (Event && x.G.TryFind(id) is { Card.CastAs: { } cast })
                    for (var i = 0; i < N; i++) cast.Copy(x);
                continue;
            }
            for (var i = 0; i < N; i++)
                x.G.Pending.Add(spell with { Id = x.G.NextPendingId++, Seat = x.Seat, Chooser = null, RedirectBy = null, Retarget = null, Buyback = false });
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
    /// <summary>Raise the Palisade: "that aren't of the chosen type".</summary>
    public OfChosenType? OfType { get; init; }

    public override void Apply(EffectContext x)
    {
        var ofType = OfChosenType.Test(OfType, x);
        foreach (var c in x.G.Players.Where(p => Rules.IsWhose(Whose, p.Seat, x.Seat)).SelectMany(p => p.Battlefield).Where(c => Filter.Matches(c) && ofType(c)).ToList())
            new MoveAction(c.CardId, Zone.Hand) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>"Put all creatures on the bottom of their owners' libraries" (Terminus, Hallowed Burial). A commander goes to the
/// command zone, unless its owner has it put on the bottom too (rule 903.9b).</summary>
public record TuckAllEffect(CardFilter Filter, Whose Whose) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.G.Players.Where(p => Rules.IsWhose(Whose, p.Seat, x.Seat)).SelectMany(p => p.Battlefield).Where(c => Filter.Matches(c)).ToList())
        {
            // Gone already, as another one left (a creature that Animate Dead held).
            if (x.G.TryFind(c.CardId) is not { Zone: Zone.Battlefield }) continue;
            var commander = c is { IsCommander: true, IsToken: false } && x.G.Setup.Format == Lobby.GameFormat.Commander;
            new MoveAction(c.CardId, commander ? Zone.Command : Zone.Library, Bottom: true) { Seat = x.Seat }.Apply(x.G);
            // Something may have sent it elsewhere (Whip of Erebos: exile).
            if (!commander || x.G.TryFind(c.CardId) is not { Zone: Zone.Command }) continue;
            x.G.Notes.Add(Strings.Get("log.rules.toCommandZone", new { card = c.Id.Name }));
            Rules.Custom(x.G, c.Owner, c, new Ability(AbilityKind.Triggered, Strings.Get("rules.commanderStayLibrary", new { card = c.Id.Name }),
                [new CommanderStayEffect(Zone.Library)], true, [], Optional: true));
        }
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
                var made = Rules.CountersMade(x.G, f.Player, n, Kind, x.Seat);
                new CounterAction(c.CardId, Kind, made) { Seat = x.Seat }.Apply(x.G);
                if (Kind == "+1/+1") Rules.CountersPut(x.G, c, f.Player, made);
            }
    }
}

/// <summary>"Double the power of target creature until end of turn": +X/+0, X its power. Unnatural Growth
/// (<see cref="Toughness"/>): "double the power and toughness of each creature you control": +X/+Y.</summary>
public record DoublePowerEffect(CardRef Who) : Effect
{
    public bool Toughness { get; init; }

    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).ToList())
        {
            if (x.G.TryFind(c.CardId) is not { } f) continue;
            var p = Math.Max(0, Rules.Power(x.G, f.Player, c) ?? 0);
            var t = Toughness ? Math.Max(0, Rules.Toughness(x.G, f.Player, c, false) ?? 0) : 0;
            if (p > 0 || t > 0) c.Boosts.Add(new Boost(p, t, null));
        }
    }
}

/// <summary>Fight: each deals damage equal to its power to the other.</summary>
public record FightEffect(CardRef A, CardRef B) : Effect
{
    /// <summary>Fall of the Hammer: "Target creature you control deals damage equal to its power to another target
    /// creature": A hits B, B doesn't hit back.</summary>
    public bool OneSided { get; init; }
    /// <summary>Chocobo Kick: "If this spell was kicked, the creature you control deals twice that much damage instead."</summary>
    public bool TwiceIfKicked { get; init; }

    public override void Apply(EffectContext x)
    {
        if (x.Cards(A).FirstOrDefault() is not { } a || x.Cards(B).FirstOrDefault() is not { } b) return;
        Fight(x, a, b, OneSided, TwiceIfKicked && x.Source.Kicked > 0);
    }

    /// <summary><paramref name="a"/> and <paramref name="b"/> fight (only a hits, if <paramref name="oneSided"/>).</summary>
    public static void Fight(EffectContext x, GameCard a, GameCard b, bool oneSided = false, bool twice = false)
    {
        if (a == b || x.G.TryFind(a.CardId) is not { Zone: Zone.Battlefield } fa || x.G.TryFind(b.CardId) is not { Zone: Zone.Battlefield } fb) return;
        var (pa, pb) = (Math.Max(0, Rules.Power(x.G, fa.Player, a) ?? 0), Math.Max(0, Rules.Power(x.G, fb.Player, b) ?? 0));
        // Masked creatures that would deal damage are face up as they do, with their own power.
        if (pa > 0 && Rules.Unmask(x.G, a)) pa = Math.Max(0, Rules.Power(x.G, fa.Player, a) ?? 0);
        if (!oneSided && pb > 0 && Rules.Unmask(x.G, b)) pb = Math.Max(0, Rules.Power(x.G, fb.Player, b) ?? 0);
        if (twice) pa *= 2;
        Hurt(b, pa, a);
        if (!oneSided) Hurt(a, pb, b);

        void Hurt(GameCard c, int n, GameCard by)
        {
            if (Hit(x, c, n, by) && Rules.HasKeyword(x.G, by, "deathtouch")) Deathtouched(x, c);
        }
    }

    /// <summary><paramref name="by"/> deals <paramref name="n"/> damage to <paramref name="c"/>. False if it dealt none.</summary>
    public static bool Hit(EffectContext x, GameCard c, int n, GameCard by)
    {
        if (n <= 0) return false;
        x.Touched.Add(c.CardId);
        if (Rules.PreventDamage(x.G, c, by, n)) return false;
        Rules.DamagedBy(x.G, c, by);
        Rules.HurtCard(x.G, by, c, n);
        Rules.Damaged(x.G, by, c, 0, n, false);
        return true;
    }

    /// <summary>Dealt damage by a source with deathtouch: any is enough.</summary>
    public static void Deathtouched(EffectContext x, GameCard c)
    {
        if (Rules.IsCreature(c) && !Rules.HasKeyword(x.G, c, "indestructible") && !Rules.UmbraArmor(x.G, c) && !Rules.Regenerated(x.G, c)
            && x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield })
            x.Move(c, Zone.Graveyard);
    }
}

/// <summary>"Each creature with power 4 or greater you control deals damage equal to its power to that permanent": all the
/// permanents of the group <see cref="Who"/> at once, each a source of its own, to the card or player picked in
/// <see cref="To"/> (which may be one of them). <see cref="Other"/>: "each other Bird you control".</summary>
public record EachHitsEffect(CardRef Who, CardRef To, bool Other = false) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (Who.Group is not { } group) return;
        var hits = new List<(GameCard By, int N)>();
        foreach (var by in x.Cards(Who with { Group = group with { Stat = null, CreatureKeyword = null } }).ToList())
        {
            if (Other && by.CardId == x.Source.CardId || !Rules.MatchesWithStats(x.G, group, by)) continue;
            var controller = x.G.Find(by.CardId).Player;
            var n = Rules.Power(x.G, controller, by) ?? 0;
            if (n > 0 && Rules.Unmask(x.G, by)) n = Rules.Power(x.G, controller, by) ?? 0; // as in a fight
            if (n > 0) hits.Add((by, n));
        }
        foreach (var c in x.Cards(To).Where(c => x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield }).ToList())
        {
            var deathtouch = false;
            foreach (var (by, n) in hits)
                if (FightEffect.Hit(x, c, n, by))
                {
                    x.DamageDealt += n;
                    deathtouch |= Rules.HasKeyword(x.G, by, "deathtouch");
                }
            if (deathtouch) FightEffect.Deathtouched(x, c); // once all have dealt theirs
        }
        foreach (var p in x.Players(Game.Who.Target, To.Slot).ToList())
        foreach (var (by, n) in hits.Where(h => !Rules.Fogged(x.G, h.By, false)))
        {
            if (Rules.HurtPlayer(x.G, by, p, n)) x.LifeLost += n;
            x.DamageDealt += n;
            if (p.Seat != x.Seat) x.Me.Stats.Dealt(n);
            Rules.DealtDamage(x.G, by, p.Seat);
            Rules.Damaged(x.G, by, null, p.Seat, n, false);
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
        var i = lib.FindIndex(c => Filter.Matches(c));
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

/// <summary>"Reveal cards from the top of your library until you reveal X land cards. Put those cards onto the battlefield
/// and the rest on the bottom of your library in a random order." All of the library is revealed if it has fewer.</summary>
/// <param name="RestTo">Library (the bottom, in a random order), Graveyard or Hand; not used with <see cref="Shuffle"/>.</param>
public record RevealUntilManyEffect(CardFilter Filter, bool Tapped, Zone RestTo) : Effect
{
    /// <summary>"shuffle the rest of the revealed cards into your library", also when nothing was revealed.</summary>
    public bool Shuffle { get; init; }
    /// <summary>Kindred Summons: "X creature cards of the chosen type".</summary>
    public OfChosenType? OfType { get; init; }
    /// <summary>"where X is the number of creatures you control of that type": permanents of <see cref="OfType"/> that match
    /// this. Null: the X of the spell or ability.</summary>
    public CardFilter? PerOfType { get; init; }

    public override void Apply(EffectContext x)
    {
        var ofType = OfChosenType.Test(OfType, x);
        var n = PerOfType is { } per ? x.Me.Battlefield.Count(c => per.Matches(c) && ofType(c)) : x.X;
        var lib = x.Me.Library;
        List<GameCard> hits = [], rest = [];
        foreach (var c in lib)
        {
            if (hits.Count >= n) break;
            (Filter.Matches(c) && ofType(c) ? hits : rest).Add(c);
        }
        if (hits.Count + rest.Count > 0)
            x.G.Notes.Add(Strings.Get("log.rules.revealedUntil", new { n = hits.Count + rest.Count, card = hits.Count > 0 ? string.Join(", ", hits.Select(c => c.Id.Name)) : "—" }));
        // The rest is put away first: what enters may look at the library.
        if (Shuffle || RestTo == Zone.Library)
        {
            foreach (var c in rest) lib.Remove(c);
            var rng = new Random(x.Seed);
            lib.AddRange(rest.OrderBy(_ => rng.Next()));
        }
        else foreach (var c in rest) x.Move(c, RestTo);
        foreach (var c in hits) x.Move(c, Zone.Battlefield, Tapped, x.Seat);
        if (Shuffle) GameState.Shuffle(lib, x.Seed);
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
/// "handEmpty", "selfCounters" (at least N of <see cref="Counter"/> on the source), "exiledCounters" (the same, on the source in exile), "untapped", "tapped" (the source), "notCreature" (the source),
/// "opponentMore" (an opponent controls more of Filter than you), "graveyard" (at least N of Filter in your graveyard),
/// "opponentMoreHand" (an opponent has more cards in hand than you), "anyHandAtMost" (a player has N or fewer),
/// "opponentPoison" (an opponent has at least N poison counters), "defendingPoison" (the player the source attacks has),
/// "handAtLeast" (N or more cards in your hand), "unprepared" (the source isn't prepared), "foretold", "castFromExile" (how this spell was cast), "always".</param>
/// <param name="Other">"control", "controlNone": not counting the source ("another colorless creature").</param>
public sealed record StateCond(string Kind, int N = 0, CardFilter? Filter = null, string? Counter = null, bool Other = false)
{
    public bool Holds(GameState g, int seat, GameCard source)
    {
        var p = g.Player(seat);
        var here = g.TryFind(source.CardId) is { Zone: Zone.Battlefield } f ? f.Card : null;
        return Kind switch
        {
            "control" => Filter != null && p.Battlefield.Count(c => (!Other || c.CardId != source.CardId) && Filter.Matches(c)) >= N,
            "controlNone" => Filter != null && !p.Battlefield.Any(c => (!Other || c.CardId != source.CardId) && Filter.Matches(c)),
            "life" => p.Life >= N,
            "handEmpty" => p.Hand.Count == 0,
            "selfCounters" => (Counter == "*" ? here?.Counters.Values.Where(v => v > 0).Sum() : here?.Counters.GetValueOrDefault(Counter ?? "")) >= N,
            "exiledCounters" => g.TryFind(source.CardId) is { Zone: Zone.Exile } ex && ex.Card.Counters.GetValueOrDefault(Counter ?? "") >= N,
            "untapped" => here is { Tapped: false },
            "tapped" => here is { Tapped: true },
            "opponentMore" => Filter != null && g.Players.Any(o => o.Seat != seat && !o.Lost && o.Battlefield.Count(Filter.Matches) > p.Battlefield.Count(Filter.Matches)),
            "graveyard" => p.Graveyard.Count(c => Filter == null || Filter.Matches(c)) >= N,
            "opponentMoreHand" => g.Players.Any(o => o.Seat != seat && !o.Lost && o.Hand.Count > p.Hand.Count),
            "anyHandAtMost" => g.Players.Any(o => !o.Lost && o.Hand.Count <= N),
            "notCreature" => here != null && !Rules.IsCreature(here),
            "unprepared" => here is { Prepared: false },
            "castFromHand" => source.CastFromHandTurn == g.Turn,
            "castFromExile" => source.CastFromExileTurn == g.Turn,
            "foretold" => source.CastForetoldTurn == g.Turn,
            "gainedLife" => p.LifeGainedTurn == g.Turn && p.LifeGainedThisTurn >= Math.Max(N, 1),
            "handExactly" => p.Hand.Count == N,
            "handAtLeast" => p.Hand.Count >= N,
            "opponentPoison" => Rules.MostOpponentPoison(g, seat) >= N,
            "defendingPoison" => here != null && Rules.AttackedSeat(g, here, p) is { } at && g.Player(at).Counters.GetValueOrDefault("poison") >= N,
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
            // How it was cast isn't something that stopped being so.
            if (Cond.Kind is not ("foretold" or "castFromExile")) x.G.Notes.Add(Strings.Get("log.rules.conditionGone", new { card = x.Source.Id.Name }));
            return;
        }
        x.Run(Then);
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
    /// <summary>Vampire Hexmage: "from target permanent": only those; null = all permanents (Aether Snap).</summary>
    public CardRef? From { get; init; }

    public override void Apply(EffectContext x)
    {
        foreach (var c in (From is { } f ? x.Cards(f) : x.G.Players.SelectMany(p => p.Battlefield)).Where(c => c.Counters.Count > 0).ToList())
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
        foreach (var c in p.Battlefield.Where(c => c.Colors.Any("WUBRG".Contains)).ToList())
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
    /// <summary>Feldon: "Create a token that's a copy of ... Sacrifice it ...": the tokens made, not what was picked.</summary>
    public bool Tokens { get; init; }

    public override void Apply(EffectContext x)
    {
        var ids = (Tokens ? x.Created.Select(c => c.CardId) : x.Slot(Slot)).Where(id => id > 0 && x.G.TryFind(id) is { Zone: Zone.Battlefield }).ToArray();
        if (ids.Length > 0) new DelayedEffect([new SacrificeIdsEffect(ids)], Text).Apply(x);
    }
}

/// <summary>Cauldron Dance: "Return it to your hand at the beginning of the next end step": the ones picked in
/// <see cref="Slot"/>, to their owner's hand if they are still on the battlefield then.</summary>
public record DelayedBounceEffect(int Slot, string Text) : Effect
{
    public override void Apply(EffectContext x)
    {
        var ids = x.Slot(Slot).Where(id => id > 0 && x.G.TryFind(id) is { Zone: Zone.Battlefield }).ToArray();
        if (ids.Length > 0) new DelayedEffect([new BounceIdsEffect(ids)], Text).Apply(x);
    }
}

/// <summary>The cards with these ids go to their owners' hands, if still on the battlefield.</summary>
public record BounceIdsEffect(int[] Ids) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in Ids)
            if (x.G.TryFind(id) is { Zone: Zone.Battlefield } f) x.Move(f.Card, Zone.Hand);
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
            var to = Filter.Matches(c) ? MatchTo : RestTo;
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
    /// <summary>Its colors now ("U"); null: they stay (Sudden Spoiling).</summary>
    public string? Colors { get; init; } = "U";
    /// <summary>Its creature type now ("Frog", "Snake"); null: its types stay.</summary>
    public string? Subtype { get; init; } = "Frog";
    public int P { get; init; } = 1;
    public int T { get; init; } = 1;

    public override void Apply(EffectContext x)
    {
        var cards = PlayerSlot >= 0 ? x.Players(Who.Target, PlayerSlot).SelectMany(p => p.Battlefield.Where(Rules.IsCreature)).ToList()
            : Card != null ? x.Cards(Card).ToList() : [];
        foreach (var c in cards)
        {
            var real = c.Real;
            // Its card types and supertypes stay; its creature types become Frog.
            var type = Subtype == null ? real.FrontType : real.FrontType.Split(" — ")[0] + " — " + Subtype;
            c.TrueInfo = c.Unflipped;
            c.Info = new CardInfo(type, P.ToString(), T.ToString()) { Colors = Colors ?? real.Colors, ManaValue = real.ManaValue };
            c.TempKeywords.Clear();
            c.BasePtForNow = c.BasePtForGood != null ? (P, T) : null; // newer than the one for good
            if (Subtype != null) (c.AllCreatureTypes, c.TypesSetAt) = (null, x.G.NextStamp++);
            if (Colors != null) c.SetColors(Colors, true);
            x.G.Notes.Add(Strings.Get("log.rules.loseAbilities", new { card = c.Id.Name, pt = $"{P}/{T}", what = Subtype ?? Strings.Get("log.rules.creatureWord") }));
        }
    }
}

/// <summary>Wild Mongrel: "becomes the color of your choice until end of turn"; Prismatic Lace: "becomes the color or
/// colors of your choice" (for good). The colors picked in <see cref="Slot"/> replace the ones it had.</summary>
public record BecomeColorEffect(CardRef Card, int Slot, bool EndOfTurn) : Effect
{
    public override void Apply(EffectContext x)
    {
        var colors = string.Concat(x.Slot(Slot).Where(id => id is >= 1 and <= 5).Distinct().Order().Select(id => "WUBRG"[id - 1]));
        if (colors == "") return;
        foreach (var c in x.Cards(Card).ToList())
        {
            if (x.G.TryFind(c.CardId) is not { Zone: Zone.Battlefield }) continue;
            c.SetColors(colors, EndOfTurn);
            x.G.Notes.Add(Strings.Get(EndOfTurn ? "log.rules.becomesColorForNow" : "log.rules.becomesColor",
                new { card = Rules.Shown(c), color = string.Join("/", colors.Select(ch => Strings.Get($"color.{ch}"))) }));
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
        var draws = new List<Draws>();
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
            draws.Add(new Draws(owner.Seat, Draw));
        }
        Rules.Draw(x, draws.ToArray());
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

/// <summary>Berserk: "At the beginning of the next end step, destroy that creature if it attacked this turn": the
/// creature picked in <see cref="Slot"/>, then.</summary>
public record DelayedDestroyEffect(int Slot, string Text, bool IfAttacked) : Effect
{
    public override void Apply(EffectContext x)
    {
        var ids = x.Slot(Slot).Where(id => id > 0 && x.G.TryFind(id) is { Zone: Zone.Battlefield }).ToArray();
        if (ids.Length > 0) new DelayedEffect([new DestroyIdsEffect(ids, IfAttacked)], Text).Apply(x);
    }
}

/// <summary>Destroys these cards (indestructible, shielded and regenerating ones stay); with <see cref="IfAttacked"/>,
/// only the ones that attacked this turn.</summary>
public record DestroyIdsEffect(int[] Ids, bool IfAttacked = false) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in Ids)
        {
            if (x.G.TryFind(id) is not { Zone: Zone.Battlefield } f || IfAttacked && f.Card.AttackedTurn != x.G.Turn) continue;
            var c = f.Card;
            if (Rules.HasKeyword(x.G, c, "indestructible") || Rules.Shielded(x.G, c) || Rules.Regenerated(x.G, c)) continue;
            new MoveAction(id, Zone.Graveyard) { Seat = x.Seat }.Apply(x.G);
            x.G.Notes.Add(Strings.Get("log.rules.died", new { card = c.Id.Name }));
        }
    }
}

/// <summary>Vigor: "When Vigor is put into a graveyard from anywhere, shuffle it into its owner's library": the card
/// itself, from its owner's graveyard (if it is still there).</summary>
public record ShuffleSelfIntoLibraryEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Graveyard } f) return;
        x.Move(f.Card, Zone.Library);
        GameState.Shuffle(x.G.Player(f.Card.Owner).Library, x.Seed ^ 0x5bd1 ^ f.Card.CardId);
        x.G.Notes.Add(Strings.Get("log.rules.shuffledIn", new { card = f.Card.Id.Name }));
    }
}

/// <summary>Whiptongue Hydra: "for each creature destroyed this way": X is how many this ability has destroyed so far.</summary>
public record SetXDestroyedEffect : Effect
{
    public override void Apply(EffectContext x) => x.X = x.Destroyed.Count;
}

/// <summary>Nissa, Who Shakes the World: "You get an emblem with "Lands you control have indestructible."".</summary>
public record EmblemEffect(Ability Emblem) : Effect
{
    public override void Apply(EffectContext x)
    {
        x.Me.Emblems.Add(Emblem);
        x.G.Notes.Add(Strings.Get("log.rules.emblem", new { player = x.Me.Name, text = Emblem.Text }));
    }
}

/// <summary>Gift, with more than one opponent: the one picked in <see cref="Slot"/> is the one the gift is promised
/// to (<see cref="GameCard.GiftSeat"/>); a permanent spell gives it now.</summary>
public record SetGiftEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot).FirstOrDefault(id => id < 0) is not (< 0 and var id)) return;
        x.Source.GiftSeat = -id;
        if (!x.Source.Info.FrontType.Contains("Instant") && !x.Source.Info.FrontType.Contains("Sorcery")) Rules.GiveGift(x.G, x.Seat, x.Source);
    }
}

/// <summary>Endure N (Warden of the Grove: "it endures X"): N +1/+1 counters on it, or (the second label picked in
/// <see cref="ModeSlot"/>, or if it's no longer on the battlefield) an N/N white Spirit creature token
/// (<see cref="Spirit"/>). <see cref="N"/> &lt; 0: X.</summary>
public record EndureEffect(CardRef Who, int N, int ModeSlot, TokenEffect Spirit) : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = N < 0 ? x.X : N;
        if (n <= 0) return;
        var card = x.Cards(Who).FirstOrDefault(c => x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield });
        if (card != null && x.Slot(ModeSlot) is not [2, ..])
        {
            var made = Rules.CountersMade(x.G, x.G.Find(card.CardId).Player, n, "+1/+1", x.Seat);
            new CounterAction(card.CardId, "+1/+1", made) { Seat = x.Seat }.Apply(x.G);
            Rules.CountersPut(x.G, card, x.G.Find(card.CardId).Player, made);
            return;
        }
        var oldX = x.X;
        x.X = n;
        Spirit.Apply(x);
        x.X = oldX;
    }
}

/// <summary>The Ozolith: "put those counters on The Ozolith": the counters the card that left had.</summary>
public record EventCountersToSelfEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.EventCardId is not { } id || (x.G.TryFind(id)?.Card ?? x.G.GoneTokens.GetValueOrDefault(id)) is not { } ev
            || x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } me) return;
        MoveAllCountersEffect.Put(x, ev.LastCounters, me.Card, me.Player);
    }
}

/// <summary>The Ozolith: "move all counters from The Ozolith onto target creature".</summary>
public record MoveAllCountersEffect(CardRef To) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } me) return;
        if (x.Cards(To).FirstOrDefault() is not { } to || x.G.TryFind(to.CardId) is not { Zone: Zone.Battlefield } f || to == me.Card) return;
        var counters = new SortedDictionary<string, int>(me.Card.Counters);
        foreach (var (kind, n) in counters.Where(kv => kv.Value > 0)) new CounterAction(me.Card.CardId, kind, -n) { Seat = x.Seat }.Apply(x.G);
        Put(x, counters, to, f.Player);
    }

    /// <summary>Each kind's counters onto <paramref name="to"/> (more +1/+1 ones with Hardened Scales and the like).</summary>
    public static void Put(EffectContext x, IDictionary<string, int> counters, GameCard to, GamePlayer controller)
    {
        foreach (var (kind, n0) in counters.Where(kv => kv.Value > 0).ToList())
        {
            var n = Rules.CountersMade(x.G, controller, n0, kind, x.Seat);
            new CounterAction(to.CardId, kind, n) { Seat = x.Seat }.Apply(x.G);
            if (kind == "+1/+1") Rules.CountersPut(x.G, to, controller, n);
        }
    }
}

/// <summary>Ezuri's Predation: "For each creature your opponents control, create a 4/4 ... token. Each of those tokens
/// fights a different one of those creatures." (the tokens just made, each with one of those creatures).</summary>
public record TokensFightEachEffect(CardRef Those) : Effect
{
    public override void Apply(EffectContext x)
    {
        var tokens = x.Created.ToList();
        var them = x.Cards(Those).ToList();
        for (var i = 0; i < tokens.Count && i < them.Count; i++) FightEffect.Fight(x, tokens[i], them[i]);
    }
}

/// <summary>Family's Favor: "Until end of turn, it gains "Whenever this creature deals combat damage to a player, ...""
/// (<see cref="GameCard.TempAbilities"/>).</summary>
public record GainAbilityEffect(CardRef Who, Ability Gained) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).Where(c => x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield }).ToList())
            c.TempAbilities = [.. c.TempAbilities, Gained];
        Rules.RefreshGrants(x.G);
    }
}

/// <summary>"Remove a shield counter from it. If you do, ...": one counter of <see cref="Kind"/> off the card itself;
/// none there, nothing after it happens.</summary>
public record RemoveSelfCounterEffect(string Kind) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f || f.Card.Counters.GetValueOrDefault(Kind) <= 0)
        {
            x.Stopped = true;
            return;
        }
        new CounterAction(f.Card.CardId, Kind, -1) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>Kodama of the East Tree: "put a permanent card with equal or lesser mana value from your hand onto the
/// battlefield" (the mana value of the permanent that entered): picked next, from the cards that qualify.</summary>
public record PutFromHandUpToEventMvEffect(CardFilter Filter) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.EventCardId is not { } id || (x.G.TryFind(id)?.Card ?? x.G.GoneTokens.GetValueOrDefault(id)) is not { } ev) return;
        var mv = (int)ev.Info.ManaValue;
        var pick = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.cardMvOrLess", new { n = mv }), Filter with { MaxManaValue = mv }, Zone.Hand, Whose.You, 0, 1);
        Rules.Custom(x.G, x.Seat, x.Source, new Ability(AbilityKind.Triggered, x.Source.Id.Name, [new PutPickedByEffect(0)], true, [pick]));
    }
}

/// <summary>The card picked in <see cref="Slot"/> onto the battlefield under its controller's control, marked as put
/// there by the source (<see cref="GameCard.PutBy"/>).</summary>
public record PutPickedByEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: not Zone.Battlefield } f)
            {
                f.Card.PutBy = x.Source.CardId;
                new MoveAction(id, Zone.Battlefield, x.Seat) { Seat = x.Seat, ByEffect = true }.Apply(x.G);
            }
    }
}

/// <summary>Vivien's −2: "When you next cast a creature spell this turn, search your library for a creature card with
/// lesser mana value, put it onto the battlefield, then shuffle" (<see cref="Rules.Cast"/>).</summary>
public record NextCastSearchEffect(CardFilter Filter) : Effect
{
    public override void Apply(EffectContext x) => x.Me.NextCastSearches.Add((x.G.Turn, Filter, x.Source.CardId));
}

/// <summary>Vivien's +1: "Put your choice of a vigilance counter, a reach counter, or a trample counter on it" (the
/// label picked in <see cref="Slot"/>).</summary>
public record ChosenCounterEffect(CardRef Who, string[] Kinds, int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is not [var pick, ..] || pick < 1 || pick > Kinds.Length) return;
        var kind = Kinds[pick - 1];
        foreach (var c in x.Cards(Who).ToList())
            if (x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield } f)
                new CounterAction(c.CardId, kind, Rules.CountersMade(x.G, f.Player, 1, kind, x.Seat)) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>Emergent Woodwurm: "look at the top X cards of your library, where X is its power. You may put a permanent
/// card with mana value X or less from among them onto the battlefield. Put the rest on the bottom of your library in a
/// random order.": X from the creature now, the pick asked next.</summary>
public record LookPowerPutEffect(CardFilter Filter, Zone To) : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f ? Math.Max(0, Rules.Power(x.G, f.Player, f.Card) ?? 0) : Math.Max(0, x.Source.LastPower);
        if (n <= 0) return;
        var pick = new ChoiceSpec(ChoiceKind.Top, Strings.Get("rules.lookPowerPut", new { n }), Filter with { MaxManaValue = n }, Zone.Library, Whose.You, 0, 1, Look: n);
        Rules.Custom(x.G, x.Seat, x.Source, new Ability(AbilityKind.Triggered, x.Source.Id.Name, [new LookPutEffect(n, 0, To, false)], true, [pick]));
    }
}

/// <summary>Backup N: "When this creature enters, put N +1/+1 counters on target creature. If that's another creature,
/// it gains the following abilities until end of turn." (<see cref="Keywords"/>, <see cref="Abilities"/>).</summary>
public record BackupEffect(int Slot, int N, string[] Keywords, Ability[] Abilities) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(new CardRef(Slot)).ToList())
        {
            if (x.G.TryFind(c.CardId) is not { Zone: Zone.Battlefield } f) continue;
            var made = Rules.CountersMade(x.G, f.Player, N, "+1/+1", x.Seat);
            new CounterAction(c.CardId, "+1/+1", made) { Seat = x.Seat }.Apply(x.G);
            Rules.CountersPut(x.G, c, f.Player, made);
            if (c.CardId == x.Source.CardId) continue;
            c.TempKeywords.UnionWith(Keywords);
            if (Abilities.Length > 0)
            {
                c.TempAbilities = [.. c.TempAbilities, .. Abilities];
                Rules.RefreshGrants(x.G);
            }
            x.G.Notes.Add(Strings.Get("log.rules.backup", new { card = c.Id.Name, source = x.Source.Id.Name }));
        }
    }
}

/// <summary>A commander that died, was exiled or was put on the bottom of the library went to the command zone: its owner puts
/// it in the graveyard / exile / on the bottom instead (and it stays there).</summary>
public record CommanderStayEffect(Zone To) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Command } f) return;
        new MoveAction(f.Card.CardId, To, Bottom: To == Zone.Library, KeepCommander: true) { Seat = x.Seat, ByEffect = true }.Apply(x.G);
        x.G.Notes.Add(Strings.Get("log.rules.commanderStayed", new { card = f.Card.Id.Name, zone = Strings.Get($"zone.{To}") }));
    }
}

/// <summary>Miracle: cast the card just drawn (still in its owner's hand) for its miracle cost, whatever the timing.
/// <see cref="XSlot"/>: the mode choice that picked X (option id = X + 1), or -1.</summary>
public record MiracleCastEffect(int XSlot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Hand } f || f.Player.Seat != x.Seat) return;
        var cx = XSlot >= 0 && x.Slot(XSlot) is [var id, ..] ? Math.Max(0, id - 1) : 0;
        x.G.Notes.Add(new CastAction(f.Card.CardId, cx) { Seat = x.Seat, Miracle = true }.Apply(x.G));
    }
}

/// <summary>Graft: "Whenever another creature enters, you may move a +1/+1 counter from this permanent onto it."</summary>
public record GraftMoveEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } me || me.Card.Counters.GetValueOrDefault("+1/+1") <= 0) return;
        if (x.EventCardId is not { } id || x.G.TryFind(id) is not { Zone: Zone.Battlefield } to || id == me.Card.CardId) return;
        new CounterAction(me.Card.CardId, "+1/+1", -1) { Seat = x.Seat }.Apply(x.G);
        var n = Rules.CountersMade(x.G, to.Player, 1, "+1/+1", x.Seat);
        new CounterAction(id, "+1/+1", n) { Seat = x.Seat }.Apply(x.G);
        Rules.CountersPut(x.G, to.Card, to.Player, n);
    }
}

/// <summary>Paradigm: the copy is cast ("whenever you cast" sees it), then does what the spell does.</summary>
public record ParadigmCastEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        x.G.Notes.Add(Strings.Get("log.rules.paradigmCast", new { player = x.Me.Name, card = x.Source.Id.Name }));
        Rules.Cast(x.G, x.Source, x.Me);
    }
}

/// <summary>Eternalize / embalm: "Create a token that's a copy of it, except it's a 4/4 black Zombie with no mana cost"
/// (<see cref="Eternal"/>) / "except it's a white Zombie ... with no mana cost".</summary>
public record EternalizeEffect(bool Eternal) : Effect
{
    public override void Apply(EffectContext x)
    {
        var me = x.Me;
        var copy = x.Source.Clone();
        copy.ResetBattlefieldState();
        copy.CardId = x.G.NextCardId++;
        copy.Owner = x.Seat;
        copy.IsToken = true;
        copy.IsCommander = false;
        copy.TimesCast = 0;
        copy.Imprinted = [];
        copy.UntilLeaves = [];
        copy.Counters.Clear();
        var info = x.Source.Info;
        var type = info.Type.Split(" // ")[0];
        type = type.Contains(" — ") ? type.Contains("Zombie") ? type : type + " Zombie" : type + " — Zombie";
        copy.Info = info with
        {
            Type = type, ManaCost = null, ManaValue = 0, Colors = Eternal ? "B" : "W",
            Power = Eternal ? "4" : info.Power, Toughness = Eternal ? "4" : info.Toughness,
        };
        (copy.X, copy.Y) = x.G.FreeSpot(me, copy, null);
        me.Battlefield.Add(copy);
        x.G.BringToFront(copy);
        Rules.Entered(x.G, copy, me);
        Rules.Created(x.G, copy, me);
        x.G.Notes.Add(Strings.Get(Eternal ? "log.rules.eternalized" : "log.rules.embalmed", new { card = copy.Id.Name }));
    }
}

/// <summary>Profane Transfusion: "Two target players exchange life totals" (the two picked in <see cref="Slot"/>). X
/// becomes the difference between them ("where X is the difference between those players' life totals").</summary>
public record ExchangeLifeEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var ps = x.Players(Who.Target, Slot).Distinct().ToList();
        if (ps.Count != 2) return;
        var (a, b) = (ps[0], ps[1]);
        x.X = Math.Abs(a.Life - b.Life);
        var (la, lb) = (a.Life, b.Life);
        // Gaining life this way is life gained (Rules.GainLife); losing it is just life lost.
        foreach (var (p, to) in new[] { (a, lb), (b, la) })
        {
            if (to > p.Life) Rules.GainLife(x.G, p.Seat, to - p.Life);
            else p.Life = to;
        }
        x.G.Notes.Add(Strings.Get("log.rules.exchangedLife", new { a = a.Name, b = b.Name }));
    }
}

/// <summary>Living Death: "Each player exiles all creature cards from their graveyard, then sacrifices all creatures they
/// control, then puts all cards they exiled this way onto the battlefield."</summary>
public record LivingDeathEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        var exiled = new List<(GameCard Card, int Seat)>();
        foreach (var p in x.G.Players.Where(p => !p.Lost))
            foreach (var c in p.Graveyard.Where(c => c.Info.FrontType.Contains("Creature")).ToList())
            {
                x.Move(c, Zone.Exile);
                exiled.Add((c, p.Seat));
            }
        foreach (var p in x.G.Players.Where(p => !p.Lost))
            foreach (var c in p.Battlefield.Where(Rules.IsCreature).ToList())
                if (x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield } f) Rules.Sacrifice(x.G, f.Player.Seat, f.Card);
        foreach (var (c, seat) in exiled)
            if (x.G.TryFind(c.CardId) is { Zone: Zone.Exile }) x.Move(c, Zone.Battlefield, toSeat: seat);
    }
}

/// <summary>"Exile it at the beginning of the next end step" (Whip of Erebos): the card picked in <see cref="Slot"/>, or
/// the tokens just made (<see cref="Tokens"/>: "Exile those tokens ...", or "it" after creating one).
/// <see cref="OrLeaves"/>: "... or if it would leave the battlefield".</summary>
public record DelayedExileEffect(int Slot, bool Tokens, string Text) : Effect
{
    public bool OrLeaves { get; init; }

    public override void Apply(EffectContext x)
    {
        var cards = Tokens ? x.Created.Where(c => x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield }).ToList()
            : x.Slot(Slot).Where(id => id > 0).Select(id => x.G.TryFind(id)).Where(f => f is { Zone: Zone.Battlefield }).Select(f => f!.Value.Card).ToList();
        if (cards.Count == 0) return;
        if (OrLeaves) foreach (var c in cards) c.ExileIfLeaves = true;
        new DelayedEffect([new ExileIdsEffect(cards.Select(c => c.CardId).ToArray())], Text).Apply(x);
    }
}

/// <summary>The cards with these ids are exiled, if still on the battlefield.</summary>
public record ExileIdsEffect(int[] Ids) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in Ids)
            if (x.G.TryFind(id) is { Zone: Zone.Battlefield } f) x.Move(f.Card, Zone.Exile);
    }
}

/// <summary>Whip of Erebos: "If it would leave the battlefield, exile it instead of putting it anywhere else": the card
/// picked in <see cref="Slot"/> (<see cref="GameCard.ExileIfLeaves"/>).</summary>
public record ExileIfLeavesEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (id > 0 && x.G.TryFind(id) is { Zone: Zone.Battlefield } f) f.Card.ExileIfLeaves = true;
    }
}
