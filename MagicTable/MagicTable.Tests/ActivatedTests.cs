namespace MagicTable.Tests;

/// <summary>Activated abilities: their costs (sacrifice, discard your hand, exile this) and what they do.</summary>
public class ActivatedTests
{
    [Fact]
    public void PhyrexianProcessor_PaysLifeAsItEntersAndMakesThatBigAMinion()
    {
        var t = new TestGame(["Phyrexian Processor"]);
        var life = t.A.Life;
        var processor = t.Play(t.A, "Phyrexian Processor");
        t.Resolve(processor, [6]); // option id = amount + 1: pay 5
        Assert.Equal(life - 5, t.A.Life);
        Assert.Equal(5, processor.PaidLife);
        t.AllLands(t.A);
        t.Activate(processor, "{4}");
        var minion = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal(5, t.Power(minion));
        Assert.Equal(5, t.Toughness(minion));
    }

    [Fact]
    public void Miren_GainsTheSacrificedCreaturesToughness()
    {
        var t = new TestGame(["Miren, the Moaning Well", "Hill Giant"]);
        t.Lands(t.A, "Swamp", "Swamp", "Swamp");
        var miren = t.Play(t.A, "Miren, the Moaning Well");
        var giant = t.Play(t.A, "Hill Giant");
        t.Activate(miren, "{3}", TestGame.Pick(giant));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
        Assert.Equal(23, t.A.Life);
    }

    [Fact]
    public void Relic_TapMakesTheTargetPlayerExileACard()
    {
        var t = new TestGame(["Relic of Progenitus"], ["Grizzly Bears"]);
        var relic = t.Play(t.A, "Relic of Progenitus");
        var bears = t.ToGraveyard(t.B, "Grizzly Bears");
        t.Activate(relic, "{T}", TestGame.PlayerChoice(t.B));

        var pick = t.PendingFor(t.B);
        Assert.False(pick.Of.Optional);
        t.Resolve(pick, TestGame.Pick(bears));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
    }

    [Fact]
    public void Relic_ExileItselfToExileAllGraveyards()
    {
        var t = new TestGame(["Relic of Progenitus", "Hill Giant"], ["Grizzly Bears"]);
        t.Lands(t.A, "Plains");
        var relic = t.Play(t.A, "Relic of Progenitus");
        t.ToGraveyard(t.A, "Hill Giant");
        t.ToGraveyard(t.B, "Grizzly Bears");
        t.Activate(relic, "{1}");

        Assert.Empty(t.A.Graveyard);
        Assert.Empty(t.B.Graveyard);
        Assert.Equal(Zone.Exile, t.ZoneOf(relic));
        Assert.Single(t.A.Hand);
    }

    [Fact]
    public void SlateOfAncestry_DiscardsTheHand_DrawsPerCreature()
    {
        var t = new TestGame(["Slate of Ancestry", "Grizzly Bears", "Hill Giant", "Terror", "Shock"]);
        t.Lands(t.A, "Plains", "Plains", "Island", "Island");
        var slate = t.Play(t.A, "Slate of Ancestry");
        t.Play(t.A, "Grizzly Bears");
        t.Play(t.A, "Hill Giant");
        var terror = t.ToHand(t.A, "Terror");
        var shock = t.ToHand(t.A, "Shock");

        t.Activate(slate, "{4}");
        Assert.Equal(Zone.Graveyard, t.ZoneOf(terror));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(shock));
        Assert.Equal(2, t.A.Hand.Count);
    }

    [Fact]
    public void WildMongrel_DiscardForPlusOne()
    {
        var t = new TestGame(["Wild Mongrel", "Terror"]);
        var mongrel = t.Play(t.A, "Wild Mongrel");
        var terror = t.ToHand(t.A, "Terror");
        t.Activate(mongrel, "Discard", TestGame.Pick(terror));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(terror));
        Assert.Equal(3, t.Power(mongrel));
        Assert.Contains(t.G.Notes, n => n.Contains("color of your choice"));
    }

    [Fact]
    public void Hints_OfferTapAbilitiesButNotManaAbilities()
    {
        var t = new TestGame(["Merfolk Looter", "Llanowar Elves"]);
        t.TurnOf(1);
        var looter = t.Play(t.A, "Merfolk Looter");
        t.Play(t.A, "Llanowar Elves");
        var hint = Assert.Single(Advisor.For(t.G, 1), h => h.Kind == "ability");
        Assert.Equal("Merfolk Looter", hint.Card);
        Assert.Equal([looter.CardId], hint.CardIds);

        looter.Tapped = true;
        Assert.DoesNotContain(Advisor.For(t.G, 1), h => h.Kind == "ability");
    }

    [Fact]
    public void WizardClass_LevelsUpInOrderAsASorceryAndGainsEachLevelsAbilities()
    {
        var t = new TestGame(["Wizard Class", "Hill Giant", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears"]);
        t.TurnOf(1);
        t.AllLands(t.A);
        var wizard = t.Play(t.A, "Wizard Class");
        var giant = t.Play(t.A, "Hill Giant");
        Assert.All(Rules.Abilities(wizard), a => Assert.True(a.Supported));
        Assert.Throws<GameRuleException>(() => t.Activate(wizard, "{4}{U}: Level 3")); // not before level 2

        var hand = t.A.Hand.Count;
        t.Activate(wizard, "{2}{U}: Level 2");
        Assert.Equal(2, wizard.Level);
        t.Resolve(wizard); // "When this Class becomes level 2, draw two cards."
        Assert.Equal(hand + 2, t.A.Hand.Count);
        Assert.Throws<GameRuleException>(() => t.Activate(wizard, "{2}{U}: Level 2"));

        // Level 3 isn't there yet: drawing puts no counter on anything.
        t.Do(1, new DrawAction());
        Assert.Null(t.MaybePendingFrom(wizard));

        t.TurnOf(2);
        Assert.Throws<GameRuleException>(() => t.Activate(wizard, "{4}{U}: Level 3")); // only as a sorcery
        t.TurnOf(1);
        t.Activate(wizard, "{4}{U}: Level 3");
        Assert.Equal(3, wizard.Level);
        Assert.Null(t.MaybePendingFrom(wizard));
        t.Do(1, new DrawAction());
        t.Resolve(wizard, TestGame.Pick(giant));
        Assert.Equal(1, giant.Counters.GetValueOrDefault("+1/+1"));
    }

    [Fact]
    public void PaladinClass_LevelTwoStaticWorksOnlyFromLevelTwo()
    {
        var t = new TestGame(["Paladin Class", "Grizzly Bears"]);
        t.TurnOf(1);
        t.AllLands(t.A);
        var paladin = t.Play(t.A, "Paladin Class");
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.Equal(2, t.Power(bears));
        t.Activate(paladin, "{2}{W}: Level 2");
        Assert.Equal(3, t.Power(bears));
        Assert.Equal(3, t.Toughness(bears));
    }

    [Fact]
    public void SteelHellkite_DestroysPermanentsWithManaValueX_OfPlayersItHit_OnceEachTurn()
    {
        var t = new TestGame(["Steel Hellkite", "Grizzly Bears"], ["Grizzly Bears", "Hill Giant", "Sol Ring"]);
        t.TurnOf(t.A.Seat);
        t.AllLands(t.A);
        var kite = t.Play(t.A, "Steel Hellkite");
        var mine = t.Play(t.A, "Grizzly Bears");
        var bears = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        var ring = t.Play(t.B, "Sol Ring");
        var ab = Array.FindIndex(Rules.Abilities(kite), a => a.Text.StartsWith("{X}"));
        Assert.True(Rules.Abilities(kite)[ab].Supported);

        // Not dealt combat damage yet: nothing happens.
        t.Do(t.A.Seat, new ActivateAction(kite.CardId, ab, [], X: 2));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));

        t.TurnOf(t.A.Seat);
        t.Attack(kite, t.B);
        t.CombatDamage();
        var tapped = t.A.Battlefield.Count(c => c.Tapped);
        t.Do(t.A.Seat, new ActivateAction(kite.CardId, ab, [], X: 2));
        Assert.Equal(tapped + 2, t.A.Battlefield.Count(c => c.Tapped)); // paid {2}
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(giant));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(ring));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(mine)); // its controller wasn't hit
        Assert.Throws<GameRuleException>(() => t.Do(t.A.Seat, new ActivateAction(kite.CardId, ab, [], X: 1)));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(ring));
    }

    [Fact]
    public void ForgeOfHeroes_CountersOnACommanderThatEnteredThisTurn()
    {
        var t = new TestGame(["Forge of Heroes", "Grizzly Bears", "Hill Giant", "Jace Beleren"]);
        var forge = t.Play(t.A, "Forge of Heroes");
        var ab = Rules.Abilities(forge).Single(a => a.Text.Contains("commander"));
        Assert.True(ab.Supported);
        var bears = t.Play(t.A, "Grizzly Bears");
        bears.IsCommander = true;
        var giant = t.Play(t.A, "Hill Giant"); // not a commander
        giant.EnteredTurn = t.G.Turn;
        var jace = t.Play(t.A, "Jace Beleren");
        jace.IsCommander = true;
        jace.EnteredTurn = t.G.Turn;
        // The bears entered an earlier turn; the giant isn't a commander.
        var options = Rules.Options(t.G, t.A.Seat, ab.Choices[0], forge).Select(o => o.Id).ToList();
        Assert.Equal([jace.CardId], options);

        var loyalty = jace.Counters.GetValueOrDefault("loyalty");
        t.Activate(forge, "{T}: Choose", TestGame.Pick(jace));
        Assert.Equal(loyalty + 1, jace.Counters.GetValueOrDefault("loyalty"));
        Assert.Equal(0, jace.Counters.GetValueOrDefault("+1/+1"));

        bears.EnteredTurn = t.G.Turn;
        forge.Tapped = false;
        t.Activate(forge, "{T}: Choose", TestGame.Pick(bears));
        Assert.Equal(1, bears.Counters.GetValueOrDefault("+1/+1"));
        Assert.Equal(0, bears.Counters.GetValueOrDefault("loyalty"));
    }

    [Fact]
    public void ChameleonColossus_DoublesItsPower_EachTime()
    {
        var t = new TestGame(["Chameleon Colossus", "Grizzly Bears"]);
        t.AllLands(t.A);
        var colossus = t.Play(t.A, "Chameleon Colossus");
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.True(Rules.Abilities(colossus).Single(a => a.Text.Contains("+X/+X")).Supported);
        t.Activate(colossus, "{2}{G}{G}");
        Assert.Equal((8, 8), (t.Power(colossus), t.Toughness(colossus)));
        t.UntapAll();
        // X is its power as the ability resolves: the first boost counts.
        t.Activate(colossus, "{2}{G}{G}");
        Assert.Equal((16, 16), (t.Power(colossus), t.Toughness(colossus)));
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Equal((4, 4), (t.Power(colossus), t.Toughness(colossus)));
        Assert.Equal(2, t.Power(bears));
    }

    [Fact]
    public void FeralAnimist_DoublesPowerOnly_CountingCounters()
    {
        var t = new TestGame(["Feral Animist"]);
        t.AllLands(t.A);
        var animist = t.Play(t.A, "Feral Animist");
        animist.Counters["+1/+1"] = 1;
        var (p, tough) = (t.Power(animist), t.Toughness(animist));
        t.Activate(animist, "{3}");
        Assert.Equal((2 * p, tough), (t.Power(animist), t.Toughness(animist)));
    }

    [Fact]
    public void NantukoMentor_UsesTheTargetsPower()
    {
        var t = new TestGame(["Nantuko Mentor", "Hill Giant"]);
        t.AllLands(t.A);
        var mentor = t.Play(t.A, "Nantuko Mentor");
        var giant = t.Play(t.A, "Hill Giant");
        t.Activate(mentor, "{2}{G}", TestGame.Pick(giant));
        Assert.Equal((6, 6), (t.Power(giant), t.Toughness(giant)));
        Assert.Equal(1, t.Power(mentor));
    }

    [Fact]
    public void Arahbo_AttackingCatGetsItsOwnPower_NotArahbos()
    {
        // The Colossus is every creature type, so it is a Cat.
        var t = new TestGame(["Arahbo, Roar of the World", "Chameleon Colossus"]);
        t.AllLands(t.A);
        var arahbo = t.Play(t.A, "Arahbo, Roar of the World");
        var colossus = t.Play(t.A, "Chameleon Colossus");
        t.Attack(colossus, t.B);
        t.Resolve(t.G.Pending.Single(p => p.Of.Text.Contains("you may pay {1}{G}{W}")));
        Assert.Equal((8, 8), (t.Power(colossus), t.Toughness(colossus)));
        Assert.True(Rules.HasKeyword(t.G, colossus, "trample"));
        Assert.Equal(5, t.Power(arahbo));
    }

    private static GameCard Enchant(TestGame t, GamePlayer p, string aura, GameCard host)
    {
        var a = t.Play(p, aura);
        t.G.Pending.Clear();
        t.Do(p.Seat, new AttachAction(a.CardId, host.CardId));
        return a;
    }

    [Fact]
    public void EssenceReliquary_ReturnsAPermanentAndYourAurasOnIt()
    {
        var t = new TestGame(["Essence Reliquary", "Hill Giant", "Rancor"], ["Pacifism"]);
        var reliquary = t.Play(t.A, "Essence Reliquary");
        var giant = t.Play(t.A, "Hill Giant");
        var rancor = Enchant(t, t.A, "Rancor", giant);
        var pacifism = Enchant(t, t.B, "Pacifism", giant);

        Assert.True(Rules.Abilities(reliquary).Single().Supported);
        t.Activate(reliquary, "{T}", TestGame.Pick(giant));

        Assert.Equal(Zone.Hand, t.ZoneOf(giant));
        Assert.Equal(Zone.Hand, t.ZoneOf(rancor));
        Assert.Contains(rancor, t.A.Hand);
        Assert.Empty(t.G.Pending); // Rancor never was in the graveyard
        Assert.Equal(Zone.Graveyard, t.ZoneOf(pacifism)); // the opponent's falls off
        Assert.True(reliquary.Tapped);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(reliquary));
    }

    [Fact]
    public void EssenceReliquary_OnlyAnotherPermanentOfYours_OnYourTurn()
    {
        var t = new TestGame(["Essence Reliquary", "Hill Giant"], ["Grizzly Bears"]);
        var reliquary = t.Play(t.A, "Essence Reliquary");
        var giant = t.Play(t.A, "Hill Giant");
        var bears = t.Play(t.B, "Grizzly Bears");
        var options = Rules.Options(t.G, 1, Rules.Abilities(reliquary).Single().Choices[0], reliquary).Select(o => o.Id).ToList();
        Assert.Contains(giant.CardId, options);
        Assert.DoesNotContain(reliquary.CardId, options);
        Assert.DoesNotContain(bears.CardId, options);

        t.TurnOf(2);
        Assert.Throws<GameRuleException>(() => t.Activate(reliquary, "{T}", TestGame.Pick(giant)));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(giant));
    }

    [Fact]
    public void Hubris_ReturnsEveryonesAuras_WordOfUndoingOnlyYourWhiteOnes()
    {
        var t = new TestGame(["Hubris", "Word of Undoing", "Pacifism", "Rancor"], ["Hill Giant", "Rancor"]);
        var giant = t.Play(t.B, "Hill Giant");
        var pacifism = Enchant(t, t.A, "Pacifism", giant);
        var mine = Enchant(t, t.A, "Rancor", giant);
        var theirs = Enchant(t, t.B, "Rancor", giant);
        t.Resolve(t.CastSpell(t.A, "Hubris"), TestGame.Pick(giant));
        Assert.Contains(giant, t.B.Hand);
        Assert.Contains(theirs, t.B.Hand);
        Assert.Contains(mine, t.A.Hand);
        Assert.Contains(pacifism, t.A.Hand);

        t.MoveTo(t.B, giant, Zone.Battlefield);
        foreach (var a in new[] { pacifism, mine })
        {
            t.MoveTo(t.A, a, Zone.Battlefield);
            t.Do(1, new AttachAction(a.CardId, giant.CardId));
        }
        t.G.Pending.Clear();
        t.Resolve(t.CastSpell(t.A, "Word of Undoing"), TestGame.Pick(giant));
        Assert.Contains(giant, t.B.Hand);
        Assert.Contains(pacifism, t.A.Hand);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(mine));
    }

    [Fact]
    public void MarkOfEviction_ReturnsTheEnchantedCreatureAndItself()
    {
        var t = new TestGame(["Mark of Eviction"], ["Hill Giant"]);
        var giant = t.Play(t.B, "Hill Giant");
        var mark = Enchant(t, t.A, "Mark of Eviction", giant);
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, t.A.Seat);
        t.Resolve(mark);
        Assert.Contains(giant, t.B.Hand);
        Assert.Contains(mark, t.A.Hand);
    }

    [Fact]
    public void FireBellyChangeling_PumpsNoMoreThanTwiceEachTurn()
    {
        var t = new TestGame(["Fire-Belly Changeling", "Fire-Belly Changeling"], []);
        t.TurnOf(t.A.Seat);
        t.AllLands(t.A);
        var one = t.Play(t.A, "Fire-Belly Changeling");
        var two = t.Play(t.A, "Fire-Belly Changeling");
        Assert.All(Rules.Abilities(one), a => Assert.True(a.Supported && a.ByHand == null));
        t.Activate(one, "{R}");
        t.Activate(one, "{R}");
        Assert.Equal(3, t.Power(one));
        var tapped = t.A.Battlefield.Count(c => c.Tapped);
        Assert.Throws<GameRuleException>(() => t.Activate(one, "{R}"));
        Assert.Equal(3, t.Power(one));
        Assert.Equal(tapped, t.A.Battlefield.Count(c => c.Tapped)); // nothing paid

        // Each has its own count.
        t.Activate(two, "{R}");
        Assert.Equal(2, t.Power(two));

        // Again on the next turn, the opponent's too.
        t.TurnOf(t.B.Seat);
        t.UntapAll();
        t.Activate(one, "{R}");
        t.Activate(one, "{R}");
        Assert.Throws<GameRuleException>(() => t.Activate(one, "{R}"));

        // Back on the battlefield it is a new creature.
        t.UntapAll();
        t.MoveTo(t.A, one, Zone.Hand);
        t.Play(t.A, one);
        t.Activate(one, "{R}");
        Assert.Equal(2, t.Power(one));
    }

    [Fact]
    public void SewerRats_PumpsNoMoreThanThreeTimesEachTurn()
    {
        var t = new TestGame(["Sewer Rats"], []);
        t.TurnOf(t.A.Seat);
        t.AllLands(t.A);
        var rats = t.Play(t.A, "Sewer Rats");
        var life = t.A.Life;
        for (var i = 0; i < 3; i++) t.Activate(rats, "{B}");
        t.UntapAll();
        Assert.Throws<GameRuleException>(() => t.Activate(rats, "{B}"));
        Assert.Equal(4, t.Power(rats));
        Assert.Equal(life - 3, t.A.Life);
    }

    [Fact]
    public void RinAndSeri_DamageForTheDogsAndLifeForTheCats()
    {
        var t = new TestGame(["Rin and Seri, Inseparable", "Isamaru, Hound of Konda"], ["Hill Giant"]);
        t.AllLands(t.A);
        var rin = t.Play(t.A, "Rin and Seri, Inseparable");
        t.Play(t.A, "Isamaru, Hound of Konda");
        var ability = Rules.Abilities(rin).Single(a => a.Text.StartsWith("{R}{G}{W}"));
        Assert.True(ability.Supported);
        Assert.DoesNotContain(ability.Effects, e => e is ByHandEffect);

        // Rin and Seri is a Dog and a Cat itself: two Dogs, one Cat.
        int mine = t.A.Life, theirs = t.B.Life;
        t.Activate(rin, "{R}{G}{W}", TestGame.PlayerChoice(t.B));
        Assert.Equal(theirs - 2, t.B.Life);
        Assert.Equal(mine + 1, t.A.Life);

        // Without the other Dog, a creature takes one damage.
        t.MoveTo(t.A, t.Card(t.A, "Isamaru, Hound of Konda"), Zone.Hand);
        t.UntapAll();
        var giant = t.Play(t.B, "Hill Giant");
        t.Activate(rin, "{R}{G}{W}", TestGame.Pick(giant));
        Assert.Equal(2, t.Toughness(giant));
        Assert.Equal(mine + 2, t.A.Life);
    }

    [Fact]
    public void DamageToATargetEqualToANumber_OfASpellAndATrigger()
    {
        var t = new TestGame(["Spitting Earth", "Foundry Champion", "Grizzly Bears"], ["Hill Giant"]);
        t.Lands(t.A, "Mountain", "Mountain", "Forest");
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Spitting Earth"), TestGame.Pick(giant));
        Assert.Equal(1, t.Toughness(giant));

        t.Play(t.A, "Grizzly Bears");
        var life = t.B.Life;
        t.Resolve(t.Play(t.A, "Foundry Champion"), TestGame.PlayerChoice(t.B));
        Assert.Equal(life - 2, t.B.Life);
    }

    [Fact]
    public void TemurSabertooth_IsIndestructibleOnlyIfACreatureWasReturned()
    {
        var t = new TestGame(["Temur Sabertooth", "Grizzly Bears"], ["Hill Giant"]);
        t.AllLands(t.A);
        var cat = t.Play(t.A, "Temur Sabertooth");
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        Assert.True(Rules.Abilities(cat).Single().Supported);

        // Neither itself nor someone else's creature.
        Assert.Throws<GameRuleException>(() => t.Activate(cat, "{1}{G}", TestGame.Pick(cat)));
        Assert.Throws<GameRuleException>(() => t.Activate(cat, "{1}{G}", TestGame.Pick(giant)));

        // "You may": nothing returned, nothing gained.
        t.Activate(cat, "{1}{G}", TestGame.Pick());
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.False(Rules.HasKeyword(t.G, cat, "indestructible"));

        t.UntapAll();
        t.Activate(cat, "{1}{G}", TestGame.Pick(bears));
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(cat));
        Assert.True(Rules.HasKeyword(t.G, cat, "indestructible"));

        // Alone it can still be activated, for nothing; and it's only until end of turn.
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.False(Rules.HasKeyword(t.G, cat, "indestructible"));
        t.UntapAll();
        t.Activate(cat, "{1}{G}");
        Assert.False(Rules.HasKeyword(t.G, cat, "indestructible"));
    }

    [Fact]
    public void StockpilingCelebrant_ScriesOnlyIfAPermanentWasReturned()
    {
        var t = new TestGame(["Stockpiling Celebrant", "Grizzly Bears"]);
        var ability = Rules.Abilities(t.Card(t.A, "Stockpiling Celebrant")).Single(a => a.Text.Contains("you may return"));
        Assert.True(ability.Supported);
        Assert.Equal(1, Assert.IsType<MoveEffect>(ability.Effects[0]).Need);
        // A trigger is skipped instead: its pick isn't left empty.
        Assert.Equal(1, ability.Choices[0].Min);
        var bears = t.Play(t.A, "Grizzly Bears");
        var celebrant = t.Play(t.A, "Stockpiling Celebrant");
        var top = t.A.Library[0];
        t.Resolve(celebrant, TestGame.Pick(bears), TestGame.Pick(top));
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));
        Assert.Equal(top, t.A.Library[^1]);

        // Nothing else to return: no scry, whatever is picked for it.
        t.MoveTo(t.A, celebrant, Zone.Hand);
        t.Play(t.A, "Stockpiling Celebrant");
        top = t.A.Library[0];
        t.Resolve(celebrant, TestGame.Pick(), TestGame.Pick(top));
        Assert.Equal(top, t.A.Library[0]);
    }
}
