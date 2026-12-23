namespace MagicTable.Game;

/// <summary>One attacking creature, who it attacks, and what blocks it (in the order they were put in).</summary>
/// <param name="CanUnblock">Ruxa: it's blocked and may assign its damage as though it weren't (its controller picks).</param>
/// <param name="AsUnblocked">It does: its damage goes to the player it attacks.</param>
/// <param name="Walker">The planeswalker it attacks (of <paramref name="Target"/>), if one; null when it attacks the player.</param>
/// <param name="WalkerGone">It attacked a planeswalker that has left the battlefield: unblocked, it deals no damage.</param>
public sealed record CombatAttack(int Attacker, int? Target, int[] Blockers, bool CanUnblock = false, bool AsUnblocked = false,
    int? Walker = null, bool WalkerGone = false);

/// <summary>What combat damage would do now: damage to each creature, which die, damage to each player, life gained
/// (lifelink), commander damage. Worked out from the front lines: attackers are the active player's creatures in
/// combat, blockers are other players' creatures stacked on an attacker (<see cref="GameCard.Blocking"/>).</summary>
/// <param name="Problems">Blocks that aren't allowed as they stand (menace with one blocker): damage waits until they're fixed.</param>
public sealed record CombatPlan(CombatAttack[] Attacks, Dictionary<int, int> Damage, HashSet<int> Dies,
    Dictionary<int, int> PlayerDamage, Dictionary<int, int> LifeGain, List<(int Seat, int Commander, int N)> CommanderDamage,
    string[] Problems)
{
    /// <summary>Damage prevented (Unbreathing Horde): card → times it would have been dealt damage.</summary>
    public Dictionary<int, int> Prevented { get; init; } = [];
    /// <summary>Infect: how much of <see cref="Damage"/> is -1/-1 counters.</summary>
    public Dictionary<int, int> Minus { get; init; } = [];
    /// <summary>Infect: poison counters each player gets, instead of <see cref="PlayerDamage"/>.</summary>
    public Dictionary<int, int> PlayerPoison { get; init; } = [];
    /// <summary>Phyrexian Hydra: how much damage was prevented, for each card in <see cref="Prevented"/>.</summary>
    public Dictionary<int, int> PreventedAmount { get; init; } = [];
    /// <summary>Who dealt damage to which creature (Sengir Vampire).</summary>
    public List<(int Source, int Target)> Hits { get; init; } = [];
    /// <summary>Creatures that dealt damage to a player, and whom (Rogue's Gloves, Hypnotic Specter).</summary>
    public List<(int Source, int Seat)> PlayerHits { get; init; } = [];
    /// <summary>Damage dealt (not prevented): by whom, to which creature (or null) or player, how much (Hornet Nest,
    /// Stinkweed Imp, Armadillo Cloak).</summary>
    public List<(int Source, int? Card, int Seat, int N)> Dealt { get; init; } = [];
    /// <summary>Combat damage to each planeswalker (card → how much): that much loyalty comes off.</summary>
    public Dictionary<int, int> WalkerDamage { get; init; } = [];
    /// <summary>Creatures that dealt combat damage to a planeswalker, and its controller ("to a player or planeswalker").</summary>
    public List<(int Source, int Seat)> WalkerHits { get; init; } = [];
    /// <summary>Vigor: damage to another creature prevented, that many +1/+1 counters instead (card → how much, and the Vigor).</summary>
    public Dictionary<int, (int N, int Vigor)> Vigor { get; init; } = [];
    /// <summary>Creatures that assign combat damage, whether or not it's prevented (<see cref="GameCard.Masked"/>).</summary>
    public HashSet<int> Assigning { get; init; } = [];
}

public static class Combat
{

    /// <summary>The combat as it stands, or null when nobody attacks (or damage was already dealt this turn).</summary>
    /// <param name="turnedUp">Creatures turned face up by this combat damage (<see cref="GameCard.Masked"/>): whatever they
    /// are now, they had no first or double strike as it began, so they strike once, with the others.</param>
    public static CombatPlan? Plan(GameState g, IReadOnlySet<int>? turnedUp = null)
    {
        if (g.CombatDoneTurn == g.Turn) return null;
        bool Has(GameCard c, string keyword) => Rules.HasKeyword(g, c, keyword);
        bool Late(GameCard c) => turnedUp?.Contains(c.CardId) == true;
        bool FirstStrike(GameCard c) => !Late(c) && (Has(c, "first") || Has(c, "double"));
        bool RegularStrike(GameCard c) => Late(c) || !Has(c, "first") || Has(c, "double");
        var active = g.Player(g.ActiveSeat);
        var attackers = active.Battlefield.Where(c => c.InCombat && Rules.IsCreature(c)).OrderBy(c => c.X).ToList();
        if (attackers.Count == 0) return null;
        var controllerOf = g.Players.SelectMany(p => p.Battlefield.Select(c => (c.CardId, p))).ToDictionary(x => x.CardId, x => x.p);
        var others = g.Players.Where(p => p.Seat != active.Seat).SelectMany(p => p.Battlefield)
            .Where(c => c.InCombat && c.Blocking != null && Rules.IsCreature(c)).OrderBy(c => c.X).ToList();
        var attacks = attackers.Select(a => (A: a, B: others.Where(b => b.Blocking == a.CardId).ToList())).ToList();
        // Ruxa: "you may have that creature assign its combat damage as though it weren't blocked": yes unless declined.
        var canUnblock = attacks.Where(x => x.B.Count > 0 && Rules.AssignsAsUnblocked(g, active, x.A)).Select(x => x.A.CardId).ToHashSet();
        bool AsUnblocked(GameCard a) => canUnblock.Contains(a.CardId) && a.KeepBlockedTurn != g.Turn;
        // Its blockers all left the battlefield (killed by a trick, sacrificed): still blocked, so only trample gets through.
        bool LeftBlocked(GameCard a) => a.BlockedTurn == g.Turn && a.BlockedBy.Any(id => g.TryFind(id) is not { Zone: Zone.Battlefield });

        var damage = new Dictionary<int, int>();
        var deathtouched = new HashSet<int>();
        var dies = new HashSet<int>();
        var players = new Dictionary<int, int>();
        var gain = new Dictionary<int, int>();
        var commander = new List<(int, int, int)>();
        // Moment's Peace: no combat damage at all this turn; Arachnogenesis: none from non-Spiders.
        // Infect: -1/-1 counters from the first-strike damage make the creature hit back for less.
        var minus = new Dictionary<int, int>();
        var minusBefore = new Dictionary<int, int>();
        var lifeBefore = g.Players.ToDictionary(p => p.Seat, p => p.Life);
        var poison = new Dictionary<int, int>();
        var preventedAmount = new Dictionary<int, int>();
        int Power(GameCard c) => Rules.Fogged(g, c, true) || Rules.NoCombatDamage(c) ? 0
            : Math.Max(0, (Rules.Power(g, controllerOf[c.CardId], c) ?? 0) - minusBefore.GetValueOrDefault(c.CardId));
        int LeftToKill(GameCard c) => Math.Max(0, (Rules.Toughness(g, controllerOf[c.CardId], c, true) ?? 0) - damage.GetValueOrDefault(c.CardId));
        var prevented = new Dictionary<int, int>();
        var hits = new List<(int, int)>();
        var playerHits = new List<(int, int)>();
        var dealt = new List<(int, int?, int, int)>();
        var vigor = new Dictionary<int, (int N, int Vigor)>();
        var assigning = new HashSet<int>();
        void Assigns(GameCard c) { if (Rules.Power(g, controllerOf[c.CardId], c) - minusBefore.GetValueOrDefault(c.CardId) > 0) assigning.Add(c.CardId); }
        void Hit(GameCard source, GameCard to, int n)
        {
            if (n <= 0) return;
            // Questing Beast: its controller's creatures' combat damage can't be prevented (a shield counter still stops it).
            var sure = Rules.Unpreventable(g, source, true);
            // Protection from it: prevented, as if it never hit.
            if (!sure && (Rules.ProtectedFrom(g, to, source) != null || Rules.NoCombatDamage(to))) return;
            hits.Add((source.CardId, to.CardId));
            // Unbreathing Horde: no damage, a +1/+1 counter comes off instead (when it is dealt).
            if (to.Counters.GetValueOrDefault("shield") > 0 || !sure && Rules.PreventsDamage(to))
            {
                prevented[to.CardId] = prevented.GetValueOrDefault(to.CardId) + 1;
                preventedAmount[to.CardId] = preventedAmount.GetValueOrDefault(to.CardId) + n;
                return;
            }
            // Vigor: prevented, that many +1/+1 counters instead.
            if (!sure && Rules.VigorFor(g, to) is { } vg)
            {
                vigor[to.CardId] = (vigor.GetValueOrDefault(to.CardId).N + n, vg.CardId);
                return;
            }
            var hurt = n;
            if (Has(source, "infect"))
            {
                hurt = Rules.MinusCountersMade(g, to, n, controllerOf[source.CardId].Seat);
                if (hurt > 0) minus[to.CardId] = minus.GetValueOrDefault(to.CardId) + hurt;
            }
            if (hurt > 0) damage[to.CardId] = damage.GetValueOrDefault(to.CardId) + hurt;
            dealt.Add((source.CardId, to.CardId, 0, n));
            if (Has(source, "deathtouch")) deathtouched.Add(to.CardId);
            if (Has(source, "lifelink")) gain[controllerOf[source.CardId].Seat] = gain.GetValueOrDefault(controllerOf[source.CardId].Seat) + n;
        }
        var walkerDamage = new Dictionary<int, int>();
        var walkerHits = new List<(int, int)>();
        void HitWalker(GameCard source, GameCard walker, int seat, int n)
        {
            if (n <= 0 || !Rules.Unpreventable(g, source, true) && Rules.ProtectedFrom(g, walker, source) != null) return;
            walkerHits.Add((source.CardId, seat));
            walkerDamage[walker.CardId] = walkerDamage.GetValueOrDefault(walker.CardId) + n;
            dealt.Add((source.CardId, walker.CardId, seat, n));
            if (Has(source, "lifelink")) gain[active.Seat] = gain.GetValueOrDefault(active.Seat) + n;
            if (walkerDamage[walker.CardId] >= walker.Counters.GetValueOrDefault("loyalty")) dies.Add(walker.CardId);
        }
        // Unblocked (or trampling over): the planeswalker it attacks, or the player. A planeswalker that left takes nothing.
        void HitDefender(GameCard a, int n)
        {
            if (a.AttackTarget is not { } t) return;
            if (Rules.AttackedWalker(g, a) is { } w) HitWalker(a, w, t, n);
            else if (a.AttackWalker == null) HitPlayer(a, t, n);
        }
        void HitPlayer(GameCard source, int seat, int n)
        {
            if (n <= 0) return;
            // Druid's Deliverance: "Prevent all combat damage that would be dealt to you this turn".
            if (g.PlayerFogTurn.GetValueOrDefault(seat) == g.Turn && !Rules.Unpreventable(g, source, true)) return;
            playerHits.Add((source.CardId, seat));
            var to = Rules.PoisonsPlayer(g, source, g.Player(seat), lifeBefore[seat]) ? poison : players;
            to[seat] = to.GetValueOrDefault(seat) + n;
            dealt.Add((source.CardId, null, seat, n));
            if (Has(source, "lifelink")) gain[active.Seat] = gain.GetValueOrDefault(active.Seat) + n;
            if (source.IsCommander) commander.Add((seat, source.CardId, n));
        }

        foreach (var first in new[] { true, false })
        {
            minusBefore = new(minus);
            foreach (var p in g.Players) lifeBefore[p.Seat] = p.Life - players.GetValueOrDefault(p.Seat);
            bool Deals(GameCard c) => !dies.Contains(c.CardId) && (first ? FirstStrike(c) : RegularStrike(c));
            foreach (var (a, blockers) in attacks)
            {
                if (Deals(a))
                {
                    var left = Power(a);
                    var alive = blockers.Where(b => !dies.Contains(b.CardId)).ToList();
                    var free = blockers.Count == 0 && !LeftBlocked(a) || AsUnblocked(a);
                    if (!free && alive.Count > 0 || (free || Has(a, "trample")) && a.AttackTarget != null && (a.AttackWalker == null || Rules.AttackedWalker(g, a) != null)) Assigns(a);
                    // Ruxa: creatures with no abilities assign their damage as though they weren't blocked.
                    if (free) HitDefender(a, left);
                    else if (alive.Count == 0)
                    {
                        if (Has(a, "trample")) HitDefender(a, left);
                    }
                    else
                    {
                        // Lethal damage to each blocker in order; what's left goes to the last one, or tramples over.
                        for (var i = 0; i < alive.Count && left > 0; i++)
                        {
                            var b = alive[i];
                            var lethal = Has(a, "deathtouch") ? Math.Min(1, LeftToKill(b)) : LeftToKill(b);
                            var last = i == alive.Count - 1;
                            var give = last && !Has(a, "trample") ? left : Math.Min(left, lethal);
                            Hit(a, b, give);
                            left -= give;
                        }
                        if (left > 0 && Has(a, "trample")) HitDefender(a, left);
                    }
                }
                foreach (var b in blockers.Where(Deals))
                {
                    Assigns(b);
                    Hit(b, a, Power(b));
                }
            }
            // Deaths after each damage step: first strikers kill before the others hit back.
            foreach (var id in damage.Keys.Union(deathtouched).ToList())
            {
                var n = damage.GetValueOrDefault(id);
                var c = g.TryFind(id)!.Value.Card;
                if (dies.Contains(id)) continue;
                // No toughness left: indestructible doesn't help.
                if (minus.TryGetValue(id, out var less) && less >= (Rules.Toughness(g, controllerOf[id], c, false) ?? int.MaxValue)) dies.Add(id);
                if (Has(c, "indestructible")) continue;
                if (n > 0 && n >= (Rules.Toughness(g, controllerOf[id], c, true) ?? int.MaxValue) || deathtouched.Contains(id)) dies.Add(id);
            }
        }
        // Menace: blocked by one creature only can't be; blocks go on one at a time, so it's checked here, not on the drop.
        var problems = attacks.Where(x => x.B.Count == 1 && Has(x.A, "menace"))
            .Select(x => Strings.Get("error.combat.menace", new { card = x.A.FaceDown ? Strings.Get("card.aFaceDown") : x.A.Id.Name, blocker = x.B[0].Id.Name }))
            .ToArray();
        return new CombatPlan(attacks.Select(x => new CombatAttack(x.A.CardId, x.A.AttackTarget, x.B.Select(b => b.CardId).ToArray(),
                canUnblock.Contains(x.A.CardId), AsUnblocked(x.A), Rules.AttackedWalker(g, x.A)?.CardId,
                x.A.AttackWalker != null && Rules.AttackedWalker(g, x.A) == null)).ToArray(),
            damage, dies, players, gain, commander, problems)
            { Minus = minus, PlayerPoison = poison, PreventedAmount = preventedAmount, Prevented = prevented, Hits = hits, PlayerHits = playerHits, Dealt = dealt, WalkerDamage = walkerDamage, WalkerHits = walkerHits, Vigor = vigor, Assigning = assigning };
    }
}

/// <summary>Deal combat damage as <see cref="Combat.Plan"/> works it out: creatures get the damage (and the ones it
/// kills die), players lose life, lifelink gains, commander damage is counted. Once per turn.</summary>
public record CombatDamageAction : GameAction
{
    public override string Apply(GameState g)
    {
        if (Seat != g.ActiveSeat) throw new GameRuleException(Strings.Get("error.combat.notYourTurn"));
        var plan = Combat.Plan(g) ?? throw new GameRuleException(Strings.Get("error.combat.none"));
        if (plan.Problems.Length > 0) throw new GameRuleException(plan.Problems[0]);
        // Masked creatures that would assign damage or be dealt some are turned face up first; what they are then may
        // change who else is dealt damage.
        var turnedUp = new HashSet<int>();
        while (g.Players.SelectMany(p => p.Battlefield).Where(c => c is { Masked: true, FaceDown: true }
                   && (plan.Assigning.Contains(c.CardId) || plan.Damage.ContainsKey(c.CardId) || plan.Dealt.Any(d => d.Card == c.CardId))).ToList() is { Count: > 0 } masked)
        {
            foreach (var c in masked)
            {
                Rules.Unmask(g, c);
                turnedUp.Add(c.CardId);
            }
            if (Combat.Plan(g, turnedUp) is not { } again) break;
            plan = again;
        }
        Rules.ToPhase(g, TurnPhase.Combat);
        g.CombatDoneTurn = g.Turn;
        // Face-down creatures that die are face up by the time their damage is looked at: they dealt it with no abilities.
        var faceDown = g.Players.SelectMany(p => p.Battlefield).Where(c => c.FaceDown).ToList();
        foreach (var (id, n) in plan.Damage)
            if (g.TryFind(id) is { Zone: Zone.Battlefield } f)
            {
                var minus = plan.Minus.GetValueOrDefault(id);
                if (n > minus) f.Card.Boosts.Add(new Boost(0, minus - n, null, Damage: true));
                if (minus > 0) new CounterAction(id, "-1/-1", minus) { Seat = Seat }.Apply(g);
            }
        foreach (var (src, to) in plan.Hits)
            if (g.TryFind(src) is { } s && g.TryFind(to) is { } t) Rules.DamagedBy(g, t.Card, s.Card);
        foreach (var (id, n) in plan.Prevented)
            for (var k = 0; k < n; k++)
                if (g.TryFind(id) is { Zone: Zone.Battlefield } f) Rules.PreventDamage(g, f.Card, amount: k == 0 ? plan.PreventedAmount.GetValueOrDefault(id) : 0);
        foreach (var (id, (n, vg)) in plan.Vigor)
            if (g.TryFind(id) is { Zone: Zone.Battlefield } f && g.TryFind(vg) is { } v) Rules.VigorCounters(g, v.Card, f.Card, n);
        var parts = new List<string>();
        foreach (var (id, n) in plan.WalkerDamage)
            if (g.TryFind(id) is { Zone: Zone.Battlefield } f)
            {
                Rules.LoseLoyalty(f.Card, n);
                parts.Add(Strings.Get("log.combat.walkerTook", new { card = f.Card.Id.Name, n }));
            }
        // Also puts planeswalkers out of loyalty into the graveyard.
        Rules.CheckDeaths(g, plan.Prevented.Keys);
        var died = new List<string>();
        foreach (var id in plan.Dies)
            // Out of toughness (infect): not destroyed, so nothing replaces it.
            if (g.TryFind(id) is { Zone: Zone.Battlefield } f && (plan.Minus.ContainsKey(id) && Rules.Toughness(g, f.Player, f.Card, false) <= 0
                    || !Rules.UmbraArmor(g, f.Card) && !Rules.Regenerated(g, f.Card)))
            {
                died.Add(f.Card.Id.Name);
                new MoveAction(id, Zone.Graveyard) { Seat = f.Player.Seat }.Apply(g);
            }
        foreach (var (seat, n) in plan.PlayerDamage)
        {
            g.Player(seat).Life -= n;
            parts.Add(Strings.Get("log.combat.took", new { player = g.Name(seat), n }));
        }
        foreach (var (seat, n) in plan.PlayerPoison)
            if (Rules.AddPlayerCounters(g, g.Player(seat), "poison", n))
                parts.Add(Strings.Get("log.combat.poisoned", new { player = g.Name(seat), n }));
        foreach (var hurt in plan.PlayerHits.Select(h => h.Seat).Where(s => s != Seat).Distinct())
            Rules.CombatDamagedPlayer(g, Seat, hurt, plan.PlayerHits.Where(h => h.Seat == hurt)
                .Select(h => g.TryFind(h.Source)?.Card ?? g.GoneTokens.GetValueOrDefault(h.Source)).OfType<GameCard>().ToList());
        foreach (var (src, seat) in plan.PlayerHits.Distinct())
            if (g.TryFind(src) is { Zone: Zone.Battlefield } s)
            {
                // Poisonous N (Virulent Sliver): "that player gets N poison counters".
                if (Rules.KeywordAmount(g, s.Card, "poisonous") is > 0 and var poison && Rules.AddPlayerCounters(g, g.Player(seat), "poison", poison))
                    parts.Add(Strings.Get("log.rules.poisonous", new { card = s.Card.Id.Name, player = g.Name(seat), n = poison }));
                Rules.DealtCombatDamage(g, s.Card, s.Player, seat, plan.Dealt.Where(d => d.Source == src && d.Card == null && d.Seat == seat).Sum(d => d.N));
            }
        // "Whenever this creature deals combat damage to a player or planeswalker": once, when it hit only planeswalkers.
        foreach (var (src, seat) in plan.WalkerHits.Where(h => !plan.PlayerHits.Any(p => p.Source == h.Source)).DistinctBy(h => h.Source))
            if (g.TryFind(src) is { Zone: Zone.Battlefield } s)
                Rules.DealtCombatDamageToWalker(g, s.Card, s.Player, seat);
        // Decayed: "When it attacks, sacrifice it at end of combat."
        foreach (var c in g.Player(Seat).Battlefield.Where(c => c.InCombat && c.Blocking == null && Rules.HasKeyword(g, c, "decayed")).ToList())
        {
            Rules.Sacrifice(g, Seat, c);
            parts.Add(Strings.Get("log.rules.decayed", new { card = c.Id.Name }));
        }
        Rules.TurnEvent(g, TriggerEvent.EndCombat, Seat);
        foreach (var (seat, n) in plan.LifeGain)
        {
            Rules.GainLife(g, seat, n);
            parts.Add(Strings.Get("log.combat.gained", new { player = g.Name(seat), n }));
        }
        foreach (var (seat, cmd, n) in plan.CommanderDamage)
        {
            g.Player(seat).CommanderDamage[cmd] = g.Player(seat).CommanderDamage.GetValueOrDefault(cmd) + n;
            if (g.TryFind(cmd) is { Card.Owner: var owner } && owner != seat) g.Player(owner).Stats.CommanderDamage += n;
        }
        foreach (var (src, to, seat, n) in plan.Dealt)
            if (to == null && g.TryFind(src) is { } hitter && hitter.Player.Seat != seat) hitter.Player.Stats.Dealt(n);
        foreach (var c in faceDown) c.LeftFaceDown = !c.FaceDown;
        foreach (var (src, to, seat, n) in plan.Dealt)
            if (g.TryFind(src) is { } s)
                Rules.Damaged(g, s.Card, to is { } t && g.TryFind(t) is { } tf ? tf.Card : null, seat, n, true);
        foreach (var c in faceDown) c.LeftFaceDown = false;
        if (died.Count > 0) parts.Add(Strings.Get("log.combat.died", new { cards = string.Join(Strings.Get("list.comma"), died) }));
        return Strings.Get("log.combat.dealt", new { player = g.Name(Seat), what = parts.Count > 0 ? string.Join(Strings.Get("list.comma"), parts) : Strings.Get("log.combat.nothing") });
    }
}

/// <summary>Ruxa: whether a blocked creature with no abilities assigns its combat damage as though it weren't blocked
/// (the default) or to its blockers, for this turn's combat.</summary>
public record UnblockedDamageAction(int CardId, bool AsUnblocked) : GameAction
{
    public override string Apply(GameState g)
    {
        var (controller, zone, card) = g.Find(CardId);
        if (zone != Zone.Battlefield || controller.Seat != g.ActiveSeat || !card.InCombat || !Rules.AssignsAsUnblocked(g, controller, card))
            throw new GameRuleException(Strings.Get("error.combat.cantUnblock", new { card = card.Id.Name }));
        card.KeepBlockedTurn = AsUnblocked ? 0 : g.Turn;
        return Strings.Get(AsUnblocked ? "log.combat.asUnblocked" : "log.combat.keepBlocked", new { card = card.Id.Name });
    }

    public override GameAction? Merge(GameAction next) => next is UnblockedDamageAction u && u.CardId == CardId ? u : null;
}
