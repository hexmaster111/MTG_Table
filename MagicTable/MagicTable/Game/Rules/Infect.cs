using System.Text.RegularExpressions;

namespace MagicTable.Game;

// Infect: "This creature deals damage to creatures in the form of -1/-1 counters and to players in the form of poison
// counters." The one place damage from an ability or spell is dealt (Rules.HurtPlayer, Rules.HurtCard); combat damage is
// worked out first (Combat.Plan) and uses the same checks. It is still damage: lifelink, deathtouch and "whenever ...
// deals damage" work as usual, and a planeswalker loses loyalty. Players with ten poison counters are shown as dead by
// the pages (game.js looksDead), like players with no life.

public static partial class Rules
{
    /// <summary>Whether damage <paramref name="source"/> deals to <paramref name="p"/> gives poison counters: it has infect,
    /// or Phyrexian Unlife says so ("As long as you have 0 or less life").</summary>
    /// <param name="life">Their life as the damage is dealt.</param>
    public static bool PoisonsPlayer(GameState g, GameCard source, GamePlayer p, int life) =>
        HasKeyword(g, source, "infect") || life <= 0 && StaticsOf<DamagePoisonsAtZeroEffect>(p).Any();

    /// <summary>Damage dealt to a player: life lost, or poison counters. True if it was life.</summary>
    public static bool HurtPlayer(GameState g, GameCard source, GamePlayer p, int n)
    {
        if (n <= 0) return false;
        if (!PoisonsPlayer(g, source, p, p.Life))
        {
            p.Life -= n;
            return true;
        }
        if (AddPlayerCounters(g, p, "poison", n)) g.Notes.Add(Strings.Get("log.rules.poisonous", new { card = Shown(source), player = p.Name, n }));
        return false;
    }

    /// <summary>Damage dealt to a permanent (not prevented): loyalty off a planeswalker, -1/-1 counters on a creature if
    /// <paramref name="source"/> has infect, else damage marked until end of turn.</summary>
    public static void HurtCard(GameState g, GameCard source, GameCard c, int n)
    {
        if (n <= 0) return;
        if (c.Type.Contains("Planeswalker")) LoseLoyalty(c, n);
        else if (HasKeyword(g, source, "infect")) PutMinusCounters(g, c, n, g.TryFind(source.CardId)?.Player.Seat);
        else c.Boosts.Add(new Boost(0, -n, null, Damage: true));
    }

    /// <summary>Counters a player gets. False if they can't have them (Melira: "You can't get poison counters").</summary>
    public static bool AddPlayerCounters(GameState g, GamePlayer p, string kind, int n)
    {
        if (n <= 0 || kind == "poison" && StaticsOf<CantGetPoisonEffect>(p).Any()) return false;
        p.Counters[kind] = p.Counters.GetValueOrDefault(kind) + n;
        return true;
    }

    /// <summary>Melira: "Creatures you control can't have -1/-1 counters put on them."</summary>
    public static bool CantHaveMinusCounters(GameState g, GameCard c) =>
        IsCreature(c) && g.TryFind(c.CardId) is { Zone: Zone.Battlefield } f && StaticsOf<CantHaveMinusCountersEffect>(f.Player).Any();

    /// <summary>How many -1/-1 counters <paramref name="c"/> gets when <paramref name="n"/> would be put on it.</summary>
    public static int MinusCountersMade(GameState g, GameCard c, int n, int? actor) =>
        n <= 0 || g.TryFind(c.CardId) is not { Zone: Zone.Battlefield } f || CantHaveMinusCounters(g, c) ? 0 : CountersMade(g, f.Player, n, "-1/-1", actor);

    public static void PutMinusCounters(GameState g, GameCard c, int n, int? actor)
    {
        var made = MinusCountersMade(g, c, n, actor);
        if (made > 0) new CounterAction(c.CardId, "-1/-1", made) { Seat = actor ?? c.Owner }.Apply(g);
    }

    /// <summary>"Creatures your opponents control lose infect": whether something takes <paramref name="keyword"/> away.</summary>
    public static bool LostKeyword(GameState g, GameCard c, string keyword)
    {
        GamePlayer? controller = null;
        foreach (var p in g.Players)
        foreach (var e in StaticsOf<LoseKeywordEffect>(p))
        {
            if (!e.Keywords.Contains(keyword.Split(' ')[0])) continue;
            controller ??= g.TryFind(c.CardId) is { Zone: Zone.Battlefield } f ? f.Player : null;
            if (controller != null && IsWhose(e.Whose, controller.Seat, p.Seat) && e.Filter.Matches(c)) return true;
        }
        return false;
    }

    /// <summary><see cref="Matches"/>, where "creatures with infect" also sees keywords other cards give or take away
    /// (<see cref="CardFilter"/> alone knows only the card's own). Not for what decides keywords itself: that would go round in circles.</summary>
    public static bool MatchesNow(GameState g, CardFilter f, GameCard c) =>
        f.CreatureKeyword is { } k && IsCreature(c) && g.TryFind(c.CardId) is { Zone: Zone.Battlefield }
            ? Matches(g, f with { CreatureKeyword = null }, c) && KeywordsOf(g, c).Any(w => w == k || w.StartsWith(k + " "))
            : Matches(g, f, c);

    /// <summary>The most poison counters an opponent of <paramref name="seat"/> has.</summary>
    public static int MostOpponentPoison(GameState g, int seat) =>
        g.Players.Where(p => p.Seat != seat && !p.Lost).Select(p => p.Counters.GetValueOrDefault("poison")).DefaultIfEmpty(0).Max();
}

/// <summary>Static, Phyrexian Unlife: "As long as you have 0 or less life, all damage is dealt to you as though its source had infect."</summary>
public record DamagePoisonsAtZeroEffect : Effect;

/// <summary>Static, Phyrexian Unlife: "You don't lose the game for having 0 or less life" (the pages don't call the player dead for it).</summary>
public record NoLossAtZeroLifeEffect : Effect;

/// <summary>Static, Melira: "You can't get poison counters."</summary>
public record CantGetPoisonEffect : Effect;

/// <summary>Static, Melira: "Creatures you control can't have -1/-1 counters put on them."</summary>
public record CantHaveMinusCountersEffect : Effect;

/// <summary>Static, Chained Throatseeker: "This creature can't attack unless defending player is poisoned."</summary>
public record AttackOnlyPoisonedEffect : Effect;

/// <summary>Static: "Creatures your opponents control lose infect."</summary>
public record LoseKeywordEffect(CardFilter Filter, Whose Whose, string[] Keywords) : Effect;

/// <summary>Burn the Impure: "If that creature has infect, ...".</summary>
public record IfKeywordEffect(CardRef Who, string Keyword, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (!x.Cards(Who).Any(c => Rules.HasKeyword(x.G, c, Keyword))) return;
        foreach (var e in Then)
        {
            e.Apply(x);
            if (x.Stopped) return;
        }
    }
}

public static partial class Parser
{
    /// <summary>"an opponent is poisoned", "an opponent has three or more poison counters".</summary>
    private const string OpponentPoisoned = @"^an opponent (?:is poisoned|has (?<n>\w+) or more poison counters)$";

    private static Ability? InfectStatic(string line, string s, string self)
    {
        Ability S(params Effect[] e) => new(AbilityKind.Static, line, e, true, []);
        Match m;
        if (s == "You can't get poison counters") return S(new CantGetPoisonEffect());
        if (s == "Creatures you control can't have -1/-1 counters put on them") return S(new CantHaveMinusCountersEffect());
        if (s == "You don't lose the game for having 0 or less life") return S(new NoLossAtZeroLifeEffect());
        if (s == "As long as you have 0 or less life, all damage is dealt to you as though its source had infect") return S(new DamagePoisonsAtZeroEffect());
        if (Regex.IsMatch(s, $"^{self} can't attack unless defending player is poisoned$")) return S(new AttackOnlyPoisonedEffect());
        // Phyrexian Hydra: Unbreathing Horde's, with counters put on instead of taken off.
        if (Regex.IsMatch(s, $@"^If damage would be dealt to {self}, prevent that damage\. Put a -1/-1 counter on {self} for each 1 damage prevented this way$"))
            return S(new PreventDamageEffect { MinusCounters = true });
        // Spinebiter, Rhox: Ruxa's, for the card itself.
        if (Regex.IsMatch(s, $@"^You may have {self} assign its combat damage as though it weren't blocked$"))
            return S(new UnblockedDamageEffect(CardFilter.Any) { Self = true });
        // Melira: "Creatures your opponents control lose infect".
        if ((m = Regex.Match(s, @"^(?<f>[\w ]+?) (?<ctl>your opponents control|you control) lose (?<kws>[\w ,]+)$")).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } lf && KeywordList(m.Groups["kws"].Value) is { } lost)
            return S(new LoseKeywordEffect(lf, m.Groups["ctl"].Value == "you control" ? Whose.You : Whose.Opponents, lost));
        // Old Way Phyrexian: "Creatures you control with toxic lose toxic and gain infect".
        if ((m = Regex.Match(s, @"^Creatures you control with (?<from>\w+) lose \k<from> and gain (?<to>\w+)$")).Success
            && CardFilter.Parse("creatures with " + m.Groups["from"].Value) is { Loose: false } sf && KeywordList(m.Groups["to"].Value) is { } gained)
            return S(new GrantKeywordEffect(sf, false, false, gained), new LoseKeywordEffect(sf, Whose.You, [m.Groups["from"].Value]));
        // Hand of the Praetors: "Other creatures you control with infect get +1/+1".
        if ((m = Regex.Match(s, @"^(?<other>Other )?[Cc]reatures you control with (?<kw>\w+(?: strike)?) get (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: and have (?<kws>[^""]+))?$")).Success
            && CardFilter.Parse("creatures with " + m.Groups["kw"].Value) is { Loose: false } hf)
        {
            var lord = new LordEffect(m.Groups["other"].Success, hf, int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value));
            if (!m.Groups["kws"].Success) return S(lord);
            return KeywordList(m.Groups["kws"].Value) is { } also ? S(lord, new GrantKeywordEffect(hf, lord.Other, false, also)) : null;
        }
        return null;
    }

    private static TriggerSpec? InfectTrigger(string when, string self)
    {
        // Hand of the Praetors: "Whenever you cast a creature spell with infect".
        if (Regex.Match(when, @"^Whenever (?<who>you|an opponent|a player) casts? an? creature spell with (?<kw>\w+)$") is { Success: true } m)
            return CardFilter.Parse("creature with " + m.Groups["kw"].Value) is { Loose: false, CreatureKeyword: not null } f
                ? new(TriggerEvent.Cast, false, true, f, m.Groups["who"].Value switch { "you" => Whose.You, "a player" => Whose.Any, _ => Whose.Opponents }) : null;
        // Reaper of Sheoldred: "that source's controller" is the player the trigger is about.
        if (Regex.IsMatch(when, $"^Whenever a source deals damage to {self}$")) return new(TriggerEvent.IsDealtDamage, true);
        return null;
    }

    /// <summary>"Each opponent gets a poison counter", "that player discards a card for each poison counter they have".</summary>
    private static Effect? InfectClause(string s, State st)
    {
        if (Regex.Match(s, @"^(?<who>.+?) gets? (?<n>an?|\w+) (?<k>poison|energy|experience|rad) counters?$", I) is { Success: true } m
            && Number(m.Groups["n"].Value) is { } n)
            return PlayersNamed(m.Groups["who"].Value) is { } w ? new PlayerCounterEffect(m.Groups["k"].Value.ToLowerInvariant(), n) { Who = w.Who, Slot = w.Slot } : null;
        if (Regex.Match(s, @"^(?<who>that player|target player|target opponent|each opponent|each player) discards a card for each poison counter they have$", I) is { Success: true } d
            && PlayersNamed(d.Groups["who"].Value) is { } dw)
            return new DiscardEffect(dw.Who, dw.Slot, 0, false) { PerPoison = true };
        return null;

        (Who Who, int Slot)? PlayersNamed(string who) => who.ToLowerInvariant() switch
        {
            "defending player" => (Who.Defending, -1),
            "that source's controller" => (Who.EventPlayer, -1),
            _ => WhoOf(who, st),
        };
    }
}
