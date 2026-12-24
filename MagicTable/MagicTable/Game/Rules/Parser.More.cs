using System.Text.RegularExpressions;

namespace MagicTable.Game;

// More of the parser: lines and sentences from the Commander decks (Strixhaven, Zendikar Rising, Kaldheim, Commander
// Legends...). Same idea as Parser.cs: a line read into effects, or left to do by hand.
public static partial class Parser
{
    private const string Kw = "flying|reach|deathtouch|trample|haste|vigilance|lifelink|defender|menace|first strike|double strike|hexproof|indestructible";

    /// <summary>"You may play lands and cast creature spells from the top of your library", with either part alone, "of the
    /// chosen type" (Realmwalker) and "You may look at the top card of your library any time, and" before it; null if it
    /// isn't that or part of it isn't understood. "artifact spells and colorless spells" are an effect each.</summary>
    private static Effect[]? FromTop(string s)
    {
        var m = Regex.Match(s, @"^(?:(?<look>You may look at the top card of your library any time), and you|You) may (?:play (?<l>(?:\w+ )?lands))?(?<both> and )?(?:cast (?:(?<f>[\w ,-]+?) )?spells(?<type> of the chosen type)?(?<with> with [\w ]+)?)? from the top of your library$");
        var cast = Regex.IsMatch(s, @"\bcast\b");
        if (!m.Success || m.Groups["both"].Success != (m.Groups["l"].Success && cast)) return null;
        List<Effect> effects = [];
        if (m.Groups["look"].Success) effects.Add(new LookTopEffect());
        if (m.Groups["l"].Success)
        {
            if (CardFilter.Parse(m.Groups["l"].Value) is not { Loose: false } lands) return null;
            effects.Add(new CastFromTopEffect(null) { Lands = lands });
        }
        if (cast)
        {
            var kinds = Regex.Split(m.Groups["f"].Value, " spells and ");
            // "creature spells and artifact spells of the chosen type": which of them the rest is about isn't clear.
            if (kinds.Length > 1 && (m.Groups["type"].Success || m.Groups["with"].Success)) return null;
            foreach (var kind in kinds)
            {
                // "instant and sorcery spells", "Cleric, Rogue, Warrior, and Wizard spells": any of them.
                if (Regex.IsMatch(kind, @"\band\b") && Regex.IsMatch(kind, @"\b(?:non\w*|colorless|multicolored|legendary|white|blue|black|red|green)\b")) return null;
                var filter = (kind + m.Groups["with"].Value).Trim() is var phrase and not "" ? CardFilter.Parse(Regex.Replace(phrase, @"\band\b", "or")) : CardFilter.Any;
                if (filter.Loose) return null;
                effects.Add(new CastFromTopEffect(filter) { ChosenType = m.Groups["type"].Success });
            }
        }
        return effects.ToArray();
    }

    /// <summary>Static lines read before the ones in <see cref="Static"/>; null if none of these.</summary>
    private static Ability? StaticMore(string line, string s0, string self)
    {
        Match m;
        Ability S(params Effect[] e) => new(AbilityKind.Static, line, e, true, []);

        if (TypesStatic(line, s0, self) is { } types) return types;
        if (InfectStatic(line, s0, self) is { } infect) return infect;
        if (ExploreStatic(line, s0) is { } explore) return explore;
        if (ForetellStatic(line, s0) is { } foretell) return foretell;
        // Sage of the Beyond.
        if ((m = Regex.Match(s0, @"^Spells you cast from anywhere other than your hand cost \{(?<n>\d+)\} less to cast$")).Success)
            return S(new CostReduceEffect(CardFilter.Any, int.Parse(m.Groups["n"].Value)) { NotFromHand = true });
        // Morophon, Ragemonger: "Minotaur spells you cast cost {B}{R} less to cast. This effect reduces only the amount of
        // colored mana you pay." Without that sentence it can be generic mana too (Aang, Master of Elements).
        if ((m = Regex.Match(s0, @"^(?:Spells|(?<f>[\w ]+?) spells) (?:you cast|you cast (?<type>of the chosen type)|(?<type>of the chosen type) you cast) cost (?:\{(?<n>\d+)\})?(?:\{(?<c>[WUBRG])\})+ less to cast(?<only>\. This effect reduces only the amount of colored mana you pay)?$")).Success
            && (m.Groups["f"].Success ? CardFilter.Parse(m.Groups["f"].Value) : CardFilter.Any) is { Loose: false } colf)
            return S(new CostReduceEffect(colf, m.Groups["n"].Success ? int.Parse(m.Groups["n"].Value) : 0)
            {
                Colored = string.Concat(m.Groups["c"].Captures.Select(c => c.Value)),
                ColoredOnly = m.Groups["only"].Success,
                ChosenType = m.Groups["type"].Success,
            });
        // Vivien, Monsters' Advocate.
        if (s0 == "You may look at the top card of your library any time") return S(new LookTopEffect());
        if (FromTop(s0) is { } fromTop) return S(fromTop);
        // Ravenous Slime.
        if (s0 == "If a creature an opponent controls would die, instead exile it and put a number of +1/+1 counters equal to that creature's power on this creature")
            return S(new DevourDeadEffect());
        // Gisa, Glorious Resurrector: exiled with it (GameCard.Imprinted), for its upkeep trigger.
        if (s0 == "If a creature an opponent controls would die, exile it instead") return S(new ExileDyingEffect());
        // Dauthi Voidwalker.
        if (s0 == "If a card would be put into an opponent's graveyard from anywhere, instead exile it with a void counter on it") return S(new VoidExileEffect());
        // Questing Beast.
        if (s0 == "Combat damage that would be dealt by creatures you control can't be prevented") return S(new UnpreventableCombatEffect());
        // Vigor.
        if (Regex.IsMatch(s0, @"^If damage would be dealt to another creature you control, prevent that damage\. Put a \+1/\+1 counter on that creature for each 1 damage prevented this way$"))
            return S(new VigorEffect());
        // "Lord Windgrace can be your commander.": nothing to do in the game.
        if (Regex.IsMatch(s0, @" can be your commander$")) return S(new NothingEffect());
        // "Creatures you control with flying get +1/+1": the same as "Creatures with flying you control get +1/+1".
        if ((m = Regex.Match(s0, $@"^(?<head>(?:Other )?[\w ]+?) you control (?<with>with(?:out)? (?:{Kw})) (?<rest>(?:get|have) .+)$")).Success)
            return Static($"{m.Groups["head"].Value} {m.Groups["with"].Value} you control {m.Groups["rest"].Value}", self) with { Text = line };
        // Hardened Scales-like auras of +1/+1 counters: "Each creature you control with a +1/+1 counter on it has trample".
        if ((m = Regex.Match(s0, @"^Each (?<f>[\w ]+?) you control with (?:a|one or more) (?:(?<k>[+-]?\S+) )?counters? on it ha(?:s|ve) (?<kws>[^""]+)$")).Success
            && KeywordList(m.Groups["kws"].Value) is { } wck && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } wcf)
            return S(new GrantKeywordEffect(wcf with { WithCounter = m.Groups["k"].Success ? m.Groups["k"].Value : "*" }, false, false, wck));
        // Brenard: "Each creature you control that's a Food or a Golem gets +2/+2 and has trample"; Lovisa Coldeyes: everyone's.
        if ((m = Regex.Match(s0, @"^Each (?<other>other )?(?<f>[\w ]*?creature)(?<you> you control)? (?<types>that's an? [^.:""]+?) gets (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: and has (?<kws>[^""]+))?$")).Success
            && CardFilter.Parse(m.Groups["f"].Value + " " + m.Groups["types"].Value) is { Loose: false, OneOf: not null } oof)
        {
            var (other, all) = (m.Groups["other"].Success, !m.Groups["you"].Success);
            var lord = new LordEffect(other, oof, int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value)) { AllPlayers = all };
            if (!m.Groups["kws"].Success) return S(lord);
            if (KeywordList(m.Groups["kws"].Value) is { } ofk) return S(lord, new GrantKeywordEffect(oof, other, false, ofk) { AllPlayers = all });
        }
        // "Black creatures get +1/+1", "Creatures with flying get +2/+0", "Creatures without flying get -2/-0": everyone's.
        if ((m = Regex.Match(s0, $@"^(?<f>(?:(?:white|blue|black|red|green|nonwhite|nonblue|nonblack|nonred|nongreen) )?[Cc]reatures(?: with(?:out)? (?:{Kw}))?) get (?<p>[+-]\d+)/(?<t>[+-]\d+)$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } alf)
            return S(new LordEffect(false, alf, int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value)) { AllPlayers = true });
        // "Creatures you control of the chosen type get +1/+1", "Other creatures you control of the chosen type ...".
        if ((m = Regex.Match(s0, $@"^(?<other>Other )?(?<f>[\w ]+?) you control of the chosen type get (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: for each (?<k>\S+) counter on {self})?(?: and have (?<kws>[^""]+))?$")).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } ctf)
        {
            var lord = new LordEffect(m.Groups["other"].Success, ctf, int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value))
                { ChosenType = true, PerCounter = m.Groups["k"].Success ? m.Groups["k"].Value : null };
            return m.Groups["kws"].Success && KeywordList(m.Groups["kws"].Value) is { } ctk
                ? S(lord, new GrantKeywordEffect(ctf, lord.Other, false, ctk) { ChosenType = true }) : S(lord);
        }
        // "Creature spells you cast of the chosen type cost {1} less to cast", "Creature spells of the chosen type cost {2} less".
        if ((m = Regex.Match(s0, @"^(?<f>[\w ]+?) spells (?:you cast )?of the chosen type (?:you cast )?cost \{(?<n>\d+)\} less to cast$")).Success)
            return S(new CostReduceEffect(null, int.Parse(m.Groups["n"].Value)) { ChosenType = true });
        // Thriving lands: "As this land enters, choose a color other than green."
        if (Regex.IsMatch(s0, $@"^As {self} enters, choose a colou?r other than (?:white|blue|black|red|green)$"))
            return new Ability(AbilityKind.Triggered, line, [new ChooseColorEffect(0)], true,
                [new ChoiceSpec(ChoiceKind.Color, "a color", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)], Trigger: new TriggerSpec(TriggerEvent.Enters, true));

        if (Regex.IsMatch(s0, $@"^You may choose not to untap {self} during your untap step$")) return S(new MayStayTappedEffect());

        // ---- Entering ----
        if (Regex.IsMatch(s0, $@"^{self} enters prepared$")) return S(new EntersPreparedEffect());
        // Hydras: "This creature enters with X +1/+1 counters on it."
        if ((m = Regex.Match(s0, $@"^{self} enters with X (?<k>\S+) counters on it$")).Success)
            return S(new EntersWithCountersEffect(0, m.Groups["k"].Value) { CastX = true });
        // Marath, Gyrus: "... a number of +1/+1 counters on it equal to the amount of mana spent to cast it".
        if ((m = Regex.Match(s0, $@"^{self} enters with a number of (?<k>\S+) counters on it equal to the amount of mana spent to cast it$")).Success)
            return S(new EntersWithCountersEffect(0, m.Groups["k"].Value) { CastX = true, PlusManaValue = true });
        // Vivid lands: "This land enters tapped with two charge counters on it."
        if ((m = Regex.Match(s0, $@"^{self} enters tapped with (?<n>\w+) (?<k>\S+) counters? on it$")).Success && Number(m.Groups["n"].Value) is { } etn)
            return S(new EntersTappedEffect(null, 0), new EntersWithCountersEffect(etn, m.Groups["k"].Value));
        if ((m = Regex.Match(s0, $@"^{self} enters with X (?<k>\S+) counters on it, where X is (?<x>.+)$")).Success && XOf(m.Groups["x"].Value) is { } ewx)
            return S(new EntersWithCountersEffect(0, m.Groups["k"].Value) { PerX = ewx });

        // ---- Power and toughness ----
        // "Master of Etherium's power and toughness are each equal to the number of artifacts you control."
        if ((m = Regex.Match(s0, $@"^{self}'s power and toughness are each equal to (?<x>.+)$")).Success && XOf(m.Groups["x"].Value) is { } ptx)
            return S(new BaseStatEffect(ptx, true, true));
        // Lhurgoyf: "... power is equal to the number of creature cards in all graveyards and its toughness is equal to that number plus 1."
        if ((m = Regex.Match(s0, $@"^{self}'s power is equal to (?<x>.+?)(?: and its toughness is equal to that number plus (?<plus>\d+))?$")).Success && XOf(m.Groups["x"].Value) is { } px)
            return S(new BaseStatEffect(px, true, m.Groups["plus"].Success) { PlusT = m.Groups["plus"].Success ? int.Parse(m.Groups["plus"].Value) : 0 });

        // ---- Blocking ----
        if (Regex.IsMatch(s0, $@"^{self} can't be blocked$")) return S(new EvasionEffect());
        if ((m = Regex.Match(s0, $@"^{self} can't be blocked by creatures with power (?<n>\d+) or (?<cmp>less|greater)$")).Success)
            return S(new EvasionEffect { Power = int.Parse(m.Groups["n"].Value), Less = m.Groups["cmp"].Value == "less" });
        // Den Protector: "Creatures with power less than this creature's power can't block it."
        if ((m = Regex.Match(s0, $@"^Creatures with power (?<cmp>less|greater) than {self}'s power can't block it$")).Success)
            return S(new EvasionEffect { ThanSelf = true, Less = m.Groups["cmp"].Value == "less" });

        // Heartwood Dryad, Wall of Diffusion; Aetherflame Wall.
        if (Regex.IsMatch(s0, $@"^{self} can block creatures with shadow as though (?:it had|they didn't have) shadow$")) return S(new BlocksShadowEffect(false));

        // ---- Doubling ----
        // Doubling Season, Parallel Lives, Anointed Procession.
        if ((m = Regex.Match(s0, @"^If one or more tokens would be created(?<yours> under your control)?, twice that many of those tokens are created instead$")).Success)
            return S(new TokenDoubleEffect(!m.Groups["yours"].Success));
        // Innkeeper's Talent.
        if (s0 == "If you would put one or more counters on a permanent or player, put twice that many of each of those kinds of counters on that permanent or player instead")
            return S(new CounterBoostEffect(true, true) { ByYouAnyKind = true });
        // Hardened Scales, Corpsejack Menace, Branching Evolution.
        if ((m = Regex.Match(s0, @"^If one or more \+1/\+1 counters would be put on (?:a creature|a permanent)(?<yours> you control)?, (?<how>twice that many|that many plus one) \+1/\+1 counters are put on (?:it|that creature|that permanent) instead$")).Success)
            return S(new CounterBoostEffect(m.Groups["how"].Value == "twice that many", !m.Groups["yours"].Success));
        // Boon Reflection, Angel of Vitality-likes.
        if ((m = Regex.Match(s0, @"^If you would gain life, you gain (?<how>twice that much life|that much life plus (?<n>\d+)) instead$")).Success)
            return S(new LifeBoostEffect(m.Groups["n"].Success ? 0 : 2, m.Groups["n"].Success ? int.Parse(m.Groups["n"].Value) : 0));

        // ---- Auras that give a bonus and something done by hand ----
        // "Enchanted creature gets +2/+2, has flying, and can't attack you or planeswalkers you control."
        // Assault Suit: "... has haste, can't attack you or planeswalkers you control, and can't be sacrificed."
        if ((m = Regex.Match(s0, @"^(?<who>Enchanted|Equipped) creature gets (?<p>[+-]\d+)/(?<t>[+-]\d+), has (?<kws>[\w ]+?), (?:and )?(?<rest>.+)$")).Success
            && KeywordList(m.Groups["kws"].Value) is { } ak)
        {
            List<Effect> parts = [new AttachedBoostEffect(int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value)), new GrantKeywordEffect(null, false, true, ak)];
            foreach (var part in Regex.Split(m.Groups["rest"].Value, @", (?:and )?"))
                parts.Add(part switch
                {
                    "is goaded" => new GoadedAttachedEffect(), // Ghoulish Impetus
                    "can't attack you or planeswalkers you control" => new CantAttackYouEffect(), // the Vows
                    "can block creatures with shadow as though they didn't have shadow" => new BlocksShadowEffect(true), // Aether Web
                    _ => new ByHandEffect($"{m.Groups["who"].Value} creature {part}."),
                });
            return S([.. parts]);
        }
        if (s0 == "Prevent all combat damage that would be dealt to and dealt by this creature") return S(new PreventCombatDamageSelfEffect());
        if (s0 == "Enchanted creature is goaded") return S(new GoadedAttachedEffect());
        return null;
    }

    /// <summary>Clauses read before the ones in <see cref="Clause"/>; null if none of these.</summary>
    private static Effect? ClauseMore(string s, State st)
    {
        if (FaceDownClause(s, st) is { } faceDown) return faceDown;
        if (ExploreClause(s, st) is { } explore) return explore;
        if (BecomesCopyClause(s, st) is { } becomesCopy) return becomesCopy;
        Match m;
        var self = st.Self;
        int N(string w) => w.Equals("X", StringComparison.OrdinalIgnoreCase) ? -1 : Number(w) ?? 1;

        if (Regex.IsMatch(s, @"^(?:then )?shuffle(?: your library)?$", I)) return new ShuffleEffect();
        // Prepare cards: "this creature becomes prepared", "target creature becomes unprepared", "each creature you control becomes prepared".
        if ((m = Regex.Match(s, @"^(?<who>.+?) becomes? (?<un>un)?prepared$", I)).Success)
            return CardRefOf(m.Groups["who"].Value, st) is { } prep ? new PrepareEffect(prep, m.Groups["un"].Success) : null;
        // Flip cards: "flip this creature", "flip it", "flip Erayo": always the card itself (not "flip a coin").
        if (Regex.IsMatch(s, $@"^flip (?:{self}|it)$", I) && CardRefOf("this creature", st) is { Self: true } flip) return new FlipEffect(flip);
        if (Regex.IsMatch(s, @"^tap (?:enchanted|equipped) creature$", I) && CardRefOf(s[4..], st) is { } tapHost) return new TapEffect(tapHost, true);
        // Myr Battlesphere: "you may tap X untapped Myr you control": any number of them, and X is how many were tapped.
        if ((m = Regex.Match(s, @"^tap X untapped (?<what>[\w -]+?) you control$", I)).Success && CardFilter.Parse(m.Groups["what"].Value) is { Loose: false } txf)
        {
            var slot = st.LastCard = st.Add(new ChoiceSpec(ChoiceKind.Card, $"untapped {m.Groups["what"].Value} to tap", txf, Zone.Battlefield, Whose.You, 0, 99, Untapped: true));
            return new AllEffect([new TapEffect(new CardRef(slot), true), new SetXCountEffect(slot)]);
        }
        // Myr Battlesphere: "this creature gets +X/+0 until end of turn and deals X damage to the player or planeswalker it's attacking".
        if ((m = Regex.Match(s, $@"^(?<a>{self} gets [+-]\w+/[+-]\w+ until end of turn) and (?<b>deals .+)$", I)).Success
            && Clause(m.Groups["a"].Value, st) is { } ga && Clause("it " + m.Groups["b"].Value, st) is { } gb)
            return new AllEffect([ga, gb]);
        // Myr Battlesphere, Hellrider: "deals N damage to the player or planeswalker it's attacking" (or "defending player").
        if ((m = Regex.Match(s, $@"^(?:{self}|it) deals (?<n>\d+|X) damage to (?:the player or planeswalker (?:it's|it is|that creature is) attacking|defending player)$", I)).Success)
        {
            var dn = N(m.Groups["n"].Value);
            return new LifeEffect(Who.Defending, dn < 0 ? -1 : -dn) { PerX = dn < 0, Damage = true };
        }
        // ---- Goad ----
        // "goad each creature target player controls" (Geode Rager), "... that player controls" (Marisi).
        if ((m = Regex.Match(s, @"^goad each creature (?<p>target player|target opponent|that player|defending player) controls$", I)).Success)
            return WhoOf(m.Groups["p"].Value == "defending player" ? "that player" : m.Groups["p"].Value, st) is { } gw ? new GoadEffect(null, gw.Who, gw.Slot) : null;
        // "Goad target creature", "goad all creatures you don't control", "Goad that creature".
        if ((m = Regex.Match(s, @"^goad (?<what>.+)$", I)).Success)
            return CardRefOf(m.Groups["what"].Value, st) is { } gr ? new GoadEffect(gr) : null;
        // Turn to Frog, Polymorphist's Jest, Snakeform ("becomes a green Snake"), Sudden Spoiling ("creatures target player
        // controls lose all abilities and have base power and toughness 0/2": types and colors stay).
        if ((m = Regex.Match(s, @"^until end of turn, (?<who>.+?) loses? all abilities and (?:becomes? an? (?<color>white|blue|black|red|green|colorless) (?<sub>[A-Z]\w*) with|ha(?:s|ve)) base power and toughness (?<p>\d+)/(?<t>\d+)$", I)).Success)
        {
            var who = m.Groups["who"].Value;
            var colorWord = m.Groups["color"].Value.ToLowerInvariant();
            var look = new BecomeFrogEffect(null)
            {
                Colors = colorWord switch { "" => null, "white" => "W", "blue" => "U", "black" => "B", "red" => "R", "green" => "G", _ => "" },
                Subtype = m.Groups["sub"].Success ? m.Groups["sub"].Value : null,
                P = int.Parse(m.Groups["p"].Value), T = int.Parse(m.Groups["t"].Value),
            };
            if (Regex.Match(who, @"^(?:each creature|creatures) (?<p>target (?:player|opponent)) controls$", I) is { Success: true } fp)
                return Target(fp.Groups["p"].Value, st) is { } fps ? look with { PlayerSlot = fps } : null;
            return CardRefOf(who, st) is { } fw ? look with { Card = fw } : null;
        }
        // Rainbow Crow: "this creature becomes the color of your choice until end of turn"; Scuttlemutt: "target creature
        // becomes the color or colors of your choice ..."; Prismatic Lace: for good; Shyft: "(you may) have this creature become ...".
        if ((m = Regex.Match(s, @"^(?:have )?(?<who>.+?) becomes? the (?:color|(?<many>color or colors|colors)) of your choice(?<eot> until end of turn)?$", I)).Success
            && CardRefOf(m.Groups["who"].Value, st) is { } recolored)
            return new BecomeColorEffect(recolored, st.Add(new ChoiceSpec(ChoiceKind.Color, m.Groups["many"].Success ? "one or more colors" : "a color",
                CardFilter.Any, Zone.Battlefield, Whose.You, 1, m.Groups["many"].Success ? 5 : 1)), m.Groups["eot"].Success);
        // Aether Snap.
        if (Regex.IsMatch(s, @"^remove all counters from all permanents$", I)) return new RemoveAllCountersEffect();
        // Vampire Hexmage: "Remove all counters from target permanent".
        if ((m = Regex.Match(s, @"^remove all counters from (?<t>target [\w ]+|it|that creature)$", I)).Success && CardRefOf(m.Groups["t"].Value, st) is { } rac)
            return new RemoveAllCountersEffect { From = rac };
        // Liliana, Dreadhorde General: "Each opponent chooses a permanent they control of each permanent type and sacrifices
        // the rest"; Cataclysm: "Each player chooses from among the permanents they control an artifact, a creature, an
        // enchantment, and a land, then sacrifices the rest"; Mythos of Snapdax: "... from among the nonland permanents ...".
        if ((m = Regex.Match(s, @"^each (?<who>player|opponent) chooses (?:(?<all>a permanent they control of each permanent type)|(?:from among the permanents they control )?an artifact, a creature, an enchantment, and an? (?<last>land|planeswalker)(?<nonland> from among the nonland permanents they control)?),? (?:and|then) sacrifices the rest$", I)).Success)
            return new KeepOneOfEachEffect(m.Groups["who"].Value.Equals("player", StringComparison.OrdinalIgnoreCase) ? Who.EachPlayer : Who.EachOpponent,
                m.Groups["all"].Success ? KeepOneOfEachEffect.PermanentTypes : ["artifact", "creature", "enchantment", m.Groups["last"].Value.ToLowerInvariant()],
                m.Groups["nonland"].Success);
        // Stick Together: "Each player chooses a party from among creatures they control, then sacrifices the rest".
        if ((m = Regex.Match(s, @"^each (?<who>player|opponent) chooses a party from among (?:the )?creatures they control,? (?:and|then) sacrifices the rest$", I)).Success)
            return new KeepPartyEffect(m.Groups["who"].Value.Equals("player", StringComparison.OrdinalIgnoreCase) ? Who.EachPlayer : Who.EachOpponent);
        // Breach the Multiverse: "Then each creature you control becomes a Phyrexian in addition to its other types."
        if ((m = Regex.Match(s, @"^each (?<f>creature|artifact|permanent) you control becomes an? (?<t>[A-Z]\w+) in addition to its other types$", I)).Success)
            return new AddTypesAllEffect(CardFilter.Parse(m.Groups["f"].Value.ToLowerInvariant()), m.Groups["t"].Value);
        // All Is Dust.
        if (Regex.IsMatch(s, @"^each player sacrifices all permanents they control that are one or more colors$", I)) return new SacrificeColoredEffect();
        // Insurrection: "Untap all creatures and gain control of them until end of turn".
        if (Regex.IsMatch(s, @"^untap all creatures and gain control of them until end of turn$", I))
            return new GainControlAllEffect(new CardRef(Group: CardFilter.Parse("creature")));
        // Urza's Ruinous Blast: "Exile all nonland permanents that aren't legendary".
        if ((m = Regex.Match(s, @"^(?<verb>exile|destroy) all (?<what>[\w ]+?) that aren't (?<q>\w+)$", I)).Success
            && CardFilter.Parse($"non{m.Groups["q"].Value} {m.Groups["what"].Value}") is { Loose: false } nq)
            return new DestroyAllEffect(nq, Whose.Any) { Exile = m.Groups["verb"].Value.Equals("exile", StringComparison.OrdinalIgnoreCase) };
        // Fall of the Hammer: "Target creature you control deals damage equal to its power to another target creature".
        // Knockout Maneuver: "Put a +1/+1 counter on target creature you control, then it deals damage equal to its
        // power to target creature an opponent controls"; Archdruid's Charm: "It deals damage ...".
        if ((m = Regex.Match(s, @"^(?<a>target creature you control|it|that creature) deals damage equal to its power to (?<b>(?:another )?target creature(?: or planeswalker)?(?: you don't control| an opponent controls)?)$", I)).Success
            && (m.Groups["a"].Value.StartsWith("target", StringComparison.OrdinalIgnoreCase) ? Target(m.Groups["a"].Value, st) : st.LastCard >= 0 ? st.LastCard : null) is { } bitA
            && Target(m.Groups["b"].Value, st) is { } bitB)
            return new FightEffect(new CardRef(bitA), new CardRef(bitB)) { OneSided = true };
        // The Bears of Littjara: "Each creature with power 4 or greater you control deals damage equal to its power to that
        // permanent"; Moonlight Hunt: "Each creature you control that's a Wolf or a Werewolf ... to that creature"; Bartz
        // and Boko: "each other Bird you control ... to target creature an opponent controls"; Sarkhan the Mad: "target
        // player or planeswalker".
        if ((m = Regex.Match(s, @"^each (?<other>other )?(?<who>(?:(?!\btarget\b).)+?) deals damage equal to its power to (?:(?<that>that (?:creature|permanent|planeswalker))|(?<to>target .+))$", I)).Success
            && (!m.Groups["that"].Success || st.LastCard >= 0)
            && CardRefOf("each " + Regex.Replace(m.Groups["who"].Value, @"^(?<a>.+?) you control (?<b>(?:with|that's) .+)$", "${a} ${b} you control", I), st) is { Group: not null } hitters
            && (m.Groups["that"].Success ? st.LastCard : Target(m.Groups["to"].Value, st)) is { } hit)
            return new EachHitsEffect(hitters, new CardRef(hit), m.Groups["other"].Success);
        if (Regex.IsMatch(s, @"^you win the game$", I)) return new WinEffect();
        // Bow of Nylea: "Put up to four target cards from your graveyard on the bottom of your library in any order".
        if ((m = Regex.Match(s, @"^put (?<what>(?:up to \w+ )?target [\w ]*?cards?) from your graveyard on (?:the )?(?<end>bottom|top) of your library(?: in any order)?$", I)).Success
            && Target(m.Groups["what"].Value + " from your graveyard", st) is { } gbt)
            return new MoveEffect(new CardRef(gbt), Zone.Library) { Bottom = m.Groups["end"].Value == "bottom" };
        // Vigor: "When Vigor is put into a graveyard from anywhere, shuffle it into its owner's library".
        if (st.LastCard < 0 && !st.EventCard && Regex.IsMatch(s, @"^shuffle it into its owner's library$", I)) return new ShuffleSelfIntoLibraryEffect();
        // Family's Favor: "until end of turn, it gains "Whenever this creature deals combat damage to a player, ..."".
        if ((m = Regex.Match(s, @"^(?:until end of turn, )?(?<who>it|that creature|target creature(?: you control)?) gains ""(?<inner>(?:When|Whenever|At) [^""]+)""(?: until end of turn)?$", I)).Success
            && Triggered(m.Groups["inner"].Value, AnySelf) is { Supported: true, Choices: [] } gained && CardRefOf(m.Groups["who"].Value, st) is { } gwho)
            return new GainAbilityEffect(gwho, gained);
        // Vivien: "When you next cast a creature spell this turn, search your library for a creature card with lesser mana
        // value, put it onto the battlefield, then shuffle".
        if ((m = Regex.Match(s, @"^when you next cast an? (?<f>[\w ]+?) spell this turn, search your library for an? \k<f> card with lesser mana value, put it onto the battlefield, then shuffle$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } ncf)
            return new NextCastSearchEffect(ncf);
        // Vivien: "Put your choice of a vigilance counter, a reach counter, or a trample counter on it".
        if ((m = Regex.Match(s, @"^put your choice of (?<list>an? \S+ counter(?:, an? \S+ counter)*,? or an? \S+ counter) on (?<who>it|that creature|target creature(?: you control)?)$", I)).Success
            && (m.Groups["who"].Value != "it" ? CardRefOf(m.Groups["who"].Value, st) : st.LastCard >= 0 ? new CardRef(st.LastCard) : new CardRef { Created = true }) is { } ccw)
        {
            var kinds = Regex.Matches(m.Groups["list"].Value, @"an? (\S+) counter").Select(k => k.Groups[1].Value).ToArray();
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Mode, "which counter", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1) { Labels = kinds.Select(k => $"{k} counter").ToArray() });
            return new ChosenCounterEffect(ccw, kinds, slot);
        }
        // Family's Favor: "remove a shield counter from it. If you do, draw a card." (nothing more without one).
        if ((m = Regex.Match(s, $@"^remove an? (?<kind>\S+) counter from (?:it|{self})$", I)).Success && st.LastCard < 0 && !st.EventCard)
            return new RemoveSelfCounterEffect(m.Groups["kind"].Value);
        // Kodama of the East Tree: "put a permanent card with equal or lesser mana value from your hand onto the battlefield".
        if (st.EventCard && (m = Regex.Match(s, @"^put an? (?<f>[\w ]+?) card with equal or lesser mana value from your hand onto the battlefield$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } lmf)
            return new PutFromHandUpToEventMvEffect(lmf);
        // The Ozolith: "put those counters on The Ozolith" (the ones the creature that left had).
        if (st.EventCard && Regex.IsMatch(s, $@"^put those counters on {self}$", I)) return new EventCountersToSelfEffect();
        // "move all counters from The Ozolith onto target creature".
        if ((m = Regex.Match(s, $@"^move all counters from {self} onto (?<t>.+)$", I)).Success && CardRefOf(m.Groups["t"].Value, st) is { } mto)
            return new MoveAllCountersEffect(mto);
        // "Each other player sacrifices a creature": from the ability's controller, the other players are the opponents.
        if (Regex.IsMatch(s, @"^each other player ", I)) return Clause("each opponent " + s["each other player ".Length..], st);
        // Abilities used from the graveyard: "Return this card from your graveyard to your hand / the battlefield (tapped)".
        if ((m = Regex.Match(s, $@"^return (?:this card|{self}) from your graveyard to (?<to>your hand|the battlefield)(?<t> tapped)?$", I)).Success)
            return m.Groups["to"].Value == "your hand" ? new ReturnSelfToHandEffect() : m.Groups["t"].Success ? new AllEffect([new ReturnSelfEffect(), new TapEffect(new CardRef(Self: true), true)]) : new ReturnSelfEffect();
        // "Target creature can't block this turn".
        if ((m = Regex.Match(s, @"^(?<who>.+?) can't block this turn$", I)).Success && CardRefOf(m.Groups["who"].Value, st) is { } cb)
            return new CantBlockTurnEffect(cb);
        // The card that set off a trigger: "you may exile it", "return it to its owner's hand".
        if (st.LastCard < 0 && st.EventCard && (m = Regex.Match(s, @"^(?<v>exile|destroy|sacrifice) (?:it|that creature|that card)$", I)).Success)
            return m.Groups["v"].Value.ToLowerInvariant() switch
            {
                "exile" => new MoveEffect(new CardRef(Event: true) { Died = st.EventDied }, Zone.Exile),
                "destroy" => new MoveEffect(new CardRef(Event: true), Zone.Graveyard, Destroy: true),
                _ => new SacrificeEffect(new CardRef(Event: true)),
            };
        if (st.LastCard < 0 && (m = Regex.Match(s, @"^return (?:it|that creature) to its owner's hand$", I)).Success)
            return new MoveEffect(st.EventCard ? new CardRef(Event: true) : new CardRef(Self: true), Zone.Hand);
        if ((m = Regex.Match(s, @"^that player sacrifices (?<n>a|an|one|two) (?<what>.+?) of their choice$", I)).Success && WhoOf("that player", st) is { } spw)
            return new SacrificeEachEffect(spw.Who, Number(m.Groups["n"].Value) ?? 1, CardFilter.Parse(m.Groups["what"].Value), m.Groups["what"].Value, spw.Slot);
        if (Regex.IsMatch(s, @"^proliferate$", I))
            return new ProliferateEffect(st.Add(new ChoiceSpec(ChoiceKind.Card, "permanents and players to proliferate", CardFilter.Any, Zone.Battlefield, Whose.Any, 0, 99) { WithCounters = true, PlayersWithCounters = true }));
        if ((m = Regex.Match(s, @"^bolster (?<n>\d+|X)$", I)).Success) return new BolsterEffect(N(m.Groups["n"].Value));
        if ((m = Regex.Match(s, @"^monstrosity (?<n>\d+|X)$", I)).Success) return new MonstrosityEffect(N(m.Groups["n"].Value));
        if (InfectClause(s, st) is { } infect) return infect;
        if ((m = Regex.Match(s, @"^you get (?<n>an?|one|two|three) (?<k>\w+) counters?$", I)).Success) return new PlayerCounterEffect(m.Groups["k"].Value, N(m.Groups["n"].Value));
        if ((m = Regex.Match(s, @"^(?<v>gain|lose) (?<n>\d+) life$", I)).Success)
        {
            var n = int.Parse(m.Groups["n"].Value);
            return new LifeEffect(Who.You, m.Groups["v"].Value.Equals("gain", StringComparison.OrdinalIgnoreCase) ? n : -n);
        }
        if ((m = Regex.Match(s, @"^play (?<n>an|two) additional lands? this turn$", I)).Success) return new ExtraLandTurnEffect(N(m.Groups["n"].Value));

        // ---- Lands and artifacts that become creatures ----
        if ((m = Regex.Match(s, $@"^(?<eot>until end of turn, )?(?<who>{self}|it|target land(?: you control)?|up to one target land you control) becomes an? (?:legendary )?(?<p>\d+)/(?<t>\d+) (?:(?<desc>[\w ]+?) )?creature(?<all> with all creature types)?(?: with (?<kws>[\w ,]+?))?(?: that's still an? \w+| in addition to its other types)?(?<eot2> until end of turn)?$", I)).Success
            && (m.Groups["who"].Value != "it" || st.LastCard >= 0))
        {
            // Ride the Shoopuf, Nissa's +1: no "until end of turn": for good.
            var forever = !m.Groups["eot"].Success && !m.Groups["eot2"].Success;
            string[] kws = [];
            if (m.Groups["kws"].Success && KeywordList(m.Groups["kws"].Value) is not { } k) return null;
            else if (m.Groups["kws"].Success) kws = KeywordList(m.Groups["kws"].Value)!;
            // Mutavault: "with all creature types".
            if (m.Groups["all"].Success) kws = [.. kws, "changeling"];
            var types = string.Join(" ", m.Groups["desc"].Value.Split(' ').Where(w => w.Length > 0 && char.IsUpper(w[0])));
            return CardRefOf(m.Groups["who"].Value, st) is { } who
                ? new AnimateEffect(who, int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value), types, kws) { Forever = forever } : null;
        }
        if (Regex.IsMatch(s, @"^(?:it's|they're) still (?:an? )?(?:land|artifact|enchantment)s?$", I)) return new NothingEffect();

        // ---- Copies, wheels, mass bounce ----
        if ((m = Regex.Match(s, @"^create (?<n>a|two|three) tokens? that(?:'s| are) (?:a )?cop(?:y|ies) of (?<what>[^""]+?)(?:,? except (?<ex>.+))?$", I)).Success
            && (m.Groups["ex"].Success || !Regex.IsMatch(m.Groups["what"].Value, $"^{self}$", I))
            && (m.Groups["ex"].Success ? CopyExceptions(m.Groups["ex"].Value) : []) is { } cex && CardRefOf(m.Groups["what"].Value, st) is { } cpy)
        {
            st.LastMade = true; // "It gains haste": the token
            return new CopyTokenEffect(cpy, N(m.Groups["n"].Value)) { Except = cex };
        }
        if ((m = Regex.Match(s, @"^(?<who>each player|you|target player|each opponent) discards? (?:their|your) hand$", I)).Success && WhoOf(m.Groups["who"].Value, st) is { } dw)
        {
            st.Subject = m.Groups["who"].Value;
            return new DiscardHandEffect(dw.Who, dw.Slot);
        }
        if ((m = Regex.Match(s, @"^return all (?<f>[\w ,-]+?)(?: (?<ctl>you don't control|your opponents control|you control))? to (?:their owners'|its owner's) hands?$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } bf)
            return new BounceAllEffect(bf, m.Groups["ctl"].Value switch { "you control" => Whose.You, "" => Whose.Any, _ => Whose.Opponents });
        // Terminus, Hallowed Burial.
        if ((m = Regex.Match(s, @"^put all (?<f>[\w ,-]+?)(?: (?<ctl>you don't control|your opponents control|you control))? on the bottom of their owners' libraries$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } tf)
            return new TuckAllEffect(tf, m.Groups["ctl"].Value switch { "you control" => Whose.You, "" => Whose.Any, _ => Whose.Opponents });
        if ((m = Regex.Match(s, @"^destroy each (?<rest>.+)$", I)).Success) return Clause("destroy all " + m.Groups["rest"].Value, st);
        if ((m = Regex.Match(s, @"^(?<v>tap|untap) (?<what>(?:all|each) .+)$", I)).Success && CardRefOf(m.Groups["what"].Value, st) is { Group: not null } tg)
            return new TapEffect(tg, m.Groups["v"].Value.Equals("tap", StringComparison.OrdinalIgnoreCase));
        if ((m = Regex.Match(s, @"^put (?<what>.+?) from (?<gy>your|a|an opponent's) graveyard onto the battlefield(?<t> tapped)?(?: under your control)?$", I)).Success)
            return Clause($"return {m.Groups["what"].Value} from {m.Groups["gy"].Value} graveyard to the battlefield{m.Groups["t"].Value} under your control", st);
        // "put a land card from your hand onto the battlefield (tapped)".
        if ((m = Regex.Match(s, @"^put (?<n>an?|up to \w+) (?<f>[\w ,-]+?) cards? from your hand onto the battlefield(?<t> tapped)?$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } hf)
        {
            var max = m.Groups["n"].Value.StartsWith("up to") ? Number(m.Groups["n"].Value[6..]) ?? 1 : 1;
            var slot = st.LastCard = st.Add(new ChoiceSpec(ChoiceKind.Card, $"{m.Groups["f"].Value} card from your hand", hf, Zone.Hand, Whose.You, 0, max));
            return new MoveEffect(new CardRef(slot), Zone.Battlefield, m.Groups["t"].Success, ToController: true);
        }
        if ((m = Regex.Match(s, @"^double the number of (?<k>\S+) counters on (?<who>.+)$", I)).Success && CardRefOf(m.Groups["who"].Value, st) is { } dcr)
            return new DoubleCountersEffect(dcr, m.Groups["k"].Value);
        if ((m = Regex.Match(s, @"^double the power (?<t>and toughness )?of (?<who>.+?) until end of turn$", I)).Success && CardRefOf(m.Groups["who"].Value, st) is { } dpr)
            return new DoublePowerEffect(dpr) { Toughness = m.Groups["t"].Success };
        // Fight: "Target creature you control fights target creature you don't control", "it fights up to one target creature".
        if ((m = Regex.Match(s, @"^(?<a>.+?) fights? (?<b>(?:another |up to one )?target .+|it|that creature)$", I)).Success
            && CardRefOf(m.Groups["a"].Value, st) is { } fa && CardRefOf(m.Groups["b"].Value, st) is { } fb)
            return new FightEffect(fa, fb);

        // ---- Players ----
        if (Regex.IsMatch(s, @"^choose an opponent$", I))
            return new ChosenEffect(st.LastPlayer = st.Add(new ChoiceSpec(ChoiceKind.Player, "an opponent", CardFilter.Any, Zone.Battlefield, Whose.Opponents, 1, 1)));
        // "Counter target spell you don't control", "... with mana value 4 or greater": the caster picks the spell.
        if ((m = Regex.Match(s, @"^counter target (?:(?<f>[\w ,]+?) )?spell(?: you don't control| with mana value \d+ or (?:less|greater)| that targets [\w ]+)$", I)).Success)
        {
            var sf = m.Groups["f"].Success ? CardFilter.Parse(m.Groups["f"].Value) : CardFilter.Any;
            var slot = st.LastCard = st.Add(new ChoiceSpec(ChoiceKind.Spell, s[8..], sf with { Loose = true }, Zone.Graveyard, Whose.Any, 1, 1));
            return new CounterSpellEffect(slot);
        }

        // ---- Keywords that last ("It gains haste", "Those tokens gain haste") ----
        if ((m = Regex.Match(s, @"^(?<who>it|that creature|they|those creatures|those tokens|the tokens?|that token|each of them) gains? (?<kw>[\w ,]+)$", I)).Success
            && KeywordList(m.Groups["kw"].Value) is { } gk)
        {
            var who = m.Groups["who"].Value.ToLowerInvariant();
            CardRef? r = who is "those tokens" or "the token" or "the tokens" or "that token" ? new CardRef { Created = true }
                : who is "it" or "that creature" ? CardRefOf("it", st)
                : st.LastCard >= 0 ? new CardRef(st.LastCard) : new CardRef { Created = true };
            return r is { } rr ? new GainKeywordsEffect(rr, gk) : null;
        }
        return null;
    }

    /// <summary>"deals 3 damage to each creature without flying and each player", "... to each opponent and each creature they control".</summary>
    private static Effect? DamageGroup(int n, string to, State st)
    {
        var list = new List<Effect>();
        var px = n < 0;
        foreach (var part in Regex.Split(to, @",? and (?=each )", I))
        {
            Match m;
            switch (part.ToLowerInvariant())
            {
                case "each player": list.Add(new LifeEffect(Who.EachPlayer, px ? -1 : -n) { PerX = px, Damage = true }); continue;
                case "each opponent": list.Add(new LifeEffect(Who.EachOpponent, px ? -1 : -n) { PerX = px, Damage = true }); continue;
                case "you": list.Add(new LifeEffect(Who.You, px ? -1 : -n) { PerX = px, Damage = true }); continue;
            }
            if ((m = Regex.Match(part, @"^each (?<f>(?:creature|planeswalker|creature and planeswalker)[\w ]*?)(?: (?<ctl>you don't control|your opponents control|an opponent controls|you control|they control))?$", I)).Success
                && CardFilter.Parse(m.Groups["f"].Value.Replace(" and ", " or ")) is { Loose: false } f)
            {
                var whose = m.Groups["ctl"].Value switch { "" => Whose.Any, "you control" => Whose.You, _ => Whose.Opponents };
                list.Add(new DamageEffect(n, new CardRef(Group: f, GroupWhose: whose)));
                continue;
            }
            return null;
        }
        return list.Count == 1 ? list[0] : new AllEffect(list.ToArray());
    }

    /// <summary>A modal spell whose modes aren't all targeted: the modes picked (<paramref name="min"/> to
    /// <paramref name="max"/>), then each picked one's targets.</summary>
    /// <param name="copies">The Confluences: each mode can be picked this many times, each time with its own targets.</param>
    /// <param name="oneUnlessCommander">Drown in Dreams: <paramref name="max"/> only for a player controlling a commander.</param>
    private static Ability ModalSpellModes(string text, int min, int max, List<string> modes, string self, int copies = 1, bool oneUnlessCommander = false)
    {
        var labels = modes.Select(md => Regex.Replace(md, @"^[^—]{1,40} — ", "").TrimEnd('.')).ToArray();
        var prompt = max == 1 ? "one mode" : oneUnlessCommander ? "one mode (both if you control a commander)" : $"{(min == max ? max.ToString() : $"{min} to {max}")} modes";
        List<ChoiceSpec> choices = [new ChoiceSpec(ChoiceKind.Mode, prompt, CardFilter.Any, Zone.Battlefield, Whose.You, min, Math.Min(max, labels.Length * copies))
            { Labels = labels, Repeat = copies > 1, OneUnlessCommander = oneUnlessCommander }];
        var modeEffects = new List<Effect[]>();
        for (var k = 0; k < copies; k++)
        for (var mi = 0; mi < labels.Length; mi++)
        {
            var at = choices.Count;
            var (e, all, ok, _, x) = Effects(labels[mi], self, at, choices);
            if (!ok || e.Any(ef => ef is ByHandEffect)) return Reminder(AbilityKind.Spell, text);
            choices = all.Select((c, i) => i >= at ? c with { Min = 0, ForMode = mi + 1, ForCopy = k } : c).ToList();
            modeEffects.Add(x is { FromCost: false, FromEvent: false } && e is not [RecountXEffect, ..] ? [new RecountXEffect(x), .. e] : e);
        }
        return new Ability(AbilityKind.Spell, text, [new ModesEffect(0, modeEffects.ToArray()) { PerCopy = copies > 1 ? labels.Length : 0 }], true, choices.ToArray());
    }

    /// <summary>Sentences <paramref name="at"/>.. read together (three, then two, then one); null if none of these.</summary>
    private static (Effect[] Effects, int Used, bool May)? Chunk(List<string> sents, int at, State st)
    {
        for (var k = Math.Min(3, sents.Count - at); k >= 1; k--)
        {
            var text = string.Join(" ", sents.Skip(at).Take(k).Select(x => x.Trim())).Trim().TrimEnd('.');
            text = Regex.Replace(text, @"^(?:Then|If you do,|When you do,) ", "", I);
            var may = Regex.IsMatch(text, @"^you may ", I);
            if (may) text = text[8..];
            var before = st.Choices.Count;
            if ((FaceDownChunk(text, st) ?? ForetellChunk(text, st) ?? ExileInsteadChunk(text) ?? PilesChunk(text, st) ?? EachChosenGainsChunk(text, st) ?? ChainCopyChunk(text, st) ?? ChunkText(text, st)) is { } e) return (e, k, may);
            st.Choices.RemoveRange(before, st.Choices.Count - before);
        }
        return null;
    }

    private static readonly string Rest = @"(?:put )?(?:the rest|the other|all other cards revealed this way|the rest of the revealed cards) (?<rest>on the bottom of your library(?: in (?:a random|any) order)?|into your graveyard|into your hand)";

    private static Effect[]? ChunkText(string t, State st)
    {
        Match m;
        Zone RestZone(string r) => r.StartsWith("into your graveyard") ? Zone.Graveyard : r.StartsWith("into your hand") ? Zone.Hand : Zone.Library;
        // Breach the Multiverse, Ghouls' Night Out: "For each player, choose a creature or planeswalker card in that player's
        // graveyard. Put those cards onto the battlefield under your control."
        if ((m = Regex.Match(t, @"^for each player, choose (?<up>up to one )?(?:target )?an? (?<f>[\w ]+?) card in that player's graveyard\. put those cards onto the battlefield under your control$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } gpf)
            return [new GraveyardPerPlayerEffect(gpf, m.Groups["up"].Success)];
        // "Look at the top five cards of your library. You may reveal a creature card from among them and put it into
        // your hand. Put the rest on the bottom of your library in a random order."
        if ((m = Regex.Match(t, @"^(?:look at|reveal) the top (?<n>\w+) cards of your library\. (?:you may )?(?:reveal )?(?:put )?(?<k>an?|one|up to (?:one|two|three|four)|any number of) (?<f>[\w ,/+-]+?) cards?(?<w> with [\w ]+?)? from among (?:them|those cards)(?: and put (?:it|them|that card|those cards|the revealed cards))? (?<to>into your hand|onto the battlefield)(?<t> tapped)?(?:\.? (?:then )?| and )" + Rest + "$", I)).Success
            && Number(m.Groups["n"].Value) is { } n and > 0 && CardFilter.Parse(m.Groups["f"].Value + m.Groups["w"].Value) is { } f && (!f.Loose || f.Stat != null))
        {
            var kw = m.Groups["k"].Value.ToLowerInvariant();
            var max = kw.StartsWith("up to") ? Number(kw[6..]) ?? 1 : kw == "any number of" ? n : 1;
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Top, $"{m.Groups["k"].Value} {m.Groups["f"].Value}{m.Groups["w"].Value} card{(max > 1 ? "s" : "")}", f with { Loose = false },
                Zone.Library, Whose.You, 0, max, Look: n));
            return [new LookPutEffect(n, slot, m.Groups["to"].Value.EndsWith("hand") ? Zone.Hand : Zone.Battlefield, m.Groups["t"].Success) { RestTo = RestZone(m.Groups["rest"].Value) }];
        }
        if ((m = Regex.Match(t, @"^tap or untap (?<what>target [\w ]+)$", I)).Success && Target(m.Groups["what"].Value, st) is { } tu)
            return [new ToggleTapEffect(new CardRef(tu))];
        // Brainstorm.
        if ((m = Regex.Match(t, @"^draw (?<d>\w+) cards, then put (?<n>\w+) cards from your hand on top of your library in any order$", I)).Success
            && Number(m.Groups["d"].Value) is { } bd && Number(m.Groups["n"].Value) is { } bn)
            return [new DrawEffect(Who.You, bd), new HandToTopEffect(bn)];
        if (Regex.IsMatch(t, @"^each other player discards a card\. You draw a card for each card discarded this way$", I)) return [new SyphonMindEffect()];
        if (Regex.IsMatch(t, @"^each player discards their hand, then draws cards equal to the greatest number of cards a player discarded this way$", I)) return [new WindfallEffect()];
        // Rite of Replication.
        if ((m = Regex.Match(t, @"^create a token that's a copy of (?<what>target [\w ]+?)\. If this spell was kicked, create (?<n>\w+) of those tokens instead$", I)).Success
            && Number(m.Groups["n"].Value) is { } rk && Target(m.Groups["what"].Value, st) is { } rw)
            return [new CopyTokenEffect(new CardRef(rw)) { KickedN = rk }];
        // Curse of Disturbance, Curse of Bounty: "... Each opponent attacking that player does the same."
        if ((m = Regex.Match(t, @"^(?<a>[^.]+)\. Each opponent attacking that player (?:does the same|untaps all nonland permanents they control)$", I)).Success
            && Sentence(m.Groups["a"].Value, st) is { Count: > 0 } same && same.All(e => e is not ByHandEffect))
            return [.. same, new AttackerTooEffect([.. same])];
        // Chaos Warp, Oblation.
        if ((m = Regex.Match(t, @"^the owner of (?<what>target [\w ]+?) shuffles it into their library(?<rest>, then reveals the top card of their library\. If it's a permanent card, they put it onto the battlefield|, then draws two cards)?$", I)).Success
            && Target(m.Groups["what"].Value, st) is { } sw)
            return [new ShuffleIntoLibraryEffect(new CardRef(sw), m.Groups["rest"].Value.Contains("reveals"), m.Groups["rest"].Value.Contains("draws") ? 2 : 0)];
        // Mulch: "Reveal the top four cards of your library. Put all land cards revealed this way into your hand and the rest into your graveyard."
        if ((m = Regex.Match(t, @"^reveal the top (?<n>\w+) cards of your library\. Put all (?<f>[\w ]+?) cards revealed this way into your hand and the rest into your graveyard$", I)).Success
            && Number(m.Groups["n"].Value) is { } mn and > 0 && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } mf)
            return [new RevealTopSplitEffect(mn, mf, Zone.Hand, Zone.Graveyard)];
        // Telling Time: "Look at the top three cards of your library. Put one of those cards into your hand, one on top of
        // your library, and one on the bottom of your library."
        if (Regex.IsMatch(t, @"^look at the top three cards of your library\. Put one of (?:them|those cards) into your hand, one on top of your library, and one on the bottom of your library$", I))
        {
            var hand = st.Add(new ChoiceSpec(ChoiceKind.Top, "a card to put into your hand", CardFilter.Any, Zone.Library, Whose.You, 1, 1, Look: 3));
            var bottom = st.Add(new ChoiceSpec(ChoiceKind.Top, "a card to put on the bottom (the other stays on top)", CardFilter.Any, Zone.Library, Whose.You, 0, 1, Look: 3));
            return [new HandTopBottomEffect(hand, bottom)];
        }
        // "Look at the top three cards of your library. Put one of them into your hand and the rest into your graveyard."
        if ((m = Regex.Match(t, @"^(?:look at|reveal) the top (?<n>\w+) cards of your library\. Put (?<k>one|two) of (?:them|those cards) into your hand and " + Rest + "$", I)).Success
            && Number(m.Groups["n"].Value) is { } ln and > 0 && Number(m.Groups["k"].Value) is { } lk)
        {
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Top, lk == 1 ? "a card to put into your hand" : $"{lk} cards to put into your hand", CardFilter.Any, Zone.Library, Whose.You, lk, lk, Look: ln));
            return [new LookPutEffect(ln, slot, Zone.Hand, false) { RestTo = RestZone(m.Groups["rest"].Value) }];
        }
        // "Reveal cards from the top of your library until you reveal a creature card. Put that card onto the battlefield
        // and the rest on the bottom of your library in a random order."
        if ((m = Regex.Match(t, @"^reveal cards from the top of your library until you reveal an? (?<f>[\w ,-]+?) card\. Put that card (?<to>onto the battlefield|into your hand) and " + Rest + "$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } rf)
            return [new RevealUntilEffect(rf, m.Groups["to"].Value.EndsWith("hand") ? Zone.Hand : Zone.Battlefield, RestZone(m.Groups["rest"].Value))];
        // Open the Way, The Ring Goes South, Kindred Summons: "... until you reveal X land cards(, where X is ...). Put those
        // land cards onto the battlefield tapped and the rest on the bottom of your library in a random order", "... until you
        // reveal X creature cards of the chosen type, where X is the number of creatures you control of that type. Put those
        // cards onto the battlefield, then shuffle the rest of the revealed cards into your library".
        if ((m = Regex.Match(t, @"^reveal cards from the top of your library until you reveal X (?<f>[\w ,-]+?) cards(?<of> of the chosen type)?(?:, where X is (?:the number of (?<per>[\w -]+?) you control of that type|(?<x>[^.]+)))?\. "
                + @"Put those (?:[\w ,-]+? )?cards onto the battlefield(?<tap> tapped)?(?: and|, then) (?:(?<shuffle>shuffle the rest(?: of the revealed cards)? into your library)|" + Rest + ")$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } xrf
            && (!m.Groups["of"].Success && !m.Groups["per"].Success || m.Groups["of"].Success && st.ChosenType >= 0))
        {
            var many = new RevealUntilManyEffect(xrf, m.Groups["tap"].Success, RestZone(m.Groups["rest"].Value))
            {
                Shuffle = m.Groups["shuffle"].Success,
                OfType = m.Groups["of"].Success ? new OfChosenType(st.ChosenType, false) : null,
            };
            if (m.Groups["per"].Success)
                return CardFilter.Parse(m.Groups["per"].Value) is { Loose: false } per ? [many with { PerOfType = per }] : null;
            if (!m.Groups["x"].Success) return [many];
            return XOf(m.Groups["x"].Value) is { FromCost: false, FromEvent: false } xc ? [new RecountXEffect(xc), many] : null;
        }
        // Treasure Hunt: "... until you reveal a nonland card, then put all cards revealed this way into your hand."
        if ((m = Regex.Match(t, @"^reveal cards from the top of your library until you reveal an? (?<f>[\w ,-]+?) card, then put all cards revealed this way into your hand$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } tf)
            return [new RevealUntilEffect(tf, Zone.Hand, Zone.Hand)];
        // Augury Adept, Yuriko: "reveal the top card of your library and put that card into your hand. You gain life equal to its mana value."
        if ((m = Regex.Match(t, @"^reveal the top card of your library and put (?:that card|it) into your hand(?:\. (?<who>you|each opponent) (?<v>gains?|loses?) life equal to (?:its|that card's) mana value)?$", I)).Success)
        {
            if (!m.Groups["who"].Success) return [new RevealTopToHandEffect()];
            var lose = m.Groups["v"].Value.StartsWith("lose", StringComparison.OrdinalIgnoreCase);
            return [new RevealTopToHandEffect(), new LifeEffect(m.Groups["who"].Value.Equals("you", StringComparison.OrdinalIgnoreCase) ? Who.You : Who.EachOpponent, lose ? -1 : 1) { PerX = true }];
        }
        // Risen Reef: "look at the top card of your library. If it's a land card, you may put it onto the battlefield
        // tapped. If you don't put the card onto the battlefield, put it into your hand."
        if ((m = Regex.Match(t, @"^(?:look at|reveal) the top card of your library\. If it's an? (?<f>[\w ]+?) card, (?:you may )?put it (?<a>onto the battlefield|into your hand)(?<ta> tapped)?\. (?:If you don't put the card onto the battlefield|Otherwise), put (?:it|that card) (?<b>into your hand|into your graveyard)$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } sf)
            return [new RevealTopSortEffect(sf, m.Groups["a"].Value.EndsWith("hand") ? Zone.Hand : Zone.Battlefield, m.Groups["ta"].Success,
                m.Groups["b"].Value.EndsWith("hand") ? Zone.Hand : Zone.Graveyard)];
        return null;
    }

    /// <summary>A trigger's "if ..." about the game as it is; null if not one of these.</summary>
    private static StateCond? StateCondOf(string c, string self)
    {
        Match m;
        if ((m = Regex.Match(c, @"^you control (?<n>\w+) or more (?<f>[\w ,+/-]+?)$")).Success && Number(m.Groups["n"].Value) is { } n && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } f)
            return new StateCond("control", n, f);
        if ((m = Regex.Match(c, @"^you control (?:an?|(?<other>another)) (?<f>[\w ,+/-]+?)$")).Success && CardFilter.Parse(m.Groups["f"].Value) is var f1 && (!f1.Loose || f1.Stat != null))
            return new StateCond("control", 1, f1 with { Loose = false }, Other: m.Groups["other"].Success);
        if ((m = Regex.Match(c, @"^you control no (?<f>[\w ,+/-]+?)$")).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } f0)
            return new StateCond("controlNone", 0, f0);
        if ((m = Regex.Match(c, @"^you have (?<n>\d+) or more life$")).Success) return new StateCond("life", int.Parse(m.Groups["n"].Value));
        if (Regex.IsMatch(c, $"^{self} is tapped$")) return new StateCond("tapped");
        if (Regex.IsMatch(c, @"^you have no cards in (?:your )?hand$")) return new StateCond("handEmpty");
        if (Regex.IsMatch(c, @"^you cast it from your hand$")) return new StateCond("castFromHand");
        if ((m = Regex.Match(c, OpponentPoisoned)).Success) return new StateCond("opponentPoison", m.Groups["n"].Success ? Number(m.Groups["n"].Value) ?? 1 : 1);
        if (c == "defending player is poisoned") return new StateCond("defendingPoison", 1);
        if (c == "this spell was foretold") return new StateCond("foretold");
        if (c == "this spell was cast from exile") return new StateCond("castFromExile");
        if ((m = Regex.Match(c, @"^you gained (?:(?<n>\d+) or more )?life this turn$")).Success) return new StateCond("gainedLife", m.Groups["n"].Success ? int.Parse(m.Groups["n"].Value) : 1);
        if ((m = Regex.Match(c, @"^you have exactly (?<n>\w+) cards in your hand$")).Success && Number(m.Groups["n"].Value) is { } hx) return new StateCond("handExactly", hx);
        if ((m = Regex.Match(c, @"^you have (?<n>\w+) or more cards in (?:your )?hand$")).Success && Number(m.Groups["n"].Value) is { } hl) return new StateCond("handAtLeast", hl);
        if ((m = Regex.Match(c, $@"^(?:there are (?<n>\w+) or more (?<k>\S+) counters on {self}|{self} has (?<n>\w+) or more (?<k>\S+) counters on it)$")).Success && Number(m.Groups["n"].Value) is { } cn)
            return new StateCond("selfCounters", cn, Counter: m.Groups["k"].Value);
        if (Regex.IsMatch(c, $@"^{self} is untapped$")) return new StateCond("untapped");
        // The Ozolith: "if The Ozolith has counters on it".
        if (Regex.IsMatch(c, $@"^(?:{self} has counters on it|there are counters on {self})$")) return new StateCond("selfCounters", 1, Counter: "*");
        if ((m = Regex.Match(c, @"^an opponent controls more (?<f>[\w ]+?) than you$")).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } of)
            return new StateCond("opponentMore", 0, of);
        // "there are three or more artifact and/or creature cards in your graveyard".
        if ((m = Regex.Match(c, @"^there are (?<n>\w+) or more (?:(?<f>[\w /,]+?) )?cards in your graveyard$")).Success && Number(m.Groups["n"].Value) is { } gn
            && (m.Groups["f"].Success ? CardFilter.Parse(m.Groups["f"].Value) : CardFilter.Any) is { Loose: false } ggf)
            return new StateCond("graveyard", gn, m.Groups["f"].Success ? ggf : null);
        if (c == "an opponent has more cards in hand than you") return new StateCond("opponentMoreHand");
        if ((m = Regex.Match(c, @"^a player has (?<n>\w+) or fewer cards in hand$")).Success && Number(m.Groups["n"].Value) is { } hn) return new StateCond("anyHandAtMost", hn);
        // Sarcophagus, Ship of the Dead: a Spacecraft not stationed enough yet.
        if (Regex.IsMatch(c, $@"^{self} isn't a creature$")) return new StateCond("notCreature");
        if (Regex.IsMatch(c, $@"^{self} isn't prepared$")) return new StateCond("unprepared");
        // Arahbo, Edgar Markov: "if ... is in the command zone or on the battlefield": it is, when on the battlefield.
        if (Regex.IsMatch(c, $@"^{self} is in the command zone or on the battlefield$")) return new StateCond("always");
        return null;
    }

    /// <summary>Triggers read before <see cref="Composed"/>; null if none of these.</summary>
    private static TriggerSpec? TriggerMore(string when, string self)
    {
        Match m;
        if (InfectTrigger(when, self) is { } infect) return infect;
        if (Regex.IsMatch(when, $@"^When(?:ever)? (?:{self}'s cumulative upkeep is paid|you pay {self}'s cumulative upkeep)$")) return new(TriggerEvent.UpkeepPaid, true);
        if (Regex.IsMatch(when, $@"^When(?:ever)? {self}'s echo cost is paid$")) return new(TriggerEvent.EchoPaid, true);
        if (Regex.IsMatch(when, $@"^When(?:ever)? a player doesn't pay {self}'s cumulative upkeep$")) return new(TriggerEvent.UpkeepUnpaid, true);
        if ((m = Regex.Match(when, $@"^When the last (?<k>\S+) counter is removed from {self}$")).Success)
            return new(TriggerEvent.LastCounterRemoved, true) { CounterKind = m.Groups["k"].Value };
        if ((m = Regex.Match(when, @"^Whenever you (?<r>win|lose) a coin flip$")).Success) return new(m.Groups["r"].Value == "win" ? TriggerEvent.CoinWon : TriggerEvent.CoinLost, true);
        // "Whenever you cast a spell from your graveyard", "Whenever you cast an instant or sorcery spell from your hand".
        if ((m = Regex.Match(when, @"^Whenever (?<who>you|an opponent|a player) casts? (?:a|an) (?:(?<f>.+?) )?spell(?<mv> with mana value \d+ or (?:less|greater))? from (?:your|their) (?<z>graveyard|hand)$")).Success
            && (m.Groups["f"].Success || m.Groups["mv"].Success ? CardFilter.Parse(m.Groups["f"].Value + m.Groups["mv"].Value) : CardFilter.Any) is { Loose: false } cff)
            return new(TriggerEvent.Cast, false, true, cff, Players[m.Groups["who"].Value]) { CastFrom = m.Groups["z"].Value == "hand" ? Zone.Hand : Zone.Graveyard };
        if ((m = Regex.Match(when, @"^Whenever (?<who>you|an opponent|a player) casts? (?:their|your) (?<n>first|second|third) spell each turn$")).Success)
            return new(TriggerEvent.Cast, false, true, CardFilter.Any, Players[m.Groups["who"].Value]) { NthSpell = m.Groups["n"].Value switch { "first" => 1, "second" => 2, _ => 3 } };
        // Dirgur Focusmage without "from your hand": "Whenever you cast a spell with mana value 5 or greater".
        if ((m = Regex.Match(when, @"^Whenever (?<who>you|an opponent|a player) casts? (?:a|an) (?:(?<f>.+?) )?spell(?<mv> with mana value \d+ or (?:less|greater))$")).Success
            && CardFilter.Parse(m.Groups["f"].Value + m.Groups["mv"].Value) is { Loose: false } mvf)
            return new(TriggerEvent.Cast, false, true, mvf, Players[m.Groups["who"].Value]);
        // Codie: a copy cast by a prepared creature.
        if (when == "Whenever you cast a prepared spell") return new(TriggerEvent.Cast, false, true, CardFilter.Parse("instant or sorcery"), Whose.You) { PreparedSpell = true };
        if ((m = Regex.Match(when, @"^Whenever (?<who>you|an opponent|a player) draws? (?:your|their) (?<n>first|second|third) card each turn$")).Success)
            return new(TriggerEvent.Draws, true, Whose: Players[m.Groups["who"].Value]) { NthDraw = m.Groups["n"].Value switch { "first" => 1, "second" => 2, _ => 3 } };
        if (when == "Whenever you gain life for the first time each turn") return new(TriggerEvent.LifeGained, true) { FirstEachTurn = true };
        // Spiritcall Enthusiast: "Whenever one or more tokens you control enter": once for all of them.
        if ((m = Regex.Match(when, @"^Whenever one or more (?<other>other )?(?<f>[\w -]+?) you control enter$")).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } oef)
            return new(TriggerEvent.Enters, !m.Groups["other"].Success, true, oef, Whose.You) { OneOrMore = true };
        // Inspired Skypainter: "Whenever one or more creature tokens you control deal combat damage to a player"; Francisco:
        // "... deal damage to a player" (any damage: see Rules.DealtDamage).
        if ((m = Regex.Match(when, @"^Whenever one or more (?<f>[\w -]+?) you control deal (?<combat>combat )?damage to a player$")).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } odf)
            return new(TriggerEvent.CombatDamagePlayer, true, Filter: odf, Whose: Whose.You) { AnyDamage = !m.Groups["combat"].Success };
        if (Regex.IsMatch(when, $@"^When(?:ever)? {self} is put into (?:a|your) graveyard from the battlefield$")) return new(TriggerEvent.Graveyarded, true);
        // Vigor: "When Vigor is put into a graveyard from anywhere".
        if (Regex.IsMatch(when, $@"^When(?:ever)? {self} is put into (?:a|your|its owner's) graveyard from anywhere$")) return new(TriggerEvent.Graveyarded, true) { FromAnywhere = true };
        if (Regex.IsMatch(when, $@"^When(?:ever)? {self} enters or is put into a graveyard from the battlefield$")) return new(TriggerEvent.Enters, true) { AlsoGraveyarded = true };
        if (Regex.IsMatch(when, $@"^When(?:ever)? {self} becomes monstrous$")) return new(TriggerEvent.Monstrous, true);
        if ((m = Regex.Match(when, $@"^When {self} becomes level (?<n>\d+)$")).Success) return new(TriggerEvent.LevelUp, true) { Level = int.Parse(m.Groups["n"].Value) };
        if (Regex.IsMatch(when, $@"^Whenever {self} deals combat damage to a player or planeswalker$")) return new(TriggerEvent.DealsCombatDamage, true) { OrPlaneswalker = true };
        // "Whenever an enchantment you control is put into a graveyard from the battlefield".
        if ((m = Regex.Match(when, @"^Whenever (?<another>another )?an? (?<f>[\w ]+?)(?: (?<ctl>you control|an opponent controls))? is put into a graveyard from the battlefield$")).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } gf)
            return new(TriggerEvent.Graveyarded, !m.Groups["another"].Success, true, gf, m.Groups["ctl"].Value switch { "you control" => Whose.You, "" => Whose.Any, _ => Whose.Opponents });
        // ---- Curses: attacks on the enchanted player ----
        if (Regex.IsMatch(when, @"^Whenever a creature attacks enchanted player$")) return new(TriggerEvent.Attacks, false, true, CardFilter.Parse("creature")) { AttacksEnchanted = true };
        // Curse of Bounty, Curse of Disturbance: the curse's controller (and each opponent attacking, see ChunkText).
        if (Regex.IsMatch(when, @"^Whenever enchanted player is attacked$")) return new(TriggerEvent.PlayerAttacked, false, true);
        // Curse of Chaos, Inertia, Shallow Graves: "that attacking player may ...".
        if (Regex.IsMatch(when, @"^Whenever a player attacks enchanted player with one or more creatures$")) return new(TriggerEvent.PlayerAttacked, false, true) { ByAttacker = true };
        // "Whenever a creature attacks you or a planeswalker you control".
        if ((m = Regex.Match(when, @"^Whenever an? (?<f>[\w ]+?) attacks you or a planeswalker you control$")).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } af)
            return new(TriggerEvent.Attacks, false, true, af, Whose.Opponents) { AttacksYou = true, OrPlaneswalker = true };
        // "Whenever a creature you control with a +1/+1 counter on it attacks / dies".
        if ((m = Regex.Match(when, @"^Whenever an? (?<f>[\w ]+?) you control with (?<c>a|one or more) (?:(?<k>[+-]?\S+) )?counters? on it (?<ev>attacks|dies|deals combat damage to a player)$")).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } cf)
            return new(m.Groups["ev"].Value switch { "attacks" => TriggerEvent.Attacks, "dies" => TriggerEvent.Dies, _ => TriggerEvent.DealsCombatDamage }, true, true,
                cf with { WithCounter = m.Groups["k"].Success ? m.Groups["k"].Value : "*" }, Whose.You);
        return null;
    }

    /// <summary>"creature card in your graveyard" -> "creature cards in your graveyard" (the first word), for "the number of ...".</summary>
    private static string Plural(string phrase) =>
        // "age counter on it": the counters are counted, not the "age".
        Regex.IsMatch(phrase, @"^\S+ counter on ") ? new Regex(" counter on ").Replace(phrase, " counters on ", 1) :
        Regex.Replace(phrase, @"^(\w+)(?<rest>.*)$", m => (CardFilter.Singular(m.Groups[1].Value) == m.Groups[1].Value ? m.Groups[1].Value + "s" : m.Groups[1].Value) + m.Groups["rest"].Value);
}
