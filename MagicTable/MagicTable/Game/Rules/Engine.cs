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

    /// <summary>In <see cref="GameState.Delayed"/>: waits for the next turn's upkeep, not the next end step.</summary>
    public bool NextUpkeep { get; init; }

    /// <summary>A spell cast with its buyback paid (not a copy of it): see <see cref="Buybacks"/>.</summary>
    public bool Buyback { get; init; }

    /// <summary>An ability the card had from another card (<see cref="GameCard.Granted"/>) as it triggered.</summary>
    public Ability? Extra { get; init; }

    /// <summary>An activated ability on the stack; null for triggers and spells.</summary>
    public ActivatedAbility? Activated { get; init; }

    /// <summary>Willbender: this player changes its target, once its controller has made its choices.</summary>
    public int? RedirectBy { get; init; }

    /// <summary>Its choices are made, and <see cref="Chooser"/> picks another target instead of one of them.</summary>
    public Retarget? Retarget { get; init; }

    /// <summary>The ability with what there is to pick now. An activated one: its choices were made as it was activated.</summary>
    public Ability Of => Retarget is { } re ? re.Question(Full) : Activated != null ? Full with { Choices = [] } : Full;

    /// <summary>The ability with all its choices, also those made already.</summary>
    public Ability Full => Activated?.Ability ?? ForEventSeat(Custom ?? Extra ?? Info.Abilities[Ability]);

    /// <summary>"target planeswalker that player controls": the player who set it off.</summary>
    private Ability ForEventSeat(Ability a) => EventSeat is { } es && a.Choices.Any(c => c.EventPlayer)
        ? a with { Choices = a.Choices.Select(c => c.EventPlayer ? c with { OnlySeat = es } : c).ToArray() } : a;
}

/// <summary>A choice as shown on a phone: what to pick, and the cards or players it can be.</summary>
/// <param name="CrewPower">Crew N: the picks' total power must be at least this (see <see cref="OptionView.Power"/>).</param>
public record ChoiceView(string Kind, string Prompt, int Min, int Max, OptionView[] Options)
{
    public int CrewPower { get; init; }
    /// <summary>The same one can be picked more than once: modes (the Confluences), a card for each counter on it.</summary>
    public bool Repeat { get; init; }
    /// <summary>A mode's targets: shown only once that mode is picked.</summary>
    public ModeLink? ForMode { get; init; }
}

/// <summary>The mode (option <see cref="Mode"/> of choice <see cref="Slot"/>) a choice belongs to; its <see cref="Copy"/>-th
/// pick (0 = the first) when a mode can be picked more than once.</summary>
public record ModeLink(int Slot, int Mode, int Copy);

/// <param name="Id">CardId, or -SeatIndex for a player.</param>
public record OptionView(int Id, string Label)
{
    /// <summary>Crew: the creature's power.</summary>
    public int? Power { get; init; }
    /// <summary>In a choice with <see cref="ChoiceView.Repeat"/>: how many times it can be picked (null: any).</summary>
    public int? Times { get; init; }
    /// <summary>The card's art (search, scry, targets), so the phone can show it; null for players, modes, face-down cards.</summary>
    public string? ArtUuid { get; init; }

    public static OptionView Of(GameCard c, string label) =>
        new(c.CardId, label) { ArtUuid = c.FaceDown || c.Foretold || c.Id.ArtUuid == "" ? null : c.Id.ArtUuid };
}

/// <summary>An activated ability as shown on the phone. <see cref="Blocked"/>: why it can't be used right now.</summary>
/// <param name="Mana">Its mana cost ("{4}"), null when it has none.</param>
/// <param name="PayWith">The mana sources the game would tap for it (ManaView.CardId), when it can be used.</param>
public record AbilityView(int Index, string Text, bool Supported, bool FromHand, string? Blocked, ChoiceView[] Choices, string[]? ByHand = null,
    string? Mana = null, int[]? PayWith = null);

/// <summary>
/// Runs what cards say (see Rules/Parser.cs): queues triggers when cards enter, die, attack, at upkeep and end step;
/// resolves them and activated abilities with the choices made on the phone; lords' +N/+N; creatures dying from
/// damage or −N/−N. Called from the actions, so it is replayed like everything else.
/// </summary>
public static partial class Rules
{
    /// <summary>A card's abilities; Havengul Lich's include the activated abilities it has borrowed this turn (after its own);
    /// then the ones other cards give it ("All Slivers have "..."", see <see cref="RefreshGrants"/>).</summary>
    public static Ability[] Abilities(GameCard c) => c.Transformed && !c.FaceDown ? []
        : Leveled(c, c.Borrowed is null && c.Granted.Length == 0 || c.TrueInfo != null ? c.Info.Abilities
        : [..c.Info.Abilities, ..c.Borrowed?.Abilities.Where(a => a is { Kind: AbilityKind.Activated, FromHand: false, FromGraveyard: false }) ?? [], ..c.Granted]);

    /// <summary>A Class: its abilities of a level it hasn't reached, and its level-up abilities other than the next one,
    /// do nothing (kept in place, so the abilities keep their numbers). Nor do the ones a stationed card doesn't have
    /// the charge counters for yet.</summary>
    private static Ability[] Leveled(GameCard c, Ability[] all)
    {
        static bool Active(GameCard c, Ability a) => (a.Station == 0 || c.Counters.GetValueOrDefault("charge") >= a.Station) && (a.Effects is [LevelUpEffect up] ? c.Level == up.N - 1 : a.Level <= c.Level);
        if (all.All(a => a.Level == 0 && a.Station == 0 || Active(c, a))) return all;
        return all.Select(a => Active(c, a) ? a : a with { Kind = AbilityKind.Static, Text = a.Station > 0 ? "" : a.Text, Effects = [], Choices = [], Cost = null, Trigger = null }).ToArray();
    }

    /// <summary>Sliver Gravemother's "encore {X}, where X is its mana value": one ability per mana value.</summary>
    private static readonly Dictionary<int, Ability> EncoreByMv = [];

    public static Ability Encore(string cost) => new(AbilityKind.Activated, Strings.Get("rules.encore", new { cost }), [new EncoreEffect()], true, [],
        new AbilityCost(cost, false, 0, false, false, 0) { ExileSelf = true }) { FromGraveyard = true, OnlyIf = "sorcery" };

    /// <summary>Work out what each card has from other cards' "have" statics (<see cref="GrantAbilityEffect"/>):
    /// <see cref="GameCard.Granted"/> and <see cref="GameCard.GrantedMana"/>. Done before triggers are looked for,
    /// abilities are used and mana is counted, and after every action.</summary>
    public static void RefreshGrants(GameState g)
    {
        RefreshBecomes(g);
        RefreshTypes(g);
        var grants = g.Players.SelectMany(p => p.Battlefield.Where(s => !s.FaceDown && !s.Transformed)
            .SelectMany(s => Leveled(s, s.Info.Abilities).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<GrantAbilityEffect>()
                .Where(e => e.Condition is not { } cond || Holds(g, p, cond, s))
                .Select(e => (Player: p, Source: s, Grant: e)))).ToList();
        foreach (var p in g.Players)
        foreach (var zone in new[] { Zone.Battlefield, Zone.Graveyard, Zone.Hand, Zone.Exile, Zone.Library, Zone.Command })
        foreach (var c in p.Cards(zone))
        {
            List<Ability>? granted = null;
            var mana = "";
            if (grants.Count > 0 && zone is Zone.Battlefield or Zone.Graveyard)
                foreach (var (gp, source, e) in grants)
                {
                    if (e.FromGraveyard != (zone == Zone.Graveyard)) continue;
                    if (e.Attached ? source.AttachedTo != c.CardId
                        : zone == Zone.Graveyard ? gp != p || c.Owner != p.Seat : gp != p && !e.AllPlayers) continue;
                    if (!e.Filter.Matches(c) || e.WithCounters && c.Counters.Values.All(v => v <= 0)) continue;
                    granted ??= [];
                    foreach (var a in e.Granted)
                    {
                        var ab = a.Effects is [EncoreEffect] && a.Cost?.Mana == "{X}"
                            ? EncoreByMv.TryGetValue((int)c.Info.ManaValue, out var en) ? en : EncoreByMv[(int)c.Info.ManaValue] = Encore($"{{{(int)c.Info.ManaValue}}}")
                            : a;
                        // Two Necrotic Slivers: one "{3}, Sacrifice ..." to pick from. Triggers do happen once for each.
                        if (ab.Kind == AbilityKind.Triggered || !granted.Any(x => x.Text == ab.Text)) granted.Add(ab);
                    }
                    if (e.Mana != "") mana = mana == "*" || e.Mana == "*" ? "*" : string.Concat("WUBRGC".Where((mana + e.Mana).Contains));
                }
            c.Granted = zone == Zone.Battlefield && c.TempAbilities.Count > 0 ? [.. granted ?? [], .. c.TempAbilities] : granted?.ToArray() ?? [];
            c.GrantedMana = mana;
            c.LandMana = "";
            c.InsteadUnits = "";
            c.IfMana = "";
        }
        ManaPayment.RefreshLandMana(g);
        RefreshDevoid(g);
        // Last: the condition may count what the rest of this changes.
        foreach (var p in g.Players)
        foreach (var c in p.Battlefield.Where(c => !c.FaceDown))
        {
            if (c.Info.ManaInstead is { } instead && Holds(g, p, instead.Condition, c)) c.InsteadUnits = instead.Units;
            foreach (var made in c.Info.ManaIf.Where(i => Holds(g, p, i.Condition, c)))
            {
                c.IfMana += made.Mana;
                if (made.Units != "") c.InsteadUnits = made.Units;
            }
        }
    }

    /// <summary>Which permanents another card gives devoid (<see cref="GameCard.GrantedDevoid"/>). Kept on the card because
    /// its colors are asked for where the rest of the game isn't at hand (<see cref="CardFilter"/>).</summary>
    private static void RefreshDevoid(GameState g)
    {
        foreach (var c in g.Players.SelectMany(p => p.Battlefield)) c.GrantedDevoid = false;
        if (!g.Players.SelectMany(p => p.Battlefield).Any(s => Abilities(s).Any(a => a.Kind == AbilityKind.Static
                && a.Effects.Any(e => e is GrantKeywordEffect k && k.Keywords.Contains("devoid"))))) return;
        // Found first, set after: who gets it doesn't depend on who already has.
        var given = g.Players.SelectMany(p => p.Battlefield).Where(c => Granted(g, c, "devoid")).ToList();
        foreach (var c in given) c.GrantedDevoid = true;
    }

    /// <summary>Lignify, Darksteel Mutation (<see cref="BecomeAttachedEffect"/>): each creature with such an aura attached
    /// is what the newest one says; one that no longer has one is itself again.</summary>
    public static void RefreshBecomes(GameState g)
    {
        foreach (var p in g.Players)
        foreach (var c in p.Battlefield)
        {
            var aura = g.Players.SelectMany(q => q.Battlefield).LastOrDefault(a => a.AttachedTo == c.CardId && !a.FaceDown
                && a.Info.Abilities.Any(x => x.Kind == AbilityKind.Static && x.Effects.Any(e => e is BecomeAttachedEffect)));
            if (aura == null)
            {
                if (c.BecameBy != null) (c.Info, c.TrueInfo, c.BecameBy, c.BasePtCovered) = (c.Unflipped, null, null, false);
                continue;
            }
            if (c.BecameBy == aura.CardId) continue;
            var e = aura.Info.Abilities.Where(x => x.Kind == AbilityKind.Static).SelectMany(x => x.Effects).OfType<BecomeAttachedEffect>().First();
            var real = c.Real;
            (c.TrueInfo, c.Info, c.BecameBy) = (c.Unflipped, e.Become(real), aura.CardId);
            c.AllCreatureTypes = null;
            c.TypesSetAt = aura.Stamp;
            if (c.Info.Colors != real.Colors) c.ColorLayers = []; // the aura sets its colors, later
            c.BasePtForNow = null;
            c.BasePtCovered = !e.Land;
            c.TempKeywords.Clear();
            g.Notes.Add(e.Land ? Strings.Get("log.rules.becomesLand", new { card = c.Id.Name, aura = aura.Id.Name, types = e.Subtypes })
                : Strings.Get("log.rules.becomes", new { card = c.Id.Name, aura = aura.Id.Name, power = e.Power, toughness = e.Toughness, types = e.Subtypes }));
        }
    }

    // ---- Types ----

    /// <summary>"They're black Zombies in addition to their other colors and types".</summary>
    public static void AddTypes(GameState g, GameCard c, string types, string colors)
    {
        if (g.TryFind(c.CardId) is not { Zone: Zone.Battlefield }) return;
        // Printed or added types only: one that is every creature type for now, or has this one from another card
        // (GameCard.StaticTypes), keeps this one afterwards.
        if (types != "" && !SubtypesIn(c.OwnType).Contains(types.Trim())) c.ExtraTypes += ((c.Info.Type + c.ExtraTypes).Contains('—') ? " " : " — ") + types.Trim();
        // Set to that color only for now, it still has to be added: it stays afterwards.
        foreach (var col in colors) if ((c.ColorLayers.Length > 0 || !(c.Info.Colors ?? "").Contains(col)) && !c.AddedColors.Contains(col)) c.ExtraColors += col;
    }

    public static bool HasSubtype(GameCard c, string type) =>
        IsChangeling(c) && CardFilter.IsCreatureType(type)
            || c.Type.IndexOf('—') is var dash and >= 0 && c.Type[(dash + 1)..].Split(" // ")[0].Split(' ').Contains(type);

    /// <summary>Changeling (printed, or "gains all creature types"): it is every creature type.</summary>
    public static bool IsChangeling(GameCard c) => c.StaticTypes.Every && IsCreature(c) || (c.AllCreatureTypes ??
        !c.StaticTypes.Replaced && (c.Info.Keywords.Contains("changeling") || c.TempKeywords.Contains("changeling") || c.AnimatedKeywords.Contains("changeling")));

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
            if (turn == g.Turn && filter.Matches(card)) return source;
        if (g.ActiveSeat != seat) return null;
        foreach (var s in p.Battlefield)
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<GraveyardCastStaticEffect>())
        {
            if (!e.Filter.Matches(card) || s.OnceTurns.GetValueOrDefault(-1) == g.Turn) continue;
            if (use) s.OnceTurns[-1] = g.Turn;
            return s.Id.Name;
        }
        return null;
    }

    // ---- Damage ----

    /// <summary>Unbreathing Horde: damage to it is prevented and a +1/+1 counter comes off instead. True if so.</summary>
    /// <remarks>Protection from <paramref name="source"/>: prevented, nothing else happens.</remarks>
    /// <param name="n">How much (Vigor: that many +1/+1 counters instead).</param>
    /// <param name="amount">How much, for combat damage (Vigor's part is already done).</param>
    public static bool PreventDamage(GameState g, GameCard c, GameCard? source = null, int n = 0, int amount = 0)
    {
        if (source != null && Fogged(g, source, false)) return true;
        if (n > 0 && VigorFor(g, c) is { } vigor)
        {
            VigorCounters(g, vigor, c, n);
            return true;
        }
        if (ProtectedFrom(g, c, source) is { } q)
        {
            g.Notes.Add(Strings.Get("log.rules.protected", new { card = c.Id.Name, what = q }));
            return true;
        }
        if (Shielded(g, c)) return true;
        if (Abilities(c).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<PreventDamageEffect>().FirstOrDefault() is not { } prevents)
            // Not prevented: a masked creature is turned face up first, and may prevent it itself (protection).
            return n > 0 && Unmask(g, c) && PreventDamage(g, c, source, n, amount);
        if (prevents.MinusCounters) PutMinusCounters(g, c, Math.Max(n, amount), g.TryFind(c.CardId)?.Player.Seat);
        else if (c.Counters.GetValueOrDefault("+1/+1") > 0 && g.TryFind(c.CardId) is { Zone: Zone.Battlefield } f)
            new CounterAction(c.CardId, "+1/+1", -1) { Seat = f.Player.Seat }.Apply(g);
        g.Notes.Add(Strings.Get("log.rules.prevented", new { card = c.Id.Name }));
        return true;
    }

    /// <summary>Whether damage from <paramref name="source"/> is prevented by "Prevent all (combat) damage that would be
    /// dealt this turn by ..." (Moment's Peace, Arachnogenesis, Obscuring Haze), unless it can't be (Questing Beast).</summary>
    public static bool Fogged(GameState g, GameCard source, bool combat)
    {
        if (Unpreventable(g, source, combat)) return false;
        if (combat && g.FogTurn == g.Turn) return true;
        if (!IsCreature(source) || g.TryFind(source.CardId) is not { } f) return false;
        return g.Fogs.Any(d => d.Turn == g.Turn && (combat || !d.CombatOnly) && d.Filter.Matches(source) && IsWhose(d.Whose, f.Player.Seat, d.Seat));
    }

    /// <summary>Questing Beast: "Combat damage that would be dealt by creatures you control can't be prevented."</summary>
    public static bool Unpreventable(GameState g, GameCard source, bool combat) =>
        combat && IsCreature(source) && g.TryFind(source.CardId) is { } f && StaticsOf<UnpreventableCombatEffect>(f.Player).Any();

    /// <summary>Vigor: the Vigor that prevents damage to <paramref name="c"/> ("another creature you control"), or null.</summary>
    public static GameCard? VigorFor(GameState g, GameCard c) =>
        IsCreature(c) && g.TryFind(c.CardId) is { Zone: Zone.Battlefield } f
            ? f.Player.Battlefield.FirstOrDefault(v => v != c && !v.FaceDown && Abilities(v).Any(a => a.Kind == AbilityKind.Static && a.Effects.OfType<VigorEffect>().Any()))
            : null;

    /// <summary>Vigor: <paramref name="n"/> damage to <paramref name="c"/> prevented, that many +1/+1 counters on it instead.</summary>
    public static void VigorCounters(GameState g, GameCard vigor, GameCard c, int n)
    {
        if (n <= 0 || g.TryFind(c.CardId) is not { Zone: Zone.Battlefield } f) return;
        var made = CountersMade(g, f.Player, n, "+1/+1", f.Player.Seat);
        new CounterAction(c.CardId, "+1/+1", made) { Seat = f.Player.Seat }.Apply(g);
        g.Notes.Add(Strings.Get("log.rules.vigor", new { source = vigor.Id.Name, card = c.Id.Name, n = made }));
        CountersPut(g, c, f.Player, made);
    }

    public static bool PreventsDamage(GameCard c) => c.Counters.GetValueOrDefault("shield") > 0 ||
        Abilities(c).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<PreventDamageEffect>().Any();

    /// <summary>"You may look at the top card of your library any time".</summary>
    public static bool SeesTop(GamePlayer p) => StaticsOf<LookTopEffect>(p).Any(e => !e.Attached)
        || p.Battlefield.Any(c => c.AttachedTo != null && Abilities(c).SelectMany(a => a.Effects).Any(e => e is LookTopEffect { Attached: true }));

    /// <summary>What lets <paramref name="p"/> cast (or, a land, play) <paramref name="card"/> from the top of their library
    /// (<see cref="CastFromTopEffect"/>): its name, or null. Also null when it isn't the top card.</summary>
    public static string? TopCastSource(GamePlayer p, GameCard card)
    {
        if (p.Library.Count == 0 || p.Library[0] != card) return null;
        var land = card.Info.FrontType.Contains("Land") && !card.Info.IsSpell;
        foreach (var s in p.Battlefield.Where(c => !c.FaceDown))
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<CastFromTopEffect>())
        {
            if (e.ChosenType && (s.ChosenMode is not { } type || !HasSubtype(card, type))) continue;
            if ((land ? e.Lands : e.Filter)?.Matches(card) == true) return s.Id.Name;
        }
        return null;
    }

    /// <summary>The top card of <paramref name="p"/>'s library when they may both see it and cast some cards from there.</summary>
    public static GameCard? CastableTop(GamePlayer p) =>
        p.Library.Count > 0 && SeesTop(p) && StaticsOf<CastFromTopEffect>(p).Any() ? p.Library[0] : null;

    public static IEnumerable<T> StaticsOf<T>(GamePlayer p) where T : Effect =>
        p.Battlefield.Where(c => !c.FaceDown).SelectMany(c => Abilities(c)).Concat(p.Emblems)
            .Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<T>();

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
        // Boon Reflection: twice that much; "... plus 1".
        foreach (var e in StaticsOf<LifeBoostEffect>(p).ToList())
            n = e.Times > 0 ? n * e.Times : n + e.Plus;
        p.Life += n;
        p.Stats.LifeGained += n;
        var firstGain = p.LifeGainedTurn != g.Turn;
        if (firstGain) (p.LifeGainedTurn, p.LifeGainedThisTurn) = (g.Turn, 0);
        p.LifeGainedThisTurn += n;
        foreach (var c in p.Battlefield.ToList())
        {
            var abilities = Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.LifeGained } lt && (firstGain || !lt.FirstEachTurn)) Queue(g, seat, c, i, null, n);
        }
        return n;
    }

    /// <summary>How many tokens are made when <paramref name="seat"/> would make <paramref name="n"/>: Doubling Season, Parallel Lives.</summary>
    public static int TokensMade(GameState g, int seat, int n)
    {
        foreach (var p in g.Players)
        foreach (var e in StaticsOf<TokenDoubleEffect>(p).ToList())
            if (e.AnyPlayer || p.Seat == seat) n *= 2;
        return n;
    }

    /// <summary>How many +1/+1 counters go on a permanent of <paramref name="controller"/>'s when <paramref name="n"/>
    /// would: Hardened Scales (one more), Doubling Season (twice). The one-more ones first: the order that makes the most.</summary>
    public static int CountersMade(GameState g, GamePlayer controller, int n, string kind = "+1/+1", int? actor = null)
    {
        if (n <= 0) return n;
        var boosts = g.Players.SelectMany(p => StaticsOf<CounterBoostEffect>(p).Where(e => e.ByYouAnyKind ? actor == p.Seat
                : kind == "+1/+1" && (e.AnyPlayer || p == controller)))
            .OrderBy(e => e.Twice).ToList();
        foreach (var e in boosts) n = e.Twice ? n * 2 : n + 1;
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
    /// <param name="n">How much damage it dealt that player (X: "put that many +1/+1 counters on it").</param>
    public static void DealtCombatDamage(GameState g, GameCard card, GamePlayer controller, int toSeat, int n = 0)
    {
        // Steel Hellkite: "whose controller was dealt combat damage by this creature this turn".
        if (card.HitSeatsTurn != g.Turn) (card.HitSeats, card.HitSeatsTurn) = ([], g.Turn);
        card.HitSeats.Add(toSeat);
        Fire(g, TriggerEvent.DealsCombatDamage, card, controller, toSeat, n);
    }

    /// <summary>Combat damage <paramref name="card"/> dealt to a planeswalker of the player in <paramref name="toSeat"/>:
    /// "Whenever this creature deals combat damage to a player or planeswalker" only (not "to a player").</summary>
    public static void DealtCombatDamageToWalker(GameState g, GameCard card, GamePlayer controller, int toSeat)
    {
        var own = Abilities(card);
        for (var i = 0; i < own.Length; i++)
            if (own[i].Trigger is { Event: TriggerEvent.DealsCombatDamage, Self: true, Others: false, OrPlaneswalker: true } && ModeOk(card, own[i]))
                Queue(g, controller.Seat, card, i, card.CardId, eventSeat: toSeat);
    }

    /// <summary>Damage an ability of <paramref name="source"/> dealt to a player (not combat damage): "Whenever this
    /// creature deals damage to an opponent" (Hypnotic Specter). Combat damage goes through <see cref="DealtCombatDamage"/>.</summary>
    public static void DealtDamage(GameState g, GameCard source, int toSeat)
    {
        if (g.TryFind(source.CardId) is not { Zone: Zone.Battlefield } f) return;
        var own = Abilities(source);
        for (var i = 0; i < own.Length; i++)
            if (own[i].Trigger is { Event: TriggerEvent.DealsCombatDamage, Self: true, AnyDamage: true } t && !(t.ToOpponent && toSeat == f.Player.Seat) && ModeOk(source, own[i]))
                Queue(g, f.Player.Seat, source, i, source.CardId, eventSeat: toSeat);
        // Francisco, Fowl Marauder: "Whenever one or more Pirates you control deal damage to a player".
        foreach (var c in f.Player.Battlefield.ToList())
        {
            var abilities = Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.CombatDamagePlayer, AnyDamage: true } t && t.Filter?.Matches(source) != false && ModeOk(c, abilities[i]))
                    Queue(g, f.Player.Seat, c, i, null, eventSeat: toSeat);
        }
    }

    /// <summary>Damage <paramref name="n"/> dealt by <paramref name="source"/> to a creature <paramref name="to"/> (or the
    /// player in <paramref name="toSeat"/>): "Whenever this creature is dealt damage, create that many ..." (Hornet Nest),
    /// "Whenever this creature deals combat damage to a creature, destroy that creature" (Stinkweed Imp), "Whenever
    /// enchanted creature deals damage, you gain that much life" (Armadillo Cloak). X is how much.</summary>
    public static void Damaged(GameState g, GameCard source, GameCard? to, int toSeat, int n, bool combat)
    {
        if (n <= 0) return;
        GamePlayer Holder(GameCard c) => g.TryFind(c.CardId) is { } f ? (f.Zone == Zone.Battlefield ? f.Player : g.Player(c.Owner)) : g.Player(c.Owner);
        RefreshGrants(g);
        if (to != null)
        {
            var own = Abilities(to);
            for (var i = 0; i < own.Length; i++)
                if (own[i].Trigger is { Event: TriggerEvent.IsDealtDamage, Self: true } && ModeOk(to, own[i]))
                    Queue(g, Holder(to).Seat, to, i, to.CardId, n, Holder(source).Seat);
        }
        bool Counts(TriggerSpec t) => (!t.CombatOnly || combat) && (!t.ToCreature || to != null && IsCreature(to)) && (!t.ToBlocker || to != null && source.BlockedTurn == g.Turn && source.BlockedBy.Contains(to.CardId));
        {
            var own = Abilities(source);
            for (var i = 0; i < own.Length; i++)
                if (own[i].Trigger is { Event: TriggerEvent.DealsDamage, Self: true } t && Counts(t) && ModeOk(source, own[i])
                    && !(t.OneOrMore && !g.TriggeredTogether.Add((source.CardId, i))))
                    Queue(g, Holder(source).Seat, source, i, to?.CardId ?? source.CardId, n, to == null ? toSeat : null);
        }
        // Its aura or equipment: "Whenever enchanted creature deals damage".
        foreach (var p in g.Players)
        foreach (var s in p.Battlefield.Where(s => s.AttachedTo == source.CardId).ToList())
        {
            var abilities = Abilities(s);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.DealsDamage, Host: true } t && Counts(t) && ModeOk(s, abilities[i]))
                    Queue(g, p.Seat, s, i, source.CardId, n, to == null ? toSeat : null);
        }
    }

    /// <summary>A card was cycled: "When you cycle this card, ..." (Resounding Thunder, Krosan Tusker).</summary>
    public static void Cycled(GameState g, int seat, GameCard card)
    {
        var own = card.Info.Abilities;
        for (var i = 0; i < own.Length; i++)
            if (own[i].Trigger is { Event: TriggerEvent.Cycled }) Queue(g, seat, card, i, card.CardId);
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

    /// <summary>Move the active player's turn forward to <paramref name="to"/> (never back), with what happens as each
    /// phase on the way begins: main phase (first and second) and beginning-of-combat triggers, the end step's (delayed ones included).
    /// The draw step's triggers wait for the turn's draw (see <see cref="DrawStep"/>).</summary>
    public static void ToPhase(GameState g, TurnPhase to)
    {
        // What the second main phase brings when the turn goes straight through it (combat, then "next turn"): the player
        // hasn't seen it yet, so it stays to be done, like the end step's.
        HashSet<int> unseen = [];
        while (g.Phase < to)
        {
            g.Phase++;
            switch (g.Phase)
            {
                case TurnPhase.Main1:
                    TurnEvent(g, TriggerEvent.MainPhase, g.ActiveSeat);
                    ParadigmCopies(g, g.ActiveSeat);
                    break;
                case TurnPhase.Combat:
                    TurnEvent(g, TriggerEvent.BeginCombat, g.ActiveSeat);
                    break;
                case TurnPhase.Main2:
                    var waiting = g.Pending.Select(t => t.Id).ToHashSet();
                    TurnEvent(g, TriggerEvent.SecondMain, g.ActiveSeat);
                    unseen = g.Pending.Select(t => t.Id).Where(id => !waiting.Contains(id)).ToHashSet();
                    break;
                case TurnPhase.End:
                    g.WaitingBeforeEndStep = g.Pending.Select(t => t.Id).Where(id => !unseen.Contains(id)).ToHashSet();
                    // "At the beginning of the next end step" (Grave Betrayal).
                    FireDelayed(g, upkeep: false);
                    TurnEvent(g, TriggerEvent.EndStep, g.ActiveSeat);
                    break;
            }
        }
    }

    /// <summary>The delayed triggers whose time has come, except those of players who are out: the next end step's, or
    /// (<paramref name="upkeep"/>) the next turn's upkeep's.</summary>
    public static void FireDelayed(GameState g, bool upkeep)
    {
        foreach (var d in g.Delayed.Where(d => d.NextUpkeep == upkeep && !g.Player(d.Seat).Lost))
        {
            g.Pending.Add(d with { Turn = g.Turn });
            g.Triggered.Add(d.Name);
        }
        g.Delayed.RemoveAll(d => d.NextUpkeep == upkeep);
    }

    /// <summary>The active player did something only done in a main phase (played a land, cast a sorcery-speed spell):
    /// before combat that is the first main phase, during combat the second (combat is over).</summary>
    /// <summary>Paradigm: "you may cast a copy of it from exile without paying its mana cost at the beginning of each of
    /// your first main phases": a copy of each, asked as an optional ability.</summary>
    private static void ParadigmCopies(GameState g, int seat)
    {
        foreach (var id in g.Player(seat).Paradigms)
        {
            if (g.TryFind(id) is not { Zone: Zone.Exile } f || f.Card.Info.Abilities.FirstOrDefault(a => a.Kind == AbilityKind.Spell) is not { } spell) continue;
            Custom(g, seat, f.Card, spell with { Kind = AbilityKind.Triggered, Optional = true, Text = Strings.Get("rules.paradigm", new { text = spell.Text }),
                Effects = [new ParadigmCastEffect(), .. spell.Effects] });
        }
    }

    public static void MainPhase(GameState g) =>
        ToPhase(g, g.Phase == TurnPhase.Combat ? TurnPhase.Main2 : TurnPhase.Main1);

    /// <summary>"Skip your draw step" (Wild Wasteland).</summary>
    public static bool SkipsDraw(GamePlayer p) =>
        p.Battlefield.Any(c => Abilities(c).Any(a => a.Kind == AbilityKind.Static && a.Effects.OfType<SkipDrawEffect>().Any()));

    /// <summary>Ruxa: damage assigned as though it weren't blocked.</summary>
    public static bool AssignsAsUnblocked(GameState g, GamePlayer controller, GameCard c) =>
        StaticsOf<UnblockedDamageEffect>(controller).Any(e => !e.Self && e.Filter.Matches(c))
        || Abilities(c).Any(a => a.Kind == AbilityKind.Static && a.Effects.OfType<UnblockedDamageEffect>().Any(e => e.Self));

    /// <summary>Chromatic Orrery: mana spent as though it were any color: colored symbols are paid like generic.</summary>
    public static ManaPayment.Cost AnyColor(GameState g, GamePlayer p, ManaPayment.Cost cost)
    {
        if (StaticsOf<AnyColorSpendEffect>(p).Any() && cost.Pips.Length > 0)
        {
            // Any color, but {S} still has to come from a snow source.
            var snow = cost.Pips.Where(pp => pp.Colors == "S").ToArray();
            return cost with { Generic = cost.Generic + cost.Pips.Length - snow.Length, Pips = snow };
        }
        // K'rrik, Son of Yawgmoth: "For each {B} in a cost, you may pay 2 life rather than pay that mana."
        var phy = StaticsOf<PhyrexianColorEffect>(p).Select(e => e.Color).ToHashSet();
        if (phy.Count > 0 && cost.Pips.Any(pp => pp.Colors.Length == 1 && phy.Contains(pp.Colors[0])))
            return cost with { Pips = cost.Pips.Select(pp => pp.Colors.Length == 1 && phy.Contains(pp.Colors[0]) ? pp with { OrLife = true } : pp).ToArray() };
        return cost;
    }

    /// <summary>The effects of <paramref name="p"/>'s permanents that make this spell cost less.</summary>
    private static IEnumerable<CostReduceEffect> CostReducers(GamePlayer p, GameCard card)
    {
        foreach (var s in p.Battlefield.Where(c => !c.FaceDown))
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<CostReduceEffect>())
        {
            // Sage of the Beyond: a foretold card, a commander, flashback...
            if (e.NotFromHand && p.Hand.Contains(card)) continue;
            if (e.ChosenType && !(s.ChosenMode is { } t && CardFilter.Parse(t).Matches(card))) continue;
            if (e.Filter?.Matches(card) ?? e.ChosenType) yield return e;
        }
    }

    /// <summary>The cost with the colored mana the spell costs less taken off (Morophon, Ragemonger). Before anything that
    /// turns its colored symbols into generic mana; <see cref="CostReduction"/> is the generic part.</summary>
    public static ManaPayment.Cost ReduceColored(GamePlayer p, GameCard card, ManaPayment.Cost cost)
    {
        var less = CostReducers(p, card).Where(e => e.Colored != null).ToLookup(e => e.ColoredOnly, e => e.Colored);
        return ManaPayment.LessColored(cost, string.Concat(less[true]), string.Concat(less[false]));
    }

    /// <summary>How much mana a cost comes to for this spell, with everything that makes it cost less.</summary>
    public static int ReducedTotal(GameState g, GamePlayer p, GameCard card, ManaPayment.Cost cost)
    {
        cost = ReduceColored(p, card, cost);
        return Math.Max(0, cost.Generic - CostReduction(g, p, card)) + cost.Pips.Length;
    }

    /// <summary>Generic mana a spell costs less: Foundry Inspector, Cloud Key, affinity for artifacts (its own or
    /// Mycosynth Golem's), undaunted.</summary>
    public static int CostReduction(GameState g, GamePlayer p, GameCard card)
    {
        var n = CostReducers(p, card).Sum(e => e.N);
        foreach (var e in card.Info.Abilities.Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<SelfCostReduceEffect>())
            if (g.Players.Sum(q => q.Graveyard.Count(e.Filter.Matches)) >= e.Min) n += e.N;
        // Affinity for Slivers counts Slivers; Mycosynth Golem's grant (and an unreadable one) counts artifacts.
        if (card.Info.AffinityFor is { } aff) n += p.Battlefield.Count(c => !c.FaceDown && aff.Matches(c));
        else if (card.Info.Keywords.Contains("affinity") || StaticsOf<AffinityGrantEffect>(p).Any(e => e.Filter.Matches(card)))
            n += p.Battlefield.Count(c => c.Type.Contains("Artifact"));
        // Undaunted: {1} less for each opponent still in the game.
        if (card.Info.Keywords.Contains("undaunted")) n += g.Players.Count(q => q != p && !q.Lost);
        // "{1} less to cast for each creature in your party". A card cast from the graveyard has left it by then.
        if (card.Info.CostLess is { } less && !card.FaceDown)
            n += less.N * (CountX(g, p.Seat, less.Per, card) - (less.Per is { Graveyard: true, Yours: { } gf } && p.Graveyard.Contains(card) && gf.Matches(card) ? 1 : 0));
        return n;
    }

    public static readonly string[] PartyTypes = ["Cleric", "Rogue", "Warrior", "Wizard"];

    /// <summary>How many creatures are in a player's party: up to one each of Cleric, Rogue, Warrior and Wizard. One that is
    /// several of those (a changeling) counts as only one, whichever makes the party largest.</summary>
    public static int PartySize(GamePlayer p)
    {
        var roles = p.Battlefield.Where(c => !c.FaceDown && IsCreature(c))
            .Select(c => Enumerable.Range(0, PartyTypes.Length).Where(i => HasSubtype(c, PartyTypes[i])).ToArray()).Where(r => r.Length > 0);
        // The sets of roles (as bits) that the creatures so far can fill.
        HashSet<int> filled = [0];
        foreach (var creature in roles)
            filled.UnionWith(filled.SelectMany(f => creature.Select(i => f | 1 << i)).ToList());
        return filled.Max(f => System.Numerics.BitOperations.PopCount((uint)f));
    }

    /// <summary>The permanent that lets this spell be cast for free now, if any (Darksteel Monolith, or the one its own condition asks for).</summary>
    public static GameCard? FreeCastBy(GameState g, GamePlayer p, GameCard card, Zone zone) =>
        // Obscuring Haze: "If you control a commander, you may cast this spell without paying its mana cost": that commander.
        zone == Zone.Hand && card.Info.FreeIfCommander ? p.Battlefield.FirstOrDefault(c => c.IsCommander && !c.FaceDown)
        // Massacre: your Swamp, while an opponent has a Plains.
        : zone == Zone.Hand && card.Info.FreeIfLands is { } lands ? lands.Met(g, p)
        : zone == Zone.Hand && (card.Info.Colors ?? "x") == "" && !card.Info.FrontType.Contains("Land")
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
        if (c.Counters.GetValueOrDefault("shield") <= 0 || g.TryFind(c.CardId) is not { Zone: Zone.Battlefield } f) return UmbraArmor(g, c);
        new CounterAction(c.CardId, "shield", -1) { Seat = f.Player.Seat }.Apply(g);
        g.Notes.Add(Strings.Get("log.rules.shield", new { card = c.Id.Name }));
        return true;
    }

    /// <summary>Umbra armor (totem armor): "If enchanted creature would be destroyed, instead remove all damage from it and
    /// destroy this Aura." True if an Aura on it did.</summary>
    public static bool UmbraArmor(GameState g, GameCard c)
    {
        if (g.TryFind(c.CardId) is not { Zone: Zone.Battlefield }) return false;
        var umbra = g.Players.SelectMany(p => p.Battlefield).FirstOrDefault(a => a.AttachedTo == c.CardId && !a.FaceDown
            && (a.Info.Keywords.Contains("umbra") || a.Info.Keywords.Contains("totem")));
        if (umbra == null) return false;
        c.Boosts.RemoveAll(b => b.Damage);
        g.Notes.Add(Strings.Get("log.rules.umbraArmor", new { card = c.Id.Name, aura = umbra.Id.Name }));
        new MoveAction(umbra.CardId, Zone.Graveyard) { Seat = g.Find(umbra.CardId).Player.Seat }.Apply(g);
        return true;
    }

    /// <summary>Ghostly Prison: an attacker's controller is asked to pay for it; skipping takes it out of combat.</summary>
    public static void AttackTax(GameState g, GameCard card, GamePlayer controller)
    {
        var defender = card.AttackTarget ?? (g.Players.Count == 2 ? g.Players.First(q => q != controller).Seat : (int?)null);
        if (defender is not { } d) return;
        foreach (var s in g.Player(d).Battlefield.Where(s => !s.FaceDown))
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<AttackTaxEffect>())
        {
            var text = Strings.Get("rules.attackTax", new { cost = e.Cost, card = card.Id.Name, by = s.Id.Name });
            g.Pending.Add(new PendingTrigger(g.NextPendingId++, controller.Seat, s.CardId, s.Id.Name, s.Info, -1, card.CardId,
                Custom: new Ability(AbilityKind.Triggered, text, [new PayEffect(e.Cost)], true, []) { OnSkip = [new LeaveCombatEffect(card.CardId)] }) { Turn = g.Turn });
            g.Triggered.Add(s.Id.Name);
        }
    }

    /// <summary>Regeneration: a creature with a shield from "Regenerate this creature" this turn isn't destroyed; it is
    /// tapped, its damage is removed, and it leaves combat instead. True if so.</summary>
    public static bool Regenerated(GameState g, GameCard c)
    {
        if (c.RegenTurn != g.Turn || c.RegenShields <= 0 || g.TryFind(c.CardId) is not { Zone: Zone.Battlefield }) return false;
        c.RegenShields--;
        c.Tapped = true;
        c.Boosts.RemoveAll(b => b.Damage);
        c.AttackTarget = null;
        c.Blocking = null;
        g.Notes.Add(Strings.Get("log.rules.regenerated", new { card = c.Id.Name }));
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
    public static void TakeControl(GameState g, int seat, GameCard c, int? whileSource, bool forever = false)
    {
        if (g.TryFind(c.CardId) is not { Zone: Zone.Battlefield } f) return;
        var from = f.Player.Seat;
        if (from != seat) new MoveAction(c.CardId, Zone.Battlefield, seat) { Seat = seat }.Apply(g);
        c.ControlReturnSeat = c.ControlReturnSeat != 0 ? c.ControlReturnSeat : from;
        c.ControlWhileTapped = c.ControlWhoeverHasIt = false;
        if (forever) (c.ControlUntilGone, c.ControlUntilTurn, c.ControlReturnSeat) = (null, 0, 0);
        else if (whileSource != null) c.ControlUntilGone = whileSource;
        else c.ControlUntilTurn = g.Turn;
        g.Notes.Add(Strings.Get("log.rules.gainedControl", new { player = g.Name(seat), card = c.Id.Name }));
    }

    /// <summary>Control taken "for as long as you control Kellogg": back when <paramref name="gone"/> isn't under
    /// <paramref name="byWhom"/>'s control any more.</summary>
    public static void ControlEnds(GameState g, int gone, int? byWhom = null)
    {
        foreach (var c in g.Players.SelectMany(p => p.Battlefield).Where(c => c.ControlUntilGone == gone).ToList())
        {
            if (byWhom != null && (c.ControlWhoeverHasIt || g.TryFind(c.CardId)?.Player.Seat != byWhom)) continue;
            ReturnControl(g, c);
        }
    }

    public static void ReturnControl(GameState g, GameCard c)
    {
        var back = c.ControlReturnSeat;
        (c.ControlUntilGone, c.ControlUntilTurn, c.ControlReturnSeat) = (null, 0, 0);
        c.ControlWhileTapped = c.ControlWhoeverHasIt = false;
        if (back == 0 || g.TryFind(c.CardId) is not { Zone: Zone.Battlefield } f || f.Player.Seat == back) return;
        new MoveAction(c.CardId, Zone.Battlefield, back) { Seat = f.Player.Seat }.Apply(g);
        g.Notes.Add(Strings.Get("log.rules.controlBack", new { card = c.Id.Name, player = g.Name(back) }));
    }

    /// <summary><paramref name="f"/> matches <paramref name="c"/>, "modified" included (counters, Equipment, or an Aura
    /// its controller controls).</summary>
    public static bool Matches(GameState g, CardFilter f, GameCard c) => f.Matches(c) && (!f.Modified || IsModified(g, c));

    /// <summary>As <see cref="MatchesNow"/>, but "with power 4 or greater" looks at the power it
    /// has now, with what it gets until end of turn and from other permanents. Not for what decides power itself.</summary>
    public static bool MatchesWithStats(GameState g, CardFilter f, GameCard c)
    {
        if (f.Stat == null || g.TryFind(c.CardId) is not { Zone: Zone.Battlefield } at) return MatchesNow(g, f, c);
        return MatchesNow(g, f with { Stat = null }, c)
            && (f.Stat == "power" ? Power(g, at.Player, c) : Toughness(g, at.Player, c, false)) is { } n && (f.StatLess ? n <= f.StatN : n >= f.StatN);
    }

    public static bool IsModified(GameState g, GameCard c) =>
        c.Counters.Any(kv => kv.Value > 0) || g.TryFind(c.CardId) is { } f && g.Players.Any(p => p.Battlefield.Any(a => a.AttachedTo == c.CardId
            && (a.Type.Contains("Equipment") || a.Type.Contains("Aura") && p == f.Player)));

    public static bool IsWhose(Whose whose, int seat, int relativeTo) => whose switch
    {
        Whose.You => seat == relativeTo,
        Whose.Opponents => seat != relativeTo,
        _ => true,
    };

    public static bool IsCreature(GameCard c) => c.FaceDown || c.Type.Contains("Creature");
    public static bool IsPlaneswalker(GameCard c) => !c.FaceDown && c.Type.Contains("Planeswalker");

    // ---- Events ----

    /// <summary>A card arrived on the battlefield: "enters tapped", counters it enters with, loyalty, then triggers.</summary>
    /// <param name="asItIs">What it may enter as a copy of (<see cref="EntersAsCopyEffect"/>) has been asked. Until it is
    /// answered, none of this is done.</param>
    public static void Entered(GameState g, GameCard card, GamePlayer controller, bool asItIs = false)
    {
        if (!asItIs)
        {
            card.EnteredTurn = g.Turn;
            card.Stamp = g.NextStamp++;
            if (AskWhatToCopy(g, card, controller)) return;
        }
        // First: Spark Double enters with an additional one.
        if (card.Info.Loyalty is { } loyalty && int.TryParse(loyalty, out var l) && !card.Counters.ContainsKey("loyalty"))
            card.Counters["loyalty"] = l;
        var landTypes = ManaPayment.AllLandTypes(g);
        foreach (var e in Abilities(card).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects))
        {
            if (e is EntersTappedEffect { RevealFromHand: { } rf })
            {
                if (controller.Hand.FirstOrDefault(rf.Matches) is { } shown)
                    g.Notes.Add(Strings.Get("log.rules.revealedFor", new { card = shown.Id.Name, land = card.Id.Name }));
                else card.Tapped = true;
            }
            else if (e is EntersTappedEffect { PayLife: > 0 } pl)
            {
                // Shock lands: tapped, and its controller may pay the life to untap it.
                card.Tapped = true;
                Custom(g, controller.Seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.payToUntap", new { n = pl.PayLife, card = card.Id.Name }),
                    [new LifeEffect(Who.You, -pl.PayLife), new TapEffect(new CardRef(Self: true), false)], true, [], Optional: true));
            }
            else if (e is EntersTappedEffect { MinOpponents: > 0 } mo)
                card.Tapped |= g.Players.Count(o => o != controller && !o.Lost) < mo.MinOpponents;
            else if (e is EntersTappedEffect t)
                card.Tapped |= t.Unless == null || controller.Battlefield.Count(c => c != card && t.Unless.Matches(c, landTypes)) < t.Count;
            if (e is EntersPreparedEffect) Preparing.Set(g, card, true);
            if (e is EntersWithCountersEffect w && (!w.Escaped || card.EscapedTurn == g.Turn))
            {
                var n = w.XLife ? Math.Max(0, controller.Life) : w.PerKick ? card.Kicked
                    : w.PerOther is { } po ? controller.Battlefield.Count(c => c != card && po.Matches(c)) + (w.AlsoGraveyard ? controller.Graveyard.Count(po.Matches) : 0)
                    : w.PerGraveyard is { } pg ? controller.Graveyard.Count(pg.Matches)
                    : w.PerX is { } wx ? CountX(g, controller.Seat, wx, card)
                    : w.CastX ? card.CastX + (w.PlusManaValue ? (int)card.Info.ManaValue : 0)
                    : w.N;
                n = CountersMade(g, controller, n, w.Kind, controller.Seat);
                if (n > 0) card.Counters[w.Kind] = card.Counters.GetValueOrDefault(w.Kind) + n;
            }
        }
        if (card.Tapped) g.Notes.Add(Strings.Get("log.rules.enteredTapped", new { card = card.FaceDown ? Strings.Get("card.aFaceDown") : card.Id.Name }));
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
        if (!IsCreature(card)) return;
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
    public static void CountersPut(GameState g, GameCard card, GamePlayer controller, int n = 1) => Fire(g, TriggerEvent.CountersPut, card, controller, x: n);

    /// <summary>Monstrosity done: "When this creature becomes monstrous" triggers.</summary>
    public static void BecameMonstrous(GameState g, GameCard card, GamePlayer controller) => Fire(g, TriggerEvent.Monstrous, card, controller);

    // ---- Classes ----

    /// <summary>A Class became level <paramref name="n"/>: its "When this Class becomes level N" triggers.</summary>
    public static void LeveledUp(GameState g, GameCard card, GamePlayer controller, int n)
    {
        g.Notes.Add(Strings.Get("log.rules.level", new { card = card.Id.Name, n }));
        var abilities = Abilities(card);
        for (var i = 0; i < abilities.Length; i++)
            if (abilities[i].Trigger is { Event: TriggerEvent.LevelUp, Level: { } l } && l == n)
                Queue(g, controller.Seat, card, i, card.CardId);
    }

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
            crime = picked[i].Any(id => id < 0 ? -id != seat : AbilityTarget.Find(g, id) is { } at ? at.Seat != seat : g.TryFind(id) is { } f && f.Player.Seat != seat);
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
        controller.Stats.CreaturesLost++;
        if (controller.DiedTypesTurn != g.Turn) (controller.DiedTypes, controller.DiedTypesTurn) = ([], g.Turn);
        foreach (var t in Subtypes(card)) controller.DiedTypes.Add(t);
        if (IsChangeling(card)) controller.DiedTypes.Add("*"); // every creature type
        Fire(g, TriggerEvent.Dies, card, controller);
        ReturnsAfterDying(g, card, controller);
        Recovers(g, card);
        Fire(g, TriggerEvent.LeavesBattlefield, card, controller);
    }

    /// <summary>Auras attached to <paramref name="host"/> (they go to the graveyard when it leaves). Equipment stays.</summary>
    public static List<GameCard> AurasOn(GameState g, GameCard host) => g.Players.SelectMany(p => p.Battlefield)
        .Where(c => c.AttachedTo == host.CardId && (c.Info.FrontType + c.ExtraTypes).Contains("Aura")).ToList();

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
        if (LostKeyword(g, c, "haste")) return false;
        if (c.Info.Keywords.Contains("haste") || c.SuspendHaste || c.TempKeywords.Contains("haste") || Granted(g, c, "haste")) return true;
        bool Grants(GameCard s, Regex r) => Abilities(s).Any(a => a.Kind == AbilityKind.Static && r.IsMatch(a.Text));
        return g.Players.SelectMany(p => p.Battlefield).Any(a => a.AttachedTo == c.CardId && Grants(a, AttachedHaste))
               || controller.Battlefield.Any(s => s != c && Grants(s, LordHaste));
    }

    // ---- Keywords ----

    /// <summary>Printed, gained until end of turn, or given by another card ("Rats you control have deathtouch",
    /// "Equipped creature has trample").</summary>
    public static bool HasKeyword(GameState g, GameCard c, string keyword) =>
        (c.Info.Keywords.Contains(keyword) || c.TempKeywords.Contains(keyword) || c.AnimatedKeywords.Contains(keyword) || c.Counters.GetValueOrDefault(keyword) > 0 || Granted(g, c, keyword))
        && !LostKeyword(g, c, keyword);

    private static bool Granted(GameState g, GameCard c, string keyword) => GrantedKeywords(g, c).Contains(keyword);

    /// <summary>Keywords other cards give it, once for each card giving it ("poisonous 1" twice with two Virulent Slivers).</summary>
    private static IEnumerable<string> GrantedKeywords(GameState g, GameCard c)
    {
        if (c.TrueInfo != null) yield break; // Turn to Frog: lost them all
        var controller = g.TryFind(c.CardId)?.Player;
        foreach (var p in g.Players)
        foreach (var s in p.Battlefield.Concat(p.Graveyard))
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<GrantKeywordEffect>())
        {
            if (e.OnlySelf && s != c || e.Condition is { } cond && !Holds(g, p, cond, s)) continue;
            // Anger: only from the graveyard; the others only from the battlefield.
            if (e.FromGraveyard != p.Graveyard.Contains(s)) continue;
            if (e.ChosenType && (s.ChosenMode is not { } ct || !HasSubtype(c, ct))) continue;
            if (e.Attached ? s.AttachedTo == c.CardId
                    : (p == controller || e.AllPlayers) && (!e.Other || s != c) && (IsCreature(c) || e.OnlySelf || NonCreatureGrant(e)) && (e.Filter is not { } ef || Matches(g, ef, c)))
                foreach (var k in e.Keywords) yield return k;
        }
        // Emblems (Nissa: "Lands you control have indestructible.").
        foreach (var p in g.Players.Where(p => p == controller))
        foreach (var e in p.Emblems.Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<GrantKeywordEffect>())
            if ((IsCreature(c) || NonCreatureGrant(e)) && (e.Filter is not { } ef || Matches(g, ef, c)))
                foreach (var k in e.Keywords) yield return k;
    }

    /// <summary>"Lands you control have indestructible": a grant to permanents that aren't creatures.</summary>
    private static bool NonCreatureGrant(GrantKeywordEffect e) =>
        e.Filter is { Types.Length: > 0 } f && f.Types.All(t => t.ToLowerInvariant() is "land" or "artifact" or "enchantment" or "forest" or "plains" or "island" or "swamp" or "mountain")
        // Innkeeper's Talent: "Permanents you control with counters on them have ward {1}".
        || e.Filter is { Types.Length: 0 } pf && pf.NoneOf.Contains("Instant");

    /// <summary>Every keyword it has right now, printed, gained until end of turn or given by another card, each
    /// once. Keyword counters (a flying counter) are left to <see cref="GameCard.Counters"/>.</summary>
    public static string[] KeywordsOf(GameState g, GameCard c) =>
        c.Info.Keywords.Concat(c.TempKeywords).Concat(c.AnimatedKeywords).Concat(GrantedKeywords(g, c)).Distinct().Where(k => !LostKeyword(g, c, k)).ToArray();

    /// <summary>How many instances of a keyword it has, for keywords that trigger once for each (prowess, extort): every one
    /// printed, gained and given by another card.</summary>
    public static int KeywordCount(GameState g, GameCard c, string keyword) =>
        LostKeyword(g, c, keyword) ? 0 : c.Info.Keywords.Concat(c.TempKeywords).Concat(c.AnimatedKeywords).Concat(GrantedKeywords(g, c)).Count(k => k == keyword);

    /// <summary>The total N of a keyword with a number, printed or given ("poisonous 1", "afflict 2"); 0 if it has none.</summary>
    public static int KeywordAmount(GameState g, GameCard c, string keyword) =>
        LostKeyword(g, c, keyword) ? 0 : c.Info.Keywords.Concat(c.TempKeywords).Concat(GrantedKeywords(g, c))
            .Sum(k => k.StartsWith(keyword + " ") && int.TryParse(k[(keyword.Length + 1)..], out var n) ? n : 0);

    // ---- Protection ----

    /// <summary>What <paramref name="c"/> has protection from ("black", "creatures", "Demons", "everything").</summary>
    public static IEnumerable<string> Protections(GameState g, GameCard c) =>
        KeywordsOf(g, c).Where(k => k.StartsWith("protection from ")).Select(k => k["protection from ".Length..]);

    /// <summary>What <paramref name="c"/> is protected from that <paramref name="source"/> is, or null: it can't be
    /// targeted, dealt damage, enchanted or equipped, or blocked by such a source (DEBT).</summary>
    public static string? ProtectedFrom(GameState g, GameCard c, GameCard? source) =>
        source == null || source.CardId == c.CardId ? null : Protections(g, c).FirstOrDefault(q => HasQuality(source, q));

    private static readonly Dictionary<string, char> ColorOf = new(StringComparer.OrdinalIgnoreCase)
        { ["white"] = 'W', ["blue"] = 'U', ["black"] = 'B', ["red"] = 'R', ["green"] = 'G' };

    /// <summary>Whether <paramref name="s"/> is what protection is from: a color, "all colors", "multicolored",
    /// "everything", a card type or a subtype ("creatures", "Demons").</summary>
    private static bool HasQuality(GameCard s, string quality)
    {
        var colors = s.Colors;
        var distinct = colors.Where("WUBRG".Contains).Distinct().Count();
        var q = quality.ToLowerInvariant();
        if (q == "everything") return true;
        if (q == "all colors") return distinct > 0;
        if (q == "multicolored") return distinct > 1;
        if (q == "monocolored") return distinct == 1;
        if (q == "colorless") return distinct == 0;
        if (ColorOf.TryGetValue(q, out var col)) return colors.Contains(col);
        if (s.FaceDown) return q is "creatures" or "creature";
        return CardFilter.Parse(quality) is { Loose: false } f && (f.Types.Length > 0 || f.NoneOf.Length > 0) && f.Matches(s);
    }

    /// <summary>Auras and Equipment attached to something with protection from them fall off: an Aura goes to its
    /// owner's graveyard, Equipment stays where it is. Notes what fell off.</summary>
    public static void ProtectionFallOff(GameState g)
    {
        foreach (var p in g.Players)
        foreach (var a in p.Battlefield.Where(a => a.AttachedTo != null).ToList())
        {
            if (g.TryFind(a.AttachedTo!.Value) is not { Zone: Zone.Battlefield } host || ProtectedFrom(g, host.Card, a) is not { } q) continue;
            if (!a.Type.Contains("Aura") && !a.Type.Contains("Equipment")) continue;
            if (a.Type.Contains("Aura")) new MoveAction(a.CardId, Zone.Graveyard) { Seat = p.Seat }.Apply(g);
            else a.AttachedTo = null;
            g.Notes.Add(Strings.Get("log.rules.fellOff", new { card = a.Id.Name, host = host.Card.Id.Name, what = q }));
        }
    }

    /// <summary>Can be cast any time it could cast an instant: it has flash, or Quick Sliver ("Any player may cast
    /// Sliver spells as though they had flash").</summary>
    public static bool HasFlash(GameState g, GameCard card) => card.Info.Flash
        || g.Players.SelectMany(p => p.Battlefield).Where(s => !s.FaceDown)
            .SelectMany(s => Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects)).OfType<FlashGrantEffect>()
            .Any(e => e.Filter.Matches(card));

    /// <summary>Root Sliver: "This spell can't be countered", "Sliver spells can't be countered"; or cast with Cavern of Souls's mana.</summary>
    public static bool Uncounterable(GameState g, GameCard card) =>
        card.UncounterableCast
        || card.Info.Abilities.Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<UncounterableEffect>().Any(e => e.Filter == null)
        || g.Players.SelectMany(p => p.Battlefield).Where(s => !s.FaceDown)
            .SelectMany(s => Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects)).OfType<UncounterableEffect>()
            .Any(e => e.Filter?.Matches(card) == true);

    /// <summary>Hatchery Sliver: its kicker, or the replicate a card on the battlefield gives it ("Each Sliver spell you
    /// cast has replicate. The replicate cost is equal to its mana cost.").</summary>
    public static KickerInfo? KickerOf(GameState g, int seat, GameCard card) =>
        card.Info.Kicker ?? (card.Info.ManaCost is { Length: > 0 } cost && !card.Info.FrontType.Contains("Land")
            && g.Players.FirstOrDefault(p => p.Seat == seat) is { } p
            && p.Battlefield.Where(s => !s.FaceDown).SelectMany(s => Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects))
                .OfType<ReplicateGrantEffect>().Any(e => e.Filter.Matches(card))
            ? new KickerInfo(cost, true) { Replicate = true } : null);

    /// <summary>A kicker cost that isn't mana (Chocobo Kick: "Return a land you control to its owner's hand"): why
    /// <paramref name="p"/> can't pay it now (<paramref name="times"/> times), or null.</summary>
    public static string? KickerExtraProblem(GameState g, GamePlayer p, GameCard card, KickerInfo k, int times = 1) =>
        k.ExtraPick is { } pick && p.Cards(pick.Zone).Count(c => c != card && !c.FaceDown && pick.Filter.Matches(c)) < pick.Min * times
            || k.ExtraLife > 0 && p.Life < k.ExtraLife * times
            ? Strings.Get(k.Buyback ? "error.cast.buybackExtra" : k.Squad ? "error.cast.squadExtra" : "error.cast.kickerExtra", new { cost = k.Extra }) : null;

    /// <summary>Pays a kicker cost that isn't mana: the life now; the permanents to return or sacrifice are picked
    /// right away, before the spell resolves (it waits for that pick).</summary>
    private static bool IsInstantOrSorcery(GameCard c) => c.Info.FrontType.Contains("Instant") || c.Info.FrontType.Contains("Sorcery");

    /// <summary>Gift: the promised opponent draws a card, or creates the token (Food, Treasure, tapped Fish, Octopus).</summary>
    public static void GiveGift(GameState g, int seat, GameCard card)
    {
        if (card.Info.Kicker is not { Gift: { } gift, GiftEffect: { } give } || card.GiftSeat == 0
            || g.Players.FirstOrDefault(o => o.Seat == card.GiftSeat) is not { } to) return;
        card.GiftSeat = 0;
        give.Apply(new EffectContext { G = g, Seat = to.Seat, Source = card, Answers = [], Seed = 0 });
        g.Notes.Add(Strings.Get("log.rules.gift", new { player = to.Name, gift, card = card.Id.Name }));
    }

    public static void PayKickerExtra(GameState g, GamePlayer p, GameCard card, KickerInfo k, int times = 1)
    {
        if (k.ExtraLife > 0)
        {
            p.Life -= k.ExtraLife * times;
            g.Notes.Add(Strings.Get("log.rules.paidLife", new { player = p.Name, n = k.ExtraLife * times }));
        }
        // Gift: the opponent it's promised to (picked now when there's more than one); permanents give it now.
        if (k.Gift != null)
        {
            var opponents = g.Players.Where(o => o.Seat != p.Seat && !o.Lost).ToList();
            card.GiftSeat = opponents.Count == 1 ? opponents[0].Seat : 0;
            if (opponents.Count > 1)
                Custom(g, p.Seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.giftTo", new { gift = k.Gift }), [new SetGiftEffect(0)], true,
                    [new ChoiceSpec(ChoiceKind.Player, "an opponent", CardFilter.Any, Zone.Battlefield, Whose.Opponents, 1, 1)]));
            else if (!IsInstantOrSorcery(card)) GiveGift(g, p.Seat, card);
        }
        if (k.ExtraPick is not { } pick) return;
        var cost = k.Extra;
        // All the cards for a cost paid more than once (squad) are picked together.
        if (times > 1)
        {
            cost = Strings.Get("rules.costTimes", new { cost, n = times });
            pick = pick with { Min = pick.Min * times, Max = pick.Max * times, Prompt = Strings.Get("rules.costTimes", new { cost = pick.Prompt, n = times }) };
        }
        Effect pay = k.ExtraReturn ? new MoveEffect(new CardRef(0), Zone.Hand)
            : pick.Zone == Zone.Hand ? new DiscardChosenEffect(0)
            : pick.Zone == Zone.Graveyard ? new ExileFromGraveyardEffect(0) : new SacrificeEffect(new CardRef(0));
        Custom(g, p.Seat, card, new Ability(AbilityKind.Triggered, Strings.Get(k.Buyback ? "rules.buybackCost" : k.Squad ? "rules.squadCost" : "rules.kickerCost", new { cost }), [pay], true, [pick])
            { OnSkip = k.Buyback ? [new ForgoBuybackEffect()] : k.Squad ? [new ForgoSquadEffect()] : null });
    }

    /// <summary>Why <paramref name="blocker"/> can't block <paramref name="attacker"/>, or null: "can't be blocked this
    /// turn", landwalk (the defender controls that land type), flying (needs flying or reach).</summary>
    public static string? CantBlock(GameState g, GameCard attacker, GameCard blocker, GamePlayer defender)
    {
        var name = attacker.FaceDown ? Strings.Get("card.aFaceDown") : attacker.Id.Name;
        if (Cants(g, blocker).Any(e => e.Block)) return Strings.Get("error.block.cant", new { card = blocker.FaceDown ? Strings.Get("card.aFaceDown") : blocker.Id.Name });
        if (attacker.UnblockableTurn == g.Turn || attacker.UnblockableUntil != 0) return Strings.Get("error.block.unblockable", new { card = name });
        // Decayed: "It can't block."
        if (blocker.CantBlockTurn == g.Turn || HasKeyword(g, blocker, "decayed")) return Strings.Get("error.block.cant", new { card = blocker.FaceDown ? Strings.Get("card.aFaceDown") : blocker.Id.Name });
        // "This creature can't be blocked", "... by creatures with power 2 or less", Den Protector.
        if (g.TryFind(attacker.CardId) is { } eva && g.TryFind(blocker.CardId) is { } evb)
            foreach (var e in Abilities(attacker).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<EvasionEffect>())
            {
                var bp = Power(g, evb.Player, blocker) ?? 0;
                var than = e.ThanSelf ? Power(g, eva.Player, attacker) ?? 0 : e.Power;
                if (than == null || (e.Less ? e.ThanSelf ? bp < than : bp <= than : e.ThanSelf ? bp > than : bp >= than))
                    return Strings.Get("error.block.evasion", new { card = name });
            }
        // Champion of Lambholt: not by creatures with less power than it has.
        if (g.TryFind(attacker.CardId) is { } atf && g.TryFind(blocker.CardId) is { } blf)
            foreach (var champ in atf.Player.Battlefield.Where(s => !s.FaceDown && Abilities(s).Any(x => x.Kind == AbilityKind.Static && x.Effects.Any(e => e is SmallCantBlockEffect))))
                if ((Power(g, blf.Player, blocker) ?? 0) < (Power(g, atf.Player, champ) ?? 0))
                    return Strings.Get("error.block.champion", new { card = blocker.FaceDown ? Strings.Get("card.aFaceDown") : blocker.Id.Name, champion = champ.Id.Name });
        var landTypes = ManaPayment.AllLandTypes(g);
        foreach (var kw in attacker.Info.Keywords.Where(k => k.EndsWith("walk") && k.Length > 4))
        {
            var type = char.ToUpperInvariant(kw[0]) + kw[1..^4];
            if (defender.Battlefield.Any(l => l.Type.Contains("Land") && (l.Type.Contains(type) || landTypes.Contains(type))))
                return Strings.Get("error.block.landwalk", new { card = name, type });
        }
        // Shifting Sliver: "Slivers can't be blocked except by Slivers".
        foreach (var e in g.Players.SelectMany(p => p.Battlefield).Where(s => !s.FaceDown)
                     .SelectMany(s => Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects)).OfType<BlockOnlyByEffect>())
            if (e.Attackers.Matches(attacker) && !e.Blockers.Matches(blocker))
                return Strings.Get("error.block.onlyBy", new { card = name, what = string.Join(" ", e.Blockers.Types) });
        if (ProtectedFrom(g, attacker, blocker) is { } prot)
            return Strings.Get("error.block.protection", new { card = name, what = prot, blocker = blocker.FaceDown ? Strings.Get("card.aFaceDown") : blocker.Id.Name });
        if (HasKeyword(g, attacker, "flying") && !HasKeyword(g, blocker, "flying") && !HasKeyword(g, blocker, "reach"))
            return Strings.Get("error.block.flying", new { card = name });
        // Shadow: creatures with it and creatures without it can't block each other.
        var shadow = HasKeyword(g, attacker, "shadow");
        if (shadow && !HasKeyword(g, blocker, "shadow") && !BlocksShadow(g, blocker))
            return Strings.Get("error.block.shadow", new { card = name });
        if (!shadow && HasKeyword(g, blocker, "shadow"))
            return Strings.Get("error.block.byShadow", new { card = blocker.FaceDown ? Strings.Get("card.aFaceDown") : blocker.Id.Name, attacker = name });
        // Skulk: not by creatures with greater power.
        if (HasKeyword(g, attacker, "skulk") && g.TryFind(blocker.CardId) is { } bf && g.TryFind(attacker.CardId) is { } af
            && (Power(g, bf.Player, blocker) ?? 0) > (Power(g, af.Player, attacker) ?? 0))
            return Strings.Get("error.block.skulk", new { card = name });
        // Intimidate: only artifact creatures and creatures that share a color with it.
        if (HasKeyword(g, attacker, "intimidate") && !blocker.Type.Contains("Artifact")
            && !attacker.Colors.Any(col => blocker.Colors.Contains(col)))
            return Strings.Get("error.block.intimidate", new { card = name });
        // Fear: only artifact creatures and black creatures.
        if (HasKeyword(g, attacker, "fear") && !blocker.Type.Contains("Artifact") && !blocker.Colors.Contains('B'))
            return Strings.Get("error.block.fear", new { card = name });
        return null;
    }

    /// <summary>"Can block creatures with shadow as though it had shadow": its own ability, or an Aura's on it.</summary>
    private static bool BlocksShadow(GameState g, GameCard blocker)
    {
        bool Has(GameCard c, bool attached) => !c.FaceDown && Abilities(c).Any(a => a.Kind == AbilityKind.Static
            && a.Effects.OfType<BlocksShadowEffect>().Any(e => e.Attached == attached));
        return Has(blocker, false) || g.Players.SelectMany(p => p.Battlefield).Any(c => c.AttachedTo == blocker.CardId && Has(c, true));
    }

    /// <summary>Sacrifice: to its owner's graveyard, then "whenever an opponent sacrifices a creature" triggers.</summary>
    public static void Sacrifice(GameState g, int seat, GameCard card)
    {
        var controller = g.Player(seat);
        var faceDown = card.FaceDown;
        new MoveAction(card.CardId, Zone.Graveyard) { Seat = seat }.Apply(g);
        card.LeftFaceDown = faceDown;
        Fire(g, TriggerEvent.Sacrificed, card, controller);
        card.LeftFaceDown = false;
    }

    /// <summary>A token was made (Mirkwood Bats: "Whenever you create ... a token").</summary>
    public static void Created(GameState g, GameCard token, GamePlayer controller)
    {
        controller.Stats.TokensCreated++;
        Fire(g, TriggerEvent.Created, token, controller);
    }

    /// <summary>A spell was cast (counted for Fae Offering; "Whenever you cast a creature spell", "Whenever an
    /// opponent casts an instant or sorcery spell").</summary>
    public static void Cast(GameState g, GameCard card, GamePlayer caster)
    {
        caster.Stats.SpellsCast++;
        if (card.Info.FrontType.Contains("Creature")) caster.CreatureSpellsThisTurn++;
        else caster.OtherSpellsThisTurn++;
        Fire(g, TriggerEvent.Cast, card, caster);
        Prowess(g, card, caster);
        Extort(g, card, caster);
        // Vivien's −2: the next creature spell this turn finds one with lesser mana value.
        caster.NextCastSearches.RemoveAll(n => n.Turn != g.Turn);
        if (caster.NextCastSearches.FindIndex(n => n.Filter.Matches(card)) is >= 0 and var ni)
        {
            var (_, filter, sourceId) = caster.NextCastSearches[ni];
            caster.NextCastSearches.RemoveAt(ni);
            var mv = (int)card.Info.ManaValue;
            var search = new SearchAbility(Strings.Get("rules.lesserMv", new { n = mv }), false, false, false, [.. filter.Types], 1, Zone.Battlefield) { MaxManaValue = mv - 1 };
            var source = g.TryFind(sourceId)?.Card ?? card;
            Custom(g, caster.Seat, source, new Ability(AbilityKind.Triggered, Strings.Get("rules.nextCastSearch", new { card = Shown(card) }),
                [new SearchEffect(search, 0)], true, [new ChoiceSpec(ChoiceKind.Library, search.Text, CardFilter.Any, Zone.Library, Whose.You, 0, 1, Search: search)]));
        }
    }

    /// <summary>A spell was cast with <paramref name="payment"/>: "When that mana is spent to cast a creature spell that
    /// shares a creature type with your commander, scry 1" of each source tapped for it (Path of Ancestry); "that spell can't be
    /// countered" (Cavern of Souls). After the spell has moved to where it waits.</summary>
    public static void ManaSpentOn(GameState g, GameCard spell, GamePlayer caster, ManaPayment.Payment payment)
    {
        spell.UncounterableCast = payment.ForSpell.Any(c => c.Info.SpendOnlyUncounterable);
        if (spell.UncounterableCast) g.Notes.Add(Strings.Get("log.rules.cantBeCountered", new { card = Shown(spell) }));
        foreach (var source in payment.Tapped.Where(c => c.CardId > ManaPayment.PoolId))
        {
            var abilities = Abilities(source);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.ManaSpent } t
                    && (t.Filter is not { } f || Matches(g, f, spell))
                    && (!t.SharesCommanderType || g.Commanders().Any(c => c.Owner == caster.Seat && SharesCreatureType(c, spell))))
                    Queue(g, caster.Seat, source, i, spell.CardId);
        }
    }

    /// <summary>Whether the two have a creature type in common. A face-down card has none of its own.</summary>
    public static bool SharesCreatureType(GameCard a, GameCard b)
    {
        static bool Blank(GameCard c) => c.FaceDown && c.AllCreatureTypes != true && c.StaticTypes is { Every: false, Added: [] };
        if (Blank(a) || Blank(b)) return false;
        if (IsChangeling(a) && IsChangeling(b)) return true;
        static IEnumerable<string> Types(GameCard c) => c.Type.IndexOf('—') is var dash and >= 0
            ? c.Type[(dash + 1)..].Split(" // ")[0].Split(' ').Where(CardFilter.IsCreatureType) : [];
        return Types(a).Any(t => HasSubtype(b, t)) || Types(b).Any(t => HasSubtype(a, t));
    }

    /// <summary>Prowess: "Whenever you cast a noncreature spell, this creature gets +1/+1 until end of turn." Each
    /// instance triggers separately. A permanent spell is already on the battlefield here: its own doesn't trigger.</summary>
    private static void Prowess(GameState g, GameCard spell, GamePlayer caster)
    {
        if (spell.FaceDown || spell.Info.FrontType.Contains("Creature")) return;
        foreach (var c in caster.Battlefield.Where(c => c != spell && IsCreature(c)).ToList())
            for (var n = KeywordCount(g, c, "prowess"); n > 0; n--)
                Custom(g, caster.Seat, c, ProwessAbility);
    }

    /// <summary>One ability for all of them, so a creature's waiting instances count as the same (<see cref="SameAs"/>).</summary>
    private static readonly Ability ProwessAbility =
        new(AbilityKind.Triggered, Strings.Get("rules.prowess"), [new PumpEffect(1, 1, new CardRef(Self: true))], true, []);

    /// <summary>Extort: "Whenever you cast a spell, you may pay {W/B}. If you do, each opponent loses 1 life and you gain
    /// that much life." Any spell, and on any permanent (Blind Obedience). Like <see cref="Prowess"/>, each instance
    /// triggers separately and a permanent spell doesn't see itself being cast.</summary>
    private static void Extort(GameState g, GameCard spell, GamePlayer caster)
    {
        foreach (var c in caster.Battlefield.Where(c => c != spell).ToList())
            for (var n = KeywordCount(g, c, "extort"); n > 0; n--)
                Custom(g, caster.Seat, c, ExtortAbility);
    }

    private static readonly Ability ExtortAbility =
        new(AbilityKind.Triggered, Strings.Get("rules.extort"),
            [new PayEffect("{W/B}"), new LifeEffect(Who.EachOpponent, -1), new GainEqualEffect(false)], true, [], Optional: true);

    /// <summary>The battlefield before an action: cards untapped, cards face down; the cards in each graveyard. See
    /// <see cref="AfterAction"/>.</summary>
    public sealed record Before(HashSet<int> Untapped, HashSet<int> FaceDown, Dictionary<int, HashSet<int>>? Graveyards = null,
        Dictionary<int, int>? Life = null);

    public static Before Snapshot(GameState g)
    {
        g.TriggeredTogether.Clear();
        g.TogetherSince = g.NextStamp;
        g.FromStack.Clear();
        g.Unmasked.Clear();
        return new(
            g.Players.SelectMany(p => p.Battlefield).Where(c => !c.Tapped).Select(c => c.CardId).ToHashSet(),
            g.Players.SelectMany(p => p.Battlefield).Where(c => c.FaceDown).Select(c => c.CardId).ToHashSet(),
            g.Players.ToDictionary(p => p.Seat, p => p.Graveyard.Select(c => c.CardId).ToHashSet()),
            g.Players.ToDictionary(p => p.Seat, p => p.Life));
    }

    /// <summary>What changed on the battlefield during an action, however it happened (by hand, paying mana or a
    /// cost, attacking): "Whenever Emmara becomes tapped" (not cards entering tapped), "When this creature is turned
    /// face up"; "Whenever one or more cards leave your graveyard" (once an action for each graveyard).</summary>
    public static void AfterAction(GameState g, Before before)
    {
        // Life lost, however it went (damage, paying it, the life buttons): for the end screen.
        foreach (var p in g.Players)
            if (before.Life?.GetValueOrDefault(p.Seat, p.Life) is { } was && p.Life < was) p.Stats.LifeLost += was - p.Life;
        foreach (var c in g.Players.SelectMany(p => p.Battlefield).Where(c => c.UnmaskedByTapping).ToList())
        {
            c.UnmaskedByTapping = false;
            TurnedUpUnmasked(g, c);
        }
        RefreshGrants(g);
        foreach (var p in g.Players)
            if (before.Graveyards?.GetValueOrDefault(p.Seat) is { Count: > 0 } was && was.Any(id => !g.FromStack.Contains(id) && !p.Graveyard.Any(c => c.CardId == id)))
                TurnEvent(g, TriggerEvent.LeavesGraveyard, p.Seat);
        foreach (var p in g.Players)
        foreach (var c in p.Battlefield.ToList())
        {
            if (c.Tapped && before.Untapped.Contains(c.CardId)) Fire(g, TriggerEvent.BecomesTapped, c, p);
            if (!c.FaceDown && before.FaceDown.Contains(c.CardId) && !g.Unmasked.Contains(c.CardId)) Fire(g, TriggerEvent.TurnedFaceUp, c, p);
        }
        // Turned up with no toughness (a Hydra with X counters).
        if (g.Unmasked.Count > 0) CheckDeaths(g, g.Unmasked);
        // Rubinia Soulsinger untapped, however it happened: what she took goes back.
        foreach (var c in g.Players.SelectMany(p => p.Battlefield).Where(c => c.ControlWhileTapped && c.ControlUntilGone is { } a
                     && g.TryFind(a) is not { Zone: Zone.Battlefield, Card.Tapped: true }).ToList())
            ReturnControl(g, c);
        // Confiscate: its controller controls what it's attached to, and gives it back when it isn't any more.
        foreach (var c in g.Players.SelectMany(p => p.Battlefield).Where(c => c.ControlUntilGone is { } a && g.TryFind(a) is { Zone: Zone.Battlefield } af
                     && Abilities(af.Card).Any(x => x.Kind == AbilityKind.Static && x.Effects.Any(e => e is ControlEnchantedEffect)) && af.Card.AttachedTo != c.CardId).ToList())
            ReturnControl(g, c);
        foreach (var p in g.Players)
        foreach (var aura in p.Battlefield.Where(a => a.AttachedTo != null && Abilities(a).Any(x => x.Kind == AbilityKind.Static && x.Effects.Any(e => e is ControlEnchantedEffect))).ToList())
            if (g.TryFind(aura.AttachedTo!.Value) is { Zone: Zone.Battlefield } host && host.Player != p)
                TakeControl(g, p.Seat, host.Card, aura.CardId);
        // Ascend: "If you control ten or more permanents, you get the city's blessing for the rest of the game."
        foreach (var p in g.Players.Where(p => !p.CityBlessing && p.Battlefield.Count >= 10 && p.Battlefield.Any(c => HasKeyword(g, c, "ascend"))))
        {
            p.CityBlessing = true;
            g.Notes.Add(Strings.Get("log.rules.cityBlessing", new { player = p.Name }));
        }
        RefreshGrants(g);
        foreach (var p in g.Players) g.Frame(p);
    }

    /// <summary>Split second: "As long as this spell is on the stack, players can't cast other spells or activate
    /// abilities that aren't mana abilities." The spell on the stack that has it, if any.</summary>
    public static PendingTrigger? SplitSecond(GameState g) =>
        Stack(g).FirstOrDefault(t => t.Info.Keywords.Contains("split") || t.Info.Keywords.Contains("split second"));

    /// <summary><paramref name="blocker"/> started blocking <paramref name="attacker"/>: "Whenever this creature
    /// blocks", "Whenever this creature becomes blocked".</summary>
    public static void Blocking(GameState g, GameCard blocker, GamePlayer blockerController, GameCard attacker, GamePlayer attackerController)
    {
        // Afflict N: "Whenever this creature becomes blocked, defending player loses N life" (once, with its first blocker).
        if (g.Players.SelectMany(p => p.Battlefield).Count(c => c.Blocking == attacker.CardId) == 1 && KeywordAmount(g, attacker, "afflict") is > 0 and var af)
        {
            blockerController.Life -= af;
            g.Notes.Add(Strings.Get("log.rules.afflict", new { card = attacker.Id.Name, player = blockerController.Name, n = af }));
        }
        Fire(g, TriggerEvent.Blocks, blocker, blockerController);
        Fire(g, TriggerEvent.BecomesBlocked, attacker, attackerController);
    }

    /// <summary><paramref name="seat"/> drew <paramref name="n"/> cards: "Whenever you draw a card", once each.</summary>
    public static void Drew(GameState g, int seat, IReadOnlyList<GameCard> drawn)
    {
        var p = g.Player(seat);
        p.Stats.CardsDrawn += drawn.Count;
        if (drawn.Count == 0) return;
        // Miracle: "You may cast this card for its miracle cost when you draw it if it's the first card you drew this turn."
        var first = p.DrewTurn != g.Turn;
        p.DrewTurn = g.Turn;
        if (first) p.DrawnThisTurn = 0;
        for (var i = 0; i < drawn.Count; i++)
        {
            p.DrawnThisTurn++;
            TurnEvent(g, TriggerEvent.Draws, seat);
        }
        if (first && drawn[0].Info.Miracle is { } cost) Custom(g, seat, drawn[0], MiracleAbility(cost));
    }

    /// <summary>The waiting entry a miracle makes as it is drawn (its owner may reveal it and cast it for <paramref name="cost"/>);
    /// with an X in the cost, how much X is picked here.</summary>
    public static Ability MiracleAbility(string cost)
    {
        var hasX = cost.Contains("{X}");
        ChoiceSpec[] choices = hasX
            ? [new ChoiceSpec(ChoiceKind.Mode, Strings.Get("choice.miracleX"), CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)
                { Labels = Enumerable.Range(0, 21).Select(n => Strings.Get("choice.xIs", new { x = n })).ToArray() }]
            : [];
        return new Ability(AbilityKind.Triggered, Strings.Get("rules.miracle", new { cost }), [new MiracleCastEffect(hasX ? 0 : -1)], true, choices, Optional: true);
    }

    /// <summary><paramref name="seat"/> discarded a card: "Whenever an opponent discards a card".</summary>
    public static void Discarded(GameState g, int seat) => TurnEvent(g, TriggerEvent.Discards, seat);

    public static void Left(GameState g, GameCard card, GamePlayer controller) => Fire(g, TriggerEvent.LeavesBattlefield, card, controller);

    /// <summary>A permanent went from the battlefield to a graveyard ("is put into a graveyard from the battlefield").</summary>
    public static void Graveyarded(GameState g, GameCard card, GamePlayer controller) => Fire(g, TriggerEvent.Graveyarded, card, controller);

    /// <summary>Vigor: put into a graveyard from somewhere other than the battlefield (hand, library, stack): its own
    /// "When this is put into a graveyard from anywhere" triggers, for its owner.</summary>
    public static void GraveyardedFromAnywhere(GameState g, GameCard card)
    {
        if (card.IsToken) return;
        var own = card.Info.Abilities;
        for (var i = 0; i < own.Length; i++)
            if (own[i].Trigger is { Event: TriggerEvent.Graveyarded, Self: true, FromAnywhere: true }) Queue(g, card.Owner, card, i, card.CardId);
    }

    public static void Attacked(GameState g, GameCard card, GamePlayer controller)
    {
        card.AttackedTurn = g.Turn;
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

    /// <summary>The player <paramref name="card"/> attacks: the one picked, or in a two-player game the other one.</summary>
    public static int? AttackedSeat(GameState g, GameCard card, GamePlayer controller) =>
        card.AttackTarget ?? (g.Players.Count == 2 ? g.Players.First(p => p != controller).Seat : null);

    /// <summary>The planeswalker <paramref name="card"/> attacks, if it attacks one that is still on the battlefield under
    /// the defending player's control; else null (it attacks the player, or its planeswalker is gone and it deals no
    /// combat damage unless blocked).</summary>
    public static GameCard? AttackedWalker(GameState g, GameCard card) =>
        card.AttackWalker is { } id && g.TryFind(id) is { Zone: Zone.Battlefield } f && IsPlaneswalker(f.Card) && f.Player.Seat == card.AttackTarget
            ? f.Card : null;

    /// <summary>Took damage: a planeswalker loses that much loyalty (it goes once none is left: <see cref="CheckDeaths"/>).</summary>
    public static void LoseLoyalty(GameCard c, int n) => c.Counters["loyalty"] = Math.Max(0, c.Counters.GetValueOrDefault("loyalty") - n);

    /// <summary><paramref name="attacker"/> attacked <paramref name="seat"/>, the first time this turn (the curses:
    /// "Whenever enchanted player is attacked", "Whenever a player attacks enchanted player with one or more creatures").</summary>
    public static void PlayerAttacked(GameState g, GamePlayer attacker, int seat)
    {
        RefreshGrants(g);
        foreach (var p in g.Players)
        foreach (var c in p.Battlefield.Where(c => c.EnchantedSeat == seat).ToList())
        {
            var abilities = Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.PlayerAttacked } t && ModeOk(c, abilities[i]))
                    Queue(g, t.ByAttacker ? attacker.Seat : p.Seat, c, i, null, eventSeat: attacker.Seat);
        }
    }

    /// <summary>A waiting entry that isn't one of the card's printed abilities (exploit, enlist, a vote).</summary>
    public static void Custom(GameState g, int seat, GameCard source, Ability ab, int? eventCard = null, int x = 0)
    {
        g.Pending.Add(new PendingTrigger(g.NextPendingId++, seat, source.CardId, Shown(source), source.Info, -1, eventCard, x, Custom: ab) { Turn = g.Turn });
        g.Triggered.Add(Shown(source));
    }

    /// <summary>Its creature types and other subtypes ("Human", "Soldier").</summary>
    public static IEnumerable<string> Subtypes(GameCard c) => SubtypesIn(c.Type);

    private static IEnumerable<string> SubtypesIn(string type) =>
        type.Split('—', 2) is [_, var sub] ? sub.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w != "//") : [];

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

    /// <summary>A coin was flipped by <paramref name="seat"/> ("Whenever you win / lose a coin flip").</summary>
    public static void Flipped(GameState g, int seat, bool won)
    {
        foreach (var c in g.Player(seat).Battlefield.ToList()) FireOwn(g, seat, c, won ? TriggerEvent.CoinWon : TriggerEvent.CoinLost);
    }

    /// <summary><paramref name="card"/>'s cumulative upkeep was paid by <paramref name="seat"/> (Balduvian Fallen,
    /// Hibernation's End). <paramref name="spent"/>: how much of the mana was of its <see cref="SpentColors"/>.</summary>
    public static void UpkeepPaid(GameState g, int seat, GameCard card, int spent) => FireOwn(g, seat, card, TriggerEvent.UpkeepPaid, spent);

    /// <summary>It wasn't paid (Thought Lash); called before the card is sacrificed.</summary>
    public static void UpkeepUnpaid(GameState g, int seat, GameCard card) => FireOwn(g, seat, card, TriggerEvent.UpkeepUnpaid);

    /// <summary>The colors of mana spent on its cumulative upkeep that <paramref name="card"/> counts ("" if none).</summary>
    public static string SpentColors(GameCard card) =>
        string.Concat(Abilities(card).Where(a => a.Trigger is { Event: TriggerEvent.UpkeepPaid }).Select(a => a.Trigger!.SpentColors));

    /// <summary>An event only <paramref name="card"/>'s own abilities look for.</summary>
    private static void FireOwn(GameState g, int seat, GameCard card, TriggerEvent ev, int x = 0)
    {
        var abilities = Abilities(card);
        for (var i = 0; i < abilities.Length; i++)
            if (abilities[i].Trigger?.Event == ev && ModeOk(card, abilities[i])) Queue(g, seat, card, i, null, x, eventSeat: seat);
    }

    /// <summary>A creature exploited a creature (Colonel Autumn).</summary>
    public static void Exploited(GameState g, GameCard card, GamePlayer controller) => Fire(g, TriggerEvent.Exploits, card, controller);

    /// <summary>Combat damage was dealt to a player by <paramref name="seat"/>'s creatures (Sierra: "Whenever one or
    /// more creatures you control deal combat damage to a player"), once for each player damaged (<paramref name="hurt"/>,
    /// "that player"). <paramref name="dealers"/>: the creatures that did ("one or more creature tokens").</summary>
    public static void CombatDamagedPlayer(GameState g, int seat, int hurt, IReadOnlyList<GameCard> dealers) =>
        TurnEvent(g, TriggerEvent.CombatDamagePlayer, seat, dealers, hurt);

    /// <summary>Upkeep / main phase / combat / end step of <paramref name="activeSeat"/>'s turn.</summary>
    public static void TurnEvent(GameState g, TriggerEvent ev, int activeSeat, IReadOnlyList<GameCard>? dealers = null, int? eventSeat = null)
    {
        RefreshGrants(g);
        foreach (var p in g.Players)
        foreach (var c in p.Battlefield.Concat(p.Graveyard).Concat(p.Exile.Where(c => c.Counters.Count > 0)).ToList())
        {
            var abilities = Abilities(c);
            var inExile = p.Exile.Contains(c);
            // Genesis: "if this creature is in your graveyard": only from there; the others only from the battlefield.
            var inGraveyard = p.Graveyard.Contains(c);
            for (var i = 0; i < abilities.Length; i++)
            {
                // Verdant Embrace: a phase trigger an aura gives its creature: only while attached, and the creature's
                // controller has it (and gets what it makes).
                var seat = p.Seat;
                if (abilities[i].Trigger is { Host: true } ht && ht.Event == ev)
                {
                    if (inGraveyard || inExile || c.AttachedTo is not { } hostId || g.TryFind(hostId) is not { Zone: Zone.Battlefield } host) continue;
                    seat = host.Player.Seat;
                }
                if (abilities[i].Trigger is { } t && abilities[i].FromGraveyard == inGraveyard && abilities[i].FromExile == inExile && t.Event == ev && (t.EnchantedPlayer ? c.EnchantedSeat == activeSeat : IsWhose(t.Whose, activeSeat, seat)) && ModeOk(c, abilities[i])
                    && (t.NthDraw == 0 || t.NthDraw == g.Player(activeSeat).DrawnThisTurn)
                    && (dealers == null || t.Filter is not { } df || dealers.Any(df.Matches))
                    // "if that player controls more creatures than you": no trigger at all when it isn't so.
                    && !(abilities[i].Effects is [IfMoreEffect im, ..] && !im.Holds(g, seat, eventSeat ?? activeSeat))
                    && !(abilities[i].Effects is [IfTurnEffect it, ..] && !it.Holds(g, seat)))
                {
                    Queue(g, seat, c, i, null, eventSeat: eventSeat ?? activeSeat);
                    // Cruel Reality: the cursed player does it (on their phone), not the curse's controller.
                    if (t.EnchantedPlayer && activeSeat != p.Seat && g.Pending is [.., var q] && q.SourceCardId == c.CardId)
                        g.Pending[^1] = q with { Chooser = activeSeat };
                }
            }
        }
    }

    /// <param name="x">How much (combat damage dealt: "create that many Treasure tokens").</param>
    private static void Fire(GameState g, TriggerEvent ev, GameCard card, GamePlayer controller, int? eventSeat = null, int x = 0)
    {
        bool Is(TriggerSpec t) => t.Event == ev || ev == TriggerEvent.Attacks && t.AlsoAttacks || ev == TriggerEvent.Sacrificed && t.AlsoSacrificed
            || ev == TriggerEvent.Blocks && t.AlsoBlocks || ev == TriggerEvent.Graveyarded && t.AlsoGraveyarded;

        // "Whenever one or more ...": not again for the next of the cards.
        bool Already(TriggerSpec t, GameCard s, int i) => t.OneOrMore && !g.TriggeredTogether.Add((s.CardId, i));
        // A spell's mana value counts the X it was cast with.
        bool Fits(CardFilter f) => ev == TriggerEvent.Cast && f.MinManaValue is { } min && card.CastX > 0
            ? Matches(g, f with { MinManaValue = null }, card)
              && card.Info.ManaValue + card.CastX * ManaPayment.Parse(card.Info.ManaCost ?? "", 0).XCount >= min
            : Matches(g, f, card);
        // "of the chosen type": nothing is until one is chosen. Its own leaving: the type it had chosen.
        bool TypeOk(TriggerSpec t, GameCard s) => !t.ChosenType
            || (s.ChosenMode ?? (s == card && ev is (TriggerEvent.Dies or TriggerEvent.LeavesBattlefield or TriggerEvent.Sacrificed) ? s.LastChosenMode : null)) is { } type
                && HasSubtype(card, type);

        RefreshGrants(g);
        // "that player" (Massacre Wurm: "Whenever a creature an opponent controls dies, that player loses 2 life"): the
        // controller of the card that set it off, unless the event says otherwise.
        eventSeat ??= controller.Seat;
        // Its own: "When this creature enters/dies/attacks", "Whenever a creature you control dies" (itself included).
        var own = Abilities(card);
        for (var i = 0; i < own.Length; i++)
        {
            // Made attached (Royal Role): no "what to enchant" choice.
            if (ev == TriggerEvent.Enters && card.AttachedTo != null && own[i].Effects is [AttachEffect]) continue;
            // Josu Vess: "if he was kicked": no trigger when he wasn't.
            if (own[i].Effects is [IfKickedEffect] && card.Kicked <= 0) continue;
            if (own[i].Effects is [IfCastEffect] && !WasCastBy(g, card, controller.Seat)) continue;
            // "a creature an opponent controls": never itself.
            if (own[i].Trigger is { Self: true } t && Is(t) && (!t.Others || t.Filter is not { } sf || Matches(g, sf, card)) && !(t.Others && t.Whose == Whose.Opponents) && ModeOk(card, own[i]) && TypeOk(t, card)
                && !Already(t, card, i))
                Queue(g, controller.Seat, card, i, card.CardId, x, eventSeat: eventSeat);
        }

        // Others watching: "Whenever another Zombie you control enters", "Whenever a creature dies", landfall.
        foreach (var p in g.Players)
        foreach (var s in p.Battlefield.ToList())
        {
            if (s == card) continue;
            var abilities = Abilities(s);
            for (var i = 0; i < abilities.Length; i++)
            {
                if (abilities[i].FromGraveyard || abilities[i].Trigger is not { Others: true } t || !Is(t) || !ModeOk(s, abilities[i]) || !TypeOk(t, s)) continue;
                // MacCready: "Whenever a creature ... attacks you".
                if (t.AttacksYou && !(card.AttackTarget == p.Seat || card.AttackTarget == null && p != controller && g.Players.Count == 2)) continue;
                // "attacks you" (not "or a planeswalker you control"): attacking their planeswalker doesn't count.
                if (t.AttacksYou && !t.OrPlaneswalker && AttackedWalker(g, card) != null) continue;
                // Curse of Predation: only creatures attacking the cursed player.
                if (t.AttacksEnchanted && (s.EnchantedSeat is not { } es || AttackedSeat(g, card, controller) != es || AttackedWalker(g, card) != null)) continue;
                if (ev == TriggerEvent.Cast && t.CastFrom is { } cfz
                    && (cfz == Zone.Graveyard ? card.CastFromGraveyardTurn : card.CastFromHandTurn) != g.Turn) continue;
                if (ev == TriggerEvent.Cast && t.NthSpell > 0 && controller.CreatureSpellsThisTurn + controller.OtherSpellsThisTurn != t.NthSpell) continue;
                if (t.PreparedSpell && !card.PreparedCopy) continue;
                // Sengir Vampire: only creatures it dealt damage to this turn.
                if (t.DamagedBySelf && !(card.DamagedByTurn == g.Turn && card.DamagedBy.Contains(s.CardId))) continue;
                if (t.HadCounters && !card.LastCounters.Any(kv => kv.Value > 0)) continue;
                if (t.NotPutBySelf && card.PutBy == s.CardId) continue;
                if (abilities[i].Effects is [IfCastEffect] && !WasCastBy(g, card, p.Seat)) continue;
                // An aura's "Enchanted creature has "Whenever this creature attacks"": its creature only. Skullclamp:
                // "Whenever equipped creature dies" (it fell off as the creature left).
                if (t.Host ? s.AttachedTo == card.CardId || card.LastAttachments.Contains(s.CardId) && ev is TriggerEvent.Dies or TriggerEvent.LeavesBattlefield
                        : (t.OwnerGraveyard ? card.Owner == p.Seat : IsWhose(t.Whose, controller.Seat, p.Seat)) && (t.Filter is not { } tf || Fits(tf))
                        && !Already(t, s, i))
                    Queue(g, p.Seat, s, i, card.CardId, x, eventSeat: eventSeat);
            }
        }
    }

    /// <summary>"if you cast it": <paramref name="card"/> was cast this turn by <paramref name="seat"/> (and came from that).</summary>
    public static bool WasCastBy(GameState g, GameCard card, int seat) => card.CastTurn == g.Turn && card.CastSeat == seat && !card.IsToken;

    /// <summary>Battle of Hoover Dam: a mode's ability works only when that mode was chosen.</summary>
    private static bool ModeOk(GameCard c, Ability a) => a.RequiresMode == null || c.ChosenMode == a.RequiresMode;

    private static void Queue(GameState g, int seat, GameCard source, int ability, int? eventCard, int x = 0, int? eventSeat = null)
    {
        // "At the beginning of your upkeep, if you control five or more lands, ...": no trigger at all when it isn't so.
        if (Abilities(source) is var abs && ability >= 0 && ability < abs.Length && abs[ability].Effects is [IfStateEffect ise] && !ise.Cond.Holds(g, seat, source)) return;
        if (ability >= 0 && ability < abs.Length && abs[ability].Effects is [EchoEffect echo])
        {
            AskEcho(g, seat, source, echo);
            return;
        }
        if (ability >= 0 && ability < source.Info.Abilities.Length && source.Info.Abilities[ability].OncePerTurn)
        {
            if (source.OnceTurns.GetValueOrDefault(ability) == g.Turn) return;
            source.OnceTurns[ability] = g.Turn;
        }
        if (ability >= 0 && ability < source.Info.Abilities.Length && source.Info.Abilities[ability].OnceIfDone
            && source.OnceTurns.GetValueOrDefault(ability) == g.Turn) return;
        // Not its own (given by another card): kept as it is now.
        var extra = ability >= source.Info.Abilities.Length && Abilities(source) is var all && ability < all.Length ? all[ability] : null;
        g.Pending.Add(new PendingTrigger(g.NextPendingId++, seat, source.CardId, Shown(source), source.Info, ability, eventCard, x, EventSeat: eventSeat) { Turn = g.Turn, Extra = extra });
        g.Triggered.Add(Shown(source));
    }

    /// <summary>A spell was cast: its effects wait for the caster to pick targets and resolve it.</summary>
    public static void SpellCast(GameState g, int seat, GameCard card, int x, bool buyback = false)
    {
        card.UncounterableCast = false; // until ManaSpentOn, if it is paid for
        var i = Array.FindIndex(card.Info.Abilities, a => a.Kind == AbilityKind.Spell);
        if (i < 0) return;
        // Storm: a copy for each spell cast before it this turn (counted before this one is).
        var copies = card.Info.Keywords.Contains("storm") ? g.Players.Sum(p => p.CreatureSpellsThisTurn + p.OtherSpellsThisTurn) : 0;
        for (var k = 0; k <= copies; k++)
            g.Pending.Add(new PendingTrigger(g.NextPendingId++, seat, card.CardId, card.Id.Name, card.Info, i, null, x) { Buyback = buyback && k == 0 });
        if (copies > 0) g.Notes.Add(Strings.Get("log.rules.storm", new { card = card.Id.Name, n = copies }));
    }

    // ---- Choices ----

    public static List<OptionView> Options(GameState g, int seat, ChoiceSpec spec, GameCard source)
    {
        if (spec.Not is { } not) return Options(g, seat, spec with { Not = null }, source).Where(o => o.Id != not).ToList();
        var players = g.Players.Where(p => spec.OnlySeat is { } only ? p.Seat == only : IsWhose(spec.Whose, p.Seat, seat)).ToList();
        // Shroud: no one's spells or abilities target it; hexproof: no opponent's.
        var targeted = spec.Zone == Zone.Battlefield && Regex.IsMatch(spec.Prompt, @"\btarget\b", RegexOptions.IgnoreCase);
        bool Targetable(GameCard c, GamePlayer p) => !targeted
            || !HasKeyword(g, c, "shroud") && !(p.Seat != seat && HasKeyword(g, c, "hexproof")) && ProtectedFrom(g, c, source) == null;
        string Label(GameCard c, GamePlayer p) =>
            ((c.FaceDown || c.Foretold) && p.Seat != seat ? Strings.Get("card.faceDownTitle") : c.Id.Name) +
            (p.Seat != seat ? Strings.Get("choice.whose", new { name = p.Name }) : "");
        switch (spec.Kind)
        {
            case ChoiceKind.Player:
                return players.Select(p => new OptionView(-p.Seat, p.Name)).ToList();
            case ChoiceKind.AnyTarget:
                return g.Players.SelectMany(p => p.Battlefield.Where(c => (IsCreature(c) || c.Type.Contains("Planeswalker")) && Targetable(c, p))
                        .Select(c => OptionView.Of(c, Label(c, p))))
                    .Concat(g.Players.Select(p => new OptionView(-p.Seat, p.Name))).ToList();
            case ChoiceKind.Top:
                return g.Player(seat).Library.Take(Math.Max(spec.Max, spec.Look)).Where(spec.Filter.Matches)
                    .Select(c => OptionView.Of(c, c.Id.Name)).ToList();
            case ChoiceKind.Library:
                return g.Player(seat).Library.Where(c => spec.Search!.Finds(c) && (spec.Search.MaxManaValue is not { } smv || c.Info.ManaValue <= smv)
                        && (spec.Search.ManaValueCounters is not { } mvk || c.Info.ManaValue == CountX(g, seat, new XCount { SelfCounters = mvk }, source)))
                    .Select(c => OptionView.Of(c, c.Id.Name)).ToList();
            case ChoiceKind.Spell:
                // Spells waiting to resolve (not the one doing the countering).
                return g.Pending.Where(t => t.Custom == null && t.Of.Kind == AbilityKind.Spell && t.SourceCardId != source.CardId && spec.Filter.Matches(t.Info, false)
                        && IsWhose(spec.Whose, t.Seat, seat) && (!spec.SingleTarget || MayHaveSingleTarget(g, t)))
                    // An Aura spell's target is picked by its enter trigger. No other permanent spell has one.
                    .Concat(spec.SingleTarget ? g.Pending.Where(t => t.SourceCardId != source.CardId && IsAuraSpell(g, t) && spec.Filter.Matches(t.Info, false) && IsWhose(spec.Whose, t.Seat, seat)) : [])
                    .DistinctBy(t => t.SourceCardId)
                    .Select(t => new OptionView(t.SourceCardId, t.Name + (t.Seat != seat ? Strings.Get("choice.whose", new { name = g.Name(t.Seat) }) : "")))
                    // A permanent spell just cast is already on the battlefield: still counterable right after.
                    .Concat(!spec.SingleTarget && g.LastPermanentCast is { } lp && lp != source.CardId && g.TryFind(lp) is { Zone: Zone.Battlefield } lf && spec.Filter.Matches(lf.Card)
                        ? [new OptionView(lp, (lf.Player.Seat != seat ? Shown(lf.Card) : lf.Card.Id.Name) + (lf.Player.Seat != seat ? Strings.Get("choice.whose", new { name = lf.Player.Name }) : ""))] : [])
                    .ToList();
            case ChoiceKind.Ability:
                return AbilityOptions(g, seat, spec, source).ToList();
            case ChoiceKind.CreatureType:
                return CreatureTypes(g, seat).Select(t => new OptionView(CreatureTypeId(t), t)).ToList();
            case ChoiceKind.Color:
                return "WUBRG".Select((c, i) => new OptionView(i + 1, Strings.Get($"color.{c}"))).ToList();
            case ChoiceKind.Mode when spec.LifeAmount:
                return Enumerable.Range(0, Math.Max(1, g.Player(seat).Life)).Select(n => new OptionView(n + 1, Strings.Get("choice.lifeAmount", new { n }))).ToList();
            case ChoiceKind.Mode:
                return (spec.Labels ?? []).Select((l, i) => new OptionView(i + 1, l))
                    .Where(o => !spec.UnusedThisTurn || source.OnceTurns.GetValueOrDefault(ModesEffect.ModeTurnKey(o.Id)) != g.Turn).ToList();
            default:
                var zone = spec.Zone;
                return players.SelectMany(p => p.Cards(zone).Concat(spec.AlsoGraveyard ? p.Graveyard : [])
                        .Where(c => !(spec.Other && c.CardId == source.CardId) && !(spec.Untapped && c.Tapped) && spec.Filter.Matches(c)
                                    && (zone != Zone.Battlefield || Targetable(c, p))
                                    && (spec.OnlyIds == null || spec.OnlyIds.Contains(c.CardId))
                                    && !(spec.WithCounters && c.Counters.Values.All(v => v <= 0))
                                    && !(spec.CounterKind is { } kind && c.Counters.GetValueOrDefault(kind) <= 0)
                                    && !(spec.EnteredThisTurn && c.EnteredTurn != g.Turn)
                                    && !(spec.AttackedThisTurn && c.AttackedTurn != g.Turn)
                                    && !(spec.CrewedSource && !(source.CrewedByTurn == g.Turn && source.CrewedBy.Contains(c.CardId)))
                                    && !(spec.Enlistable && (c.InCombat || Sick(g, p, c)))
                                    && !(spec.PaidWithX && !FaceDownCards.CanMask(c))
                                    && !(spec.Imprinted && !source.Imprinted.Contains(c.CardId)))
                        .Select(c => spec.CounterKind is { } kind && c.Counters[kind] is var has
                            ? OptionView.Of(c, $"{Label(c, p)} ({has})") with { Times = has } : OptionView.Of(c, Label(c, p))))
                    .Concat(spec.PlayersWithCounters ? players.Where(p => !p.Lost && p.Counters.Values.Any(v => v > 0)).Select(p => new OptionView(-p.Seat, p.Name)) : [])
                    .ToList();
        }
    }

    public static ChoiceView[] Views(GameState g, int seat, Ability ab, GameCard source) =>
        ab.Choices.Select(c => new ChoiceView(c.Kind.ToString(), Strings.Get($"choice.{c.Kind}", new { what = c.Prompt }),
            MinOf(c, source), MaxOf(g, seat, c, source), Options(g, seat, c, source).Select(o => c.CrewPower > 0 || c.ShowStationPower ? CrewOption(g, o, c.CrewPower > 0) : o).ToArray())
            {
                CrewPower = c.CrewPower, Repeat = c.Repeat || c.CounterKind != null,
                ForMode = c.ForMode > 0 ? new ModeLink(c.ModeSlot, c.ForMode, c.ForCopy) : null,
            }).ToArray();

    /// <summary>How many can be picked: Drown in Dreams, both modes only for a player controlling a commander.</summary>
    private static int MaxOf(GameState g, int seat, ChoiceSpec spec, GameCard? source = null) =>
        spec.KickedN > 0 && source?.Kicked > 0 ? spec.KickedN
        : spec.OneUnlessCommander && !g.Player(seat).Battlefield.Any(c => c.IsCommander) ? Math.Min(1, spec.Max) : spec.Max;

    private static int MinOf(ChoiceSpec spec, GameCard? source) => spec.KickedN > 0 && source?.Kicked > 0 ? spec.KickedN : spec.Min;

    /// <summary>Total power of the creatures picked to crew a Vehicle.</summary>
    private static int CrewPowerOf(GameState g, IEnumerable<int> ids) =>
        ids.Sum(id => TappingPower(g, id, true));

    /// <summary>A creature to crew or station with, its power in the label ("Grizzly Bears (2)") and in <see cref="OptionView.Power"/>.</summary>
    private static OptionView CrewOption(GameState g, OptionView o, bool crewing)
    {
        var power = TappingPower(g, o.Id, crewing);
        return new OptionView(o.Id, $"{o.Label} ({power})") { Power = power };
    }

    private static int[][] CheckAnswers(GameState g, int seat, Ability ab, GameCard source, int[][]? answers)
    {
        answers ??= [];
        var result = new int[ab.Choices.Length][];
        for (var i = 0; i < ab.Choices.Length; i++)
        {
            var spec = ab.Choices[i];
            var picked = (i < answers.Length ? answers[i] : []).ToArray();
            if (spec is { Repeat: false, CounterKind: null }) picked = picked.Distinct().ToArray();
            // A mode's targets: none if that mode wasn't picked (or not that many times).
            if (spec.ForMode > 0 && spec.ModeSlot < i && result[spec.ModeSlot].Count(m => m == spec.ForMode) <= spec.ForCopy) picked = [];
            var views = Options(g, seat, spec, source);
            var options = views.Select(o => o.Id).ToHashSet();
            if (picked.Any(id => !options.Contains(id)) || views.Any(o => o.Times is { } times && picked.Count(id => id == o.Id) > times))
                throw new GameRuleException(Strings.Get("error.rules.badChoice", new { what = spec.Prompt }));
            var max = MaxOf(g, seat, spec, source);
            if (picked.Length > max) throw new GameRuleException(Strings.Get("error.rules.tooMany", new { what = spec.Prompt, n = max }));
            if (picked.Length < Math.Min(MinOf(spec, source), options.Count))
                throw new GameRuleException(Strings.Get("error.rules.choose", new { what = spec.Prompt }));
            if (spec.OneGraveyard && picked.Select(id => g.Find(id).Player).Distinct().Count() > 1)
                throw new GameRuleException(Strings.Get("error.rules.oneGraveyard"));
            result[i] = picked;
        }
        // Vindictive Lich: "Each mode must target a different player."
        for (var s = 0; s < ab.Choices.Length; s++)
        {
            if (!ab.Choices[s].DifferentPlayers) continue;
            var players = ab.Choices.Select((c, i) => (c, i)).Where(x => x.c.ForMode > 0 && x.c.ModeSlot == s && x.c.Kind == ChoiceKind.Player)
                .SelectMany(x => result[x.i]).ToList();
            if (players.Count != players.Distinct().Count())
                throw new GameRuleException(Strings.Get("error.rules.differentPlayers"));
        }
        return result;
    }

    // ---- Resolving and activating ----

    /// <summary>The same trigger waiting more than once (Blood Artist with fifteen Squirrels dying): all of them with
    /// the same choices, as far as they still fit. One log line.</summary>
    /// <summary>A cast spell or an activated ability waiting to resolve (not a trigger, nor a waiting entry of its own).</summary>
    public static bool IsOnStack(PendingTrigger t) => t.Activated != null || t.Custom == null && t.Of.Kind == AbilityKind.Spell;

    /// <summary>The spells and activated abilities waiting to resolve, top (cast last) first.</summary>
    public static IEnumerable<PendingTrigger> Stack(GameState g) => g.Pending.Where(IsOnStack).Reverse();

    /// <summary>What has to resolve before <paramref name="t"/>: the top of the stack, if it isn't itself (or the same spell).</summary>
    public static PendingTrigger? Above(GameState g, PendingTrigger t) =>
        IsOnStack(t) && StackTop(g) is { } top && top != t
        && (top.SourceCardId != t.SourceCardId || top.Activated != null || t.Activated != null) ? top : null;

    /// <summary>The spell or activated ability that resolves next, or null.</summary>
    public static PendingTrigger? StackTop(GameState g) => g.Pending.LastOrDefault(IsOnStack);

    public static string ResolveAll(GameState g, int seat, int pendingId, int[][]? answers, bool skip, int seed)
    {
        var first = g.Pending.FirstOrDefault(x => x.Id == pendingId) ?? throw new GameRuleException(Strings.Get("error.rules.pendingGone"));
        var same = SameAs(g, first).ToList();
        var log = Resolve(g, seat, pendingId, answers, skip, seed);
        var n = 1;
        foreach (var p in same.Skip(1))
        {
            var at = g.Pending.IndexOf(p);
            if (at < 0) continue;
            try
            {
                Resolve(g, seat, p.Id, answers, skip, seed + n);
                n++;
            }
            catch (GameRuleException)
            {
                // Targets gone, or no mana left to pay (extort): it and the rest wait.
                if (!g.Pending.Contains(p)) g.Pending.Insert(Math.Min(at, g.Pending.Count), p);
                break;
            }
        }
        return n == 1 ? log : Strings.Get("log.rules.times", new { text = log, n });
    }

    /// <summary>Waiting triggers that are the same as <paramref name="t"/>: same card, same ability (itself first).</summary>
    public static IEnumerable<PendingTrigger> SameAs(GameState g, PendingTrigger t) =>
        t.Activated != null ? [t] : g.Pending.Where(p => p.Activated == null && p.Seat == t.Seat && p.Chooser == t.Chooser
            && p.RedirectBy == null && t.RedirectBy == null && p.Retarget == null && t.Retarget == null && p.SourceCardId == t.SourceCardId && p.Ability == t.Ability && ReferenceEquals(p.Custom, t.Custom) || p == t);

    public static string Resolve(GameState g, int seat, int pendingId, int[][]? answers, bool skip, int seed)
    {
        var p = g.Pending.FirstOrDefault(x => x.Id == pendingId) ?? throw new GameRuleException(Strings.Get("error.rules.pendingGone"));
        if ((p.Chooser ?? p.Seat) != seat) throw new GameRuleException(Strings.Get("error.rules.notYours", new { card = p.Name }));
        // The stack: the spell cast last resolves first (a counterspell before what it counters). Skipping (done by
        // hand, countered by hand) is still allowed for any of them.
        if (!skip && Above(g, p) is { } top)
            throw new GameRuleException(Strings.Get("error.stack.notTop", new { card = p.Name, top = top.Name }));
        if (!skip && Buybacks.Unpaid(g, p) is { } unpaid)
            throw new GameRuleException(Strings.Get("error.rules.buybackFirst", new { card = p.Name, cost = unpaid.Of.Text }));
        if (!skip && Flashbacks.Unpaid(g, p) is { } flashback)
            throw new GameRuleException(Strings.Get("error.rules.buybackFirst", new { card = p.Name, cost = flashback.Of.Text }));
        if (!skip && Squads.Unpaid(g, p) is { } squad)
            throw new GameRuleException(Strings.Get("error.rules.buybackFirst", new { card = p.Name, cost = squad.Of.Text }));
        var chooser = g.Name(seat);
        seat = p.Seat; // Imp's Mischief: picked by another player, still its controller's
        var ab = p.Of;
        var source = g.TryFind(p.SourceCardId)?.Card ?? new GameCard { CardId = p.SourceCardId, Owner = seat, Id = new MtgCardId(p.Name, "", "", null), Info = p.Info };
        var name = chooser;

        // Willbender: its choices are made already, but for the new target. Not picking one leaves it as it was.
        int[][]? made = null;
        if (p.Retarget is { } re)
        {
            made = Retargeted(g, p, re, source, skip ? [] : CheckAnswers(g, seat, ab, source, answers)[0]);
            (ab, skip) = (p.Full, false);
        }
        if (skip && ab.OnSkip is { } onSkip)
        {
            g.Pending.Remove(p);
            var sx = new EffectContext { G = g, Seat = seat, Source = source, Answers = [], Seed = seed, X = p.X, TriggerTurn = p.Turn };
            sx.Run(onSkip);
            CheckDeaths(g, sx.Touched);
            return Strings.Get("log.rules.declined", new { player = name, card = p.Name, text = Short(ab.Text) });
        }
        if (skip || !ab.Supported)
        {
            g.Pending.Remove(p);
            // Done by hand: it resolved. (Skipping one the game can do: it was countered, or has no target.)
            if (!ab.Supported) Buybacks.Resolved(g, p);
            SagaDone(g, p.SourceCardId);
            return Strings.Get(ab.Supported ? "log.rules.skipped" : "log.rules.byHand", new { player = name, card = p.Name });
        }
        if (p.Activated is { } activated) return ResolveActivated(g, p, made != null ? activated with { Picked = made } : activated, seed);
        if (made != null && made[p.Retarget!.Slot].Length == 0)
        {
            g.Pending.Remove(p);
            SagaDone(g, p.SourceCardId);
            return Strings.Get("log.rules.targetsGone", new { player = g.Name(seat), card = p.Name, text = Short(ab.Text) });
        }
        var picked = made ?? CheckAnswers(g, seat, ab, source, answers);
        // Marshal's Anthem: "up to X target creature cards".
        for (var i = 0; i < ab.Choices.Length; i++)
            if (ab.Choices[i].MaxIsX && (ab.XFrom is { } mx ? CountX(g, seat, mx, source) : p.X) is var maxX && picked[i].Length > maxX)
                throw new GameRuleException(Strings.Get("error.rules.tooMany", new { what = ab.Choices[i].Prompt, n = maxX }));
        if (p.RedirectBy is { } by && AskNewTarget(g, p, picked, by, source))
            return Strings.Get("log.rules.newTargetAsked", new { player = name, card = p.Name, targets = TargetsText(g, seat, source, ab, picked), other = g.Name(by) });
        g.Pending.Remove(p);
        // Gift: the opponent gets it first.
        if (ab.Kind == AbilityKind.Spell && p.Custom == null && source.Kicked > 0 && source.Info.Kicker?.Gift != null) GiveGift(g, seat, source);
        if (ab.OnceIfDone && p.Custom == null && g.TryFind(p.SourceCardId) is { } od) od.Card.OnceTurns[p.Ability] = g.Turn;
        var targets = Run(g, seat, source, ab, picked, seed, p.X, p.EventCardId, p.EventSeat, p.Turn, () => Buybacks.Resolved(g, p));
        // Paradigm: "After you first resolve a spell with this name, ...".
        if (ab.Kind == AbilityKind.Spell && p.Custom == null && source.Info.Keywords.Contains("paradigm") && g.TryFind(source.CardId) is { Zone: Zone.Exile }
            && g.Player(seat) is var pp && !pp.Paradigms.Any(id => g.TryFind(id)?.Card.Id.Name == source.Id.Name))
            pp.Paradigms.Add(source.CardId);
        SagaDone(g, p.SourceCardId);
        if (ab.Secret) return Strings.Get("log.rules.votedSecret", new { player = name, card = p.Name });
        return Strings.Get("log.rules.resolved", new { player = name, card = p.Name, text = Short(ab.Text), targets });
    }

    /// <summary>The mana sources the game would tap to pay for the ability (null: it can't be used now).</summary>
    public static int[]? PayPlan(GameState g, int seat, GameCard card, int index)
    {
        try { return CheckCost(g, seat, card, index).Payment.Tapped.Select(c => c.CardId).ToArray(); }
        catch (GameRuleException) { return null; }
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

    private static (Ability Ability, ManaPayment.Payment Payment) CheckCost(GameState g, int seat, GameCard card, int index, int[]? sources = null, int x = 0)
    {
        var p = g.Player(seat);
        RefreshGrants(g);
        var abilities = Abilities(card);
        if (index < 0 || index >= abilities.Length || abilities[index] is not { Kind: AbilityKind.Activated } ab)
            throw new GameRuleException(Strings.Get("error.rules.noAbility", new { card = card.Id.Name }));
        if (!ab.Supported) throw new GameRuleException(Strings.Get("error.rules.byHand"));
        if (SplitSecond(g) is { } ss && !ab.Effects.All(e => e is AddManaEffect))
            throw new GameRuleException(Strings.Get("error.rules.splitSecond", new { card = ss.Name }));
        if (!(ab.FromGraveyard ? p.Graveyard : ab.FromHand ? p.Hand : p.Battlefield).Contains(card))
            throw new GameRuleException(Strings.Get(ab.FromGraveyard ? "error.rules.notInGraveyard" : ab.FromHand ? "error.rules.notInHand" : "error.rules.notOnField", new { card = card.Id.Name }));
        // Faith's Fetters: "its activated abilities can't be activated".
        if (!ab.FromHand && !ab.FromGraveyard && Cants(g, card).Any(e => e.Abilities))
            throw new GameRuleException(Strings.Get("error.rules.cantActivate", new { card = card.Id.Name }));
        // Scourge of Nel Toth: cast from the graveyard, so a creature's timing.
        if (ab.Effects.Any(e => e is CastSelfFromGraveyardEffect) && g.ActiveSeat != seat && !HasFlash(g, card))
            throw new GameRuleException(Strings.Get("error.cast.notYourTurn", new { card = card.Id.Name }));
        var cost = ab.Cost!;
        // Sliver Hive: "Activate only if you control a Sliver."
        if (ab.OnlyIf is { } only && only.StartsWith("control:") && !p.Battlefield.Any(CardFilter.Parse(only[8..]).Matches))
            throw new GameRuleException(Strings.Get("error.rules.onlyIfControl", new { what = only[8..] }));
        // "Activate only if you control another colorless creature."
        if (ab.OnlyIf is { } onlyOther && onlyOther.StartsWith("controlOther:") && onlyOther["controlOther:".Length..] is var otherWhat
            && CardFilter.Parse(otherWhat) is var otherFilter && !p.Battlefield.Any(c => c != card && otherFilter.Matches(c)))
            throw new GameRuleException(Strings.Get("error.rules.onlyIfControl", new { what = "another " + otherWhat }));
        switch (ab.OnlyIf)
        {
            case "sorcery" when g.ActiveSeat != seat || g.Pending.Any(IsOnStack):
                throw new GameRuleException(Strings.Get("error.rules.sorcery", new { card = card.Id.Name }));
            case "yourTurn" when g.ActiveSeat != seat:
                throw new GameRuleException(Strings.Get("error.rules.yourTurn", new { card = card.Id.Name }));
            case "entered2" when (p.EnteredCountTurn == g.Turn ? p.EnteredCount : 0) < 2:
                throw new GameRuleException(Strings.Get("error.rules.entered2", new { n = p.EnteredCountTurn == g.Turn ? p.EnteredCount : 0 }));
            // Steel Hellkite: "Activate only once each turn."
            case "once" when card.OnceTurns.GetValueOrDefault(index) == g.Turn:
                throw new GameRuleException(Strings.Get("error.rules.onceEachTurn", new { card = card.Id.Name }));
        }
        if (ab.MaxPerTurn > 0 && ActivatedThisTurn(g, card, index) >= ab.MaxPerTurn)
            throw new GameRuleException(Strings.Get("error.rules.timesEachTurn", new { card = card.Id.Name, n = ab.MaxPerTurn }));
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
            var power = p.Battlefield.Where(IsCreature).Sum(c => Math.Max(0, Power(g, p, c) ?? 0));
            if (power < ph.MinPower) throw new GameRuleException(Strings.Get("error.rules.totalPower", new { n = ph.MinPower, power }));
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
        var payment = ManaPayment.Pay(AnyColor(g, p, ManaPayment.Parse(cost.Mana, x)), ManaPayment.Only(ManaPayment.Sources(g, p, card), sources), 0)
            ?? throw new GameRuleException(Strings.Get(sources != null ? "error.rules.pickedMana" : "error.rules.mana", new { cost = cost.Mana }));
        foreach (var spec in new[] { cost.Sacrifice, cost.Discard, cost.TapOthers, cost.RemoveCounterFrom, cost.ReturnToHand, cost.ExileFromGraveyard }.OfType<ChoiceSpec>())
            if (Options(g, seat, spec, card).Count < spec.Min)
                throw new GameRuleException(Strings.Get("error.rules.nothingTo", new { what = spec.Prompt }));
        // Crew N: enough power among the creatures that could be tapped.
        if (cost.TapOthers is { CrewPower: > 0 } crew && CrewPowerOf(g, Options(g, seat, crew, card).Select(o => o.Id)) < crew.CrewPower)
            throw new GameRuleException(Strings.Get("error.rules.crewPower", new { n = crew.CrewPower, card = card.Id.Name }));
        return (ab, payment);
    }

    /// <summary>How often ability <paramref name="index"/> was activated this turn (counted only for <see cref="Ability.MaxPerTurn"/>).</summary>
    private static int ActivatedThisTurn(GameState g, GameCard card, int index) =>
        card.Activations.TryGetValue(index, out var done) && done.Turn == g.Turn ? done.Count : 0;

    public static string Activate(GameState g, int seat, int cardId, int index, int[][]? answers, int seed, int[]? sources = null, int xValue = 0)
    {
        var (_, _, card) = g.Find(cardId);
        var (ab, payment) = CheckCost(g, seat, card, index, sources, Math.Max(0, xValue));
        var picked = CheckAnswers(g, seat, ab, card, answers);
        var cost = ab.Cost!;
        var p = g.Player(seat);
        // Illusionary Mask: the mana for X is what the picked card's cost needs, and any other for the rest.
        for (var i = 0; i < ab.Choices.Length; i++)
            if (ab.Choices[i].PaidWithX && picked[i] is [var maskedId, ..] && g.Find(maskedId).Card is var toMask)
                payment = FaceDownCards.MaskPayment(g, p, card, toMask, Math.Max(0, xValue), sources)
                    ?? throw new GameRuleException(Strings.Get("error.rules.maskCost", new { card = toMask.Id.Name, cost = toMask.Info.ManaCost, x = Math.Max(0, xValue) }));
        for (var i = 0; i < ab.Choices.Length; i++)
            if (ab.Choices[i] is { CrewPower: > 0 } crew && CrewPowerOf(g, picked[i]) < crew.CrewPower)
                throw new GameRuleException(Strings.Get("error.rules.crewPower", new { n = crew.CrewPower, card = card.Id.Name }));

        // Tapped for mana: Wild Growth on it adds its own. As it is now: it may be sacrificed for the cost itself.
        var extra = ab.TapsForMana ? ManaPayment.Extras(g).GetValueOrDefault(card.CardId, "") : "";

        // Pay.
        if (cost.Tap) card.Tapped = true;
        if (cost.TapHost && card.AttachedTo is { } hostId) g.Find(hostId).Card.Tapped = true;
        // "{X}: ...": the X paid.
        var x = cost.Mana?.Contains("{X}") == true ? Math.Max(0, xValue) : 0;
        if (ab.OnlyIf == "once") card.OnceTurns[index] = g.Turn;
        if (ab.MaxPerTurn > 0) card.Activations[index] = (g.Turn, ActivatedThisTurn(g, card, index) + 1);
        if (ab.FromGraveyard) p.GraveyardUseTurn = g.Turn;
        // Geralf: "where X is the sacrificed creature's toughness": as it was before it went.
        // Altar of Dementia: "... power"; "... mana value".
        if (ab.XFrom is { Sacrificed: true } xs && cost.Sacrifice != null)
            for (var i = 0; i < ab.Choices.Length; i++)
                if (ab.Choices[i] == cost.Sacrifice && picked[i] is [var sid, ..])
                {
                    var sc = g.Find(sid).Card;
                    x = xs.SacrificedManaValue ? (sc.FaceDown ? 0 : (int)sc.Info.ManaValue)
                        : Math.Max(0, (xs.SacrificedPower ? Power(g, p, sc) : Toughness(g, p, sc, false)) ?? 0);
                }
        // Mr. House: "plus an additional six-sided die for each mana from Treasures spent to activate this ability".
        if (ab.XFrom is { TreasuresSpent: true }) x = 1 + payment.Tapped.Count(c => c.Info.SacrificeForMana && c.Type.Contains("Treasure"));
        ManaPayment.TapFor(g, seat, payment);
        p.Life -= cost.Life;
        if (cost.CounterKind is { } kind)
        {
            var change = cost.IsLoyalty ? cost.Loyalty : -cost.RemoveCounters;
            // Innkeeper's Talent: a loyalty ability's + counters are put on by its controller too.
            if (change > 0) change = CountersMade(g, p, change, kind, seat);
            var had = card.Counters.GetValueOrDefault(kind);
            card.Counters[kind] = had + change;
            CountersRemoved(g, card, kind, had);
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
                foreach (var id in picked[i])
                {
                    g.Find(id).Card.Tapped = true;
                    if (!ab.Effects.Any(e => e is CrewEffect)) continue;
                    if (card.CrewedByTurn != g.Turn) (card.CrewedBy, card.CrewedByTurn) = ([], g.Turn);
                    card.CrewedBy.Add(id);
                }
            if (ab.Choices[i] == cost.ReturnToHand)
                foreach (var id in picked[i]) new MoveAction(id, Zone.Hand) { Seat = seat }.Apply(g);
            if (ab.Choices[i] == cost.ExileFromGraveyard)
                foreach (var id in picked[i]) new MoveAction(id, Zone.Exile) { Seat = seat }.Apply(g);
            if (ab.Choices[i] == cost.RemoveCounterFrom)
                foreach (var id in picked[i])
                {
                    // One counter, of the kind it has most of.
                    var c = g.Find(id).Card;
                    if (c.Counters.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault() is { } most)
                        new CounterAction(id, most, -1) { Seat = seat }.Apply(g);
                }
        }
        if (cost.DiscardHand) foreach (var h in p.Hand.Where(h => h != card).ToList()) ToGraveyard(h.CardId);
        if (cost.ExileSelf) new MoveAction(card.CardId, Zone.Exile) { Seat = seat }.Apply(g);
        else if (cost.SacrificeSelf) Sacrifice(g, seat, card);
        else if (cost.DiscardSelf) ToGraveyard(card.CardId);
        if (ab.FromHand && cost.DiscardSelf) Cycled(g, seat, card);

        if (CouldBeCountered(g, seat, ab, card, picked)) return PutOnStack(g, seat, card, index, ab, picked, x);
        var targets = Run(g, seat, card, ab, picked, seed, x, null);
        if (ab.TapsForMana)
        {
            p.Pool += extra;
            // First-turn mana: the mana it cost was counted when that was made.
            if (GameStats.IsFirstTurn(g, p)) p.Stats.FirstTurnMana += extra.Length - (ManaPayment.Parse(cost.Mana) is var c ? c.Generic + c.Pips.Length : 0);
        }
        return Strings.Get("log.rules.activated", new { player = p.Name, card = card.Id.Name, text = Short(ab.Text), targets });
    }

    /// <summary>Counter a permanent spell (its card is on the battlefield already): to its owner's graveyard, its enter
    /// triggers gone, and nothing sees it leave.</summary>
    public static void CounterPermanentSpell(GameState g, int seat, int id)
    {
        g.Pending.RemoveAll(t => t.SourceCardId == id || t.EventCardId == id);
        var before = g.Pending.Count;
        new MoveAction(id, Zone.Graveyard) { Seat = seat, Countered = true }.Apply(g);
        for (var i = g.Pending.Count - 1; i >= before; i--)
            if (g.Pending[i].EventCardId == id) g.Pending.RemoveAt(i);
        if (g.LastPermanentCast == id) g.LastPermanentCast = null;
    }

    /// <summary>Whether this is an Aura that was just cast getting what it enchants: the target of the Aura spell. (One put
    /// onto the battlefield some other way doesn't target.)</summary>
    private static bool IsAuraSpell(GameState g, int seat, GameCard source, Ability ab) =>
        ab is { Kind: AbilityKind.Triggered, Trigger.Event: TriggerEvent.Enters, Effects: [AttachEffect or EnchantPlayerEffect] }
        && ab.Text.StartsWith("Enchant ", StringComparison.OrdinalIgnoreCase)
        && source.CastTurn == g.Turn && source.CastSeat == seat && source.AttachedTo == null && source.CastAs?.Info.Type.Contains("Aura") == true
        && g.TryFind(source.CardId) is { Zone: Zone.Battlefield };

    /// <summary>Ward, Diffusion Sliver, Unsettled Mariner: for each target that's an opponent or a card an opponent
    /// controls, its ward and each <see cref="TargetTaxEffect"/> watching it: the cost, paid from <paramref name="seat"/>'s
    /// untapped mana. Null if all are paid (or there are none); else the log text of it being countered (nothing else
    /// happens).</summary>
    private static string? TargetTax(GameState g, int seat, GameCard source, Ability ab, int[][] picked)
    {
        var p = g.Player(seat);
        var aura = IsAuraSpell(g, seat, source, ab);
        // Nothing to pay for: it can't be countered.
        if ((aura || ab.Kind == AbilityKind.Spell) && Uncounterable(g, source)) return null;

        bool Paid(string cost, string paidLog, string counteredLog, object args)
        {
            if (ManaPayment.Pay(ManaPayment.Parse(cost), ManaPayment.Sources(g, p), p.Life) is not { } payment)
            {
                g.Notes.Add(Strings.Get(counteredLog, args));
                if (aura) CounterPermanentSpell(g, seat, source.CardId);
                return false;
            }
            ManaPayment.TapFor(g, seat, payment);
            g.Notes.Add(Strings.Get(paidLog, args));
            return true;
        }

        var seen = new HashSet<int>(); // targeted twice by the same spell: it became the target once
        for (var i = 0; i < ab.Choices.Length && i < picked.Length; i++)
        {
            var spec = ab.Choices[i];
            if (spec.Zone != Zone.Battlefield || spec.Kind is not (ChoiceKind.Card or ChoiceKind.AnyTarget or ChoiceKind.Player)
                || !aura && !Regex.IsMatch(spec.Prompt, @"\btarget\b", RegexOptions.IgnoreCase)) continue;
            foreach (var id in picked[i])
            {
                if (!seen.Add(id)) continue;
                GamePlayer owner;
                GameCard? card = null;
                if (id < 0) owner = g.Player(-id);
                else if (g.TryFind(id) is { Zone: Zone.Battlefield } f) (owner, card) = (f.Player, f.Card);
                else continue;
                var target = card != null ? Shown(card) : owner.Name;
                // Ward {N}: countered unless its controller pays {N} (paid from untapped mana when it can be).
                if (owner != p && card != null && KeywordAmount(g, card, "ward") is > 0 and var ward
                    && !Paid($"{{{ward}}}", "log.rules.wardPaid", "log.rules.wardCountered", new { player = p.Name, card = target, cost = $"{{{ward}}}" })) return "";
                foreach (var q in g.Players.Where(q => q != p))
                foreach (var s in q.Battlefield.Where(s => !s.FaceDown).ToList())
                foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<TargetTaxEffect>())
                    if (e.Watches(q, s, owner, card)
                        && !Paid(e.Cost, "log.rules.diffusionPaid", "log.rules.diffusionCountered", new { player = p.Name, source = s.Id.Name, card = target, cost = e.Cost })) return "";
            }
        }
        return null;
    }

    /// <summary>The " → targets" part of the log: what was picked, by name (empty when nothing was).</summary>
    private static string TargetsText(GameState g, int seat, GameCard source, Ability ab, int[][] picked)
    {
        var names = new List<string>();
        for (var i = 0; i < ab.Choices.Length; i++)
        {
            if (ab.Choices[i].Kind == ChoiceKind.Top || ab.Choices[i].PaidWithX ||
                ab.Choices[i].Kind == ChoiceKind.Library && !(ab.Choices[i].Search is { } s && (s.Reveal || s.To != Zone.Hand)))
            {
                if (picked[i].Length > 0) names.Add(Strings.Plural("log.cards", picked[i].Length));
                continue;
            }
            if (ab.Choices[i].Kind is ChoiceKind.CreatureType or ChoiceKind.Color or ChoiceKind.Mode or ChoiceKind.Ability)
            {
                var opts = Options(g, seat, ab.Choices[i], source);
                names.AddRange(picked[i].Select(id => opts.FirstOrDefault(o => o.Id == id)?.Label).OfType<string>());
                continue;
            }
            // Gone already (sacrificed to pay for it: said separately).
            names.AddRange(picked[i].Distinct().Select(id => id < 0 ? g.Name(-id) : g.TryFind(id)?.Card is { } c ? Shown(c) : null).OfType<string>());
        }
        return names.Count == 0 ? "" : Strings.Get("log.rules.targets", new { names = string.Join(Strings.Get("list.comma"), names) });
    }

    /// <summary>Run the effects; returns the " → targets" part of the log.</summary>
    private static string Run(GameState g, int seat, GameCard source, Ability ab, int[][] picked, int seed, int x, int? eventCard, int? eventSeat = null, int turn = 0, Action? resolved = null)
    {
        var targets = TargetsText(g, seat, source, ab, picked); // before anything moves
        // Diffusion Sliver: targeting an opponent's Sliver costs {2} more, or it is countered.
        if (TargetTax(g, seat, source, ab, picked) is { } countered) return countered;
        // Clown Car: "roll X six-sided dice" as it enters: the X it was cast with.
        if (x == 0 && ab.XFrom == null && ab.Trigger is { Event: TriggerEvent.Enters } && source.CastX > 0) x = source.CastX;
        if (ab.XFrom is { FromEvent: true } xe)
            x = eventCard is { } ec && g.TryFind(ec) is { } ef
                ? xe.EventManaValue ? (int)ef.Card.Info.ManaValue
                : ef.Zone == Zone.Battlefield ? Math.Max(0, (xe.EventPower ? Power(g, ef.Player, ef.Card) : Toughness(g, ef.Player, ef.Card, false)) ?? 0)
                : Math.Max(0, xe.EventPower ? ef.Card.LastPower : ef.Card.LastToughness)
                : xe.EventManaValue && eventCard is { } gid && g.GoneTokens.GetValueOrDefault(gid) is { } goneCard ? (int)goneCard.Info.ManaValue
                : 0;
        else if (ab.XFrom is { FromCost: false } xf) x = CountX(g, seat, xf, source);
        CrimeCheck(g, seat, ab, picked);
        var ctx = new EffectContext { G = g, Seat = seat, Source = source, Answers = picked, Seed = seed, X = x, EventCardId = eventCard, EventSeat = eventSeat,
            TriggerTurn = turn == 0 ? g.Turn : turn };
        g.TogetherSince = g.NextStamp;
        var outer = g.ResolvingSpell;
        if (ab.Kind == AbilityKind.Spell) g.ResolvingSpell = source.CardId;
        try { ctx.Run(ab.Effects); }
        finally { g.ResolvingSpell = outer; }
        resolved?.Invoke(); // not when it was countered above
        CheckDeaths(g, ctx.Touched);
        return targets;
    }

    public static int CountX(GameState g, int seat, XCount x, GameCard? source = null)
    {
        var p = g.Player(seat);
        var here = source != null && g.TryFind(source.CardId) is { Zone: Zone.Battlefield } sf ? sf : ((GamePlayer Player, Zone Zone, GameCard Card)?)null;
        // Cabal Coffers with Urborg: every land is a Swamp.
        var landTypes = new Lazy<string[]>(() => ManaPayment.AllLandTypes(g));
        var n = x.Life ? p.Life : x.Foretold ? p.Exile.Count(c => c.Foretold) + (x.Hand ? p.Hand.Count : 0) : x.Hand ? p.Hand.Count
            // ED-E, Yes Man: on it, or as it last was if it's gone.
            : x.SelfCounters is "*" ? (here != null ? here.Value.Card.Counters : source?.LastCounters)?.Values.Where(v => v > 0).Sum() ?? 0
            : x.SelfCounters is { } k ? (here != null ? here.Value.Card.Counters.GetValueOrDefault(k) : source?.LastCounters.GetValueOrDefault(k) ?? 0)
            : x.Kicks ? source?.Kicked ?? 0
            : x.PaidLife ? source?.PaidLife ?? 0
            : x.SelfPower ? (here is { } h ? Math.Max(0, Power(g, h.Player, h.Card) ?? 0) : 0)
            : x.OpponentsAttacked ? p.AttackedSeats.Count(s => s != seat)
            : x.ColorsAmong ? "WUBRG".Count(col => p.Battlefield.Any(c => c.Colors.Contains(col)))
            : x.Other && x.Yours is { } of ? p.Battlefield.Count(c => c.CardId != source?.CardId && of.Matches(c))
            : x.DiedYours ? (p.DiedCountTurn == g.Turn ? p.DiedCount : 0)
            : x.OpponentPoison ? g.Players.Where(q => q.Seat != seat && !q.Lost).Sum(q => q.Counters.GetValueOrDefault("poison"))
            : x.Party ? PartySize(p)
            : x.OpponentCount ? g.Players.Count(q => q.Seat != seat && !q.Lost)
            : x.AttackingYou ? g.Players.Where(q => q.Seat != seat).Sum(q => q.Battlefield.Count(c => c.InCombat && IsCreature(c) && q.Seat == g.ActiveSeat
                && AttackedSeat(g, c, q) == seat && AttackedWalker(g, c) == null))
            : x.GreatestPower ? p.Battlefield.Where(IsCreature).Select(c => Power(g, p, c) ?? 0).DefaultIfEmpty(0).Max()
            : x.GreatestManaValue ? p.Battlefield.Where(c => !c.FaceDown).Select(c => (int)c.Info.ManaValue).DefaultIfEmpty(0).Max()
            : x.CommanderManaValue ? g.Players.SelectMany(q => q.Battlefield).Concat(p.Command).Where(c => c.IsCommander && c.Owner == seat && !c.FaceDown)
                .Select(c => (int)c.Info.ManaValue).DefaultIfEmpty(0).Max()
            : x.DistinctPowers ? p.Battlefield.Where(IsCreature).Select(c => Power(g, p, c) ?? 0).Distinct().Count()
            : x.DiedAll ? g.Players.Where(q => q.DiedCountTurn == g.Turn).Sum(q => q.DiedCount)
            : x.FewerCreatureOpponents ? g.Players.Count(q => q.Seat != seat && q.Battlefield.Count(IsCreature) < p.Battlefield.Count(IsCreature))
            : x.MoreLandsBy > 0 ? g.Players.Count(q => q.Seat != seat && !q.Lost && q.Battlefield.Count(c => c.IsLand) >= p.Battlefield.Count(c => c.IsLand) + x.MoreLandsBy)
            : x.Devotion != ' ' ? p.Battlefield.Where(c => !c.FaceDown).Sum(c => Regex.Matches(c.Info.ManaCost ?? "", $@"\{{[^}}]*{x.Devotion}[^}}]*\}}").Count)
            : x.Yours is { } f ? (x.Graveyard
                    ? x.AllPlayers ? g.Players.SelectMany(q => q.Graveyard) : x.Opponents ? g.Players.Where(q => q.Seat != seat).SelectMany(q => q.Graveyard) : p.Graveyard
                    : x.AllPlayers ? g.Players.SelectMany(q => q.Battlefield) : x.Opponents ? g.Players.Where(q => q.Seat != seat).SelectMany(q => q.Battlefield) : p.Battlefield)
                .Count(c => f.Matches(c) || !x.Graveyard && c.Type.Contains("Land") && f.Tapped == null && landTypes.Value.Length > 0 && f.Matches(c, landTypes.Value))
            : 0;
        return x.Half ? n / 2 : n;
    }

    internal static string Shown(GameCard c) => c.FaceDown || c.Foretold ? Strings.Get("card.aFaceDown") : c.Id.Name;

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
            if (p != controller && !e.AllPlayers || e.Other && s == card || !MatchesNow(g, e.Filter, card)) continue;
            if (e.ChosenColor && (s.ChosenColor is not { } chosen || !card.Colors.Contains(chosen))) continue;
            if (e.ChosenType && (s.ChosenMode is not { } ct || !HasSubtype(card, ct))) continue;
            if (e.MinGraveyard > 0 && p.Graveyard.Count < e.MinGraveyard) continue;
            var times = e.PerCounter is { } kind ? s.Counters.GetValueOrDefault(kind)
                : e.PerOther is { } po ? g.Players.SelectMany(q => q.Battlefield).Count(o => o != card && !o.FaceDown && po.Matches(o))
                : 1;
            if (times > 0) yield return (e.P * times, e.T * times, s);
        }
        // Squirrel Mob: "+1/+1 for each other Squirrel on the battlefield".
        foreach (var e in Abilities(card).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<SelfBoostEffect>())
        {
            var n = g.Players.Where(p => IsWhose(e.Whose, p.Seat, controller.Seat)).SelectMany(p => p.Battlefield)
                .Count(c => (!e.Other || c != card) && IsCreature(c) && e.Filter.Matches(c));
            if (n > 0) yield return (e.P * n, e.T * n, card);
        }
        // Coat of Arms: "+1/+1 for each other creature on the battlefield that shares at least one creature type with it".
        foreach (var p in g.Players)
        foreach (var s in p.Battlefield)
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<SharedTypeBoostEffect>())
        {
            if (e.Attached && s.AttachedTo != card.CardId) continue;
            var n = g.Players.Where(q => IsWhose(e.Whose, q.Seat, p.Seat)).SelectMany(q => q.Battlefield)
                .Count(c => c != card && IsCreature(c) && SharesCreatureType(c, card));
            if (n > 0) yield return (e.P * n, e.T * n, s);
        }
        // Wild Nacatl: "+1/+1 as long as you control a Mountain".
        foreach (var e in Abilities(card).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<ControlBoostEffect>())
            if (controller.Battlefield.Any(e.Filter.Matches)) yield return (e.P, e.T, card);
        // "This creature gets +3/+3 as long as ...", "Enchanted creature gets +1/+1 for each card in your hand",
        // "Creatures you control get +1/+1 for each time you've cast your commander".
        foreach (var p in g.Players)
        foreach (var s in p.Battlefield)
        foreach (var e in Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<StatBoostEffect>())
        {
            var on = e.Who switch
            {
                "self" => s == card,
                "attached" => s.AttachedTo == card.CardId,
                _ => p == controller && (!e.Other || s != card) && e.Filter?.Matches(card) != false,
            };
            if (!on || e.Condition is { } cond && !Holds(g, p, cond, s)) continue;
            var times = e.Per is { } per ? Count(g, p, per, s) : 1;
            if (times > 0) yield return (e.P * times, e.T * times, s);
        }
        // Dark Matter Manipulator: "+2/+0 for every seven cards in your graveyard".
        foreach (var e in Abilities(card).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<GraveyardBoostEffect>())
            if (controller.Graveyard.Count / e.Per is var times and > 0) yield return (e.P * times, e.T * times, card);
    }

    private static readonly Regex CounterPt = new(@"^([+-]\d+)/([+-]\d+)$");

    /// <summary>Whether a static ability's condition holds for its controller <paramref name="p"/>.</summary>
    public static bool Holds(GameState g, GamePlayer p, StaticCondition c, GameCard? source = null) => (c.And == null || Holds(g, p, c.And, source)) && c.Kind switch
    {
        "graveyard" => p.Graveyard.Count >= c.N,
        "commander" => p.Battlefield.Any(x => x.IsCommander && x.Owner == p.Seat),
        "control" => c.Filter is { } f && ManaPayment.LandTypesFor(g, f) is var landTypes
            && p.Battlefield.Count(x => (!c.Other || x != source) && (f.Matches(x) || landTypes.Length > 0 && f.Matches(x, landTypes))) >= Math.Max(1, c.N),
        "blessing" => p.CityBlessing,
        "opponentPoison" => MostOpponentPoison(g, p.Seat) >= c.N,
        "selfCreature" => source != null && IsCreature(source),
        "selfNotCreature" => source != null && !IsCreature(source),
        _ => false,
    };

    /// <summary>What a static bonus is multiplied by, for its controller <paramref name="p"/>.</summary>
    public static int Count(GameState g, GamePlayer p, StaticCount c, GameCard? source = null) => c.Kind switch
    {
        "hand" => p.Hand.Count,
        "graveyard" => p.Graveyard.Count,
        "commanderCasts" => g.Commanders().Where(x => x.Owner == p.Seat).Sum(x => x.TimesCast),
        "control" => c.Filter is { } f ? p.Battlefield.Count(f.Matches) : 0,
        "x" => c.X is { } x ? CountX(g, p.Seat, x, source) : 0,
        _ => 0,
    };

    /// <summary>"This creature can't block / attack", "Enchanted creature can't attack or block, and its activated
    /// abilities can't be activated": the <see cref="CantEffect"/>s on <paramref name="c"/>.</summary>
    public static IEnumerable<CantEffect> Cants(GameState g, GameCard c) =>
        Abilities(c).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<CantEffect>().Where(e => !e.Attached)
            .Concat(g.Players.SelectMany(p => p.Battlefield).Where(a => a.AttachedTo == c.CardId)
                .SelectMany(a => Abilities(a).Where(x => x.Kind == AbilityKind.Static).SelectMany(x => x.Effects)).OfType<CantEffect>().Where(e => e.Attached));

    /// <summary>Fog Bank: no combat damage is dealt to it or by it.</summary>
    public static bool NoCombatDamage(GameCard c) =>
        Abilities(c).Any(a => a.Kind == AbilityKind.Static && a.Effects.OfType<PreventCombatDamageSelfEffect>().Any());

    /// <summary>The Vows: the players <paramref name="c"/> can't attack (an aura of theirs on it says "can't attack you").</summary>
    public static IEnumerable<int> CantAttackSeats(GameState g, GameCard c) =>
        g.Players.Where(p => p.Battlefield.Any(a => a.AttachedTo == c.CardId
            && Abilities(a).Any(x => x.Kind == AbilityKind.Static && x.Effects.OfType<CantAttackYouEffect>().Any()))
            // Chained Throatseeker: "can't attack unless defending player is poisoned".
            || p.Counters.GetValueOrDefault("poison") == 0 && Abilities(c).Any(x => x.Kind == AbilityKind.Static && x.Effects.OfType<AttackOnlyPoisonedEffect>().Any())).Select(p => p.Seat);

    /// <summary>The players who have goaded <paramref name="c"/>: by an effect, until their next turn, or by an aura
    /// of theirs on it ("Enchanted creature is goaded").</summary>
    public static HashSet<int> Goaders(GameState g, GameCard c)
    {
        var by = new HashSet<int>(c.GoadedBy);
        foreach (var p in g.Players)
        foreach (var a in p.Battlefield.Where(a => a.AttachedTo == c.CardId))
            if (Abilities(a).Any(x => x.Kind == AbilityKind.Static && x.Effects.OfType<GoadedAttachedEffect>().Any())) by.Add(p.Seat);
        return by;
    }

    /// <summary>A goaded creature attacking <paramref name="target"/> (null: not picked) when it could attack someone
    /// who didn't goad it: why that's not allowed, or null if it's fine.</summary>
    public static string? GoadedTargetProblem(GameState g, GameCard c, int controller, int? target)
    {
        var goaders = Goaders(g, c);
        if (goaders.Count == 0 || target is not { } t || !goaders.Contains(t)) return null;
        var others = g.Players.Where(p => !p.Lost && p.Seat != controller && !goaders.Contains(p.Seat)).ToList();
        return others.Count == 0 ? null
            : Strings.Get("log.rules.goadedTarget", new { card = c.Id.Name, player = g.Name(t), others = string.Join(Strings.Get("list.comma"), others.Select(p => p.Name)) });
    }

    /// <summary>The active player's goaded creatures that could attack and aren't (on the front line): they must.</summary>
    public static List<GameCard> GoadedIdle(GameState g)
    {
        var p = g.Player(g.ActiveSeat);
        return p.Battlefield.Where(c => IsCreature(c) && !c.Tapped && !c.InCombat && !c.Docked && c.AttachedTo == null
            && Goaders(g, c).Count > 0 && !Sick(g, p, c) && !Cants(g, c).Any(e => e.Attack)).ToList();
    }

    /// <summary>Current power; null when not a number (*).</summary>
    public static int? Power(GameState g, GamePlayer controller, GameCard c)
    {
        var printed = c.BasePt is { } set ? set.P.ToString() : c.Animated != null ? c.AnimatedP.ToString() : CardInfo.Face(c.Info.Power, c.Transformed && c.Id.IsDoubleFaced);
        if (!int.TryParse(printed, out var pw))
        {
            if (BaseStat(g, controller, c, true) is not { } bp) return null;
            pw = bp;
        }
        foreach (var (name, n) in c.Counters)
            if (CounterPt.Match(name) is { Success: true } m) pw += int.Parse(m.Groups[1].Value) * n;
        pw += c.Boosts.Sum(b => b.Power);
        pw += StaticBoosts(g, controller, c).Sum(b => b.P);
        return pw;
    }

    /// <summary>Power or toughness printed as *, from the card's own "power and toughness are each equal to ..."; null if it has none.</summary>
    private static int? BaseStat(GameState g, GamePlayer controller, GameCard c, bool power)
    {
        foreach (var e in Abilities(c).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<BaseStatEffect>())
            if (power ? e.Power : e.Toughness || e.PlusT > 0)
                return CountX(g, controller.Seat, e.Count, c) + (power ? 0 : e.PlusT);
        return null;
    }

    /// <summary>Current toughness, with or without damage; null when not a number (*).</summary>
    public static int? Toughness(GameState g, GamePlayer controller, GameCard c, bool withDamage)
    {
        var printed = c.BasePt is { } set ? set.T.ToString() : c.Animated != null ? c.AnimatedT.ToString() : CardInfo.Face(c.Info.Toughness, c.Transformed && c.Id.IsDoubleFaced);
        if (!int.TryParse(printed, out var t))
        {
            if (BaseStat(g, controller, c, false) is not { } bt) return null;
            t = bt;
        }
        foreach (var (name, n) in c.Counters)
            if (CounterPt.Match(name) is { Success: true } m) t += int.Parse(m.Groups[2].Value) * n;
        t += c.Boosts.Where(b => withDamage || !b.Damage).Sum(b => b.Toughness);
        t += StaticBoosts(g, controller, c).Sum(b => b.T);
        return t;
    }

    /// <summary>Creatures hurt by an effect die when out of toughness (indestructible ones only from −N/−N).</summary>
    public static void CheckDeaths(GameState g, IEnumerable<int> touched)
    {
        ProtectionFallOff(g);
        WalkersOutOfLoyalty(g);
        foreach (var id in touched.ToList())
        {
            if (g.TryFind(id) is not { Zone: Zone.Battlefield } f || !IsCreature(f.Card)) continue;
            var (controller, _, c) = f;
            var plain = Toughness(g, controller, c, false);
            var hurt = Toughness(g, controller, c, true);
            if (plain <= 0 || hurt <= 0 && !HasKeyword(g, c, "indestructible") && !UmbraArmor(g, c) && !Regenerated(g, c))
            {
                new MoveAction(c.CardId, Zone.Graveyard) { Seat = controller.Seat }.Apply(g);
                g.Notes.Add(Strings.Get("log.rules.died", new { card = c.Id.Name }));
            }
        }
    }

    /// <summary>A planeswalker with no loyalty counters left goes to its owner's graveyard (only ones that have had
    /// loyalty: a walker whose loyalty couldn't be read, "X", is left alone).</summary>
    public static void WalkersOutOfLoyalty(GameState g)
    {
        foreach (var (p, c) in g.Players.SelectMany(p => p.Battlefield.Select(c => (p, c))).ToList())
        {
            if (!IsPlaneswalker(c) || !c.Counters.TryGetValue("loyalty", out var l) || l > 0) continue;
            if (g.TryFind(c.CardId) is not { Zone: Zone.Battlefield }) continue;
            new MoveAction(c.CardId, Zone.Graveyard) { Seat = p.Seat }.Apply(g);
            g.Notes.Add(Strings.Get("log.rules.noLoyalty", new { card = c.Id.Name }));
        }
    }
}
