using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MagicTable.Game;

// What a card's rules text says, as data the game can run (Rules/Parser.cs reads it from the text, Rules/Engine.cs
// runs it). Anything the parser can't turn into effects is still an ability, marked not Supported, so it can be
// shown as a reminder ("At the beginning of your upkeep, ...") for the players to do by hand.

[JsonConverter(typeof(JsonStringEnumConverter<AbilityKind>))]
public enum AbilityKind { Spell, Activated, Triggered, Static }

[JsonConverter(typeof(JsonStringEnumConverter<Whose>))]
public enum Whose { Any, You, Opponents }

[JsonConverter(typeof(JsonStringEnumConverter<TriggerEvent>))]
public enum TriggerEvent { Enters, Dies, Attacks, LeavesBattlefield, Upkeep, EndStep, Sacrificed, Created, Cast, CountersPut, Crime, Chapter,
    YouAttack, Exploits, Rolled, CombatDamagePlayer, EndCombat, DealsCombatDamage, LifeGained, DrawStep, BecomesTapped,
    Blocks, BecomesBlocked, TurnedFaceUp, Draws, Discards, Cycled, IsDealtDamage, DealsDamage,
    MainPhase, BeginCombat, Monstrous, Graveyarded, PlayerAttacked, LevelUp, LeavesGraveyard, UpkeepPaid, UpkeepUnpaid, CoinWon, CoinLost, ManifestsDread, Explores, Foretells, ManaSpent, LastCounterRemoved, EchoPaid, SecondMain }

[JsonConverter(typeof(JsonStringEnumConverter<ChoiceKind>))]
public enum ChoiceKind { Card, Player, AnyTarget, Library, Top, Spell, CreatureType, Color, Mode, Ability }

/// <summary>Which cards a phrase means: "nonartifact, nonblack creature", "Zombie creature", "basic land", "creature
/// card with mana value 3 or less". <see cref="Types"/>: all of them must be in the type line, or any one when the
/// phrase says "or" (<see cref="AnyType"/>). <see cref="Loose"/>: it said more than is checked ("with toughness 4 or
/// greater", "attacking", "named ..."), so it may match too much: fine for a target the player picks, not for "destroy all".</summary>
public sealed record CardFilter(string[] Types, string[] NoneOf, string Colors, string NotColors, bool Basic, bool NonToken,
    bool Token, int? MaxManaValue, bool AnyType = false, bool Loose = false)
{
    public static readonly CardFilter Any = new([], [], "", "", false, false, false, null);

    private static readonly HashSet<string> CardTypes =
        ["creature", "artifact", "enchantment", "land", "planeswalker", "instant", "sorcery", "battle", "legendary", "snow", "kindred", "tribal"];

    /// <summary>Type-line words that aren't creature types: card types, supertypes, and land, artifact, enchantment,
    /// spell and battle subtypes. Any other capitalized type word is taken as a creature type (for changeling).</summary>
    private static readonly HashSet<string> NotCreatureTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Creature", "Artifact", "Enchantment", "Land", "Planeswalker", "Instant", "Sorcery", "Battle", "Kindred", "Tribal",
        "Conspiracy", "Dungeon", "Phenomenon", "Plane", "Scheme", "Vanguard",
        "Basic", "Legendary", "Snow", "World", "Ongoing", "Elite", "Host", "Token",
        "Forest", "Island", "Mountain", "Plains", "Swamp", "Desert", "Gate", "Lair", "Locus", "Mine", "Power-Plant", "Tower",
        "Urza's", "Cave", "Sphere", "Town", "Planet",
        "Attraction", "Blood", "Bobblehead", "Clue", "Contraption", "Equipment", "Food", "Fortification", "Gold", "Incubator",
        "Infinity", "Junk", "Lander", "Map", "Powerstone", "Spacecraft", "Stone", "Terminus", "Treasure", "Vehicle",
        "Aura", "Background", "Cartouche", "Case", "Class", "Curse", "Role", "Room", "Rune", "Saga", "Shard", "Shrine",
        "Adventure", "Arcane", "Lesson", "Omen", "Trap", "Siege",
    };

    /// <summary>"Elf", "Shapeshifter": a word a changeling has (it is every creature type).</summary>
    public static bool IsCreatureType(string word) => word.Length > 0 && char.IsUpper(word[0]) && !NotCreatureTypes.Contains(word);

    /// <summary>A type line without its creature types ("Artifact Creature — Equipment Elf" -> "Artifact Creature —
    /// Equipment"). A planeswalker's own type (Jace) isn't one.</summary>
    public static string WithoutCreatureTypes(string type) => string.Join(" // ", type.Split(" // ").Select(face =>
    {
        if (face.IndexOf('—') is not (var dash and >= 0) || face.Contains("Planeswalker")) return face;
        var kept = face[(dash + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w != "—" && !IsCreatureType(w)).ToArray();
        return face[..dash].TrimEnd() + (kept.Length > 0 ? " — " + string.Join(" ", kept) : "");
    }));

    private static readonly Dictionary<string, char> ColorWords = new()
        { ["white"] = 'W', ["blue"] = 'U', ["black"] = 'B', ["red"] = 'R', ["green"] = 'G' };

    private static readonly HashSet<string> Skip =
    [
        "a", "an", "the", "or", "and", "and/or", "of", "card", "cards", "permanent", "permanents", "spell", "spells", "target",
        "other", "another", "each", "all", "one", "two", "three", "four", "five", "up", "to", "any", "number", "in", "it", "them",
        "your", "graveyard", "from", "you", "control", "controls", "opponent", "opponents", "an", "that", "this", "with",
    ];

    /// <summary>"with power 3 or less", "with toughness 4 or greater": printed, plus +1/+1-style counters.</summary>
    public string? Stat { get; init; }
    /// <summary>"spell with mana value 5 or greater".</summary>
    public int? MinManaValue { get; init; }
    /// <summary>"colorless creature": no colors, printed (artifacts, devoid) or left (devoid it was given).</summary>
    public bool Colorless { get; init; }
    /// <summary>"multicolored permanent": two or more colors.</summary>
    public bool Multicolored { get; init; }
    /// <summary>"outlaw spell", "outlaw creature": one of <see cref="Outlaws"/>.</summary>
    public bool Outlaw { get; init; }
    /// <summary>"creature that's a Food or a Golem": also one of these types.</summary>
    public string[]? OneOf { get; init; }
    private static readonly string[] Outlaws = ["Assassin", "Mercenary", "Pirate", "Rogue", "Warlock"];
    /// <summary>"face-down creature" (true), "face-up creature" (false).</summary>
    public bool? FaceDown { get; init; }
    /// <summary>"spell with devoid".</summary>
    public bool Devoid { get; init; }
    /// <summary>"card with foretell" (printed).</summary>
    public bool Foretell { get; init; }
    /// <summary>Creatures must have this keyword ("creature with flying"); other types matched don't.</summary>
    public string? CreatureKeyword { get; init; }

    /// <summary>The card's own keywords, with or without a number ("toxic", "toxic 1").</summary>
    private static bool OwnKeyword(GameCard c, string kw) =>
        c.Info.Keywords.Concat(c.TempKeywords).Concat(c.AnimatedKeywords).Any(k => k == kw || k.StartsWith(kw + " "));

    private bool KeywordOk(GameCard c) => (CreatureKeyword == null || !c.Type.Contains("Creature") || OwnKeyword(c, CreatureKeyword))
        && (WithoutKeyword == null || !c.Info.Keywords.Contains(WithoutKeyword) && !c.TempKeywords.Contains(WithoutKeyword) && !c.AnimatedKeywords.Contains(WithoutKeyword))
        && (WithCounter == null || (WithCounter == "*" ? c.Counters.Any(kv => kv.Value > 0) : c.Counters.GetValueOrDefault(WithCounter) > 0));
    /// <summary>"creature with a +1/+1 counter on it" ("*": any counter).</summary>
    public string? WithCounter { get; init; }
    /// <summary>"creatures without flying".</summary>
    public string? WithoutKeyword { get; init; }
    public int StatN { get; init; }
    public bool StatLess { get; init; }

    private static readonly Regex StatPhrase = new(@"with (?<stat>power|toughness) (?<n>\d+) or (?<cmp>less|greater)");

    public static CardFilter Parse(string phrase)
    {
        // "creature that's a Wolf or a Werewolf". Only types: "that's a token or a Rabbit" stays loose.
        const string aType = @"an? (?<t>(?-i:[A-Z][\w-]+)|artifact|creature|enchantment|land|planeswalker)";
        if (Regex.Match(phrase, $@"^(?<head>[\w -]+?) that's {aType}(?:, {aType})*,? or {aType}$") is { Success: true } oneOf)
            return Parse(oneOf.Groups["head"].Value) with { OneOf = oneOf.Groups["t"].Captures.Select(t => t.Value).ToArray() };
        var noAbilities = phrase.EndsWith(" with no abilities");
        if (noAbilities) phrase = phrase[..^" with no abilities".Length];
        if (Regex.Match(phrase, @" with devoid$") is { Success: true } dv) return Parse(phrase[..dv.Index]) with { Devoid = true, NoAbilities = noAbilities };
        // Niko Defies Destiny: "card with foretell".
        if (Regex.Match(phrase, @" with foretell\b") is { Success: true } ft) return Parse(phrase.Remove(ft.Index, ft.Length)) with { Foretell = true, NoAbilities = noAbilities };
        // "creature you control with a +1/+1 counter on it", "creatures without flying".
        string? withCounter = null, withoutKw = null;
        if (Regex.Match(phrase, @" with (?:(?:a|one or more) (?:(?<k>[+-]?\S+) )?counters?|counters) on (?:it|them)") is { Success: true } wc)
        {
            withCounter = wc.Groups["k"].Success ? wc.Groups["k"].Value : "*";
            phrase = phrase.Remove(wc.Index, wc.Length);
        }
        if (Regex.Match(phrase, @" without (?<kw>flying|reach|deathtouch|trample|haste|vigilance|lifelink|defender|menace|shadow)\b") is { Success: true } wk)
        {
            withoutKw = wk.Groups["kw"].Value;
            phrase = phrase.Remove(wk.Index, wk.Length);
        }
        if (withCounter != null || withoutKw != null)
            return Parse(phrase) with { WithCounter = withCounter, WithoutKeyword = withoutKw, NoAbilities = noAbilities };
        int? maxMv = Regex.Match(phrase, @"with mana value (\d+) or less") is { Success: true } mv ? int.Parse(mv.Groups[1].Value) : null;
        int? minMv = Regex.Match(phrase, @"with mana value (\d+) or greater") is { Success: true } mnv ? int.Parse(mnv.Groups[1].Value) : null;
        var stat = StatPhrase.Match(phrase);
        var loose = Regex.IsMatch(StatPhrase.Replace(Regex.Replace(phrase, @"with mana value \d+ or (?:less|greater)", ""), ""), @"\b(with|without|named|that|who|if|except)\b");
        // Spider Food: "artifact, enchantment, or creature with flying": the keyword is for the creatures.
        string? creatureKeyword = null;
        if (Regex.Match(phrase, @"\bcreatures?(?: cards?)? with (?<kw>flying|reach|deathtouch|trample|haste|vigilance|lifelink|defender|menace|decayed|infect|toxic|shadow)$") is { Success: true } ckw)
        {
            creatureKeyword = ckw.Groups["kw"].Value;
            phrase = phrase[..(ckw.Index + ckw.Value.IndexOf(" with", StringComparison.Ordinal))];
            loose = Regex.IsMatch(StatPhrase.Replace(phrase, ""), @"\b(with|without|named|that|who|if|except)\b");
        }
        phrase = Regex.Replace(phrase, @"\b(with|without|named|that)\b.*$", ""); // other qualifiers aren't checked
        phrase = phrase.Replace("and/or", "or"); // "Rogue and/or Snake"
        var anyType = Regex.IsMatch(phrase, @"\bor\b");
        List<string> any = [], none = [];
        string colors = "", notColors = "";
        bool basic = false, nonToken = false, token = false, attacking = false, commander = false, modified = false, colorless = false, multicolored = false, outlaw = false;
        bool? tapped = null, faceDown = null;
        foreach (var raw in Regex.Split(phrase, @"[\s,]+").Where(w => w != ""))
        {
            var w = raw.Trim('.', ';');
            var lower = w.ToLowerInvariant();
            // "permanent card": not an instant or sorcery (Fungal Rebirth).
            if (lower is "permanent" or "permanents") none.AddRange(["Instant", "Sorcery"]);
            if (Skip.Contains(lower) || lower == "") continue;
            if (lower == "attacking") attacking = true;
            else if (lower == "modified") modified = true;
            // "Rogue or outlaw": five more to choose from; "outlaw creature": one of them, and a creature.
            else if (lower is "outlaw" or "outlaws" && anyType) any.AddRange(Outlaws);
            else if (lower is "outlaw" or "outlaws") outlaw = true;
            else if (lower is "non-outlaw" or "nonoutlaw") none.AddRange(Outlaws);
            else if (lower is "tapped" or "untapped") tapped = lower == "tapped";
            else if (lower is "face-down" or "face-up") faceDown = lower == "face-down";
            else if (lower is "commander" or "commanders") commander = true;
            else if (lower == "legendary") any.Add("Legendary");
            else if (lower == "nontoken") nonToken = true;
            else if (lower is "token" or "tokens") token = true;
            else if (lower == "basic") basic = true;
            else if (lower == "multicolored") multicolored = true;
            else if (lower == "colorless")
            {
                colorless = true;
                // "colorless spells and artifact spells": either one, which isn't checked.
                if (Regex.IsMatch(phrase, @"\b(?:and|or)\b")) loose = true;
            }
            else if (ColorWords.TryGetValue(lower, out var c)) colors += c;
            else if (lower.StartsWith("non") && ColorWords.TryGetValue(lower[3..].TrimStart('-'), out var nc)) notColors += nc;
            else if (lower.StartsWith("non")) none.Add(Singular(w[3..].TrimStart('-')));
            else
            {
                var single = Singular(w);
                // A capitalized word is a subtype (Zombie, Forest); lower case must be a card type, else it's a
                // condition not checked ("attacking", "tapped").
                if (char.IsLower(single[0]) && !CardTypes.Contains(single.ToLowerInvariant())) loose = true;
                else any.Add(single);
            }
        }
        return new CardFilter(any.Distinct().ToArray(), none.Distinct().ToArray(), colors, notColors, basic, nonToken, token, maxMv, anyType, loose)
        {
            Outlaw = outlaw, MinManaValue = minMv, CreatureKeyword = creatureKeyword, Attacking = attacking, NoAbilities = noAbilities, Commander = commander, Modified = modified, Tapped = tapped, FaceDown = faceDown, Colorless = colorless, Multicolored = multicolored,
            Stat = stat.Success ? stat.Groups["stat"].Value : null,
            StatN = stat.Success ? int.Parse(stat.Groups["n"].Value) : 0,
            StatLess = stat.Success && stat.Groups["cmp"].Value == "less",
        };
    }

    private static readonly Regex CounterPt = new(@"^([+-]\d+)/([+-]\d+)$");

    private bool StatOk(GameCard c)
    {
        if (Stat == null) return true;
        var printed = c.BasePt is { } set ? (Stat == "power" ? set.P : set.T).ToString() : Stat == "power" ? c.Info.Power : c.Info.Toughness;
        if (!int.TryParse(printed?.Split(" // ")[0], out var v)) return false;
        foreach (var (name, n) in c.Counters)
            if (CounterPt.Match(name) is { Success: true } m) v += int.Parse(m.Groups[Stat == "power" ? 1 : 2].Value) * n;
        return StatLess ? v <= StatN : v >= StatN;
    }

    /// <summary>"Zombies" -> "Zombie", "Elves" -> "Elf", "Allies" -> "Ally", "Oxen" -> "Ox", "creatures" -> "creature" (not "Plains").</summary>
    public static string Singular(string w) =>
        w is "Plains" or "plains" ? w
        : w.ToLowerInvariant() is "oxen" ? w[..^2]
        : w.ToLowerInvariant() is "mice" ? w[..1] + "ouse"
        : w.EndsWith("ies") && w.ToLowerInvariant() is not ("zombies" or "faeries") ? w[..^3] + "y"
        : w.EndsWith("ves") ? w[..^3] + "f"
        : w.EndsWith('s') && w.Length > 3 && !w.EndsWith("ss") ? w[..^1]
        : w;

    public bool Matches(GameCard c) => Matches(c.Info, c.IsToken, "", c.AddedColors, Rules.IsChangeling(c), c.GainedDevoid, c.FrontType, c.ColorsSet) && StatOk(c) && KeywordOk(c) && (!Attacking || c.InCombat && c.Blocking == null)
        && (Name == null || c.Id.Name == Name) && (!Commander || c.IsCommander) && (Tapped is not { } tp || c.Tapped == tp)
        && (FaceDown is not { } fd || (c.FaceDown || c.LeftFaceDown) == fd);

    /// <summary>Saryth: "Other tapped creatures you control" (true), "untapped creatures" (false).</summary>
    public bool? Tapped { get; init; }
    /// <summary><see cref="Matches(GameCard)"/>, but "modified" only from counters (the game sees attachments too).</summary>
    public bool MatchesNoState(GameCard c) => Matches(c) && (!Modified || c.Counters.Any(kv => kv.Value > 0));

    /// <summary>Forge of Heroes: "target commander".</summary>
    public bool Commander { get; init; }
    /// <summary>Kodama of the West Tree: "modified creatures": with a counter on it, equipped, or enchanted by an Aura its
    /// controller controls. Here only the counters are seen; <see cref="Rules.Matches"/> sees the rest.</summary>
    public bool Modified { get; init; }

    /// <summary>"attacking creature" (Entrapment Maneuver): on the front line, not blocking.</summary>
    public bool Attacking { get; init; }
    /// <summary>"named Gary Clone".</summary>
    public string? Name { get; init; }
    /// <summary>Ruxa: "with no abilities" (no rules text, mana abilities included).</summary>
    public bool NoAbilities { get; init; }
    /// <summary>Desdemona: "that's an artifact or that has mana value 3 or less".</summary>
    public int? ArtifactOrMaxMv { get; init; }

    /// <summary>With the land types every land has now (Urborg: "Swamp").</summary>
    public bool Matches(GameCard c, string[] landTypes) =>
        Matches(c.Info, c.IsToken, (landTypes.Length > 0 && c.Type.Contains("Land") ? " " + string.Join(" ", landTypes) : ""), c.AddedColors, Rules.IsChangeling(c), c.GainedDevoid, c.FrontType, c.ColorsSet)
        && StatOk(c) && KeywordOk(c);

    /// <param name="allCreatureTypes">Changeling: it has every creature type. Null: from <paramref name="info"/>'s keywords.</param>
    /// <param name="typeNow">Its front type line as it is now, instead of the printed one.</param>
    /// <param name="noOwnColors">Devoid it was given: only <paramref name="extraColors"/> count.</param>
    /// <param name="colorsSet">The colors an effect set (<see cref="GameCard.ColorsSet"/>), instead of its own.</param>
    public bool Matches(CardInfo info, bool isToken, string extraTypes = "", string extraColors = "", bool? allCreatureTypes = null, bool noOwnColors = false,
        string? typeNow = null, string? colorsSet = null)
    {
        var type = (typeNow ?? info.FrontType) + extraTypes;
        var every = allCreatureTypes ?? info.Keywords.Contains("changeling");
        bool Has(string word) => every && IsCreatureType(word) || Regex.IsMatch(type, $@"\b{Regex.Escape(word)}\b", RegexOptions.IgnoreCase);
        if (NonToken && isToken || Token && !isToken) return false;
        if (Basic && !Has("Basic")) return false;
        if (Types.Length > 0 && !(AnyType ? Types.Any(Has) : Types.All(Has))) return false;
        if (Outlaw && !Outlaws.Any(Has)) return false;
        if (OneOf != null && !OneOf.Any(Has)) return false;
        if (NoneOf.Any(Has)) return false;
        // Colors unknown (tokens typed by name): don't rule it out.
        if (Foretell && info.Foretell == null) return false;
        if (Devoid && !noOwnColors && !info.Keywords.Contains("devoid")) return false;
        if ((colorsSet ?? (noOwnColors ? "" : info.Colors)) is { } col0)
        {
            var col = col0 + extraColors;
            if (Colors != "" && !Colors.Any(col.Contains)) return false;
            if (NotColors.Any(col.Contains)) return false;
            if (Colorless && col != "") return false;
            if (Multicolored && col.Distinct().Count() < 2) return false;
        }
        else if (Multicolored) return false;
        if (MaxManaValue is { } max && info.ManaValue > max) return false;
        if (MinManaValue is { } min && info.ManaValue < min) return false;
        if (ArtifactOrMaxMv is { } am && !Has("Artifact") && info.ManaValue > am) return false;
        if (NoAbilities && (info.Abilities.Length > 0 || info.Keywords.Length > 0 || info.Produces != "")) return false;
        return true;
    }
}

/// <summary>Something the player picks when using an ability: targets, a card to sacrifice, cards found in the library.</summary>
/// <param name="Prompt">The words on the card ("target creature an opponent controls"), shown when choosing.</param>
/// <param name="Zone">Where the cards are: Battlefield, Graveyard, Hand (Card); Library (Library).</param>
/// <param name="Other">Not the card the ability is on.</param>
/// <param name="Search">Library: what the search finds.</param>
/// <param name="Untapped">Only untapped cards (a "tap an untapped creature you control" cost).</param>
/// <remarks>Top: the top <see cref="Max"/> cards of the library (scry / surveil); the ones picked go to the bottom / graveyard.</remarks>
/// <param name="Look">Top choices: how many cards from the top are looked at (Hideaway 4), when more than <see cref="Max"/>.</param>
public sealed record ChoiceSpec(ChoiceKind Kind, string Prompt, CardFilter Filter, Zone Zone, Whose Whose, int Min, int Max,
    bool Other = false, SearchAbility? Search = null, bool Untapped = false, int Look = 0)
{
    /// <summary>Only cards with a counter on them (Fain: "Remove a counter from a creature you control").</summary>
    public bool WithCounters { get; init; }
    /// <summary>Counters of this kind, on the cards matching: each pick is one of them, so a card can be picked as many
    /// times as it has (Overseer of Vault 76: "remove three quest counters from among permanents you control").</summary>
    public string? CounterKind { get; init; }
    /// <summary>Ability choices: which waiting abilities.</summary>
    public AbilityTarget? Abilities { get; init; }
    /// <summary>Spell and ability choices: only one with a single target (Willbender).</summary>
    public bool SingleTarget { get; init; }
    /// <summary>Not this one: the target that is being changed (<see cref="Retarget"/>).</summary>
    public int? Not { get; init; }
    /// <summary>Proliferate: players with counters (poison, energy) too.</summary>
    public bool PlayersWithCounters { get; init; }
    /// <summary>Library choices: graveyard cards too (The Hunger Tide Rises: "your library and/or graveyard").</summary>
    public bool AlsoGraveyard { get; init; }
    /// <summary>Only cards that entered the battlefield this turn ("target creature that entered this turn").</summary>
    public bool EnteredThisTurn { get; init; }
    /// <summary>Hexhaven Dueling Arena: "target creature that attacked this turn".</summary>
    public bool AttackedThisTurn { get; init; }
    /// <summary>Subterranean Schooner: "target creature that crewed it this turn": the source.</summary>
    public bool CrewedSource { get; init; }
    /// <summary>Only this player's cards (Duress: a card from the hand of the opponent it targeted).</summary>
    public int? OnlySeat { get; init; }
    /// <summary>Questing Beast: "target planeswalker that player controls": only the cards of the player who set off the
    /// trigger (<see cref="PendingTrigger.EventSeat"/>; becomes <see cref="OnlySeat"/> while it waits).</summary>
    public bool EventPlayer { get; init; }
    /// <summary>Only these cards (Necromantic Selection: a creature card put into a graveyard this way).</summary>
    public int[]? OnlyIds { get; init; }
    /// <summary>Mode choices: the modes' names, picked by number (1, 2, ...).</summary>
    public string[]? Labels { get; init; }
    /// <summary>"up to X target creature cards": at most the ability's X.</summary>
    public bool MaxIsX { get; init; }
    /// <summary>Jötun Grunt: "two cards from a single graveyard": all of them from the same one.</summary>
    public bool OneGraveyard { get; init; }
    /// <summary>Illusionary Mask: a creature card whose mana cost the mana spent on the ability's {X} could pay. Checked as
    /// it is activated (<see cref="FaceDownCards.MaskPayment"/>). The others don't see which card it is.</summary>
    public bool PaidWithX { get; init; }
    /// <summary>Panoptic Mirror: only cards exiled with the source.</summary>
    public bool Imprinted { get; init; }
    /// <summary>Enlist: a creature that isn't attacking and isn't summoning sick.</summary>
    public bool Enlistable { get; init; }
    /// <summary>Crew N: the picked creatures' total power must be at least this.</summary>
    public int CrewPower { get; init; }
    /// <summary>Station: each creature is shown with the charge counters tapping it would put on (its power).</summary>
    public bool ShowStationPower { get; init; }
    /// <summary>Mode choice of an amount of life, 0 up to the chooser's life minus one (option id = amount + 1).</summary>
    public bool LifeAmount { get; init; }
    /// <summary>Mode choices: a mode may be picked more than once (the Confluences: "You may choose the same mode more
    /// than once"). The k-th pick of a mode gets the k-th copy of its targets.</summary>
    public bool Repeat { get; init; }
    /// <summary>Mode choices: one mode, or up to <see cref="Max"/> if the chooser controls a commander (Drown in Dreams).</summary>
    public bool OneUnlessCommander { get; init; }
    /// <summary>Wear Down: "If the gift was promised, instead destroy two target artifacts and/or enchantments": this
    /// many (at least and at most) when the spell was kicked / the gift promised.</summary>
    public int KickedN { get; init; }
    /// <summary>Mode choices: the players the picked modes target must all be different (Vindictive Lich).</summary>
    public bool DifferentPlayers { get; init; }
    /// <summary>Mode choices: "choose one that hasn't been chosen this turn" (Teval's Judgment): the modes the source
    /// picked this turn (<see cref="ModesEffect.ModeTurnKey"/> in <see cref="GameCard.OnceTurns"/>) aren't offered.</summary>
    public bool UnusedThisTurn { get; init; }
    /// <summary>A mode's target: the mode (1-based option id) in choice <see cref="ModeSlot"/> it belongs to; 0 if not a
    /// mode's. Only used when that mode is picked (more than <see cref="ForCopy"/> times).</summary>
    public int ForMode { get; init; }
    public int ModeSlot { get; init; }
    public int ForCopy { get; init; }
}

/// <summary>What using an activated ability costs. <see cref="Sacrifice"/>/<see cref="Discard"/> are choices.</summary>
/// <param name="Loyalty">Planeswalker loyalty change ([+1], [−2]); 0 if none.</param>
public sealed record AbilityCost(string? Mana, bool Tap, int Life, bool SacrificeSelf, bool DiscardSelf, int Loyalty,
    ChoiceSpec? Sacrifice = null, ChoiceSpec? Discard = null, int RemoveCounters = 0, string? CounterKind = null,
    ChoiceSpec? TapOthers = null)
{
    /// <summary>Squirrel Nest: "Enchanted land has "{T}: ..."": taps the card it is attached to.</summary>
    public bool TapHost { get; init; }
    /// <summary>Fain: "Remove a counter from a creature you control": the creature (one counter of any kind).</summary>
    public ChoiceSpec? RemoveCounterFrom { get; init; }
    /// <summary>Chatterfang: "Sacrifice X Squirrels": X is how many were picked.</summary>
    public bool SacrificeX { get; init; }
    /// <summary>Slate of Ancestry: "Discard your hand".</summary>
    public bool DiscardHand { get; init; }
    /// <summary>Relic of Progenitus: "Exile this artifact".</summary>
    public bool ExileSelf { get; init; }
    /// <summary>Scryb Ranger: "Return a Forest you control to its owner's hand": the permanent(s) returned.</summary>
    public ChoiceSpec? ReturnToHand { get; init; }
    /// <summary>Lluwen: "Exile a creature card from your graveyard": the card(s) exiled.</summary>
    public ChoiceSpec? ExileFromGraveyard { get; init; }

    public bool IsLoyalty => Loyalty != 0 || CounterKind == "loyalty";
}

/// <param name="Self">The card itself entering/dying/attacking triggers it.</param>
/// <param name="Others">Other cards matching <see cref="Filter"/> (controlled by <see cref="Whose"/>, relative to the
/// ability's controller) trigger it.</param>
/// <param name="AlsoAttacks">"enters or attacks".</param>
/// <param name="AlsoSacrificed">Mirkwood Bats: "Whenever you create or sacrifice a token".</param>
/// <param name="Host">On an aura ("Enchanted creature has "Whenever this creature attacks, ...""): set off by the
/// card it is attached to.</param>
public sealed record TriggerSpec(TriggerEvent Event, bool Self, bool Others = false, CardFilter? Filter = null, Whose Whose = Whose.Any,
    bool AlsoAttacks = false, bool AlsoSacrificed = false, bool Host = false)
{
    /// <summary>The Ozolith: "Whenever a creature you control leaves the battlefield, if it had counters on it": only
    /// one that left with counters.</summary>
    public bool HadCounters { get; init; }
    /// <summary>Kodama of the East Tree: "if it wasn't put onto the battlefield with this ability".</summary>
    public bool NotPutBySelf { get; init; }
    /// <summary>"Whenever this creature attacks or blocks": <see cref="TriggerEvent.Attacks"/>, and blocking too.</summary>
    public bool AlsoBlocks { get; init; }
    /// <summary>Stinkweed Imp: "deals combat damage to a creature" (<see cref="TriggerEvent.DealsDamage"/>).</summary>
    public bool ToCreature { get; init; }
    /// <summary>Arashin War Beast: "deals combat damage to one or more blocking creatures" (with <see cref="ToCreature"/>).</summary>
    public bool ToBlocker { get; init; }
    /// <summary>Only combat damage counts.</summary>
    public bool CombatOnly { get; init; }
    /// <summary>MacCready: "Whenever a creature ... attacks you".</summary>
    public bool AttacksYou { get; init; }
    /// <summary>"Whenever you cast a spell from your graveyard / hand".</summary>
    public Zone? CastFrom { get; init; }
    /// <summary>Kraum: "Whenever an opponent casts their second spell each turn": 2.</summary>
    public int NthSpell { get; init; }
    /// <summary>"Whenever an opponent draws their second card each turn" (<see cref="TriggerEvent.Draws"/>): 2.</summary>
    public int NthDraw { get; init; }
    /// <summary>"Whenever you gain life for the first time each turn".</summary>
    public bool FirstEachTurn { get; init; }
    /// <summary>"Whenever one or more tokens you control enter": once for all of them together.</summary>
    public bool OneOrMore { get; init; }
    /// <summary>Codie: "Whenever you cast a prepared spell": a copy cast by a prepared creature (<see cref="Preparing"/>).</summary>
    public bool PreparedSpell { get; init; }
    /// <summary>Path of Ancestry: "a creature spell that shares a creature type with your commander" (<see cref="TriggerEvent.ManaSpent"/>).</summary>
    public bool SharesCommanderType { get; init; }
    /// <summary>Nicanzil: "explores a land card" (true) / "a nonland card" (false); null: either.</summary>
    public bool? ExploredLand { get; init; }
    /// <summary>"it" is the one card that set it off.</summary>
    public bool AboutCard => Others && !OneOrMore;
    /// <summary>Cruel Reality: "At the beginning of enchanted player's upkeep".</summary>
    public bool EnchantedPlayer { get; init; }
    /// <summary>Curse of Predation: "Whenever a creature attacks enchanted player" (<see cref="TriggerEvent.Attacks"/>).</summary>
    public bool AttacksEnchanted { get; init; }
    /// <summary>Curse of Chaos: "that attacking player may ...": the attacking player does it (it waits on them).
    /// With <see cref="TriggerEvent.PlayerAttacked"/>.</summary>
    public bool ByAttacker { get; init; }
    /// <summary>Sengir Vampire: "a creature dealt damage by this creature this turn".</summary>
    public bool DamagedBySelf { get; init; }
    /// <summary>Hypnotic Specter: "deals damage" (not just combat damage): also set off by its abilities' damage.</summary>
    public bool AnyDamage { get; init; }
    /// <summary>"deals combat damage to a player or planeswalker", "attacks you or a planeswalker you control": the
    /// planeswalker counts too.</summary>
    public bool OrPlaneswalker { get; init; }
    /// <summary>"deals damage to an opponent": not to its own controller.</summary>
    public bool ToOpponent { get; init; }
    /// <summary>Mortuary: "put into your graveyard": the dying card's owner, not its controller.</summary>
    public bool OwnerGraveyard { get; init; }
    /// <summary>Mr. House: "Whenever you roll a 4 or higher".</summary>
    public int MinRoll { get; init; }
    /// <summary>Vigor: "When Vigor is put into a graveyard from anywhere" (<see cref="TriggerEvent.Graveyarded"/>).</summary>
    public bool FromAnywhere { get; init; }
    /// <summary>"When this artifact enters or is put into a graveyard from the battlefield".</summary>
    public bool AlsoGraveyarded { get; init; }
    /// <summary>A Saga's chapter ability: the lore counts it triggers at ("I, II, III").</summary>
    public int[]? Chapters { get; init; }
    /// <summary>Balduvian Fallen: "for each {B} or {R} spent this way" (<see cref="TriggerEvent.UpkeepPaid"/>): the
    /// colors ("BR") whose mana is counted as X.</summary>
    public string SpentColors { get; init; } = "";
    /// <summary>Bloodline Pretender: "Whenever another creature you control of the chosen type enters": only a card of
    /// the type chosen for this one (<see cref="GameCard.ChosenMode"/>).</summary>
    public bool ChosenType { get; init; }
    /// <summary>"When the last ore counter is removed from this" (<see cref="TriggerEvent.LastCounterRemoved"/>): "ore".</summary>
    public string? CounterKind { get; init; }
    /// <summary>A Class's "When this Class becomes level N" (<see cref="TriggerEvent.LevelUp"/>): the level.</summary>
    public int? Level { get; init; }
}

/// <summary>One ability of a card. <see cref="Choices"/> are numbered: cost choices first, then the effects' targets
/// in order; each effect refers to its choice by that number (slot).</summary>
/// <param name="FromHand">Used from the hand (cycling).</param>
/// <param name="Optional">"You may": skipping it is expected.</param>
/// <param name="XFrom">X counted from the game when it resolves ("where X is the number of creatures you control").</param>
/// <param name="ModeOnce">One mode of "Choose one that hasn't been chosen" (Survivor's Med Kit): each can be used
/// once while the card stays on the battlefield.</param>
public sealed record Ability(AbilityKind Kind, string Text, Effect[] Effects, bool Supported, ChoiceSpec[] Choices,
    AbilityCost? Cost = null, TriggerSpec? Trigger = null, bool FromHand = false, bool Optional = false, XCount? XFrom = null,
    bool ModeOnce = false)
{
    /// <summary>Used from the graveyard (Scourge of Nel Toth's cast from there).</summary>
    public bool FromGraveyard { get; init; }
    /// <summary>A turn trigger that works while the card is in exile ("if this card is exiled with a scream counter on it").</summary>
    public bool FromExile { get; init; }
    /// <summary>"Activate only as a sorcery" ("sorcery"), "only during your turn" ("yourTurn"), "only if two or more
    /// creatures entered the battlefield under your control this turn" ("entered2").</summary>
    public string? OnlyIf { get; init; }
    /// <summary>"Activate no more than twice each turn" (<see cref="GameCard.Activations"/> counts them); 0: any number.</summary>
    public int MaxPerTurn { get; init; }
    /// <summary>Battle of Hoover Dam: works only when this mode was chosen as it entered.</summary>
    public string? RequiresMode { get; init; }
    /// <summary>A Class's: works only once the Class is this level or higher (the abilities after its "{cost}: Level N").
    /// Its level-up ability itself ("{cost}: Level N", <see cref="LevelUpEffect"/>) has N - 1: usable only at that level.</summary>
    public int Level { get; init; }
    /// <summary>Station ("8+ | Flying"): works only with this many charge counters on the card; 0 always.</summary>
    public int Station { get; init; }
    /// <summary>Done when it is skipped instead (Craig Boone: the creature takes the damage if its controller doesn't).</summary>
    public Effect[]? OnSkip { get; init; }
    /// <summary>A waiting pick that pays for casting its source: the spell can't resolve before it (<see cref="Flashbacks.Unpaid"/>).</summary>
    public bool SpellCost { get; init; }
    /// <summary>A secret vote: what was picked isn't said in the log.</summary>
    public bool Secret { get; init; }
    public bool Searches => Effects.Any(e => e is SearchEffect);
    /// <summary>A mana ability that costs only mana and tapping the card ("{1}, {T}: Add {B}{G}."), or tapping it and other
    /// permanents ("{T}, Tap an untapped creature you control: Add one mana of any color."); or one that costs only tapping it, for an amount counted
    /// from the game ("{T}: Add X mana of any one color, where X is the number of Allies you control."): the mana it makes. The
    /// automatic payment uses these too (ManaPayment.PaidOptions).</summary>
    [JsonIgnore]
    public AddManaEffect? PaidMana =>
        this is { Kind: AbilityKind.Activated, Supported: true, OnlyIf: null, MaxPerTurn: 0, FromHand: false, FromGraveyard: false, Effects: [.. var before, AddManaEffect { PerCounter: null } made] }
        && Cost is { Tap: true } && (Cost.Mana is { Length: > 0 } || Cost.TapOthers is { Filter.Loose: false, CrewPower: 0 }
            || Cost.TapOthers == null && made.PerX && XFrom is { FromCost: false, FromEvent: false }) && Cost.Mana?.Contains('X') != true
        && before.All(e => e is RecountXEffect) && Cost == new AbilityCost(Cost.Mana, true, 0, false, false, 0, TapOthers: Cost.TapOthers) ? made : null;
    /// <summary>An ability that taps the card only to add mana, whatever else it costs: <see cref="PaidMana"/>, and "{T},
    /// Sacrifice a creature: Add {B}{B}." (Phyrexian Tower).</summary>
    [JsonIgnore]
    public bool TapsForMana => PaidMana != null
        || this is { Kind: AbilityKind.Activated, Cost.Tap: true, Effects: [.. var first, AddManaEffect] } && first.All(e => e is RecountXEffect);
    /// <summary>Its sentences the game can't do (<see cref="ByHandEffect"/>), while it does the others; null if none.</summary>
    [JsonIgnore]
    public string[]? ByHand => Supported && Effects.OfType<ByHandEffect>().Select(e => e.Text).ToArray() is { Length: > 0 } t ? t : null;
    /// <summary>"This ability triggers only once each turn" (Bandit's Haul).</summary>
    public bool OncePerTurn { get; init; }
    /// <summary>Terrasymbiosis: "you may ... Do this only once each turn": no more triggers this turn once it was done
    /// (declining doesn't count).</summary>
    public bool OnceIfDone { get; init; }
}

/// <summary>"This spell costs {1} less to cast for each creature in your party": <see cref="N"/> generic mana less for each.</summary>
public sealed record CostLessPer(int N, XCount Per);

/// <summary>An X worked out from the game: cards matching <see cref="Yours"/> you control, your life total, cards in hand.</summary>
/// <param name="EventPower">"where X is this creature's power" on a dies trigger: its power as it last was.</param>
/// <param name="AllPlayers">"on the battlefield": everyone's, not only yours.</param>
/// <param name="Graveyard">Counted in your graveyard instead ("for each creature card in your graveyard").</param>
/// <param name="Devotion">"your devotion to black": that color's mana symbols among your permanents' mana costs.</param>
/// <param name="DiedYours">"the number of creatures that died under your control this turn".</param>
/// <param name="SacrificedToughness">"the sacrificed creature's toughness" (Geralf): set when the cost is paid.</param>
public sealed record XCount(CardFilter? Yours = null, bool Life = false, bool Hand = false, bool Half = false, bool EventPower = false,
    bool AllPlayers = false, bool Graveyard = false, char Devotion = ' ', bool DiedYours = false, bool SacrificedToughness = false)
{
    /// <summary>"the number of quest counters on ED-E" (as it last was, if it has left).</summary>
    public string? SelfCounters { get; init; }
    /// <summary>"the number of times this enchantment was kicked".</summary>
    public bool Kicks { get; init; }
    /// <summary>"foretold card you own in exile" (with <see cref="Hand"/>: and each card in your hand, Alrund).</summary>
    public bool Foretold { get; init; }
    /// <summary>"Paladin Elizabeth Taggerdy's power".</summary>
    public bool SelfPower { get; init; }
    /// <summary>"each opponent you attacked".</summary>
    public bool OpponentsAttacked { get; init; }
    /// <summary>Mr. House: 1 + mana from Treasures spent on the ability (set when it is paid).</summary>
    public bool TreasuresSpent { get; init; }
    /// <summary>"other Rogues": not counting the card itself.</summary>
    public bool Other { get; init; }
    /// <summary>Chromatic Orrery: "the number of colors among permanents you control".</summary>
    public bool ColorsAmong { get; init; }
    /// <summary>Voice of Many: "each opponent who controls fewer creatures than you".</summary>
    public bool FewerCreatureOpponents { get; init; }
    /// <summary>Oreskos Explorer: "the number of players who control more lands than you" (at least this many more; 0 = off).</summary>
    public int MoreLandsBy { get; init; }
    /// <summary>Phyrexian Processor: "the life paid as this artifact entered" (<see cref="GameCard.PaidLife"/>).</summary>
    public bool PaidLife { get; init; }
    /// <summary>"that creature's toughness", "that card's mana value": of the card that set off the trigger.</summary>
    public bool EventToughness { get; init; }
    public bool EventManaValue { get; init; }
    /// <summary>Arachnogenesis: "the number of creatures attacking you".</summary>
    public bool AttackingYou { get; init; }
    /// <summary>"the number of creatures in your party" (<see cref="Rules.PartySize"/>).</summary>
    public bool Party { get; init; }
    /// <summary>"the number of opponents you have".</summary>
    public bool OpponentCount { get; init; }
    /// <summary>Phyrexian Swarmlord: "the number of poison counters your opponents have".</summary>
    public bool OpponentPoison { get; init; }
    /// <summary>"the greatest power among creatures you control".</summary>
    public bool GreatestPower { get; init; }
    /// <summary>Rush of Knowledge: "the greatest mana value among permanents you control".</summary>
    public bool GreatestManaValue { get; init; }
    /// <summary>Stinging Study: "the mana value of a commander you own on the battlefield or in the command zone" (the
    /// greatest, with partners).</summary>
    public bool CommanderManaValue { get; init; }
    /// <summary>Golden Ratio: "the number of different powers among creatures you control".</summary>
    public bool DistinctPowers { get; init; }
    /// <summary>Spoils of Blood: "the number of creatures that died this turn" (anyone's).</summary>
    public bool DiedAll { get; init; }
    /// <summary>"in your opponents' graveyards" (with <see cref="Graveyard"/>).</summary>
    public bool Opponents { get; init; }
    /// <summary>"the sacrificed creature's power" (Altar of Dementia), "... mana value" (Sacrifice): set when the cost is
    /// paid, or for a spell by its sacrifice step (<see cref="SetXSacrificedEffect"/>).</summary>
    public bool SacrificedPower { get; init; }
    public bool SacrificedManaValue { get; init; }
    public bool Sacrificed => SacrificedToughness || SacrificedPower || SacrificedManaValue;
    /// <summary>Worked out when the cost is paid, not as it resolves.</summary>
    public bool FromCost => Sacrificed || TreasuresSpent;
    /// <summary>Of the card that set off the trigger, worked out as it resolves.</summary>
    public bool FromEvent => EventPower || EventToughness || EventManaValue;
}
