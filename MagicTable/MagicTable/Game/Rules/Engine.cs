using System.Text.RegularExpressions;

namespace MagicTable.Game;

/// <summary>A triggered ability (or a cast spell) waiting for its controller to resolve it on their phone, with the
/// targets it needs, or skip it. Kept with the card's info, so it still works after the card has left.</summary>
/// <param name="EventCardId">The card whose entering/dying/attacking set it off ("it").</param>
/// <param name="X">A spell's X.</param>
/// <param name="Custom">An ability made by another effect (each player sacrificing a creature), instead of the card's.</param>
/// <param name="EventSeat">The player whose turn / step set it off ("that player": Keeper of the Accord).</param>
public sealed record PendingTrigger(int Id, int Seat, int SourceCardId, string Name, CardInfo Info, int Ability, int? EventCardId,
    int X = 0, Ability? Custom = null, int? EventSeat = null)
{
    /// <summary>The turn it triggered in: an end step trigger is resolved after the turn has passed, and its "this
    /// turn" condition (checked as it triggered) is about that turn.</summary>
    public int Turn { get; init; }

    /// <summary>Imp's Mischief: another player picks its targets (and resolves it); it stays <see cref="Seat"/>'s.</summary>
    public int? Chooser { get; init; }

    public Ability Of => Custom ?? Info.Abilities[Ability];
}

/// <summary>A choice as shown on a phone: what to pick, and the cards or players it can be.</summary>
public record ChoiceView(string Kind, string Prompt, int Min, int Max, OptionView[] Options);

/// <param name="Id">CardId, or -SeatIndex for a player.</param>
public record OptionView(int Id, string Label);

/// <summary>An activated ability as shown on the phone. <see cref="Blocked"/>: why it can't be used right now.</summary>
public record AbilityView(int Index, string Text, bool Supported, bool FromHand, string? Blocked, ChoiceView[] Choices);

/// <summary>
/// Runs what cards say (see Rules/Parser.cs): queues triggers when cards enter, die, attack, at upkeep and end step;
/// resolves them and activated abilities with the choices made on the phone; lords' +N/+N; creatures dying from
/// damage or −N/−N. Called from the actions, so it is replayed like everything else.
/// </summary>
public static class Rules
{
    /// <summary>A card's abilities; Havengul Lich's include the activated abilities it has borrowed this turn (after its own).</summary>
    public static Ability[] Abilities(GameCard c) => c.FaceDown || c.Transformed ? []
        : c.Borrowed is { } b ? [..c.Info.Abilities, ..b.Abilities.Where(a => a is { Kind: AbilityKind.Activated, FromHand: false, FromGraveyard: false })]
        : c.Info.Abilities;

    // ---- Types ----

    /// <summary>"They're black Zombies in addition to their other colors and types".</summary>
    public static void AddTypes(GameState g, GameCard c, string types, string colors)
    {
        if (g.TryFind(c.CardId) is not { Zone: Zone.Battlefield }) return;
        if (types != "" && !HasSubtype(c, types.Trim())) c.ExtraTypes += (c.Type.Contains('—') ? " " : " — ") + types.Trim();
        foreach (var col in colors) if (!(c.Info.Colors ?? "").Contains(col) && !c.ExtraColors.Contains(col)) c.ExtraColors += col;
    }

    public static bool HasSubtype(GameCard c, string type) =>
        !c.FaceDown && c.Type.IndexOf('—') is var dash and >= 0 && c.Type[(dash + 1)..].Split(" // ")[0].Split(' ').Contains(type);

    /// <summary>Creature types to choose from ("Choose a creature type"): those of the cards in the game the chooser can
    /// see, the ones on their battlefield first.</summary>
    public static List<string> CreatureTypes(GameState g, int seat)
    {
        var me = g.Player(seat);
        var counts = new Dictionary<string, int>();
        foreach (var c in g.Players.SelectMany(p => p.Battlefield.Concat(p.Graveyard).Concat(p.Command).Concat(p.Exile)).Concat(me.Hand).Concat(me.Library))
        {
            if (c.FaceDown || !Regex.IsMatch(c.Type.Split(" // ")[0], @"\b(Creature|Kindred|Tribal)\b") || c.Type.IndexOf('—') is not (var dash and >= 0)) continue;
            foreach (var w in c.Type[(dash + 1)..].Split(" // ")[0].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                counts[w] = counts.GetValueOrDefault(w) + (me.Battlefield.Contains(c) ? 1000 : 1);
        }
        return counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Select(kv => kv.Key).ToList();
    }

    /// <summary>A creature type's choice id: the same in every game and every replay.</summary>
    public static int CreatureTypeId(string type)
    {
        var h = 2166136261u;
        foreach (var ch in type) { h ^= ch; h *= 16777619; }
        return (int)(h % 1_000_000_000) + 1;
    }

    public static string? CreatureTypeName(GameState g, int seat, int id) => CreatureTypes(g, seat).FirstOrDefault(t => CreatureTypeId(t) == id);

    // ---- Graveyards ----

    /// <summary>What lets <paramref name="seat"/> cast <paramref name="card"/> from a graveyard now (not flashback): its
    /// name, or null. Havengul Lich (that card, this turn), Liliana ("Zombie spells ... this turn"), Gisa and Geralf
    /// (once during each of your turns). <paramref name="use"/>: it is being cast: Gisa's once is used up, the Lich
    /// gets the card's abilities.</summary>
    public static string? GraveyardCastSource(GameState g, int seat, GameCard card, bool use)
    {
        if (g.TryFind(card.CardId) is not { Zone: Zone.Graveyard } f) return null;
        var p = g.Player(seat);
        if (card.GraveyardCastTurn == g.Turn && card.GraveyardCastSeat == seat)
        {
            var by = card.GraveyardCastBy is { } bid ? g.TryFind(bid) : null;
            if (use && card.GraveyardCastLends && by is { Zone: Zone.Battlefield } lich)
            {
                lich.Card.Borrowed = card.Info;
                lich.Card.BorrowedTurn = g.Turn;
                g.Notes.Add(Strings.Get("log.rules.borrowed", new { card = lich.Card.Id.Name, from = card.Id.Name }));
            }
            return by?.Card.Id.Name ?? card.Id.Name;
        }
        if (f.Player.Seat != seat) return null;
        foreach (var (filter, turn, source) in p.GraveyardCasts)
            if (turn == g.Turn && filter.Matches(card.Info, false)) return source;
        if (g.ActiveSeat != seat) return null;
        foreach (var s in p.Battlefield)
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<GraveyardCastStaticEffect>())
        {
            if (!e.Filter.Matches(card.Info, false) || s.OnceTurns.GetValueOrDefault(-1) == g.Turn) continue;
            if (use) s.OnceTurns[-1] = g.Turn;
            return s.Id.Name;
        }
        return null;
    }

    // ---- Damage ----

    /// <summary>Unbreathing Horde: damage to it is prevented and a +1/+1 counter comes off instead. True if so.</summary>
    public static bool PreventDamage(GameState g, GameCard c)
    {
        if (Shielded(g, c)) return true;
        if (!Abilities(c).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<PreventDamageEffect>().Any()) return false;
        if (c.Counters.GetValueOrDefault("+1/+1") > 0 && g.TryFind(c.CardId) is { Zone: Zone.Battlefield } f)
            new CounterAction(c.CardId, "+1/+1", -1) { Seat = f.Player.Seat }.Apply(g);
        g.Notes.Add(Strings.Get("log.rules.prevented", new { card = c.Id.Name }));
        return true;
    }

    public static bool PreventsDamage(GameCard c) => c.Counters.GetValueOrDefault("shield") > 0 ||
        Abilities(c).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<PreventDamageEffect>().Any();

    private static IEnumerable<T> StaticsOf<T>(GamePlayer p) where T : Effect =>
        p.Battlefield.Where(c => !c.FaceDown).SelectMany(c => Abilities(c).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects)).OfType<T>();

    /// <summary>Life gained by an effect or lifelink: Tainted Remedy turns an opponent's gain into a loss; "Whenever
    /// you gain life" (Vito) triggers. Returns the change.</summary>
    public static int GainLife(GameState g, int seat, int n)
    {
        if (n <= 0) return 0;
        var p = g.Player(seat);
        if (g.Players.Any(o => o.Seat != seat && StaticsOf<TaintedRemedyEffect>(o).Any()))
        {
            p.Life -= n;
            g.Notes.Add(Strings.Get("log.rules.remedy", new { player = p.Name, n }));
            return -n;
        }
        p.Life += n;
        foreach (var c in p.Battlefield.ToList())
        {
            var abilities = Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.LifeGained }) Queue(g, seat, c, i, null, n);
        }
        return n;
    }

    /// <summary>Sengir Vampire: <paramref name="by"/> dealt damage to <paramref name="c"/> this turn.</summary>
    public static void DamagedBy(GameState g, GameCard c, GameCard by)
    {
        if (!IsCreature(by)) return;
        if (c.DamagedByTurn != g.Turn) (c.DamagedBy, c.DamagedByTurn) = ([], g.Turn);
        c.DamagedBy.Add(by.CardId);
    }

    /// <summary>A creature dealt combat damage to a player (Rogue's Gloves, Hypnotic Specter).</summary>
    public static void DealtCombatDamage(GameState g, GameCard card, GamePlayer controller, int toSeat) =>
        Fire(g, TriggerEvent.DealsCombatDamage, card, controller, toSeat);

    /// <summary>Damage an ability of <paramref name="source"/> dealt to a player (not combat damage): "Whenever this
    /// creature deals damage to an opponent" (Hypnotic Specter). Combat damage goes through <see cref="DealtCombatDamage"/>.</summary>
    public static void DealtDamage(GameState g, GameCard source, int toSeat)
    {
        if (source.FaceDown || g.TryFind(source.CardId) is not { Zone: Zone.Battlefield } f) return;
        var own = source.Info.Abilities;
        for (var i = 0; i < own.Length; i++)
            if (own[i].Trigger is { Event: TriggerEvent.DealsCombatDamage, Self: true, AnyDamage: true } t && !(t.ToOpponent && toSeat == f.Player.Seat) && ModeOk(source, own[i]))
                Queue(g, f.Player.Seat, source, i, source.CardId, eventSeat: toSeat);
    }

    /// <summary>The draw step of <paramref name="seat"/>'s turn (Teferi's Puzzle Box): after the turn's draw, done by
    /// hand, or as the turn starts when there's nothing to draw. Not at all when the player skips it (Wild Wasteland).</summary>
    public static void DrawStep(GameState g, int seat)
    {
        var p = g.Player(seat);
        if (p.DrawStepTurn == g.Turn || SkipsDraw(p)) return;
        p.DrawStepTurn = g.Turn;
        TurnEvent(g, TriggerEvent.DrawStep, seat);
    }

    /// <summary>"Skip your draw step" (Wild Wasteland).</summary>
    public static bool SkipsDraw(GamePlayer p) =>
        p.Battlefield.Any(c => Abilities(c).Any(a => a.Kind == AbilityKind.Static && a.Effects.OfType<SkipDrawEffect>().Any()));

    /// <summary>Ruxa: damage assigned as though it weren't blocked.</summary>
    public static bool AssignsAsUnblocked(GameState g, GamePlayer controller, GameCard c) =>
        StaticsOf<UnblockedDamageEffect>(controller).Any(e => e.Filter.Matches(c));

    /// <summary>Chromatic Orrery: mana spent as though it were any color: colored symbols are paid like generic.</summary>
    public static ManaPayment.Cost AnyColor(GameState g, GamePlayer p, ManaPayment.Cost cost) =>
        StaticsOf<AnyColorSpendEffect>(p).Any() && cost.Pips.Length > 0
            ? cost with { Generic = cost.Generic + cost.Pips.Length, Pips = [] }
            : cost;

    /// <summary>Generic mana a spell costs less: Foundry Inspector, Cloud Key, affinity for artifacts (its own or
    /// Mycosynth Golem's).</summary>
    public static int CostReduction(GameState g, GamePlayer p, GameCard card)
    {
        var n = 0;
        foreach (var s in p.Battlefield.Where(c => !c.FaceDown))
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<CostReduceEffect>())
        {
            var f = e.ChosenType ? s.ChosenMode is { } t ? CardFilter.Parse(t) : null : e.Filter;
            if (f != null && f.Matches(card.Info, false)) n += e.N;
        }
        if (card.Info.Keywords.Contains("affinity") || StaticsOf<AffinityGrantEffect>(p).Any(e => e.Filter.Matches(card.Info, false)))
            n += p.Battlefield.Count(c => c.Type.Contains("Artifact"));
        return n;
    }

    /// <summary>Darksteel Monolith that can make this spell free now, if any.</summary>
    public static GameCard? FreeCastBy(GameState g, GamePlayer p, GameCard card, Zone zone) =>
        zone == Zone.Hand && (card.Info.Colors ?? "x") == "" && !card.Info.FrontType.Contains("Land")
            ? p.Battlefield.FirstOrDefault(s => s.FreeCastTurn != g.Turn && Abilities(s).Any(a => a.Kind == AbilityKind.Static && a.Effects.Any(e => e is FreeColorlessEffect)))
            : null;

    /// <summary>Ward of Bones: why <paramref name="p"/> can't cast (or play) <paramref name="card"/>, or null.</summary>
    public static string? WardOfBones(GameState g, GamePlayer p, GameCard card)
    {
        foreach (var o in g.Players.Where(o => o != p && StaticsOf<WardOfBonesEffect>(o).Any()))
            foreach (var type in new[] { "Creature", "Artifact", "Enchantment", "Land" })
                if (card.Info.FrontType.Contains(type) && p.Battlefield.Count(c => c.Type.Contains(type)) > o.Battlefield.Count(c => c.Type.Contains(type)))
                    return Strings.Get("error.cast.wardOfBones", new { card = card.Id.Name, type = type.ToLowerInvariant(), player = o.Name });
        return null;
    }

    /// <summary>A shield counter: "If it would be dealt damage or destroyed, remove a shield counter from it instead." True if so.</summary>
    public static bool Shielded(GameState g, GameCard c)
    {
        if (c.Counters.GetValueOrDefault("shield") <= 0 || g.TryFind(c.CardId) is not { Zone: Zone.Battlefield } f) return false;
        new CounterAction(c.CardId, "shield", -1) { Seat = f.Player.Seat }.Apply(g);
        g.Notes.Add(Strings.Get("log.rules.shield", new { card = c.Id.Name }));
        return true;
    }

    /// <summary>Put onto the front line, attacking whom the controller's other attackers attack (Caesar's Soldiers,
    /// Paladin Elizabeth Taggerdy). Not "declared" as attackers: no attack triggers.</summary>
    public static void PutAttacking(GameState g, GamePlayer p, IEnumerable<GameCard> cards)
    {
        var target = p.Battlefield.Where(c => c.InCombat && c.Blocking == null && c.AttackTarget != null).Select(c => c.AttackTarget).FirstOrDefault();
        var i = 0;
        foreach (var c in cards)
        {
            if (g.TryFind(c.CardId) is not { Zone: Zone.Battlefield }) continue;
            c.Tapped = true;
            c.Docked = false;
            c.AttachedTo = null;
            (c.X, c.Y) = (Math.Clamp(0.08 + 0.09 * i++, 0, 0.95), GameState.CombatLine * 0.5);
            c.AttackTarget = target;
            g.BringToFront(c);
        }
    }

    /// <summary>Gain control of <paramref name="c"/>: while <paramref name="whileSource"/> stays (Kellogg), or until
    /// end of turn (null).</summary>
    public static void TakeControl(GameState g, int seat, GameCard c, int? whileSource)
    {
        if (g.TryFind(c.CardId) is not { Zone: Zone.Battlefield } f) return;
        var from = f.Player.Seat;
        if (from != seat) new MoveAction(c.CardId, Zone.Battlefield, seat) { Seat = seat }.Apply(g);
        c.ControlReturnSeat = c.ControlReturnSeat != 0 ? c.ControlReturnSeat : from;
        if (whileSource != null) c.ControlUntilGone = whileSource;
        else c.ControlUntilTurn = g.Turn;
        g.Notes.Add(Strings.Get("log.rules.gainedControl", new { player = g.Name(seat), card = c.Id.Name }));
    }

    /// <summary>Control taken "for as long as you control Kellogg": back when <paramref name="gone"/> isn't under
    /// <paramref name="byWhom"/>'s control any more.</summary>
    public static void ControlEnds(GameState g, int gone, int? byWhom = null)
    {
        foreach (var c in g.Players.SelectMany(p => p.Battlefield).Where(c => c.ControlUntilGone == gone).ToList())
        {
            if (byWhom != null && g.TryFind(c.CardId)?.Player.Seat != byWhom) continue;
            ReturnControl(g, c);
        }
    }

    public static void ReturnControl(GameState g, GameCard c)
    {
        var back = c.ControlReturnSeat;
        (c.ControlUntilGone, c.ControlUntilTurn, c.ControlReturnSeat) = (null, 0, 0);
        if (back == 0 || g.TryFind(c.CardId) is not { Zone: Zone.Battlefield } f || f.Player.Seat == back) return;
        new MoveAction(c.CardId, Zone.Battlefield, back) { Seat = f.Player.Seat }.Apply(g);
        g.Notes.Add(Strings.Get("log.rules.controlBack", new { card = c.Id.Name, player = g.Name(back) }));
    }

    public static bool IsWhose(Whose whose, int seat, int relativeTo) => whose switch
    {
        Whose.You => seat == relativeTo,
        Whose.Opponents => seat != relativeTo,
        _ => true,
    };

    public static bool IsCreature(GameCard c) => c.FaceDown || c.Type.Contains("Creature");

    // ---- Events ----

    /// <summary>A card arrived on the battlefield: "enters tapped", counters it enters with, loyalty, then triggers.</summary>
    public static void Entered(GameState g, GameCard card, GamePlayer controller)
    {
        card.EnteredTurn = g.Turn;
        var landTypes = ManaPayment.AllLandTypes(g);
        foreach (var e in Abilities(card).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects))
        {
            if (e is EntersTappedEffect { RevealFromHand: { } rf })
            {
                if (controller.Hand.FirstOrDefault(rf.Matches) is { } shown)
                    g.Notes.Add(Strings.Get("log.rules.revealedFor", new { card = shown.Id.Name, land = card.Id.Name }));
                else card.Tapped = true;
            }
            else if (e is EntersTappedEffect t)
                card.Tapped |= t.Unless == null || controller.Battlefield.Count(c => c != card && t.Unless.Matches(c, landTypes)) < t.Count;
            if (e is EntersWithCountersEffect w)
            {
                var n = w.XLife ? Math.Max(0, controller.Life) : w.PerKick ? card.Kicked
                    : w.PerOther is { } po ? controller.Battlefield.Count(c => c != card && po.Matches(c)) + (w.AlsoGraveyard ? controller.Graveyard.Count(po.Matches) : 0)
                    : w.N;
                if (n > 0) card.Counters[w.Kind] = card.Counters.GetValueOrDefault(w.Kind) + n;
            }
        }
        if (card.Tapped) g.Notes.Add(Strings.Get("log.rules.enteredTapped", new { card = card.FaceDown ? Strings.Get("card.aFaceDown") : card.Id.Name }));
        if (card.Info.Loyalty is { } loyalty && int.TryParse(loyalty, out var l) && !card.Counters.ContainsKey("loyalty"))
            card.Counters["loyalty"] = l;
        if (IsCreature(card))
        {
            if (controller.EnteredCountTurn != g.Turn) (controller.EnteredCount, controller.EnteredCountTurn) = (0, g.Turn);
            controller.EnteredCount++;
        }
        Fire(g, TriggerEvent.Enters, card, controller);
        Evolve(g, card, controller);
        // Exploit: "When this creature enters, you may sacrifice a creature."
        if (IsCreature(card) && HasKeyword(g, card, "exploit"))
        {
            var sac = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.exploitWhat"), CardFilter.Parse("creature"), Zone.Battlefield, Whose.You, 1, 1);
            Custom(g, controller.Seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.exploit"),
                [new SacrificeEffect(new CardRef(0), StopIfNone: true), new ExploitedEffect()], true, [sac], Optional: true));
        }
        if (card.Type.Contains("Saga")) AddLore(g, card, controller);
    }

    /// <summary>Evolve: a creature entering with greater power or toughness than an evolve creature of the same
    /// controller gives that one a +1/+1 counter. Done straight away (it's never optional).</summary>
    private static void Evolve(GameState g, GameCard card, GamePlayer controller)
    {
        if (!IsCreature(card) || card.FaceDown) return;
        var (p, t) = (Power(g, controller, card) ?? 0, Toughness(g, controller, card, false) ?? 0);
        foreach (var e in controller.Battlefield.Where(c => c != card && IsCreature(c) && !c.FaceDown && c.Info.Keywords.Contains("evolve")).ToList())
        {
            if (p <= (Power(g, controller, e) ?? 0) && t <= (Toughness(g, controller, e, false) ?? 0)) continue;
            new CounterAction(e.CardId, "+1/+1", 1) { Seat = controller.Seat }.Apply(g);
            g.Notes.Add(Strings.Get("log.rules.evolved", new { card = e.Id.Name }));
            CountersPut(g, e, controller);
        }
    }

    /// <summary>+1/+1 counters were put on a card by the rules (Scurry Oak: "Whenever one or more +1/+1 counters are
    /// put on this creature").</summary>
    public static void CountersPut(GameState g, GameCard card, GamePlayer controller) => Fire(g, TriggerEvent.CountersPut, card, controller);

    // ---- Sagas ----

    /// <summary>A lore counter on a Saga (as it enters, and at its controller's upkeep): its chapter triggers.</summary>
    public static void AddLore(GameState g, GameCard saga, GamePlayer controller)
    {
        var n = saga.Counters.GetValueOrDefault("lore") + 1;
        saga.Counters["lore"] = n;
        var abilities = Abilities(saga);
        for (var i = 0; i < abilities.Length; i++)
            if (abilities[i].Trigger is { Event: TriggerEvent.Chapter, Chapters: { } ch } && ch.Contains(n))
                Queue(g, controller.Seat, saga, i, saga.CardId);
        g.Notes.Add(Strings.Get("log.rules.lore", new { card = saga.Id.Name, n }));
        SagaDone(g, saga.CardId);
    }

    private static int LastChapter(GameCard saga) =>
        Abilities(saga).Select(a => a.Trigger?.Chapters?.Max() ?? 0).DefaultIfEmpty(0).Max();

    /// <summary>A Saga with its last chapter reached and nothing of it waiting is sacrificed.</summary>
    private static void SagaDone(GameState g, int sagaId)
    {
        if (g.TryFind(sagaId) is not { Zone: Zone.Battlefield } f || !f.Card.Type.Contains("Saga")) return;
        var last = LastChapter(f.Card);
        if (last == 0 || f.Card.Counters.GetValueOrDefault("lore") < last || g.Pending.Any(p => p.SourceCardId == sagaId)) return;
        Sacrifice(g, f.Player.Seat, f.Card);
        g.Notes.Add(Strings.Get("log.rules.sagaDone", new { card = f.Card.Id.Name }));
    }

    // ---- Crimes ----

    /// <summary>Targeting an opponent, something they control or a card in their graveyard is a crime ("Whenever
    /// you commit a crime", Bandit's Haul).</summary>
    private static void CrimeCheck(GameState g, int seat, Ability ab, int[][] picked)
    {
        var crime = false;
        for (var i = 0; i < ab.Choices.Length && !crime; i++)
        {
            if (!ab.Choices[i].Prompt.Contains("target", StringComparison.OrdinalIgnoreCase)) continue;
            crime = picked[i].Any(id => id < 0 ? -id != seat : g.TryFind(id) is { } f && f.Player.Seat != seat);
        }
        if (!crime) return;
        foreach (var c in g.Player(seat).Battlefield.ToList())
        {
            var abilities = Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.Crime }) Queue(g, seat, c, i, null);
        }
    }

    public static void Died(GameState g, GameCard card, GamePlayer controller)
    {
        if (!IsCreature(card)) { Fire(g, TriggerEvent.LeavesBattlefield, card, controller); return; }
        g.DiedTurn = g.Turn;
        if (controller.DiedCountTurn != g.Turn) (controller.DiedCount, controller.DiedCountTurn) = (0, g.Turn);
        controller.DiedCount++;
        if (controller.DiedTypesTurn != g.Turn) (controller.DiedTypes, controller.DiedTypesTurn) = ([], g.Turn);
        foreach (var t in Subtypes(card)) controller.DiedTypes.Add(t);
        Fire(g, TriggerEvent.Dies, card, controller);
        Fire(g, TriggerEvent.LeavesBattlefield, card, controller);
    }

    /// <summary>Auras attached to <paramref name="host"/> (they go to the graveyard when it leaves). Equipment stays.</summary>
    public static List<GameCard> AurasOn(GameState g, GameCard host) => g.Players.SelectMany(p => p.Battlefield)
        .Where(c => c.AttachedTo == host.CardId && c.Info.FrontType.Contains("Aura")).ToList();

    /// <summary>Animate Dead and the like: its creature is sacrificed when it leaves.</summary>
    public static bool SacrificesHost(GameCard aura) =>
        Abilities(aura).SelectMany(a => a.Effects).OfType<ReanimatedEffect>().Any();

    /// <summary>After <paramref name="gone"/> left the battlefield: its auras go to their owners' graveyards, and an
    /// Animate Dead's creature is sacrificed. Said in the log as notes.</summary>
    public static void AfterLeaving(GameState g, int seat, GameCard gone, List<GameCard> auras, int? sacrificeHost)
    {
        foreach (var a in auras)
            if (g.TryFind(a.CardId) is { Zone: Zone.Battlefield })
            {
                new MoveAction(a.CardId, Zone.Graveyard) { Seat = seat }.Apply(g);
                g.Notes.Add(Strings.Get("log.rules.auraFell", new { card = a.Id.Name, host = gone.Id.Name }));
            }
        if (sacrificeHost is { } id && g.TryFind(id) is { Zone: Zone.Battlefield } host)
        {
            new MoveAction(id, Zone.Graveyard) { Seat = host.Player.Seat }.Apply(g);
            g.Notes.Add(Strings.Get("log.rules.sacrificedHost", new { card = host.Card.Id.Name, source = gone.Id.Name }));
        }
    }

    // ---- Suspend ----

    /// <summary>The start of <paramref name="seat"/>'s upkeep: a time counter comes off each of their suspended
    /// cards; at the last one, casting it free waits as a "Do it".</summary>
    public static void SuspendUpkeep(GameState g, int seat)
    {
        var p = g.Player(seat);
        foreach (var c in p.Exile.Where(c => c.Suspended && c.Counters.GetValueOrDefault("time") > 0).ToList())
        {
            var left = c.Counters["time"] - 1;
            if (left > 0) c.Counters["time"] = left;
            else c.Counters.Remove("time");
            g.Notes.Add(Strings.Get("log.rules.timeCounter", new { card = c.Id.Name, n = left }));
            if (left > 0) continue;
            var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.castSuspended", new { card = c.Id.Name }), [new CastFreeEffect()], true, [], Optional: true);
            g.Pending.Add(new PendingTrigger(g.NextPendingId++, seat, c.CardId, c.Id.Name, c.Info, -1, null, Custom: ab));
            g.Triggered.Add(c.Id.Name);
        }
    }

    // ---- Summoning sickness ----

    /// <summary>A creature that hasn't been under its controller's control since their most recent turn began, and
    /// has no haste: it can't attack or use {T} abilities (mana ones included).</summary>
    public static bool Sick(GameState g, GamePlayer controller, GameCard c) =>
        IsCreature(c) && c.EnteredTurn >= controller.LastTurnStart && !HasHaste(g, controller, c);

    // Lightning Greaves "Equipped creature has shroud and haste"; "Creatures you control have haste".
    private static readonly Regex AttachedHaste = new(@"^(?:Equipped|Enchanted) creature (?:gets [^.]*? and )?has [^.""]*\bhaste\b");
    private static readonly Regex LordHaste = new(@"^(?:Other )?[\w -]*?creatures you control (?:get [^.]*? and )?have [^.""]*\bhaste\b", RegexOptions.IgnoreCase);

    public static bool HasHaste(GameState g, GamePlayer controller, GameCard c)
    {
        if (c.Info.Keywords.Contains("haste") || c.SuspendHaste || c.TempKeywords.Contains("haste") || Granted(g, c, "haste")) return true;
        bool Grants(GameCard s, Regex r) => Abilities(s).Any(a => a.Kind == AbilityKind.Static && r.IsMatch(a.Text));
        return g.Players.SelectMany(p => p.Battlefield).Any(a => a.AttachedTo == c.CardId && Grants(a, AttachedHaste))
               || controller.Battlefield.Any(s => s != c && Grants(s, LordHaste));
    }

    // ---- Keywords ----

    /// <summary>Printed, gained until end of turn, or given by another card ("Rats you control have deathtouch",
    /// "Equipped creature has trample").</summary>
    public static bool HasKeyword(GameState g, GameCard c, string keyword) =>
        !c.FaceDown && (c.Info.Keywords.Contains(keyword) || c.TempKeywords.Contains(keyword) || c.Counters.GetValueOrDefault(keyword) > 0 || Granted(g, c, keyword));

    private static bool Granted(GameState g, GameCard c, string keyword)
    {
        var controller = g.TryFind(c.CardId)?.Player;
        foreach (var p in g.Players)
        foreach (var s in p.Battlefield)
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<GrantKeywordEffect>())
        {
            if (!e.Keywords.Contains(keyword)) continue;
            if (e.Attached ? s.AttachedTo == c.CardId
                    : p == controller && (!e.Other || s != c) && IsCreature(c) && e.Filter?.Matches(c) != false)
                return true;
        }
        return false;
    }

    /// <summary>Why <paramref name="blocker"/> can't block <paramref name="attacker"/>, or null: "can't be blocked this
    /// turn", landwalk (the defender controls that land type), flying (needs flying or reach).</summary>
    public static string? CantBlock(GameState g, GameCard attacker, GameCard blocker, GamePlayer defender)
    {
        var name = attacker.FaceDown ? Strings.Get("card.aFaceDown") : attacker.Id.Name;
        if (attacker.UnblockableTurn == g.Turn) return Strings.Get("error.block.unblockable", new { card = name });
        var landTypes = ManaPayment.AllLandTypes(g);
        foreach (var kw in attacker.FaceDown ? [] : attacker.Info.Keywords.Where(k => k.EndsWith("walk") && k.Length > 4))
        {
            var type = char.ToUpperInvariant(kw[0]) + kw[1..^4];
            if (defender.Battlefield.Any(l => l.Type.Contains("Land") && (l.Type.Contains(type) || landTypes.Contains(type))))
                return Strings.Get("error.block.landwalk", new { card = name, type });
        }
        if (HasKeyword(g, attacker, "flying") && !HasKeyword(g, blocker, "flying") && !HasKeyword(g, blocker, "reach"))
            return Strings.Get("error.block.flying", new { card = name });
        // Skulk: not by creatures with greater power.
        if (HasKeyword(g, attacker, "skulk") && g.TryFind(blocker.CardId) is { } bf && g.TryFind(attacker.CardId) is { } af
            && (Power(g, bf.Player, blocker) ?? 0) > (Power(g, af.Player, attacker) ?? 0))
            return Strings.Get("error.block.skulk", new { card = name });
        // Intimidate: only artifact creatures and creatures that share a color with it.
        if (HasKeyword(g, attacker, "intimidate") && !blocker.Type.Contains("Artifact")
            && !((attacker.Info.Colors ?? "") + attacker.ExtraColors).Any(col => ((blocker.Info.Colors ?? "") + blocker.ExtraColors).Contains(col)))
            return Strings.Get("error.block.intimidate", new { card = name });
        return null;
    }

    /// <summary>Sacrifice: to its owner's graveyard, then "whenever an opponent sacrifices a creature" triggers.</summary>
    public static void Sacrifice(GameState g, int seat, GameCard card)
    {
        var controller = g.Player(seat);
        new MoveAction(card.CardId, Zone.Graveyard) { Seat = seat }.Apply(g);
        Fire(g, TriggerEvent.Sacrificed, card, controller);
    }

    /// <summary>A token was made (Mirkwood Bats: "Whenever you create ... a token").</summary>
    public static void Created(GameState g, GameCard token, GamePlayer controller) => Fire(g, TriggerEvent.Created, token, controller);

    /// <summary>A spell was cast (counted for Fae Offering; "Whenever you cast a creature spell", "Whenever an
    /// opponent casts an instant or sorcery spell").</summary>
    public static void Cast(GameState g, GameCard card, GamePlayer caster)
    {
        if (card.Info.FrontType.Contains("Creature")) caster.CreatureSpellsThisTurn++;
        else caster.OtherSpellsThisTurn++;
        Fire(g, TriggerEvent.Cast, card, caster);
    }

    public static void Left(GameState g, GameCard card, GamePlayer controller) => Fire(g, TriggerEvent.LeavesBattlefield, card, controller);

    public static void Attacked(GameState g, GameCard card, GamePlayer controller)
    {
        // "Whenever you attack": once, with the first attacker.
        if (controller.AttackersThisTurn == 1) TurnEvent(g, TriggerEvent.YouAttack, controller.Seat);
        Fire(g, TriggerEvent.Attacks, card, controller);
        // Enlist: tap a nonattacking creature without summoning sickness to add its power.
        if (HasKeyword(g, card, "enlist"))
        {
            var helper = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.enlistWhat"), CardFilter.Parse("creature"), Zone.Battlefield, Whose.You, 1, 1,
                Other: true, Untapped: true) { Enlistable = true };
            Custom(g, controller.Seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.enlist"), [new EnlistEffect()], true, [helper], Optional: true));
        }
        // Training: "Whenever this creature attacks with another creature with greater power, put a +1/+1 counter on it."
        if (HasKeyword(g, card, "training"))
            Custom(g, controller.Seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.training"), [new TrainingEffect()], true, []), card.CardId);
    }

    /// <summary>A waiting entry that isn't one of the card's printed abilities (exploit, enlist, a vote).</summary>
    public static void Custom(GameState g, int seat, GameCard source, Ability ab, int? eventCard = null, int x = 0)
    {
        g.Pending.Add(new PendingTrigger(g.NextPendingId++, seat, source.CardId, source.Id.Name, source.Info, -1, eventCard, x, Custom: ab) { Turn = g.Turn });
        g.Triggered.Add(source.Id.Name);
    }

    /// <summary>Its creature types and other subtypes ("Human", "Soldier").</summary>
    public static IEnumerable<string> Subtypes(GameCard c) =>
        c.Type.Split('—', 2) is [_, var sub] ? sub.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w != "//") : [];

    /// <summary>A die was rolled by <paramref name="seat"/> (Mr. House: "Whenever you roll a 4 or higher").</summary>
    public static void Rolled(GameState g, int seat, int roll)
    {
        var p = g.Player(seat);
        foreach (var c in p.Battlefield.ToList())
        {
            var abilities = Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.Rolled } t && roll >= t.MinRoll) Queue(g, seat, c, i, null, roll);
        }
    }

    /// <summary>A creature exploited a creature (Colonel Autumn).</summary>
    public static void Exploited(GameState g, GameCard card, GamePlayer controller) => Fire(g, TriggerEvent.Exploits, card, controller);

    /// <summary>Combat damage was dealt to a player by <paramref name="seat"/>'s creatures (Sierra: "Whenever one or
    /// more creatures you control deal combat damage to a player"), once per combat.</summary>
    public static void CombatDamagedPlayer(GameState g, int seat) => TurnEvent(g, TriggerEvent.CombatDamagePlayer, seat);

    /// <summary>Upkeep / end step of <paramref name="activeSeat"/>'s turn.</summary>
    public static void TurnEvent(GameState g, TriggerEvent ev, int activeSeat)
    {
        foreach (var p in g.Players)
        foreach (var c in p.Battlefield.ToList())
        {
            var abilities = Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { } t && t.Event == ev && (t.EnchantedPlayer ? c.EnchantedSeat == activeSeat : IsWhose(t.Whose, activeSeat, p.Seat)) && ModeOk(c, abilities[i])
                    // "if that player controls more creatures than you": no trigger at all when it isn't so.
                    && !(abilities[i].Effects is [IfMoreEffect im, ..] && !im.Holds(g, p.Seat, activeSeat))
                    && !(abilities[i].Effects is [IfTurnEffect it, ..] && !it.Holds(g, p.Seat)))
                    Queue(g, p.Seat, c, i, null, eventSeat: activeSeat);
        }
    }

    private static void Fire(GameState g, TriggerEvent ev, GameCard card, GamePlayer controller, int? eventSeat = null)
    {
        bool Is(TriggerSpec t) => t.Event == ev || ev == TriggerEvent.Attacks && t.AlsoAttacks || ev == TriggerEvent.Sacrificed && t.AlsoSacrificed;

        // Its own: "When this creature enters/dies/attacks", "Whenever a creature you control dies" (itself included).
        var own = card.FaceDown ? [] : card.Info.Abilities;
        for (var i = 0; i < own.Length; i++)
        {
            // Made attached (Royal Role): no "what to enchant" choice.
            if (ev == TriggerEvent.Enters && card.AttachedTo != null && own[i].Effects is [AttachEffect]) continue;
            // Josu Vess: "if he was kicked": no trigger when he wasn't.
            if (own[i].Effects is [IfKickedEffect] && card.Kicked <= 0) continue;
            if (own[i].Trigger is { Self: true } t && Is(t) && (!t.Others || t.Filter?.Matches(card) != false) && ModeOk(card, own[i]))
                Queue(g, controller.Seat, card, i, card.CardId, eventSeat: eventSeat);
        }

        // Others watching: "Whenever another Zombie you control enters", "Whenever a creature dies", landfall.
        foreach (var p in g.Players)
        foreach (var s in p.Battlefield.ToList())
        {
            if (s == card) continue;
            var abilities = Abilities(s);
            for (var i = 0; i < abilities.Length; i++)
            {
                if (abilities[i].Trigger is not { Others: true } t || !Is(t) || !ModeOk(s, abilities[i])) continue;
                // MacCready: "Whenever a creature ... attacks you".
                if (t.AttacksYou && !(card.AttackTarget == p.Seat || card.AttackTarget == null && p != controller && g.Players.Count == 2)) continue;
                // Sengir Vampire: only creatures it dealt damage to this turn.
                if (t.DamagedBySelf && !(card.DamagedByTurn == g.Turn && card.DamagedBy.Contains(s.CardId))) continue;
                // An aura's "Enchanted creature has "Whenever this creature attacks"": its creature only. Skullclamp:
                // "Whenever equipped creature dies" (it fell off as the creature left).
                if (t.Host ? s.AttachedTo == card.CardId || card.LastAttachments.Contains(s.CardId) && ev is TriggerEvent.Dies or TriggerEvent.LeavesBattlefield
                        : (t.OwnerGraveyard ? card.Owner == p.Seat : IsWhose(t.Whose, controller.Seat, p.Seat)) && t.Filter?.Matches(card) != false)
                    Queue(g, p.Seat, s, i, card.CardId, eventSeat: eventSeat);
            }
        }
    }

    /// <summary>Battle of Hoover Dam: a mode's ability works only when that mode was chosen.</summary>
    private static bool ModeOk(GameCard c, Ability a) => a.RequiresMode == null || c.ChosenMode == a.RequiresMode;

    private static void Queue(GameState g, int seat, GameCard source, int ability, int? eventCard, int x = 0, int? eventSeat = null)
    {
        if (ability >= 0 && ability < source.Info.Abilities.Length && source.Info.Abilities[ability].OncePerTurn)
        {
            if (source.OnceTurns.GetValueOrDefault(ability) == g.Turn) return;
            source.OnceTurns[ability] = g.Turn;
        }
        g.Pending.Add(new PendingTrigger(g.NextPendingId++, seat, source.CardId, source.Id.Name, source.Info, ability, eventCard, x, EventSeat: eventSeat) { Turn = g.Turn });
        g.Triggered.Add(source.Id.Name);
    }

    /// <summary>A spell was cast: its effects wait for the caster to pick targets and resolve it.</summary>
    public static void SpellCast(GameState g, int seat, GameCard card, int x)
    {
        var i = Array.FindIndex(card.Info.Abilities, a => a.Kind == AbilityKind.Spell);
        if (i < 0) return;
        // Storm: a copy for each spell cast before it this turn (counted before this one is).
        var copies = card.Info.Keywords.Contains("storm") ? g.Players.Sum(p => p.CreatureSpellsThisTurn + p.OtherSpellsThisTurn) : 0;
        for (var k = 0; k <= copies; k++)
            g.Pending.Add(new PendingTrigger(g.NextPendingId++, seat, card.CardId, card.Id.Name, card.Info, i, null, x));
        if (copies > 0) g.Notes.Add(Strings.Get("log.rules.storm", new { card = card.Id.Name, n = copies }));
    }

    // ---- Choices ----

    public static List<OptionView> Options(GameState g, int seat, ChoiceSpec spec, GameCard source)
    {
        var players = g.Players.Where(p => spec.OnlySeat is { } only ? p.Seat == only : IsWhose(spec.Whose, p.Seat, seat)).ToList();
        string Label(GameCard c, GamePlayer p) =>
            (c.FaceDown && p.Seat != seat ? Strings.Get("card.faceDownTitle") : c.Id.Name) +
            (p.Seat != seat ? Strings.Get("choice.whose", new { name = p.Name }) : "");
        switch (spec.Kind)
        {
            case ChoiceKind.Player:
                return players.Select(p => new OptionView(-p.Seat, p.Name)).ToList();
            case ChoiceKind.AnyTarget:
                return g.Players.SelectMany(p => p.Battlefield.Where(c => IsCreature(c) || c.Type.Contains("Planeswalker"))
                        .Select(c => new OptionView(c.CardId, Label(c, p))))
                    .Concat(g.Players.Select(p => new OptionView(-p.Seat, p.Name))).ToList();
            case ChoiceKind.Top:
                return g.Player(seat).Library.Take(Math.Max(spec.Max, spec.Look)).Where(spec.Filter.Matches)
                    .Select(c => new OptionView(c.CardId, c.Id.Name)).ToList();
            case ChoiceKind.Library:
                return g.Player(seat).Library.Where(c => spec.Search!.Finds(c.Info.FrontType))
                    .Select(c => new OptionView(c.CardId, c.Id.Name)).ToList();
            case ChoiceKind.Spell:
                // Spells waiting to resolve (not the one doing the countering).
                return g.Pending.Where(t => t.Custom == null && t.Of.Kind == AbilityKind.Spell && t.SourceCardId != source.CardId)
                    .DistinctBy(t => t.SourceCardId)
                    .Select(t => new OptionView(t.SourceCardId, t.Name + (t.Seat != seat ? Strings.Get("choice.whose", new { name = g.Name(t.Seat) }) : ""))).ToList();
            case ChoiceKind.CreatureType:
                return CreatureTypes(g, seat).Select(t => new OptionView(CreatureTypeId(t), t)).ToList();
            case ChoiceKind.Color:
                return "WUBRG".Select((c, i) => new OptionView(i + 1, Strings.Get($"color.{c}"))).ToList();
            case ChoiceKind.Mode:
                return (spec.Labels ?? []).Select((l, i) => new OptionView(i + 1, l)).ToList();
            default:
                var zone = spec.Zone;
                return players.SelectMany(p => p.Cards(zone).Concat(spec.AlsoGraveyard ? p.Graveyard : [])
                        .Where(c => !(spec.Other && c.CardId == source.CardId) && !(spec.Untapped && c.Tapped) && spec.Filter.Matches(c)
                                    && (spec.OnlyIds == null || spec.OnlyIds.Contains(c.CardId))
                                    && !(spec.WithCounters && c.Counters.Values.All(v => v <= 0))
                                    && !(spec.Enlistable && (c.InCombat || Sick(g, p, c)))
                                    && !(spec.Imprinted && !source.Imprinted.Contains(c.CardId)))
                        .Select(c => new OptionView(c.CardId, Label(c, p))))
                    .ToList();
        }
    }

    public static ChoiceView[] Views(GameState g, int seat, Ability ab, GameCard source) =>
        ab.Choices.Select(c => new ChoiceView(c.Kind.ToString(), Strings.Get($"choice.{c.Kind}", new { what = c.Prompt }),
            c.Min, c.Max, Options(g, seat, c, source).ToArray())).ToArray();

    private static int[][] CheckAnswers(GameState g, int seat, Ability ab, GameCard source, int[][]? answers)
    {
        answers ??= [];
        var result = new int[ab.Choices.Length][];
        for (var i = 0; i < ab.Choices.Length; i++)
        {
            var spec = ab.Choices[i];
            var picked = (i < answers.Length ? answers[i] : []).Distinct().ToArray();
            var options = Options(g, seat, spec, source).Select(o => o.Id).ToHashSet();
            if (picked.Any(id => !options.Contains(id)))
                throw new GameRuleException(Strings.Get("error.rules.badChoice", new { what = spec.Prompt }));
            if (picked.Length > spec.Max) throw new GameRuleException(Strings.Get("error.rules.tooMany", new { what = spec.Prompt, n = spec.Max }));
            if (picked.Length < Math.Min(spec.Min, options.Count))
                throw new GameRuleException(Strings.Get("error.rules.choose", new { what = spec.Prompt }));
            result[i] = picked;
        }
        return result;
    }

    // ---- Resolving and activating ----

    /// <summary>The same trigger waiting more than once (Blood Artist with fifteen Squirrels dying): all of them with
    /// the same choices, as far as they still fit. One log line.</summary>
    public static string ResolveAll(GameState g, int seat, int pendingId, int[][]? answers, bool skip, int seed)
    {
        var first = g.Pending.FirstOrDefault(x => x.Id == pendingId) ?? throw new GameRuleException(Strings.Get("error.rules.pendingGone"));
        var same = SameAs(g, first).ToList();
        var log = Resolve(g, seat, pendingId, answers, skip, seed);
        var n = 1;
        foreach (var p in same.Skip(1))
        {
            if (!g.Pending.Contains(p)) continue;
            try
            {
                Resolve(g, seat, p.Id, answers, skip, seed + n);
                n++;
            }
            catch (GameRuleException) { break; } // targets gone: the rest wait
        }
        return n == 1 ? log : Strings.Get("log.rules.times", new { text = log, n });
    }

    /// <summary>Waiting triggers that are the same as <paramref name="t"/>: same card, same ability (itself first).</summary>
    public static IEnumerable<PendingTrigger> SameAs(GameState g, PendingTrigger t) =>
        g.Pending.Where(p => p.Seat == t.Seat && p.SourceCardId == t.SourceCardId && p.Ability == t.Ability && p.Custom == null && t.Custom == null || p == t);

    public static string Resolve(GameState g, int seat, int pendingId, int[][]? answers, bool skip, int seed)
    {
        var p = g.Pending.FirstOrDefault(x => x.Id == pendingId) ?? throw new GameRuleException(Strings.Get("error.rules.pendingGone"));
        if ((p.Chooser ?? p.Seat) != seat) throw new GameRuleException(Strings.Get("error.rules.notYours", new { card = p.Name }));
        var chooser = g.Name(seat);
        seat = p.Seat; // Imp's Mischief: picked by another player, still its controller's
        var ab = p.Of;
        var source = g.TryFind(p.SourceCardId)?.Card ?? new GameCard { CardId = p.SourceCardId, Owner = seat, Id = new MtgCardId(p.Name, "", "", null), Info = p.Info };
        var name = chooser;

        if (skip && ab.OnSkip is { } onSkip)
        {
            g.Pending.Remove(p);
            var sx = new EffectContext { G = g, Seat = seat, Source = source, Answers = [], Seed = seed, X = p.X, TriggerTurn = p.Turn };
            foreach (var e in onSkip) e.Apply(sx);
            CheckDeaths(g, sx.Touched);
            return Strings.Get("log.rules.declined", new { player = name, card = p.Name, text = Short(ab.Text) });
        }
        if (skip || !ab.Supported)
        {
            g.Pending.Remove(p);
            SagaDone(g, p.SourceCardId);
            return Strings.Get(ab.Supported ? "log.rules.skipped" : "log.rules.byHand", new { player = name, card = p.Name });
        }
        var picked = CheckAnswers(g, seat, ab, source, answers);
        // Marshal's Anthem: "up to X target creature cards".
        for (var i = 0; i < ab.Choices.Length; i++)
            if (ab.Choices[i].MaxIsX && ab.XFrom is { } mx && picked[i].Length > CountX(g, seat, mx, source))
                throw new GameRuleException(Strings.Get("error.rules.tooMany", new { what = ab.Choices[i].Prompt, n = CountX(g, seat, mx, source) }));
        g.Pending.Remove(p);
        var targets = Run(g, seat, source, ab, picked, seed, p.X, p.EventCardId, p.EventSeat, p.Turn);
        SagaDone(g, p.SourceCardId);
        if (ab.Secret) return Strings.Get("log.rules.votedSecret", new { player = name, card = p.Name });
        return Strings.Get("log.rules.resolved", new { player = name, card = p.Name, text = Short(ab.Text), targets });
    }

    /// <summary>Why <paramref name="card"/>'s ability can't be used now, or null if it can (choices aside).</summary>
    public static string? Blocked(GameState g, int seat, GameCard card, int index)
    {
        try
        {
            CheckCost(g, seat, card, index);
            return null;
        }
        catch (GameRuleException ex)
        {
            return ex.Message;
        }
    }

    private static (Ability Ability, ManaPayment.Payment Payment) CheckCost(GameState g, int seat, GameCard card, int index)
    {
        var p = g.Player(seat);
        var abilities = Abilities(card);
        if (index < 0 || index >= abilities.Length || abilities[index] is not { Kind: AbilityKind.Activated } ab)
            throw new GameRuleException(Strings.Get("error.rules.noAbility", new { card = card.Id.Name }));
        if (!ab.Supported) throw new GameRuleException(Strings.Get("error.rules.byHand"));
        if (!(ab.FromGraveyard ? p.Graveyard : ab.FromHand ? p.Hand : p.Battlefield).Contains(card))
            throw new GameRuleException(Strings.Get(ab.FromGraveyard ? "error.rules.notInGraveyard" : ab.FromHand ? "error.rules.notInHand" : "error.rules.notOnField", new { card = card.Id.Name }));
        // Scourge of Nel Toth: cast from the graveyard, so a creature's timing.
        if (ab.Effects.Any(e => e is CastSelfFromGraveyardEffect) && g.ActiveSeat != seat && !card.Info.Flash)
            throw new GameRuleException(Strings.Get("error.cast.notYourTurn", new { card = card.Id.Name }));
        var cost = ab.Cost!;
        switch (ab.OnlyIf)
        {
            case "sorcery" when g.ActiveSeat != seat || g.Pending.Any(t => t.Custom == null && t.Of.Kind == AbilityKind.Spell):
                throw new GameRuleException(Strings.Get("error.rules.sorcery", new { card = card.Id.Name }));
            case "yourTurn" when g.ActiveSeat != seat:
                throw new GameRuleException(Strings.Get("error.rules.yourTurn", new { card = card.Id.Name }));
            case "entered2" when (p.EnteredCountTurn == g.Turn ? p.EnteredCount : 0) < 2:
                throw new GameRuleException(Strings.Get("error.rules.entered2", new { n = p.EnteredCountTurn == g.Turn ? p.EnteredCount : 0 }));
        }
        if (cost.Tap && card.Tapped) throw new GameRuleException(Strings.Get("error.rules.tapped", new { card = card.Id.Name }));
        if (cost.TapHost)
        {
            if (card.AttachedTo is not { } hid || g.TryFind(hid) is not { Zone: Zone.Battlefield } host)
                throw new GameRuleException(Strings.Get("error.rules.notAttached", new { card = card.Id.Name }));
            if (host.Card.Tapped) throw new GameRuleException(Strings.Get("error.rules.tapped", new { card = host.Card.Id.Name }));
            if (Sick(g, host.Player, host.Card)) throw new GameRuleException(Strings.Get("error.rules.sick", new { card = host.Card.Id.Name }));
        }
        if (ab.ModeOnce && card.ModesUsed.Contains(index)) throw new GameRuleException(Strings.Get("error.rules.modeUsed"));
        if (ab.Effects.OfType<PlayHiddenEffect>().FirstOrDefault() is { } ph)
        {
            if (card.HideawayCardId is not { } hid || g.TryFind(hid) is not { Zone: Zone.Exile })
                throw new GameRuleException(Strings.Get("error.rules.nothingHidden", new { card = card.Id.Name }));
            if (p.AttackersThisTurn < ph.MinAttackers)
                throw new GameRuleException(Strings.Get("error.rules.attackers", new { n = ph.MinAttackers, done = p.AttackersThisTurn }));
        }
        if (cost.Tap && Sick(g, p, card)) throw new GameRuleException(Strings.Get("error.rules.sick", new { card = card.Id.Name }));
        if (cost.Life > 0 && p.Life < cost.Life) throw new GameRuleException(Strings.Get("error.rules.life", new { life = cost.Life }));
        if (cost.CounterKind is { } kind)
        {
            var need = cost.IsLoyalty ? -cost.Loyalty : cost.RemoveCounters;
            if (need > 0 && card.Counters.GetValueOrDefault(kind) < need)
                throw new GameRuleException(Strings.Get("error.rules.counters", new { card = card.Id.Name, kind }));
        }
        if (cost.IsLoyalty && g.ActiveSeat != seat) throw new GameRuleException(Strings.Get("error.rules.loyaltyTurn"));
        var payment = ManaPayment.Pay(AnyColor(g, p, ManaPayment.Parse(cost.Mana)), ManaPayment.Sources(g, p, card), 0)
            ?? throw new GameRuleException(Strings.Get("error.rules.mana", new { cost = cost.Mana }));
        foreach (var spec in new[] { cost.Sacrifice, cost.Discard, cost.TapOthers, cost.RemoveCounterFrom }.OfType<ChoiceSpec>())
            if (Options(g, seat, spec, card).Count < spec.Min)
                throw new GameRuleException(Strings.Get("error.rules.nothingTo", new { what = spec.Prompt }));
        return (ab, payment);
    }

    public static string Activate(GameState g, int seat, int cardId, int index, int[][]? answers, int seed)
    {
        var (_, _, card) = g.Find(cardId);
        var (ab, payment) = CheckCost(g, seat, card, index);
        var picked = CheckAnswers(g, seat, ab, card, answers);
        var cost = ab.Cost!;
        var p = g.Player(seat);

        // Pay.
        if (cost.Tap) card.Tapped = true;
        if (cost.TapHost && card.AttachedTo is { } hostId) g.Find(hostId).Card.Tapped = true;
        var x = 0;
        if (ab.FromGraveyard) p.GraveyardUseTurn = g.Turn;
        // Geralf: "where X is the sacrificed creature's toughness": as it was before it went.
        if (ab.XFrom is { SacrificedToughness: true } && cost.Sacrifice != null)
            for (var i = 0; i < ab.Choices.Length; i++)
                if (ab.Choices[i] == cost.Sacrifice && picked[i] is [var sid, ..])
                    x = Math.Max(0, Toughness(g, p, g.Find(sid).Card, false) ?? 0);
        // Mr. House: "plus an additional six-sided die for each mana from Treasures spent to activate this ability".
        if (ab.XFrom is { TreasuresSpent: true }) x = 1 + payment.Tapped.Count(c => c.Info.SacrificeForMana && c.Type.Contains("Treasure"));
        ManaPayment.TapFor(g, seat, payment);
        p.Life -= cost.Life;
        if (cost.CounterKind is { } kind)
        {
            var change = cost.IsLoyalty ? cost.Loyalty : -cost.RemoveCounters;
            card.Counters[kind] = card.Counters.GetValueOrDefault(kind) + change;
        }
        void ToGraveyard(int id) => new MoveAction(id, Zone.Graveyard) { Seat = seat }.Apply(g);
        if (ab.ModeOnce) card.ModesUsed.Add(index);
        for (var i = 0; i < ab.Choices.Length; i++)
        {
            if (ab.Choices[i] == cost.Sacrifice)
            {
                if (picked[i].Length > 0)
                    g.Notes.Add(Strings.Get("log.rules.sacrificedCost", new { cards = string.Join(Strings.Get("list.comma"),
                        picked[i].Select(id => g.Find(id).Card).GroupBy(Shown).Select(x => x.Count() == 1 ? x.Key : $"{x.Count()} {x.Key}")) }));
                foreach (var id in picked[i]) Sacrifice(g, seat, g.Find(id).Card);
                if (cost.SacrificeX) x = picked[i].Length;
            }
            if (ab.Choices[i] == cost.Discard)
                foreach (var id in picked[i]) ToGraveyard(id);
            if (ab.Choices[i] == cost.TapOthers)
                foreach (var id in picked[i]) g.Find(id).Card.Tapped = true;
            if (ab.Choices[i] == cost.RemoveCounterFrom)
                foreach (var id in picked[i])
                {
                    // One counter, of the kind it has most of.
                    var c = g.Find(id).Card;
                    if (c.Counters.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault() is { } most)
                        new CounterAction(id, most, -1) { Seat = seat }.Apply(g);
                }
        }
        if (cost.SacrificeSelf) Sacrifice(g, seat, card);
        else if (cost.DiscardSelf) ToGraveyard(card.CardId);

        var targets = Run(g, seat, card, ab, picked, seed, x, null);
        return Strings.Get("log.rules.activated", new { player = p.Name, card = card.Id.Name, text = Short(ab.Text), targets });
    }

    /// <summary>Run the effects; returns the " → targets" part of the log.</summary>
    private static string Run(GameState g, int seat, GameCard source, Ability ab, int[][] picked, int seed, int x, int? eventCard, int? eventSeat = null, int turn = 0)
    {
        // Names before anything moves.
        var names = new List<string>();
        for (var i = 0; i < ab.Choices.Length; i++)
        {
            if (ab.Choices[i].Kind == ChoiceKind.Top ||
                ab.Choices[i].Kind == ChoiceKind.Library && !(ab.Choices[i].Search is { } s && (s.Reveal || s.To != Zone.Hand)))
            {
                if (picked[i].Length > 0) names.Add(Strings.Plural("log.cards", picked[i].Length));
                continue;
            }
            if (ab.Choices[i].Kind is ChoiceKind.CreatureType or ChoiceKind.Color or ChoiceKind.Mode)
            {
                var opts = Options(g, seat, ab.Choices[i], source);
                names.AddRange(picked[i].Select(id => opts.FirstOrDefault(o => o.Id == id)?.Label).OfType<string>());
                continue;
            }
            // Gone already (sacrificed to pay for it: said separately).
            names.AddRange(picked[i].Select(id => id < 0 ? g.Name(-id) : g.TryFind(id)?.Card is { } c ? Shown(c) : null).OfType<string>());
        }
        // Clown Car: "roll X six-sided dice" as it enters: the X it was cast with.
        if (x == 0 && ab.XFrom == null && ab.Trigger is { Event: TriggerEvent.Enters } && source.CastX > 0) x = source.CastX;
        if (ab.XFrom is { EventPower: true }) x = eventCard is { } ec && g.TryFind(ec) is { } ef ? Math.Max(0, ef.Card.LastPower) : 0;
        else if (ab.XFrom is { FromCost: false } xf) x = CountX(g, seat, xf, source);
        CrimeCheck(g, seat, ab, picked);
        var ctx = new EffectContext { G = g, Seat = seat, Source = source, Answers = picked, Seed = seed, X = x, EventCardId = eventCard, EventSeat = eventSeat,
            TriggerTurn = turn == 0 ? g.Turn : turn };
        foreach (var e in ab.Effects)
        {
            e.Apply(ctx);
            if (ctx.Stopped) break;
        }
        CheckDeaths(g, ctx.Touched);
        return names.Count == 0 ? "" : Strings.Get("log.rules.targets", new { names = string.Join(Strings.Get("list.comma"), names) });
    }

    public static int CountX(GameState g, int seat, XCount x, GameCard? source = null)
    {
        var p = g.Player(seat);
        var here = source != null && g.TryFind(source.CardId) is { Zone: Zone.Battlefield } sf ? sf : ((GamePlayer Player, Zone Zone, GameCard Card)?)null;
        var n = x.Life ? p.Life : x.Hand ? p.Hand.Count
            // ED-E, Yes Man: on it, or as it last was if it's gone.
            : x.SelfCounters is { } k ? (here != null ? here.Value.Card.Counters.GetValueOrDefault(k) : source?.LastCounters.GetValueOrDefault(k) ?? 0)
            : x.Kicks ? source?.Kicked ?? 0
            : x.SelfPower ? (here is { } h ? Math.Max(0, Power(g, h.Player, h.Card) ?? 0) : 0)
            : x.OpponentsAttacked ? p.AttackedSeats.Count(s => s != seat)
            : x.ColorsAmong ? "WUBRG".Count(col => p.Battlefield.Any(c => !c.FaceDown && ((c.Info.Colors ?? "") + c.ExtraColors).Contains(col)))
            : x.Other && x.Yours is { } of ? p.Battlefield.Count(c => c.CardId != source?.CardId && of.Matches(c))
            : x.DiedYours ? (p.DiedCountTurn == g.Turn ? p.DiedCount : 0)
            : x.Devotion != ' ' ? p.Battlefield.Where(c => !c.FaceDown).Sum(c => Regex.Matches(c.Info.ManaCost ?? "", $@"\{{[^}}]*{x.Devotion}[^}}]*\}}").Count)
            : x.Yours is { } f ? (x.Graveyard ? p.Graveyard : x.AllPlayers ? g.Players.SelectMany(q => q.Battlefield) : p.Battlefield).Count(f.Matches)
            : 0;
        return x.Half ? n / 2 : n;
    }

    private static string Shown(GameCard c) => c.FaceDown ? Strings.Get("card.aFaceDown") : c.Id.Name;

    /// <summary>Rules text for the log: first sentence, without reminder text, at most ~80 characters.</summary>
    public static string Short(string text)
    {
        var t = Parser.StripReminder(text);
        return t.Length <= 90 ? t : t[..87].TrimEnd() + "…";
    }

    // ---- Power and toughness ----

    /// <summary>Lords' and attached auras' / equipment's bonuses for a creature: (P, T, where from).</summary>
    public static IEnumerable<(int P, int T, GameCard Source)> StaticBoosts(GameState g, GamePlayer controller, GameCard card)
    {
        if (!IsCreature(card)) yield break;
        foreach (var a in g.Players.SelectMany(p => p.Battlefield).Where(a => a.AttachedTo == card.CardId))
        foreach (var e in Abilities(a).Where(x => x.Kind == AbilityKind.Static).SelectMany(x => x.Effects).OfType<AttachedBoostEffect>())
            yield return (e.P, e.T, a);
        foreach (var p in g.Players)
        foreach (var s in p.Battlefield)
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<LordEffect>())
        {
            if (p != controller && !e.AllPlayers || e.Other && s == card || !e.Filter.Matches(card)) continue;
            if (e.ChosenColor && (s.ChosenColor is not { } chosen || !((card.Info.Colors ?? "") + card.ExtraColors).Contains(chosen))) continue;
            if (e.MinGraveyard > 0 && p.Graveyard.Count < e.MinGraveyard) continue;
            var times = e.PerCounter is { } kind ? s.Counters.GetValueOrDefault(kind) : 1;
            if (times > 0) yield return (e.P * times, e.T * times, s);
        }
        // Squirrel Mob: "+1/+1 for each other Squirrel on the battlefield".
        foreach (var e in Abilities(card).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<SelfBoostEffect>())
        {
            var n = g.Players.Where(p => IsWhose(e.Whose, p.Seat, controller.Seat)).SelectMany(p => p.Battlefield)
                .Count(c => (!e.Other || c != card) && IsCreature(c) && e.Filter.Matches(c));
            if (n > 0) yield return (e.P * n, e.T * n, card);
        }
        // Wild Nacatl: "+1/+1 as long as you control a Mountain".
        foreach (var e in Abilities(card).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<ControlBoostEffect>())
            if (controller.Battlefield.Any(e.Filter.Matches)) yield return (e.P, e.T, card);
        // Dark Matter Manipulator: "+2/+0 for every seven cards in your graveyard".
        foreach (var e in Abilities(card).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<GraveyardBoostEffect>())
            if (controller.Graveyard.Count / e.Per is var times and > 0) yield return (e.P * times, e.T * times, card);
    }

    private static readonly Regex CounterPt = new(@"^([+-]\d+)/([+-]\d+)$");

    /// <summary>Current power; null when not a number (*).</summary>
    public static int? Power(GameState g, GamePlayer controller, GameCard c)
    {
        var printed = c.FaceDown ? "2" : CardInfo.Face(c.Info.Power, c.Transformed && c.Id.IsDoubleFaced);
        if (!int.TryParse(printed, out var pw)) return null;
        foreach (var (name, n) in c.Counters)
            if (CounterPt.Match(name) is { Success: true } m) pw += int.Parse(m.Groups[1].Value) * n;
        pw += c.Boosts.Sum(b => b.Power);
        pw += StaticBoosts(g, controller, c).Sum(b => b.P);
        return pw;
    }

    /// <summary>Current toughness, with or without damage; null when not a number (*).</summary>
    public static int? Toughness(GameState g, GamePlayer controller, GameCard c, bool withDamage)
    {
        var printed = c.FaceDown ? "2" : CardInfo.Face(c.Info.Toughness, c.Transformed && c.Id.IsDoubleFaced);
        if (!int.TryParse(printed, out var t)) return null;
        foreach (var (name, n) in c.Counters)
            if (CounterPt.Match(name) is { Success: true } m) t += int.Parse(m.Groups[2].Value) * n;
        t += c.Boosts.Where(b => withDamage || !b.Damage).Sum(b => b.Toughness);
        t += StaticBoosts(g, controller, c).Sum(b => b.T);
        return t;
    }

    /// <summary>Creatures hurt by an effect die when out of toughness (indestructible ones only from −N/−N).</summary>
    public static void CheckDeaths(GameState g, IEnumerable<int> touched)
    {
        foreach (var id in touched.ToList())
        {
            if (g.TryFind(id) is not { Zone: Zone.Battlefield } f || !IsCreature(f.Card)) continue;
            var (controller, _, c) = f;
            var plain = Toughness(g, controller, c, false);
            var hurt = Toughness(g, controller, c, true);
            if (plain <= 0 || hurt <= 0 && !c.Info.Keywords.Contains("indestructible"))
            {
                new MoveAction(c.CardId, Zone.Graveyard) { Seat = controller.Seat }.Apply(g);
                g.Notes.Add(Strings.Get("log.rules.died", new { card = c.Id.Name }));
            }
        }
    }
}
