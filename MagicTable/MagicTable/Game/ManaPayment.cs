using System.Text.RegularExpressions;

namespace MagicTable.Game;

/// <summary>
/// Paying a mana cost from the player's untapped mana sources (cards with <see cref="CardInfo.Produces"/>). Each source
/// is counted as one mana of one of the colors it makes. Mana abilities that cost mana (Golgari Signet) are paid for from the
/// other sources when those can't pay on their own (PaidMana.cs). Picks lands before other permanents and creatures last, and
/// keeps the sources that can make many colors for later.
/// </summary>
public static partial class ManaPayment
{
    /// <summary>One colored symbol of a cost. <paramref name="Colors"/>: any one of these letters (hybrid has two).
    /// <paramref name="OrGeneric"/>: can be paid with this much generic mana instead ({2/W}).
    /// <paramref name="OrLife"/>: Phyrexian, can be paid with 2 life instead.</summary>
    public sealed record Pip(string Colors, int OrGeneric = 0, bool OrLife = false);

    /// <summary>A parsed mana cost: generic amount, colored symbols, and how many {X} it has.</summary>
    public sealed record Cost(int Generic, Pip[] Pips, int XCount)
    {
        public static readonly Cost Free = new(0, [], 0);
        public bool IsFree => Generic == 0 && Pips.Length == 0;
        public Cost Plus(int generic) => this with { Generic = Generic + generic };
    }

    /// <param name="Tapped">Sources to tap.</param>
    /// <param name="Life">Life paid for Phyrexian symbols.</param>
    public sealed record Payment(GameCard[] Tapped, int Life)
    {
        /// <summary>The tapped cards (by id) whose mana was paid for, and the ability used (Golgari Signet).</summary>
        public IReadOnlyDictionary<int, PaidOption> Paid { get; init; } = new Dictionary<int, PaidOption>();
        /// <summary>Tapped too, as the cost of those abilities, not for mana ("Tap an untapped creature you control").</summary>
        public GameCard[] Helpers { get; init; } = [];
        /// <summary>The tapped cards whose mana that only some spells may be paid with went to this one (<see cref="Source.ForSpell"/>):
        /// not a {C} of theirs, nor what an aura on them added.</summary>
        public GameCard[] ForSpell { get; init; } = [];
    }

    [GeneratedRegex(@"\{([^}]+)\}")]
    private static partial Regex SymbolRegex();

    /// <summary>"{2}{G}{G/U}{X}" -> Cost; null/"" is free. {S}: one mana from a snow source.</summary>
    public static Cost Parse(string? manaCost, int x = 0)
    {
        if (string.IsNullOrEmpty(manaCost)) return Cost.Free;
        int generic = 0, xCount = 0;
        var pips = new List<Pip>();
        foreach (Match m in SymbolRegex().Matches(manaCost))
        {
            var s = m.Groups[1].Value.ToUpperInvariant();
            if (int.TryParse(s, out var n)) generic += n;
            else if (s == "X") xCount++;
            else if (s is "Y" or "Z") { } // only on a handful of Un-cards
            else if (s == "S") pips.Add(new Pip("S"));
            else if (s.Length == 1 && "WUBRGC".Contains(s[0])) pips.Add(new Pip(s));
            else if (s.Split('/') is [var a, var b])
            {
                var life = b == "P";
                var orGeneric = int.TryParse(a, out var g) ? g : 0;
                var colors = string.Concat(new[] { a, b }.Where(p => p.Length == 1 && "WUBRGC".Contains(p[0])));
                if (colors.Length > 0) pips.Add(new Pip(colors, orGeneric, life));
            }
        }
        return new Cost(generic + xCount * Math.Max(0, x), pips.ToArray(), xCount);
    }

    /// <summary>The cost with colored mana taken off, as many symbols as possible: a hybrid or Phyrexian symbol can be
    /// either of its colors. Plain symbols go first, which leaves the ones that can be paid in more ways.</summary>
    /// <param name="coloredOnly">Colors ("BR") that come off colored symbols only.</param>
    /// <param name="orGeneric">Colors that take off a generic mana each when there is no symbol left for them.</param>
    public static Cost LessColored(Cost cost, string coloredOnly, string orGeneric)
    {
        var less = coloredOnly + orGeneric;
        if (less == "") return cost;
        var takes = Enumerable.Repeat(-1, less.Length).ToArray(); // the symbol each color of `less` comes off
        // Give the symbol a color, moving another symbol to a different one if it has to (bipartite matching).
        bool Take(int pip, bool[] tried)
        {
            for (var i = 0; i < less.Length; i++)
            {
                if (tried[i] || !cost.Pips[pip].Colors.Contains(less[i])) continue;
                tried[i] = true;
                if (takes[i] >= 0 && !Take(takes[i], tried)) continue;
                takes[i] = pip;
                return true;
            }
            return false;
        }
        foreach (var pip in Enumerable.Range(0, cost.Pips.Length)
                     .OrderBy(i => cost.Pips[i] is { OrLife: false, OrGeneric: 0 } p ? p.Colors.Length : 3))
            Take(pip, new bool[less.Length]);
        var unused = takes.Skip(coloredOnly.Length).Count(t => t < 0);
        return cost with { Generic = Math.Max(0, cost.Generic - unused), Pips = cost.Pips.Where((_, i) => !takes.Contains(i)).ToArray() };
    }

    /// <summary>Extra mana units by card id: the land an aura enchants (Wild Growth), whoever controls the aura; and
    /// every land of a player with Mirari's Wake ("Whenever you tap a land for mana, add one mana of any type that land
    /// produced"): one more of its color ("*" for a land of several colors, any of them).</summary>
    public static Dictionary<int, string> Extras(GameState g)
    {
        var auras = g.Players.SelectMany(q => q.Battlefield)
            .Where(a => a.AttachedTo != null && !a.FaceDown)
            .SelectMany(a => a.Info.Abilities.Where(x => x.Kind == AbilityKind.Static).SelectMany(x => x.Effects)
                .OfType<ExtraManaEffect>().Select(e => (On: a.AttachedTo!.Value, e.Units)));
        var landTypes = AllLandTypes(g);
        var doubled = g.Players.SelectMany(p =>
        {
            var n = Rules.StaticsOf<LandManaDoubleEffect>(p).Count();
            if (n == 0) return [];
            return p.Battlefield.Where(c => !c.FaceDown && (c.IsLand || c.Docked)).Select(c => (c, Makes: Produces(c, landTypes)))
                .Where(x => x.Makes != "")
                .Select(x => (On: x.c.CardId, Units: new string(x.Makes.Length == 1 ? x.Makes[0] : '*', n)));
        });
        // Nissa: "Whenever you tap a Forest for mana, add an additional {G}" (Vernal Bloom: anyone's Forests).
        var byType = g.Players.SelectMany(p => Rules.StaticsOf<TypeManaExtraEffect>(p).SelectMany(e =>
            g.Players.Where(q => e.AllPlayers || q == p).SelectMany(q => q.Battlefield)
                .Where(c => !c.FaceDown && e.Filter.Matches(c, landTypes) && Produces(c, landTypes) != "")
                .Select(c => (On: c.CardId, e.Units))));
        // High Tide, Bubbling Muck: this turn, anyone's Islands / Swamps.
        var thisTurn = g.TurnManaExtras.Where(e => e.Turn == g.Turn).SelectMany(e => g.Players.SelectMany(q => q.Battlefield)
            .Where(c => !c.FaceDown && e.Filter.Matches(c, landTypes) && Produces(c, landTypes) != "").Select(c => (On: c.CardId, e.Units)));
        // Caged Sun: "Whenever a land's ability causes you to add one or more mana of the chosen color, add an additional
        // one mana of that color": each of your lands that can make that color.
        var chosen = g.Players.SelectMany(p => p.Battlefield
            .Where(s => !s.FaceDown && s.ChosenColor is { Length: 1 } && Rules.Abilities(s).Any(a => a.Kind == AbilityKind.Static && a.Effects.Any(e => e is ChosenColorLandExtraEffect)))
            .SelectMany(s => p.Battlefield.Where(c => !c.FaceDown && (c.IsLand || c.Docked) && Produces(c, landTypes).Contains(s.ChosenColor![0]))
                .Select(c => (On: c.CardId, Units: s.ChosenColor!))));
        return auras.Concat(doubled).Concat(byType).Concat(thisTurn).Concat(chosen).GroupBy(e => e.On).ToDictionary(e => e.Key, e => string.Concat(e.Select(x => x.Units)));
    }

    private static readonly Dictionary<string, char> BasicColor = new()
        { ["Plains"] = 'W', ["Island"] = 'U', ["Swamp"] = 'B', ["Mountain"] = 'R', ["Forest"] = 'G' };

    /// <summary>Basic land types every land has from cards like Urborg, Tomb of Yawgmoth ("Swamp"), on any battlefield.</summary>
    public static string[] AllLandTypes(GameState g) => g.Players.SelectMany(q => q.Battlefield).Where(c => !c.FaceDown)
        .SelectMany(c => c.Info.Abilities.Where(x => x.Kind == AbilityKind.Static).SelectMany(x => x.Effects))
        .OfType<LandTypeEffect>().Select(e => e.Type).Distinct().ToArray();

    /// <summary><see cref="AllLandTypes"/> when <paramref name="f"/> asks for a basic land type ("a Swamp"); else none.</summary>
    public static string[] LandTypesFor(GameState g, CardFilter f) => f.Tapped == null && f.Types.Any(BasicColor.ContainsKey) ? AllLandTypes(g) : [];

    /// <summary>What <paramref name="c"/> taps for now: its own mana, plus the color of each basic land type every land
    /// has (Urborg: any land can tap for {B}). <paramref name="landTypes"/>: from <see cref="AllLandTypes"/>.
    /// <paramref name="free"/>: only what tapping it is enough for, not mana that costs mana (<see cref="CardInfo.FreeMana"/>).</summary>
    public static string Produces(GameCard c, string[] landTypes, GameCard? spell = null, bool foretelling = false, bool free = false)
    {
        var own = free ? c.Info.FreeMana ?? c.Info.Produces : c.Info.Produces;
        if (own == "?") own = c.ChosenColor ?? ""; // Heraldic Banner: none until a color is chosen
        // Sliver Hive / Cavern of Souls: their colored mana only for the spells it may be spent on.
        if (c.Info.SpendOnlyMana != "" && (foretelling ? c.Info.SpendOnlyForetell : spell != null && SpendsOn(c, spell)))
            own = own.Contains('C') && c.Info.SpendOnlyMana == "*" ? "WUBRGC" : Merge(own, c.Info.SpendOnlyMana); // {C} stays a choice
        // Gemhide Sliver: "All Slivers have "{T}: Add one mana of any color."".
        if (c.GrantedMana != "") own = Merge(own, c.GrantedMana);
        // Exotic Orchard. With {C} of its own (Gond Gate), that stays a choice.
        // Tainted Field, while you control a Swamp: the same.
        if (c.LandMana + c.IfMana != "") own = Letters(own + c.LandMana + c.IfMana) is var made && made == "WUBRG" ? "*" : made;
        if (landTypes.Length == 0 || !c.Type.Contains("Land") || own == "*" || c.Info.ManaUnits != "") return own;
        var colors = own + string.Concat(landTypes.Select(t => BasicColor[t]));
        return string.Concat("WUBRGC".Where(colors.Contains));
    }

    private static string Merge(string a, string b) =>
        a == "*" || b == "*" ? "*" : string.Concat("WUBRGC".Where((a + b).Contains));

    /// <summary>"*" as its colors, each letter once, in order.</summary>
    private static string Letters(string mana) => string.Concat("WUBRGC".Where(mana.Replace("*", "WUBRG").Contains));

    /// <summary>What a land could produce, whether or not it's tapped or its costs can be paid; also mana that may be
    /// spent only on some things (Cavern of Souls).</summary>
    private static string CouldProduce(GameCard land, string[] landTypes) =>
        (FixedUnits(land) == "" ? "" : Letters(Produces(land, landTypes) + land.Info.SpendOnlyMana
            // Tainted Field's {W} and {B}, whether or not there is a Swamp.
            + string.Concat(land.Info.ManaIf.Select(i => i.Mana))
            // Phyrexian Tower's {B}, whether or not there is a creature to sacrifice.
            + string.Concat(Rules.Abilities(land).Where(a => a is { Kind: AbilityKind.Activated, Supported: true, Cost.Sacrifice: not null })
                .SelectMany(a => a.Effects).OfType<AddManaEffect>().Select(e => e.Colors))))
        + string.Concat(landTypes.Select(t => BasicColor[t]));

    /// <summary>Work out <see cref="GameCard.LandMana"/> (all "" before). These lands may look at each other (Exotic
    /// Orchard at an opponent's Reflecting Pool), so again until nothing is added; two that see only each other make nothing.</summary>
    public static void RefreshLandMana(GameState g)
    {
        var sources = g.Players.SelectMany(p => p.Battlefield.Where(c => !c.FaceDown && c.Info.ManaFromLands != null)
            .Select(c => (Player: p, Card: c, From: c.Info.ManaFromLands!))).ToList();
        if (sources.Count == 0) return;
        var landTypes = AllLandTypes(g);
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var (p, card, from) in sources)
            {
                var lands = g.Players.Where(q => from.Opponents ? q != p && !q.Lost : q == p).SelectMany(q => q.Battlefield)
                    .Where(c => !c.FaceDown && c.Type.Contains("Land") && from.Lands.Matches(c, landTypes));
                var mana = Letters(string.Concat(lands.Select(c => CouldProduce(c, landTypes))));
                if (!from.AnyType) mana = mana.Replace("C", "");
                if (mana == card.LandMana) continue;
                card.LandMana = mana;
                changed = true;
            }
        }
    }

    /// <summary>Colors that cost 1 life from <paramref name="c"/> (Hashep Oasis's {G}; all of Horizon of Progress's).</summary>
    public static string LifeColors(GameCard c) => c.Info.LifeColors + (c.Info.ManaFromLands is { Life: true } ? c.LandMana : "");

    /// <summary>Whether <paramref name="source"/>'s restricted mana may pay for <paramref name="spell"/> ("Spend this
    /// mana only to cast a Sliver spell", "a creature spell of the chosen type").</summary>
    public static bool SpendsOn(GameCard source, GameCard spell) =>
        source.Info.SpendOnly is { } f && f.Matches(spell)
        && (!source.Info.SpendOnlyChosenType || source.ChosenMode is { } t && Rules.HasSubtype(spell, t));

    /// <summary>A card to tap for mana, what it makes (<see cref="Produces"/>), and what auras on it add (Wild Growth "G").</summary>
    public sealed record Source(GameCard Card, string Extra = "", string? Makes = null)
    {
        /// <summary>What it makes to pay for a mana ability with, when that isn't <see cref="Makes"/>: not the mana that is
        /// only for the spell being cast (Sliver Hive), nor a convoking creature's.</summary>
        public string? Open { get; init; }
        /// <summary>Its mana abilities that cost mana.</summary>
        public PaidOption[] Paid { get; init; } = [];
        /// <summary>Its restricted mana may be spent on the spell being cast (<see cref="SpendsOn"/>).</summary>
        public bool ForSpell { get; init; }
    }

    /// <summary>Untapped cards that can be tapped for mana, best to tap first.</summary>
    /// <param name="spell">The spell being cast, if it is one (Sliver Hive's mana is only for Sliver spells).</param>
    /// <param name="foretelling">The mana is to foretell a card, not to cast one (Karfell Harbinger).</param>
    public static List<Source> Sources(GameState g, GamePlayer p, GameCard? except = null, GameCard? spell = null, bool foretelling = false)
    {
        Rules.RefreshGrants(g);
        var extra = Extras(g);
        var landTypes = AllLandTypes(g);
        // Mana in the pool (Black Market, Rose): spent first, one pretend card per mana.
        var pool = p.Pool.Select((u, i) => new Source(new GameCard
        {
            CardId = PoolId - i, Owner = p.Seat, Id = new MtgCardId(Strings.Get("mana.pool"), "", "", null),
            Info = new CardInfo("", Produces: u.ToString()) { ManaUnits = u.ToString() },
        }, "", u.ToString()));
        return pool.Concat(p.Battlefield
            .Where(c => c != except && !c.Tapped && !c.FaceDown && (c.Info.ManaWithoutTap || !Rules.Sick(g, p, c)))
            .Select(c => new Source(c, extra.GetValueOrDefault(c.CardId, ""), Produces(c, landTypes, spell, foretelling, free: true))
                { Open = Produces(c, landTypes, free: true), Paid = UsableOptions(g, p, c, except),
                    ForSpell = c.Info.SpendOnlyMana != "" && !foretelling && spell != null && SpendsOn(c, spell) })
            .Where(s => s.Makes != "" && FixedUnits(s.Card) != "" || s.Paid.Length > 0)
            .OrderBy(s => Tier(s.Card))
            .ThenByDescending(s => s.Extra.Length) // Wild Growth land: most mana per tap
            .ThenBy(s => s.Makes == "*" ? 6 : s.Makes!.Length) // keep flexible sources for later
            .ThenBy(s => s.Card.CardId))
            .ToList();
    }

    /// <summary>Only the sources the player picked (by card id); all of them when <paramref name="only"/> is null.</summary>
    public static List<Source> Only(List<Source> sources, int[]? only) =>
        only == null ? sources : sources.Where(s => only.Contains(s.Card.CardId)).ToList();

    /// <summary>Card ids at or below this are mana in the pool (<see cref="Sources"/>).</summary>
    public const int PoolId = -1000;

    /// <summary>Convoke: untapped creatures can pay too, each for {1} or one mana of its color. After the other sources.
    /// One that makes mana only by an ability with a cost (Jaspera Sentinel) can convoke instead.</summary>
    public static List<Source> WithConvoke(GameState g, GamePlayer p, List<Source> sources) =>
        sources.Where(s => !OnlyPaid(s)).Concat(p.Battlefield.Where(c => Rules.IsCreature(c) && !c.Tapped && !c.FaceDown && sources.All(s => s.Card != c || OnlyPaid(s)))
            .Select(c => (sources.FirstOrDefault(s => s.Card == c) ?? new Source(c)) with { Makes = c.Colors is { Length: > 0 } col ? col : "C", Open = "", ForSpell = false })).ToList();

    private static bool OnlyPaid(Source s) => s.Makes == "" && s.Paid.Length > 0 && Rules.IsCreature(s.Card);

    // Lands first; then artifacts and other permanents; creatures, then things sacrificed for mana (Treasure) last.
    // Lands that do something else too (Rogue's Passage, Field of Ruin) after the plain ones.
    private static double Tier(GameCard c) =>
        c.Info.SacrificeForMana ? 3 : c.Docked || c.IsLand ? (c.Info.Abilities.Any(a => a.Kind == AbilityKind.Activated && a.Supported) ? 1.5 : 0)
        : c.Type.Contains("Creature") ? 2 : 1;

    /// <summary>Exact mana one tap makes, when that's fixed: "CC" Sol Ring; Everflowing Chalice a {C} per charge
    /// counter ("" with none); "GG" Leafkin Druid with four creatures. Null: one mana of its colors.</summary>
    public static string? FixedUnits(GameCard c) =>
        c.Info.ManaPerCounter is { } kind ? new string(c.Info.Produces is [var m, ..] && m != '*' ? m : 'C', Math.Max(0, c.Counters.GetValueOrDefault(kind)))
        : c.InsteadUnits != "" ? c.InsteadUnits : c.Info.ManaUnits != "" ? c.Info.ManaUnits : null;

    /// <summary>How much mana one tap of <paramref name="c"/> makes, with what auras and the like add (<see cref="Extras"/>).</summary>
    public static int MadeBy(GameState g, GameCard c) =>
        // Temple of the False God with four lands: nothing.
        c.Info.ManaIf.Length > 0 && Produces(c, AllLandTypes(g)) == "" ? 0 :
        (FixedUnits(c)?.Length ?? (g.TryFind(c.CardId) is { Zone: Zone.Battlefield } f ? PaidNet(g, f.Player, c) : null) ?? 1) + Extras(g).GetValueOrDefault(c.CardId, "").Length;

    /// <summary>One mana a source makes: <see cref="Colors"/> is the choice ("*" any color).</summary>
    /// <param name="LifeFor">Colors that cost 1 life from it (Hashep Oasis's {G}).</param>
    /// <param name="Open">The choice when it pays for a mana ability; "" if it can't (<see cref="Source.Open"/>).</param>
    /// <param name="From">The mana ability it comes from, by its place among the ones paid for; -1: a card only tapped.</param>
    private sealed record Unit(GameCard Card, string Colors, string LifeFor = "", string Open = "", int From = -1)
    {
        /// <summary>Its colored mana is restricted, and may be spent on the spell (<see cref="Source.ForSpell"/>).</summary>
        public bool ForSpell { get; init; }
    }

    // Sol Ring makes {C}{C}, Gruul Turf {R}{G}: one unit each. Others: one unit of their choice of colors.
    private static IEnumerable<Unit> UnitsOf(Source s)
    {
        var c = s.Card;
        var makes = s.Makes ?? c.Info.Produces;
        if (makes == "") return []; // only mana that has to be paid for
        var own = FixedUnits(c) is { } fixedUnits ? fixedUnits.Select(u => new Unit(c, u.ToString(), "", s.Open == "" ? "" : u.ToString()))
            : [new Unit(c, makes, LifeColors(c), s.Open ?? makes) { ForSpell = s.ForSpell }];
        return own.Concat(s.Extra.Select(u => new Unit(c, u.ToString(), "", u.ToString())));
    }

    /// <summary>Whether the source can make mana of one of these colors.</summary>
    public static bool MakesAny(Source s, string colors) => colors != "" && UnitsOf(s).Any(u => colors.Any(c => Makes(u, c)));

    private static bool Makes(Unit u, char color, bool open = false) =>
        (open ? u.Open : u.Colors) is var colors && (color == 'S' ? u.Card.Type.Contains("Snow") : colors == "*" ? color != 'C' : colors.Contains(color));

    /// <summary>Total mana the sources can make.</summary>
    public static int Amount(IEnumerable<Source> sources)
    {
        var all = sources.ToList();
        var total = all.Sum(s => UnitsOf(s).Count());
        // Signets: each adds what it makes more than it costs, if the rest can pay for it.
        // The ones that tap a creature: if there is one that isn't counted for its own mana.
        var busy = all.Where(s => UnitsOf(s).Any()).Select(s => s.Card).ToHashSet();
        foreach (var (s, o) in all.Where(s => s.Paid.Length > 0)
                     .Select(s => (Source: s, Best: s.Paid.MaxBy(o => o.Net)!)).OrderBy(x => x.Best.Total).ThenBy(x => x.Best.TapCount))
        {
            var own = UnitsOf(s).Count();
            if (total - own < o.Total || o.Net + s.Extra.Length <= own || own == 0 && busy.Contains(s.Card)) continue;
            // Rather something that couldn't make mana itself.
            var helpers = o.Helpers.Where(h => !busy.Contains(h)).OrderBy(h => all.Any(a => a.Card == h) ? 1 : 0).Take(o.TapCount).ToList();
            if (helpers.Count < o.TapCount) continue;
            busy.UnionWith(helpers);
            busy.Add(s.Card);
            total += o.Net + s.Extra.Length - own;
        }
        return total;
    }

    /// <summary>Which sources to tap for <paramref name="cost"/>, or null if they can't pay it.</summary>
    /// <param name="sources">From <see cref="Sources"/>, in the order to prefer them.</param>
    /// <param name="life">Life the player has, for Phyrexian symbols (never pays down to 0 or less).</param>
    public static Payment? Pay(Cost cost, IReadOnlyList<Source> sources, int life)
    {
        if (cost.IsFree) return new Payment([], 0);
        var steps = SearchSteps;
        return Search(cost, sources, [], life, ref steps) ?? PayWithPaid(cost, sources, life);
    }

    /// <summary>Tap the payment's sources; Treasures and the like are sacrificed.</summary>
    public static void TapFor(GameState g, int seat, Payment payment)
    {
        var p = g.Player(seat);
        // First-turn mana (GameStats): what each source makes when tapped. Pool mana was counted when it was added;
        // convoking creatures make none.
        if (GameStats.IsFirstTurn(g, p))
            GameStats.ManaMade(g, p, payment.Tapped.Where(c => c.CardId > PoolId && c.Info.Produces != "")
                .Sum(c => payment.Paid.TryGetValue(c.CardId, out var o) ? o.Net + Extras(g).GetValueOrDefault(c.CardId, "").Length : MadeBy(g, c)));
        foreach (var c in payment.Tapped)
        {
            if (c.CardId <= PoolId)
            {
                var i = p.Pool.IndexOf(c.Info.Produces[0]);
                if (i >= 0) p.Pool = p.Pool.Remove(i, 1);
                continue;
            }
            c.Tapped = true;
            c.TappedFor = null;
            // A sacrifice like any other: Mirkwood Bats, Ravenous Squirrel see it.
            if (c.Info.SacrificeForMana && g.TryFind(c.CardId) is { Zone: Zone.Battlefield } f)
                Rules.Sacrifice(g, f.Player.Seat, c);
        }
        foreach (var c in payment.Helpers)
        {
            c.Tapped = true;
            c.TappedFor = null;
        }
        if (payment.Helpers.Length > 0)
            g.Notes.Add(Strings.Get("log.rules.tappedCost", new { cards = string.Join(Strings.Get("list.comma"), payment.Helpers.Select(Rules.Shown)) }));
        p.Life -= payment.Life;
    }
}
