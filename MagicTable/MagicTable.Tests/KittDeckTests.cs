namespace MagicTable.Tests;

/// <summary>The cards of Kitt's deck (Storage/Decks "Kitts Deck"): each of its abilities runs.</summary>
public class KittDeckTests
{
    [Fact]
    public void CraterhoofBehemoth_PumpsAndGivesTrample_ByCreatureCount()
    {
        var t = new TestGame(["Craterhoof Behemoth", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var hoof = t.Play(t.A, "Craterhoof Behemoth");
        Assert.True(Rules.Abilities(hoof)[0].Supported);
        t.Resolve(hoof);
        Assert.Equal(4, t.Power(bears)); // 2 + 2 creatures
        Assert.Equal(4, t.Toughness(bears));
        Assert.True(Rules.HasKeyword(t.G, bears, "trample"));
    }

    [Fact]
    public void Berserk_DoublesPower_AndDestroysItAtEndStepIfItAttacked()
    {
        var t = new TestGame(["Berserk", "Berserk", "Grizzly Bears", "Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.A, "Hill Giant");
        bears.EnteredTurn = giant.EnteredTurn = -1;
        t.Attack(bears, t.B);
        t.Resolve(t.CastSpell(t.A, "Berserk"), TestGame.Pick(bears));
        Assert.Equal(4, t.Power(bears));
        Assert.True(Rules.HasKeyword(t.G, bears, "trample"));
        Rules.ToPhase(t.G, TurnPhase.End);
        t.Resolve(t.G.Pending.Last());
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));

        // Didn't attack: it stays.
        t.TurnOf(t.A.Seat);
        t.G.Phase = TurnPhase.Main1;
        t.Resolve(t.CastSpell(t.A, "Berserk"), TestGame.Pick(giant));
        Rules.ToPhase(t.G, TurnPhase.End);
        t.Resolve(t.G.Pending.Last());
        Assert.Equal(Zone.Battlefield, t.ZoneOf(giant));
    }

    [Fact]
    public void HeroicIntervention_IndestructibleUntilEndOfTurn_SurvivesDestroy()
    {
        var t = new TestGame(["Heroic Intervention", "Grizzly Bears"], ["Wrath of God"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Heroic Intervention"));
        t.Resolve(t.CastSpell(t.B, "Wrath of God"));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
    }

    [Fact]
    public void KnockoutManeuver_CounterThenBites()
    {
        var t = new TestGame(["Knockout Maneuver", "Grizzly Bears"], ["Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Knockout Maneuver"), TestGame.Pick(bears), TestGame.Pick(giant));
        Assert.Equal(3, t.Power(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant)); // 3 damage to a 3/3
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears)); // one-sided
    }

    [Fact]
    public void ChocoboKick_Kicked_ReturnsALand_AndDealsTwice()
    {
        var t = new TestGame(["Chocobo Kick", "Grizzly Bears", "Forest", "Forest", "Forest", "Forest"], ["Serra Angel"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var angel = t.Play(t.B, "Serra Angel");
        t.Lands(t.A, "Forest", "Forest", "Forest");
        var kick = t.ToHand(t.A, "Chocobo Kick");
        t.Do(t.A.Seat, new CastAction(kick.CardId, Kicks: 1));
        var cost = t.G.Pending.Single(p => p.Of.Text.StartsWith("Kicker"));
        var forest = t.A.Battlefield.First(c => c.Id.Name == "Forest");
        t.Resolve(cost, TestGame.Pick(forest));
        Assert.Equal(Zone.Hand, t.ZoneOf(forest));
        t.Resolve(t.PendingFrom(kick), TestGame.Pick(bears), TestGame.Pick(angel));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(angel)); // 4 damage to a 4/4
    }

    [Fact]
    public void ChocoboKick_NotKicked_DealsItsPower()
    {
        var t = new TestGame(["Chocobo Kick", "Grizzly Bears"], ["Serra Angel"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var angel = t.Play(t.B, "Serra Angel");
        t.Resolve(t.CastSpell(t.A, "Chocobo Kick"), TestGame.Pick(bears), TestGame.Pick(angel));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(angel));
        Assert.Equal(2, t.Toughness(angel));
    }

    [Fact]
    public void ArchdruidsCharm_Bite_AndLandSearchGoesOntoTheBattlefieldTapped()
    {
        var t = new TestGame(["Archdruid's Charm", "Archdruid's Charm", "Grizzly Bears", "Forest"], ["Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Archdruid's Charm"), [2], [], TestGame.Pick(bears), TestGame.Pick(giant), []);
        Assert.Equal(3, t.Power(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));

        var forest = t.A.Library.First(c => c.Id.Name == "Forest");
        t.Resolve(t.CastSpell(t.A, "Archdruid's Charm"), [1], TestGame.Pick(forest), [], [], []);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(forest));
        Assert.True(forest.Tapped);
    }

    [Fact]
    public void ConclaveSledgeCaptain_ThatManyCountersFromCombatDamage()
    {
        var t = new TestGame(["Conclave Sledge-Captain"]);
        var cap = t.Play(t.A, "Conclave Sledge-Captain");
        t.G.Pending.Clear(); // backup
        t.TurnOf(1);
        t.Attack(cap, t.B);
        t.CombatDamage();
        var trigger = t.PendingFrom(cap);
        Assert.Equal(4, trigger.X);
        t.Resolve(trigger);
        Assert.Equal(4, cap.Counters["+1/+1"]);
    }

    [Fact]
    public void OldGnawbone_TreasuresForEachDamage()
    {
        var t = new TestGame(["Old Gnawbone", "Grizzly Bears"]);
        var bones = t.Play(t.A, "Old Gnawbone");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.TurnOf(1);
        t.Attack(bears, t.B);
        t.CombatDamage();
        t.Resolve(t.PendingFrom(bones));
        Assert.Equal(2, t.A.Battlefield.Count(c => c.IsToken && c.Id.Name == "Treasure"));
    }

    [Fact]
    public void QuestingBeast_HitsThatPlayersPlaneswalker_AndItsDamageCantBePrevented()
    {
        var t = new TestGame(["Questing Beast"], ["Jace Beleren", "Fog"]);
        var beast = t.Play(t.A, "Questing Beast");
        var jace = t.Play(t.B, "Jace Beleren");
        t.TurnOf(1);
        t.Resolve(t.CastSpell(t.B, "Fog"));
        t.Attack(beast, t.B);
        t.CombatDamage();
        Assert.Equal(16, t.B.Life); // Fog doesn't stop it
        var trigger = t.PendingFrom(beast);
        Assert.Equal(4, trigger.X);
        Assert.Equal([jace.CardId], Rules.Options(t.G, t.A.Seat, trigger.Of.Choices[0], beast).Select(o => o.Id));
        t.Resolve(trigger, TestGame.Pick(jace));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(jace)); // 3 loyalty
    }

    [Fact]
    public void Arachnogenesis_SpidersPerAttacker_NonSpiderCombatDamagePrevented()
    {
        var t = new TestGame(["Arachnogenesis"], ["Hill Giant", "Grizzly Bears"]);
        var giant = t.Play(t.B, "Hill Giant");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.TurnOf(2);
        t.Attack(giant, t.A);
        t.Attack(bears, t.A);
        t.Resolve(t.CastSpell(t.A, "Arachnogenesis"));
        var spiders = t.A.Battlefield.Where(c => c.IsToken).ToList();
        Assert.Equal(2, spiders.Count);
        Assert.All(spiders, s => Assert.True(Rules.HasKeyword(t.G, s, "reach")));
        t.Block(spiders[0], giant);
        t.CombatDamage();
        Assert.Equal(20, t.A.Life);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(spiders[0])); // the giant's damage is prevented
        Assert.Equal(2, t.Toughness(giant)); // the spider's isn't: 1 damage
    }

    [Fact]
    public void ObscuringHaze_FreeWithACommander_PreventsOpponentsCreaturesDamage()
    {
        var t = new TestGame(["Obscuring Haze", "Grizzly Bears", "Grizzly Bears"], ["Hill Giant", "Shock"]);
        var commander = t.Play(t.A, t.Unused(t.A, "Grizzly Bears"));
        commander.IsCommander = true;
        var bears = t.Play(t.A, t.Unused(t.A, "Grizzly Bears"));
        var giant = t.Play(t.B, "Hill Giant");
        var haze = t.ToHand(t.A, "Obscuring Haze");
        Assert.Same(commander, Rules.FreeCastBy(t.G, t.A, haze, Zone.Hand));
        t.Do(t.A.Seat, new CastAction(haze.CardId)); // no lands: free
        t.Resolve(t.PendingFrom(haze));
        t.TurnOf(2);
        t.G.Fogs[0] = t.G.Fogs[0] with { Turn = t.G.Turn };
        t.Attack(giant, t.A);
        t.Block(bears, giant);
        t.CombatDamage();
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Equal(1, t.Toughness(giant)); // our bears still hit it
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(commander)); // not from a creature: dealt
        Assert.Equal(Zone.Graveyard, t.ZoneOf(commander));
    }

    [Fact]
    public void Massacre_FreeOnlyWhileAnOpponentHasAPlainsAndYouASwamp()
    {
        var t = new TestGame(["Massacre", "Swamp", "Plains", "Grizzly Bears"], ["Plains", "Swamp", "Hill Giant", "Grizzly Bears"]);
        var massacre = t.ToHand(t.A, "Massacre");
        void NotFree()
        {
            Assert.Null(Rules.FreeCastBy(t.G, t.A, massacre, Zone.Hand));
            Assert.Throws<GameRuleException>(() => t.Do(t.A.Seat, new CastAction(massacre.CardId)));
        }
        NotFree();
        t.Play(t.A, "Plains"); // the wrong way around
        t.Play(t.B, "Swamp");
        NotFree();
        var swamp = t.Play(t.A, "Swamp"); // your own Plains doesn't count
        NotFree();
        t.Play(t.B, "Plains");
        Assert.Same(swamp, Rules.FreeCastBy(t.G, t.A, massacre, Zone.Hand));
        Assert.Throws<GameRuleException>(() => t.Do(t.A.Seat, new CastAction(massacre.CardId, PayCost: true))); // free is a choice

        var mine = t.Play(t.A, "Grizzly Bears");
        var theirs = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        t.Do(t.A.Seat, new CastAction(massacre.CardId));
        Assert.False(swamp.Tapped);
        t.Resolve(t.PendingFrom(massacre));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(mine));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(theirs));
        Assert.Equal(1, t.Toughness(giant));
    }

    [Fact]
    public void Massacre_FreeWithALandUrborgMakesASwamp()
    {
        var t = new TestGame(["Massacre", "Forest"], ["Urborg, Tomb of Yawgmoth", "Plains"]);
        var massacre = t.ToHand(t.A, "Massacre");
        var forest = t.Play(t.A, "Forest");
        t.Play(t.B, "Plains");
        Assert.Null(Rules.FreeCastBy(t.G, t.A, massacre, Zone.Hand));
        t.Play(t.B, "Urborg, Tomb of Yawgmoth");
        Assert.Same(forest, Rules.FreeCastBy(t.G, t.A, massacre, Zone.Hand));
        t.Do(t.A.Seat, new CastAction(massacre.CardId));
        Assert.NotNull(t.PendingFrom(massacre));
    }

    [Fact]
    public void Vigor_DamageToOtherCreaturesBecomesCounters_AndItShufflesBackIn()
    {
        var t = new TestGame(["Vigor", "Grizzly Bears"], ["Hill Giant", "Shock", "Shock"]);
        var vigor = t.Play(t.A, "Vigor");
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        t.TurnOf(2);
        t.Attack(giant, t.A);
        t.Block(bears, giant);
        t.CombatDamage();
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Equal(3, bears.Counters["+1/+1"]);
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(bears));
        Assert.Equal(5, bears.Counters["+1/+1"]);
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(vigor)); // Vigor itself isn't protected
        Assert.Equal(4, t.Toughness(vigor)); // 6 - 2

        t.Do(t.A.Seat, new MoveAction(vigor.CardId, Zone.Hand));
        t.Do(t.A.Seat, new MoveAction(vigor.CardId, Zone.Graveyard)); // discarded
        t.Resolve(t.PendingFrom(vigor));
        Assert.Equal(Zone.Library, t.ZoneOf(vigor));
    }

    [Fact]
    public void JumboCactuar_AbilityWordWithDigits_PumpsWhenAttacking()
    {
        var t = new TestGame(["Jumbo Cactuar"]);
        var cactuar = t.Play(t.A, "Jumbo Cactuar");
        t.TurnOf(1);
        t.Attack(cactuar, t.B);
        t.Resolve(cactuar);
        Assert.Equal(10000, t.Power(cactuar));
    }

    [Fact]
    public void StaffOfTitania_PlusOneForEachForest_DryadsCount()
    {
        var t = new TestGame(["Staff of Titania", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var staff = t.Play(t.A, "Staff of Titania");
        t.Lands(t.A, "Forest", "Forest");
        staff.AttachedTo = bears.CardId;
        Assert.Equal(4, t.Power(bears));
        t.TurnOf(1);
        t.Attack(bears, t.B);
        t.Resolve(staff);
        var dryad = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Contains("Forest", dryad.Type);
        Assert.Equal(5, t.Power(bears)); // the Forest Dryad is a Forest
    }

    [Fact]
    public void OranRief_CountersOnGreenCreaturesThatEnteredThisTurn()
    {
        var t = new TestGame(["Oran-Rief, the Vastwood", "Grizzly Bears", "Llanowar Elves", "Hill Giant"]);
        var oran = t.Play(t.A, "Oran-Rief, the Vastwood");
        var old = t.Play(t.A, "Grizzly Bears");
        t.TurnOf(1);
        var elves = t.Play(t.A, "Llanowar Elves");
        var giant = t.Play(t.A, "Hill Giant"); // red
        elves.EnteredTurn = giant.EnteredTurn = t.G.Turn;
        t.Activate(oran, "{T}: Put");
        Assert.Equal(1, elves.Counters.GetValueOrDefault("+1/+1"));
        Assert.Equal(0, old.Counters.GetValueOrDefault("+1/+1"));
        Assert.Equal(0, giant.Counters.GetValueOrDefault("+1/+1"));
    }

    [Fact]
    public void WhiptongueHydra_DestroysFliers_CounterForEach()
    {
        var t = new TestGame(["Whiptongue Hydra"], ["Serra Angel", "Serra Angel", "Grizzly Bears"]);
        t.Play(t.B, t.Unused(t.B, "Serra Angel"));
        t.Play(t.B, t.Unused(t.B, "Serra Angel"));
        var bears = t.Play(t.B, "Grizzly Bears");
        var hydra = t.Play(t.A, "Whiptongue Hydra");
        t.Resolve(hydra);
        Assert.Equal(2, hydra.Counters["+1/+1"]);
        Assert.Single(t.B.Battlefield.Where(Rules.IsCreature));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
    }

    [Fact]
    public void BowOfNylea_PutsGraveyardCardsOnTheBottom()
    {
        var t = new TestGame(["Bow of Nylea", "Grizzly Bears", "Hill Giant", "Forest", "Forest"]);
        var bow = t.Play(t.A, "Bow of Nylea");
        t.Lands(t.A, "Forest", "Forest");
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var giant = t.ToGraveyard(t.A, "Hill Giant");
        t.Activate(bow, "{1}{G}, {T}: Put up to four", TestGame.Pick(bears, giant));
        Assert.Equal(Zone.Library, t.ZoneOf(bears));
        Assert.Equal([bears.CardId, giant.CardId], t.A.Library.TakeLast(2).Select(c => c.CardId));
    }

    [Fact]
    public void ScrybRanger_ReturnsAForestToUntap_OnceEachTurn()
    {
        var t = new TestGame(["Scryb Ranger", "Grizzly Bears", "Forest", "Forest"]);
        var ranger = t.Play(t.A, "Scryb Ranger");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Lands(t.A, "Forest", "Forest");
        bears.Tapped = true;
        var forest = t.A.Battlefield.First(c => c.Id.Name == "Forest");
        t.Activate(ranger, "Return a Forest", TestGame.Pick(forest), TestGame.Pick(bears));
        Assert.False(bears.Tapped);
        Assert.Equal(Zone.Hand, t.ZoneOf(forest));
        bears.Tapped = true;
        var other = t.A.Battlefield.First(c => c.Id.Name == "Forest");
        Assert.Throws<GameRuleException>(() => t.Activate(ranger, "Return a Forest", TestGame.Pick(other), TestGame.Pick(bears)));
    }

    [Fact]
    public void KodamaOfTheWestTree_ModifiedCreaturesTrample_AndFetchALandOnHit()
    {
        var t = new TestGame(["Kodama of the West Tree", "Grizzly Bears", "Hill Giant", "Swiftfoot Boots", "Forest"]);
        t.Play(t.A, "Kodama of the West Tree");
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.A, "Hill Giant");
        var boots = t.Play(t.A, "Swiftfoot Boots");
        Assert.False(Rules.HasKeyword(t.G, bears, "trample"));
        boots.AttachedTo = bears.CardId;
        Assert.True(Rules.HasKeyword(t.G, bears, "trample"));
        giant.Counters["+1/+1"] = 1;
        Assert.True(Rules.HasKeyword(t.G, giant, "trample"));

        t.TurnOf(1);
        t.Attack(bears, t.B);
        t.CombatDamage();
        var trigger = t.G.Pending.Single();
        var forest = t.A.Library.First(c => c.Id.Name == "Forest");
        t.Resolve(trigger, TestGame.Pick(forest));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(forest));
    }

    [Fact]
    public void EzurisPredation_ATokenForEach_EachFightsADifferentOne()
    {
        var t = new TestGame(["Ezuri's Predation"], ["Grizzly Bears", "Hill Giant"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Ezuri's Predation"));
        Assert.Equal(2, t.Tokens(t.A));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
        Assert.All(t.A.Battlefield.Where(c => c.IsToken), c => Assert.Equal(Zone.Battlefield, t.ZoneOf(c)));
    }

    [Fact]
    public void FamilysFavor_ShieldCounter_ThenTradedForACardOnHit()
    {
        var t = new TestGame(["Family's Favor", "Grizzly Bears", "Forest", "Forest"]);
        var favor = t.Play(t.A, "Family's Favor");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.TurnOf(1);
        t.Attack(bears, t.B);
        t.Resolve(favor, TestGame.Pick(bears));
        Assert.Equal(1, bears.Counters["shield"]);
        var hand = t.A.Hand.Count;
        t.CombatDamage();
        t.Resolve(t.PendingFrom(bears));
        Assert.Equal(0, bears.Counters.GetValueOrDefault("shield"));
        Assert.Equal(hand + 1, t.A.Hand.Count);
    }

    [Fact]
    public void KodamaOfTheEastTree_PutsAnEqualOrLesserPermanentFromHand_NotAgainForThatOne()
    {
        var t = new TestGame(["Kodama of the East Tree", "Grizzly Bears", "Llanowar Elves", "Hill Giant"]);
        var kodama = t.Play(t.A, "Kodama of the East Tree");
        var elves = t.ToHand(t.A, "Llanowar Elves");
        var giant = t.ToHand(t.A, "Hill Giant");
        t.Play(t.A, "Grizzly Bears");
        t.Resolve(kodama);
        var pick = t.PendingFrom(kodama);
        Assert.Throws<GameRuleException>(() => t.Resolve(pick, TestGame.Pick(giant))); // mana value 4 > 2
        t.Resolve(pick, TestGame.Pick(elves));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(elves));
        Assert.Null(t.MaybePendingFrom(kodama)); // put there by it: no trigger
    }

    [Fact]
    public void RavenousSlime_ExilesOpponentsDyingCreatures_GrowsByTheirPower()
    {
        var t = new TestGame(["Ravenous Slime", "Lightning Bolt"], ["Hill Giant"]);
        var slime = t.Play(t.A, "Ravenous Slime");
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Lightning Bolt"), TestGame.Pick(giant));
        Assert.Equal(Zone.Exile, t.ZoneOf(giant));
        Assert.Equal(3, slime.Counters["+1/+1"]);
    }

    [Fact]
    public void SongOfTheDryads_EnchantedPermanentIsAColorlessForest()
    {
        var t = new TestGame(["Song of the Dryads"], ["Serra Angel"]);
        var angel = t.Play(t.B, "Serra Angel");
        var song = t.Play(t.A, "Song of the Dryads");
        t.Resolve(song, TestGame.Pick(angel));
        Rules.RefreshGrants(t.G);
        Assert.False(Rules.IsCreature(angel));
        Assert.Contains("Forest", angel.Type);
        Assert.Equal("G", angel.Info.Produces);
        Assert.False(Rules.HasKeyword(t.G, angel, "flying"));
    }

    [Fact]
    public void SongOfTheDryads_PaysForSpells_CantAttack_AndWearsOffWhenTheSongLeaves()
    {
        var t = new TestGame(["Song of the Dryads"], ["Serra Angel", "Giant Growth"]);
        var angel = t.Play(t.B, "Serra Angel");
        var song = t.Play(t.A, "Song of the Dryads");
        t.Resolve(song, TestGame.Pick(angel));

        // A Forest: its controller pays {G} with it (it's their only mana).
        Assert.True(angel.IsLand);
        var growth = t.Card(t.B, "Giant Growth");
        t.Cast(t.B, "Giant Growth");
        Assert.True(angel.Tapped);
        Assert.NotEqual(Zone.Hand, t.ZoneOf(growth));

        // Not a creature: it can't attack.
        t.TurnOf(2);
        t.Attack(angel, t.A);
        Assert.Throws<GameRuleException>(() => t.CombatDamage()); // "Nobody is attacking"
        Assert.Equal(20, t.A.Life);

        // The Song gone: a flying 4/4 Angel again.
        t.MoveTo(t.A, song, Zone.Graveyard);
        Assert.True(Rules.IsCreature(angel));
        Assert.False(angel.IsLand);
        Assert.True(Rules.HasKeyword(t.G, angel, "flying"));
        Assert.Equal(4, t.Power(angel));
    }

    [Fact]
    public void Terrasymbiosis_DrawsThatMany_OnlyOnceEachTurnOnceDone()
    {
        var t = new TestGame(["Terrasymbiosis", "Grizzly Bears", "Germination Practicum", "Germination Practicum", "Germination Practicum"]);
        var terra = t.Play(t.A, "Terrasymbiosis");
        t.Play(t.A, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Germination Practicum"));
        t.Skip(t.PendingFrom(terra)); // declined: not done yet
        t.Resolve(t.CastSpell(t.A, "Germination Practicum"));
        var hand = t.A.Hand.Count;
        t.Resolve(t.PendingFrom(terra));
        Assert.Equal(hand + 2, t.A.Hand.Count);
        t.Resolve(t.CastSpell(t.A, "Germination Practicum"));
        Assert.Null(t.MaybePendingFrom(terra));
    }

    [Fact]
    public void UnnaturalGrowth_DoublesPowerAndToughnessEachCombat()
    {
        var t = new TestGame(["Unnatural Growth", "Grizzly Bears"]);
        var growth = t.Play(t.A, "Unnatural Growth");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        Rules.ToPhase(t.G, TurnPhase.Combat);
        t.Resolve(growth);
        Assert.Equal(4, t.Power(bears));
        Assert.Equal(4, t.Toughness(bears));
    }

    [Fact]
    public void WardenOfTheGrove_Endure_CountersOrASpirit()
    {
        var t = new TestGame(["Warden of the Grove", "Grizzly Bears", "Llanowar Elves"]);
        var warden = t.Play(t.A, "Warden of the Grove");
        warden.Counters["+1/+1"] = 2;
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Resolve(warden, [1]);
        Assert.Equal(2, bears.Counters["+1/+1"]);
        t.Play(t.A, "Llanowar Elves");
        t.Resolve(warden, [2]);
        var spirit = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal(2, t.Power(spirit));
        Assert.Equal(2, t.Toughness(spirit));
    }

    [Fact]
    public void WearDown_Gift_OpponentDraws_TwoTargets()
    {
        var t = new TestGame(["Wear Down", "Forest", "Forest"], ["Swiftfoot Boots", "Sol Ring"]);
        var boots = t.Play(t.B, "Swiftfoot Boots");
        var ring = t.Play(t.B, "Sol Ring");
        t.Lands(t.A, "Forest", "Forest");
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        var wear = t.ToHand(t.A, "Wear Down");
        var bHand = t.B.Hand.Count;
        t.Do(t.A.Seat, new CastAction(wear.CardId, Kicks: 1));
        t.Resolve(t.PendingFrom(wear), TestGame.Pick(boots, ring));
        Assert.Equal(bHand + 1, t.B.Hand.Count);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(boots));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(ring));
    }

    [Fact]
    public void WearDown_NoGift_OneTarget()
    {
        var t = new TestGame(["Wear Down"], ["Swiftfoot Boots", "Sol Ring"]);
        var boots = t.Play(t.B, "Swiftfoot Boots");
        var ring = t.Play(t.B, "Sol Ring");
        var pending = t.CastSpell(t.A, "Wear Down");
        Assert.Throws<GameRuleException>(() => t.Resolve(pending, TestGame.Pick(boots, ring)));
        t.Resolve(pending, TestGame.Pick(boots));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(ring));
    }

    [Fact]
    public void InnkeepersTalent_WardOnCountered_AndDoublesEveryKind()
    {
        var t = new TestGame(["Innkeeper's Talent", "Grizzly Bears"], ["Shock"]);
        var talent = t.Play(t.A, "Innkeeper's Talent");
        talent.Level = 3;
        var bears = t.Play(t.A, "Grizzly Bears");
        bears.Counters["shield"] = 1;
        Rules.RefreshGrants(t.G);
        Assert.Equal(1, Rules.KeywordAmount(t.G, bears, "ward"));
        // B has no mana for ward {1}: Shock is countered.
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(bears));
        Assert.Equal(1, bears.Counters["shield"]);
        Assert.True(t.Toughness(bears) == 2);
        // Level 3: twice as many of any kind A puts.
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        Rules.ToPhase(t.G, TurnPhase.Combat);
        t.Resolve(talent, TestGame.Pick(bears));
        Assert.Equal(2, bears.Counters["+1/+1"]);
    }

    [Fact]
    public void Saryth_TappedHaveDeathtouch_UntappedHaveHexproof()
    {
        var t = new TestGame(["Saryth, the Viper's Fang", "Grizzly Bears"]);
        t.Play(t.A, "Saryth, the Viper's Fang");
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.True(Rules.HasKeyword(t.G, bears, "hexproof"));
        Assert.False(Rules.HasKeyword(t.G, bears, "deathtouch"));
        bears.Tapped = true;
        Assert.True(Rules.HasKeyword(t.G, bears, "deathtouch"));
        Assert.False(Rules.HasKeyword(t.G, bears, "hexproof"));
    }

    [Fact]
    public void TheOzolith_KeepsTheCounters_ThenMovesThemOn()
    {
        var t = new TestGame(["The Ozolith", "Grizzly Bears", "Llanowar Elves", "Lightning Bolt"]);
        var ozolith = t.Play(t.A, "The Ozolith");
        var bears = t.Play(t.A, "Grizzly Bears");
        var elves = t.Play(t.A, "Llanowar Elves");
        bears.Counters["+1/+1"] = 1;
        t.Resolve(t.CastSpell(t.A, "Lightning Bolt"), TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        t.Resolve(ozolith);
        Assert.Equal(1, ozolith.Counters["+1/+1"]);
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        Rules.ToPhase(t.G, TurnPhase.Combat);
        t.Resolve(ozolith, TestGame.Pick(elves));
        Assert.Equal(1, elves.Counters["+1/+1"]);
        Assert.Equal(0, ozolith.Counters.GetValueOrDefault("+1/+1"));
    }

    [Fact]
    public void Nissa_ForestsMakeMore_PlusOneAnimates_EmblemAndForests()
    {
        var t = new TestGame(["Nissa, Who Shakes the World", "Forest", "Forest", "Forest"]);
        var nissa = t.Play(t.A, "Nissa, Who Shakes the World");
        t.Lands(t.A, "Forest");
        var forest = t.A.Battlefield.Single(c => c.Id.Name == "Forest");
        Assert.Equal("G", ManaPayment.Extras(t.G)[forest.CardId]);
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        t.Activate(nissa, "[+1]", TestGame.Pick(forest));
        Assert.True(Rules.IsCreature(forest));
        Assert.Equal(3, t.Power(forest));
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        Assert.True(Rules.IsCreature(forest)); // for good
        nissa.Counters["loyalty"] = 8;
        var inLibrary = t.A.Library.Where(c => c.Id.Name == "Forest").ToArray();
        Assert.True(inLibrary.Length >= 2);
        t.Activate(nissa, "[−8]", TestGame.Pick(inLibrary));
        Assert.Equal(1 + inLibrary.Length, t.A.Battlefield.Count(c => c.Id.Name == "Forest"));
        Assert.All(inLibrary, c => Assert.True(c.Tapped));
        Assert.True(Rules.HasKeyword(t.G, forest, "indestructible"));
    }

    [Fact]
    public void Vivien_PlusOneBeastWithChosenCounter_MinusTwoFindsALesserCreature()
    {
        var t = new TestGame(["Vivien, Monsters' Advocate", "Hill Giant", "Grizzly Bears", "Craterhoof Behemoth"]);
        var vivien = t.Play(t.A, "Vivien, Monsters' Advocate");
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        t.Activate(vivien, "[+1]", [2]);
        var beast = t.A.Battlefield.Single(c => c.IsToken);
        Assert.True(Rules.HasKeyword(t.G, beast, "vigilance"));
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        t.Activate(vivien, "[−2]");
        var giant = t.Unused(t.A, "Hill Giant");
        Rules.Cast(t.G, giant, t.A);
        var search = t.PendingFrom(vivien);
        var hoof = t.Unused(t.A, "Craterhoof Behemoth");
        Assert.Throws<GameRuleException>(() => t.Resolve(search, TestGame.Pick(hoof)));
        var bears = t.Unused(t.A, "Grizzly Bears");
        t.Resolve(search, TestGame.Pick(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
    }

    [Fact]
    public void EmergentWoodwurm_BackupGivesTheAttackTrigger_WhichDigsByPower()
    {
        var t = new TestGame(["Emergent Woodwurm", "Grizzly Bears", "Llanowar Elves"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var wurm = t.Play(t.A, "Emergent Woodwurm");
        t.Resolve(wurm, TestGame.Pick(bears)); // backup 3
        Assert.Equal(3, bears.Counters["+1/+1"]);
        Assert.Contains(Rules.Abilities(bears), a => a.Text.StartsWith("Whenever this creature attacks"));
        var elves = t.Unused(t.A, "Llanowar Elves");
        t.A.Library.Remove(elves);
        t.A.Library.Insert(0, elves);
        t.TurnOf(1);
        t.Attack(bears, t.B);
        t.Resolve(t.PendingFrom(bears)); // looks at the top 5 (its power)
        t.Resolve(t.PendingFrom(bears), TestGame.Pick(elves));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(elves));
    }

    [Fact]
    public void ConclaveSledgeCaptain_ThreeBackups()
    {
        var t = new TestGame(["Conclave Sledge-Captain", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var cap = t.Play(t.A, "Conclave Sledge-Captain");
        var backups = t.G.Pending.Where(p => p.SourceCardId == cap.CardId).ToList();
        Assert.Equal(3, backups.Count);
        foreach (var b in backups) t.Resolve(b, TestGame.Pick(bears));
        Assert.Equal(3, bears.Counters["+1/+1"]);
        Assert.True(Rules.HasKeyword(t.G, bears, "trample"));
    }

    [Fact]
    public void BearUmbra_UmbraArmorSavesTheCreature()
    {
        var t = new TestGame(["Bear Umbra", "Grizzly Bears"], ["Wrath of God"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var umbra = t.Play(t.A, "Bear Umbra");
        t.Resolve(umbra, TestGame.Pick(bears));
        Assert.Equal(4, t.Power(bears));
        t.Resolve(t.CastSpell(t.B, "Wrath of God"));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(umbra));
    }

    [Fact]
    public void LlanowarReborn_GraftMovesItsCounter()
    {
        var t = new TestGame(["Llanowar Reborn", "Grizzly Bears", "Llanowar Elves"]);
        var reborn = t.Play(t.A, "Llanowar Reborn");
        Assert.Equal(1, reborn.Counters["+1/+1"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Resolve(reborn);
        Assert.Equal(1, bears.Counters["+1/+1"]);
        Assert.Equal(0, reborn.Counters.GetValueOrDefault("+1/+1"));
        t.Play(t.A, "Llanowar Elves");
        Assert.Null(t.MaybePendingFrom(reborn)); // no counter left: no trigger
    }

    [Fact]
    public void TimelessWitness_Eternalize_A44BlackZombieCopy()
    {
        var t = new TestGame(["Timeless Witness", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        t.AllLands(t.A);
        var witness = t.ToGraveyard(t.A, "Timeless Witness");
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        t.Activate(witness, "Eternalize");
        Assert.Equal(Zone.Exile, t.ZoneOf(witness));
        var token = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal(4, t.Power(token));
        Assert.Contains("Zombie", token.Type);
        Assert.Equal("B", token.Info.Colors);
        Assert.NotNull(t.MaybePendingFrom(token)); // its enters trigger
    }

    [Fact]
    public void GerminationPracticum_Paradigm_ACopyEachFirstMainPhase()
    {
        var t = new TestGame(["Germination Practicum", "Grizzly Bears", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        t.AllLands(t.A);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        t.Cast(t.A, "Germination Practicum");
        var practicum = t.Card(t.A, "Germination Practicum");
        Assert.Equal(Zone.Exile, t.ZoneOf(practicum));
        t.Resolve(practicum);
        Assert.Equal(2, bears.Counters["+1/+1"]);
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Upkeep;
        Rules.ToPhase(t.G, TurnPhase.Main1);
        t.Resolve(t.PendingFrom(practicum));
        Assert.Equal(4, bears.Counters["+1/+1"]);
    }

    [Fact]
    public void RideTheShoopuf_BecomesA77ForGood()
    {
        var t = new TestGame(["Ride the Shoopuf", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        var ride = t.Play(t.A, "Ride the Shoopuf");
        t.AllLands(t.A);
        t.Activate(ride, "{5}{G}{G}");
        Assert.True(Rules.IsCreature(ride));
        Assert.Equal(7, t.Power(ride));
        Assert.True(ride.AnimatedForever);
    }

    [Fact]
    public void Berserk_OnlyBeforeCombatDamage()
    {
        var t = new TestGame(["Berserk", "Forest"]);
        t.Lands(t.A, "Forest");
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Combat;
        t.G.CombatDoneTurn = t.G.Turn;
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Berserk"));
    }
}
