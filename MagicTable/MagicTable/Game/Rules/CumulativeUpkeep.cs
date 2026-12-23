using System.Text.RegularExpressions;
using MagicTable.API;

namespace MagicTable.Game;

/// <summary>Cumulative upkeep: "At the beginning of your upkeep, put an age counter on this permanent, then sacrifice it
/// unless you pay its upkeep cost for each age counter on it." Puts the counter on, then asks its controller to pay
/// (<see cref="CumulativePayEffect"/>) or let it go (<see cref="CumulativeDeclineEffect"/>).</summary>
/// <param name="Cost">The cost for one age counter, as printed ("{1}{U}", "Sacrifice a creature").</param>
/// <param name="Mana">Its mana part ("{G} or {W}" as "{G/W}": each age counter's is paid either way).</param>
/// <param name="Life">Its life part.</param>
/// <param name="Pay">What else paying it does, with <paramref name="Picks"/> as its choices.</param>
public record CumulativeUpkeepEffect(string Cost, string Mana = "", int Life = 0, Effect[]? Pay = null, ChoiceSpec[]? Picks = null) : Effect
{
    /// <summary>One choice of as many cards as there are age counters (all different: "Sacrifice a creature"); otherwise
    /// each age counter has choices of its own ("Put a +1/+1 counter on a creature an opponent controls").</summary>
    public bool Together { get; init; }

    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f) return;
        new CounterEffect(1, "age", new CardRef(Self: true)).Apply(x);
        var n = f.Card.Counters.GetValueOrDefault("age");
        if (n <= 0) return; // nothing to pay for

        var picks = Picks ?? [];
        // A lone opponent isn't asked for.
        int[]? only = picks is [{ Kind: ChoiceKind.Player } who] && Rules.Options(x.G, x.Seat, who, f.Card) is [var one] ? [one.Id] : null;
        var choices = only != null ? []
            : Together ? picks.Select(c => c with { Min = c.Min * n, Max = c.Max * n }).ToArray()
            : Enumerable.Repeat(picks, n).SelectMany(c => c).ToArray();
        var text = Strings.Get("rules.cumulativeUpkeep", new { cost = Total(n), card = f.Card.Id.Name, n });
        Rules.Custom(x.G, x.Seat, f.Card, new Ability(AbilityKind.Triggered, text, [new CumulativePayEffect(this, n) { Only = only }], true, choices, Optional: true)
            { OnSkip = [new CumulativeDeclineEffect()] });
    }

    /// <summary>The mana for <paramref name="n"/> age counters: "{1}{U}" three times is "{3}{U}{U}{U}".</summary>
    public string ManaFor(int n)
    {
        var symbols = Regex.Matches(Mana, @"\{[^}]+\}").Select(m => m.Value).ToList();
        var generic = symbols.Sum(s => int.TryParse(s.Trim('{', '}'), out var g) ? g : 0) * n;
        return (generic > 0 ? $"{{{generic}}}" : "")
            + string.Concat(symbols.Where(s => !int.TryParse(s.Trim('{', '}'), out _)).SelectMany(s => Enumerable.Repeat(s, n)));
    }

    /// <summary>The whole cost in words: "{3}", "3 life", "Sacrifice a creature ×3".</summary>
    private string Total(int n)
    {
        if (Pay != null) return n == 1 ? Cost : Strings.Get("rules.cumulativeTimes", new { cost = Cost, n });
        var parts = new List<string>();
        if (Mana != "") parts.Add(ManaFor(n));
        if (Life > 0) parts.Add(Strings.Get("rules.cumulativeLife", new { n = Life * n }));
        return string.Join(" + ", parts);
    }
}

/// <summary>Paying a cumulative upkeep for <see cref="N"/> age counters: all of it, or it isn't paid.</summary>
public record CumulativePayEffect(CumulativeUpkeepEffect Of, int N) : Effect
{
    /// <summary>The answer to its one choice when there was only one (a lone opponent).</summary>
    public int[]? Only { get; init; }

    public override void Apply(EffectContext x)
    {
        // Gone in the meantime: nothing left to keep.
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f) return;
        var picks = Of.Picks ?? [];
        if (Only == null)
        {
            for (var i = 0; i < picks.Length * (Of.Together ? 1 : N); i++)
            {
                var spec = picks[i % picks.Length];
                if (x.Slot(i).Length < spec.Min * (Of.Together ? N : 1))
                    throw new GameRuleException(Strings.Get("error.rules.nothingTo", new { what = spec.Prompt }));
            }
            // Jötun Grunt: the same card can't be put away twice.
            if (picks.Any(s => s.Zone == Zone.Graveyard) && x.Answers.SelectMany(a => a).GroupBy(id => id).Any(g => g.Count() > 1))
                throw new GameRuleException(Strings.Get("error.rules.differentCards"));
        }
        var life = Of.Life * N;
        if (life > 0 && x.Me.Life < life) throw new GameRuleException(Strings.Get("error.rules.life", new { life }));
        if ((Of.Pay ?? []).OfType<ExileTopEffect>().Sum(e => e.N) * N > x.Me.Library.Count)
            throw new GameRuleException(Strings.Get("error.rules.libraryShort", new { n = N }));

        if (Of.Mana != "")
        {
            var cost = Of.ManaFor(N);
            // Balduvian Fallen: the colors it counts are spent first.
            var wanted = Rules.SpentColors(f.Card);
            var sources = ManaPayment.Sources(x.G, x.Me).OrderBy(s => ManaPayment.MakesAny(s, wanted) ? 0 : 1).ToList();
            var pay = ManaPayment.Pay(Rules.AnyColor(x.G, x.Me, ManaPayment.Parse(cost)), sources, x.Me.Life - life)
                ?? throw new GameRuleException(Strings.Get("error.rules.mana", new { cost }));
            x.SpentOn = sources.Where(s => pay.Tapped.Contains(s.Card))
                .Sum(s => pay.Paid.TryGetValue(s.Card.CardId, out var made) ? made.Units.Count(u => u == "*" || u.Any(wanted.Contains))
                    : ManaPayment.MakesAny(s, wanted) ? ManaPayment.MadeBy(x.G, s.Card) : 0);
            x.SpentOn = Math.Min(x.SpentOn, ManaPayment.Parse(cost) is var c ? c.Generic + c.Pips.Length : 0);
            ManaPayment.TapFor(x.G, x.Seat, pay);
        }
        x.Me.Life -= life;
        // Each age counter's own choices; without any, or with all of them in one, it is done in one go.
        var each = Of.Pay ?? [];
        if (picks.Length == 0) foreach (var e in each) Times(e, N).Apply(x);
        else if (Of.Together) foreach (var e in each) e.Apply(x);
        else
            for (var i = 0; i < N; i++)
            {
                var y = new EffectContext { G = x.G, Seat = x.Seat, Source = x.Source, Seed = x.Seed + i, TriggerTurn = x.TriggerTurn,
                    Answers = Only != null ? [Only] : x.Answers.Skip(i * picks.Length).Take(picks.Length).ToArray() };
                foreach (var e in each) e.Apply(y);
                x.Touched.UnionWith(y.Touched);
            }
        Rules.UpkeepPaid(x.G, x.Seat, f.Card, x.SpentOn);
    }

    /// <summary>An effect without choices, <paramref name="n"/> times over.</summary>
    private static Effect Times(Effect e, int n) => e switch
    {
        DrawEffect d => d with { N = d.N * n },
        ExileTopEffect t => t with { N = t.N * n },
        CounterEffect c => c with { N = c.N * n },
        AddManaEffect m => m with { Units = string.Concat(Enumerable.Repeat(m.Units, n)) },
        FlipCoinEffect f => f with { N = f.N * n },
        _ => e, // said out loud ("Say "Toy Boat""): nothing for the game to do
    };
}

/// <summary>A cumulative upkeep that wasn't paid: the permanent is sacrificed (by who was asked, if it's still theirs).</summary>
public record CumulativeDeclineEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f) return;
        Rules.UpkeepUnpaid(x.G, x.Seat, f.Card);
        if (f.Player.Seat != x.Seat) return;
        x.G.Notes.Add(Strings.Get("log.rules.cumulativeUnpaid", new { card = f.Card.Id.Name }));
        Rules.Sacrifice(x.G, x.Seat, f.Card);
    }
}

/// <summary>"Flip a coin": heads wins it. Sets off "Whenever you win / lose a coin flip".</summary>
public record FlipCoinEffect(int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        var rng = new Random(x.Seed ^ 0xc014);
        var flips = Enumerable.Range(0, N).Select(_ => rng.Next(1, 3)).ToArray(); // 1: heads, as in RollAction
        if (flips.Length == 0) return;
        x.G.LastRoll = new DiceRoll(x.Seat, 2, flips, ++x.G.RollCount);
        x.G.Notes.Add(Strings.Get("log.rules.flipped", new { won = flips.Count(r => r == 1), lost = flips.Count(r => r == 2) }));
        foreach (var r in flips) Rules.Flipped(x.G, x.Seat, r == 1);
    }
}

public static partial class Parser
{
    /// <summary>"Cumulative upkeep {1}{U}", "Cumulative upkeep—Pay 1 life.": the triggered ability; left to do by hand
    /// when the cost isn't understood. Null if <paramref name="line"/> isn't one.</summary>
    private static Ability? CumulativeUpkeep(string line, string self)
    {
        var m = Regex.Match(line.Trim(), @"^Cumulative upkeep\s*(?:—\s*)?(?<cost>\S.*?)\.?$", I);
        if (!m.Success) return null;
        var trigger = new TriggerSpec(TriggerEvent.Upkeep, true, Whose: Whose.You);
        return UpkeepCost(m.Groups["cost"].Value, self) is { } e
            ? new Ability(AbilityKind.Triggered, line, [e], true, [], Trigger: trigger)
            : new Ability(AbilityKind.Triggered, line, [], false, [], Trigger: trigger);
    }

    /// <summary>"Green creatures have "Cumulative upkeep {1}."" (everyone's), "Enchanted creature has "Cumulative
    /// upkeep—Pay 1 life."": those cards have it themselves, so the counters go on them.</summary>
    private static Ability? CumulativeUpkeepGrant(string line)
    {
        var m = Regex.Match(line, @"^(?:Enchanted (?<att>creature|land|permanent|artifact|enchantment) has|(?:All )?(?<f>[\w -]+?) have) ""(?<inner>Cumulative upkeep[^""]+)""\.?$");
        if (!m.Success) return null;
        var attached = m.Groups["att"].Success;
        var filter = attached ? CardFilter.Any : CardFilter.Parse(m.Groups["f"].Value);
        return !filter.Loose && CumulativeUpkeep(m.Groups["inner"].Value, AnySelf) is { Supported: true } given
            ? new Ability(AbilityKind.Static, line, [new GrantAbilityEffect(filter, !attached, [given]) { Attached = attached }], true, [])
            : Reminder(AbilityKind.Static, line);
    }

    private static CumulativeUpkeepEffect? UpkeepCost(string cost, string self)
    {
        Match m;
        CumulativeUpkeepEffect Do(params Effect[] pay) => new(cost, Pay: pay);
        CumulativeUpkeepEffect Pick(ChoiceSpec pick, bool together, params Effect[] pay) => new(cost, Pay: pay, Picks: [pick]) { Together = together };
        ChoiceSpec Card(string prompt, CardFilter filter, Zone zone, Whose whose, int n = 1) => new(ChoiceKind.Card, prompt, filter, zone, whose, n, n);
        var opponent = new ChoiceSpec(ChoiceKind.Player, "an opponent", CardFilter.Any, Zone.Battlefield, Whose.Opponents, 1, 1);

        if (Regex.IsMatch(cost, @"^(?:\{[^}]+\})+$")) return new(cost, cost);
        // "{G} or {W}": either, for each age counter: the same as hybrid mana.
        if ((m = Regex.Match(cost, @"^\{(?<a>[WUBRG])\} or \{(?<b>[WUBRG])\}$")).Success) return new(cost, $"{{{m.Groups["a"].Value}/{m.Groups["b"].Value}}}");
        if ((m = Regex.Match(cost, @"^Pay (?:(?<mana>(?:\{[^}]+\})+) and )?(?<n>\d+) life$", I)).Success) return new(cost, m.Groups["mana"].Value, int.Parse(m.Groups["n"].Value));
        if ((m = Regex.Match(cost, @"^Add (?<m>(?:\{[WUBRGC]\})+)$", I)).Success)
            return Do(new AddManaEffect(string.Concat(Regex.Matches(m.Groups["m"].Value, "[WUBRGC]").Select(u => u.Value))));
        if ((m = Regex.Match(cost, $@"^Put an? (?<k>\S+) counter on {self}$", I)).Success) return Do(new CounterEffect(1, m.Groups["k"].Value, new CardRef(Self: true)));
        if (Regex.IsMatch(cost, @"^Draw a card$", I)) return Do(new DrawEffect(Who.You, 1));
        if (Regex.IsMatch(cost, @"^Exile the top card of your library$", I)) return Do(new ExileTopEffect(1));
        if (Regex.IsMatch(cost, @"^Flip a coin$", I)) return Do(new FlipCoinEffect(1));
        if (Regex.IsMatch(cost, @"^Say "".+"" quickly$", I)) return Do(new NoteEffect(cost)); // Toy Boat: the player's word for it
        if (Regex.IsMatch(cost, @"^Discard a card$", I)) return Pick(Card("a card to discard", CardFilter.Any, Zone.Hand, Whose.You), true, new DiscardChosenEffect(0));
        if ((m = Regex.Match(cost, @"^Sacrifice an? (?<f>[\w ]+)$", I)).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } sf)
            return Pick(Card($"{m.Groups["f"].Value} to sacrifice", sf, Zone.Battlefield, Whose.You), true, new SacrificeEffect(new CardRef(0)));
        if ((m = Regex.Match(cost, @"^Gain control of an? (?<f>[\w ]+?) you don't control$", I)).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } cf)
            return Pick(Card($"{m.Groups["f"].Value} you don't control", cf, Zone.Battlefield, Whose.Opponents), true, new GainControlEffect(0, false) { Forever = true });
        if ((m = Regex.Match(cost, @"^Put an? (?<k>\S+) counter on an? (?<f>[\w ]+?) an opponent controls$", I)).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } of)
            return Pick(Card($"{m.Groups["f"].Value} an opponent controls", of, Zone.Battlefield, Whose.Opponents), false, new CounterEffect(1, m.Groups["k"].Value, new CardRef(0)));
        if ((m = Regex.Match(cost, @"^Put (?<n>\w+) cards from a single graveyard on the bottom of their owner's library$", I)).Success && Number(m.Groups["n"].Value) is { } gn and > 0)
            return Pick(Card($"{m.Groups["n"].Value} cards from a single graveyard", CardFilter.Any, Zone.Graveyard, Whose.Any, gn) with { OneGraveyard = true }, false,
                new MoveEffect(new CardRef(0), Zone.Library) { Bottom = true });
        if ((m = Regex.Match(cost, @"^An opponent gains (?<n>\d+) life$", I)).Success) return Pick(opponent, false, new LifeEffect(Who.Target, int.Parse(m.Groups["n"].Value), 0));
        if ((m = Regex.Match(cost, @"^Have an opponent create an? (?<t>.+?) token$", I)).Success && Token(m.Groups["t"].Value) is { } label)
            return Pick(opponent, false, new TokenEffect(1, label, false, 0));
        return null;
    }
}
