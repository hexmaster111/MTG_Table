using System.Text.RegularExpressions;

namespace MagicTable.Game;

// "You may have this creature enter as a copy of any creature on the battlefield" (Clone, Copy Enchantment). As it enters, its
// controller is asked what to copy (a waiting entry); nothing else about it entering happens until that is answered, so what it
// enters with and what triggers is the copy's. While it is on the battlefield its name, art and CardInfo are the copied card's
// (GameCard.Id, GameCard.Info), with what it really is in GameCard.Printed; leaving, it is itself again.

/// <summary>A card's own name, art and rules, while it is a copy of something else.</summary>
public sealed record PrintedCard(MtgCardId Id, CardInfo Info);

/// <summary>One "except ..." of a copy: what is changed on, or added to, what is copied.</summary>
public sealed record CopyException
{
    /// <summary>"if it's a creature": only when the copy has this type.</summary>
    public string? If { get; init; }
    /// <summary>"it's a Spirit in addition to its other types", "legendary and snow": the words, capitalized.</summary>
    public string[] Types { get; init; } = [];
    /// <summary>"... in addition to its other colors": WUBRG letters.</summary>
    public string Colors { get; init; } = "";
    /// <summary>"it isn't legendary".</summary>
    public bool NotLegendary { get; init; }
    /// <summary>"it's 7/7".</summary>
    public string? Power { get; init; }
    public string? Toughness { get; init; }
    public string[] Keywords { get; init; } = [];
    /// <summary>"it has "At the beginning of your upkeep, ..."".</summary>
    public Ability[] Abilities { get; init; } = [];
    /// <summary>"it enters with an additional +1/+1 counter on it".</summary>
    public int Counters { get; init; }
    public string CounterKind { get; init; } = "";

    public CardInfo On(CardInfo c)
    {
        if (If != null && !Has(c.FrontType, If)) return c;
        var type = Types.Aggregate(c.Type, AddType);
        if (NotLegendary) type = Regex.Replace(type, @"\bLegendary ", "");
        return c with
        {
            Type = type, Power = Power ?? c.Power, Toughness = Toughness ?? c.Toughness,
            Colors = Colors == "" ? c.Colors : string.Concat("WUBRG".Where(((c.Colors ?? "") + Colors).Contains)),
            Keywords = [.. c.Keywords, .. Keywords.Except(c.Keywords)],
            Abilities = [.. c.Abilities, .. Abilities,
                .. Counters > 0 ? new[] { new Ability(AbilityKind.Static, "", [new EntersWithCountersEffect(Counters, CounterKind)], true, []) } : []],
        };
    }

    private static bool Has(string type, string word) => type.Split(' ').Contains(word);

    /// <summary>The type line with another supertype, card type or subtype, where it goes (front face only).</summary>
    private static string AddType(string type, string word)
    {
        var faces = type.Split(" // ", 2);
        if (Has(faces[0], word)) return type;
        var halves = faces[0].Split(" — ", 2);
        if (word is "Legendary" or "Snow") halves[0] = word + " " + halves[0];
        else if (CardTypes.Contains(word)) halves[0] = Has(halves[0], "Creature") ? Regex.Replace(halves[0], @"\bCreature\b", word + " Creature") : halves[0] + " " + word;
        else halves = [halves[0], halves.Length > 1 ? halves[1] + " " + word : word];
        faces[0] = string.Join(" — ", halves);
        return string.Join(" // ", faces);
    }

    public static readonly HashSet<string> CardTypes = ["Artifact", "Creature", "Enchantment", "Land"];
}

/// <summary>Static: "You may have this enter as a copy of ..., except ...". Asked by <see cref="Rules.Entered"/>.</summary>
public record EntersAsCopyEffect(ChoiceSpec What) : Effect
{
    public CopyException[] Except { get; init; } = [];
}

/// <summary>The answer: the source is a copy of the card picked in <see cref="Slot"/>, and enters as that.</summary>
public record EnterAsCopyOfEffect(int Slot, CopyException[] Except) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f) return;
        if (x.Slot(Slot) is [var id, ..] && x.G.TryFind(id) is { } of)
        {
            f.Card.BecomeCopy(of.Card, Except);
            if (!f.Card.PlacedByHand) x.G.AutoPlace(f.Player, f.Card); // a land goes to the mana bar
            x.G.Notes.Add(Strings.Get("log.rules.entersAsCopy", new { card = f.Card.Printed?.Id.Name ?? x.Source.Id.Name, copied = Rules.Shown(of.Card) }));
        }
        Rules.Entered(x.G, f.Card, f.Player, asItIs: true);
        x.Touched.Add(f.Card.CardId);
    }
}

/// <summary>It isn't a copy of anything: it enters as what it is (a 0/0 Clone dies).</summary>
public record EnterAsItIsEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f) return;
        Rules.Entered(x.G, f.Card, f.Player, asItIs: true);
        x.Touched.Add(f.Card.CardId);
    }
}

public static partial class Rules
{
    /// <summary>Asks what a card that may enter as a copy is to be a copy of. False when it can't be one (nothing to
    /// copy): it just enters.</summary>
    private static bool AskWhatToCopy(GameState g, GameCard card, GamePlayer controller)
    {
        if (Abilities(card).FirstOrDefault(a => a.Effects is [EntersAsCopyEffect]) is not { Effects: [EntersAsCopyEffect e] } ab) return false;
        if (Options(g, controller.Seat, e.What, card).Count == 0) return false;
        Custom(g, controller.Seat, card, new Ability(AbilityKind.Triggered, ab.Text, [new EnterAsCopyOfEffect(0, e.Except)], true, [e.What], Optional: true)
            { OnSkip = [new EnterAsItIsEffect()] });
        return true;
    }
}

public static partial class Parser
{
    /// <summary>Keywords a copy can be given: the ones that need nothing but the word ("first strike" is
    /// "first" to the engine).</summary>
    private const string CopyKeyword = "(?:flying|reach|deathtouch|trample|haste|vigilance|lifelink|menace|hexproof|indestructible|first strike|double strike|defender|shroud|changeling)";

    /// <summary>"You may have this enchantment enter as a copy of any enchantment on the battlefield", "... of a creature you
    /// control, except it's a Dragon in addition to its other types and it has flying". Null if any of it isn't understood.</summary>
    private static Ability? EntersAsCopy(string line, string self)
    {
        if (Regex.Match(line, $@"^You may have {self} enter as a copy of (?<what>[^,.""]+)(?:, except (?<except>.+?))?\.?$") is not { Success: true } m) return null;
        var what = m.Groups["what"].Value;
        if (Regex.Match(what, @"^(?:any|an?|another) (?<f>.+?) (?<where>on the battlefield|you control|an opponent controls|in a graveyard)(?<stat> with (?:power|toughness) \d+ or (?:less|greater))?$")
            is not { Success: true } w) return null;
        var graveyard = w.Groups["where"].Value == "in a graveyard";
        var phrase = w.Groups["f"].Value;
        if (graveyard != phrase.EndsWith(" card") || CardFilter.Parse(phrase + w.Groups["stat"].Value) is not { Loose: false } filter) return null;
        if ((m.Groups["except"].Success ? CopyExceptions(m.Groups["except"].Value) : []) is not { } except) return null;
        var whose = w.Groups["where"].Value switch { "you control" => Whose.You, "an opponent controls" => Whose.Opponents, _ => Whose.Any };
        return new Ability(AbilityKind.Static, line,
            [new EntersAsCopyEffect(new ChoiceSpec(ChoiceKind.Card, what, filter, graveyard ? Zone.Graveyard : Zone.Battlefield, whose, 1, 1, Other: true)) { Except = except }], true, []);
    }

    /// <summary>What follows "except", one clause after the other. Null if one of them isn't understood.</summary>
    private static CopyException[]? CopyExceptions(string rest)
    {
        List<CopyException> all = [];
        string? onlyIf = null;
        Match m = Match.Empty;
        bool Next(string pattern)
        {
            m = Regex.Match(rest, "^(?:" + pattern + ")");
            if (m.Success) rest = rest[m.Length..];
            return m.Success;
        }
        var had = false; // "has haste and "At the beginning of ..."": the ability without another "has"
        const string its = "(?:(?:it|he|she)(?:'s| is)|is)", end = @"(?=$|,| and\b)";
        while (rest != "")
        {
            Next(",? and,? |, ");
            if (Next("if it's an? (?<t>creature|planeswalker), ")) onlyIf = Capital(m.Groups["t"].Value);
            else if (Next($@"{its} (?:an? )?(?:(?<p>\d+)/(?<t>\d+) )?(?<colors>(?:(?:white|blue|black|red|green) )*)(?<types>[A-Za-z]+(?: [A-Za-z]+)*?) in addition to (?:its|his|her) other (?<and>colors and )?(?:creature )?types{end}"))
            {
                var words = m.Groups["types"].Value.Split(' ').Where(t => t != "and").ToArray();
                var colors = m.Groups["colors"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                // Lower case: a card type or supertype; anything else isn't a type.
                if (words.Any(t => char.IsLower(t[0]) && t is not ("legendary" or "snow") && !CopyException.CardTypes.Contains(Capital(t)))) return null;
                if (colors.Length > 0 != m.Groups["and"].Success) return null; // "it's a black Zombie": instead of its colors
                all.Add(new CopyException
                {
                    If = onlyIf, Types = words.Select(Capital).ToArray(),
                    Colors = string.Concat(colors.Select(c => c == "blue" ? 'U' : char.ToUpperInvariant(c[0]))),
                    Power = m.Groups["p"].Success ? m.Groups["p"].Value : null, Toughness = m.Groups["t"].Success ? m.Groups["t"].Value : null,
                });
            }
            else if (Next($@"{its} (?<p>\d+)/(?<t>\d+){end}")) all.Add(new CopyException { If = onlyIf, Power = m.Groups["p"].Value, Toughness = m.Groups["t"].Value });
            else if (Next($@"(?:(?:(?:it|he|she|the token|the copy) )?isn't|(?:it|he|she)'s not) legendary{end}")) all.Add(new CopyException { If = onlyIf, NotLegendary = true });
            else if (Next($@"(?:it )?enters with (?<n>\w+) additional (?<k>\+1/\+1|loyalty) counters? on it(?: if it's an? (?<t>creature|planeswalker))?{end}"))
            {
                if ((m.Groups["n"].Value is "a" or "an" ? 1 : Number(m.Groups["n"].Value)) is not { } n || n <= 0) return null;
                all.Add(new CopyException { If = m.Groups["t"].Success ? Capital(m.Groups["t"].Value) : onlyIf, Counters = n, CounterKind = m.Groups["k"].Value });
            }
            else if (Next($@"(?:(?:it|he|she) )?has (?<kws>{CopyKeyword}(?:(?:,? and |, ){CopyKeyword})*){end}"))
            {
                had = true;
                all.Add(new CopyException { If = onlyIf, Keywords = Regex.Matches(m.Groups["kws"].Value, CopyKeyword).Select(k => k.Value.Split(' ')[0]).ToArray() });
            }
            else if (Next((had ? "(?:(?:(?:it|he|she) )?has )?" : "(?:(?:it|he|she) )?has ") + @"""(?<inner>[^""]+)"""))
            {
                var inner = m.Groups["inner"].Value.Trim();
                var given = Regex.IsMatch(inner, @"^(When|Whenever|At)\b") ? Triggered(inner, AnySelf)
                    : ActivatedSplit(inner) is { } sp && !Regex.IsMatch(sp.Effect, @"^Add\b") ? Activated(inner, sp.Cost, sp.Effect, AnySelf) : null;
                if (given is not { Supported: true }) return null;
                all.Add(new CopyException { If = onlyIf, Abilities = [given] });
            }
            else return null;
        }
        return all.ToArray();
    }

    private static string Capital(string word) => char.ToUpperInvariant(word[0]) + word[1..];
}
