using System.Text.RegularExpressions;

namespace MagicTable.Game;

/// <summary>
/// Reads a card's rules text into <see cref="Ability"/>s. One line is one ability: "{cost}: effect" (activated),
/// "When/Whenever/At ..., effect" (triggered), "Other Zombies you control get +1/+1." (static), and for instants and
/// sorceries everything else is the spell. Effects are read sentence by sentence; a sentence it doesn't understand
/// makes the ability not Supported (it is still shown, as a reminder).
/// </summary>
public static partial class Parser
{
    private static readonly string[] NumberWords =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty",
    ];

    /// <summary>"a"/"an"/"one" -> 1, "two" -> 2, "3" -> 3; "X" -> -1 (the spell's X); null if not a number.</summary>
    public static int? Number(string w)
    {
        w = w.Trim().ToLowerInvariant();
        if (w is "a" or "an") return 1;
        if (w == "x") return -1;
        if (int.TryParse(w, out var n)) return n;
        var i = Array.IndexOf(NumberWords, w);
        return i >= 0 ? i : null;
    }

    private static readonly HashSet<string> KeywordsWithCost =
    [
        "flashback", "cycling", "kicker", "multikicker", "buyback", "echo", "evoke", "equip", "recover", "dredge",
        "suspend", "escape", "unearth", "embalm", "eternalize", "ninjutsu", "madness", "morph", "megamorph", "disturb",
        "encore", "overload", "squad", "crew", "convoke", "affinity", "ward", "landcycling", "enchant", "mutate", "bestow",
        "hideaway", "split second", "fuse", "storm", "undying", "persist", "exploit", "enlist", "training",
    ];

    public sealed record Parsed(Ability[] Abilities, string[] Keywords, string ManaUnits, string? Flashback, bool SacrificeForMana)
    {
        public SuspendInfo? Suspend { get; init; }
        /// <summary>"Foretell {cost}".</summary>
        public string? Foretell { get; init; }
        public EscapeInfo? Escape { get; init; }
        /// <summary>"Flashback—{1}{U}, Pay 3 life" (its mana is <see cref="Flashback"/>).</summary>
        public FlashbackExtra? FlashbackExtra { get; init; }
        /// <summary>"Evoke {cost}".</summary>
        public EvokeInfo? Evoke { get; init; }
        /// <summary>"Morph {cost}", "Megamorph {cost}".</summary>
        public MorphInfo? Morph { get; init; }
        public KickerInfo? Kicker { get; init; }
        public string? ManaPerCounter { get; init; }
        public bool ManaWithoutTap { get; init; }
        /// <summary>"Miracle {cost}".</summary>
        public string? Miracle { get; init; }
        /// <summary>"Dredge N".</summary>
        public int Dredge { get; init; }
        public string LifeColors { get; init; } = "";
        /// <summary>The lines read into a <see cref="Ability.PaidMana"/> ability.</summary>
        public string[] PaidManaLines { get; init; } = [];
        public LandManaSource? ManaFromLands { get; init; }
        public ManaInstead? ManaInstead { get; init; }
        public ManaIf[] ManaIf { get; init; } = [];
        public CardFilter? SpendOnly { get; init; }
        public string SpendOnlyMana { get; init; } = "";
        public bool SpendOnlyChosenType { get; init; }
        public bool SpendOnlyUncounterable { get; init; }
        public bool SpendOnlyForetell { get; init; }
        public CardFilter? AffinityFor { get; init; }
        public bool FreeIfCommander { get; init; }
        public FreeIfLands? FreeIfLands { get; init; }
        public CastTiming? CastTiming { get; init; }
        public SpellLifeCost? LifeCost { get; init; }
        public CostLessPer? CostLess { get; init; }
        public int StationCreature { get; init; }
    }

    /// <param name="name">The card's name (front face), which the text may use for "this card".</param>
    /// <param name="type">Type line of the face.</param>
    /// <param name="text">Rules text of the face.</param>
    public static Parsed Parse(string name, string type, string? text)
    {
        List<Ability> abilities = [];
        List<string> keywords = [];
        string manaUnits = "";
        string? flashback = null;
        FlashbackExtra? flashbackExtra = null;
        var sacForMana = false;
        if (string.IsNullOrWhiteSpace(text)) return new Parsed([], [], "", null, false);

        var self = SelfPattern(name);
        var isSpell = Regex.IsMatch(type, @"\b(Instant|Sorcery)\b");
        List<string> spellLines = [];
        string? sacrificeCost = null;
        (string Cost, bool Once)? modal = null; // inside a modal activated ability's bullets
        SuspendInfo? suspend = null;
        string? foretell = null;
        EscapeInfo? escape = null;
        EvokeInfo? evoke = null;
        MorphInfo? morph = null;
        List<string>? spellModes = null; // a modal spell's bullets ("Choose one or more —")
        KickerInfo? kicker = null;
        List<(int Index, int N, int Keywords)> backups = []; // Backup N: each one's ability, and the keywords before it
        string? manaPerCounter = null;
        var manaNoTap = false;
        string? miracle = null;
        var dredge = 0;
        var lifeColors = "";
        LandManaSource? manaFromLands = null;
        ManaInstead? manaInstead = null;
        List<string> paidMana = [];
        CardFilter? spendOnly = null;
        var spendOnlyChosenType = false;
        var spendOnlyUncounterable = false;
        string? spendOnlyForetell = null; // the mana it makes
        CardFilter? affinityFor = null;
        CostLessPer? costLess = null;
        var freeIfCommander = false;
        FreeIfLands? freeIfLands = null;
        CastTiming? castTiming = null;
        SpellLifeCost? lifeCost = null;
        string[]? modeNames = null; // Battle of Hoover Dam: "choose NCR or Legion", then a bullet per mode
        (string Head, int N, List<string> Modes, bool DifferentPlayers, bool Unused, bool UpTo)? trigModal = null; // Caesar: "When you do, choose two —" and its bullets
        List<(int From, int Level)> levels = []; // a Class: where each level's abilities start

        List<(int From, int N)> stations = []; // Station: where the abilities of each "N+ |" start

        void FlushModal()
        {
            if (trigModal is not { } tm) return;
            trigModal = null;
            abilities.Add(ModalTrigger(tm.Head, tm.N, tm.Modes, self, tm.DifferentPlayers, tm.Unused, tm.UpTo));
        }

        // Glowcap Lantern: "Equipped creature has "..." and "..."": a line each.
        text = Regex.Replace(text, @"^((?:Equipped|Enchanted) creature has )(""[^""]+"") and (""[^""]+"")", "$1$2\n$1$3", RegexOptions.Multiline);
        foreach (var rawLine in text.Split('\n'))
        {
            var line = StripReminder(rawLine).Trim();
            if (line == "") continue;
            if (trigModal != null && line.StartsWith('•')) { trigModal.Value.Modes.Add(line.TrimStart('•', ' ')); continue; }
            FlushModal();
            // "8+ | Flying": this ability and the ones after it need that many charge counters.
            if (keywords.Contains("station") && StationLine(line) is { } sl)
            {
                stations.Add((abilities.Count, sl.N));
                line = sl.First;
            }
            if (stations.Count > 0)
            {
                // Keywords it has only from that number on, not printed ones.
                if (GrantedKeywordList(line) is { } stationed)
                {
                    abilities.Add(new Ability(AbilityKind.Static, line, [new GrantKeywordEffect(null, false, false, stationed) { OnlySelf = true }], true, []));
                    continue;
                }
                // Mana: an ability to use, not one more thing the mana bar taps it for.
                if (Regex.IsMatch(line, @"^[^:]*\{T\}[^:]*: Add ") && ActivatedSplit(line) is { } stm)
                {
                    abilities.Add(Activated(line, stm.Cost, stm.Effect, self));
                    continue;
                }
            }
            // Battle of Hoover Dam: "• NCR — At the beginning of your end step, ...": works only when that mode was chosen.
            if (modeNames != null && Regex.Match(line, @"^•\s*(?<m>[^—]+?) — (?<rest>.+)$") is { Success: true } bm && modeNames.Contains(bm.Groups["m"].Value))
            {
                var rest = bm.Groups["rest"].Value;
                var ma = Regex.IsMatch(rest, @"^(When|Whenever|At)\b") ? Triggered(rest, self) : Static(rest, self);
                abilities.Add(ma with { Text = line, RequiresMode = bm.Groups["m"].Value });
                continue;
            }
            if (Regex.Match(line, $@"^As {self} enters, choose (?<list>\w+(?:, \w+)*,? or \w+)\.?$") is { Success: true } cm)
            {
                modeNames = Regex.Split(cm.Groups["list"].Value, @",? or |, ").ToArray();
                abilities.Add(new Ability(AbilityKind.Triggered, line, [new ChooseModeEffect(0, modeNames)], true,
                    [new ChoiceSpec(ChoiceKind.Mode, string.Join(" / ", modeNames), CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1) { Labels = modeNames }],
                    Trigger: new TriggerSpec(TriggerEvent.Enters, true)));
                continue;
            }
            if (Regex.Match(line, @"^(?:[\w' ]{1,30} — )?(?<head>(?:When|Whenever|At)\b.+?)(?:\. When you do,|,) choose (?<upto>up to )?(?<n>one|two|three|one or more)(?<unused> that hasn't been chosen this turn)?(?: —|\.(?<diff> Each mode must target a different player\.)?)$") is { Success: true } tmm)
            {
                trigModal = (tmm.Groups["head"].Value, Number(tmm.Groups["n"].Value) ?? -1, [], tmm.Groups["diff"].Success, tmm.Groups["unused"].Success, tmm.Groups["upto"].Success);
                continue;
            }
            // Modal activated abilities ("{1}, {T}: Choose one that hasn't been chosen —" and its bullets): one ability
            // per mode, same cost. "• Stimpak — Draw a card." Other modal text (spells, triggers): by hand.
            if (modal != null && line.StartsWith('•'))
            {
                var mode = Regex.Replace(line.TrimStart('•', ' '), @"^[^—]{1,40} — ", "");
                var shown = $"{modal.Value.Cost}: {line.TrimStart('•', ' ')}";
                abilities.Add(Activated(shown, modal.Value.Cost, mode, self) with { ModeOnce = modal.Value.Once });
                continue;
            }
            modal = null;
            // Modal spells: every mode with its targets, each "up to one", so the caster picks targets for the modes
            // they want and leaves the rest empty.
            if (isSpell && spellModes != null && line.StartsWith('•')) { spellModes.Add(line.TrimStart('•', ' ')); continue; }
            if (isSpell && Regex.IsMatch(line, @"^Choose (?:one|two|three|one or more|one or both|any number) —$|^Choose (?:one|two|three)\. (?:You may choose the same mode more than once|If you control a commander as you cast this spell, you may choose both instead)\.$"))
                { spellModes = []; spellLines.Add(line); continue; }
            if (isSpell && Regex.IsMatch(line, @"^This spell can't be countered\.?$")) { abilities.Add(new Ability(AbilityKind.Static, line, [new UncounterableEffect(null)], true, [])); continue; }
            if (Regex.Match(line, @"^(?<cost>[^:]+): Choose one(?<once> that hasn't been chosen)? —$") is { Success: true } mo && ActivatedSplit(line) != null)
            {
                modal = (mo.Groups["cost"].Value, mo.Groups["once"].Success);
                continue;
            }
            // Modal ("Choose one —" and its bullets) and Saga chapters: by hand.
            // Saga chapters: "I, II, III — Create a 1/1 ... token." Triggered by lore counters (Rules.AddLore).
            if (Regex.Match(line, @"^(?<ch>[IV]+(?:, [IV]+)*) — (?<eff>.+)$") is { Success: true } chap)
            {
                var chapters = chap.Groups["ch"].Value.Split(", ").Select(Roman).ToArray();
                var (ce, cc, cok, copt, cx) = Effects(chap.Groups["eff"].Value, self, 0, []);
                abilities.Add(new Ability(AbilityKind.Triggered, line, ce, cok, cc, Trigger: new TriggerSpec(TriggerEvent.Chapter, true) { Chapters = chapters },
                    Optional: copt, XFrom: cx));
                continue;
            }
            if (line.StartsWith('•')) { abilities.Add(Reminder(AbilityKind.Static, line)); continue; }
            // Classes: "{2}{U}: Level 2" (as a sorcery, from the level before); the abilities after it work from that level on.
            if (Regex.Match(line, @"^(?<cost>(?:\{[^}]+\})+): Level (?<n>\d+)$") is { Success: true } lv)
            {
                var n = int.Parse(lv.Groups["n"].Value);
                abilities.Add(new Ability(AbilityKind.Activated, line, [new LevelUpEffect(n)], true, [],
                    new AbilityCost(lv.Groups["cost"].Value, false, 0, false, false, 0)) { OnlyIf = "sorcery", Level = n - 1 });
                levels.Add((abilities.Count, n));
                continue;
            }

            if (EvokeOf(line) is { } evo)
            {
                keywords.Add("evoke");
                evoke = evo;
                continue;
            }
            if (FlashbackExtraOf(line) is { } fbx)
            {
                keywords.Add("flashback");
                (flashback, flashbackExtra) = fbx;
                continue;
            }
            if (MorphOf(line) is { } mor)
            {
                keywords.Add(mor.Mega ? "megamorph" : "morph");
                morph = mor;
                continue;
            }
            // Escape: "Escape—{3}{B}{B}, Exile four other cards from your graveyard": cast from the graveyard for that cost.
            if (Regex.Match(line, @"^Escape—(?<cost>(?:\{[^}]+\})+), Exile (?<n>\w+) other cards from your graveyard\.?$") is { Success: true } esc
                && Number(esc.Groups["n"].Value) is { } escN)
            {
                keywords.Add("escape");
                escape = new EscapeInfo(esc.Groups["cost"].Value, escN, escape?.Counters ?? 0);
                continue;
            }
            // "This creature escapes with two +1/+1 counters on it."
            if (Regex.Match(line, $@"^(?:{self}) escapes with (?<n>a|\w+) \+1/\+1 counters? on it\.?$", RegexOptions.IgnoreCase) is { Success: true } escC
                && (escC.Groups["n"].Value is "a" ? 1 : Number(escC.Groups["n"].Value)) is { } escCN)
            {
                escape = (escape ?? new EscapeInfo("", 0, 0)) with { Counters = escCN };
                abilities.Add(new Ability(AbilityKind.Static, line, [new EntersWithCountersEffect(escCN, "+1/+1") { Escaped = true }], true, []));
                continue;
            }
            // Auras: "Enchant land", "Enchant creature you control", "Enchant creature or Vehicle". When it enters (cast,
            // put out by hand, returned), its controller picks what it enchants. Graveyards and players: by hand.
            if (Regex.Match(line, @"^Enchant (?<what>.+)$") is { Success: true } en && type.Contains("Aura"))
            {
                keywords.Add("enchant");
                abilities.Add(Enchant(line, en.Groups["what"].Value));
                continue;
            }

            // Clone, Copy Enchantment.
            if (EntersAsCopy(line, self) is { } asCopy)
            {
                abilities.Add(asCopy);
                continue;
            }

            // Partner with: the partner is fetched when this enters.
            if (Regex.Match(line, @"^Partner with (?<name>[^.:]+)$") is { Success: true } pw)
            {
                keywords.Add("partner with");
                // The Knight of Land Drops: "Partner with Knight": any of them, and none is searched for.
                if (!rawLine.Contains("don't search")) abilities.Add(PartnerWith(line, pw.Groups["name"].Value, name));
                continue;
            }

            // Cumulative upkeep, on a line of its own, or among other keywords (Old Fogey).
            if (CumulativeUpkeep(line, self) is { } cu)
            {
                keywords.Add("cumulative upkeep");
                abilities.Add(cu);
                continue;
            }
            if (Regex.Match(line, @", (?<cu>cumulative upkeep (?:\{[^}]+\})+)(?=,|$)") is { Success: true } cul && KeywordLine(line) != null)
            {
                keywords.Add("cumulative upkeep");
                abilities.Add(CumulativeUpkeep(cul.Groups["cu"].Value, self)!);
                line = line.Remove(cul.Index, cul.Length);
            }

            if (Recover(line) is { } recover)
            {
                keywords.Add("recover");
                abilities.Add(recover);
                continue;
            }

            if (Echo(line, self) is { } echo)
            {
                keywords.Add("echo");
                abilities.Add(echo);
                continue;
            }

            if (Vanishing(line) is { } vanishing)
            {
                keywords.Add(line.Split(' ')[0].ToLowerInvariant());
                abilities.AddRange(vanishing);
                continue;
            }

            // Edge of Autumn, Street Wraith: "Cycling—Sacrifice a land.", "Cycling—Pay 2 life."
            if (Regex.Match(line, @"^(?<kind>(?:Basic )?\w*)cycling—(?<cost>.+?)\.?$", RegexOptions.IgnoreCase) is { Success: true } cyc
                && CyclingFor(line, cyc.Groups["kind"].Value.Trim(), cyc.Groups["cost"].Value, self) is { } cycling)
            {
                keywords.Add((cyc.Groups["kind"].Value.Split(' ')[^1] + "cycling").ToLowerInvariant());
                abilities.Add(cycling);
                continue;
            }

            // Keyword lines: "Flying, deathtouch", "Equip {1}", "Flashback {G}", "Cycling {2}".
            var kw = KeywordLine(line);
            if (kw != null)
            {
                // Backup N: "When this creature enters, put N +1/+1 counters on target creature. If that's another
                // creature, it gains the following abilities until end of turn." (filled in below, once they're read).
                // Conclave Sledge-Captain: "Backup 1, backup 1, backup 1": three of them.
                if (Regex.IsMatch(line, @"^Backup \d+(?:, backup \d+)*$"))
                {
                    keywords.Add("backup");
                    foreach (Match bku in Regex.Matches(line, @"[Bb]ackup (\d+)"))
                    {
                        var target = new ChoiceSpec(ChoiceKind.Card, "target creature", CardFilter.Parse("creature"), Zone.Battlefield, Whose.Any, 1, 1);
                        backups.Add((abilities.Count, int.Parse(bku.Groups[1].Value), keywords.Count));
                        abilities.Add(new Ability(AbilityKind.Triggered, bku.Value, [new BackupEffect(0, int.Parse(bku.Groups[1].Value), [], [])], true, [target],
                            Trigger: new TriggerSpec(TriggerEvent.Enters, true)));
                    }
                    continue;
                }
                // Graft N: "This permanent enters with N +1/+1 counters on it. Whenever another creature enters, you may
                // move a +1/+1 counter from this permanent onto it."
                if (Regex.Match(line, @"^Graft (?<n>\d+)$") is { Success: true } gr)
                {
                    keywords.Add("graft");
                    abilities.Add(new Ability(AbilityKind.Static, line, [new EntersWithCountersEffect(int.Parse(gr.Groups["n"].Value), "+1/+1")], true, []));
                    // "if this permanent has a +1/+1 counter on it" (rule 702.58a): no trigger without one.
                    abilities.Add(new Ability(AbilityKind.Triggered, line, [new IfStateEffect(new StateCond("selfCounters", 1, Counter: "+1/+1"), [new GraftMoveEffect()])], true, [],
                        Trigger: new TriggerSpec(TriggerEvent.Enters, false, true, CardFilter.Parse("creature"), Whose.Any), Optional: true));
                    continue;
                }
                // Eternalize {cost} / embalm {cost}: "Exile this card from your graveyard: Create a token that's a copy of it,
                // except it's a 4/4 black Zombie with no mana cost. Activate only as a sorcery."
                if (Regex.Match(line, @"^(?<k>Eternalize|Embalm) (?<cost>(?:\{[^}]+\})+)") is { Success: true } et)
                {
                    keywords.Add(et.Groups["k"].Value.ToLowerInvariant());
                    abilities.Add(new Ability(AbilityKind.Activated, $"{et.Groups["k"].Value} {et.Groups["cost"].Value}", [new EternalizeEffect(et.Groups["k"].Value == "Eternalize")], true, [],
                        new AbilityCost(et.Groups["cost"].Value, false, 0, false, false, 0) { ExileSelf = true }) { FromGraveyard = true, OnlyIf = "sorcery" });
                    continue;
                }
                foreach (var k in kw) keywords.Add(k);
                if (Regex.Match(line, @"^Flashback (?<cost>(\{[^}]+\})+)$") is { Success: true } fb) flashback = fb.Groups["cost"].Value;
                if (Regex.Match(line, @"^Miracle (?<cost>(\{[^}]+\})+)") is { Success: true } mir) miracle = mir.Groups["cost"].Value;
                if (Regex.Match(line, @"^Dredge (?<n>\d+)$") is { Success: true } dr) dredge = int.Parse(dr.Groups["n"].Value);
                if (Regex.Match(line, @"^Hideaway (?<n>\d+)$") is { Success: true } hw)
                {
                    var n = int.Parse(hw.Groups["n"].Value);
                    var look = new ChoiceSpec(ChoiceKind.Top, "a card to exile face down", CardFilter.Any, Zone.Library, Whose.You, 1, 1, Look: n);
                    abilities.Add(new Ability(AbilityKind.Triggered, line, [new HideawayEffect(n, 0)], true, [look],
                        Trigger: new TriggerSpec(TriggerEvent.Enters, true)));
                }
                if (Regex.Match(line, @"^(?<multi>Multi)?[Kk]icker (?<cost>(\{[^}]+\})+)$") is { Success: true } kk)
                    kicker = new KickerInfo(kk.Groups["cost"].Value, kk.Groups["multi"].Success);
                // "Kicker—Return a land you control to its owner's hand", "Kicker—{2}{R}, Sacrifice a land", "Kicker—Pay 3 life".
                if (Regex.Match(line, @"^Kicker—(?:(?<mana>(?:\{[^}]+\})+), )?(?<extra>.+?)\.?$") is { Success: true } xk && KickerExtra(xk.Groups["extra"].Value) is { } xki)
                    kicker = xki with { Cost = xk.Groups["mana"].Value };
                // "Buyback {3}", "Buyback—Sacrifice a land", "Buyback—Discard two cards". (Not with a kicker too: one extra cost a card.)
                if (kicker == null && Regex.Match(line, @"^Buyback(?: (?<mana>(?:\{[^}]+\})+)|—(?<extra>.+?)\.?)$") is { Success: true } bb
                    && (bb.Groups["mana"].Success ? new KickerInfo(bb.Groups["mana"].Value, false) : KickerExtra(bb.Groups["extra"].Value)) is { } bbi)
                    kicker = bbi with { Buyback = true };
                // Gift: "Gift a card": promising it is a free kicker.
                if (Regex.Match(line, @"^Gift (?:a|an) (?<g>card|Food|Treasure|tapped Fish|Octopus)\b") is { Success: true } gf)
                    kicker = new KickerInfo("", false)
                    {
                        Gift = gf.Groups["g"].Value, Extra = Regex.Replace(line, @"\s*\(.*\)$", ""),
                        GiftEffect = gf.Groups["g"].Value switch
                        {
                            "card" => new DrawEffect(Who.You, 1),
                            "Food" => new TokenEffect(1, "Food", false),
                            "Treasure" => new TokenEffect(1, "Treasure", false),
                            "tapped Fish" => new TokenEffect(1, "1/1 Fish", true),
                            _ => new TokenEffect(1, "8/8 Octopus", false),
                        },
                    };
                // Replicate: paid any number of times, a copy for each (CastAction).
                if (Regex.Match(line, @"^Replicate (?<cost>(\{[^}]+\})+)$") is { Success: true } rk)
                    kicker = new KickerInfo(rk.Groups["cost"].Value, true) { Replicate = true };
                // Squad: paid any number of times, a token copy for each as it enters (Squads).
                if (SquadOf(line) is { } sq) kicker = sq;
                // "Affinity for artifacts", "Affinity for Slivers": {1} less for each of those its caster controls.
                if (Regex.Match(line, @"^Affinity for (?<what>[\w ]+?)\.?$") is { Success: true } af)
                    affinityFor = CardFilter.Parse(af.Groups["what"].Value);
                if (Regex.Match(line, @"^Encore (?<cost>(\{[^}]+\})+)$") is { Success: true } enc)
                    abilities.Add(Rules.Encore(enc.Groups["cost"].Value) with { Text = line });
                if (Regex.Match(line, @"^Suspend (?<n>\d+)\s*[—-]\s*(?<cost>(\{[^}]+\})+)$") is { Success: true } su)
                    suspend = new SuspendInfo(int.Parse(su.Groups["n"].Value), su.Groups["cost"].Value);
                if (Regex.Match(line, @"^Foretell (?<cost>(\{[^}]+\})+)$") is { Success: true } fo) foretell = fo.Groups["cost"].Value;
                if (Regex.Match(line, @"^Equip (?<cost>(\{[^}]+\})+)$") is { Success: true } eq)
                    abilities.Add(Equip(line, eq.Groups["cost"].Value));
                if (Regex.Match(line, @"^Crew (?<n>\d+)\b") is { Success: true } crew)
                    abilities.Add(Crew(line, int.Parse(crew.Groups["n"].Value)));
                if (line == "Station") abilities.Add(Station());
                if (Regex.Match(line, @"^(?<kind>(?:Basic )?\w*)cycling (?<cost>(\{[^}]+\})+)$", RegexOptions.IgnoreCase) is { Success: true } cy)
                    abilities.Add(Cycling(line, cy.Groups["kind"].Value.Trim(), cy.Groups["cost"].Value));
                continue;
            }

            // "All Slivers have "...."", "Sliver creatures you control have "{T}: Add one mana of any color."".
            if ((CumulativeUpkeepGrant(line) ?? GrantLine(line)) is { } grant) { abilities.Add(grant); continue; }

            // Sliver Hive: "{T}: Add one mana of any color. Spend this mana only to cast a Sliver spell."; Cavern of
            // Souls: "... a creature spell of the chosen type, and that spell can't be countered."
            if (Regex.Match(line, @"^\{T\}(?<life>, Pay 1 life)?: Add one mana of any colou?r\. Spend this mana only to cast an? (?:(?<what>spell with devoid)|(?<what>.+?) spell(?<chosen> of the chosen type)?)(?<sure>, and that spell can't be countered)?\.?$") is { Success: true } so
                && CardFilter.Parse(so.Groups["what"].Value) is { Loose: false } sof)
            {
                spendOnly = sof;
                spendOnlyChosenType = so.Groups["chosen"].Success;
                spendOnlyUncounterable = so.Groups["sure"].Success;
                if (so.Groups["life"].Success) lifeColors += "WUBRG"; // Corrupted Crossroads: "a spell with devoid"
                continue;
            }
            // Karfell Harbinger: "{T}: Add {U}. Spend this mana only to foretell a card from your hand or cast an instant or sorcery spell."
            if (Regex.Match(line, @"^\{T\}: Add \{(?<c>[WUBRGC])\}\. Spend this mana only to foretell a card from your hand or cast an? (?<what>.+?) spell\.?$") is { Success: true } sf
                && CardFilter.Parse(sf.Groups["what"].Value) is { Loose: false } sff)
            {
                (spendOnly, spendOnlyForetell) = (sff, sf.Groups["c"].Value);
                continue;
            }
            // Pain lands: "{T}: Add {U} or {R}. This land deals 1 damage to you.": those colors cost 1 life.
            if (Regex.Match(line, $@"^\{{T\}}: Add \{{(?<a>[WUBRG])\}}(?: or \{{(?<b>[WUBRG])\}})?\. {self} deals 1 damage to you\.?$") is { Success: true } pain)
            {
                lifeColors += pain.Groups["a"].Value + pain.Groups["b"].Value;
                continue;
            }

            // Mana abilities: handled by the mana bar / automatic payment, not listed.
            // Eldrazi Scion: "Sacrifice this token: Add {C}." (no {T}: summoning sickness doesn't matter).
            if (Regex.IsMatch(line, @"^Sacrifice (?:this|" + Regex.Escape(name) + @")[^:{]*: Add "))
            {
                sacForMana = true;
                manaNoTap = true;
                continue;
            }
            if (Regex.IsMatch(line, @"^[^:]*\{T\}[^:]*: Add "))
            {
                // Phyrexian Tower: "{T}, Sacrifice a creature: Add {B}{B}.": an ability to use, whose mana goes to the pool. The
                // automatic payment never does this by itself (CardInfo.ManaOf leaves the line out).
                if (Regex.Match(line, @"^(?:[A-Z0-9][\w'!,. -]{0,40} — )?(?<a>[^:""—]*\bSacrifice (?:an?|another|two|three|five|X) (?!this\b)[^:""]*: Add .+)$") is { Success: true } sacMana
                    && !line.Contains("Spend this mana only") && ActivatedSplit(sacMana.Groups["a"].Value) is { } sms)
                {
                    abilities.Add(Activated(sacMana.Groups["a"].Value, sms.Cost, sms.Effect, self));
                    continue;
                }
                // Golgari Signet, Darkwater Catacombs, Cabal Coffers: "{1}, {T}: Add {B}{G}.": an ability to use, and one the
                // automatic payment can pay for. So is Holdout Settlement's "{T}, Tap an untapped creature you control: Add ...".
                // Harabaz Druid, Elvish Archdruid, Viridian Joiner: "{T}: Add X mana of any one color, where X is ...", "{T}: Add
                // {G} for each Elf you control.", "{T}: Add an amount of {G} equal to ...": the same, for how much they make.
                if (Regex.IsMatch(line, @"^(?:(?:\{[^}TQ]+\})+, \{T\}|\{T\}, Tap (?:an|two|three|four|five) untapped [^:,]+ you control): Add [^.]+\.$|^\{T\}: Add (?:X mana of any one colou?r, where X is|\{[WUBRGC]\} for each|an amount of \{[WUBRGC]\} equal to) [^.]+\.$") && ActivatedSplit(line) is { } pms
                    && Activated(line, pms.Cost, pms.Effect, self) is { PaidMana: not null } paidAbility)
                {
                    abilities.Add(paidAbility);
                    paidMana.Add(line);
                    continue;
                }
                // Path of Ancestry: "{T}: Add one mana of .... When that mana is spent to cast ..., scry 1.": the second part is
                // a trigger of its own. Only when it's the card's one mana ability: which one made the mana isn't kept.
                if (Regex.Match(line, @"^(?<mana>\{T\}: Add [^.]+\.) (?<when>When that mana is spent to cast .+)$") is { Success: true } spent
                    && Regex.Matches(text, @": Add ").Count == 1)
                {
                    abilities.Add(Triggered(spent.Groups["when"].Value, self));
                    line = spent.Groups["mana"].Value;
                }
                if (Regex.Match(line, @"^\{T\}: Add ((?:\{[WUBRGC]\}){2,})\.$") is { Success: true } units)
                    manaUnits = string.Concat(Regex.Matches(units.Groups[1].Value, @"[WUBRGC]").Select(m => m.Value));
                // Hashep Oasis: "{T}, Pay 1 life: Add {G}.": that color costs life.
                if (Regex.Match(line, @"^\{T\}, Pay 1 life: Add \{(?<c>[WUBRG])\}\.?$") is { Success: true } pl)
                    lifeColors += pl.Groups["c"].Value;
                manaFromLands ??= LandManaSource.Parse(line); // Exotic Orchard
                // Leafkin Druid. Only as the card's one mana ability: it says how much every tap of the card makes.
                if (Regex.Matches(text, @": Add ").Count == 1) manaInstead = ManaInstead.Parse(line);
                // Everflowing Chalice: "{T}: Add {C} for each charge counter on this artifact."
                if (Regex.Match(line, @"^\{T\}: Add \{[WUBRGC]\} for each (?<k>\S+) counter on ") is { Success: true } pc)
                    manaPerCounter = pc.Groups["k"].Value;
                if (Regex.IsMatch(line, @"Sacrifice (this|" + Regex.Escape(name) + @")[^:]*: Add")) sacForMana = true;
                continue;
            }

            // Ability words: "Landfall — Whenever ...", "Morbid — ...".
            line = Regex.Replace(line, @"^[A-Z0-9][\w'!,. -]{0,40} — (?=\S)", "");

            // Wild Growth, Fertile Ground, Overgrowth, Utopia Sprawl: the enchanted land makes more mana. Counted by the
            // automatic payment as more mana from that land, not as a trigger.
            if (Regex.Match(line, @"^Whenever enchanted (?:land|[A-Z]\w+) is tapped for mana, its controller adds an additional (?<m>.+?)\.?$") is { Success: true } extra)
            {
                var m = extra.Groups["m"].Value;
                var units = Regex.IsMatch(m, @"^(\{[WUBRGC]\})+$") ? string.Concat(Regex.Matches(m, "[WUBRGC]").Select(x => x.Value))
                    : Regex.IsMatch(m, @"^one mana of (any color|the chosen color|any type that land produced)$") ? "*" : null;
                abilities.Add(units != null ? new Ability(AbilityKind.Static, line, [new ExtraManaEffect(units)], true, []) : Reminder(AbilityKind.Static, line));
                continue;
            }
            // Nissa, Who Shakes the World: "Whenever you tap a Forest for mana, add an additional {G}"; Vernal Bloom:
            // "Whenever a Forest is tapped for mana, its controller adds an additional {G}".
            if (Regex.Match(line, @"^Whenever (?:you tap an? (?<f>[\w ]+?)|an? (?<g>[\w ]+?) is tapped) for mana, (?:its controller adds|add) an additional (?<m>(?:\{[WUBRGC]\})+)\.?$") is { Success: true } tme
                && CardFilter.Parse(tme.Groups["f"].Success ? tme.Groups["f"].Value : tme.Groups["g"].Value) is { Loose: false } tmf)
            {
                var units = string.Concat(Regex.Matches(tme.Groups["m"].Value, "[WUBRGC]").Select(x => x.Value));
                abilities.Add(new Ability(AbilityKind.Static, line, [new TypeManaExtraEffect(tmf, units, tme.Groups["g"].Success)], true, []));
                continue;
            }
            // Caged Sun.
            if (Regex.IsMatch(line, @"^Whenever a land's ability causes you to add one or more mana of the chosen color, add an additional one mana of that color\.?$"))
            {
                abilities.Add(new Ability(AbilityKind.Static, line, [new ChosenColorLandExtraEffect()], true, []));
                continue;
            }
            // K'rrik, Son of Yawgmoth.
            if (Regex.Match(line, @"^For each \{(?<c>[WUBRG])\} in a cost, you may pay 2 life rather than pay that mana\.?$") is { Success: true } krk)
            {
                abilities.Add(new Ability(AbilityKind.Static, line, [new PhyrexianColorEffect(krk.Groups["c"].Value[0])], true, []));
                continue;
            }
            // Mirari's Wake, Zendikar Resurgent, Mana Reflection-like: each of your lands makes one more.
            if (Regex.IsMatch(line, @"^Whenever you tap a land for mana, add one (?:additional )?mana of any type that land produced\.?$"))
            {
                abilities.Add(new Ability(AbilityKind.Static, line, [new LandManaDoubleEffect()], true, []));
                continue;
            }
            // Animate Dead's long reminder of how it works: done by its "Enchant creature card in a graveyard" ability;
            // what's left is the sacrifice when it leaves (ReanimatedEffect).
            if (Regex.Match(line, @"(?:Return|Put) enchanted creature card (?:to|onto) the battlefield(?<tapped> tapped)? under your control and attach .+ to it\. When .+ leaves the battlefield, that creature's controller sacrifices it\.$") is { Success: true } rd)
            {
                abilities.Add(new Ability(AbilityKind.Static, line, [new ReanimatedEffect(rd.Groups["tapped"].Success)], true, []));
                continue;
            }
            // Exploration Broodship, Dryad of the Ilysian Grove.
            if (Regex.IsMatch(line, @"^You may play an additional land on each of your turns\.?$"))
            {
                abilities.Add(new Ability(AbilityKind.Static, line, [new ExtraLandEffect()], true, []));
                continue;
            }
            if (StationStatic(line) is { } stationStatic) { abilities.Add(stationStatic); continue; }
            if (Special(line, self) is { } special) { abilities.Add(special); continue; }
            // Inspired Skypainter: "When this creature enters and whenever ..., ...": two triggers that do the same.
            if (Regex.Match(line, $@"^(?<a>When {self} enters) and w(?<b>hen(?:ever)? [^,]+), (?<e>.+)$") is { Success: true } two
                && Triggered($"{two.Groups["a"].Value}, {two.Groups["e"].Value}", self) is { Supported: true } ta
                && Triggered($"W{two.Groups["b"].Value}, {two.Groups["e"].Value}", self) is { Supported: true } tb)
            {
                abilities.AddRange([ta, tb]);
                continue;
            }
            if (Regex.IsMatch(line, @"^(When|Whenever|At)\b")) { abilities.Add(Triggered(line, self)); continue; }
            if (ActivatedSplit(line) is { } split) { abilities.Add(Activated(line, split.Cost, split.Effect, self)); continue; }
            if (Regex.IsMatch(line, @"^If you control a commander, you may cast this spell without paying its mana cost\.?$"))
            {
                freeIfCommander = true;
                continue;
            }
            if (FreeIfLands.Parse(line) is { } freeLands)
            {
                freeIfLands = freeLands;
                continue;
            }
            // Berserk, Wake the Dead: "Cast this spell only during combat on an opponent's turn."
            if (castTiming == null && CastTiming.Parse(line) is { } timing)
            {
                castTiming = timing;
                continue;
            }
            // Toxic Deluge: "As an additional cost to cast this spell, pay X life."
            if (lifeCost == null && SpellLifeCost.Parse(line) is { } lc)
            {
                lifeCost = lc;
                continue;
            }
            // Spoils of Adventure: "This spell costs {1} less to cast for each creature in your party."
            if (costLess == null && CostLessOf(line) is { } cl)
            {
                costLess = cl;
                continue;
            }
            if (isSpell)
            {
                // Sacrifice, Fling: "As an additional cost to cast this spell, sacrifice a creature." When the spell
                // uses "the sacrificed creature", the game does the sacrifice as the spell resolves (below).
                if (Regex.Match(line, @"^As an additional cost to cast this spell, sacrifice (?<f>an? [\w ]+?)\.?$") is { Success: true } asc)
                    sacrificeCost = $"Sacrifice {asc.Groups["f"].Value}.";
                // Costs and how it may be cast: not part of what it does.
                if (Regex.IsMatch(line, @"(this spell costs|rather than pay|additional cost|without paying|Cast this spell only)", RegexOptions.IgnoreCase))
                    continue;
                spellLines.Add(line);
                continue;
            }
            // Bear Umbra: "Enchanted creature gets +2/+2 and has "Whenever this creature attacks, untap all lands you
            // control."": the boost, and the ability it grants (both with the whole line as their text).
            if (Regex.Match(line, @"^(?<who>Enchanted|Equipped) (?<what>creature) gets (?<pt>[+-]\d+/[+-]\d+) and has (?<inner>""[^""]+"")\.?$") is { Success: true } gh)
            {
                var boost = Static($"{gh.Groups["who"].Value} {gh.Groups["what"].Value} gets {gh.Groups["pt"].Value}.", self);
                var granted = Static($"{gh.Groups["who"].Value} {gh.Groups["what"].Value} has {gh.Groups["inner"].Value}.", self);
                if (boost.Supported && granted.Supported)
                {
                    abilities.Add(boost with { Text = line });
                    abilities.Add(granted with { Text = line });
                    continue;
                }
            }
            abilities.Add(Static(line, self));
        }

        FlushModal();
        // Backup: what it gives is everything printed after it.
        if (backups.Count > 0)
        {
            var after = backups.Max(b => b.Index) + 1;
            var given = abilities.Skip(after).Where(a => a.Supported).ToArray();
            foreach (var bk in backups)
                abilities[bk.Index] = abilities[bk.Index] with
                {
                    Effects = [new BackupEffect(0, bk.N, keywords.Skip(bk.Keywords).Distinct().ToArray(), given)],
                    Supported = abilities.Skip(after).All(a => a.Supported),
                };
        }
        foreach (var (from, level) in levels)
            for (var i = from; i < abilities.Count; i++) abilities[i] = abilities[i] with { Level = level };
        foreach (var (from, n) in stations)
            for (var i = from; i < abilities.Count; i++) abilities[i] = abilities[i] with { Station = n };
        if (isSpell && spellModes is { Count: > 0 })
            abilities.Insert(0, spellLines.Count == 1 ? ModalSpellAny(spellLines[0], spellModes, self)
                : Reminder(AbilityKind.Spell, string.Join(" ", spellLines.Append(string.Join(" ", spellModes.Select(m => "• " + m))))));
        else if (isSpell && spellLines.Count > 0)
        {
            var text2 = string.Join(" ", spellLines);
            // The game does the sacrifice as the spell resolves, whether or not the rest uses it (Corrupted
            // Conviction: "Draw two cards.").
            var paysSacrifice = sacrificeCost != null;
            if (paysSacrifice) text2 = sacrificeCost + " " + text2;
            var (effects, choices, ok, optional, x) = Effects(text2, self, 0, []);
            // X from the sacrifice step, not the cost (the game hasn't paid it).
            if (paysSacrifice && x is { Sacrificed: true } && Array.FindIndex(effects, e => e is SacrificeEffect) is var si and >= 0)
            {
                effects = [.. effects[..(si + 1)], new SetXSacrificedEffect(x), .. effects[(si + 1)..]];
                x = null;
            }
            abilities.Insert(0, new Ability(AbilityKind.Spell, text2, effects, ok, choices, Optional: optional, XFrom: x));
        }
        return new Parsed(abilities.ToArray(), keywords.Where((k, i) => EachInstanceCounts.Contains(k) || keywords.IndexOf(k) == i).ToArray(), manaUnits, flashback, sacForMana)
        {
            FlashbackExtra = flashbackExtra, Suspend = suspend, Foretell = foretell, Evoke = evoke, Morph = morph, Escape = escape is { Cost: not "" } ? escape : null, Kicker = kicker, ManaPerCounter = manaPerCounter, ManaInstead = manaInstead, ManaIf = ManaIf.ParseAll(text ?? ""), ManaWithoutTap = manaNoTap, Miracle = miracle, Dredge = dredge, LifeColors = lifeColors, ManaFromLands = manaFromLands, PaidManaLines = paidMana.ToArray(),
            SpendOnly = spendOnly, SpendOnlyMana = spendOnly != null ? spendOnlyForetell ?? "*" : "", SpendOnlyChosenType = spendOnlyChosenType, SpendOnlyUncounterable = spendOnlyUncounterable,
            SpendOnlyForetell = spendOnlyForetell != null,
            AffinityFor = affinityFor, FreeIfCommander = freeIfCommander, FreeIfLands = freeIfLands, CastTiming = castTiming, LifeCost = lifeCost, CostLess = costLess,
            StationCreature = stations.Count > 0 ? StationCreatureAt(text, stations.Max(s => s.N)) : 0,
        };
    }

    // ---- Lines ----

    private static int Roman(string r) => r switch { "I" => 1, "II" => 2, "III" => 3, "IV" => 4, "V" => 5, "VI" => 6, "VII" => 7, _ => 0 };

    /// <summary>Keywords kept as often as they're printed ("Prowess, prowess"): each one triggers.</summary>
    private static readonly HashSet<string> EachInstanceCounts = ["prowess", "extort"];

    private static readonly HashSet<string> KnownKeywords =
    [
        "flying", "reach", "deathtouch", "trample", "haste", "vigilance", "lifelink", "menace", "hexproof", "indestructible",
        "first", "double", "defender", "shroud", "ward", "forestwalk", "swampwalk", "islandwalk", "mountainwalk", "plainswalk",
        "intimidate", "exploit", "enlist", "training", "skulk", "protection", "decayed", "devoid", "prowess", "infect", "extort",
        "shadow", "undying", "persist",
    ];

    /// <summary>"flying and first strike", "deathtouch", "ward {1}" -> ["flying", "first"]; null if not all keywords.
    /// Protection keeps what it's from: "protection from red and from white" -> ["protection from red", "protection from white"].</summary>
    private static string[]? KeywordList(string text)
    {
        var protections = new List<string>();
        text = Regex.Replace(text, @"\bprotection from [\w ]+?(?:,? and from [\w ]+?)*(?=,|$)", m => { protections.Add(m.Value); return "protection"; }, RegexOptions.IgnoreCase);
        var parts = Regex.Split(text.Trim(), @",\s*(?:and\s+)?|\s+and\s+").Select(p => p.Trim().ToLowerInvariant()).Where(p => p != "").ToArray();
        var kws = parts.Select(p => p.Split(' ')[0]).ToArray();
        if (kws.Length == 0 || !kws.All(KnownKeywords.Contains)) return null;
        var next = 0;
        return kws.SelectMany(k => k == "protection" && next < protections.Count ? ProtectionKeywords(protections[next++]) : [k]).ToArray();
    }

    /// <summary>"Protection from red and from white" -> ["protection from red", "protection from white"]; what it's from
    /// as written ("protection from Demons").</summary>
    private static string[] ProtectionKeywords(string text) =>
        Regex.Split(Regex.Replace(text.Trim(), @"^protection from ", "", RegexOptions.IgnoreCase), @",? and from |, from ")
            .Select(q => q.Trim().TrimEnd('.')).Where(q => q != "").Select(q => "protection from " + q).ToArray();

    /// <summary>Keywords a card gives others: <see cref="KeywordList"/>, or one with a number ("poisonous 1", "afflict 2").</summary>
    private static string[]? GrantedKeywordList(string text) =>
        // Innkeeper's Talent: "ward {1}": its cost kept, as "ward 1".
        Regex.Match(text.Trim(), @"^ward \{(?<n>\d+)\}$", RegexOptions.IgnoreCase) is { Success: true } wd ? [$"ward {wd.Groups["n"].Value}"] :
        KeywordList(text) ?? (Regex.Match(text.Trim(), @"^(?<kw>poisonous|afflict|toxic) (?<n>\d+)$", RegexOptions.IgnoreCase) is { Success: true } m
            ? [$"{m.Groups["kw"].Value.ToLowerInvariant()} {m.Groups["n"].Value}"] : null);

    /// <summary>"this creature" / "this permanent" in an ability a card gives others: the card that has it.</summary>
    private const string AnySelf = "(?:[Tt]his (?:creature|land|artifact|enchantment|permanent|token))";

    /// <summary>"All Slivers have "{3}, Sacrifice this permanent: Destroy target permanent."", "Sliver creatures you
    /// control have "When this creature enters, ..."", "... have "{T}: Add one mana of any color."" (Gemhide Sliver):
    /// those cards have the ability too (<see cref="GrantAbilityEffect"/>). Null if the line isn't one of these.</summary>
    private static Ability? GrantLine(string line)
    {
        // The World Tree: "As long as you control six or more lands, lands you control have "{T}: Add one mana of any color."".
        if (Regex.Match(line, @"^As long as (?<c>[^"",]+), (?<rest>[^""]+ ha(?:ve|s) ""[^""]+""\.?)$") is { Success: true } when)
        {
            var rest = when.Groups["rest"].Value;
            return Condition(when.Groups["c"].Value) is { } cond && GrantLine(char.ToUpperInvariant(rest[0]) + rest[1..]) is { Supported: true, Effects: [GrantAbilityEffect e] } a
                ? a with { Text = line, Effects = [e with { Condition = cond }] } : null;
        }
        var m = Regex.Match(line, @"^(?:All (?<all>[\w -]+?)|(?<yours>[\w -]+?) you control|Each (?<each>[\w -]+?) you control with a counter on it|(?:Enchanted|Equipped) (?<att>creature|land|permanent|artifact)) ha(?:ve|s) ""(?<inner>[^""]+)""\.?$");
        if (!m.Success) return null;
        var attached = m.Groups["att"].Success;
        var filter = attached ? CardFilter.Any
            : CardFilter.Parse(m.Groups["all"].Success ? m.Groups["all"].Value : m.Groups["each"].Success ? m.Groups["each"].Value : m.Groups["yours"].Value);
        if (filter.Loose) return Reminder(AbilityKind.Static, line);
        var all = m.Groups["all"].Success;
        var inner = m.Groups["inner"].Value.Trim();
        if (Regex.IsMatch(inner, @"^\{T\}: Add "))
        {
            var mana = CardInfo.ManaOf("", inner);
            return mana is "" or "?" ? Reminder(AbilityKind.Static, line)
                : new Ability(AbilityKind.Static, line, [new GrantAbilityEffect(filter, all, [], mana) { Attached = attached, WithCounters = m.Groups["each"].Success }], true, []);
        }
        // Other abilities of auras and equipment: Static (Squirrel Nest: tapping the land it enchants).
        if (attached || m.Groups["each"].Success) return null;
        var granted = Regex.IsMatch(inner, @"^(When|Whenever|At)\b") ? Triggered(inner, AnySelf)
            : ActivatedSplit(inner) is { } sp ? Activated(inner, sp.Cost, sp.Effect, AnySelf)
            : null;
        return granted == null ? Reminder(AbilityKind.Static, line)
            : new Ability(AbilityKind.Static, line, [new GrantAbilityEffect(filter, all, [granted])], true, []);
    }

    /// <summary>"Choose two — • Destroy target artifact. • Target player gains 3 life.": one spell with all the modes,
    /// their targets optional. Modes that need a target only (else there'd be no way to leave them out); ones about
    /// the stack ("Counter target loyalty ability") are left to do by hand.</summary>
    private static Ability ModalSpell(string head, List<string> modes, string self)
    {
        var text = head + " " + string.Join(" ", modes.Select(m => "• " + m));
        var choices = new List<ChoiceSpec>();
        var effects = new List<Effect>();
        foreach (var mode in modes)
        {
            if (mode.StartsWith("Counter target")) continue;
            var at = choices.Count;
            var (e, all, ok, _, x) = Effects(mode, self, at, choices);
            if (!ok || x != null || all.Length == at || e.Any(f => f is SearchEffect)) return Reminder(AbilityKind.Spell, text);
            choices = all.Select((c, i) => i >= at ? c with { Min = 0 } : c).ToList();
            effects.AddRange(e);
        }
        return new Ability(AbilityKind.Spell, text, effects.ToArray(), effects.Count > 0, choices.ToArray());
    }

    /// <summary><see cref="ModalSpell"/> (every mode targeted), else <see cref="ModalSpellModes"/> (the modes picked first).</summary>
    private static Ability ModalSpellAny(string head, List<string> modes, string self)
    {
        // The Confluences: "Choose three. You may choose the same mode more than once.": a mode can be picked up to three times.
        if (Regex.Match(head, @"^Choose (?<n>one|two|three)\. You may choose the same mode more than once\.$") is { Success: true } rep && Number(rep.Groups["n"].Value) is { } rn)
        {
            var text = head + " " + string.Join(" ", modes.Select(m => "• " + m));
            return ModalSpellModes(text, rn, rn, modes, self, copies: rn);
        }
        // Drown in Dreams: "Choose one. If you control a commander as you cast this spell, you may choose both instead."
        if (head.StartsWith("Choose one. If you control a commander"))
            return ModalSpellModes(head + " " + string.Join(" ", modes.Select(m => "• " + m)), 1, 2, modes, self, oneUnlessCommander: true);
        var a = ModalSpell(head, modes, self);
        if (a.Supported) return a;
        var (min, max) = Regex.Match(head, @"^Choose (?<n>.+?) —$").Groups["n"].Value switch
        {
            "one" => (1, 1), "two" => (2, 2), "three" => (3, 3), "one or both" => (1, 2), "one or more" => (1, modes.Count), "any number" => (0, modes.Count), _ => (1, 1),
        };
        return ModalSpellModes(a.Text, min, max, modes, self);
    }

    private static string SelfPattern(string name)
    {
        var front = name.Split(" // ")[0];
        var shortName = front.Split(',')[0]; // "Gisa and Geralf", "Liliana" for "Liliana, Untouched by Death"
        var firstWord = front.Split(' ', ',')[0]; // "Trostani" for "Trostani Discordant"
        // "Tam" of "Tam, Observant Sequencer", "Cut": a whole (short) name may have three letters; a first word needs more ("The").
        // "Captain Janeway" for "Captain Kathryn Janeway", "Lieutenant Sulu" for "Lieutenant Hikaru Sulu".
        var words = shortName.Split(' ');
        var titled = words is ["Captain" or "Lieutenant" or "Commander" or "Admiral" or "Ensign" or "Doctor" or "Dr.", _, .., _] ? $"{words[0]} {words[^1]}" : front;
        var names = new[] { front, shortName, titled, firstWord }.Where((n, i) => n.Length >= (i < 3 ? 3 : 4)).Distinct().OrderByDescending(n => n.Length).Select(Regex.Escape);
        return $@"(?:[Tt]his (?:creature|land|artifact|enchantment|card|permanent|Vehicle|Spacecraft|Planet|Aura|Equipment|token|planeswalker|spell|Saga|Class)|{string.Join("|", names)})";
    }

    public static string StripReminder(string s) => Regex.Replace(s, @"\s*\([^)]*\)", "").Trim();

    private static Ability Reminder(AbilityKind kind, string line) => new(kind, line, [], false, []);

    /// <summary>"Partner with Virtus the Veiled": "When this permanent enters, target player may search their library for a
    /// card named Virtus the Veiled, reveal it, put it into their hand, then shuffle." That player is asked on their own
    /// phone. "Partner with itself" (Mothers Yamazaki): another card with <paramref name="self"/>'s name.</summary>
    private static Ability PartnerWith(string line, string partner, string self)
    {
        if (partner == "itself") partner = self;
        var search = new SearchAbility(partner, Reveal: true, Tapped: false, Basic: false, Types: [], Count: 1, To: Zone.Hand) { Name = partner };
        var target = new ChoiceSpec(ChoiceKind.Player, "target player", CardFilter.Any, Zone.Battlefield, Whose.Any, 1, 1);
        return new Ability(AbilityKind.Triggered, line, [new EachSearchEffect(Who.Target, 0, search, Optional: true)], true, [target],
            Trigger: new TriggerSpec(TriggerEvent.Enters, true));
    }

    private static List<string>? KeywordLine(string line)
    {
        if (line.EndsWith('.') && !Regex.IsMatch(line, @"^(\w+cycling|Flashback|Cycling|Squad|Kicker|Buyback|Echo|Evoke|Escape)\b", RegexOptions.IgnoreCase))
            return null;
        if (line.Contains(':')) return null;
        var parts = line.Split(", ");
        var words = new List<string>();
        foreach (var part in parts)
        {
            var head = Regex.Match(part, @"^([A-Za-z][a-z]*(?: [a-z]+)?)").Groups[1].Value.ToLowerInvariant();
            if (head == "") return null;
            var first = head.Split(' ')[0];
            if (part.StartsWith("protection from ", StringComparison.OrdinalIgnoreCase))
            {
                words.AddRange(ProtectionKeywords(part));
                continue;
            }
            // A sentence would have more words than a keyword and its cost.
            if (part.Split(' ').Length > 4 && !KeywordsWithCost.Contains(first) && !first.EndsWith("cycling")) return null;
            // "Ward {2}": its cost kept ("ward 2"), for targeting it to be taxed.
            if (Regex.Match(part, @"^Ward \{(?<n>\d+)\}$", RegexOptions.IgnoreCase) is { Success: true } wd)
            {
                words.Add($"ward {wd.Groups["n"].Value}");
                continue;
            }
            words.Add(first);
        }
        return words;
    }

    private static (string Cost, string Effect)? ActivatedSplit(string line)
    {
        // "{2}{B}, {T}, Sacrifice a creature: ...", "[+1]: ...", "[−2]: ...". Not inside quotes.
        var m = Regex.Match(line, @"^(?<cost>(?:\[[+−-]?\d+\]|[^:""]*?(?:\{[^}]+\}|Sacrifice|Pay|Discard|Remove|Exile|Tap|Return)[^:""]*?)): (?<effect>.+)$");
        return m.Success ? (m.Groups["cost"].Value, m.Groups["effect"].Value) : null;
    }

    /// <summary>Crew N: tap any number of other untapped creatures you control with total power N or more; the Vehicle
    /// becomes an artifact creature until end of turn.</summary>
    /// <summary>A kicker cost that isn't mana: "Return a land you control to its owner's hand", "Sacrifice two lands",
    /// "Discard two cards", "Pay 3 life". Null if not understood.</summary>
    private static KickerInfo? KickerExtra(string extra)
    {
        if (Regex.Match(extra, @"^Pay (?<n>\d+) life$") is { Success: true } pl)
            return new KickerInfo("", false) { Extra = extra, ExtraLife = int.Parse(pl.Groups["n"].Value) };
        if (Regex.Match(extra, @"^Discard (?<n>a|one|two|three) cards?$") is { Success: true } dc && Number(dc.Groups["n"].Value) is { } dn)
            return new KickerInfo("", false)
                { Extra = extra, ExtraPick = new ChoiceSpec(ChoiceKind.Card, "discard " + extra["Discard ".Length..], CardFilter.Any, Zone.Hand, Whose.You, dn, dn) };
        var m = Regex.Match(extra, @"^(?<v>Return|Sacrifice) (?<n>a|an|one|two|three) (?<f>[\w ]+?)(?: you control)?(?<hand> to its owner's hand| to their owners' hands)?$");
        if (!m.Success || m.Groups["v"].Value == "Return" && !m.Groups["hand"].Success || Number(m.Groups["n"].Value) is not { } n) return null;
        if (CardFilter.Parse(m.Groups["f"].Value) is not { Loose: false } f) return null;
        var pick = new ChoiceSpec(ChoiceKind.Card, char.ToLowerInvariant(extra[0]) + extra[1..], f, Zone.Battlefield, Whose.You, n, n);
        return new KickerInfo("", false) { Extra = extra, ExtraPick = pick, ExtraReturn = m.Groups["v"].Value == "Return" };
    }

    private static Ability Crew(string line, int n)
    {
        var tap = new ChoiceSpec(ChoiceKind.Card, $"untapped creatures with total power {n} or more to tap", CardFilter.Parse("creature"),
            Zone.Battlefield, Whose.You, 1, 99, Other: true, Untapped: true) { CrewPower = n };
        return new Ability(AbilityKind.Activated, StripReminder(line), [new CrewEffect()], true, [tap],
            new AbilityCost(null, false, 0, false, false, 0, TapOthers: tap));
    }

    private static Ability Equip(string line, string cost)
    {
        var target = new ChoiceSpec(ChoiceKind.Card, "target creature you control", CardFilter.Parse("creature"), Zone.Battlefield, Whose.You, 1, 1, Other: true);
        return new Ability(AbilityKind.Activated, line, [new AttachEffect(0)], true, [target],
            new AbilityCost(cost, false, 0, false, false, 0));
    }

    private static Ability Enchant(string line, string what)
    {
        var whose = Whose.Any;
        if (Regex.Match(what, @"^(?<f>.+?) (?<ctl>you control|an opponent controls|you don't control)$") is { Success: true } c)
        {
            what = c.Groups["f"].Value;
            whose = c.Groups["ctl"].Value == "you control" ? Whose.You : Whose.Opponents;
        }
        // Animate Dead, Necromancy, Dance of the Dead: a creature card in a graveyard, brought back (ReanimateEffect).
        if (Regex.Match(what, @"^(?<f>[\w ]+?) card in (?<g>a|your|an opponent's) graveyard$") is { Success: true } gy)
        {
            var gyWhose = gy.Groups["g"].Value switch { "your" => Whose.You, "a" => Whose.Any, _ => Whose.Opponents };
            var pick = new ChoiceSpec(ChoiceKind.Card, $"{gy.Groups["f"].Value} card in {gy.Groups["g"].Value} graveyard",
                CardFilter.Parse(gy.Groups["f"].Value), Zone.Graveyard, gyWhose, 1, 1);
            return new Ability(AbilityKind.Triggered, line, [new ReanimateEffect(0)], true, [pick],
                Trigger: new TriggerSpec(TriggerEvent.Enters, true), Optional: true);
        }
        // Cruel Reality: "Enchant player": the player picked as it enters.
        if (what is "player" or "opponent")
            return new Ability(AbilityKind.Triggered, line, [new EnchantPlayerEffect(0)], true,
                [new ChoiceSpec(ChoiceKind.Player, $"{what} to enchant", CardFilter.Any, Zone.Battlefield, what == "player" ? Whose.Any : Whose.Opponents, 1, 1)],
                Trigger: new TriggerSpec(TriggerEvent.Enters, true));
        var filter = CardFilter.Parse(what);
        if (filter.Loose || Regex.IsMatch(what, @"\b(player|opponent|graveyard)\b", RegexOptions.IgnoreCase))
            return Reminder(AbilityKind.Static, line);
        var target = new ChoiceSpec(ChoiceKind.Card, $"{what} to enchant", filter, Zone.Battlefield, whose, 1, 1, Other: true);
        return new Ability(AbilityKind.Triggered, line, [new AttachEffect(0)], true, [target],
            Trigger: new TriggerSpec(TriggerEvent.Enters, true), Optional: true);
    }

    /// <summary>"Cycling—Sacrifice a land.": a cost that isn't only mana. Null if it has a part other than mana, life
    /// and sacrificing permanents.</summary>
    private static Ability? CyclingFor(string line, string kind, string costText, string self)
    {
        var choices = new List<ChoiceSpec>();
        if (Cost(costText, self, choices) is not { } cost || cost.Sacrifice is { Filter.Loose: true }) return null;
        // Nothing but those three: the rest is about a permanent, or could pick the cycled card itself.
        if (cost != new AbilityCost(cost.Mana, false, cost.Life, false, false, 0, cost.Sacrifice)) return null;
        return Cycling(line, kind, cost with { DiscardSelf = true }, choices);
    }

    private static Ability Cycling(string line, string kind, string mana) =>
        Cycling(line, kind, new AbilityCost(mana, false, 0, false, true, 0), []);

    /// <param name="costChoices">What the cost has the player pick: these come before the search.</param>
    private static Ability Cycling(string line, string kind, AbilityCost c, List<ChoiceSpec> costChoices)
    {
        if (kind == "") return new Ability(AbilityKind.Activated, line, [new DrawEffect(Who.You, 1)], true, costChoices.ToArray(), c, FromHand: true);
        // Typecycling: "Swampcycling", "Basic landcycling", "Forestcycling".
        var what = kind.Equals("basic land", StringComparison.OrdinalIgnoreCase) ? "a basic land" : $"a {kind}";
        var basic = kind.StartsWith("Basic", StringComparison.OrdinalIgnoreCase);
        var search = new SearchAbility(what, Reveal: true, Tapped: false, Basic: basic,
            Types: [basic ? "Land" : CardFilter.Singular(kind)], Count: 1, To: Zone.Hand);
        var choice = new ChoiceSpec(ChoiceKind.Library, what, CardFilter.Any, Zone.Library, Whose.You, 0, 1, Search: search);
        return new Ability(AbilityKind.Activated, line, [new SearchEffect(search, costChoices.Count)], true, [.. costChoices, choice], c, FromHand: true);
    }

    private static Ability Activated(string line, string costText, string effectText, string self)
    {
        var choices = new List<ChoiceSpec>();
        var cost = Cost(costText, self, choices);
        if (cost == null) return Reminder(AbilityKind.Activated, line);
        string? onlyIf = null;
        if (Regex.Match(effectText, @"\s*Activate only (?<when>[^.]*)\.", RegexOptions.IgnoreCase) is { Success: true } ao)
        {
            onlyIf = ao.Groups["when"].Value switch
            {
                "as a sorcery" => "sorcery",
                "during your turn" => "yourTurn",
                "if two or more creatures entered the battlefield under your control this turn" => "entered2",
                "once each turn" => "once",
                // Sliver Hive: "Activate only if you control a Sliver."
                var w when Regex.Match(w, @"^if you control (?:an?|(?<other>another)) (?<f>[\w -]+)$") is { Success: true } oc && CardFilter.Parse(oc.Groups["f"].Value) is { Loose: false }
                    => (oc.Groups["other"].Success ? "controlOther:" : "control:") + oc.Groups["f"].Value,
                _ => null, // others: up to the player
            };
            effectText = effectText.Remove(ao.Index, ao.Length);
        }
        // Pit Imp: "Activate no more than twice each turn."; Sewer Rats: "... three times each turn."
        var maxPerTurn = 0;
        if (Regex.Match(effectText, @"\s*Activate no more than (?:(?<twice>twice)|(?<n>\w+) times) each turn\.", RegexOptions.IgnoreCase) is { Success: true } nm
            && (nm.Groups["twice"].Success ? 2 : Number(nm.Groups["n"].Value)) is > 0 and var most)
        {
            maxPerTurn = most;
            effectText = effectText.Remove(nm.Index, nm.Length);
        }
        var (effects, all, ok, optional, x) = Effects(effectText, self, choices.Count, choices);
        // Temur Sabertooth: "You may return ... If you do, ...": activating can't be skipped like a trigger, so the pick may be left empty.
        if (optional)
            foreach (var mv in effects.OfType<MoveEffect>().Where(e => e.Need == 1))
                all[mv.What.Slot] = all[mv.What.Slot] with { Min = 0 };
        // Viridian Joiner, Kami of Whispered Hopes: "this creature's power": no trigger's card here, so its own.
        if (x is { EventPower: true } && effectText.Contains("this creature's power")) x = new XCount { SelfPower = true };
        return new Ability(AbilityKind.Activated, line, effects, ok, all, cost, Optional: optional, XFrom: x)
            { OnlyIf = onlyIf, MaxPerTurn = maxPerTurn, FromGraveyard = effects.Any(e => e is ReturnSelfEffect or ReturnSelfToHandEffect) };
    }

    private static AbilityCost? Cost(string text, string self, List<ChoiceSpec> choices)
    {
        if (Regex.Match(text, @"^\[(?<sign>[+−-]?)(?<n>\d+)\]$") is { Success: true } pw)
        {
            var n = int.Parse(pw.Groups["n"].Value);
            return new AbilityCost(null, false, 0, false, false, pw.Groups["sign"].Value is "−" or "-" ? -n : n == 0 ? 0 : n, CounterKind: "loyalty");
        }
        string? mana = null;
        bool tap = false, sacSelf = false, discardSelf = false, sacX = false, discardHand = false, exileSelf = false;
        int life = 0, remove = 0;
        string? counterKind = null;
        ChoiceSpec? sac = null, discard = null, tapOthers = null, removeFrom = null, returnPick = null, exilePick = null;
        foreach (var part in text.Split(", ").Select(p => p.Trim()))
        {
            if (part == "{T}") tap = true;
            else if (Regex.IsMatch(part, @"^(\{[^}T]+\})+$")) mana = part;
            else if (Regex.Match(part, @"^Pay (\d+) life$") is { Success: true } l) life = int.Parse(l.Groups[1].Value);
            else if (Regex.IsMatch(part, $"^Sacrifice {self}$")) sacSelf = true;
            else if (Regex.Match(part, @"^Sacrifice X (?<what>.+)$") is { Success: true } sx)
            {
                sacX = true;
                sac = new ChoiceSpec(ChoiceKind.Card, $"{sx.Groups["what"].Value} to sacrifice (X)", CardFilter.Parse(sx.Groups["what"].Value),
                    Zone.Battlefield, Whose.You, 0, 99);
            }
            else if (Regex.Match(part, @"^Sacrifice (?<n>a|an|another|one|two|three|five) (?<what>.+)$") is { Success: true } s)
            {
                var n = s.Groups["n"].Value == "another" ? 1 : Number(s.Groups["n"].Value) ?? 1;
                sac = new ChoiceSpec(ChoiceKind.Card, $"{s.Groups["what"].Value} to sacrifice", CardFilter.Parse(s.Groups["what"].Value),
                    Zone.Battlefield, Whose.You, n, n, Other: s.Groups["n"].Value == "another");
            }
            else if (Regex.Match(part, @"^Tap (?<n>an|one|two|three|four|five) untapped (?<what>.+?) you control$") is { Success: true } tp)
            {
                var n = Number(tp.Groups["n"].Value) ?? 1;
                tapOthers = new ChoiceSpec(ChoiceKind.Card, $"untapped {tp.Groups["what"].Value} to tap", CardFilter.Parse(tp.Groups["what"].Value),
                    Zone.Battlefield, Whose.You, n, n, Other: true, Untapped: true);
            }
            else if (Regex.Match(part, @"^Remove a counter from an? (?<what>.+?) you control$") is { Success: true } rcf)
                removeFrom = new ChoiceSpec(ChoiceKind.Card, $"{rcf.Groups["what"].Value} to remove a counter from", CardFilter.Parse(rcf.Groups["what"].Value),
                    Zone.Battlefield, Whose.You, 1, 1) { WithCounters = true };
            // Scryb Ranger: "Return a Forest you control to its owner's hand".
            else if (Regex.Match(part, @"^Return (?<n>a|an|one|two) (?<what>.+?) you control to (?:its owner's hand|their owners' hands?)$") is { Success: true } rt
                     && CardFilter.Parse(rt.Groups["what"].Value) is { Loose: false } rtf)
            {
                var n = Number(rt.Groups["n"].Value) ?? 1;
                returnPick = new ChoiceSpec(ChoiceKind.Card, $"{rt.Groups["what"].Value} to return to your hand", rtf, Zone.Battlefield, Whose.You, n, n);
            }
            // Lluwen: "Exile a creature card from your graveyard".
            else if (Regex.Match(part, @"^Exile (?<n>an?|two|three|four|five|six) (?:(?<what>[\w ,/]+?) )?cards? from your graveyard$") is { Success: true } xg
                     && (xg.Groups["what"].Success ? CardFilter.Parse(xg.Groups["what"].Value) : CardFilter.Any) is { Loose: false } xgf
                     && !Regex.IsMatch(xg.Groups["what"].Value, @"\bother\b"))
            {
                var n = Number(xg.Groups["n"].Value) ?? 1;
                exilePick = new ChoiceSpec(ChoiceKind.Card, $"{(xg.Groups["what"].Success ? xg.Groups["what"].Value + " " : "")}card to exile from your graveyard", xgf, Zone.Graveyard, Whose.You, n, n);
            }
            else if (part == "Discard your hand") discardHand = true;
            else if (Regex.IsMatch(part, $@"^Exile {self}$")) exileSelf = true;
            else if (part == "Discard a card")
                discard = new ChoiceSpec(ChoiceKind.Card, "a card to discard", CardFilter.Any, Zone.Hand, Whose.You, 1, 1);
            // Grimoire of the Dead: "Remove three study counters from Grimoire of the Dead and sacrifice it".
            else if (Regex.Match(part, @"^Remove (?<n>a|an|one|two|three) (?<kind>\S+) counters? from " + self + " and sacrifice it$") is { Success: true } rcs)
            {
                remove = Number(rcs.Groups["n"].Value) ?? 1;
                counterKind = rcs.Groups["kind"].Value;
                sacSelf = true;
            }
            else if (Regex.Match(part, @"^Remove (?<n>a|an|one|two|three) (?<kind>\S+) counters? from " + self + "$") is { Success: true } rc)
            {
                remove = Number(rc.Groups["n"].Value) ?? 1;
                counterKind = rc.Groups["kind"].Value;
            }
            else return null;
        }
        if (sac != null) choices.Add(sac);
        if (discard != null) choices.Add(discard);
        if (tapOthers != null) choices.Add(tapOthers);
        if (removeFrom != null) choices.Add(removeFrom);
        if (returnPick != null) choices.Add(returnPick);
        if (exilePick != null) choices.Add(exilePick);
        return new AbilityCost(mana, tap, life, sacSelf, discardSelf, 0, sac, discard, remove, counterKind, tapOthers)
            { SacrificeX = sacX, RemoveCounterFrom = removeFrom, DiscardHand = discardHand, ExileSelf = exileSelf, ReturnToHand = returnPick, ExileFromGraveyard = exilePick };
    }

    private static Ability Triggered(string line, string self)
    {
        var m = Regex.Match(line, @"^(?<when>[^,]+?), (?<effect>.+)$");
        if (!m.Success) return Reminder(AbilityKind.Triggered, line);
        var when = m.Groups["when"].Value;
        var effect = m.Groups["effect"].Value;
        var once = Regex.IsMatch(effect, @"\s*This ability triggers only once each turn\.?");
        effect = Regex.Replace(effect, @"\s*This ability triggers only once each turn\.?", "");
        // Terrasymbiosis: "you may draw that many cards. Do this only once each turn.": once it's been done.
        var onceDone = Regex.IsMatch(effect, @"^you may .+\.\s*Do this only once each turn\.?$", I);
        if (onceDone) effect = Regex.Replace(effect, @"\s*Do this only once each turn\.?$", "");
        // Overwhelming Instinct: "Whenever you attack with three or more creatures": set off by the first attacker,
        // the count is checked as it resolves (once the attackers are all out).
        if (Regex.Match(when, @"^Whenever you attack with (?<n>\w+) or more creatures$") is { Success: true } wa && Number(wa.Groups["n"].Value) is { } wn and > 0)
        {
            var (ae, ac, aok, aopt, ax) = Effects(effect, self, 0, []);
            return new Ability(AbilityKind.Triggered, line, [new IfAttackersEffect(wn, ae)], aok, ac,
                Trigger: new TriggerSpec(TriggerEvent.YouAttack, true, Whose: Whose.You), Optional: aopt, XFrom: ax) { OncePerTurn = once };
        }
        var trigger = TriggerOf(when, self);
        if (trigger == null) return Reminder(AbilityKind.Triggered, line);
        // Kodama of the East Tree: "if it wasn't put onto the battlefield with this ability, ...".
        if (Regex.Match(effect, @"^if it wasn't put onto the battlefield with this ability, (?<rest>.+)$") is { Success: true } npb && trigger.Others)
            (trigger, effect) = (trigger with { NotPutBySelf = true }, npb.Groups["rest"].Value);
        // The Ozolith: "Whenever a creature you control leaves the battlefield, if it had counters on it, ...".
        if (Regex.Match(effect, @"^if it had counters on it, (?<rest>.+)$") is { Success: true } hc)
            (trigger, effect) = (trigger with { HadCounters = true }, hc.Groups["rest"].Value);
        // "if a creature died this turn, ...": doesn't trigger when it isn't so.
        if (Regex.Match(effect, @"^if (?<c>.+?) this turn, (?<rest>.+)$") is { Success: true } ic && TurnCondition(ic.Groups["c"].Value) is { } cond)
        {
            var (te, tc, tok, topt, tx) = Effects(ic.Groups["rest"].Value, self, 0, [], eventCard: trigger.AboutCard, eventDied: trigger.Event == TriggerEvent.Dies);
            return new Ability(AbilityKind.Triggered, line, [new IfTurnEffect(cond, te)], tok, tc, Trigger: trigger, Optional: topt, XFrom: tx);
        }
        // Loyal Subordinate: "if you control your commander, ...".
        if (Regex.Match(effect, @"^if you control your commander, (?<rest>.+)$") is { Success: true } icm)
        {
            var (ce, cc, cok, copt, cx) = Effects(icm.Groups["rest"].Value, self, 0, [], eventCard: trigger.AboutCard, eventDied: trigger.Event == TriggerEvent.Dies);
            return new Ability(AbilityKind.Triggered, line, [new IfTurnEffect("commander", ce)], cok, cc, Trigger: trigger, Optional: copt, XFrom: cx);
        }
        // Josu Vess: "if he was kicked, ...".
        if (Regex.Match(effect, $@"^if (?:(?:it|he|she|they|{self}) was kicked|the gift was promised), (?<rest>.+)$") is { Success: true } ik)
        {
            var (ke, kc, kok, kopt, kx) = Effects(ik.Groups["rest"].Value, self, 0, [], eventCard: trigger.AboutCard, eventDied: trigger.Event == TriggerEvent.Dies);
            return new Ability(AbilityKind.Triggered, line, [new IfKickedEffect(ke)], kok, kc, Trigger: trigger, Optional: kopt, XFrom: kx);
        }
        // "When this creature enters, if you cast it, ..."; The Sibsig Ceremony: "Whenever a creature you control enters, if
        // you cast it, ...".
        if (trigger.Event == TriggerEvent.Enters && Regex.Match(effect, @"^if you cast it, (?<rest>.+)$") is { Success: true } icst)
        {
            var (ce2, cc2, cok2, copt2, cx2) = Effects(icst.Groups["rest"].Value, self, 0, [], eventCard: trigger.AboutCard, eventDied: trigger.Event == TriggerEvent.Dies);
            return new Ability(AbilityKind.Triggered, line, [new IfCastEffect(ce2)], cok2, cc2, Trigger: trigger, Optional: copt2, XFrom: cx2) { OncePerTurn = once };
        }
        // Balduvian Fallen: "it gets +1/+0 until end of turn for each {B} or {R} spent this way": X is how much was.
        if (trigger.Event == TriggerEvent.UpkeepPaid
            && Regex.Match(effect, @"^it gets \+1/\+0 until end of turn for each (?<c>\{[WUBRG]\}(?: or \{[WUBRG]\})*) spent this way\.?$") is { Success: true } spw)
            (trigger, effect) = (trigger with { SpentColors = string.Concat(Regex.Matches(spw.Groups["c"].Value, "[WUBRG]").Select(c => c.Value)) }, "it gets +X/+0 until end of turn");
        // Thought Lash: "that player" is the one who didn't pay, its controller.
        if (trigger.Event == TriggerEvent.UpkeepUnpaid && Regex.IsMatch(effect, @"^that player exiles all cards from their library\.?$"))
            return new Ability(AbilityKind.Triggered, line, [new ExileTopEffect(-1)], true, [], Trigger: trigger);
        // Curse of Chaos: the attacking player does it, as "you".
        if (trigger.ByAttacker)
        {
            effect = Regex.Replace(effect, @"\bthat attacking player (may )?(\w+?)s?\b", "you $1$2", I);
            effect = Regex.Replace(effect, @"\bIf the player does, they (\w+?)s?\b", "If you do, $1", I);
            effect = Regex.Replace(effect, @" of their choice\b", "", I);
        }
        // Sheoldred: "Whenever an opponent draws a card, they lose 2 life": "they" is that player.
        if (trigger is { Event: TriggerEvent.Draws or TriggerEvent.Discards, Whose: not Whose.You })
            effect = Regex.Replace(effect, @"^they (lose|draw|discard|sacrifice|mill|gain)s? ", "that player $1s ", I);
        // Hornet Nest: "Whenever this creature is dealt damage, create that many ...": X is how much.
        if (trigger.Event is TriggerEvent.IsDealtDamage or TriggerEvent.DealsDamage or TriggerEvent.LifeGained or TriggerEvent.DealsCombatDamage
            || trigger is { Event: TriggerEvent.CountersPut, Self: false })
        {
            var many = Regex.Replace(effect, @"\b(draw|mill|put) that many\b", "$1 X", I);
            many = Regex.Replace(many, @"^create that many ", "create X ", I);
            // Spiteful Sliver: "it deals that much damage to target player or planeswalker".
            many = Regex.Replace(many, @"\bdeals that much damage\b", "deals X damage", I);
            // Combat damage (Old Gnawbone: "create that many Treasure tokens"): only when that reads in full, so what's
            // left to do by hand still says "that many".
            if (trigger.Event != TriggerEvent.DealsCombatDamage || many == effect
                || Effects(many, self, 0, [], eventCard: trigger.AboutCard, eventDied: trigger.Event == TriggerEvent.Dies) is { Ok: true } me && !me.Effects.Any(e => e is ByHandEffect))
                effect = many;
        }
        // All Hallow's Eve: "if this card is exiled with a scream counter on it, ...": works from exile.
        if (ExileCountdown(line, effect, trigger, self) is { } countdown) return countdown;
        // Genesis: "At the beginning of your upkeep, if this creature is in your graveyard, ...": works from the graveyard.
        if (Regex.Match(effect, $@"^if (?:this card|this creature|{self}) is in your graveyard, (?<rest>.+)$", I) is { Success: true } igy
            && trigger is { Event: TriggerEvent.Upkeep or TriggerEvent.EndStep or TriggerEvent.DrawStep or TriggerEvent.MainPhase or TriggerEvent.BeginCombat or TriggerEvent.SecondMain })
        {
            var (ge, gc, gok, gopt, gx) = Effects(igy.Groups["rest"].Value, self, 0, []);
            return new Ability(AbilityKind.Triggered, line, ge, gok, gc, Trigger: trigger, Optional: gopt, XFrom: gx) { FromGraveyard = true, OncePerTurn = once };
        }
        // "if you control five or more lands, ...", "if you have 40 or more life, ...".
        if (Regex.Match(effect, @"^if (?<c>[^,]+), (?<rest>.+)$") is { Success: true } isc && StateCondOf(isc.Groups["c"].Value, self) is { } scond)
        {
            // Sarcophagus: "Whenever a creature dies, if Sarcophagus isn't a creature, put a charge counter on it": on Sarcophagus.
            var aboutSelf = Regex.IsMatch(isc.Groups["c"].Value, $@"^{self} ");
            var (se2, sc2, sok, sopt, sx) = Effects(isc.Groups["rest"].Value, self, 0, [], eventCard: trigger.AboutCard && !aboutSelf);
            return new Ability(AbilityKind.Triggered, line, [new IfStateEffect(scond, se2)], sok, sc2, Trigger: trigger, Optional: sopt, XFrom: sx) { OncePerTurn = once };
        }
        // Reaver Drone: "you lose 1 life unless you control another colorless creature".
        if (Regex.Match(effect, @"^(?<rest>you lose \d+ life) unless (?<c>you control .+?)\.?$") is { Success: true } unl
            && StateCondOf(unl.Groups["c"].Value, self) is { Kind: "control", N: 1 } ucond)
        {
            var (ue, uc, uok, uopt, ux) = Effects(unl.Groups["rest"].Value, self, 0, [], eventCard: trigger.AboutCard, eventDied: trigger.Event == TriggerEvent.Dies);
            return new Ability(AbilityKind.Triggered, line, [new IfStateEffect(ucond with { Kind = "controlNone", N = 0 }, ue)], uok, uc, Trigger: trigger, Optional: uopt, XFrom: ux) { OncePerTurn = once };
        }
        // Other intervening "if" conditions: by hand.
        if (effect.StartsWith("if ") && !effect.StartsWith("if that player controls more ")) return new Ability(AbilityKind.Triggered, line, [], false, [], Trigger: trigger);
        // Rupture Spire: "sacrifice it unless you pay {1}"; Treva's Ruins: "... unless you return a non-Lair land you control
        // to its owner's hand"; Court Hussar: "... unless {W} was spent to cast it" (asked: mana spent isn't kept).
        // Resolving it does the "unless"; skipping it sacrifices.
        if (Regex.Match(effect, $@"^sacrifice (?:it|{self}) unless (?<rest>.+?)\.?$", I) is { Success: true } su)
        {
            var rest = su.Groups["rest"].Value;
            Effect[]? keep = null;
            if (Regex.Match(rest, @"^you pay (?<cost>(\{[^}]+\})+)$") is { Success: true } sp) keep = [new PayEffect(sp.Groups["cost"].Value)];
            else if (Regex.IsMatch(rest, @"^\{[WUBRG]\} was spent to cast it$")) keep = [];
            var keepChoices = Array.Empty<ChoiceSpec>();
            if (keep == null && rest.StartsWith("you return ") && Effects(rest["you ".Length..], self, 0, []) is { Ok: true } sr && sr.Effects.All(e => e is not ByHandEffect))
                (keep, keepChoices) = (sr.Effects, sr.Choices);
            if (keep != null)
                return new Ability(AbilityKind.Triggered, line, keep, true, keepChoices, Trigger: trigger) { OnSkip = [new SacrificeSelfEffect()] };
        }
        var (effects, choices, ok, optional, x) = Effects(effect, self, 0, [], eventCard: trigger.AboutCard || trigger.ToCreature,
            spellEvent: trigger.Event is TriggerEvent.Cast or TriggerEvent.ManaSpent, eventDied: trigger.Event == TriggerEvent.Dies);
        return new Ability(AbilityKind.Triggered, line, effects, ok, choices, Trigger: trigger, Optional: optional, XFrom: x) { OncePerTurn = once, OnceIfDone = onceDone };
    }

    /// <summary>Lines of single cards, read whole.</summary>
    private static Ability? Special(string line, string self)
    {
        Match m;
        // Diffusion Sliver, Unsettled Mariner ("you or a permanent you control"), Frost Titan ("this creature"), "equipped creature".
        if ((m = Regex.Match(line, $@"^Whenever (?:(?<self>this \w+|{self})|(?<att>(?:equipped|enchanted) \w+)|(?<you>you or )?(?:an?|(?<other>another)) (?<f>[\w -]+?) you control) becomes the target of a spell or ability an opponent controls, counter (?:it|that spell or ability) unless (?:its controller|that player) pays (?<cost>(?:\{{[^}}]+\}})+)\.?$")).Success
            && (m.Groups["f"].Success ? CardFilter.Parse(m.Groups["f"].Value) : CardFilter.Any) is { Loose: false } ttf)
            return new Ability(AbilityKind.Static, line, [new TargetTaxEffect(ttf, m.Groups["cost"].Value)
                { You = m.Groups["you"].Success, Other = m.Groups["other"].Success, Self = m.Groups["self"].Success, Attached = m.Groups["att"].Success }], true, []);
        // Aradesh, the Founder.
        if (Regex.IsMatch(line, @"^Whenever a creature you control attacks, if it enlisted a creature this combat, the creature that attacked gains double strike until end of turn\. If that creature's power is (?<n>\d+) or greater, draw a card\.?$"))
        {
            var n = int.Parse(Regex.Match(line, @"power is (\d+)").Groups[1].Value);
            return new Ability(AbilityKind.Triggered, line,
                [new IfEnlistedEffect([new GainKeywordsEffect(new CardRef(Event: true), ["double"]), new IfEventPowerEffect(n, [new DrawEffect(Who.You, 1)])])], true, [],
                Trigger: new TriggerSpec(TriggerEvent.Attacks, true, true, CardFilter.Parse("creature") with { CreatureKeyword = "enlist" }, Whose.You));
        }
        // Craig Boone.
        if ((m = Regex.Match(line, $@"^Whenever you attack with (?<n>two|three) or more creatures, put (?<c>\w+) (?<k>\S+) counters on {self}\. When you do, {self} deals damage equal to the number of \k<k> counters on it to up to one target creature unless that creature's controller has {self} deal that much damage to them\.?$")).Success)
        {
            var k = m.Groups["k"].Value;
            var target = new ChoiceSpec(ChoiceKind.Card, "up to one target creature", CardFilter.Parse("creature"), Zone.Battlefield, Whose.Any, 0, 1);
            return new Ability(AbilityKind.Triggered, line,
                [new IfAttackersEffect(Number(m.Groups["n"].Value)!.Value, [new CounterEffect(Number(m.Groups["c"].Value) ?? 1, k, new CardRef(Self: true)),
                    new RecountXEffect(new XCount { SelfCounters = k }), new PunisherDamageEffect(0)])], true, [target],
                Trigger: new TriggerSpec(TriggerEvent.YouAttack, true, Whose: Whose.You));
        }
        // ED-E.
        if ((m = Regex.Match(line, $@"^Whenever you attack, if the number of attacking creatures is greater than the number of (?<k>\S+) counters on {self}, put an? \k<k> counter on it\.?$")).Success)
            return new Ability(AbilityKind.Triggered, line, [new IfAttackersEffect(0, [new CounterEffect(1, m.Groups["k"].Value, new CardRef(Self: true))], m.Groups["k"].Value)], true, [],
                Trigger: new TriggerSpec(TriggerEvent.YouAttack, true, Whose: Whose.You));
        // Desdemona.
        if ((m = Regex.Match(line, $@"^Whenever {self} attacks, target creature card in your graveyard that's an artifact or that has mana value (?<n>\d+) or less gains escape until end of turn\. The escape cost is equal to its mana cost plus exile (?<e>\w+) other cards from your graveyard\.?$")).Success)
        {
            var target = new ChoiceSpec(ChoiceKind.Card, "target creature card in your graveyard (artifact or mana value " + m.Groups["n"].Value + " or less)",
                CardFilter.Parse("creature") with { ArtifactOrMaxMv = int.Parse(m.Groups["n"].Value) }, Zone.Graveyard, Whose.You, 1, 1);
            return new Ability(AbilityKind.Triggered, line, [new EscapeGrantEffect(0, Number(m.Groups["e"].Value) ?? 2)], true, [target],
                Trigger: new TriggerSpec(TriggerEvent.Attacks, true));
        }
        // Paladin Elizabeth Taggerdy (battalion).
        if ((m = Regex.Match(line, $@"^Whenever {self} and at least (?<n>\w+) other creatures attack, (?<rest>.+)$")).Success && Number(m.Groups["n"].Value) is { } bn)
        {
            var rest = m.Groups["rest"].Value;
            var dm = Regex.Match(rest, @"^draw a card, then (?<more>.+)$");
            var (e, c, ok, opt, x) = Effects(dm.Success ? dm.Groups["more"].Value : rest, self, 0, []);
            Effect[] all = dm.Success ? [new DrawEffect(Who.You, 1), .. e] : e;
            return new Ability(AbilityKind.Triggered, line, [new IfAttackersEffect(bn + 1, all)], ok, c, Trigger: new TriggerSpec(TriggerEvent.Attacks, true), Optional: opt, XFrom: x);
        }
        return null;
    }

    /// <summary>Caesar: "Whenever you attack, you may sacrifice another creature. When you do, choose two —" and its
    /// modes: what comes before, then the modes picked (with their targets, left empty for modes not picked).</summary>
    /// <param name="differentPlayers">Vindictive Lich: "Each mode must target a different player."</param>
    private static Ability ModalTrigger(string head, int n, List<string> modes, string self, bool differentPlayers = false, bool unused = false, bool upTo = false)
    {
        var text = head + ". " + string.Join(" ", modes.Select(md => "• " + md));
        var baseAb = Regex.IsMatch(head, @"^(?:When|Whenever|At)\b[^,]*$") ? null : Triggered(head + ".", self);
        TriggerSpec? trigger;
        List<Effect> effects = [];
        List<ChoiceSpec> choices = [];
        var optional = false;
        if (baseAb == null)
        {
            trigger = TriggerOf(head, self);
            if (trigger == null) return Reminder(AbilityKind.Triggered, text);
        }
        else
        {
            if (!baseAb.Supported || baseAb.Trigger == null) return Reminder(AbilityKind.Triggered, text);
            trigger = baseAb.Trigger;
            effects.AddRange(baseAb.Effects);
            choices.AddRange(baseAb.Choices);
            optional = baseAb.Optional;
        }
        var labels = modes.Select(md => Regex.Replace(md, @"^[^—]{1,40} — ", "").TrimEnd('.')).ToArray();
        var slot = choices.Count;
        // n = -1: "choose one or more".
        choices.Add(new ChoiceSpec(ChoiceKind.Mode, upTo ? $"up to {(n == 1 ? "one mode" : $"{n} modes")}" : n == 1 ? "one mode" : n < 0 ? "one or more modes" : $"{n} modes", CardFilter.Any, Zone.Battlefield, Whose.You,
            upTo ? 0 : Math.Max(n, 1), n < 0 ? labels.Length : n) { Labels = labels, DifferentPlayers = differentPlayers, UnusedThisTurn = unused });
        var modeEffects = new List<Effect[]>();
        foreach (var (md, mi) in labels.Select((md, mi) => (md, mi)))
        {
            var at = choices.Count;
            var (e, all, ok, _, x) = Effects(md, self, at, choices);
            if (!ok) return Reminder(AbilityKind.Triggered, text);
            choices = all.Select((c, i) => i >= at ? c with { Min = 0, ForMode = mi + 1, ModeSlot = slot } : c).ToList();
            modeEffects.Add(x is { FromCost: false, FromEvent: false } && e is not [RecountXEffect, ..] ? [new RecountXEffect(x), .. e] : e);
        }
        effects.Add(new ModesEffect(slot, modeEffects.ToArray()) { OncePerTurn = unused });
        return new Ability(AbilityKind.Triggered, text, effects.ToArray(), true, choices.ToArray(), Trigger: trigger, Optional: optional);
    }

    /// <summary>"a creature died" (this turn) and the like: the <see cref="IfTurnEffect"/> condition.</summary>
    private static string? TurnCondition(string c) => c switch
    {
        "a creature died" => "died",
        "you've cast both a creature spell and a noncreature spell" => "bothSpells",
        "a creature card was put into your graveyard from anywhere" => "creatureToGraveyard",
        "you attacked" => "attacked",
        _ when Regex.Match(c, @"^(?<n>\w+) or more creatures died$") is { Success: true } dn && Number(dn.Groups["n"].Value) is { } died => "diedCount:" + died,
        _ when Regex.Match(c, @"^another (?<t>[A-Z]\w+) died under your control$") is { Success: true } dt => "diedType:" + dt.Groups["t"].Value,
        _ => null,
    };

    private static TriggerSpec? TriggerOf(string when, string self)
    {
        Match m;
        // Bloodline Pretender: "Whenever another creature you control of the chosen type enters"; Door of Destinies:
        // "Whenever you cast a spell of the chosen type". Read without it, for what Rules.Fire sets off.
        if ((m = Regex.Match(when, @"^(?<a>When(?:ever)? .+?) of the chosen type(?<b> .+)?$")).Success)
            return TriggerOf(m.Groups["a"].Value + m.Groups["b"].Value, self) is
                { Others: true, Host: false, Filter: not null, OneOrMore: false, Event: TriggerEvent.Enters or TriggerEvent.Dies or TriggerEvent.Attacks
                    or TriggerEvent.LeavesBattlefield or TriggerEvent.Sacrificed or TriggerEvent.BecomesTapped or TriggerEvent.Cast } ct
                ? ct with { ChosenType = true } : null;
        // Path of Ancestry, Pyromancer's Goggles: the mana this card's own {T} ability made (Rules.ManaSpentOn).
        if ((m = Regex.Match(when, @"^When that mana is spent to cast an? (?<f>.+?) spell(?<share> that shares a creature type with your commander)?$")).Success)
            return CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } msf
                ? new(TriggerEvent.ManaSpent, false, true, msf, Whose.You) { SharesCommanderType = m.Groups["share"].Success } : null;
        if (Regex.IsMatch(when, @"^At the beginning of your upkeep$")) return new(TriggerEvent.Upkeep, true, Whose: Whose.You);
        if (Regex.IsMatch(when, @"^At the beginning of (each|each player's) upkeep$")) return new(TriggerEvent.Upkeep, true, Whose: Whose.Any);
        if (Regex.IsMatch(when, @"^At the beginning of combat on your turn$")) return new(TriggerEvent.BeginCombat, true, Whose: Whose.You);
        if (Regex.IsMatch(when, @"^At the beginning of your end step$")) return new(TriggerEvent.EndStep, true, Whose: Whose.You);
        // Black Market: mana for the turn (the pool lasts until the turn ends).
        if (Regex.IsMatch(when, @"^At the beginning of your (?:first|precombat) main phase$")) return new(TriggerEvent.MainPhase, true, Whose: Whose.You);
        // Rose: after combat damage is dealt.
        if (Regex.IsMatch(when, @"^At end of combat on your turn$")) return new(TriggerEvent.EndCombat, true, Whose: Whose.You);
        if (when == "Whenever you attack") return new(TriggerEvent.YouAttack, true, Whose: Whose.You);
        if (when == "Whenever you gain life") return new(TriggerEvent.LifeGained, true);
        // Teferi's Puzzle Box: after that player's draw for the turn (done by hand), see Rules.DrawStep.
        if (Regex.IsMatch(when, @"^At the beginning of each player's draw step$")) return new(TriggerEvent.DrawStep, true, Whose: Whose.Any);
        if (Regex.IsMatch(when, @"^At the beginning of your draw step$")) return new(TriggerEvent.DrawStep, true, Whose: Whose.You);
        if (Regex.IsMatch(when, @"^At the beginning of enchanted player's upkeep$")) return new(TriggerEvent.Upkeep, true) { EnchantedPlayer = true };
        if (Regex.IsMatch(when, @"^Whenever (?:equipped|enchanted) creature deals combat damage to a player$")) return new(TriggerEvent.DealsCombatDamage, false, true, Host: true);
        // Hypnotic Specter: "deals damage" is any damage (Rules.DealtDamage), "deals combat damage" only combat's.
        if ((m = Regex.Match(when, $@"^Whenever {self} deals (?<combat>combat )?damage to (?<who>a player|an opponent)$")).Success)
            return new(TriggerEvent.DealsCombatDamage, true) { AnyDamage = !m.Groups["combat"].Success, ToOpponent = m.Groups["who"].Value == "an opponent" };
        // Mortuary: its owner's graveyard, whoever controlled it.
        if (Regex.IsMatch(when, @"^Whenever a creature is put into your graveyard from the battlefield$"))
            return new(TriggerEvent.Dies, true, true, CardFilter.Parse("creature"), Whose.Any) { OwnerGraveyard = true };
        if (Regex.IsMatch(when, $@"^Whenever a creature dealt damage by {self} this turn dies$")) return new(TriggerEvent.Dies, false, true, CardFilter.Parse("creature"), Whose.Any) { DamagedBySelf = true };
        // Marisi: "that player" is the one dealt the damage.
        if (Regex.IsMatch(when, @"^Whenever a creature you control deals combat damage to a player$"))
            return new(TriggerEvent.DealsCombatDamage, true, true, CardFilter.Parse("creature"), Whose.You);
        if (Regex.IsMatch(when, @"^Whenever one or more creatures you control deal combat damage to a player$"))
            return new(TriggerEvent.CombatDamagePlayer, true, Whose: Whose.You);
        if ((m = Regex.Match(when, @"^Whenever you roll an? (?<n>\d+) or higher$")).Success) return new(TriggerEvent.Rolled, true) { MinRoll = int.Parse(m.Groups["n"].Value) };
        if (when == "Whenever a creature you control exploits a creature") return new(TriggerEvent.Exploits, true, true, CardFilter.Parse("creature"), Whose.You);
        // Sidisi, Undead Vizier: "When Sidisi exploits a creature"; "When this creature exploits a creature".
        if (Regex.IsMatch(when, $@"^When {self} exploits a creature$")) return new(TriggerEvent.Exploits, true);
        // Skullclamp: the creature it was attached to as that died.
        if (when == "Whenever equipped creature dies") return new(TriggerEvent.Dies, false, true, Host: true);
        // Morbid Opportunist.
        if ((m = Regex.Match(when, @"^Whenever one or more other (?<f>[\w -]+?) die$")).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } odf)
            return new(TriggerEvent.Dies, false, true, odf, Whose.Any);
        // MacCready: "Whenever a creature with power 4 or greater attacks you".
        if ((m = Regex.Match(when, @"^Whenever an? (?<f>[\w ]+?) attacks you$")).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } ayf)
            return new(TriggerEvent.Attacks, false, true, ayf, Whose.Opponents) { AttacksYou = true };
        if (Regex.IsMatch(when, @"^At the beginning of (each|the next) end step$")) return new(TriggerEvent.EndStep, true, Whose: Whose.Any);
        if (TriggerMore(when, self) is { } more) return more;
        if (FaceDownTrigger(when, self) is { } fdt) return fdt;
        if (ExploreTrigger(when, self) is { } ext) return ext;
        if (ForetellTrigger(when) is { } fot) return fot;
        if (Regex.IsMatch(when, @"^At the beginning of each opponent's end step$")) return new(TriggerEvent.EndStep, true, Whose: Whose.Opponents);

        // "When this creature enters", "Whenever Grave Titan enters or attacks", "When this creature dies".
        if ((m = Regex.Match(when, $@"^When(?:ever)? {self} (?<what>enters|dies|attacks|leaves the battlefield|enters or attacks|becomes tapped)$")).Success)
            return new(Event(m.Groups["what"].Value), true, AlsoAttacks: m.Groups["what"].Value == "enters or attacks");
        // "Whenever this creature or another Zombie you control enters / dies".
        // Blood Artist: "Whenever this creature or another creature dies" (anyone's).
        if ((m = Regex.Match(when, $@"^Whenever {self} or another (?<filter>.+?)(?<ctl> you control)?(?<with> with [\w ]+?)? (?<what>enters|dies|leaves the battlefield)$")).Success)
            return CardFilter.Parse(m.Groups["filter"].Value + m.Groups["with"].Value) is { Loose: false } f
                ? new(Event(m.Groups["what"].Value), true, true, f, m.Groups["ctl"].Success ? Whose.You : Whose.Any) : null;
        if (when == "Whenever you commit a crime") return new(TriggerEvent.Crime, false, Whose: Whose.You);
        // Scurry Oak.
        if (Regex.IsMatch(when, $@"^Whenever one or more \+1/\+1 counters are put on {self}$")) return new(TriggerEvent.CountersPut, true);
        // Terrasymbiosis: "Whenever you put one or more +1/+1 counters on a creature you control".
        if ((m = Regex.Match(when, @"^Whenever (?:you put one or more \+1/\+1 counters on an? (?<f>[\w ]+?) you control|one or more \+1/\+1 counters are put on an? (?<f>[\w ]+?) you control)$")).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } cpf)
            return new(TriggerEvent.CountersPut, false, true, cpf, Whose.You);
        // Mirkwood Bats: "Whenever you create or sacrifice a token"; "Whenever you create a token".
        if ((m = Regex.Match(when, @"^Whenever you create (?<sac>or sacrifice )?(?:a|an) (?<f>.+)$")).Success)
            return CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } cf
                ? new(TriggerEvent.Created, false, true, cf, Whose.You, AlsoSacrificed: m.Groups["sac"].Success) : null;
        // Lifecrafter's Bestiary: "Whenever you cast a creature spell"; Arasta: "Whenever an opponent casts an instant or sorcery spell".
        if ((m = Regex.Match(when, @"^Whenever (?<who>you|an opponent|a player) casts? (?:a|an) (?<f>.+?) spell$")).Success)
            return CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } sf
                ? new(TriggerEvent.Cast, false, true, sf, m.Groups["who"].Value switch { "you" => Whose.You, "a player" => Whose.Any, _ => Whose.Opponents }) : null;
        // "Whenever a land you control enters" (landfall), "Whenever another creature you control dies", "Whenever a creature dies".
        if ((m = Regex.Match(when, @"^Whenever (?<another>another |a |an )(?<filter>.+?)(?: (?<ctl>you control|an opponent controls|you don't control))?(?<with> with [\w ]+?)? (?<what>enters or attacks|enters|dies|attacks|leaves the battlefield)$")).Success)
        {
            var whose = m.Groups["ctl"].Value switch { "you control" => Whose.You, "" => Whose.Any, _ => Whose.Opponents };
            var another = m.Groups["another"].Value == "another ";
            var filter = CardFilter.Parse(m.Groups["filter"].Value + m.Groups["with"].Value);
            return filter.Loose ? null : new(Event(m.Groups["what"].Value), !another, true, filter, whose,
                AlsoAttacks: m.Groups["what"].Value == "enters or attacks");
        }
        // Legate Lanius: "Whenever an opponent sacrifices a creature"; "Whenever you sacrifice another permanent".
        if ((m = Regex.Match(when, @"^Whenever (?<who>an opponent sacrifices|you sacrifice|a player sacrifices) (?<another>another |a |an )(?<filter>.+)$")).Success)
        {
            var filter = CardFilter.Parse(m.Groups["filter"].Value);
            var whose = m.Groups["who"].Value switch { "you sacrifice" => Whose.You, "a player sacrifices" => Whose.Any, _ => Whose.Opponents };
            return filter.Loose ? null : new(TriggerEvent.Sacrificed, m.Groups["another"].Value != "another " && whose != Whose.Opponents, true, filter, whose);
        }
        return Composed(when, self);
    }

    private static readonly Dictionary<string, Whose> Players = new()
        { ["you"] = Whose.You, ["an opponent"] = Whose.Opponents, ["a player"] = Whose.Any, ["each opponent"] = Whose.Opponents };

    /// <summary>A trigger read as its parts, for what the phrases above don't cover: who or what (this creature,
    /// equipped / enchanted creature, "a Zombie you control", "another creature an opponent controls", you / an
    /// opponent / a player) and what happens to it (enters, dies, attacks, blocks, becomes blocked, becomes tapped, is
    /// turned face up, deals combat damage to a player; draws, discards, casts), or a step ("each combat").</summary>
    private static TriggerSpec? Composed(string when, string self)
    {
        Match m;
        // ---- Steps ("each combat" is when the turn's player starts, like "combat on your turn" above).
        switch (when)
        {
            case "At the beginning of each combat": return new(TriggerEvent.BeginCombat, true, Whose: Whose.Any);
            case "At the beginning of each opponent's upkeep": return new(TriggerEvent.Upkeep, true, Whose: Whose.Opponents);
            case "At the beginning of the end step" or "At the beginning of each player's end step": return new(TriggerEvent.EndStep, true, Whose: Whose.Any);
            case "At the beginning of your second main phase" or "At the beginning of your postcombat main phase"
                or "At the beginning of each of your postcombat main phases":
                return new(TriggerEvent.SecondMain, true, Whose: Whose.You);
        }

        // Teval's Judgment: once for all the cards leaving together (see Rules.AfterAction).
        if (when == "Whenever one or more cards leave your graveyard") return new(TriggerEvent.LeavesGraveyard, true, Whose: Whose.You);
        // ---- Players: "Whenever an opponent draws a card", "Whenever you discard a card", "Whenever you cast a spell".
        if ((m = Regex.Match(when, @"^Whenever (?<who>you|an opponent|a player|each opponent) (?<verb>draws?|discards?) a card$")).Success)
            return new(m.Groups["verb"].Value.StartsWith("draw") ? TriggerEvent.Draws : TriggerEvent.Discards, true, Whose: Players[m.Groups["who"].Value]);
        if ((m = Regex.Match(when, @"^Whenever (?<who>you|an opponent|a player) (?:casts?|casts? or cop(?:y|ies)) (?:a|an) (?:(?<f>.+?) )?spell$")).Success)
        {
            var f = m.Groups["f"].Success ? CardFilter.Parse(m.Groups["f"].Value) : CardFilter.Any;
            return f.Loose ? null : new(TriggerEvent.Cast, false, true, f, Players[m.Groups["who"].Value]);
        }
        // Ulamog: "When you cast this spell".
        if (Regex.IsMatch(when, $@"^When you cast (?:this spell|{self})$")) return new(TriggerEvent.Cast, true);
        // Resounding Thunder: "When you cycle this card".
        if (Regex.IsMatch(when, $@"^When you cycle (?:this card|{self})$")) return new(TriggerEvent.Cycled, true);

        // ---- Cards: subject, then what happens to it.
        m = Regex.Match(when, @"^When(?:ever)? (?<subj>.+?) (?<ev>enters|dies|attacks or blocks|attacks|blocks|becomes blocked|becomes tapped|is turned face up|leaves the battlefield|deals combat damage to (?:a player|an opponent)|deals combat damage to a creature|deals damage|is dealt damage)$");
        if (!m.Success) return null;
        var ev = m.Groups["ev"].Value;
        TriggerEvent e = ev switch
        {
            "enters" => TriggerEvent.Enters,
            "dies" => TriggerEvent.Dies,
            "attacks" or "attacks or blocks" => TriggerEvent.Attacks,
            "blocks" => TriggerEvent.Blocks,
            "becomes blocked" => TriggerEvent.BecomesBlocked,
            "becomes tapped" => TriggerEvent.BecomesTapped,
            "is turned face up" => TriggerEvent.TurnedFaceUp,
            "leaves the battlefield" => TriggerEvent.LeavesBattlefield,
            "is dealt damage" => TriggerEvent.IsDealtDamage,
            "deals damage" or "deals combat damage to a creature" => TriggerEvent.DealsDamage,
            _ => TriggerEvent.DealsCombatDamage,
        };
        var subj = m.Groups["subj"].Value;
        var alsoBlocks = ev == "attacks or blocks";
        var toCreature = ev == "deals combat damage to a creature";
        // Only a card's own or its aura's: no "whenever a creature is dealt damage" yet.
        if (e is TriggerEvent.IsDealtDamage or TriggerEvent.DealsDamage && !Regex.IsMatch(subj, $@"^(?:{self}|enchanted creature|equipped creature)$")) return null;
        if (e == TriggerEvent.IsDealtDamage && !Regex.IsMatch(subj, $"^{self}$")) return null;
        if (Regex.IsMatch(subj, $"^{self}$")) return new(e, true) { AlsoBlocks = alsoBlocks, ToCreature = toCreature, CombatOnly = toCreature };
        // An aura's or equipment's creature: "Whenever equipped creature attacks", "When enchanted creature dies".
        if (Regex.IsMatch(subj, @"^(?:equipped|enchanted) (?:creature|land|permanent|artifact|Vehicle)$")) return new(e, false, true, Host: true) { AlsoBlocks = alsoBlocks, ToCreature = toCreature, CombatOnly = toCreature };
        // "this creature or another Zombie you control", "another creature you control", "a creature an opponent controls".
        var sm = Regex.Match(subj, $@"^(?:(?<self>{self}) or another |(?<another>another )|an? )(?<f>.+?)(?: (?<ctl>you control|an opponent controls|your opponents control|you don't control))?$");
        if (!sm.Success) return null;
        var filter = CardFilter.Parse(sm.Groups["f"].Value);
        if (filter.Loose || filter.Types.Length == 0 && sm.Groups["f"].Value is not ("permanent" or "nontoken permanent")) return null;
        var whose = sm.Groups["ctl"].Value switch { "" => Whose.Any, "you control" => Whose.You, _ => Whose.Opponents };
        // Itself too, unless "another" or only an opponent's.
        return new(e, !sm.Groups["another"].Success && whose != Whose.Opponents, true, filter, whose) { AlsoBlocks = alsoBlocks };
    }

    private static TriggerEvent Event(string what) => what switch
    {
        "enters" => TriggerEvent.Enters,
        "dies" => TriggerEvent.Dies,
        "attacks" => TriggerEvent.Attacks,
        "enters or attacks" => TriggerEvent.Enters, // and AlsoAttacks
        "becomes tapped" => TriggerEvent.BecomesTapped, // Emmara
        _ => TriggerEvent.LeavesBattlefield,
    };

    private static Ability Static(string line, string self)
    {
        var s0 = line.TrimEnd('.');
        Match zm;
        if (StaticMore(line, s0, self) is { } more) return more;
        // ---- Slivers ----
        // Winged Sliver: "All Sliver creatures have flying"; Virulent Sliver: "All Sliver creatures have poisonous 1".
        if ((zm = Regex.Match(s0, @"^All (?<f>[\w -]+?) have (?<kws>[^""]+)$")).Success && zm.Groups["f"].Value != "creatures"
            && GrantedKeywordList(zm.Groups["kws"].Value) is { } agkw && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } agf)
            return new Ability(AbilityKind.Static, line, [new GrantKeywordEffect(agf, false, false, agkw) { AllPlayers = true }], true, []);
        // Lazotep Sliver: "Sliver creatures you control have afflict 2".
        if ((zm = Regex.Match(s0, @"^(?<f>[\w -]+?) you control have (?<kw>(?:poisonous|afflict|toxic) \d+)$")).Success
            && GrantedKeywordList(zm.Groups["kw"].Value) is { } nkw && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } nkf)
            return new Ability(AbilityKind.Static, line, [new GrantKeywordEffect(nkf, false, false, nkw)], true, []);
        // Sliver Legion: "All Sliver creatures get +1/+1 for each other Sliver on the battlefield".
        if ((zm = Regex.Match(s0, @"^All (?<f>[\w -]+?) get (?<p>[+-]\d+)/(?<t>[+-]\d+) for each other (?<po>[\w -]+?) on the battlefield$")).Success
            && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } lgf && CardFilter.Parse(zm.Groups["po"].Value) is { Loose: false } lgpo)
            return new Ability(AbilityKind.Static, line, [new LordEffect(false, lgf, int.Parse(zm.Groups["p"].Value), int.Parse(zm.Groups["t"].Value))
                { AllPlayers = true, PerOther = lgpo }], true, []);
        // Coat of Arms: "Each creature gets +1/+1 for each other creature on the battlefield that shares at least one creature
        // type with it"; Stoneforge Masterwork: "Equipped creature gets +1/+1 for each other creature you control that shares ...".
        if ((zm = Regex.Match(s0, @"^(?<who>Each|Enchanted|Equipped) creature gets (?<p>[+-]\d+)/(?<t>[+-]\d+) for each other creature (?<where>on the battlefield|you control) that shares (?:a|at least one) creature type with it$")).Success)
            return new Ability(AbilityKind.Static, line, [new SharedTypeBoostEffect(int.Parse(zm.Groups["p"].Value), int.Parse(zm.Groups["t"].Value),
                zm.Groups["who"].Value != "Each", zm.Groups["where"].Value == "you control" ? Whose.You : Whose.Any)], true, []);
        // Shifting Sliver: "Slivers can't be blocked except by Slivers".
        if ((zm = Regex.Match(s0, @"^(?<a>[\w -]+?) can't be blocked except by (?<b>[\w -]+?)$")).Success && !Regex.IsMatch(zm.Groups["a"].Value, $"^{self}$")
            && CardFilter.Parse(zm.Groups["a"].Value) is { Loose: false, Types.Length: > 0 } boa && CardFilter.Parse(zm.Groups["b"].Value) is { Loose: false, Types.Length: > 0 } bob)
            return new Ability(AbilityKind.Static, line, [new BlockOnlyByEffect(boa, bob)], true, []);
        // Quick Sliver.
        if ((zm = Regex.Match(s0, @"^Any player may cast (?<f>[\w -]+?) spells as though they had flash$")).Success
            && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } fgf)
            return new Ability(AbilityKind.Static, line, [new FlashGrantEffect(fgf)], true, []);
        // Root Sliver.
        if (s0 == "This spell can't be countered") return new Ability(AbilityKind.Static, line, [new UncounterableEffect(null)], true, []);
        if ((zm = Regex.Match(s0, @"^(?<f>[\w -]+?) spells can't be countered$")).Success && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false, Types.Length: > 0 } ucf)
            return new Ability(AbilityKind.Static, line, [new UncounterableEffect(ucf)], true, []);
        // Hatchery Sliver.
        if ((zm = Regex.Match(s0, @"^Each (?<f>[\w -]+?) spell you cast has replicate\. The replicate cost is equal to its mana cost$")).Success
            && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } rgf)
            return new Ability(AbilityKind.Static, line, [new ReplicateGrantEffect(rgf)], true, []);
        // Sliver Gravemother: the game doesn't enforce the legend rule anyway.
        if (Regex.IsMatch(s0, @"^The ""legend rule"" doesn't apply to ")) return new Ability(AbilityKind.Static, line, [new NothingEffect()], true, []);
        if ((zm = Regex.Match(s0, @"^Each (?<f>[\w -]+?) card in your graveyard has encore \{X\}, where X is its mana value$")).Success
            && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } egf2)
            return new Ability(AbilityKind.Static, line, [new GrantAbilityEffect(egf2, false, [Rules.Encore("{X}")]) { FromGraveyard = true }], true, []);
        // Shock lands: "As this land enters, you may pay 2 life. If you don't, it enters tapped."
        if ((zm = Regex.Match(s0, $@"^As {self} enters, you may pay (?<n>\d+) life\. If you don't, (?:it|{self}) enters tapped$")).Success)
            return new Ability(AbilityKind.Static, line, [new EntersTappedEffect(null, 0) { PayLife = int.Parse(zm.Groups["n"].Value) }], true, []);
        // Morphic Pool: "This land enters tapped unless you have two or more opponents."
        if ((zm = Regex.Match(s0, $@"^{self} enters tapped unless you have (?<n>\w+) or more opponents$")).Success && Number(zm.Groups["n"].Value) is { } mon)
            return new Ability(AbilityKind.Static, line, [new EntersTappedEffect(null, 0) { MinOpponents = mon }], true, []);
        // Phyrexian Processor: "As this artifact enters, pay any amount of life." Picked on the phone as it enters.
        if (Regex.IsMatch(s0, $@"^As {self} enters, pay any amount of life$"))
            return new Ability(AbilityKind.Triggered, line, [new PayLifeAsEntersEffect(0)], true,
                [new ChoiceSpec(ChoiceKind.Mode, "how much life to pay", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1) { LifeAmount = true }],
                Trigger: new TriggerSpec(TriggerEvent.Enters, true));
        // Cavern of Souls: "As this land enters, choose a creature type."
        if (Regex.IsMatch(s0, $@"^As {self} enters, choose a creature type$"))
            return new Ability(AbilityKind.Triggered, line, [new ChooseTypeEffect(0)], true,
                [new ChoiceSpec(ChoiceKind.CreatureType, "a creature type", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)], Trigger: new TriggerSpec(TriggerEvent.Enters, true));
        // No hand size is kept by the game anyway.
        if (s0 == "You have no maximum hand size") return new Ability(AbilityKind.Static, line, [new NothingEffect()], true, []);
        // The Golden Throne, Exquisite Archangel: "If you would lose the game, instead exile this and your life total becomes 1."
        if ((zm = Regex.Match(s0, $@"^If you would lose the game, instead exile {self} and your life total becomes (?:(?<n>\d+)|(?<start>equal to your starting life total))$")).Success)
            return new Ability(AbilityKind.Static, line, [new LoseInsteadEffect(zm.Groups["start"].Success ? 0 : int.Parse(zm.Groups["n"].Value))], true, []);
        if (s0 == "If an opponent would gain life, that player loses that much life instead") return new Ability(AbilityKind.Static, line, [new TaintedRemedyEffect()], true, []);
        if (s0 == "You may spend mana as though it were mana of any color") return new Ability(AbilityKind.Static, line, [new AnyColorSpendEffect()], true, []);
        if (s0 == "You may pay {0} rather than pay the echo cost for permanents you control") return new Ability(AbilityKind.Static, line, [new FreeEchoEffect()], true, []);
        if (s0 == "Once each turn, you may pay {0} rather than pay the mana cost for a colorless spell you cast from your hand")
            return new Ability(AbilityKind.Static, line, [new FreeColorlessEffect()], true, []);
        if ((zm = Regex.Match(s0, @"^(?<f>[\w ]+?) spells you cast cost \{(?<n>\d+)\} less to cast$")).Success && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } crf)
            return new Ability(AbilityKind.Static, line, [new CostReduceEffect(crf, int.Parse(zm.Groups["n"].Value))], true, []);
        if ((zm = Regex.Match(s0, @"^Spells you cast of the chosen type cost \{(?<n>\d+)\} less to cast$")).Success)
            return new Ability(AbilityKind.Static, line, [new CostReduceEffect(null, int.Parse(zm.Groups["n"].Value)) { ChosenType = true }], true, []);
        if ((zm = Regex.Match(s0, @"^(?<f>[\w ]+?) spells you cast have affinity for artifacts$")).Success && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } aff)
            return new Ability(AbilityKind.Static, line, [new AffinityGrantEffect(aff)], true, []);
        if ((zm = Regex.Match(s0, $@"^{self} gets (?<p>[+-]\d+)/(?<t>[+-]\d+) as long as you control an? (?<f>[\w ]+)$")).Success && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } cbf)
            return new Ability(AbilityKind.Static, line, [new ControlBoostEffect(cbf, int.Parse(zm.Groups["p"].Value), int.Parse(zm.Groups["t"].Value))], true, []);
        // Ruxa.
        if ((zm = Regex.Match(s0, @"^Creatures you control with no abilities get (?<p>[+-]\d+)/(?<t>[+-]\d+)$")).Success)
            return new Ability(AbilityKind.Static, line, [new LordEffect(false, CardFilter.Parse("creature with no abilities"), int.Parse(zm.Groups["p"].Value), int.Parse(zm.Groups["t"].Value))], true, []);
        if (s0 == "For each creature you control with no abilities, you may have that creature assign its combat damage as though it weren't blocked")
            return new Ability(AbilityKind.Static, line, [new UnblockedDamageEffect(CardFilter.Parse("creature with no abilities"))], true, []);
        // Ward of Bones (both lines: creatures, artifacts, enchantments, lands).
        if (s0 == "Each opponent who controls more creatures than you can't cast creature spells. The same is true for artifacts and enchantments")
            return new Ability(AbilityKind.Static, line, [new WardOfBonesEffect()], true, []);
        if (s0 == "Each opponent who controls more lands than you can't play lands") return new Ability(AbilityKind.Static, line, [new NothingEffect()], true, []);
        // Gisa and Geralf: "Once during each of your turns, you may cast a Zombie creature spell from your graveyard".
        if ((zm = Regex.Match(s0, @"^Once during each of your turns, you may cast an? (?<f>.+?) spell from your graveyard$")).Success
            && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } gcf)
            return new Ability(AbilityKind.Static, line, [new GraveyardCastStaticEffect(gcf)], true, []);
        // Scourge of Nel Toth: "You may cast this creature from your graveyard by paying {B}{B} and sacrificing two
        // creatures rather than paying its mana cost": an ability used from the graveyard.
        if ((zm = Regex.Match(s0, $@"^You may cast {self} from your graveyard by paying (?<mana>(?:\{{[^}}]+\}})+) and sacrificing (?<n>\w+) (?<what>.+?) rather than paying its mana cost$")).Success
            && Number(zm.Groups["n"].Value) is { } scn && scn > 0)
        {
            var sac = new ChoiceSpec(ChoiceKind.Card, $"{zm.Groups["what"].Value} to sacrifice", CardFilter.Parse(zm.Groups["what"].Value), Zone.Battlefield, Whose.You, scn, scn);
            return new Ability(AbilityKind.Activated, line, [new CastSelfFromGraveyardEffect()], true, [sac],
                new AbilityCost(zm.Groups["mana"].Value, false, 0, false, false, 0, sac)) { FromGraveyard = true };
        }
        // Unbreathing Horde.
        if ((zm = Regex.Match(s0, $@"^{self} enters with a \+1/\+1 counter on it for each other (?<f>\w+) you control and each (?<f2>\w+) card in your graveyard$")).Success
            && zm.Groups["f"].Value == zm.Groups["f2"].Value)
            return new Ability(AbilityKind.Static, line, [new EntersWithCountersEffect(0, "+1/+1") { PerOther = CardFilter.Parse(zm.Groups["f"].Value), AlsoGraveyard = true }], true, []);
        if ((zm = Regex.Match(s0, $@"^{self} enters with a \+1/\+1 counter on it for each (?<f>[\w ]+?) card in your graveyard$")).Success
            && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } egf)
            return new Ability(AbilityKind.Static, line, [new EntersWithCountersEffect(0, "+1/+1") { PerGraveyard = egf }], true, []);
        // Phantom Centaur: the same as Unbreathing Horde's, in two sentences.
        if (Regex.IsMatch(s0, $@"^If damage would be dealt to {self}, prevent that damage\. Remove a \+1/\+1 counter from {self}$")
            || Regex.IsMatch(s0, $@"^If {self} would be dealt damage, prevent that damage and remove a \+1/\+1 counter from it$"))
            return new Ability(AbilityKind.Static, line, [new PreventDamageEffect()], true, []);
        // Dark Matter Manipulator: "This creature gets +2/+0 for every seven cards in your graveyard".
        if ((zm = Regex.Match(s0, $@"^{self} gets (?<p>[+-]\d+)/(?<t>[+-]\d+) for every (?<n>\w+) cards in your graveyard$")).Success && Number(zm.Groups["n"].Value) is { } every and > 0)
            return new Ability(AbilityKind.Static, line, [new GraveyardBoostEffect(int.Parse(zm.Groups["p"].Value), int.Parse(zm.Groups["t"].Value), every)], true, []);
        // Heraldic Banner: "As this artifact enters, choose a color." Picked on the phone as it enters.
        if (Regex.IsMatch(s0, $@"^As {self} enters, choose a colou?r$"))
            return new Ability(AbilityKind.Triggered, line, [new ChooseColorEffect(0)], true,
                [new ChoiceSpec(ChoiceKind.Color, "a color", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)], Trigger: new TriggerSpec(TriggerEvent.Enters, true));
        if ((zm = Regex.Match(s0, @"^(?<filter>.+?) you control of the chosen colou?r get (?<p>[+-]\d+)/(?<t>[+-]\d+)$")).Success
            && CardFilter.Parse(zm.Groups["filter"].Value) is { Loose: false } ccf)
            return new Ability(AbilityKind.Static, line, [new LordEffect(false, ccf, int.Parse(zm.Groups["p"].Value), int.Parse(zm.Groups["t"].Value)) { ChosenColor = true }], true, []);
        // Choked Estuary: "As this land enters, you may reveal an Island or Swamp card from your hand. If you don't, this land enters tapped."
        if ((zm = Regex.Match(s0, $@"^As {self} enters, you may reveal an? (?<f>.+?) card from your hand\. If you don't, {self} enters tapped$")).Success
            && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } rvf)
            return new Ability(AbilityKind.Static, line, [new EntersTappedEffect(null, 0) { RevealFromHand = rvf }], true, []);
        // Anger: "As long as this card is in your graveyard and you control a Mountain, creatures you control have haste".
        if (Regex.Match(s0, $@"^As long as (?:this card|{self}) is in your graveyard(?: and you control an? (?<f>[\w ]+?))?, creatures you control have (?<kws>[^""]+)$") is { Success: true } gyk
            && KeywordList(gyk.Groups["kws"].Value) is { } gykw)
        {
            var cond = gyk.Groups["f"].Success && CardFilter.Parse(gyk.Groups["f"].Value) is { Loose: false } gyf ? new StaticCondition("control", 0, gyf) : null;
            if (cond != null || !gyk.Groups["f"].Success)
                return new Ability(AbilityKind.Static, line, [new GrantKeywordEffect(CardFilter.Parse("creature"), false, false, gykw) { Condition = cond, FromGraveyard = true }], true, []);
        }
        // Lignify: "Enchanted creature is a Treefolk with base power and toughness 0/4 and loses all abilities"; Darksteel
        // Mutation: "... is an Insect artifact creature with base power and toughness 0/1 and has indestructible, and it loses
        // all other abilities, card types, and creature types"; Kenrith's Transformation: "Enchanted creature loses all
        // abilities and is a green Elk creature with base power and toughness 3/3".
        if (((zm = Regex.Match(s0, @"^Enchanted creature is an? (?<desc>[\w ]+?) with base power and toughness (?<p>\d+)/(?<t>\d+)(?: and has (?<kws>[\w ]+?))?,? and (?:it )?loses all (?:other )?abilities(?<types>, card types, and creature types)?$")).Success
             || (zm = Regex.Match(s0, @"^Enchanted creature loses all abilities and is an? (?<desc>[\w ]+?) with base power and toughness (?<p>\d+)/(?<t>\d+)$")).Success)
            && Regex.Match(zm.Groups["desc"].Value, @"^(?:(?<c>colorless|(?:white|blue|black|red|green)(?: and (?:white|blue|black|red|green))?) )?(?<sub>[A-Z]\w*(?: [A-Z]\w*)*)(?<ct> artifact creature| creature)?$") is { Success: true } bd
            && (!zm.Groups["kws"].Success || KeywordList(zm.Groups["kws"].Value) is not null))
        {
            var ct = bd.Groups["ct"].Value.Trim();
            var types = zm.Groups["types"].Success ? string.Join(" ", ct.Split(' ').Select(w => char.ToUpperInvariant(w[0]) + w[1..])) : null;
            if (zm.Groups["types"].Success && ct == "") types = "Creature";
            return new Ability(AbilityKind.Static, line, [new BecomeAttachedEffect(bd.Groups["sub"].Value, int.Parse(zm.Groups["p"].Value), int.Parse(zm.Groups["t"].Value),
                bd.Groups["c"].Success ? ColorLetters(bd.Groups["c"].Value) : null, types,
                zm.Groups["kws"].Success ? KeywordList(zm.Groups["kws"].Value) : null)], true, []);
        }
        // Song of the Dryads: "Enchanted permanent is a colorless Forest land".
        if ((zm = Regex.Match(s0, @"^Enchanted permanent is a colorless (?<t>Plains|Island|Swamp|Mountain|Forest) land$")).Success)
            return new Ability(AbilityKind.Static, line, [new BecomeAttachedEffect(zm.Groups["t"].Value, 0, 0, "") { Land = true }], true, []);
        if (s0 == "You control enchanted permanent" || s0 == "You control enchanted creature")
            return new Ability(AbilityKind.Static, line, [new ControlEnchantedEffect()], true, []);
        if (Regex.IsMatch(s0, $@"^Creatures with power less than {self}'s power can't block creatures you control$"))
            return new Ability(AbilityKind.Static, line, [new SmallCantBlockEffect()], true, []);
        if ((zm = Regex.Match(s0, @"^Creatures can't attack you unless their controller pays (?<cost>(?:\{[^}]+\})+) for each creature they control that's attacking you$")).Success)
            return new Ability(AbilityKind.Static, line, [new AttackTaxEffect(zm.Groups["cost"].Value)], true, []);
        if ((zm = Regex.Match(s0, @"^If there are (?<n>\w+) or more (?<f>[\w ]+?) cards total in all graveyards, this spell costs \{(?<x>\d+)\} less to cast$")).Success
            && Number(zm.Groups["n"].Value) is { } scn2 && CardFilter.Parse(zm.Groups["f"].Value) is { Loose: false } scf)
            return new Ability(AbilityKind.Static, line, [new SelfCostReduceEffect(int.Parse(zm.Groups["x"].Value), scf, scn2)], true, []);
        // Concordant Crossroads: "All creatures have haste".
        if (Regex.Match(s0, @"^All creatures have (?<kws>[^""]+)$") is { Success: true } ack && KeywordList(ack.Groups["kws"].Value) is { } ackw)
            return new Ability(AbilityKind.Static, line, [new GrantKeywordEffect(CardFilter.Parse("creature"), false, false, ackw) { AllPlayers = true }], true, []);
        // "Rats you control have deathtouch".
        // Innkeeper's Talent: "Permanents you control with counters on them have ward {1}".
        if (Regex.Match(s0, @"^(?<other>Other )?(?<filter>.+?) you control(?<with> with (?:a |one or more )?(?:\S+ )?counters? on them)? have (?<kws>[^""]+)$") is var gk && gk.Success
            && GrantedKeywordList(gk.Groups["kws"].Value) is { } gkw && CardFilter.Parse(gk.Groups["filter"].Value + gk.Groups["with"].Value) is { Loose: false } gf)
            return new Ability(AbilityKind.Static, line, [new GrantKeywordEffect(gf, gk.Groups["other"].Success, false, gkw)], true, []);
        // Slivdrazi Monstrosity: "Slivers you control have devoid and annihilator 1": devoid is done, the rest is up to the player.
        if (gk.Success && Regex.Match(gk.Groups["kws"].Value, @"^devoid and ") is { Success: true }
            && CardFilter.Parse(gk.Groups["filter"].Value + gk.Groups["with"].Value) is { Loose: false } dgf)
            return new Ability(AbilityKind.Static, line, [new GrantKeywordEffect(dgf, gk.Groups["other"].Success, false, ["devoid"])], false, []);
        // "Equipped creature has trample", "Enchanted creature gets +1/+1 and has flying".
        if (Regex.Match(s0, @"^(?:Enchanted|Equipped) creature (?:gets (?<p>[+-]\d+)/(?<t>[+-]\d+),? and )?has (?<kws>[^""]+)$") is { Success: true } ak
            && KeywordList(ak.Groups["kws"].Value) is { } akw)
        {
            Effect[] e = ak.Groups["p"].Success
                ? [new AttachedBoostEffect(int.Parse(ak.Groups["p"].Value), int.Parse(ak.Groups["t"].Value)), new GrantKeywordEffect(null, false, true, akw)]
                : [new GrantKeywordEffect(null, false, true, akw)];
            return new Ability(AbilityKind.Static, line, e, true, []);
        }
        var a = StaticCore(line, self);
        // "Other Elves you control get +1/+1 and have vigilance": the keywords too.
        if (a.Effects is [LordEffect lord] && Regex.Match(s0, @" and have (?<kws>[^""]+)$") is { Success: true } lk && KeywordList(lk.Groups["kws"].Value) is { } lkw)
            return a with { Effects = [lord, new GrantKeywordEffect(lord.Filter, lord.Other, false, lkw)] };
        if (!a.Supported && StaticParts(s0, self) is { } parts) return new Ability(AbilityKind.Static, line, parts, true, []);
        return a;
    }

    /// <summary>What a static ability, or how much mana a card makes, may depend on ("you control your commander"). Null: not understood.</summary>
    internal static StaticCondition? Condition(string c)
    {
        if (Regex.Match(c, @"^there are (?<n>\w+) or more cards in your graveyard$") is { Success: true } g && Number(g.Groups["n"].Value) is { } gn)
            return new StaticCondition("graveyard", gn);
        if (c == "you control your commander") return new StaticCondition("commander");
        if (c is "this permanent is a creature" or "it's a creature") return new StaticCondition("selfCreature");
        if (Regex.IsMatch(c, @"^(?:this (?:permanent|artifact|Spacecraft)|it) isn't a creature$")) return new StaticCondition("selfNotCreature");
        if (Regex.Match(c, OpponentPoisoned) is { Success: true } op) return new StaticCondition("opponentPoison", op.Groups["n"].Success ? Number(op.Groups["n"].Value) ?? 1 : 1);
        if (c == "you have the city's blessing") return new StaticCondition("blessing");
        if (Regex.Match(c, @"^you control (?:an?|(?<other>another)) (?<f>[\w ]+)$") is { Success: true } cm && CardFilter.Parse(cm.Groups["f"].Value) is { Loose: false } cf)
            return new StaticCondition("control", Filter: cf) { Other = cm.Groups["other"].Success };
        // "four or more creatures"
        if (Regex.Match(c, @"^you control (?<n>\w+) or more (?<f>[\w ]+)$") is { Success: true } many && Number(many.Groups["n"].Value) is { } mn
            && CardFilter.Parse(many.Groups["f"].Value) is { Loose: false } mf)
            return new StaticCondition("control", mn, mf);
        // "an Urza's Mine and an Urza's Tower": both words (Processing Plant is an Ulamog's Power-Plant).
        if (Regex.Match(c, @"^you control an Urza's (?<a>Mine|Tower|Power-Plant) and an Urza's (?<b>Mine|Tower|Power-Plant)$") is { Success: true } both)
        {
            static StaticCondition Urzas(string type) => new("control", Filter: CardFilter.Any with { Types = ["Urza's", type] });
            return Urzas(both.Groups["a"].Value) with { And = Urzas(both.Groups["b"].Value) };
        }
        return null;
    }

    /// <summary>Statics read as parts: who ("this creature", enchanted / equipped creature, "other Zombies you control"),
    /// a +P/+T and keywords, "for each ...", "as long as ..." (before or after); or "can't attack / block".</summary>
    private static Effect[]? StaticParts(string s, string self)
    {
        Match m;
        // "This creature can't block", "Enchanted creature can't attack or block, and its activated abilities can't be activated".
        if ((m = Regex.Match(s, $@"^(?<who>{self}|Enchanted creature|Enchanted permanent|Equipped creature) can't (?<what>attack or block|attack|block)(?<ab>,? and its activated abilities can't be activated(?: unless they're mana abilities)?)?$")).Success)
        {
            var what = m.Groups["what"].Value;
            return [new CantEffect(!Regex.IsMatch(m.Groups["who"].Value, $"^{self}$"), what.Contains("attack"), what.Contains("block"), m.Groups["ab"].Success)];
        }
        StaticCondition? cond = null;
        if ((m = Regex.Match(s, @"^As long as (?<c>.+?), (?<rest>.+)$")).Success)
        {
            if (Condition(m.Groups["c"].Value) is not { } c0) return null;
            (cond, s) = (c0, m.Groups["rest"].Value);
        }
        else if ((m = Regex.Match(s, @"^(?<rest>.+?) as long as (?<c>.+)$")).Success)
        {
            if (Condition(m.Groups["c"].Value) is not { } c0) return null;
            (cond, s) = (c0, m.Groups["rest"].Value);
        }
        // Staff of Titania: "Equipped creature gets +X/+X, where X is the number of Forests you control": +1/+1 for each.
        StaticCount? xPer = null;
        if ((m = Regex.Match(s, @"^(?<head>.+? gets? )\+X/\+X, where X is (?<x>.+)$")).Success)
        {
            if (XOf(m.Groups["x"].Value) is not { } sx) return null;
            (xPer, s) = (new StaticCount("x") { X = sx }, m.Groups["head"].Value + "+1/+1");
        }
        // "This creature has haste as long as you control another colorless creature".
        if (cond != null && (m = Regex.Match(s, $@"^(?:{self}|it) has (?<kws>[^""]+)$")).Success)
            return GrantedKeywordList(m.Groups["kws"].Value) is { } skw ? [new GrantKeywordEffect(null, false, false, skw) { Condition = cond, OnlySelf = true }] : null;
        // Thunderfoot Baloth: "this creature gets +2/+2 and other creatures you control get +2/+2 and have trample".
        var effects = new List<Effect>();
        foreach (var part in Regex.Split(s, @" and (?=(?:other |each )?[\w ]*?(?:creatures?|permanents?)\b[\w ]*? (?:you control )?gets? )"))
        {
            m = Regex.Match(part, $@"^(?<who>.+?) gets? (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: and (?:have|has) (?<kws>[^""]+?))?(?: for each (?<per>.+))?$");
            if (!m.Success) return null;
            StaticCount? per = xPer;
            if (m.Groups["per"].Success && Count(m.Groups["per"].Value) is not { } pc) return null;
            else if (m.Groups["per"].Success) per = Count(m.Groups["per"].Value);
            var (p, t) = (int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value));
            var who = m.Groups["who"].Value;
            string[]? kws = m.Groups["kws"].Success ? KeywordList(m.Groups["kws"].Value) : null;
            if (m.Groups["kws"].Success && kws == null) return null;
            if (Regex.IsMatch(who, $"^{self}$"))
            {
                if (kws != null) return null;
                effects.Add(new StatBoostEffect("self", p, t) { Condition = cond, Per = per });
            }
            else if (Regex.IsMatch(who, @"^(?:Enchanted|Equipped) creature$"))
            {
                effects.Add(new StatBoostEffect("attached", p, t) { Condition = cond, Per = per });
                if (kws != null) effects.Add(new GrantKeywordEffect(null, false, true, kws) { Condition = cond });
            }
            else if (Regex.Match(who, @"^(?<other>[Oo]ther )?(?<f>[\w ]+?) you control$") is { Success: true } gm
                     && CardFilter.Parse(gm.Groups["f"].Value) is { Loose: false } gf)
            {
                effects.Add(new StatBoostEffect("group", p, t, gf, gm.Groups["other"].Success) { Condition = cond, Per = per });
                if (kws != null) effects.Add(new GrantKeywordEffect(gf, gm.Groups["other"].Success, false, kws) { Condition = cond });
            }
            else return null;
        }
        return effects.Count > 0 ? effects.ToArray() : null;

        static StaticCount? Count(string per) => per switch
        {
            "card in your hand" => new StaticCount("hand"),
            "card in your hand and each foretold card you own in exile" => new StaticCount("x") { X = new XCount(Hand: true) { Foretold = true } },
            "card in your graveyard" => new StaticCount("graveyard"),
            "time you've cast your commander from the command zone this game" => new StaticCount("commanderCasts"),
            _ when Regex.Match(per, @"^(?<f>[\w ]+?) you control$") is { Success: true } pm && CardFilter.Parse(pm.Groups["f"].Value) is { Loose: false } pf
                => new StaticCount("control", pf),
            // "color among permanents you control", "creature card in your graveyard", "Elf on the battlefield".
            _ when XOf("the number of " + Plural(per)) is { } px
                => new StaticCount("x") { X = px },
            _ => null,
        };
    }

    private static Ability StaticCore(string line, string self)
    {
        Match m;
        var s = line.TrimEnd('.');
        // Lords: "Other Zombie creatures you control get +1/+1", "Creature tokens you control get +1/+1 and have vigilance".
        // Chitterspitter: "Squirrels you control get +1/+1 for each acorn counter on this artifact".
        if ((m = Regex.Match(s, $@"^(?<other>Other )?(?<filter>.+?) you control get (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: for each (?<kind>\S+) counter on {self})?(?: and .*)?$")).Success)
        {
            var filter = CardFilter.Parse(m.Groups["filter"].Value); // only ever applied to creatures
            if (filter.Loose) return Reminder(AbilityKind.Static, line);
            return new Ability(AbilityKind.Static, line,
                [new LordEffect(m.Groups["other"].Success, filter, int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value))
                    { PerCounter = m.Groups["kind"].Success ? m.Groups["kind"].Value : null }], true, []);
        }
        // Nut Collector: "All Squirrels get +2/+2 as long as there are seven or more cards in your graveyard".
        if ((m = Regex.Match(s, @"^All (?<filter>.+?) get (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: as long as there are (?<n>\w+) or more cards in your graveyard)?$")).Success
            && CardFilter.Parse(m.Groups["filter"].Value) is { Loose: false } allf)
            return new Ability(AbilityKind.Static, line, [new LordEffect(false, allf, int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value))
                { AllPlayers = true, MinGraveyard = m.Groups["n"].Success ? Number(m.Groups["n"].Value) ?? 0 : 0 }], true, []);
        // Squirrel Mob: "This creature gets +1/+1 for each other Squirrel on the battlefield".
        if ((m = Regex.Match(s, $@"^{self} gets (?<p>[+-]\d+)/(?<t>[+-]\d+) for each (?<other>other )?(?<f>[\w -]+?) (?<where>on the battlefield|you control)$")).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } sbf)
            return new Ability(AbilityKind.Static, line, [new SelfBoostEffect(sbf, int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value),
                m.Groups["other"].Success, m.Groups["where"].Value == "you control" ? Whose.You : Whose.Any)], true, []);
        // Chatterfang, Peregrin Took.
        if ((m = Regex.Match(s, @"^If one or more tokens would be created under your control, those tokens plus (?:that many (?<many>.+?) tokens|an additional (?<one>.+?) token) are created instead$")).Success
            && Token(m.Groups["many"].Success ? m.Groups["many"].Value : m.Groups["one"].Value) is { } extraLabel)
            return new Ability(AbilityKind.Static, line, [new TokenExtraEffect(extraLabel, m.Groups["many"].Success)], true, []);
        // Squirrel Nest: "Enchanted land has "{T}: Create a 1/1 green Squirrel creature token."" (tapping the land);
        // Animal Friend: "Enchanted creature has "Whenever this creature attacks, ..."" (when its creature does).
        if ((m = Regex.Match(line, @"^(?:Enchanted|Equipped) (?:land|creature|permanent|artifact) has ""(?<inner>.+)""\.?$")).Success)
        {
            var inner = m.Groups["inner"].Value;
            if (ActivatedSplit(inner) is { } gs)
            {
                var ga = Activated(line, gs.Cost, gs.Effect, "(?:this land|this creature|this permanent|this artifact)");
                return ga.Cost is { Tap: true } gc ? ga with { Cost = gc with { Tap = false, TapHost = true } } : Reminder(AbilityKind.Static, line);
            }
            if (Regex.IsMatch(inner, @"^You may look at the top card of your library any time\.?$"))
                return new Ability(AbilityKind.Static, line, [new LookTopEffect { Attached = true }], true, []);
            if (Regex.IsMatch(inner, @"^When(?:ever)? this creature (?:attacks|dies|deals combat damage to a player)"))
            {
                var gt = Triggered(inner, "this creature");
                // Glowcap Lantern: "it explores": the creature, not the equipment.
                if (gt.Effects.Any(e => e is ExploreEffect { Who.Self: true }))
                    gt = gt with { Effects = gt.Effects.Select(e => e is ExploreEffect { Who.Self: true } ee ? ee with { Who = new CardRef(Event: true) } : e).ToArray() };
                return gt.Trigger is { } tt ? gt with { Text = line, Trigger = tt with { Self = false, Others = true, Host = true } } : Reminder(AbilityKind.Static, line);
            }
            // Verdant Embrace: "Enchanted creature ... has "At the beginning of each upkeep, create a 1/1 green Saproling
            // creature token."": the aura's, while it's attached, done by the enchanted creature's controller.
            if (inner.StartsWith("At the beginning of "))
            {
                var gt = Triggered(inner, "this creature");
                return gt.Supported && gt.Trigger is { Event: TriggerEvent.Upkeep or TriggerEvent.EndStep or TriggerEvent.DrawStep or TriggerEvent.MainPhase or TriggerEvent.BeginCombat or TriggerEvent.SecondMain } tt
                    ? gt with { Text = line, Trigger = tt with { Host = true } } : Reminder(AbilityKind.Static, line);
            }
            return Reminder(AbilityKind.Static, line);
        }
        // Cloakwood Hermit: "Commander creatures you own have "At the beginning of your end step, if ...": on the
        // Hermit, while a commander creature of yours is out.
        if ((m = Regex.Match(line, @"^Commander creatures you own have ""(?<inner>At the beginning of your end step, .+)""\.?$")).Success)
        {
            var ct = Triggered(m.Groups["inner"].Value, self);
            return ct.Effects is [IfTurnEffect { Condition: "creatureToGraveyard" } ite]
                ? ct with { Text = line, Effects = [ite with { Condition = "commanderCreatureToGraveyard" }] }
                : Reminder(AbilityKind.Static, line);
        }
        if ((m = Regex.Match(s, @"^(?:Enchanted|Equipped) creature gets (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: and .*)?$")).Success)
            return new Ability(AbilityKind.Static, line, [new AttachedBoostEffect(int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value))], true, []);
        if ((m = Regex.Match(s, $@"^{self} enters tapped(?: unless you control (?<unless>.+))?$")).Success)
        {
            var unless = m.Groups["unless"].Value;
            if (unless == "") return new Ability(AbilityKind.Static, line, [new EntersTappedEffect(null, 0)], true, []);
            if (Regex.Match(unless, @"^(?<n>two|three) or more (?<what>.+)$") is { Success: true } more)
                return new Ability(AbilityKind.Static, line, [new EntersTappedEffect(CardFilter.Parse(more.Groups["what"].Value), Number(more.Groups["n"].Value)!.Value)], true, []);
            return new Ability(AbilityKind.Static, line, [new EntersTappedEffect(CardFilter.Parse(unless), 1)], true, []);
        }
        if ((m = Regex.Match(s, $@"^{self} enters with X (?<kind>\S+) counters on it, where X is your life total$")).Success)
            return new Ability(AbilityKind.Static, line, [new EntersWithCountersEffect(0, m.Groups["kind"].Value, XLife: true)], true, []);
        if ((m = Regex.Match(s, @"^Each land is an? (?<t>Plains|Island|Swamp|Mountain|Forest) in addition to its other land types$")).Success)
            return new Ability(AbilityKind.Static, line, [new LandTypeEffect(m.Groups["t"].Value)], true, []);
        if (s == "Skip your draw step") return new Ability(AbilityKind.Static, line, [new SkipDrawEffect()], true, []);
        if ((m = Regex.Match(s, $@"^{self} enters with an? (?<kind>\S+) counter on it for each time it was kicked$")).Success)
            return new Ability(AbilityKind.Static, line, [new EntersWithCountersEffect(0, m.Groups["kind"].Value, PerKick: true)], true, []);
        if ((m = Regex.Match(s, $@"^{self} enters with (?<n>a|an|one|two|three|four|five|six) (?<kind>\S+) counters? on it$")).Success)
            return new Ability(AbilityKind.Static, line, [new EntersWithCountersEffect(Number(m.Groups["n"].Value)!.Value, m.Groups["kind"].Value)], true, []);
        return Reminder(AbilityKind.Static, line);
    }

    // ---- Effects ----

    /// <summary>The effects of a piece of text. <paramref name="first"/>: number of the first new choice (cost
    /// choices come before). <paramref name="eventCard"/>: "it" means the card that triggered it.</summary>
    private static (Effect[] Effects, ChoiceSpec[] Choices, bool Ok, bool Optional, XCount? X) Effects(string text, string self, int first,
        List<ChoiceSpec> before, bool eventCard = false, bool spellEvent = false, bool eventDied = false)
    {
        XCount? xFrom = null;
        var choices = new List<ChoiceSpec>(before);
        var effects = new List<Effect>();
        var ok = true;
        var optional = false;
        var unread = new HashSet<string>(); // sentences not read (ByHandEffect)
        var st = new State(self, choices, eventCard) { SpellEvent = spellEvent, EventDied = eventDied };
        if (WholeText(StripReminder(text), st) is { } whole) return (whole, choices.ToArray(), true, false, null);
        // Nissa, Who Shakes the World: "You get an emblem with "Lands you control have indestructible." ...": a static
        // ability the player keeps, then the rest.
        if (Regex.Match(StripReminder(text), @"^You get an emblem with ""(?<inner>[^""]+)""\s*(?<rest>.*)$") is { Success: true } em
            && Static(em.Groups["inner"].Value, AnySelf) is { Supported: true, Choices: [] } emblem)
        {
            var rest = em.Groups["rest"].Value.Trim();
            var after = rest == "" ? ([], [.. choices], true, false, null) : Effects(rest, self, first, before, eventCard, spellEvent);
            return ([new EmblemEffect(emblem), .. after.Effects], after.Choices, after.Ok, after.Optional, after.X);
        }
        var sents = Sentences(StripReminder(text)).ToList();
        var (beforeFrom, from) = (0, 0); // where the effects of the sentence before this one start, and this one's
        for (var si = 0; si < sents.Count; si++)
        {
            var raw = sents[si];
            (beforeFrom, from) = (from, effects.Count);
            // A few sentences read together ("Look at the top four cards ... Put the rest on the bottom ...").
            if (Chunk(sents, si, st) is { } chunk)
            {
                effects.AddRange(chunk.Effects);
                optional |= chunk.May;
                si += chunk.Used - 1;
                continue;
            }
            var sentence = raw.Trim().TrimEnd('.').Trim();
            if (sentence == "") continue;
            // Oreskos Explorer, Traverse the Outlands: "Search your library for up to X basic land cards, where X is ....
            // Put those cards onto the battlefield tapped, then shuffle": one search, the X read below.
            if (si + 1 < sents.Count && Regex.Match(sentence, @"^(?<s>search your library for up to X .+? cards?)(?<x>, where X is .+)$", I) is { Success: true } sxm
                && Regex.Match(sents[si + 1].Trim().TrimEnd('.'), @"^(?<r>reveal those cards, )?put (?:them|those cards) (?<d>.+?), then shuffle$", I) is { Success: true } sxn)
            {
                sentence = $"{sxm.Groups["s"].Value}, {(sxn.Groups["r"].Success ? "reveal them, " : "")}put them {sxn.Groups["d"].Value}, then shuffle{sxm.Groups["x"].Value}";
                raw += sents[++si];
            }
            // Harvest Season, Boundless Realms: the same in one sentence, "..., where X is ..., put those cards onto the battlefield
            // tapped, then shuffle": the X moved to the end, where it is read.
            else if (Regex.Match(sentence, @"^(?<s>search your library for up to X .+? cards?)(?<x>, where X is [^,]+), (?<r>reveal (?:them|those cards), )?put (?:them|those cards) (?<d>[^,]+), then shuffle$", I) is { Success: true } sxo)
                sentence = $"{sxo.Groups["s"].Value}, {(sxo.Groups["r"].Success ? "reveal them, " : "")}put them {sxo.Groups["d"].Value}, then shuffle{sxo.Groups["x"].Value}";
            // Ezuri's Predation: "For each creature your opponents control, create ... Each of those tokens fights a
            // different one of those creatures."
            if (Regex.IsMatch(sentence, @"^Each of those tokens fights a different one of those creatures$", I)
                && effects.LastOrDefault() is TokenEffect && xFrom is { Yours: { } tff, Opponents: true })
            {
                effects.Add(new TokensFightEachEffect(new CardRef(Group: tff, GroupWhose: Whose.Opponents)));
                continue;
            }
            if (Regex.IsMatch(sentence, @"^(It|They) can't be regenerated$"))
            {
                if (effects.LastOrDefault() is MoveEffect { Destroy: true } nrm) effects[^1] = nrm with { NoRegen = true };
                else if (effects.LastOrDefault() is DestroyAllEffect nra) effects[^1] = nra with { NoRegen = true };
                continue;
            }
            // Breach the Multiverse: "Then each creature you control becomes a Phyrexian ...": after the cards are picked.
            if (effects.LastOrDefault() is GraveyardPerPlayerEffect gpe && sentence.StartsWith("Then ") && Sentence(sentence[5..], st) is { Count: > 0 } gpThen
                && gpThen.All(e => e is not ByHandEffect))
            {
                effects[^1] = gpe with { Then = [.. gpe.Then, .. gpThen] };
                continue;
            }
            // Twincast: the copy's targets are picked as it resolves anyway.
            if (Regex.IsMatch(sentence, @"^You may choose new targets for the cop(?:y|ies)$", I) && effects.LastOrDefault() is CopySpellEffect) continue;
            // Fabled Passage: belongs to the search before it.
            if (Regex.IsMatch(sentence, @"^Then if you control four or more lands, untap that land$", I) && effects.LastOrDefault() is SearchEffect se)
            {
                effects[^1] = se with { Search = se.Search with { UntapIfFourLands = true } };
                continue;
            }
            // Felidar Retreat: "Put a +1/+1 counter on each creature you control. Those creatures gain vigilance until end of turn."
            if (Regex.Match(sentence, @"^(?:Those creatures|They) gain (?<kw>[\w ,-]+) until end of turn$", I) is { Success: true } tcg
                && KeywordList(tcg.Groups["kw"].Value) is { } tckw
                && effects.LastOrDefault() switch { CounterEffect ce => ce.Who, PumpEffect pe => pe.Who, GainControlAllEffect gc => gc.Who, _ => null } is { Group: not null } tcw)
            {
                effects.Add(new GainKeywordsEffect(tcw, tckw));
                continue;
            }
            // Duress: the pick already discards.
            if (Regex.IsMatch(sentence, @"^That player discards (?:that|the chosen) card$", I) && effects.LastOrDefault() is HandPickEffect) continue;
            // Wild Wasteland: belongs to the exile before it.
            if (Regex.IsMatch(sentence, @"^You may play (those cards|that card|them) this turn$", I) && effects.LastOrDefault() is ExileTopEffect et)
            {
                effects[^1] = et with { Playable = true };
                continue;
            }
            // Reckless Impulse: "Until the end of your next turn, you may play those cards."
            if (effects.LastOrDefault() is ExileTopEffect { Playable: false } && MayPlayExiled(sentence) is { } mayPlay)
            {
                effects.Add(mayPlay);
                continue;
            }
            // Bruse Tarl: "If it's a land card, create a 2/2 white Ox creature token. Otherwise, you may cast it until the
            // end of your next turn."
            if (effects.LastOrDefault() is ExileTopEffect { N: 1, Playable: false }
                && IfExiled(sentence, si + 1 < sents.Count ? sents[si + 1] : "", st) is { } ife)
            {
                effects.Add(ife.Effect);
                if (ife.Otherwise) si++;
                continue;
            }
            // Tragic Slip: "That creature gets -13/-13 until end of turn instead if a creature died this turn."
            if (Regex.Match(sentence, @"^That creature gets (?<p>[+-]\d+)/(?<t>[+-]\d+) until end of turn instead if (?<c>.+?) this turn$", I) is { Success: true } tsm
                && TurnCondition(tsm.Groups["c"].Value) is { } tsc && effects.LastOrDefault() is PumpEffect tsp)
            {
                effects[^1] = new IfTurnElseEffect(tsc, [tsp with { P = int.Parse(tsm.Groups["p"].Value), T = int.Parse(tsm.Groups["t"].Value) }], [tsp]);
                continue;
            }
            // Clown Car.
            if (Regex.Match(sentence, @"^For each odd result, create an? (?<d>.+?) token$", I) is { Success: true } odm && Token(odm.Groups["d"].Value) is { } odl)
            {
                effects.Add(new TokenEffect(1, odl, false) { PerOddRoll = true });
                continue;
            }
            if (Regex.Match(sentence, $@"^For each (?<eo>even|odd) result, put an? (?<k>\S+) counter on {self}$", I) is { Success: true } evc)
            {
                effects.Add(new CountersPerRollEffect(evc.Groups["k"].Value, evc.Groups["eo"].Value == "even"));
                continue;
            }
            // Stolen Strategy: belongs to the exile before it.
            if (Regex.IsMatch(sentence, @"^Until end of turn, you may cast spells from among those exiled cards, and you may spend mana as though it were mana of any color to cast those spells$", I)
                && effects.LastOrDefault() is ExileTopOpponentsEffect eto)
            {
                effects[^1] = eto with { Playable = true };
                continue;
            }
            // Entrapment Maneuver: "You create X 1/1 white Soldier creature tokens, where X is that creature's toughness."
            if (Regex.Match(sentence, @"^You create X (?<d>.+?) tokens, where X is that creature's toughness$", I) is { Success: true } emm
                && effects.LastOrDefault() is SacrificeEachEffect eme && Token(emm.Groups["d"].Value) is { } eml)
            {
                effects[^1] = eme with { TokenForCaster = eml, TokensPerToughness = true };
                continue;
            }
            // Butch DeLoria: "It becomes a Rogue in addition to its other types."
            if (Regex.Match(sentence, @"^(?:It|That creature) becomes an? (?<t>[A-Z]\w+) in addition to its other types$") is { Success: true } btm && st.LastCard >= 0)
            {
                effects.Add(new AddTypeEffect(new CardRef(st.LastCard), btm.Groups["t"].Value));
                continue;
            }
            // Mr. House: "If you rolled 6 or higher, instead create that token and a Treasure token."
            if (Regex.Match(sentence, @"^If you rolled (?<n>\d+) or higher, instead create that token and an? (?<d>.+?) token$", I) is { Success: true } mhm
                && Token(mhm.Groups["d"].Value) is { } mhl)
            {
                effects.Add(new IfXAtLeastEffect(int.Parse(mhm.Groups["n"].Value), [new TokenEffect(1, mhl, false)]));
                continue;
            }
            // Luck Bobblehead.
            if (Regex.Match(sentence, @"^Create an? (?<tapped>tapped )?(?<d>.+?) token for each even result$", I) is { Success: true } evm && Token(evm.Groups["d"].Value) is { } evl)
            {
                effects.Add(new TokenEffect(1, evl, evm.Groups["tapped"].Success) { PerEvenRoll = true });
                continue;
            }
            if (Regex.Match(sentence, @"^If you rolled (?<f>\d) exactly (?<n>\w+) times, you win the game$", I) is { Success: true } wim && Number(wim.Groups["n"].Value) is { } wn)
            {
                effects.Add(new WinIfRolledEffect(int.Parse(wim.Groups["f"].Value), wn));
                continue;
            }
            if (Regex.IsMatch(sentence, @"^Roll a six-sided die plus an additional six-sided die for each mana from Treasures spent to activate this ability$", I))
            {
                xFrom = new XCount { TreasuresSpent = true };
                effects.Add(new RollDiceEffect(-1));
                continue;
            }
            // Witch's Oven: "If the sacrificed creature's toughness was 4 or greater, create two Food tokens instead."
            if (Regex.Match(sentence, @"^If the sacrificed (?:creature|permanent)'s (?<s>power|toughness|mana value) was (?<n>\d+) or greater, (?<rest>.+) instead$", I) is { Success: true } sgm
                && xFrom == null && effects.Count > 0)
            {
                if (Sentence(sgm.Groups["rest"].Value, st) is not { } then) { ByHand(raw); continue; }
                xFrom = XOf("the sacrificed creature's " + sgm.Groups["s"].Value);
                effects[^1] = new IfXAtLeastEffect(int.Parse(sgm.Groups["n"].Value), then.ToArray()) { Else = [effects[^1]] };
                continue;
            }
            // Martial Coup: "If X is 5 or more, destroy all other creatures."
            if (Regex.Match(sentence, @"^If X is (?<n>\d+) or more, (?<rest>.+)$", I) is { Success: true } xam)
            {
                if (Sentence(xam.Groups["rest"].Value, st) is not { } then) { ByHand(raw); continue; }
                effects.Add(new IfXAtLeastEffect(int.Parse(xam.Groups["n"].Value), then.ToArray()));
                continue;
            }
            // Vault 11: "For each opponent, you create a 1/1 white Human Soldier creature token."
            if (Regex.Match(sentence, @"^For each opponent, you create an? (?<d>.+?) token$", I) is { Success: true } feo && Token(feo.Groups["d"].Value) is { } feol)
            {
                effects.Add(new TokenEffect(1, feol, false) { PerOpponent = true });
                continue;
            }
            // Lethal Scheme.
            if (Regex.IsMatch(sentence, @"^Each creature that convoked this spell connives$", I))
            {
                effects.Add(new ConniveEffect());
                continue;
            }
            // ED-E: "Draw a card, then draw an additional card for each quest counter on ED-E."
            if (Regex.Match(sentence, @"^Draw a card, then draw an additional card for each (?<f>.+)$", I) is { Success: true } dam)
            {
                if (XOf("the number of " + dam.Groups["f"].Value) is not { } dax) { ByHand(raw); continue; }
                xFrom = dax;
                effects.AddRange([new DrawEffect(Who.You, 1), new RecountXEffect(dax), new DrawEffect(Who.You, -1)]);
                continue;
            }
            // Paladin Elizabeth Taggerdy (X: her power).
            if (Regex.Match(sentence, @"^you may put an? (?<f>[\w ]+?) card with mana value X or less from your hand onto the battlefield tapped and attacking, where X is (?<x>.+)$", I) is { Success: true } pfm
                && XOf(pfm.Groups["x"].Value) is { } pfx && CardFilter.Parse(pfm.Groups["f"].Value) is { Loose: false } pff)
            {
                xFrom = pfx;
                effects.AddRange([new RecountXEffect(pfx), new OfferFromHandEffect(pff, pfm.Groups["f"].Value + " card", true)]);
                continue;
            }
            // Curse of the Swine: "For each creature exiled this way, its controller creates ...": one for each card exiled.
            var perCard = false;
            if (Regex.Match(sentence, @"^For each [\w ]+? (?:exiled|destroyed) this way, (?<rest>its controller creates .+)$", I) is { Success: true } pcm && st.LastCard >= 0)
            {
                perCard = true;
                sentence = pcm.Groups["rest"].Value;
            }
            // Yes Man: "its owner creates ...".
            var forOwner = false;
            if (Regex.Match(sentence, @"^its owner creates (?<rest>.+)$", I) is { Success: true } owm)
            {
                forOwner = true;
                sentence = "create " + owm.Groups["rest"].Value;
            }
            // Beast Within, Pongify: "Its controller creates a 3/3 green Beast creature token" (the card destroyed).
            var forControllerOf = -1;
            if (st.LastCard >= 0 && Regex.Match(sentence, @"^its controller creates (?<rest>.+)$", I) is { Success: true } icm)
            {
                forControllerOf = st.LastCard;
                sentence = "create " + icm.Groups["rest"].Value;
            }
            // Battle of Hoover Dam: "... to the battlefield with a finality counter on it".
            string? withCounter = null;
            if (Regex.Match(sentence, @"^(?<rest>return .+ to the battlefield) with an? (?<k>\S+) counter on it$", I) is { Success: true } wcm)
            {
                withCounter = wcm.Groups["k"].Value;
                sentence = wcm.Groups["rest"].Value;
            }
            // Havengul Lich: "When you cast it this turn, this creature gains all activated abilities of that card until end of turn."
            if (Regex.IsMatch(sentence, @"^When you cast it this turn, this creature gains all activated abilities of that card until end of turn$", I)
                && effects.LastOrDefault() is CastTargetFromGraveyardEffect cg)
            {
                effects[^1] = cg with { Lend = true };
                continue;
            }
            // Plaguecrafter: "Each player who can't discards a card"; Tergrid's Lantern style "Each opponent who can't loses 3 life".
            if (Regex.Match(sentence, @"^Each (?:player|opponent) who can't (?:(?<d>discards a card)|loses (?<n>\d+) life)$", I) is { Success: true } whoCantM
                && effects.LastOrDefault() is SacrificeEachEffect { OrLoseLife: 0, OrDiscard: false } whoCantE)
            {
                effects[^1] = whoCantM.Groups["d"].Success ? whoCantE with { OrDiscard = true } : whoCantE with { OrLoseLife = int.Parse(whoCantM.Groups["n"].Value) };
                continue;
            }
            // Syphon Flesh: "You create a 2/2 black Zombie creature token for each creature sacrificed this way."
            if (Regex.Match(sentence, @"^You create an? (?<d>.+?) tokens? for each creature sacrificed this way$", I) is { Success: true } sfm
                && effects.LastOrDefault() is SacrificeEachEffect sfe && Token(sfm.Groups["d"].Value) is { } sfl)
            {
                effects[^1] = sfe with { TokenForCaster = sfl };
                continue;
            }
            // "It's a black Zombie in addition to its other colors and types", "They're black Zombies ...".
            if (Regex.Match(sentence, @"^(?:That creature is|It's|They're) (?:an? )?(?<c>(?:white|blue|black|red|green)(?: and (?:white|blue|black|red|green))? )?(?<t>[A-Z]\w+?)s? in addition to (?:its|their) other (?:colors and )?types$") is { Success: true } tym
                && effects.Count > 0 && WithTypes(effects[^1], tym.Groups["t"].Value, ColorLetters(tym.Groups["c"].Value)) is { } typed)
            {
                effects[^1] = typed;
                continue;
            }
            // Liliana: "If at least one Zombie card is milled this way, ...".
            if (Regex.Match(sentence, @"^If at least one (?<f>[\w -]+?) card is milled this way, (?<rest>.+)$", I) is { Success: true } mlm
                && CardFilter.Parse(mlm.Groups["f"].Value) is { Loose: false } mlf)
            {
                if (Sentence(mlm.Groups["rest"].Value, st) is not { } then) { ByHand(raw); continue; }
                effects.Add(new IfMilledEffect(mlf, then.ToArray()));
                continue;
            }
            // Distant Melody: "Draw a card for each permanent you control of that type."
            if (Regex.IsMatch(sentence, @"^Draw a card for each permanent you control of that type$", I) && st.ChosenType >= 0)
            {
                effects.Add(new DrawPerTypeEffect(st.ChosenType));
                continue;
            }
            // Laboratory Drudge: "draw a card if you've cast a spell from a graveyard or activated an ability of a card in a graveyard this turn".
            string? trailingCond = null;
            if (Regex.Match(sentence, @"^(?<rest>.+) if you've cast a spell from a graveyard or activated an ability of a card in a graveyard this turn$", I) is { Success: true } gum)
            {
                trailingCond = "graveyardUse";
                sentence = gum.Groups["rest"].Value;
            }
            // Emeritus of Ideation: "you may exile eight cards from your graveyard. If you do, ...": all of them, or nothing.
            if (sentence.StartsWith("If you do, ", StringComparison.OrdinalIgnoreCase) && effects.LastOrDefault() is MoveEffect { What.Slot: var ns and >= 0 } nmv
                && ns < choices.Count && choices[ns] is { Min: > 1, Zone: Zone.Graveyard } nch && nch.Min == nch.Max)
                effects[^1] = nmv with { Need = nch.Min };
            // Temur Sabertooth: "You may return another creature you control to its owner's hand. If you do, ...": nothing
            // returned, nothing more.
            if (Regex.IsMatch(sentence, @"^(?:If|When) you do, ", I) && si > 0 && Regex.IsMatch(sents[si - 1].Trim(), @"^you may return an?(?:other)? ", I)
                && effects.LastOrDefault() is MoveEffect { To: Zone.Hand, What.Slot: var rs and >= 0 } rmv && rs < choices.Count && choices[rs] is { Min: 1, Max: 1 })
                effects[^1] = rmv with { Need = 1 };
            // Brenard: "Whenever ... dies, you may exile it. If you do, ...": not when it has left the graveyard.
            if (Regex.IsMatch(sentence, @"^(?:If|When) you do, ", I) && effects.LastOrDefault() is MoveEffect { What.Died: true } dmv)
                effects[^1] = dmv with { Need = 1 };
            sentence = Regex.Replace(sentence, @"^(Then|When you do,|When they do,|If you do,) ", "", RegexOptions.IgnoreCase);
            // Keeper of the Accord: "if that player controls more lands than you, ..." around the rest.
            CardFilter? more = null;
            if (Regex.Match(sentence, @"^if that player controls more (?<what>[\w ]+?) than you, (?<rest>.+)$", I) is { Success: true } mm)
            {
                more = CardFilter.Parse(mm.Groups["what"].Value);
                if (more.Loose) { ByHand(raw); continue; }
                sentence = mm.Groups["rest"].Value;
            }
            // Scute Swarm: "If you control six or more lands, create a token that's a copy of this creature instead."
            if (Regex.Match(sentence, @"^If you control (?<n>\w+) or more (?<f>[\w ]+?), (?<rest>.+) instead$", I) is { Success: true } ins
                && Number(ins.Groups["n"].Value) is { } insN && CardFilter.Parse(ins.Groups["f"].Value) is { Loose: false } insF && effects.Count > 0)
            {
                if (Sentence(ins.Groups["rest"].Value, st) is not { } then) { ByHand(raw); continue; }
                effects[^1] = new IfControlEffect(insF, insN, then.ToArray(), [effects[^1]]);
                continue;
            }
            var kicked = false;
            // Wear Down: "If the gift was promised, instead destroy two target artifacts and/or enchantments": the same, at
            // two targets.
            if (Regex.Match(sentence, @"^if the gift was promised, instead (?<v>destroy|exile) (?<n>two|three) target (?<f>.+)$", I) is { Success: true } gi
                && effects.LastOrDefault() is MoveEffect { What.Slot: var gs and >= 0 } gm && gs < choices.Count && choices[gs] is { Min: 1, Max: 1 } gch
                && CardFilter.Parse(gi.Groups["f"].Value) is { Loose: false } gf2 && gf2.Types.ToHashSet().SetEquals(gch.Filter.Types)
                && gm.Destroy == gi.Groups["v"].Value.Equals("destroy", StringComparison.OrdinalIgnoreCase))
            {
                choices[gs] = gch with { KickedN = Number(gi.Groups["n"].Value) ?? 2 };
                continue;
            }
            if (Regex.Match(sentence, @"^if (?:this spell was kicked|the gift was promised), (?<rest>.+)$", I) is { Success: true } km)
            {
                kicked = true;
                sentence = km.Groups["rest"].Value;
            }
            string? turnCond = null;
            if (Regex.Match(sentence, @"^if (?<c>.+?) this turn, (?<rest>.+)$", I) is { Success: true } tm && TurnCondition(tm.Groups["c"].Value) is { } tcond)
            {
                turnCond = tcond;
                sentence = tm.Groups["rest"].Value;
            }
            turnCond ??= trailingCond;
            // Realmbreaker: "Put a land card from their graveyard onto the battlefield tapped under your control"; Grasping
            // Tentacles: "You may put ... from that player's graveyard"; Extract from Darkness: "Then you put ... from a graveyard".
            if (Regex.Match(sentence, @"^(?:Then )?(?:you (?<may>may )?)?put (?<what>an? (?<f>[\w ,-]+?) card) from (?<gy>their|that player's|a) graveyard onto the battlefield(?<t> tapped)? under your control$", I) is { Success: true } gpk
                && CardFilter.Parse(gpk.Groups["f"].Value) is { Loose: false } gpkf
                && (gpk.Groups["gy"].Value == "a" ? (Who.EachPlayer, -1) : st.LastPlayer >= 0 ? (Who.Target, st.LastPlayer) : ((Who Who, int Slot)?)null) is { } gpkw)
            {
                effects.Add(new GraveyardPickEffect(gpkw.Who, gpkw.Slot, gpkf, gpk.Groups["what"].Value, gpk.Groups["t"].Success, gpk.Groups["may"].Success));
                st.LastCard = -1; // "it" is the card picked later; and only the pick is a "may"
                continue;
            }
            if (Regex.IsMatch(sentence, @"^you may ", RegexOptions.IgnoreCase)) optional = true;
            // Hissing Iguanar: "you may have this creature deal 1 damage ...".
            if (Regex.IsMatch(sentence, @"^you may have ", I)) sentence = Regex.Replace(sentence[13..], $@"^({self}|it) deal ", "$1 deals ", I);
            sentence = Regex.Replace(sentence, @"^you may (have )?", "", RegexOptions.IgnoreCase);
            // Miren: "You gain life equal to the sacrificed creature's toughness".
                if (Regex.Match(sentence, @"^(?<who>you|target player|target opponent|each opponent|each player) (?<v>gains?|loses?) life equal to (?:its|that card's|that creature's|that permanent's) mana value$", I) is { Success: true } lmv
                && st.LastCard >= 0 && !st.EventCard)
            {
                effects.Add(new SetXManaValueEffect(st.LastCard));
                sentence = $"{lmv.Groups["who"].Value} {lmv.Groups["v"].Value} X life";
            }
            // X of this sentence, from the game.
            XCount? sentenceX = null;
            if (Regex.Match(sentence, @"^(?<who>you|target player|target opponent|each opponent|each player) (?<v>gains?|loses?) life equal to (?<x>.+)$", I) is { Success: true } leq
                && XOf(leq.Groups["x"].Value) is { } lex)
            {
                xFrom = sentenceX = lex; // counted anew: X may be another number by then (Rin and Seri)
                sentence = $"{leq.Groups["who"].Value} {leq.Groups["v"].Value} X life";
            }
            // Brass's Bounty: "For each land you control, create a Treasure token": the same as "... for each land you control".
            if (Regex.Match(sentence, @"^For each (?<f>[^,]+), (?<rest>(?:create|draw) .+)$", I) is { Success: true } fem && !fem.Groups["f"].Value.Contains("this way"))
                sentence = $"{fem.Groups["rest"].Value} for each {fem.Groups["f"].Value}";
            // Omarthis: "manifest a number of cards from the top of your library equal to the number of counters on it".
            if (Regex.Match(sentence, @"^manifest a number of cards from the top of your library equal to (?<x>.+)$", I) is { Success: true } mnx
                && (mnx.Groups["x"].Value == "the number of counters on it" ? new XCount { SelfCounters = "*" } : XOf(mnx.Groups["x"].Value)) is { } mnc)
            {
                xFrom = mnc;
                sentence = "manifest the top X cards of your library";
            }
            // Soul's Majesty: "Draw cards equal to the power of target creature you control".
            if (Regex.Match(sentence, @"^draw cards equal to the power of (?<t>target .+)$", I) is { Success: true } dpt && Target(dpt.Groups["t"].Value, st) is { } dps)
            {
                effects.AddRange([new SetXPowerEffect(dps), new DrawEffect(Who.You, -1)]);
                continue;
            }
            // Sulfurous Blast: "If you cast this spell during your main phase, <the same, bigger> instead."
            if (Regex.Match(sentence, @"^If you cast this spell during your main phase, (?<rest>.+) instead$", I) is { Success: true } mpm && effects.Count > 0)
            {
                if (Sentence(mpm.Groups["rest"].Value, st) is not { } mpe) { ByHand(raw); continue; }
                effects[^1] = new IfTurnElseEffect("mainPhase", mpe.ToArray(), [effects[^1]]);
                continue;
            }
            // Starnheim Unleashed: "If this spell was foretold, create X of those tokens instead."
            if (Regex.IsMatch(sentence, $"^If {CastHow}, .+ instead$", I))
            {
                if (InsteadIfCast(sentence, [.. effects[beforeFrom..]], st) is not { } iic) { ByHand(raw); continue; }
                effects.RemoveRange(beforeFrom, effects.Count - beforeFrom);
                effects.Add(iic);
                continue;
            }
            // Chocobo Kick: "If this spell was kicked, the creature you control deals twice that much damage instead."
            if (Regex.IsMatch(sentence, @"^(?:If this spell was kicked, )?the creature you control deals twice that much damage instead$", I)
                && effects.LastOrDefault() is FightEffect { OneSided: true } kfe)
            {
                effects[^1] = kfe with { TwiceIfKicked = true };
                continue;
            }
            // Whiptongue Hydra: "Put a +1/+1 counter on this creature for each creature destroyed this way"; "You gain 1
            // life / Draw a card for each creature destroyed this way": X is how many the destroy before destroyed.
            if (Regex.Match(sentence, @"^(?<rest>.+) for each (?:creature|permanent|artifact|land) destroyed this way$", I) is { Success: true } fdw
                && effects.Any(e => e is DestroyAllEffect))
            {
                var dx = Regex.Replace(fdw.Groups["rest"].Value, @"^put an? (?<k>\S+) counter on ", "put X ${k} counters on ", I);
                dx = Regex.Replace(dx, @"^(?<w>you |each opponent )?(?<v>gains?|loses?) 1 life$", "${w}${v} X life", I);
                dx = Regex.Replace(dx, @"^draw a card$", "draw X cards", I);
                if (dx != fdw.Groups["rest"].Value && Sentence(dx, st) is { } dxe)
                {
                    effects.Add(new SetXDestroyedEffect());
                    effects.AddRange(dxe);
                    continue;
                }
            }
            // Berserk: "At the beginning of the next end step, destroy that creature if it attacked this turn."
            if (Regex.Match(sentence, @"^At the beginning of the next end step, destroy (?:that creature|it)(?<att> if it attacked this turn)?$", I) is { Success: true } bdm && st.LastCard >= 0)
            {
                effects.Add(new DelayedDestroyEffect(st.LastCard, raw.Trim(), bdm.Groups["att"].Success));
                continue;
            }
            // Whip of Erebos: "Exile it at the beginning of the next end step"; "... or if it would leave the battlefield";
            // "Exile those tokens at the beginning of the next end step".
            if (Regex.Match(sentence, @"^Exile (?:(?<it>it|that creature)|(?<tok>them|that token|those tokens|the tokens?)) at the beginning of the next end step(?<leave> or if it would leave the battlefield)?$", I) is { Success: true } dxm
                && (dxm.Groups["tok"].Success || st.LastCard >= 0))
            {
                // "it" / "them" after making tokens (Hate Mirage: "create a token that's a copy of that creature ... Exile
                // them"): the tokens, not the creatures picked.
                var tokens = dxm.Groups["tok"].Success && dxm.Groups["tok"].Value != "them" || st.LastCard < 0
                    || sents.Take(si).Any(p => Regex.IsMatch(p, @"\bcreate\b.*\btokens?\b", I));
                effects.Add(new DelayedExileEffect(tokens ? -1 : st.LastCard, tokens, raw.Trim()) { OrLeaves = dxm.Groups["leave"].Success });
                continue;
            }
            // Whip of Erebos: "If it would leave the battlefield, ..."; Gruesome Encore: "If that creature would ..."; Geth,
            // Thane of Contracts: "It gains "If this creature would ..."".
            if (Regex.IsMatch(sentence, @"^(?:If (?:it|that creature|the creature) would leave the battlefield, exile it instead of putting it anywhere else|It gains ""If this (?:land|creature|artifact|enchantment|permanent) would leave the battlefield, exile it instead of putting it anywhere else\.?"")$", I)
                && (effects.LastOrDefault() is GraveyardPickEffect || st.LastCard >= 0))
            {
                if (effects.LastOrDefault() is GraveyardPickEffect gpl) effects[^1] = gpl with { ExileIfLeaves = true };
                else effects.Add(new ExileIfLeavesEffect(st.LastCard));
                continue;
            }
            // Come Back Wrong: "Destroy target creature. If a creature card is put into a graveyard this way, return it to the
            // battlefield under your control." Only if it did go to a graveyard (not indestructible, regenerated, a token).
            if (Regex.IsMatch(sentence, @"^If a creature card is put into a graveyard this way, return it to the battlefield under your control$", I)
                && effects.LastOrDefault() is MoveEffect { Destroy: true, What.Slot: >= 0 } cbw)
            {
                effects.Add(new ReturnChosenEffect(cbw.What.Slot));
                continue;
            }
            // Feldon, Kiki-Jiki: "Create a token that's a copy of ... Sacrifice it at the beginning of the next end step".
            if (st.LastMade && Regex.IsMatch(sentence, @"^Sacrifice (?:it|them|that token|those tokens|the tokens?) at the beginning of the next end step$", I))
            {
                effects.Add(new DelayedSacrificeEffect(-1, raw.Trim()) { Tokens = true });
                continue;
            }
            // Wake the Dead: "Sacrifice those creatures at the beginning of the next end step"; Come Back Wrong: "Sacrifice it
            // at the beginning of your next end step" (on your own turn, so the same end step). Cauldron Dance: "Its controller
            // sacrifices it at the beginning of the next end step".
            if (Regex.IsMatch(sentence, @"^(?:Sacrifice (?:those creatures|them|it|that creature|the creature)|Its controller sacrifices it) at the beginning of (?:the|your) next end step$", I) && st.LastCard >= 0)
            {
                effects.Add(new DelayedSacrificeEffect(st.LastCard, raw.Trim()));
                continue;
            }
            // Cauldron Dance: "Return it to your hand at the beginning of the next end step"; Dragon Mask: "... to its owner's
            // hand ..."; Surprise Deployment: "At the beginning of the next end step, return that creature to your hand". Only for
            // a card this has on the battlefield (not one it exiled, like Feather).
            if (Regex.IsMatch(sentence, @"^(?:Return (?:it|that creature) to (?:your|its owner's) hand at the beginning of the next end step|At the beginning of the next end step, return (?:it|that creature) to (?:your|its owner's) hand)$", I)
                && st.LastCard >= 0
                && (effects.OfType<MoveEffect>().LastOrDefault(e => e.What.Slot == st.LastCard)?.To ?? st.Choices[st.LastCard].Zone) == Zone.Battlefield)
            {
                effects.Add(new DelayedBounceEffect(st.LastCard, raw.Trim()));
                continue;
            }
            // X from the game: ", where X is the number of creatures you control"; "draw a card for each creature you control".
            // Aura Mutation: "where X is that enchantment's mana value": the card picked before.
            if (Regex.Match(sentence, @", where X is that [\w ]+'s mana value$", I) is { Success: true } wmv && st.LastCard >= 0)
            {
                effects.Add(new SetXManaValueEffect(st.LastCard));
                sentence = sentence[..wmv.Index];
            }
            // Berserk: "Target creature gains trample and gets +X/+0 until end of turn, where X is its power": the
            // power of the creature this sentence targets, as it resolves.
            // Nantuko Mentor: "target creature gets +X/+X until end of turn, where X is that creature's power".
            else if (Regex.Match(sentence, st.EventCard ? @", where X is its power$" : @", where X is (?:its|that creature's) power$", I) is { Success: true } wxp && st.Choices.Count is var before0
                && Sentence(sentence[..wxp.Index], st) is { } xpe && st.Choices.Count > before0 && st.LastCard >= before0)
            {
                effects.Add(new SetXPowerEffect(st.LastCard));
                effects.AddRange(xpe);
                continue;
            }
            // Chameleon Colossus: "This creature gets +X/+X until end of turn, where X is its power"; Arahbo: "it gains
            // trample and gets +X/+X until end of turn, where X is its power", of the creature that attacked.
            else if (Regex.Match(sentence, @"^(?<who>.+?) (?:gains? [\w ,-]+? and )?gets? \+X/\+[X0] .*(?<x>, where X is its power)$", I) is { Success: true } wsp
                && PowerOfSubject(wsp.Groups["who"].Value, st) is { } spx)
            {
                xFrom = sentenceX = spx;
                sentence = sentence[..wsp.Groups["x"].Index];
            }
            else if (Regex.Match(sentence, @", where X is (?<x>.+)$", I) is { Success: true } wx)
            {
                if (XOf(wx.Groups["x"].Value) is not { } xc) { ByHand(raw); continue; }
                xFrom = sentenceX = xc;
                sentence = sentence[..wx.Index];
            }
            // "Draw cards equal to its power", "draw cards equal to the number of opponents you have".
            if (Regex.Match(sentence, @"^(?<who>(?:you|target player|that player) )?draws? cards equal to (?<x>.+)$", I) is { Success: true } dce && XOf(dce.Groups["x"].Value) is { } dcx)
            {
                xFrom = sentenceX = dcx;
                sentence = dce.Groups["who"].Success ? $"{dce.Groups["who"].Value.Trim()} draws X cards" : "draw X cards";
            }
            // Altar of Dementia: "Target player mills cards equal to the sacrificed creature's power".
            if (Regex.Match(sentence, @"^(?<who>you|target player|target opponent|each opponent|each player|that player) (?<v>mills?) cards equal to (?<x>.+)$", I) is { Success: true } mce
                && XOf(mce.Groups["x"].Value) is { } mcx)
            {
                xFrom = sentenceX = mcx;
                sentence = $"{mce.Groups["who"].Value} {mce.Groups["v"].Value} X cards";
            }
            // Abhorrent Overlord: "create a number of 1/1 black Harpy creature tokens with flying equal to your devotion to black".
            if (Regex.Match(sentence, @"^create a number of (?<t>.+? tokens?(?: with [\w ,]+?)?) equal to (?<x>.+)$", I) is { Success: true } cne && XOf(cne.Groups["x"].Value) is { } cnx)
            {
                xFrom = sentenceX = cnx;
                sentence = $"create X {cne.Groups["t"].Value}";
            }
            // Sacrifice: "Add an amount of {B} equal to the sacrificed creature's mana value".
            if (Regex.Match(sentence, @"^add an amount of (?<m>\{[WUBRGC]\}) equal to (?<x>.+)$", I) is { Success: true } ame && XOf(ame.Groups["x"].Value) is { } amx)
            {
                xFrom = sentenceX = amx;
                sentence = $"add X {ame.Groups["m"].Value}";
            }
            // Evendo, Waking Haven: "Add {G} for each creature you control". (Counters on it: AddManaEffect.PerCounter.)
            if (Regex.Match(sentence, @"^add (?<m>\{[WUBRGC]\}) for each (?<f>.+)$", I) is { Success: true } afe && !afe.Groups["f"].Value.Contains(" counter on ")
                && (XOf("the number of " + Plural(afe.Groups["f"].Value)) ?? XOf("the number of " + afe.Groups["f"].Value)) is { } afx)
            {
                xFrom = sentenceX = afx;
                sentence = $"add X {afe.Groups["m"].Value}";
            }
            // Inspiring Call: "Draw a card for each creature you control with a +1/+1 counter on it".
            if (Regex.Match(sentence, @"^(?<who>(?:you|target player|that player) )?draws? a card for each (?<f>.+)$", I) is { Success: true } dcf
                && (XOf("the number of " + Plural(dcf.Groups["f"].Value)) ?? XOf("the number of " + dcf.Groups["f"].Value)) is { } dfx)
            {
                xFrom = sentenceX = dfx;
                sentence = dcf.Groups["who"].Success ? $"{dcf.Groups["who"].Value.Trim()} draws X cards" : "draw X cards";
            }
            // Butch DeLoria: "it gets +1/+1 until end of turn for each other Rogue and/or Snake you control".
            // Mutilate: "All creatures get -1/-1 until end of turn for each Swamp you control".
            if (Regex.Match(sentence, @"^(?<who>.+?) (?<get>gets?) (?<s>[+-])1/\k<s>1 until end of turn for each (?<f>.+)$", I) is { Success: true } gfe)
            {
                if (XOf("the number of " + gfe.Groups["f"].Value) is not { } xc) { ByHand(raw); continue; }
                xFrom = sentenceX = xc;
                var sign = gfe.Groups["s"].Value;
                sentence = $"{gfe.Groups["who"].Value} {gfe.Groups["get"].Value} {sign}X/{sign}X until end of turn";
            }
            // Caesar: "Caesar deals damage equal to the number of creature tokens you control to target opponent".
            // (Not "its power" of a creature the same sentence targets, or of each creature of a group: Fall of the
            // Hammer, Bartz and Boko, read by ClauseMore.)
            if (Regex.Match(sentence, @"^(?<pre>.+? deals) damage equal to (?<x>.+?) to (?<to>(?:target|each|any) .+)$", I) is { Success: true } dex
                && !(dex.Groups["x"].Value == "its power" && Regex.IsMatch(dex.Groups["pre"].Value, @"\b(?:target creature(?: you control)?|it|that creature) deals$|^(?:.+, then )?each ", I)))
            {
                if (XOf(dex.Groups["x"].Value) is not { } xc) { ByHand(raw); continue; }
                xFrom = sentenceX = xc;
                sentence = $"{dex.Groups["pre"].Value} X damage to {dex.Groups["to"].Value}";
            }
            // Rin and Seri: "Rin and Seri deals damage to any target equal to the number of Dogs you control". Not an amount
            // of "it" or "that card" (FromEvent): after a target, that isn't always the card the trigger is about.
            if (Regex.Match(sentence, @"^(?<pre>.+? deals) damage to (?<to>.+?) equal to (?<x>.+)$", I) is { Success: true } dte
                && XOf(dte.Groups["x"].Value) is { FromEvent: false } dtx)
            {
                xFrom = sentenceX = dtx;
                sentence = $"{dte.Groups["pre"].Value} X damage to {dte.Groups["to"].Value}";
            }
            // Lotleth Giant: "it deals 1 damage to target opponent for each creature card in your graveyard"; Shepherd of
            // Rot: "Each player loses 1 life for each Zombie on the battlefield".
            if (Regex.Match(sentence, @"^(?<pre>.+? deals) 1 damage to (?<to>.+?) for each (?<f>.+)$", I) is { Success: true } dfe)
            {
                if (XOf("the number of " + dfe.Groups["f"].Value) is not { } xc) { ByHand(raw); continue; }
                xFrom = sentenceX = xc;
                sentence = $"{dfe.Groups["pre"].Value} X damage to {dfe.Groups["to"].Value}";
            }
            if (Regex.Match(sentence, @"^(?<who>.+?) (?<verb>loses?|gains?) (?<n>\d+) life for each (?<f>.+)$", I) is { Success: true } lfe)
            {
                if ((XOf("the number of " + Plural(lfe.Groups["f"].Value)) ?? XOf("the number of " + lfe.Groups["f"].Value)) is not { } xc) { ByHand(raw); continue; }
                xFrom = sentenceX = xc;
                var lfn = int.Parse(lfe.Groups["n"].Value);
                if (lfn != 1)
                {
                    var lw = WhoOf(lfe.Groups["who"].Value, st);
                    if (lw == null) { ByHand(raw); continue; }
                    var lose = lfe.Groups["verb"].Value.StartsWith("lose", StringComparison.OrdinalIgnoreCase);
                    effects.AddRange([new RecountXEffect(sentenceX!), new LifeEffect(lw.Value.Who, lose ? -lfn : lfn, lw.Value.Slot) { PerX = true }]);
                    continue;
                }
                sentence = $"{lfe.Groups["who"].Value} {lfe.Groups["verb"].Value} X life";
            }
            if (Regex.Match(sentence, @"^(?<head>draw|create) (?:a|an|one) (?<what>.*?)\s?(?<noun>card|tokens?|token)(?<with> with [\w ]+?)? for each (?<f>.+?)$", I) is { Success: true } fe)
            {
                if (XOf("the number of " + fe.Groups["f"].Value) is not { } xc) { ByHand(raw); continue; }
                xFrom = sentenceX = xc;
                sentence = fe.Groups["head"].Value.ToLowerInvariant() == "draw" ? "draw X cards" : $"create X {fe.Groups["what"].Value} tokens{fe.Groups["with"].Value}";
            }
            // Stensian Sanguinist: "Whenever that creature deals combat damage to a player this combat, ...".
            if (Regex.Match(sentence, @"^whenever that creature deals combat damage to a player this (?:combat|turn), (?<rest>.+)$", I) is { Success: true } wcd && st.LastCard >= 0)
            {
                var (watched, at) = (st.LastCard, choices.Count);
                if (Sentence(wcd.Groups["rest"].Value, st) is { } then && choices.Count == at && then.All(e => e is PrepareEffect { Who.Self: true } or DrawEffect { Who: Who.You } or LifeEffect { Who: Who.You }))
                    effects.Add(new WatchCombatDamageEffect(new CardRef(watched), sentence + ".", then.ToArray()));
                else ByHand(raw);
                continue;
            }
            // Grave Researcher: "Then if there are three or more creature cards in your graveyard, ..."; Yavimaya
            // Bloomsage: "Then if that creature has power 7 or greater, ...".
            Func<Effect[], Effect>? ifSo = null;
            // Amalia Benavides Aguirre: "Then destroy all other creatures if its power is exactly 20".
            if (Regex.Match(sentence, @"^(?<rest>.+) if its power is exactly (?<n>\d+)$", I) is { Success: true } ixm && CardRefOf("it", st) is { } ixw)
            {
                ifSo = then => new IfPowerEffect(ixw, int.Parse(ixm.Groups["n"].Value), then) { Exactly = true };
                sentence = ixm.Groups["rest"].Value;
            }
            if (Regex.Match(sentence, @"^if (?<c>[^,]+), (?<rest>.+)$", I) is { Success: true } ifm && !Regex.IsMatch(sentence, @"\binstead\b", I))
            {
                if (Regex.Match(ifm.Groups["c"].Value, @"^(?:that creature|it) has power (?<n>\d+) or greater$") is { Success: true } ipm && CardRefOf("it", st) is { } iwho)
                    ifSo = then => new IfPowerEffect(iwho, int.Parse(ipm.Groups["n"].Value), then);
                // Burn the Impure: "If that creature has infect, ...".
                else if (Regex.Match(ifm.Groups["c"].Value, @"^(?:that creature|it) has (?<kw>\w+)$") is { Success: true } ikm && KeywordList(ikm.Groups["kw"].Value) is [var ikw]
                    && st.LastCard >= 0)
                {
                    var iks = new CardRef(st.LastCard);
                    ifSo = then => new IfKeywordEffect(iks, ikw, then);
                }
                // Nezumi Graverobber: "Exile target card from an opponent's graveyard. If no cards are in that graveyard, ...".
                else if (Regex.IsMatch(ifm.Groups["c"].Value, @"^(?:no cards are in that graveyard|there are no cards in that graveyard)$")
                    && st.LastCard >= 0 && choices[st.LastCard] is { Zone: Zone.Graveyard, Max: 1 })
                {
                    var ige = new CardRef(st.LastCard);
                    ifSo = then => new IfGraveyardEmptyEffect(ige, then);
                }
                else if (StateCondOf(ifm.Groups["c"].Value, self) is { } isc) ifSo = then => new IfStateEffect(isc, then);
                if (ifSo != null) sentence = ifm.Groups["rest"].Value;
            }
            var parsed = Sentence(sentence, st);
            if (parsed == null)
            {
                ByHand(raw);
                continue;
            }

            if (forOwner && parsed is [TokenEffect owt]) parsed = [owt with { ForOwner = true }];
            if (forControllerOf >= 0)
            {
                if (parsed is not [TokenEffect ict]) { ByHand(raw); continue; }
                parsed = [ict with { ControllerOfSlot = forControllerOf, PerCard = perCard }];
            }
            if (withCounter != null && st.LastCard >= 0) parsed.Add(new CounterEffect(1, withCounter, new CardRef(st.LastCard)));
            // X counted as this part happens, after what came before (the counter just put on, the tokens just made).
            if (sentenceX is { FromCost: false, FromEvent: false }) parsed.Insert(0, new RecountXEffect(sentenceX));
            if (ifSo != null) parsed = [ifSo(parsed.ToArray())];
            if (more != null) parsed = [new IfMoreEffect(more, parsed.ToArray())];
            if (turnCond != null) parsed = [new IfTurnEffect(turnCond, parsed.ToArray())];
            if (kicked) parsed = [new IfKickedEffect(parsed.ToArray())];
            effects.AddRange(parsed);
        }
        // Some read, some not: the read ones run, the others are said in the log (ByHandEffect), unless one that wasn't
        // read changes what the others do ("instead", "if you do", "unless", ...).
        // A sentence read after one that wasn't, that refers back to it ("Exile it", "That creature ...", "When you
        // do, ..."): it may be about what wasn't read, so the whole ability is by hand.
        if (unread.Count > 0 && Sentences(StripReminder(text)).SkipWhile(x => !unread.Contains(x)).Any(x => !unread.Contains(x) && RefersBack.IsMatch(x)))
            ok = false;
        return (effects.ToArray(), choices.ToArray(), ok && effects.Any(e => e is not ByHandEffect), optional, xFrom);

        void ByHand(string sentence)
        {
            unread.Add(sentence);
            sentence = sentence.Trim();
            if (ChangesOthers.IsMatch(sentence)) ok = false;
            effects.Add(new ByHandEffect(sentence.EndsWith('.') ? sentence : sentence + "."));
        }
    }

    /// <summary>A sentence not read that changes what the read ones around it do: those can't run without it.</summary>
    private static readonly Regex ChangesOthers = new(
        @"\b(instead|if you do|if you don't|if they do|if they don't|if that player does|if that player doesn't|if no one does|otherwise|rather than|unless|except|this way|the rest|repeat this process)\b|^(When you do|Whenever you do|For each|Choose|Spend|Activate)\b",
        RegexOptions.IgnoreCase);

    /// <summary>A sentence that refers to something said before it ("it", "that creature", "those cards").</summary>
    private static readonly Regex RefersBack = new(
        @"\b(it|its|it's|they|them|their|that|those|this way|the rest|the chosen|the exiled|the revealed|the same|if you do|if you don't|when you do|whenever you do|if they do|if they don't|also)\b", RegexOptions.IgnoreCase);

    /// <summary>Texts read as a whole, not sentence by sentence (one sentence refers to the one before).</summary>
    private static Effect[]? WholeText(string text, State st)
    {
        var t = text.Trim();
        Match m;
        // Archdruid's Charm: "Search your library for a creature or land card and reveal it. Put it onto the battlefield
        // tapped if it's a land card. Otherwise, put it into your hand. Then shuffle."
        if ((m = Regex.Match(t, @"^Search your library for (?<what>.+?) and reveal it\. Put it onto the battlefield tapped if it's a land card\. Otherwise, put it into your hand\. Then shuffle\.?$", I)).Success
            && SearchAbility.Parse($"search your library for {m.Groups["what"].Value}, reveal it, put it into your hand, then shuffle") is { } lsearch)
        {
            lsearch = lsearch with { LandsToBattlefield = true };
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Library, lsearch.Text, CardFilter.Any, Zone.Library, Whose.You, 0, lsearch.Count, Search: lsearch));
            return [new SearchEffect(lsearch, slot)];
        }
        // Compulsive Research: "Target player draws three cards. Then that player discards two cards unless they discard a land card."
        if ((m = Regex.Match(t, @"^Target player draws (?<d>\w+) cards?\. Then that player discards (?<n>\w+) cards unless they discard a land card\.?$", I)).Success
            && Number(m.Groups["d"].Value) is { } crd && Number(m.Groups["n"].Value) is { } crn)
        {
            var who = st.Add(new ChoiceSpec(ChoiceKind.Player, "target player", CardFilter.Any, Zone.Battlefield, Whose.Any, 1, 1));
            return [new DrawEffect(Who.Target, crd, who), new DiscardEffect(Who.Target, who, crn, false) { UnlessLand = true }];
        }
        // Edge of Autumn: "If you control four or fewer lands, search your library ...".
        if ((m = Regex.Match(t, @"^If you control (?<n>\w+) or fewer (?<f>[\w ]+?), (?<rest>[^.]+\.?)$", I)).Success
            && Number(m.Groups["n"].Value) is { } icn && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } icf
            && Sentence(m.Groups["rest"].Value.TrimEnd('.'), st) is { } ice)
            return [new IfControlAtMostEffect(icf, icn, ice.ToArray())];
        // Great Oak Guardian: "creatures target player controls get +2/+2 until end of turn. Untap them."
        if ((m = Regex.Match(t, @"^creatures target player controls get (?<p>[+-]\d+)/(?<t>[+-]\d+) until end of turn(?<u>\. Untap them)?\.?$", I)).Success)
            return [new PlayerGroupPumpEffect(st.Add(new ChoiceSpec(ChoiceKind.Player, "target player", CardFilter.Any, Zone.Battlefield, Whose.Any, 1, 1)),
                int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value), m.Groups["u"].Success)];
        // Hinder: "Counter target spell. If that spell is countered this way, put that card on your choice of the top or
        // bottom of its owner's library instead of into that player's graveyard."
        if ((m = Regex.Match(t, @"^(?<c>Counter target (?:[\w ]+ )?spell)\. If that spell is countered this way, put that card on your choice of the top or bottom of its owner's library instead of into that player's graveyard\.?$", I)).Success
            && Clause(m.Groups["c"].Value, st) is CounterSpellEffect hc)
        {
            var where = st.Add(new ChoiceSpec(ChoiceKind.Mode, "top or bottom of its owner's library", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1) { Labels = ["top", "bottom"] });
            return [hc with { LibrarySlot = where }];
        }
        // Overwhelming Intellect: "Counter target creature spell. Draw cards equal to that spell's mana value."
        if ((m = Regex.Match(t, @"^(?<c>Counter target (?:[\w ]+ )?spell)\. Draw cards equal to that spell's mana value\.?$", I)).Success
            && Clause(m.Groups["c"].Value, st) is CounterSpellEffect oc)
            return [oc with { XManaValue = true }, new DrawEffect(Who.You, -1)];
        // Sensei's Divining Top.
        if ((m = Regex.Match(t, @"^Look at the top (?<n>\w+) cards of your library, then put them back in any order\.?$", I)).Success && Number(m.Groups["n"].Value) is { } rn)
            return [new ReorderTopEffect(rn, st.Add(new ChoiceSpec(ChoiceKind.Top, "cards in the order to put them back (first = top)", CardFilter.Any, Zone.Library, Whose.You, 0, rn, Look: rn)))];
        // Teferi's Puzzle Box.
        if (Regex.IsMatch(t, @"^that player puts the cards in their hand on the bottom of their library in any order, then draws that many cards\.?$", I))
            return [new PuzzleBoxEffect()];
        // Scythecat Cub.
        if ((m = Regex.Match(t, @"^put a \+1/\+1 counter on (?<t>target creature you control)\. If this is the second time this ability has resolved this turn, double the number of \+1/\+1 counters on that creature instead\.?$", I)).Success
            && Target(m.Groups["t"].Value, st) is { } scs)
            return [new ScythecatEffect(scs)];
        // Panoptic Mirror.
        if (Regex.IsMatch(t, @"^you may copy a card exiled with this \w+\. If you do, you may cast the copy without paying its mana cost\.?$", I))
            return [new CastCopyEffect(st.Add(new ChoiceSpec(ChoiceKind.Card, "a card exiled with it to copy and cast", CardFilter.Any, Zone.Exile, Whose.You, 0, 1) { Imprinted = true }))];
        // Jester's Cap.
        if ((m = Regex.Match(t, @"^Search target player's library for (?<n>\w+) cards and exile them\. Then that player shuffles\.?$", I)).Success && Number(m.Groups["n"].Value) is { } jn
            && WhoOf("target player", st) is { } jw)
            return [new SearchOtherLibraryEffect(jw.Slot, jn)];
        // Gisa, Glorious Resurrector: "put all creature cards exiled with Gisa onto the battlefield under your control. They
        // gain decayed."
        if ((m = Regex.Match(t, $@"^put all (?<f>[\w ]+?) cards exiled with {st.Self} onto the battlefield under your control\. They gain (?<kw>[\w ]+?)\.?$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } rif && KeywordList(m.Groups["kw"].Value) is { } rik)
            return [new ReturnImprintedEffect(rif, rik)];
        // Dauthi Voidwalker: "Choose an exiled card an opponent owns with a void counter on it. You may play it this turn
        // without paying its mana cost."
        if ((m = Regex.Match(t, @"^Choose an exiled card an opponent owns with an? (?<k>\w+) counter on it\. You may play it this turn without paying its mana cost\.?$", I)).Success)
            return [new PlayFreeThisTurnEffect(st.Add(new ChoiceSpec(ChoiceKind.Card, $"an exiled card with a {m.Groups["k"].Value} counter",
                CardFilter.Any with { WithCounter = m.Groups["k"].Value }, Zone.Exile, Whose.Opponents, 1, 1)))];
        // High Tide, Bubbling Muck.
        if ((m = Regex.Match(t, @"^Until end of turn, whenever a player taps an? (?<f>[\w ]+?) for mana, that player adds an additional (?<m>(?:\{[WUBRGC]\})+)\.?$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } tmx)
            return [new TurnManaExtraEffect(tmx, string.Concat(Regex.Matches(m.Groups["m"].Value, "[WUBRGC]").Select(u => u.Value)))];
        // Living Death.
        if (Regex.IsMatch(t, @"^Each player exiles all creature cards from their graveyard, then sacrifices all creatures they control, then puts all cards they exiled this way onto the battlefield\.?$", I))
            return [new LivingDeathEffect()];
        // Profane Transfusion: "Two target players exchange life totals. You create an X/X colorless Horror artifact
        // creature token, where X is the difference between those players' life totals."
        if ((m = Regex.Match(t, @"^Two target players exchange life totals\. You create an X/X (?<d>.+? token), where X is the difference between those players' life totals\.?$", I)).Success)
        {
            var two = st.Add(new ChoiceSpec(ChoiceKind.Player, "two target players", CardFilter.Any, Zone.Battlefield, Whose.Any, 2, 2));
            if (Clause($"create an X/X {m.Groups["d"].Value}", st) is TokenEffect { XSize: true } xt) return [new ExchangeLifeEffect(two), xt];
        }
        // Doomsday.
        if (Regex.IsMatch(t, @"^Search your library and graveyard for five cards and exile the rest\. Put the chosen cards on top of your library in any order\. You lose half your life, rounded up\.?$", I))
            return [new DoomsdayEffect(st.Add(new ChoiceSpec(ChoiceKind.Card, "five cards, in order (first = top)", CardFilter.Any, Zone.Library, Whose.You, 5, 5) { AlsoGraveyard = true }))];
        // Cruel Reality.
        if ((m = Regex.Match(t, @"^that player sacrifices an? (?<f>[\w ]+?) of their choice\. If the player can't, they lose (?<n>\d+) life\.?$", I)).Success)
            return [new SacrificeEachEffect(Who.EventPlayer, 1, CardFilter.Parse(m.Groups["f"].Value), m.Groups["f"].Value) { OrLoseLife = int.Parse(m.Groups["n"].Value) }];
        // The Nipton Lottery.
        if (Regex.IsMatch(t, @"^Choose a creature at random\. You gain control of that creature until end of turn\. Untap it\. It gains haste until end of turn\. Then destroy all other creatures\.?$", I))
            return [new NiptonLotteryEffect()];
        // V.A.T.S.
        if (Regex.IsMatch(t, @"^Choose any number of target creatures with equal toughness\. Destroy the chosen creatures\.?$", I))
            return [new DestroyEqualToughnessEffect(st.Add(new ChoiceSpec(ChoiceKind.Card, "creatures with equal toughness", CardFilter.Parse("creature"), Zone.Battlefield, Whose.Any, 0, 99)))];
        // Vault 11 II, III.
        if (Regex.IsMatch(t, @"^Each player secretly votes for up to one creature, then those votes are revealed\. If no creature got votes, each player draws a card\. Otherwise, destroy each creature with the most votes or tied for most votes\.?$", I))
            return [new VoteEffect()];
        // Mysterious Stranger.
        if ((m = Regex.Match(t, @"^for each graveyard with an (?<f>instant or sorcery) card in it, exile target instant or sorcery card from that graveyard\. If two or more cards are exiled this way, choose one of them at random and copy it\. You may cast the copy without paying its mana cost\.?$", I)).Success)
            return [new ExileOnePerGraveyardEffect(st.Add(new ChoiceSpec(ChoiceKind.Card, "an instant or sorcery card from each graveyard",
                CardFilter.Parse("instant or sorcery"), Zone.Graveyard, Whose.Any, 0, 8)))];
        // Deadbridge Chant.
        if (Regex.IsMatch(t, @"^choose a card at random in your graveyard\. If it's a creature card, put it onto the battlefield\. Otherwise, put it into your hand\.?$", I))
            return [new RandomFromGraveyardEffect()];
        // Emergent Woodwurm: "look at the top X cards of your library, where X is its power. You may put a permanent card
        // with mana value X or less from among them onto the battlefield. Put the rest on the bottom ... in a random order."
        if ((m = Regex.Match(t, $@"^look at the top X cards of your library, where X is (?:its|{st.Self}'s) power\. You may put an? (?<f>[\w ]+?) card with mana value X or less from among them (?<to>onto the battlefield|into your hand)\. Put the rest on the bottom of your library in a random order\.?$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } lpf)
            return [new LookPowerPutEffect(lpf, m.Groups["to"].Value == "into your hand" ? Zone.Hand : Zone.Battlefield)];
        // Elvish Rejuvenator: "look at the top five cards of your library. You may put a land card from among them onto
        // the battlefield tapped. Put the rest on the bottom of your library in a random order."
        if ((m = Regex.Match(t, @"^look at the top (?<n>\w+) cards of your library\. You may put an? (?<f>[\w ]+?) card from among them (?<to>onto the battlefield|into your hand)(?<tapped> tapped)?\. Put the rest on the bottom of your library in a random order\.?$", I)).Success
            && Number(m.Groups["n"].Value) is { } n && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } f)
        {
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Top, $"a {m.Groups["f"].Value} card", f, Zone.Library, Whose.You, 0, 1, Look: n));
            return [new LookPutEffect(n, slot, m.Groups["to"].Value == "into your hand" ? Zone.Hand : Zone.Battlefield, m.Groups["tapped"].Success)];
        }
        // Raven Familiar: "look at the top three cards of your library. Put one of them into your hand and the rest on
        // the bottom of your library in any order."
        if ((m = Regex.Match(t, @"^look at the top (?<n>\w+) cards of your library(?:\.|,) (?:then )?put (?<k>one|two) of them into your hand and the rest on the bottom of your library in (?:any|a random) order\.?$", I)).Success
            && Number(m.Groups["n"].Value) is { } ln && Number(m.Groups["k"].Value) is { } lk)
        {
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Top, lk == 1 ? "a card to put into your hand" : $"{lk} cards to put into your hand", CardFilter.Any, Zone.Library, Whose.You, lk, lk, Look: ln));
            return [new LookPutEffect(ln, slot, Zone.Hand, false)];
        }
        // Coiling Oracle: "reveal the top card of your library. If it's a land card, put it onto the battlefield.
        // Otherwise, put that card into your hand."
        if ((m = Regex.Match(t, @"^reveal the top card of your library\. If it's an? (?<f>[\w ]+?) card, put it (?<a>onto the battlefield|into your hand|into your graveyard)(?<ta> tapped)?(?: under your control)?\. Otherwise, put (?:it|that card) (?<b>into your hand|into your graveyard|on the bottom of your library)\.?$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } rf)
        {
            static Zone Z(string w) => w switch { "onto the battlefield" => Zone.Battlefield, "into your hand" => Zone.Hand, "into your graveyard" => Zone.Graveyard, _ => Zone.Library };
            return [new RevealTopSortEffect(rf, Z(m.Groups["a"].Value), m.Groups["ta"].Success, Z(m.Groups["b"].Value))];
        }
        // The Hunger Tide Rises IV.
        if ((m = Regex.Match(t, @"^Sacrifice any number of creatures\. Search your library and/or graveyard for an? (?<f>[\w ]+?) card with mana value less than or equal to the number of creatures sacrificed this way and put it onto the battlefield\. If you search your library this way, shuffle\.?$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } hf)
        {
            var sac = st.Add(new ChoiceSpec(ChoiceKind.Card, "creatures to sacrifice", CardFilter.Parse("creature"), Zone.Battlefield, Whose.You, 0, 99));
            var pick = st.Add(new ChoiceSpec(ChoiceKind.Card, $"a {m.Groups["f"].Value} card (mana value up to the number sacrificed)", hf, Zone.Library, Whose.You, 0, 1)
                { AlsoGraveyard = true });
            return [new SacrificeThenFetchEffect(sac, pick)];
        }
        return null;
    }

    /// <summary>"its power" in "this creature gets +X/+X, where X is its power": of the card itself, or of the one that set
    /// off the trigger when "it" means that. Null if the subject is another card.</summary>
    private static XCount? PowerOfSubject(string who, State st) =>
        Regex.IsMatch(who, $@"^(?:{st.Self})$", I) ? new XCount { SelfPower = true }
        : !who.Equals("it", I2) || st.LastCard >= 0 || st.LastMade || st.LastHost ? null
        : st.EventCard ? new XCount(EventPower: true) : new XCount { SelfPower = true };

    /// <summary>"This spell costs {1} less to cast for each creature in your party." Null if what it counts isn't read, or is
    /// something only known once the card is on the battlefield or an ability resolves.</summary>
    internal static CostLessPer? CostLessOf(string line) =>
        Regex.Match(line, @"^This spell costs \{(?<n>\d+)\} less to cast for each (?<per>[^.]+)\.?$") is { Success: true } m
        && (XOf("the number of " + Plural(m.Groups["per"].Value)) ?? XOf("the number of " + m.Groups["per"].Value)) is
            { FromCost: false, FromEvent: false, SelfCounters: null, Kicks: false, PaidLife: false, SelfPower: false } per
            ? new CostLessPer(int.Parse(m.Groups["n"].Value), per) : null;

    /// <summary>"the number of creatures you control", "your life total", "the number of cards in your hand", "half ...".</summary>
    private static XCount? XOf(string text)
    {
        var half = text.StartsWith("half ");
        if (half) text = Regex.Replace(text[5..], @",? rounded down$", "");
        if (text == "your life total") return new XCount(Life: true, Half: half);
        if (Regex.IsMatch(text, @"^(this creature|it|that creature)'s power$|^the power of that creature$")) return new XCount(EventPower: true);
        if (Regex.IsMatch(text, @"^(it|that creature)'s toughness$")) return new XCount { EventToughness = true };
        if (Regex.IsMatch(text, @"^(its|that card's|that spell's|that creature's|that permanent's) mana value$")) return new XCount { EventManaValue = true };
        if (Regex.IsMatch(text, @"^the number of poison counters? your opponents have$")) return new XCount { OpponentPoison = true };
        if (Regex.IsMatch(text, @"^the number of opponents you have$")) return new XCount { OpponentCount = true };
        if (text == "the number of creatures in your party") return new XCount { Party = true };
        if (text == "the number of creatures attacking you") return new XCount { AttackingYou = true };
        if (Regex.IsMatch(text, @"^the greatest power among creatures you control$")) return new XCount { GreatestPower = true };
        if (Regex.IsMatch(text, @"^the greatest mana value among permanents you control$")) return new XCount { GreatestManaValue = true };
        if (Regex.IsMatch(text, @"^the mana value of a commander you own on the battlefield or in the command zone$")) return new XCount { CommanderManaValue = true };
        if (Regex.IsMatch(text, @"^the number of different powers? among creatures you control$")) return new XCount { DistinctPowers = true };
        if (text == "the number of creatures that died this turn") return new XCount { DiedAll = true };
        if (Regex.IsMatch(text, @"^the number of foretold cards? you own in exile$")) return new XCount { Foretold = true };
        if (text == "the number of cards in your hand") return new XCount(Hand: true, Half: half);
        if (Regex.Match(text, @"^your devotion to (?<c>white|blue|black|red|green)$") is { Success: true } dv) return new XCount(Devotion: ColorLetters(dv.Groups["c"].Value)[0]);
        if (text == "the number of creatures that died under your control this turn") return new XCount(DiedYours: true);
        // Geralf: "the sacrificed creature's toughness"; Altar of Dementia: "... power"; Sacrifice: "... mana value".
        if (Regex.Match(text, @"^(?:the sacrificed (?:creature|permanent|artifact)'s (?<s>power|toughness|mana value)|the (?<s>power|toughness|mana value) of the sacrificed (?:creature|permanent|artifact))$") is { Success: true } sx)
            return sx.Groups["s"].Value switch
            {
                "toughness" => new XCount(SacrificedToughness: true),
                "power" => new XCount { SacrificedPower = true },
                _ => new XCount { SacrificedManaValue = true },
            };
        if (Regex.IsMatch(text, @"^the number of opponents? who controls? fewer creatures than you$")) return new XCount { FewerCreatureOpponents = true };
        // Oreskos Explorer: "the number of players who control (at least two) more lands than you".
        if (Regex.Match(text, @"^the number of (?:players|opponents) who control (?:at least (?<n>two|three) )?more lands than you$") is { Success: true } ml)
            return new XCount { MoreLandsBy = ml.Groups["n"].Value switch { "two" => 2, "three" => 3, _ => 1 } };
        if (Regex.Match(text, @"^the number of (?<k>[\w+/-]+) counters? on (?:it|this \w+|[A-Z][\w' .,-]*)$") is { Success: true } sc) return new XCount { SelfCounters = sc.Groups["k"].Value };
        // Warden of the Grove: "the number of counters on this creature": every kind.
        if (Regex.IsMatch(text, @"^the number of counters on (?:this \w+|[A-Z][\w' .,-]*)$")) return new XCount { SelfCounters = "*" };
        if (Regex.IsMatch(text, @"^the number of times (?:it|this \w+|[A-Z][\w' .,-]*) was kicked$")) return new XCount { Kicks = true };
        if (Regex.IsMatch(text, @"^the (?:amount of )?life paid as (?:it|this \w+|[A-Z][\w' .,-]*) entered(?: the battlefield)?$")) return new XCount { PaidLife = true };
        if (Regex.IsMatch(text, @"^(?:this \w+|[A-Z][\w' .,-]*)'s power$")) return new XCount { SelfPower = true };
        if (Regex.IsMatch(text, @"^the number of opponents? you attacked(?: this turn)?$")) return new XCount { OpponentsAttacked = true };
        if (Regex.IsMatch(text, @"^the number of colou?rs? among permanents you control$")) return new XCount { ColorsAmong = true };
        if (Regex.Match(text, @"^the number of other (?<f>[\w /-]+?) you control$") is { Success: true } ot && CardFilter.Parse(ot.Groups["f"].Value) is { Loose: false } otf)
            return new XCount(otf) { Other = true };
        if (Regex.Match(text, @"^the number of (?<f>[\w -]+?) in all graveyards$") is { Success: true } agy && CardFilter.Parse(agy.Groups["f"].Value) is { Loose: false } agyf)
            return new XCount(agyf, Graveyard: true, AllPlayers: true, Half: half);
        if (Regex.Match(text, @"^the number of (?<f>[\w -]+?) in (?:your opponents'|an opponent's) graveyards?$") is { Success: true } ogy && CardFilter.Parse(ogy.Groups["f"].Value) is { Loose: false } ogyf)
            return new XCount(ogyf, Graveyard: true, Half: half) { Opponents = true };
        if (Regex.Match(text, @"^the number of (?<f>[\w -]+?) in your graveyard$") is { Success: true } gy && CardFilter.Parse(gy.Groups["f"].Value) is { Loose: false } gyf)
            return new XCount(gyf, Graveyard: true, Half: half);
        if (Regex.Match(text, @"^the number of (?<f>[\w -]+?) on the battlefield$") is { Success: true } bf && CardFilter.Parse(bf.Groups["f"].Value) is { Loose: false } bff)
            return new XCount(bff, AllPlayers: true, Half: half);
        if (Regex.Match(text, @"^the number of (?<f>[\w -]+?) you control$") is { Success: true } m && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } f)
            return new XCount(f, Half: half);
        // "creatures you control with a +1/+1 counter on them", "creatures you control with flying".
        if (Regex.Match(text, @"^the number of (?<f>[\w -]+?) you control (?<w>with .+)$") is { Success: true } mw && CardFilter.Parse(mw.Groups["f"].Value + " " + mw.Groups["w"].Value) is var fw && (!fw.Loose || fw.Stat != null))
            return new XCount(fw with { Loose = false }, Half: half);
        if (Regex.Match(text, @"^the number of (?<f>[\w -]+?) (?:your opponents control|you don't control)$") is { Success: true } mo && CardFilter.Parse(mo.Groups["f"].Value) is { Loose: false } fo)
            return new XCount(fo, Half: half) { Opponents = true };
        return null;
    }

    /// <summary>Split on sentence ends, not inside quotes.</summary>
    private static IEnumerable<string> Sentences(string text)
    {
        var start = 0;
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '"') quoted = !quoted;
            if (!quoted && text[i] == '.' && (i + 1 == text.Length || text[i + 1] == ' '))
            {
                yield return text[start..(i + 1)];
                start = i + 1;
            }
        }
        if (start < text.Length) yield return text[start..];
    }

    /// <summary>Only instants and sorceries ("instant or sorcery", "instant"): spells that wait to resolve.</summary>
    private static bool OnlyInstantSorcery(CardFilter f) =>
        f.Types.Length > 0 && f.Types.All(t => t.Equals("instant", StringComparison.OrdinalIgnoreCase) || t.Equals("sorcery", StringComparison.OrdinalIgnoreCase));

    private sealed class State(string self, List<ChoiceSpec> choices, bool eventCard)
    {
        public readonly string Self = self;
        public readonly List<ChoiceSpec> Choices = choices;
        public readonly bool EventCard = eventCard;
        /// <summary>"that spell" is the spell that set off a cast trigger.</summary>
        public bool SpellEvent;
        /// <summary>The card that set off the trigger did it by dying: "exile it" is from the graveyard.</summary>
        public bool EventDied;
        public int LastPlayer = -1, ChosenType = -1;
        public int LastCard { get; set { field = value; LastMade = false; } } = -1;
        /// <summary>The ability countered just before ("Its controller draws a card").</summary>
        public int LastAbility = -1;
        /// <summary>"it" / "that creature" / "those creatures" is what was just manifested (<see cref="CardRef.Created"/>).</summary>
        public bool LastMade;
        /// <summary>"it" is the enchanted creature, said just before.</summary>
        public bool LastHost;
        public string Subject = "you";

        public int Add(ChoiceSpec c)
        {
            Choices.Add(c);
            return Choices.Count - 1;
        }
    }

    /// <summary>"you may cast it until the end of your next turn", "Until end of turn, you may play that card", of what an
    /// <see cref="ExileTopEffect"/> exiled. Without a duration it would be cast there and then: not read.</summary>
    private static MayPlayExiledEffect? MayPlayExiled(string s)
    {
        const string until = "until (?<d>the end of your next turn|end of turn)";
        var m = Regex.Match(s, $@"^{until}, you may (?<v>play|cast) (?:that card|those cards|it|them)$", I);
        if (!m.Success) m = Regex.Match(s, $@"^you may (?<v>play|cast) (?:that card|those cards|it|them) (?:this turn|{until})$", I);
        return m.Success ? new(m.Groups["d"].Value.EndsWith("next turn", I2), m.Groups["v"].Value.Equals("cast", I2)) : null;
    }

    /// <summary>"If it's a land card, ...", with <paramref name="next"/> if that is its "Otherwise, ..."; null if any of it
    /// isn't read, or says something else about the exiled card, or needs a choice (asked before the card is known).</summary>
    private static (IfExiledEffect Effect, bool Otherwise)? IfExiled(string s, string next, State st)
    {
        if (Regex.Match(s, @"^If it's an? (?<f>[\w ]+?) card, (?<then>.+)$", I) is not { Success: true } m
            || CardFilter.Parse(m.Groups["f"].Value) is not { Loose: false } filter) return null;
        var before = st.Choices.Count;
        Effect[]? Part(string t) => MayPlayExiled(t) is { } play ? [play]
            : Regex.IsMatch(t, @"\b(?:it|its|that card|that card's|you may)\b", I) ? null : Sentence(t, st)?.ToArray();
        var otherwise = Regex.Match(next.Trim().TrimEnd('.'), @"^Otherwise, (?<else>.+)$", I);
        var then = Part(m.Groups["then"].Value);
        var other = otherwise.Success ? Part(otherwise.Groups["else"].Value) : [];
        if (then != null && other != null && st.Choices.Count == before) return (new IfExiledEffect(filter, then, other), otherwise.Success);
        st.Choices.RemoveRange(before, st.Choices.Count - before);
        return null;
    }

    private static List<Effect>? Sentence(string s, State st)
    {
        // Forge of Heroes: "put a +1/+1 counter on it if it's a creature and a loyalty counter on it if it's a planeswalker".
        if (Regex.Match(s, @"^put an? (?<k>\S+) counter on it if it's an? (?<t>creature|planeswalker|artifact|enchantment|land)(?: and an? (?<k2>\S+) counter on it if it's an? (?<t2>creature|planeswalker|artifact|enchantment|land))?$", I) is { Success: true } ci
            && st.LastCard >= 0)
        {
            static string Cap(string t) => char.ToUpperInvariant(t[0]) + t[1..].ToLowerInvariant();
            var who = new CardRef(st.LastCard);
            List<Effect> ce = [new CounterEffect(1, ci.Groups["k"].Value, who) { IfType = Cap(ci.Groups["t"].Value) }];
            if (ci.Groups["k2"].Success) ce.Add(new CounterEffect(1, ci.Groups["k2"].Value, who) { IfType = Cap(ci.Groups["t2"].Value) });
            return ce;
        }
        if (TypesAndBase(s, st) is { } tab) return tab;
        if (Clause(s, st) is { } one) return [one];
        // Overseer of Vault 76: "put a +1/+1 counter on each creature you control and they gain vigilance until end of turn".
        if (Regex.Match(s, @"^(?<put>put (?:an?|\w+) \S+ counters? on (?<who>each (?!of )[^,]+?)),? and (?:they|those creatures) gain (?<kw>[\w ,-]+?) until end of turn$", I) is { Success: true } pag
            && KeywordList(pag.Groups["kw"].Value) is { } pagKws && CardRefOf(pag.Groups["who"].Value, st) is { Group: not null } pagWho)
            return Clause(pag.Groups["put"].Value, st) is CounterEffect put ? [put, new GainKeywordsEffect(pagWho, pagKws)] : null;
        // Merfolk Cave-Diver: "this creature gets +1/+0 until end of turn and can't be blocked this turn".
        if (Regex.Match(s, @"^(?<get>(?<who>.+?) gets? \S+ until end of turn) and can't be blocked this turn$", I) is { Success: true } gub)
            return Clause(gub.Groups["get"].Value, st) is { } get
                && Clause((gub.Groups["who"].Value.Contains("target ", I2) ? "it" : gub.Groups["who"].Value) + " can't be blocked this turn", st) is { } ub ? [get, ub] : null;
        // Wild Mongrel: "this creature gets +1/+1 and becomes the color of your choice until end of turn".
        if (Regex.Match(s, @"^(?<who>.+?) gets (?<pt>[+-]\d+/[+-]\d+) and (?<color>becomes the colors? (?:or colors )?of your choice until end of turn)$", I) is { Success: true } gbc)
            return Clause($"{gbc.Groups["who"].Value} gets {gbc.Groups["pt"].Value} until end of turn", st) is { } gets
                && Clause((gbc.Groups["who"].Value.Contains("target ", I2) ? "it" : gbc.Groups["who"].Value) + " " + gbc.Groups["color"].Value, st) is { } color ? [gets, color] : null;
        // Fae Offering: "create a Clue token, a Food token, and a Treasure token".
        if (Regex.Match(s, @"^create (?<items>an? .+? token(?:,? (?:and )?an? .+? token)+)$", I) is { Success: true } tl)
        {
            var items = Regex.Split(tl.Groups["items"].Value, @",? (?:and )?(?=an? )");
            var tokens = items.Select(i => Regex.Match(i.Trim(), @"^an? (?<d>.+?) token$")).Select(mm => mm.Success ? Token(mm.Groups["d"].Value) : null).ToList();
            return tokens.All(t => t != null) ? tokens.Select(t => (Effect)new TokenEffect(1, t!, false)).ToList() : null;
        }
        // "Each opponent loses 1 life and you gain 1 life", "You draw two cards and lose 2 life", "..., then shuffle".
        var parts = Regex.Split(s, @",? and (?=(?:you |each |target |its |that |they )?(?:draw|lose|gain(?=s? (?:\d+|X|life|that|half)\b)|mill|create|put|return|exile|destroy|search|manifest|attach)s?\b)|, then ", RegexOptions.IgnoreCase);
        if (parts.Length < 2) return null;
        var list = new List<Effect>();
        foreach (var p in parts)
        {
            var clause = p.Trim();
            if (Regex.IsMatch(clause, @"^(draw|lose|gain|mill)s?\b", RegexOptions.IgnoreCase)) clause = st.Subject + " " + clause;
            // Grapple with the Past: "..., then you may return a creature or land card from your graveyard to your hand":
            // a pick that may be left empty.
            var may = Regex.IsMatch(clause, @"^you may ", RegexOptions.IgnoreCase);
            if (may) clause = clause[8..];
            var before = st.Choices.Count;
            if (Clause(clause, st) is not { } e) return null;
            if (may)
            {
                if (st.Choices.Count == before) return null; // nothing to leave out
                for (var i = before; i < st.Choices.Count; i++) st.Choices[i] = st.Choices[i] with { Min = 0 };
            }
            list.Add(e);
        }
        return list;
    }

    private const RegexOptions I = RegexOptions.IgnoreCase;

    private static Effect? Clause(string s, State st)
    {
        Match m;
        var self = st.Self;
        if (ClauseMore(s, st) is { } more) return more;
        if (Regex.IsMatch(s, @"^each player gains control of all creatures they own$", I)) return new OwnersRegainEffect();
        if (Regex.IsMatch(s, $@"^attach (?:this Aura|{self}) to that creature$", I) && st.EventCard) return new AttachToEventEffect();
        if (Regex.IsMatch(s, @"^populate$", I))
            return new PopulateEffect(st.Add(PopulateEffect.Choice));
        if ((m = Regex.Match(s, @"^populate (?:(?<n>\w+) times|twice)$", I)).Success
            && (!m.Groups["n"].Success ? 2 : m.Groups["n"].Value == "X" ? -1 : Number(m.Groups["n"].Value)) is { } populates)
            return new PopulateTimesEffect(populates);
        // Relic of Progenitus: "Target player exiles a card from their graveyard": they pick it.
        if (Regex.IsMatch(s, @"^target player exiles a card from their graveyard$", I))
        {
            var who = st.Add(new ChoiceSpec(ChoiceKind.Player, "target player", CardFilter.Any, Zone.Battlefield, Whose.Any, 1, 1));
            var pick = new ChoiceSpec(ChoiceKind.Card, "a card from your graveyard to exile", CardFilter.Any, Zone.Graveyard, Whose.You, 1, 1);
            return new PlayerMayEffect(Who.Target, who, new Ability(AbilityKind.Triggered, "Exile a card from your graveyard.", [new MoveEffect(new CardRef(0), Zone.Exile)], true, [pick])) { Must = true };
        }
        // Rhystic Study: "(you may) draw a card unless that player pays {1}".
        if ((m = Regex.Match(s, @"^(?<what>draw (?:a card|\w+ cards)) unless that player pays (?<cost>(?:\{[^}]+\})+)$", I)).Success && Clause(m.Groups["what"].Value, st) is { } upe)
            return new UnlessPaysEffect(m.Groups["cost"].Value, [upe]);
        // Twisted Abomination: "Regenerate this creature"; "Regenerate target creature".
        if ((m = Regex.Match(s, @"^regenerate (?<what>.+)$", I)).Success && CardRefOf(m.Groups["what"].Value, st) is { } rg) return new RegenerateEffect(rg);
        // ---- Leaving and coming back ----
        // Conclave Tribunal: "exile target nonland permanent an opponent controls until this enchantment leaves the battlefield".
        if ((m = Regex.Match(s, $@"^exile (?<what>.+?) until {self} leaves the battlefield$", I)).Success && Target(m.Groups["what"].Value, st) is { } ut)
            return new MoveEffect(new CardRef(ut), Zone.Exile) { UntilLeaves = true };
        // Oblivion Ring: "return the exiled card to the battlefield under its owner's control".
        if (Regex.IsMatch(s, @"^return the exiled cards? to the battlefield under (?:its owner's|their owners') control$", I))
            return new ReturnExiledEffect();
        // Momentary Blink: "... then return it to the battlefield under its owner's control"; Mistmeadow Witch: "... at
        // the beginning of the next end step".
        if ((m = Regex.Match(s, @"^return (?<what>it|that card|that creature|those cards|the exiled card) to the battlefield under (?<whose>its owner's|their owners'|your) control(?<end> at the beginning of the next end step)?$", I)).Success
            && st.LastCard >= 0)
        {
            if (m.Groups["end"].Success)
                return m.Groups["whose"].Value != "your" ? new DelayedReturnEffect(st.LastCard)
                    : st.EventCard ? new DelayedEffect([new ReturnEventEffect(0)], s) : null;
            return new MoveEffect(new CardRef(st.LastCard), Zone.Battlefield, ToController: m.Groups["whose"].Value == "your") { ToOwner = m.Groups["whose"].Value != "your" };
        }
        // Condemn: "Put target attacking creature on the bottom of its owner's library"; Temporal Spring: "on top".
        if ((m = Regex.Match(s, @"^put (?<what>.+?) on (?<where>top|the top|the bottom) of (?:its owner's|their owners'|your) library$", I)).Success
            && !Regex.IsMatch(m.Groups["what"].Value, $"^(?:{self})$", I) && Target(m.Groups["what"].Value, st) is { } lt)
            return new MoveEffect(new CardRef(lt), Zone.Library) { Bottom = m.Groups["where"].Value == "the bottom" };
        // Swords to Plowshares: "Its controller gains life equal to its power"; Condemn: "... its toughness".
        if ((m = Regex.Match(s, @"^its controller gains life equal to its (?<stat>power|toughness)$", I)).Success && st.LastCard >= 0)
            return new StatLifeEffect(st.LastCard, m.Groups["stat"].Value.Equals("toughness", StringComparison.OrdinalIgnoreCase));
        if (NextUpkeepClause(s, st) is { } nextUpkeep) return nextUpkeep;
        // Path to Exile: "Its controller may search their library ..."; Questing Phelddagrif: "Target opponent may draw a card":
        // that player's to do or not.
        // (Searches: EachSearchEffect, below.)
        if ((m = Regex.Match(s, @"^(?<who>its controller|target opponent|target player|that player) may (?<rest>(?!search).+)$", I)).Success)
        {
            var rest = Regex.Replace(Regex.Replace(m.Groups["rest"].Value, @"\btheir\b", "your"), @"\bthey\b", "you");
            var (pe, pc, pok, _, px) = Effects(rest, self, 0, []);
            if (!pok || pe.Any(e => e is ByHandEffect) || WhoOf(m.Groups["who"].Value, st) is not { } pw) return null;
            return new PlayerMayEffect(pw.Who, pw.Slot, new Ability(AbilityKind.Triggered, char.ToUpperInvariant(rest[0]) + rest[1..] + ".", pe, true, pc, XFrom: px));
        }
        // Merfolk Looter: "draw a card, then discard a card".
        if ((m = Regex.Match(s, @"^(?:you )?discard (?<n>a|an|one|two|three) cards?$", I)).Success)
            return new DiscardEffect(Who.You, -1, Number(m.Groups["n"].Value) ?? 1, false);
        // Moment's Peace.
        if (Regex.IsMatch(s, @"^prevent all combat damage that would be dealt this turn$", I)) return new FogEffect();
        // Druid's Deliverance, Inkshield.
        if (Regex.IsMatch(s, @"^prevent all combat damage that would be dealt to you this turn$", I)) return new FogEffect { ToYou = true };
        // Arachnogenesis: "Prevent all combat damage that would be dealt this turn by non-Spider creatures"; Obscuring
        // Haze: "Prevent all damage that would be dealt this turn by creatures your opponents control".
        if ((m = Regex.Match(s, @"^prevent all (?<combat>combat )?damage that would be dealt (?:this turn by (?<f>.+?)|by (?<f>.+?) this turn)$", I)).Success
            && !m.Groups["f"].Value.Contains("target") && !m.Groups["f"].Value.Contains("source"))
        {
            var fogWho = m.Groups["f"].Value;
            var byWhose = Whose.Any;
            if (Regex.Match(fogWho, @" (?<c>your opponents control|you don't control|you control)$", I) is { Success: true } fogC)
            {
                byWhose = fogC.Groups["c"].Value == "you control" ? Whose.You : Whose.Opponents;
                fogWho = fogWho[..fogC.Index];
            }
            if (CardFilter.Parse(fogWho) is { Loose: false } fogF && fogF.Types.Contains("creature"))
                return new FogEffect { By = fogF, ByWhose = byWhose, AllDamage = !m.Groups["combat"].Success, What = m.Groups["f"].Value };
        }

        if ((m = Regex.Match(s, $@"^your life total becomes? the number of (?<kind>\S+) counters on {self}$", I)).Success)
            return new SetLifeToCountersEffect(m.Groups["kind"].Value);
        // Animal Friend.
        if (Regex.IsMatch(s, @"^put a \+1/\+1 counter on that token for each Aura and Equipment attached to this creature other than .+$", I))
            return new CountersOnCreatedEffect("+1/+1");
        if (Regex.IsMatch(s, @"^investigate$", I)) return new TokenEffect(1, "Clue", false);
        // Duress, Thoughtseize, Inquisition of Kozilek, Coercion.
        if ((m = Regex.Match(s, @"^(?<who>target opponent|target player|each opponent) reveals their hand$", I)).Success && WhoOf(m.Groups["who"].Value, st) is { } rw)
            return new RevealHandEffect(rw.Who, rw.Slot);
        if ((m = Regex.Match(s, @"^you choose (?:an?|one) (?<f>[\w ,-]*?)\s?card from it(?<with> with .+)?$", I)).Success && st.LastPlayer >= 0
            && CardFilter.Parse((m.Groups["f"].Value + m.Groups["with"].Value).Trim()) is { Loose: false } hpf)
        {
            var what = (m.Groups["f"].Value.Trim() + m.Groups["with"].Value).Trim();
            return new HandPickEffect(Who.Target, st.LastPlayer, hpf, what == "" ? "any" : what);
        }
        // Mind Rot, Hymn to Tourach.
        if ((m = Regex.Match(s, @"^(?<who>target opponent|target player|each opponent|each player|that player) discards (?<n>\w+) cards?(?<rand> at random)?$", I)).Success
            && Number(m.Groups["n"].Value) is { } dn2 && dn2 > 0 && WhoOf(m.Groups["who"].Value, st) is { } dw)
            return new DiscardEffect(dw.Who, dw.Slot, dn2, m.Groups["rand"].Success);
        if (Regex.IsMatch(s, @"^you lose life equal to (?:that permanent's|that creature's|that spell's|its) mana value$", I) && st.LastCard >= 0)
            return new LoseLifeMvEffect(st.LastCard);
        if (Regex.IsMatch(s, @"^exile all graveyards$", I)) return new ExileGraveyardsEffect(Who.EachPlayer);
        if ((m = Regex.Match(s, @"^exile (?<who>target player|target opponent|each opponent)'s graveyard$", I)).Success && WhoOf(m.Groups["who"].Value, st) is { } gw)
            return new ExileGraveyardsEffect(gw.Who, gw.Slot);
        if ((m = Regex.Match(s, @"^until your next turn, (?<who>.+?) can't be blocked$", I)).Success)
            return CardRefOf(m.Groups["who"].Value, st) is { } unt ? new UnblockableEffect(unt, true) : null;
        if ((m = Regex.Match(s, @"^(?<who>.+?) can't be blocked this turn$", I)).Success)
            return CardRefOf(m.Groups["who"].Value, st) is { } ub ? new UnblockableEffect(ub) : null;
        // Spawning Bed: "They have "Sacrifice this token: Add {C}."": the token has it already.
        if (Regex.IsMatch(s, @"^(?:they|it|those tokens) (?:have|has) ""[^""]+""$", I)) return new NothingEffect();
        if (Regex.IsMatch(s, $@"^untap {self}$", I)) return new TapEffect(new CardRef(Self: true), false);
        if ((m = Regex.Match(s, @"^you (?<rest>create .+)$", I)).Success) return Clause(m.Groups["rest"].Value, st);
        // Field of Ruin: "Each player searches their library for a basic land card, puts it onto the battlefield, then
        // shuffles"; Volatile Fault: "That player may search ...".
        if ((m = Regex.Match(s, @"^(?<who>each player|each opponent|that player|its controller) (?<may>may )?search(?:es)? their library for (?<what>.+?), puts? (?:it|them|that card|those cards) (?<dest>onto the battlefield|into their hand)(?<tapped> tapped)?, then shuffles?$", I)).Success
            && SearchAbility.Parse($"search your library for {m.Groups["what"].Value}, put it {(m.Groups["dest"].Value == "into their hand" ? "into your hand" : "onto the battlefield")}{m.Groups["tapped"].Value}, then shuffle") is { } es)
        {
            var who = m.Groups["who"].Value.ToLowerInvariant();
            (Who Who, int Slot)? ew = who is "that player" or "its controller" && st.LastPlayer < 0
                ? st.LastCard >= 0 ? (Who.ControllerOf, st.LastCard) : null
                : WhoOf(who, st);
            return ew is { } e2 ? new EachSearchEffect(e2.Who, e2.Slot, es, m.Groups["may"].Success) : null;
        }
        // Victimize: "Choose two target creature cards in your graveyard. ... return the chosen cards to the battlefield tapped."
        if ((m = Regex.Match(s, @"^choose (?<what>(?:a|an|one|two|three|up to \w+) target .+|target (?!.*\b(?:and|spell|ability)\b).+)$", I)).Success)
            return Target(m.Groups["what"].Value, st) is { } cs ? new ChosenEffect(cs) : null;
        if ((m = Regex.Match(s, @"^return the chosen cards? to the battlefield(?<t> tapped)?(?: under your control)?$", I)).Success && st.LastCard >= 0)
            return new MoveEffect(new CardRef(st.LastCard), Zone.Battlefield, m.Groups["t"].Success, ToController: true);
        // Royal Treatment: "Create a Royal Role token attached to that creature".
        if ((m = Regex.Match(s, @"^create an? (?<desc>.+?) token attached to (?<who>.+)$", I)).Success && Token(m.Groups["desc"].Value) is { } attachLabel
            && CardRefOf(m.Groups["who"].Value, st) is { } atr)
            return new TokenEffect(1, attachLabel, false, AttachTo: atr);
        if (Regex.IsMatch(s, $@"^create a token that's a copy of {self}$", I)) return new CopySelfEffect();
        // Squirrel Sanctuary: "return this enchantment to its owner's hand".
        if (Regex.IsMatch(s, $@"^return {self} to its owner's hand$", I)) return new MoveEffect(new CardRef(Self: true), Zone.Hand);
        // Verdant Command: "Target player creates two tapped 1/1 green Squirrel creature tokens".
        if ((m = Regex.Match(s, @"^(?<who>target player|target opponent) creates (?<rest>.+)$", I)).Success)
        {
            var at = st.Choices.Count;
            if (WhoOf(m.Groups["who"].Value, st) is not { } tw) return null;
            if (Clause("create " + m.Groups["rest"].Value, st) is TokenEffect te) return te with { PlayerSlot = tw.Slot };
            st.Choices.RemoveRange(at, st.Choices.Count - at);
            return null;
        }
        if ((m = Regex.Match(s, @"^play the exiled card without paying its mana cost(?: if you attacked with (?<n>\w+) or more creatures this turn| if creatures you control have total power (?<p>\d+) or greater)?$", I)).Success)
            return new PlayHiddenEffect(m.Groups["n"].Success ? Number(m.Groups["n"].Value) ?? 0 : 0) { MinPower = m.Groups["p"].Success ? int.Parse(m.Groups["p"].Value) : 0 };
        // Gray Merchant: "You gain life equal to the life lost this way"; Enter the God-Eternals: "... the damage dealt this way".
        if ((m = Regex.Match(s, @"^you gain life equal to the (?<what>life lost|damage dealt) this way$", I)).Success)
            return new GainEqualEffect(m.Groups["what"].Value == "damage dealt");
        // Liliana: "You may cast Zombie spells from your graveyard this turn".
        if ((m = Regex.Match(s, @"^cast (?<f>[\w -]+?) spells from your graveyard this turn$", I)).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } gcf)
            return new GraveyardCastEffect(gcf, m.Groups["f"].Value);
        // Havengul Lich: "You may cast target creature card in a graveyard this turn".
        if ((m = Regex.Match(s, @"^cast (?<what>target .+? card in (?:a|your|an opponent's) graveyard) this turn$", I)).Success)
            return Target(m.Groups["what"].Value, st) is { } gct ? new CastTargetFromGraveyardEffect(gct, false) : null;
        if (CounterAbilityClause(s, st) is { } counterAbility) return counterAbility;
        // Undermine, Sinister Sabotage: a spell waiting to resolve.
        // Overwhelming Intellect: "Counter target creature spell".
        if ((m = Regex.Match(s, @"^counter target (?:(?<f>[\w ]+?) )?spell$", I)).Success)
        {
            var sf = m.Groups["f"].Success ? CardFilter.Parse(m.Groups["f"].Value) : CardFilter.Any;
            if (sf.Loose) return null;
            var slot = st.LastCard = st.Add(new ChoiceSpec(ChoiceKind.Spell, m.Groups["f"].Success ? $"target {m.Groups["f"].Value} spell" : "target spell", sf, Zone.Graveyard, Whose.Any, 1, 1));
            return new CounterSpellEffect(slot);
        }
        // Twincast: "Copy target instant or sorcery spell"; Nivix Guildmage: "... spell you control"; Echo Mage:
        // "... twice"; Narset's Reversal: "..., then return it to its owner's hand". Only instants and sorceries: a
        // copy of a permanent spell would be a token.
        if ((m = Regex.Match(s, @"^copy target (?<f>[\w ]+?) spell(?<you> you control)?(?<mv> with mana value \d+ or less)?(?<twice> twice)?(?<ret>, then return it to its owner's hand)?$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value + m.Groups["mv"].Value) is { Loose: false } cpf && OnlyInstantSorcery(cpf))
        {
            var slot = st.LastCard = st.Add(new ChoiceSpec(ChoiceKind.Spell, $"target {m.Groups["f"].Value} spell{m.Groups["you"].Value}{m.Groups["mv"].Value}", cpf, Zone.Graveyard,
                m.Groups["you"].Success ? Whose.You : Whose.Any, 1, 1));
            return new CopySpellEffect(slot, m.Groups["twice"].Success ? 2 : 1) { ThenReturn = m.Groups["ret"].Success };
        }
        // Swarm Intelligence: "Whenever you cast an instant or sorcery spell, you may copy that spell"; Double Down: any spell.
        if (Regex.IsMatch(s, @"^copy (?:that spell|it)(?: and you may choose new targets for the copy)?$", I) && st.SpellEvent) return new CopySpellEffect(-1) { Event = true };
        // Crippling Fear, Distant Melody.
        if (Regex.IsMatch(s, @"^choose a creature type$", I))
            return new ChosenEffect(st.ChosenType = st.Add(new ChoiceSpec(ChoiceKind.CreatureType, "a creature type", CardFilter.Any, Zone.Battlefield, Whose.Any, 1, 1)));
        if ((m = Regex.Match(s, @"^creatures that (?<not>aren't|are) of the chosen type get (?<p>[+-]\d+)/(?<t>[+-]\d+) until end of turn$", I)).Success && st.ChosenType >= 0)
            return new TypePumpEffect(st.ChosenType, m.Groups["not"].Value == "aren't", int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value));
        // Kindred Dominance, Raise the Palisade.
        if ((m = Regex.Match(s, @"^(?<verb>destroy|return) all creatures (?:that (?<not>aren't|are) )?of the chosen type(?<hand> to their owners' hands)?$", I)).Success
            && st.ChosenType >= 0 && m.Groups["verb"].Value.Equals("return", StringComparison.OrdinalIgnoreCase) == m.Groups["hand"].Success)
        {
            var ofType = new OfChosenType(st.ChosenType, m.Groups["not"].Value.Equals("aren't", StringComparison.OrdinalIgnoreCase));
            return m.Groups["hand"].Success ? new BounceAllEffect(CardFilter.Parse("creatures"), Whose.Any) { OfType = ofType }
                : new DestroyAllEffect(CardFilter.Parse("creatures"), Whose.Any) { OfType = ofType };
        }
        // Grimoire of the Dead; Zombie Apocalypse.
        if ((m = Regex.Match(s, @"^put all (?<f>[\w -]+?) cards from all graveyards onto the battlefield under your control$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } mrf)
            return new MassReturnEffect(mrf, true, false);
        if ((m = Regex.Match(s, @"^return all (?<f>[\w -]+?) cards from your graveyard to the battlefield(?<t> tapped)?$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } mrf2)
            return new MassReturnEffect(mrf2, false, m.Groups["t"].Success);
        // Roar of Reclamation: "Each player returns all artifact cards from their graveyard to the battlefield".
        if ((m = Regex.Match(s, @"^each player returns all (?<f>[\w -]+?) cards from their graveyard to the battlefield(?<t> tapped)?$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } mrf3)
            return new MassReturnEffect(mrf3, true, m.Groups["t"].Success) { EachOwn = true };
        // Necromantic Selection: "return a creature card put into a graveyard this way to the battlefield under your control".
        if ((m = Regex.Match(s, @"^return an? (?<f>[\w -]+?) card put into a graveyard this way to the battlefield under your control$", I)).Success
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } pdf)
            return new PickDestroyedEffect(pdf);
        if (Regex.IsMatch(s, $@"^exile {self}$", I)) return new ExileSelfEffect();
        // All Hallow's Eve; Inspiring Refrain ("with three time counters on it").
        if ((m = Regex.Match(s, $@"^exile {self} with (?<n>\w+) (?<k>[\w-]+) counters? on it$", I)).Success && Number(m.Groups["n"].Value) is { } exn and > 0)
            return new ExileSelfEffect { Counters = exn, Kind = m.Groups["k"].Value.ToLowerInvariant() };
        // Grave Betrayal: "return it to the battlefield under your control with an additional +1/+1 counter on it at the
        // beginning of the next end step"; Avacyn, Angel of Horror: "return that card to the battlefield under your control at
        // the beginning of the next end step".
        if ((m = Regex.Match(s, @"^return (?:it|that card) to the battlefield under your control(?<c> with an additional \+1/\+1 counter on it)? at the beginning of the next end step$", I)).Success && st.EventCard)
            return new DelayedEffect([new ReturnEventEffect(m.Groups["c"].Success ? 1 : 0)], s);
        // Lazotep Plating: "You and permanents you control gain hexproof until end of turn".
        if ((m = Regex.Match(s, @"^you and permanents you control gain (?<kw>.+) until end of turn$", I)).Success && KeywordList(m.Groups["kw"].Value) is { } ypk)
            return new GainKeywordsEffect(new CardRef(Group: CardFilter.Parse("permanent"), GroupWhose: Whose.You), ypk);
        // Endure N: "put N +1/+1 counters on it or create an N/N white Spirit creature token" (your choice, as it resolves).
        if ((m = Regex.Match(s, $@"^(?<who>{self}|it|target creature you control) endures (?<n>\d+|X)$", I)).Success && CardRefOf(m.Groups["who"].Value, st) is { } enw)
        {
            var mode = st.Add(new ChoiceSpec(ChoiceKind.Mode, "+1/+1 counters or a Spirit token", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)
                { Labels = ["+1/+1 counters", "Spirit token"] });
            var endN = m.Groups["n"].Value == "X" ? -1 : int.Parse(m.Groups["n"].Value);
            return new EndureEffect(enw, endN, mode, new TokenEffect(1, "*/* Spirit", false) { XSize = true });
        }
        // Geralf: "Create an X/X blue Zombie creature token".
        if ((m = Regex.Match(s, @"^create an X/X (?<desc>.+?) token$", I)).Success && Token(m.Groups["desc"].Value) is { } xl)
            return new TokenEffect(1, "*/* " + xl, false) { XSize = true };
        // Vito: "target opponent loses that much life".
        if ((m = Regex.Match(s, @"^(?<who>target opponent|target player|each opponent|you) (?<v>loses?|gains?) that much life$", I)).Success && WhoOf(m.Groups["who"].Value, st) is { } tml)
            return new LifeEffect(tml.Who, m.Groups["v"].Value.StartsWith("lose", StringComparison.OrdinalIgnoreCase) ? -1 : 1, tml.Slot) { PerX = true };
        // Vito: "Creatures you control gain lifelink until end of turn".
        if ((m = Regex.Match(s, @"^(?<f>[\w ]+?) you control gain (?<kw>[\w ,-]+) until end of turn$", I)).Success && KeywordList(m.Groups["kw"].Value) is { } ygk
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } ygf)
            return new GainKeywordsEffect(new CardRef(Group: ygf, GroupWhose: Whose.You), ygk);
        // Chrome Mox, Panoptic Mirror (imprint).
        if ((m = Regex.Match(s, @"^exile an? (?<f>.+?) card(?<x> with mana value X)? from your hand$", I)).Success && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } imf)
            return new ImprintEffect(st.Add(new ChoiceSpec(ChoiceKind.Card, $"a {m.Groups["f"].Value} card to exile", imf, Zone.Hand, Whose.You, 0, 1)), true, m.Groups["x"].Success);
        // Sensei's Divining Top.
        if (Regex.IsMatch(s, $@"^put {self} on top of its owner's library$", I)) return new MoveEffect(new CardRef(Self: true), Zone.Library);
        // Cauldron Familiar.
        if (Regex.IsMatch(s, $@"^return {self} from your graveyard to the battlefield$", I)) return new ReturnSelfEffect();
        // Imp's Mischief, Willbender.
        if (RedirectClause(s, st) is { } redirect) return redirect;
        // Mortuary.
        if (Regex.IsMatch(s, @"^put that card on top of your library$", I) && st.EventCard) return new EventToLibraryEffect();
        // Sacrifice: "add X {B}" (X from "an amount of {B} equal to ...").
        if ((m = Regex.Match(s, @"^add X (?<m>\{[WUBRGC]\})$", I)).Success)
            return new AddManaEffect(m.Groups["m"].Value[1..2]) { PerX = true };
        // The Eternity Elevator: "add X mana of any one color".
        if (Regex.IsMatch(s, @"^add X mana of any one colou?r$", I))
            return new AddManaEffect("") { PerX = true, ColorSlot = st.Add(new ChoiceSpec(ChoiceKind.Color, "a color", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)) };
        // Prismatic Lens: "add one mana of any color".
        if (Regex.IsMatch(s, @"^add one mana of any colou?r$", I))
            return new AddManaEffect("") { ColorSlot = st.Add(new ChoiceSpec(ChoiceKind.Color, "a color", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)) };
        // "{T}, Sacrifice an artifact: Add three mana of any one color.".
        if ((m = Regex.Match(s, @"^add (?<n>two|three|four|five) mana of any one colou?r$", I)).Success)
            return new AddManaEffect("") { Times = Number(m.Groups["n"].Value.ToLowerInvariant())!.Value, ColorSlot = st.Add(new ChoiceSpec(ChoiceKind.Color, "a color", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)) };
        // The Golden Throne: "add three mana in any combination of colors": a color picked for each.
        if ((m = Regex.Match(s, @"^add (?<n>two|three|four|five) mana in any combination of colou?rs$", I)).Success)
            return new AddManaEffect("")
            {
                ColorSlots = Enumerable.Range(1, Number(m.Groups["n"].Value.ToLowerInvariant())!.Value)
                    .Select(i => st.Add(new ChoiceSpec(ChoiceKind.Color, $"a color (mana {i})", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1))).ToArray(),
            };
        // Orcish Lumberjack: "add three mana in any combination of {R} and/or {G}": {R}{R}{R}, {R}{R}{G}, ...
        if ((m = Regex.Match(s, @"^add (?<n>two|three|four|five) mana in any combination of \{(?<a>[WUBRGC])\} and/or \{(?<b>[WUBRGC])\}$", I)).Success)
        {
            var n = Number(m.Groups["n"].Value.ToLowerInvariant())!.Value;
            var mixes = Enumerable.Range(0, n + 1).Select(k => new string(m.Groups["a"].Value[0], n - k) + new string(m.Groups["b"].Value[0], k)).ToArray();
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Mode, "the mana to add", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)
                { Labels = mixes.Select(o => string.Concat(o.Select(c => $"{{{c}}}"))).ToArray() });
            return new AddManaEffect("") { Options = mixes, OptionSlot = slot };
        }
        // Castle Sengir: "add {U} or {R}"; Twilight Mire: "add {B}{B}, {B}{G}, or {G}{G}".
        if ((m = Regex.Match(s, @"^add (?<o>(?:\{[WUBRGC]\})+)(?:, (?<o>(?:\{[WUBRGC]\})+))*,? or (?<o>(?:\{[WUBRGC]\})+)$", I)).Success)
        {
            var options = m.Groups["o"].Captures.Select(c => c.Value).ToArray();
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Mode, "the mana to add", CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1) { Labels = options });
            return new AddManaEffect("") { Options = options.Select(o => string.Concat(o.Where(char.IsLetter))).ToArray(), OptionSlot = slot };
        }
        // Black Market: "add {B} for each charge counter on this enchantment"; Rose: "add {R}".
        if ((m = Regex.Match(s, $@"^add (?<m>(?:\{{[WUBRGC]\}})+)(?: for each (?<k>\S+) counter on {self})?$", I)).Success)
            return new AddManaEffect(string.Concat(Regex.Matches(m.Groups["m"].Value, "[WUBRGC]").Select(x => x.Value)), m.Groups["k"].Success ? m.Groups["k"].Value : null);
        // Kellogg: "gain control of target creature for as long as you control Kellogg".
        if ((m = Regex.Match(s, $@"^gain control of (?<t>target .+?) (?:for as long as you control {self}|until end of turn)$", I)).Success)
            return Target(m.Groups["t"].Value, st) is { } gct2 ? new GainControlEffect(gct2, s.Contains("as long as")) : null;
        // Rubinia Soulsinger: "... for as long as you control Rubinia Soulsinger and Rubinia Soulsinger remains tapped";
        // Vedalken Shackles: "... for as long as this artifact remains tapped".
        if ((m = Regex.Match(s, $@"^gain control of (?<t>target .+?) for as long as (?<c>you control {self} and )?{self} remains tapped$", I)).Success)
            return Target(m.Groups["t"].Value, st) is { } gct4 ? new GainControlEffect(gct4, true) { WhileTapped = true, WhoeverHasIt = !m.Groups["c"].Success } : null;
        // Sliver Overlord: "Gain control of target Sliver" (for good).
        if (!s.Contains("for as long as") && (m = Regex.Match(s, @"^gain control of (?<t>target [\w -]+)$", I)).Success)
            return Target(m.Groups["t"].Value, st) is { } gct3 ? new GainControlEffect(gct3, false) { Forever = true } : null;
        // Yes Man: "Target opponent gains control of Yes Man".
        if ((m = Regex.Match(s, $@"^(?<who>target opponent|target player) gains control of {self}$", I)).Success && WhoOf(m.Groups["who"].Value, st) is { } gcw)
            return new GiveControlEffect(gcw.Slot);
        // Diamond City: "Move a shield counter from this land onto target creature".
        if ((m = Regex.Match(s, $@"^move an? (?<k>\S+) counter from {self} onto (?<t>.+)$", I)).Success)
            return Target(m.Groups["t"].Value, st) is { } mct ? new MoveCounterEffect(m.Groups["k"].Value, mct) : null;
        if ((m = Regex.Match(s, @"^roll (?<n>a|one|two|three|X) six-sided dic?e$", I)).Success)
            return new RollDiceEffect(Number(m.Groups["n"].Value) ?? 1);
        // Stolen Strategy.
        if (Regex.IsMatch(s, @"^exile the top card of each opponent's library$", I)) return new ExileTopOpponentsEffect(false);
        // Martial Coup: "destroy all other creatures" (not the tokens just made).
        if ((m = Regex.Match(s, @"^destroy all other (?<what>[\w ]+)$", I)).Success && CardFilter.Parse(m.Groups["what"].Value) is { Loose: false } dao)
            return new DestroyAllEffect(dao, Whose.Any) { ExceptCreated = true };
        // Vault 75: "Exile all creatures with power 4 or greater".
        if ((m = Regex.Match(s, @"^exile all (?<what>[\w ]+)$", I)).Success && !s.Contains("graveyard") && CardFilter.Parse(m.Groups["what"].Value) is { Loose: false } eaf)
            return new DestroyAllEffect(eaf, Whose.Any) { Exile = true };
        // Amounts and conditions not worked out here: by hand.
        // Hibernation's End: "... a creature card with mana value equal to the number of age counters on this enchantment, ...".
        if (SearchAbility.Parse(s) is { ManaValueCounters: not null } mvs)
            return new SearchEffect(mvs, st.Add(new ChoiceSpec(ChoiceKind.Library, mvs.Text, CardFilter.Any, Zone.Library, Whose.You, 0, mvs.Count, Search: mvs)));
        if (Regex.IsMatch(s, @"\b(for each|equal to|that many|the number of|this way|rather than|unless|as long as|instead|leaves the battlefield|at random)\b", I))
            return null;

        // ---- Player effects: "<who> draws/loses/gains/mills N" ----
        if ((m = Regex.Match(s, @"^(?<who>you|each opponent|each player|each other player|target player|target opponent|its controller|that player) (?<verb>draws?|loses?|gains?|mills?) (?<twice>twice )?(?<n>\w+) (?<what>cards?|life)$", I)).Success)
        {
            var who = WhoOf(m.Groups["who"].Value, st);
            if (who == null || Number(m.Groups["n"].Value) is not { } n) return null;
            // Drown in Dreams: "Target player mills twice X cards."
            var twice = m.Groups["twice"].Success;
            if (twice && (n >= 0 || !m.Groups["verb"].Value.StartsWith("mill", StringComparison.OrdinalIgnoreCase))) return null;
            st.Subject = m.Groups["who"].Value;
            var verb = m.Groups["verb"].Value.ToLowerInvariant().TrimEnd('s');
            return verb switch
            {
                "draw" => new DrawEffect(who.Value.Who, n, who.Value.Slot),
                "lose" => new LifeEffect(who.Value.Who, n < 0 ? -1 : -n, who.Value.Slot) { PerX = n < 0 },
                "gain" => new LifeEffect(who.Value.Who, n < 0 ? 1 : n, who.Value.Slot) { PerX = n < 0 },
                "mill" => new MillEffect(who.Value.Who, n, who.Value.Slot) { Times = twice ? 2 : 1 },
                _ => null,
            };
        }
        if ((m = Regex.Match(s, @"^(?<who>each player|each opponent|each other player|target player|target opponent) sacrifices? (?<n>\w+) (?<what>.+?)(?: of their choice)?$", I)).Success
            && Number(m.Groups["n"].Value) is { } sn && WhoOf(m.Groups["who"].Value, st) is { } sw)
        {
            var what = m.Groups["what"].Value;
            return new SacrificeEachEffect(sw.Who, sn, CardFilter.Parse(what), what, sw.Slot);
        }
        if ((m = Regex.Match(s, @"^(?<kind>scry|surveil) (?<n>\d+)$", I)).Success)
        {
            var n = int.Parse(m.Groups["n"].Value);
            var surveil = m.Groups["kind"].Value.Equals("surveil", StringComparison.OrdinalIgnoreCase);
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Top, surveil ? "cards to put into your graveyard" : "cards to put on the bottom",
                CardFilter.Any, Zone.Library, Whose.You, 0, n));
            return new ScryEffect(n, surveil, slot);
        }
        if ((m = Regex.Match(s, @"^pay (?<cost>(\{[^}]+\})+)$", I)).Success) return new PayEffect(m.Groups["cost"].Value);
        if ((m = Regex.Match(s, @"^remove (?<n>\w+) (?<kind>\S+) counters from among (?<f>[\w ]+) you control$", I)).Success && Number(m.Groups["n"].Value) is { } rn && rn > 0
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } rcaf)
        {
            var kind = m.Groups["kind"].Value;
            return new RemoveCountersAmongEffect(rn, kind, rcaf, st.Add(new ChoiceSpec(ChoiceKind.Card,
                $"{kind} counters to remove (any you don't pick are picked for you)", rcaf, Zone.Battlefield, Whose.You, 0, rn) { CounterKind = kind }));
        }
        if ((m = Regex.Match(s, @"^(?<who>you|target player|target opponent|each player|each opponent) loses? all (?<kind>\w+) counters$", I)).Success
            && WhoOf(m.Groups["who"].Value, st) is { } lw)
            return new PlayerCountersGoneEffect(lw.Who, m.Groups["kind"].Value, lw.Slot);
        if ((m = Regex.Match(s, @"^(?<who>each player|each opponent|each other player|target player|target opponent) sacrifices? (?<frac>a tenth|half|a third|a quarter) of the (?<what>.+?) they control of their choice, rounded (?<r>up|down)$", I)).Success
            && WhoOf(m.Groups["who"].Value, st) is { } fw && CardFilter.Parse(m.Groups["what"].Value) is { Loose: false } ff)
        {
            var frac = m.Groups["frac"].Value switch { "a tenth" => 0.1, "half" => 0.5, "a third" => 1.0 / 3, _ => 0.25 };
            return new SacrificeEachEffect(fw.Who, 0, ff, m.Groups["what"].Value, fw.Slot, frac, m.Groups["r"].Value == "up");
        }
        // "... and they gain vigilance until end of turn" after a group: said in the log.
        if (Regex.IsMatch(s, @"^(they|those creatures) gain [\w ,-]+ until end of turn$", I)) return new NoteEffect(s);
        if ((m = Regex.Match(s, @"^exile the top (?<n>\w+) cards? of your library$", I)).Success && Number(m.Groups["n"].Value) is { } en && en > 0)
            return new ExileTopEffect(en);
        if (Regex.IsMatch(s, @"^exile the top card of your library$", I)) return new ExileTopEffect(1);
        if ((m = Regex.Match(s, @"^if it was an? (?<f>.+?) card, (?<rest>.+)$", I)).Success && st.LastCard >= 0)
        {
            var slot = st.LastCard;
            return Sentence(m.Groups["rest"].Value, st) is { } then ? new ConditionalEffect(slot, CardFilter.Parse(m.Groups["f"].Value), then.ToArray()) : null;
        }
        if (Regex.IsMatch(s, $@"^shuffle {self} into its owner's library$", I)) return new ShuffleSelfEffect();
        // Not "... gets +4/+4 and gains trample until end of turn": a pump, below.
        if ((m = Regex.Match(s, @"^(?<who>.+?) gains? (?<kw>[\w ,-]+?) until end of turn$", I)).Success && (!s.Contains("control") || Regex.IsMatch(s, "^target ", I))
            && !Regex.IsMatch(m.Groups["who"].Value, @" gets? [+-]", I))
            return CardRefOf(m.Groups["who"].Value, st) is not { } nr ? null
                : KeywordList(m.Groups["kw"].Value) is { } gkw ? new GainKeywordsEffect(nr, gkw) : new NoteEffect(s, nr);
        if ((m = Regex.Match(s, @"^draw (?<n>\w+) cards?$", I)).Success && Number(m.Groups["n"].Value) is { } dn)
            return new DrawEffect(Who.You, dn);
        // Arcane Denial: "(its controller may) draw up to two cards".
        if ((m = Regex.Match(s, @"^draw up to (?<n>\w+) cards?$", I)).Success && Number(m.Groups["n"].Value) is { } un && un > 0)
            return new DrawUpToEffect(st.Add(new ChoiceSpec(ChoiceKind.Mode, "how many cards to draw", CardFilter.Any, Zone.Battlefield, Whose.You, 0, 1)
                { Labels = [.. Enumerable.Range(1, un).Select(k => k == 1 ? "1 card" : $"{k} cards")] }));
        if ((m = Regex.Match(s, @"^mill (?<n>\w+) cards?$", I)).Success && Number(m.Groups["n"].Value) is { } mn)
            return new MillEffect(Who.You, mn);

        // ---- Damage ----
        if ((m = Regex.Match(s, $@"^(?:{self}|it) deals (?<n>\d+|X) damage to (?<to>.+)$", I)).Success
            // Lavabelly Sliver: "it deals 1 damage to target player or planeswalker and you gain 1 life": two clauses.
            && !Regex.IsMatch(m.Groups["to"].Value, @" and (?:you |each |target |its |that )?(?:draw|lose|gain|mill|create)s?\b", I))
        {
            var n = m.Groups["n"].Value == "X" ? -1 : int.Parse(m.Groups["n"].Value);
            var to = m.Groups["to"].Value;
            var px = n < 0;
            switch (to)
            {
                case "you": return new LifeEffect(Who.You, px ? -1 : -n) { PerX = px, Damage = true };
                case "each opponent": return new LifeEffect(Who.EachOpponent, px ? -1 : -n) { PerX = px, Damage = true };
                case "each player": return new LifeEffect(Who.EachPlayer, px ? -1 : -n) { PerX = px, Damage = true };
                case "that player" when st.LastPlayer < 0: return new LifeEffect(Who.EventPlayer, px ? -1 : -n) { PerX = px, Damage = true };
                // Burn the Impure: "that creature's controller".
                case "that creature's controller" when st.LastCard >= 0: return new LifeEffect(Who.ControllerOf, px ? -1 : -n, st.LastCard) { PerX = px, Damage = true };
                case "each creature": return new DamageEffect(n, new CardRef(Group: CardFilter.Parse("creature")));
            }
            if (Regex.IsMatch(to, @"^each ", I)) return DamageGroup(n, to, st);
            if (Target(to, st) is not { } slot) return null;
            return new DamageEffect(n, new CardRef(slot));
        }

        // ---- Destroy / exile / bounce ----
        if ((m = Regex.Match(s, @"^destroy all (?<what>.+?)(?: (?<ctl>your opponents control|you don't control|you control))?$", I)).Success)
        {
            var f = CardFilter.Parse(m.Groups["what"].Value);
            return f.Loose ? null : new DestroyAllEffect(f, m.Groups["ctl"].Value switch
            {
                "you control" => Whose.You, "" => Whose.Any, _ => Whose.Opponents,
            });
        }
        // Steel Hellkite: "destroy each nonland permanent with mana value X whose controller was dealt combat damage by
        // this creature this turn"; Pernicious Deed: "... with mana value X or less".
        if ((m = Regex.Match(s, $@"^destroy each (?<what>[\w ,]+?) with mana value X(?<less> or less)?(?<hit> whose controller was dealt combat damage by {self} this turn)?$", I)).Success
            && CardFilter.Parse(m.Groups["what"].Value) is { Loose: false } dex)
            return new DestroyAllEffect(dex, Whose.Any) { ManaValueX = m.Groups["less"].Success ? 2 : 1, HitBySelf = m.Groups["hit"].Success };
        // Stinkweed Imp: "destroy that creature": the one the trigger is about.
        if ((m = Regex.Match(s, @"^(?<verb>destroy|exile|tap|untap) that creature$", I)).Success && st.LastCard < 0 && st.EventCard)
            return m.Groups["verb"].Value.ToLowerInvariant() switch
            {
                "destroy" => new MoveEffect(new CardRef(Event: true), Zone.Graveyard, Destroy: true),
                "exile" => new MoveEffect(new CardRef(Event: true), Zone.Exile),
                "tap" => new TapEffect(new CardRef(Event: true), true),
                _ => new TapEffect(new CardRef(Event: true), false),
            };
        if ((m = Regex.Match(s, @"^(?<verb>destroy|exile|tap|untap) (?<what>.+)$", I)).Success && Target(m.Groups["what"].Value, st) is { } t1)
            return m.Groups["verb"].Value.ToLowerInvariant() switch
            {
                "destroy" => new MoveEffect(new CardRef(t1), Zone.Graveyard, Destroy: true),
                "exile" => new MoveEffect(new CardRef(t1), Zone.Exile),
                "tap" => new TapEffect(new CardRef(t1), true),
                _ => new TapEffect(new CardRef(t1), false),
            };
        // Essence Reliquary: "return another target permanent you control and all Auras you control attached to it to their
        // owner's hand"; Mark of Eviction: "return enchanted creature and all Auras attached to that creature to ...".
        if ((m = Regex.Match(s, @"^return (?<what>.+?) and (?:all|each) (?<auras>(?:\w+ )?Auras?)(?: you (?<whose>control|own))? attached to (?:it|that creature|that permanent) to their (?:owner's|owners') hands?$", I)).Success
            && CardFilter.Parse(m.Groups["auras"].Value) is { Loose: false } af)
            return CardRefOf(m.Groups["what"].Value, st) is { } enchanted
                ? new MoveEffect(enchanted, Zone.Hand)
                    { WithAuras = new(af, m.Groups["whose"].Value == "control" ? Whose.You : Whose.Any, m.Groups["whose"].Value == "own") }
                : null;
        if ((m = Regex.Match(s, @"^return (?<what>.+?) to (?:its owner's hand|their owners' hands?|your hand)$", I)).Success && !m.Groups["what"].Value.Contains("graveyard"))
            return Target(m.Groups["what"].Value, st) is { } t2 ? new MoveEffect(new CardRef(t2), Zone.Hand) : null;
        if ((m = Regex.Match(s, @"^return (?<what>.+?) from (?<gy>your|a|an opponent's) graveyard to (?<to>your hand|the battlefield)(?<tapped> tapped)?(?: under your control)?$", I)).Success)
        {
            var gy = m.Groups["gy"].Value switch { "your" => Whose.You, "a" => Whose.Any, _ => Whose.Opponents };
            if (Target(m.Groups["what"].Value, st, Zone.Graveyard, gy) is not { } t3) return null;
            return new MoveEffect(new CardRef(t3), m.Groups["to"].Value == "your hand" ? Zone.Hand : Zone.Battlefield,
                Tapped: m.Groups["tapped"].Success, ToController: true);
        }
        if (Regex.IsMatch(s, $@"^sacrifice (?:it|{self})$", I)) return new SacrificeSelfEffect();
        // Chitterspitter: "you may sacrifice a token. If you do, ...".
        if ((m = Regex.Match(s, @"^sacrifice (?<n>a|an|one|another) (?<what>[\w -]+)$", I)).Success && CardFilter.Parse(m.Groups["what"].Value) is { Loose: false } sacf)
        {
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Card, $"{m.Groups["what"].Value} to sacrifice", sacf, Zone.Battlefield, Whose.You, 1, 1,
                Other: m.Groups["n"].Value == "another"));
            return new SacrificeEffect(new CardRef(slot), StopIfNone: true);
        }

        // ---- +N/+N, counters ----
        // Craterhoof Behemoth: "creatures you control gain trample and get +X/+X until end of turn"; Berserk: "Target
        // creature gains trample and gets +X/+0 until end of turn".
        if ((m = Regex.Match(s, @"^(?<who>.+?) gains? (?<kws>[\w ,-]+?) and gets? (?<p>[+-](?:\d+|X))/(?<t>[+-](?:\d+|X)) until end of turn$", I)).Success
            && KeywordList(m.Groups["kws"].Value) is { } gagk)
        {
            if (CardRefOf(m.Groups["who"].Value, st) is not { } r1) return null;
            static (int N, int X) Part(string v) => v[1..] == "X" ? (0, v[0] == '-' ? -1 : 1) : (int.Parse(v), 0);
            var (p, xp) = Part(m.Groups["p"].Value);
            var (t, xt) = Part(m.Groups["t"].Value);
            return new PumpEffect(p, t, r1, xp, xt, gagk);
        }
        if ((m = Regex.Match(s, @"^(?<who>.+?) gets? (?<p>[+-](?:\d+|X))/(?<t>[+-](?:\d+|X))(?: and gains? (?<kws>[\w ,-]+?))? until end of turn$", I)).Success)
        {
            if (CardRefOf(m.Groups["who"].Value, st) is not { } r1) return null;
            static (int N, int X) Part(string v) => v[1..] == "X" ? (0, v[0] == '-' ? -1 : 1) : (int.Parse(v), 0);
            var (p, xp) = Part(m.Groups["p"].Value);
            var (t, xt) = Part(m.Groups["t"].Value);
            return new PumpEffect(p, t, r1, xp, xt, m.Groups["kws"].Success ? KeywordList(m.Groups["kws"].Value) : null);
        }
        if ((m = Regex.Match(s, @"^until end of turn, (?<who>.+?) gets? (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: and .*)?$", I)).Success)
            return CardRefOf(m.Groups["who"].Value, st) is { } r2 ? new PumpEffect(int.Parse(m.Groups["p"].Value), int.Parse(m.Groups["t"].Value), r2) : null;
        if ((m = Regex.Match(s, @"^put (?<n>\w+) (?<kind>\S+) counters? on (?<who>.+)$", I)).Success && Number(m.Groups["n"].Value) is { } cn)
            return CardRefOf(m.Groups["who"].Value, st) is { } r3 ? new CounterEffect(cn, m.Groups["kind"].Value, r3) : null;
        if ((m = Regex.Match(s, @"^amass (?<type>\w+) (?<n>\d+)$", I)).Success)
            return new AmassEffect(CardFilter.Singular(m.Groups["type"].Value), int.Parse(m.Groups["n"].Value)); // "Amass Zombies 2": a Zombie Army

        // ---- Tokens ----
        // Sliversmith: "Create a 1/1 colorless Sliver artifact creature token named Metallic Sliver."
        if ((m = Regex.Match(s, @"^create an? (?<pt>\d+/\d+) [\w -]+? token named (?<name>[A-Z][\w' -]+)$", I)).Success)
            return new TokenEffect(1, $"{m.Groups["pt"].Value} {m.Groups["name"].Value}", false);
        // Jiang Yanggu: "create Mowu, a legendary 3/3 green Dog creature token"; Sophia: "... token with trample". "It" after
        // this is the token. Only keywords: an ability in quotes stays by hand.
        if ((m = Regex.Match(s, @"^create (?<name>(?-i:[A-Z])[\w',& -]*?), a legendary (?<pt>\d+/\d+) (?<desc>[\w' -]+? creature) token(?: with (?<with>.+))?$", I)).Success)
        {
            var kws = m.Groups["with"].Success ? KeywordList(m.Groups["with"].Value) : null;
            if (Token(m.Groups["desc"].Value) == null || m.Groups["with"].Success && kws == null) return null;
            st.LastMade = true;
            return new TokenEffect(1, $"{m.Groups["pt"].Value} {m.Groups["name"].Value}", false) { Keywords = kws };
        }
        if ((m = Regex.Match(s, @"^create (?<n>\w+) (?<tapped>tapped )?(?<desc>.+?) tokens?(?: with (?<with>.+?))?(?<att> that are tapped and attacking)?$", I)).Success
            && Number(m.Groups["n"].Value) is { } tn && Token(m.Groups["desc"].Value) is { } label)
            return new TokenEffect(tn, label, m.Groups["tapped"].Success || m.Groups["att"].Success)
            {
                Attacking = m.Groups["att"].Success,
                // Jadar: "a 2/2 black Zombie creature token with decayed": the catalog's token may not have it.
                Keywords = m.Groups["with"].Success ? KeywordList(m.Groups["with"].Value) : null,
            };

        // ---- Search ----
        if (SearchAbility.Parse(s) is { } search)
        {
            // "up to X basic land cards": as many as X is when it resolves.
            var upToX = Regex.IsMatch(search.Text, @"^up to X\b");
            var slot = st.Add(new ChoiceSpec(ChoiceKind.Library, search.Text, CardFilter.Any, Zone.Library, Whose.You, 0, upToX ? 99 : search.Count, Search: search) { MaxIsX = upToX });
            return new SearchEffect(search, slot);
        }
        return null;
    }

    /// <summary>"black" -> "B", "white and black" -> "WB".</summary>
    private static string ColorLetters(string words) => string.Concat(Regex.Matches(words.ToLowerInvariant(), "white|blue|black|red|green")
        .Select(m => m.Value switch { "white" => 'W', "blue" => 'U', "black" => 'B', "red" => 'R', _ => 'G' }));

    /// <summary>"... They're black Zombies in addition to their other colors and types": on what the effect before brings back.</summary>
    private static Effect? WithTypes(Effect e, string type, string colors) => e switch
    {
        MassReturnEffect m => m with { AddTypes = type, AddColors = colors },
        PickDestroyedEffect p => p with { AddTypes = type, AddColors = colors },
        ReturnChosenEffect r => r with { AddTypes = type, AddColors = colors },
        GraveyardPerPlayerEffect gp => gp with { AddTypes = type, AddColors = colors },
        GraveyardPickEffect gk => gk with { AddTypes = type, AddColors = colors },
        DelayedEffect { Then: [ReturnEventEffect re] } d => d with { Then = [re with { AddTypes = type, AddColors = colors }] },
        _ => null,
    };

    /// <summary>"2/2 black Zombie creature" -> "2/2 Zombie"; "Treasure" -> "Treasure"; "1/1 white Clown Robot artifact creature" -> "1/1 Clown Robot".</summary>
    private static string? Token(string desc)
    {
        var m = Regex.Match(desc, @"^(?:(?<pt>\d+/\d+) )?(?:(?:white|blue|black|red|green|colorless|and) )*(?<name>[A-Z][\w' -]*?)(?: (?:legendary |artifact |enchantment |snow |land )*creature)?$");
        if (!m.Success) return null;
        var name = Regex.Replace(m.Groups["name"].Value, @" (artifact|enchantment|creature)$", "");
        return m.Groups["pt"].Success ? $"{m.Groups["pt"].Value} {name}" : name;
    }

    private static (Who Who, int Slot)? WhoOf(string who, State st)
    {
        switch (who.ToLowerInvariant())
        {
            case "you": return (Who.You, -1);
            case "each opponent": return (Who.EachOpponent, -1);
            case "each player": return (Who.EachPlayer, -1);
            case "each other player": return (Who.EachOpponent, -1);
            case "target player":
            case "target opponent":
                var slot = st.Add(new ChoiceSpec(ChoiceKind.Player, who.ToLowerInvariant(), CardFilter.Any, Zone.Battlefield,
                    who.EndsWith("opponent") ? Whose.Opponents : Whose.Any, 1, 1));
                st.LastPlayer = slot;
                return (Who.Target, slot);
            case "its controller" when st.LastAbility > st.LastCard: return (Who.ControllerOf, st.LastAbility);
            case "its controller": return st.LastCard >= 0 ? (Who.ControllerOf, st.LastCard) : st.EventCard ? (Who.EventController, -1) : null;
            case "that player": return st.LastPlayer >= 0 ? (Who.Target, st.LastPlayer) : (Who.EventPlayer, -1);
            case "the chosen player": return st.LastPlayer >= 0 ? (Who.Target, st.LastPlayer) : null;
        }
        return null;
    }

    /// <summary>"it", "this creature", "target creature", "creatures you control", "each creature you control".</summary>
    private static CardRef? CardRefOf(string who, State st)
    {
        // Oran-Rief: "each green creature that entered this turn".
        if (Regex.Match(who, @"^(?<g>(?:each|all) .+?) that entered (?:the battlefield )?this turn$", I) is { Success: true } ent)
            return CardRefOf(ent.Groups["g"].Value, st) is { Group: not null } eg ? eg with { EnteredThisTurn = true } : null;
        if (Regex.IsMatch(who, $@"^(?:{st.Self})$", I)) return new CardRef(Self: true);
        if (st.LastMade && Regex.IsMatch(who, MadeOnes, I)) return new CardRef { Created = true };
        if (Regex.IsMatch(who, @"^(it|that creature)$", I))
            return st.LastCard >= 0 ? new CardRef(st.LastCard) : st.LastHost ? new CardRef { Host = true } : st.EventCard ? new CardRef(Event: true) : new CardRef(Self: true);
        if (Regex.IsMatch(who, @"^(?:enchanted|equipped) creature$", I))
        {
            st.LastHost = true;
            return new CardRef { Host = true };
        }
        if (who.Contains("target", StringComparison.OrdinalIgnoreCase)) return Target(who, st) is { } ts ? new CardRef(ts) : null;
        // Gary Clone: "each creature you control named Gary Clone".
        if (Regex.Match(who, @"^each (?<what>[\w ]+?) you control named (?<name>.+)$", I) is { Success: true } named
            && CardFilter.Parse(named.Groups["what"].Value) is { Loose: false } nf)
            return new CardRef(Group: nf with { Name = named.Groups["name"].Value }, GroupWhose: Whose.You);
        if (Regex.Match(who, @"^(?:each |all )?(?<what>.+?) (?:your opponents control|you don't control|an opponent controls)$", I) is { Success: true } theirs
            && !theirs.Groups["what"].Value.Contains("target", StringComparison.OrdinalIgnoreCase))
            return CardFilter.Parse(theirs.Groups["what"].Value) is { Loose: false } tf ? new CardRef(Group: tf, GroupWhose: Whose.Opponents) : null;
        // "Attacking creatures", "attacking creatures with flying", "Black creatures": everyone's.
        if (Regex.Match(who, @"^(?<what>(?:other )?(?:attacking |blocking )?(?:(?:white|blue|black|red|green|nonwhite|nonblue|nonblack|nonred|nongreen|[A-Z]\w+) )?creatures(?: with(?:out)? \w+)?)$", I) is { Success: true } plural
            && CardFilter.Parse(plural.Groups["what"].Value) is { Loose: false } pf)
            return new CardRef(Group: pf);
        if (Regex.Match(who, @"^(?:each |all )?(?<what>.+?) you control$", I) is { Success: true } yours)
            return CardFilter.Parse(yours.Groups["what"].Value) is { Loose: false } yf ? new CardRef(Group: yf, GroupWhose: Whose.You) : null;
        if (Regex.Match(who, @"^(?:all|each) (?<what>.+)$", I) is { Success: true } all)
            return CardFilter.Parse(all.Groups["what"].Value) is { Loose: false } af ? new CardRef(Group: af) : null;
        return Target(who, st) is { } slot ? new CardRef(slot) : null;
    }

    /// <summary>A targeted (or chosen) card or player: adds the choice and returns its slot. Null if not understood.</summary>
    private static int? Target(string phrase, State st, Zone zone = Zone.Battlefield, Whose whose = Whose.Any)
    {
        phrase = Regex.Replace(phrase.Trim(), @"^each of ", "");
        // Terror: "nonartifact, nonblack creature": one choice, not a list.
        phrase = Regex.Replace(phrase, @"\b(non[\w-]+), (?=non)", "$1 ");
        if (phrase.Length > 0 && char.IsUpper(phrase[0]) && !Regex.IsMatch(phrase, $"^(?:{st.Self})$")) phrase = char.ToLowerInvariant(phrase[0]) + phrase[1..];
        // "Exile target creature, then return it ...", "... until this leaves the battlefield": more than a target.
        // "target artifact, enchantment, or creature with flying" is one choice; other commas are more than a target.
        var list = Regex.IsMatch(phrase, @"\b\w+, (?:\w+, )*(?:or|and/or) \w+");
        if (Regex.IsMatch(phrase, @"\buntil\b|\bthen\b") || !list && phrase.Contains(',')) return null;
        if (phrase == "any target")
            return st.LastCard = st.Add(new ChoiceSpec(ChoiceKind.AnyTarget, phrase, CardFilter.Parse("creature planeswalker"), Zone.Battlefield, Whose.Any, 1, 1));
        if (Regex.IsMatch(phrase, $@"^(?:it|that creature|{st.Self})$", I))
            return st.LastCard >= 0 ? st.LastCard : null;

        // "X target creatures" (Curse of the Swine), "any number of target artifacts" (Consign to Dust): up to that many.
        var m = Regex.Match(phrase, @"^(?:(?<up>up to )?(?<n>a|an|one|two|three|four|five|six|seven|eight|X|any number of) )?(?<another>another )?(?<target>target )?(?<rest>.+)$", I);
        if (!m.Success) return null;
        var rest = m.Groups["rest"].Value;
        var anyNumber = m.Groups["n"].Value.Equals("any number of", StringComparison.OrdinalIgnoreCase);
        var n = anyNumber ? 99 : m.Groups["n"].Success ? Number(m.Groups["n"].Value) ?? 1 : 1;
        var upToX = n < 0;
        if (upToX) n = 99;
        // Not targeted and not "a ... you control": "all creatures" etc. are groups, not choices.
        if (!m.Groups["target"].Success && !m.Groups["n"].Success && !m.Groups["another"].Success) return null;

        if (Regex.IsMatch(rest, @"^(player|opponent)( or planeswalker)?$", I))
            return st.LastPlayer = st.Add(new ChoiceSpec(ChoiceKind.Player, phrase, CardFilter.Any, Zone.Battlefield,
                rest.StartsWith("opponent") ? Whose.Opponents : Whose.Any, 1, 1));

        if (Regex.Match(rest, @" (?:from|in) (?<gy>your|a|an opponent's) graveyard$", I) is { Success: true } g)
        {
            zone = Zone.Graveyard;
            whose = g.Groups["gy"].Value switch { "your" => Whose.You, "a" => Whose.Any, _ => Whose.Opponents };
            rest = rest[..g.Index];
        }
        if (Regex.Match(rest, @" (?<ctl>you control|an opponent controls|you don't control|your opponents control)$", I) is { Success: true } c)
        {
            whose = c.Groups["ctl"].Value == "you control" ? Whose.You : Whose.Opponents;
            rest = rest[..c.Index];
        }
        // Questing Beast: "target planeswalker that player controls": the player who set off the trigger.
        var eventPlayer = st.LastPlayer < 0 && !st.EventCard && zone == Zone.Battlefield && Regex.IsMatch(rest, @" that player controls$", I);
        if (eventPlayer) rest = Regex.Replace(rest, @" that player controls$", "", I);
        // Cathedral Acolyte: "target creature that entered this turn".
        var entered = zone == Zone.Battlefield && Regex.IsMatch(rest, @" that entered (?:the battlefield )?this turn$", I);
        if (entered) rest = Regex.Replace(rest, @" that entered (?:the battlefield )?this turn$", "", I);
        // Hexhaven Dueling Arena: "target creature that attacked this turn".
        var attacked = zone == Zone.Battlefield && rest.EndsWith(" that attacked this turn", StringComparison.OrdinalIgnoreCase);
        if (attacked) rest = rest[..^" that attacked this turn".Length];
        // Subterranean Schooner: "target creature that crewed it this turn".
        var crewed = zone == Zone.Battlefield && rest.EndsWith(" that crewed it this turn", StringComparison.OrdinalIgnoreCase);
        if (crewed) rest = rest[..^" that crewed it this turn".Length];
        var spec = new ChoiceSpec(ChoiceKind.Card, phrase, CardFilter.Parse(rest), zone, whose,
            m.Groups["up"].Success || upToX || anyNumber ? 0 : n, n, Other: m.Groups["another"].Success) { MaxIsX = upToX, EnteredThisTurn = entered, AttackedThisTurn = attacked, CrewedSource = crewed, EventPlayer = eventPlayer };
        return st.LastCard = st.Add(spec);
    }
}
