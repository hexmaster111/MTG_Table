using System.Text.RegularExpressions;

namespace MagicTable.Game;

/// <summary>
/// What the game knows about a card's printed face, worked out once when the game is set up.
/// </summary>
/// <param name="Type">MTGJson type line ("" when unknown).</param>
/// <param name="Power">Printed power, e.g. "3", "*", "1+*"; double-faced cards are "front // back". Null if none.</param>
/// <param name="Produces">Mana it can tap for, WUBRG order plus C for colorless; "*" = any color; "?" = only
/// known during the game (the chosen color, what other lands could produce); "" = none.</param>
/// <param name="ManaCost">Front face's mana cost, "{2}{G}{G}"; null when it has none (lands) or it is unknown.</param>
/// <param name="Flash">Can be cast on any player's turn: an instant, or it has flash.</param>
public record CardInfo(string Type, string? Power = null, string? Toughness = null, string Produces = "",
    string? ManaCost = null, bool Flash = false)
{
    public static readonly CardInfo Unknown = new("");

    /// <summary>A face-down permanent (manifest, morph): a 2/2 creature with no name, colors, mana cost, types or abilities.</summary>
    public static readonly CardInfo FaceDown = new("Creature", "2", "2") { Colors = "" };

    /// <summary>What its rules text does (Rules/Parser.cs).</summary>
    public Ability[] Abilities { get; init; } = [];

    /// <summary>Keywords, lower case ("flying", "indestructible", "equip").</summary>
    public string[] Keywords { get; init; } = [];

    /// <summary>Colors (WUBRG letters); null when unknown (tokens named by hand).</summary>
    public string? Colors { get; init; }

    public double ManaValue { get; init; }
    public string? Loyalty { get; init; }

    /// <summary>Exact mana one tap makes, when more than one ("CC" Sol Ring, "RG" Gruul Turf); "" otherwise.</summary>
    public string ManaUnits { get; init; } = "";

    /// <summary>What it makes for only tapping it, when some of <see cref="Produces"/> has a mana cost: "C" for "{T}: Add {C}."
    /// and "{B/G}, {T}: Add {B}{B}, {B}{G}, or {G}{G}.", "" for Golgari Signet. Null: all of it. The mana that costs mana (or tapping a creature: Holdout Settlement)
    /// comes from an activated ability (<see cref="Ability.PaidMana"/>).</summary>
    public string? FreeMana { get; init; }

    /// <summary>Flashback mana cost, if it has one ("" when it is all something else: <see cref="FlashbackExtra"/>).</summary>
    public string? Flashback { get; init; }

    /// <summary>"Flashback—{1}{U}, Pay 3 life": the flashback cost that isn't only mana (<see cref="Flashbacks"/>).</summary>
    public FlashbackExtra? FlashbackExtra { get; init; }

    /// <summary>"Suspend 3—{0}": time counters and the cost to suspend it from the hand.</summary>
    public SuspendInfo? Suspend { get; init; }

    /// <summary>"Foretell {1}{U}": what it costs to cast from exile once foretold (<see cref="Foretelling"/>).</summary>
    public string? Foretell { get; init; }

    /// <summary>"Evoke {1}{B}": another cost to cast it for; then it is sacrificed when it enters (<see cref="Evoking"/>).</summary>
    public EvokeInfo? Evoke { get; init; }

    /// <summary>"Morph {1}{U}": it can be cast face down for {3}, and turned face up for this (<see cref="FaceDownCards"/>).</summary>
    public MorphInfo? Morph { get; init; }

    /// <summary>"Escape—{cost}, Exile N other cards from your graveyard": castable from the graveyard that way.</summary>
    public EscapeInfo? Escape { get; init; }

    /// <summary>Sacrificed when tapped for mana (Treasure).</summary>
    public bool SacrificeForMana { get; init; }

    /// <summary>"Kicker {4}" / "Multikicker {2}": the extra cost that may be paid when casting it.</summary>
    public KickerInfo? Kicker { get; init; }

    /// <summary>Everflowing Chalice: "{T}: Add {C} for each charge counter on this artifact": that counter.</summary>
    public string? ManaPerCounter { get; init; }

    /// <summary>Its mana ability doesn't tap it (Eldrazi Scion: "Sacrifice this token: Add {C}."): usable while summoning sick.</summary>
    public bool ManaWithoutTap { get; init; }
    /// <summary>"Miracle {cost}": cast for this as it is drawn, when it is the first card its owner drew this turn.</summary>
    public string? Miracle { get; init; }
    /// <summary>"Dredge N": may be returned from the graveyard instead of drawing, milling N (Rules.Draw). 0: no dredge.</summary>
    public int Dredge { get; init; }

    /// <summary>Colors its mana costs 1 life for (Hashep Oasis: "{T}, Pay 1 life: Add {G}." → "G").</summary>
    public string LifeColors { get; init; } = "";

    /// <summary>Exotic Orchard, Reflecting Pool: makes what some lands could produce (<see cref="GameCard.LandMana"/>).</summary>
    public LandManaSource? ManaFromLands { get; init; }

    /// <summary>Leafkin Druid, Urza's Tower: makes more under a condition (<see cref="GameCard.InsteadUnits"/>).</summary>
    public ManaInstead? ManaInstead { get; init; }

    /// <summary>Tainted Field, Temple of the False God: mana it makes only under a condition ("Activate only if you control
    /// a Swamp"). Not in <see cref="Produces"/>; what it makes now is <see cref="GameCard.IfMana"/>.</summary>
    public ManaIf[] ManaIf { get; init; } = [];

    /// <summary>Sliver Hive: "{T}: Add one mana of any color. Spend this mana only to cast a Sliver spell.": the mana
    /// (<see cref="SpendOnlyMana"/>, "*") it makes only when paying for a spell matching <see cref="SpendOnly"/> (Cavern of
    /// Souls: a creature spell of the chosen type, <see cref="SpendOnlyChosenType"/>).</summary>
    public CardFilter? SpendOnly { get; init; }
    public string SpendOnlyMana { get; init; } = "";
    public bool SpendOnlyChosenType { get; init; }
    /// <summary>"..., and that spell can't be countered" (Cavern of Souls, Delighted Halfling).</summary>
    public bool SpendOnlyUncounterable { get; init; }
    /// <summary>Karfell Harbinger: that mana may also be spent to foretell a card.</summary>
    public bool SpendOnlyForetell { get; init; }

    /// <summary>"Affinity for Slivers": costs {1} less for each permanent matching this its caster controls.</summary>
    public CardFilter? AffinityFor { get; init; }
    /// <summary>Obscuring Haze: "If you control a commander, you may cast this spell without paying its mana cost."</summary>
    public bool FreeIfCommander { get; init; }
    /// <summary>Massacre: "If an opponent controls a Plains and you control a Swamp, you may cast this spell without paying its mana cost."</summary>
    public FreeIfLands? FreeIfLands { get; init; }
    /// <summary>Wake the Dead: "Cast this spell only during combat on an opponent's turn."</summary>
    public CastTiming? CastTiming { get; init; }
    /// <summary>Toxic Deluge: "As an additional cost to cast this spell, pay X life." (<see cref="SpellLife"/>).</summary>
    public SpellLifeCost? LifeCost { get; init; }
    /// <summary>Spoils of Adventure: "This spell costs {1} less to cast for each creature in your party."</summary>
    public CostLessPer? CostLess { get; init; }

    /// <summary>Split card (Find // Finality): the second half, cast instead of the first (<see cref="CastAction.Half"/>).
    /// Its own type, cost and rules. Null for other cards.</summary>
    public CardInfo? Other { get; init; }

    /// <summary>Prepare card (Abigale, Poet Laureate // Heroic Stanza): the name of its prepare spell, which is
    /// <see cref="Other"/>: a copy of it can be cast while the creature is prepared (<see cref="Preparing"/>). Everywhere
    /// else the card is only its creature.</summary>
    public string? PrepareSpell { get; init; }

    /// <summary>Flip card (Nezumi Graverobber // Nighteyes the Desecrator): what it is once flipped
    /// (<see cref="GameCard.Flipped"/>), with the mana cost and colors of the normal half. Null for other cards.</summary>
    public CardInfo? Flip { get; init; }

    /// <summary>The abilities of all it can be: its own, its other halves' and casting both together.</summary>
    public IEnumerable<Ability> EveryAbility => [.. Abilities, .. Other?.Abilities ?? [], .. Flip?.Abilities ?? [], .. Fused is { } fused ? [fused] : Array.Empty<Ability>()];

    /// <summary>A split card: either half can be cast.</summary>
    public bool HasHalves => Other != null && PrepareSpell == null;

    /// <summary>Aftermath: <see cref="Other"/> is cast only from the graveyard, and exiled after.</summary>
    public bool Aftermath { get; init; }

    /// <summary>Fuse (Wear // Tear): what casting both halves together from the hand does (<see cref="Fusing"/>). Null: no fuse.</summary>
    public Ability? Fused { get; init; }

    /// <summary>Station: with this many charge counters it is an artifact creature with its printed power and toughness
    /// ("It's an artifact creature at 8+"). 0: never (a Planet, a Spacecraft without power and toughness).</summary>
    public int StationCreature { get; init; }

    /// <summary>This info plus what the parser reads from <paramref name="text"/>.</summary>
    public CardInfo WithRules(string name, string? text)
    {
        var p = Parser.Parse(name, FrontType, text);
        return this with
        {
            Abilities = p.Abilities, Keywords = p.Keywords, ManaUnits = p.ManaUnits, Flashback = p.Flashback, FlashbackExtra = p.FlashbackExtra,
            StationCreature = Power != null ? p.StationCreature : 0,
            FreeMana = p.PaidManaLines.Length == 0 ? null
                : ManaOf(FrontType, string.Join("\n", (text ?? "").Split('\n').Where(l => !p.PaidManaLines.Contains(Parser.StripReminder(l).Trim())))),
            SacrificeForMana = p.SacrificeForMana, Suspend = p.Suspend, Foretell = p.Foretell, Evoke = p.Evoke, Morph = p.Morph, Escape = p.Escape, Kicker = p.Kicker, ManaPerCounter = p.ManaPerCounter, ManaInstead = p.ManaInstead, ManaIf = p.ManaIf, ManaWithoutTap = p.ManaWithoutTap, Miracle = p.Miracle, Dredge = p.Dredge, LifeColors = p.LifeColors, ManaFromLands = p.ManaFromLands,
            SpendOnly = p.SpendOnly, SpendOnlyMana = p.SpendOnlyMana, SpendOnlyChosenType = p.SpendOnlyChosenType, SpendOnlyForetell = p.SpendOnlyForetell, SpendOnlyUncounterable = p.SpendOnlyUncounterable,
            AffinityFor = p.AffinityFor, FreeIfCommander = p.FreeIfCommander, FreeIfLands = p.FreeIfLands, CastTiming = p.CastTiming, LifeCost = p.LifeCost, CostLess = p.CostLess,
        };
    }

    /// <summary>Front face is an instant or sorcery: cast, it resolves and goes to the graveyard.</summary>
    public bool IsSpell => FrontType is var t && (t.Contains("Instant") || t.Contains("Sorcery"));

    public string FrontType => Type.Split(" // ")[0];

    /// <summary>"Flash" as a keyword line of the rules text (not "flashback").</summary>
    public static bool HasFlash(string type, string? text) =>
        type.Contains("Instant") || text != null && Regex.IsMatch(text, @"(^|\n)Flash\b(?!back)", RegexOptions.IgnoreCase);

    private static readonly Regex AddClause = new(@"\bAdd ((?:\{[WUBRGC]\}|,| |or)+)", RegexOptions.Compiled);
    private static readonly Regex Symbol = new(@"\{([WUBRGC])\}", RegexOptions.Compiled);

    private static readonly (string LandType, char Color)[] BasicTypes =
        [("Plains", 'W'), ("Island", 'U'), ("Swamp", 'B'), ("Mountain", 'R'), ("Forest", 'G')];

    /// <summary>Mana a card taps for, from its type line (basic land types) and rules text ("Add {G} or {U}.").</summary>
    public static string ManaOf(string type, string? text)
    {
        var colors = new HashSet<char>();
        foreach (var (landType, color) in BasicTypes)
            if (Regex.IsMatch(type, $@"\b{landType}\b"))
                colors.Add(color);
        if (text != null)
        {
            // Not what it gives other cards ("All Slivers have "{T}: Add one mana of any color.""), nor mana it may
            // only spend on some spells (Sliver Hive; see SpendOnly).
            text = Regex.Replace(text, "\"[^\"]*\"", "");
            // Nor what a Planet can do only once stationed ("12+ | {G}, {T}: Add {G} for each creature you control."):
            // an activated ability, its mana goes to the pool.
            text = Regex.Replace(text, @"^\d+\+ \| [\s\S]*", "", RegexOptions.Multiline);
            text = string.Join("\n", text.Split('\n').Where(l => !l.Contains("Spend this mana only")));
            // Ashnod's Altar: "Sacrifice a creature: Add {C}{C}.", Phyrexian Tower: "{T}, Sacrifice a creature: Add {B}{B}."
            // isn't just tapping it for mana: an activated ability (the
            // mana goes to the pool), not a source the mana bar or the automatic payment taps.
            text = string.Join("\n", text.Split('\n').Where(l => !Regex.IsMatch(l, @"^[^:]*\bSacrifice (?:an?|another|two|three|five|X) (?!this\b)[^:]*: Add ")));
            // Exotic Orchard: "any color that a land an opponent controls could produce": worked out during the game (ManaFromLands).
            var printed = text.Split('\n');
            var others = printed.Where(l => LandManaSource.Parse(l) == null).ToArray();
            // Tainted Field: "{T}: Add {W} or {B}. Activate only if you control a Swamp.": the same (ManaIf).
            var conditional = Game.ManaIf.ParseAll(text).Select(i => i.Line).ToHashSet();
            if (conditional.Count > 0) others = others.Where(l => !conditional.Contains(Parser.StripReminder(l).Trim())).ToArray();
            var worksOut = others.Length < printed.Length;
            text = string.Join("\n", others);
            if (Regex.IsMatch(text, @"Add (one mana|.{0,20}mana) of any (one )?colou?r", RegexOptions.IgnoreCase)) return "*";
            // Heraldic Banner: "{T}: Add one mana of the chosen color." (the color is the card's, see ManaPayment.Produces).
            if (Regex.IsMatch(text, @"\{T\}: Add one mana of the chosen colou?r", RegexOptions.IgnoreCase)) return "?";
            // Chrome Mox: "Add one mana of any of the exiled card's colors" (set as it is exiled).
            if (Regex.IsMatch(text, @"\{T\}: Add one mana of any of the exiled card's colou?rs", RegexOptions.IgnoreCase)) return "?";
            foreach (Match m in AddClause.Matches(text))
            foreach (Match s in Symbol.Matches(m.Groups[1].Value))
                colors.Add(s.Groups[1].Value[0]);
            if (worksOut && colors.Count == 0) return "?";
        }
        return string.Concat("WUBRGC".Where(colors.Contains));
    }

    /// <summary>"2/2 Zombie" -> ("2", "2") for tokens typed by name.</summary>
    public static (string? Power, string? Toughness) StatsFromName(string name)
    {
        var m = Regex.Match(name, @"(?:^|\s)(\d+)/(\d+)(?:\s|$)");
        return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : (null, null);
    }

    /// <summary>One face of a "front // back" value.</summary>
    public static string? Face(string? joined, bool back)
    {
        if (joined == null) return null;
        var parts = joined.Split(" // ");
        var v = back ? (parts.Length > 1 ? parts[1] : null) : parts[0];
        return string.IsNullOrEmpty(v) ? null : v;
    }
}

/// <summary>"{T}: Add one mana of any color that a land an opponent controls could produce."</summary>
/// <param name="Lands">Which lands count ("land", "basic land", "Gate").</param>
/// <param name="Opponents">Lands the opponents control; else its controller's own.</param>
/// <param name="AnyType">"any type": {C} too, not only colors.</param>
/// <param name="Life">Horizon of Progress: "{T}, Pay 1 life".</param>
public sealed record LandManaSource(CardFilter Lands, bool Opponents, bool AnyType, bool Life)
{
    private static readonly Regex Line = new(
        @"^\{T\}(?<life>, Pay 1 life)?: Add one mana of any (?<what>colou?r|type) that an? (?<lands>[\w ]+?) (?<who>you control|an opponent controls) could produce\.", RegexOptions.Compiled);

    public static LandManaSource? Parse(string line) =>
        Line.Match(line) is { Success: true } m && CardFilter.Parse(m.Groups["lands"].Value) is { Loose: false } lands
            ? new LandManaSource(lands, m.Groups["who"].Value != "you control", m.Groups["what"].Value == "type", m.Groups["life"].Success)
            : null;
}

/// <summary>"{T}: Add {G}. If you control four or more creatures, add {G}{G} instead."</summary>
/// <param name="Units">What it makes while <paramref name="Condition"/> holds ("GG").</param>
public sealed record ManaInstead(string Units, StaticCondition Condition)
{
    // The same color both ways (not River of Tears), so what it can make doesn't depend on the condition, only how much.
    private static readonly Regex Line = new(
        @"^\{T\}: Add \{(?<c>[WUBRGC])\}\. If (?<if>[^.,]+), add (?<units>(?:\{\k<c>\})+) instead\.$", RegexOptions.Compiled);

    public static ManaInstead? Parse(string line) =>
        Line.Match(line) is { Success: true } m && Parser.Condition(m.Groups["if"].Value) is { } condition
            ? new ManaInstead(new string(m.Groups["c"].Value[0], m.Groups["units"].Length / 3), condition)
            : null;
}

/// <summary>"{T}: Add {W} or {B}. Activate only if you control a Swamp.", "Metalcraft — {T}: Add one mana of any color.
/// Activate only if you control three or more artifacts."</summary>
/// <param name="Line">The ability, as printed.</param>
/// <param name="Mana">The colors it makes ("WB", "*").</param>
/// <param name="Units">Exactly what it makes, when that is more than one mana ("CC" Temple of the False God); else "".</param>
public sealed record ManaIf(string Line, string Mana, string Units, StaticCondition Condition)
{
    private static readonly Regex Form = new(
        @"^(?:[A-Z][\w' ]* — )?\{T\}: Add (?:(?<units>\{(?<c>[WUBRGC])\}(?:\{\k<c>\})+)|(?<any>one mana of any colou?r)|(?<one>\{[WUBRGC]\}(?:(?:, \{[WUBRGC]\})*,? or \{[WUBRGC]\})?))\. Activate only (?<if>if [^.]+)\.$", RegexOptions.Compiled);
    private static readonly Regex Several = new(@": Add (?:\{[WUBRGC]\}){2,}", RegexOptions.Compiled);

    /// <summary>The abilities like this in a card's text; none if any other of its mana abilities can't be told apart from them.</summary>
    public static ManaIf[] ParseAll(string text)
    {
        if (!text.Contains("Activate only if")) return [];
        var adds = text.Split('\n').Select(l => Parser.StripReminder(l).Trim()).Where(l => l.Contains(": Add ")).ToArray();
        var found = adds.Select(Parse).OfType<ManaIf>().ToArray();
        // How much a tap makes is kept for the card, not for each ability: more than one mana only when the others make one
        // of the same (Whisperer of the Wilds: {G}, or {G}{G}), so there's never a reason to use those instead.
        if (adds.Any(l => Several.IsMatch(l))
            && (found.Count(f => f.Units != "") != 1 || found.First(f => f.Units != "") is var more
                && adds.Any(l => l != more.Line && l != $"{{T}}: Add {{{more.Mana}}}."))) return [];
        return found;
    }

    private static ManaIf? Parse(string line)
    {
        if (Form.Match(line) is not { Success: true } m || Parser.Condition(m.Groups["if"].Value["if ".Length..]) is not { } condition) return null;
        if (m.Groups["units"].Success)
            return new ManaIf(line, m.Groups["c"].Value, new string(m.Groups["c"].Value[0], m.Groups["units"].Length / 3), condition);
        return new ManaIf(line, m.Groups["any"].Success ? "*" : string.Concat("WUBRGC".Where(c => m.Groups["one"].Value.Contains(c))), "", condition);
    }
}

/// <summary>Suspend N—{cost}: exiled from the hand with N time counters; one comes off each upkeep; cast free at 0.</summary>
public record SuspendInfo(int Time, string Cost);

/// <summary>Escape: cast from its owner's graveyard for <see cref="Cost"/>, exiling <see cref="Exile"/> other cards from
/// that graveyard. <see cref="Counters"/>: "escapes with N +1/+1 counters on it" (also an enters-with-counters static).</summary>
public record EscapeInfo(string Cost, int Exile, int Counters);

/// <param name="Multi">Multikicker: any number of times.</param>
public sealed record KickerInfo(string Cost, bool Multi)
{
    /// <summary>Chocobo Kick: "Kicker—Return a land you control to its owner's hand": the part of the cost that isn't
    /// mana, as written ("Return a land you control to its owner's hand"); null if it is all mana.</summary>
    public string? Extra { get; init; }
    /// <summary>The permanents <see cref="Extra"/> returns or sacrifices, picked as the spell is cast.</summary>
    public ChoiceSpec? ExtraPick { get; init; }
    /// <summary><see cref="ExtraPick"/>: returned to their owners' hands (else sacrificed).</summary>
    public bool ExtraReturn { get; init; }
    /// <summary>Phyrexian Scuta: "Pay 3 life".</summary>
    public int ExtraLife { get; init; }
    /// <summary>Wear Down: "Gift a card": promising the gift is the "kick" (no cost); the opponent promised it gets
    /// this ("card", "Food", "Treasure", "tapped Fish", "Octopus") as the spell resolves, before its other effects.</summary>
    public string? Gift { get; init; }
    /// <summary>What <see cref="Gift"/> does for the opponent (a draw, or a token, filled from the token catalog).</summary>
    public Effect? GiftEffect { get; init; }

    /// <summary>Replicate: a copy of the spell for each time it was paid (a token, for a permanent spell).</summary>
    public bool Replicate { get; init; }

    /// <summary>Buyback: paid, the card goes to its owner's hand as the spell resolves (<see cref="Buybacks"/>); it isn't "kicked".</summary>
    public bool Buyback { get; init; }

    /// <summary>Squad: a token copy for each time it was paid, made when the creature enters (<see cref="Squads"/>); it isn't "kicked".</summary>
    public bool Squad { get; init; }
}
