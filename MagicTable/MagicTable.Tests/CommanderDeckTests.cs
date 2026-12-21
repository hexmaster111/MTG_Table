namespace MagicTable.Tests;

/// <summary>Cards from the Commander decks: power and toughness from a count, doublers, lands that become creatures,
/// looking at the top of the library, conditions on triggers, fights, proliferate, monstrosity.</summary>
public class CommanderDeckTests
{
    [Fact]
    public void MasterOfEtherium_IsAsBigAsYourArtifacts()
    {
        var t = new TestGame(["Master of Etherium", "Ornithopter"]);
        var master = t.Play(t.A, "Master of Etherium");
        Assert.Equal(1, t.Power(master));
        t.Play(t.A, "Ornithopter");
        Assert.Equal(2, t.Power(master));
        Assert.Equal(2, t.Toughness(master));
    }

    [Fact]
    public void Lhurgoyf_CountsCreatureCardsInAllGraveyards()
    {
        var t = new TestGame(["Lhurgoyf", "Hill Giant"], ["Grizzly Bears"]);
        var goyf = t.Play(t.A, "Lhurgoyf");
        Assert.Equal(0, t.Power(goyf));
        Assert.Equal(1, t.Toughness(goyf));
        t.ToGraveyard(t.A, "Hill Giant");
        t.ToGraveyard(t.B, "Grizzly Bears");
        Assert.Equal(2, t.Power(goyf));
        Assert.Equal(3, t.Toughness(goyf));
    }

    [Fact]
    public void HardenedScalesAndPrimalVigor_MoreCounters()
    {
        var t = new TestGame(["Hardened Scales", "Primal Vigor", "Grizzly Bears", "Arbor Colossus"]);
        t.Play(t.A, "Hardened Scales");
        t.Play(t.A, "Primal Vigor");
        t.AllLands(t.A);
        var colossus = t.Play(t.A, "Arbor Colossus");
        t.Activate(colossus, "{3}{G}{G}{G}");
        // Monstrosity 3: one more (Hardened Scales), then twice that (Primal Vigor) = 8.
        Assert.Equal(8, colossus.Counters["+1/+1"]);
        Assert.True(colossus.Monstrous);
    }

    [Fact]
    public void ArborColossus_BecomingMonstrousTriggers_AndOnlyOnce()
    {
        var t = new TestGame(["Arbor Colossus"], ["Serra Angel"]);
        t.AllLands(t.A);
        var colossus = t.Play(t.A, "Arbor Colossus");
        var angel = t.Play(t.B, "Serra Angel");
        t.Activate(colossus, "{3}{G}{G}{G}");
        Assert.Equal(3, colossus.Counters["+1/+1"]);
        t.Resolve(colossus, TestGame.Pick(angel));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(angel));
        t.UntapAll();
        t.Activate(colossus, "{3}{G}{G}{G}");
        Assert.Equal(3, colossus.Counters["+1/+1"]);
    }

    [Fact]
    public void PrimalVigor_DoublesEveryonesTokens()
    {
        var t = new TestGame(["Primal Vigor", "Satyr Wayfinder"]);
        t.Play(t.A, "Primal Vigor");
        var effect = new TokenEffect(2, "1/1 Saproling", false);
        var ctx = new EffectContext { G = t.G, Seat = 2, Source = t.A.Battlefield[0], Answers = [] };
        effect.Apply(ctx);
        Assert.Equal(4, t.Tokens(t.B));
    }

    [Fact]
    public void AlhammarretsArchive_DoublesLifeGained()
    {
        var t = new TestGame(["Alhammarret's Archive"]);
        t.Play(t.A, "Alhammarret's Archive");
        Rules.GainLife(t.G, 1, 3);
        Assert.Equal(26, t.A.Life);
    }

    [Fact]
    public void VividGrove_EntersTappedWithTwoChargeCounters()
    {
        var t = new TestGame(["Vivid Grove"]);
        var grove = t.Play(t.A, "Vivid Grove");
        Assert.True(grove.Tapped);
        Assert.Equal(2, grove.Counters["charge"]);
    }

    [Fact]
    public void LumberingFalls_BecomesACreatureUntilEndOfTurn()
    {
        var t = new TestGame(["Lumbering Falls"]);
        t.Lands(t.A, "Forest", "Island", "Forest", "Island");
        var falls = t.Play(t.A, "Lumbering Falls");
        falls.Tapped = false;
        Assert.False(Rules.IsCreature(falls));
        t.Activate(falls, "{2}{G}{U}");
        Assert.True(Rules.IsCreature(falls));
        Assert.Contains("Land", falls.Type);
        Assert.Equal(3, t.Power(falls));
        Assert.True(Rules.HasKeyword(t.G, falls, "hexproof"));
        t.Do(1, new NextTurnAction());
        Assert.False(Rules.IsCreature(falls));
    }

    [Fact]
    public void SatyrWayfinder_ALandToHandTheRestToTheGraveyard()
    {
        var t = new TestGame(["Satyr Wayfinder"]);
        var wayfinder = t.Unused(t.A, "Satyr Wayfinder");
        var top = t.A.Library.Where(c => c != wayfinder).Take(4).ToList();
        var land = top[0];
        t.Play(t.A, wayfinder);
        t.Resolve(wayfinder, TestGame.Pick(land));
        Assert.Equal(Zone.Hand, t.ZoneOf(land));
        Assert.All(top.Skip(1), c => Assert.Equal(Zone.Graveyard, t.ZoneOf(c)));
    }

    [Fact]
    public void TreasureHunt_RevealsUntilANonlandCard()
    {
        var t = new TestGame(["Treasure Hunt", "Grizzly Bears"]);
        var bears = t.Unused(t.A, "Grizzly Bears");
        var lands = t.A.Library.Where(c => c.Type.Contains("Land")).Take(3).ToList();
        t.A.Library.Remove(bears);
        foreach (var l in lands) t.A.Library.Remove(l);
        t.A.Library.InsertRange(0, [.. lands, bears]);
        var hunt = t.CastSpell(t.A, "Treasure Hunt");
        t.Resolve(hunt);
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));
        Assert.All(lands, c => Assert.Equal(Zone.Hand, t.ZoneOf(c)));
    }

    [Fact]
    public void FelidarSovereign_WinsOnlyWithFortyLife()
    {
        var t = new TestGame(["Felidar Sovereign"]);
        var cat = t.Play(t.A, "Felidar Sovereign");
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, 1);
        Assert.Null(t.MaybePendingFrom(cat));
        t.A.Life = 40;
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, 1);
        Assert.Contains("wins the game", t.Resolve(cat));
    }

    [Fact]
    public void DenProtector_SmallerCreaturesCantBlockIt()
    {
        var t = new TestGame(["Den Protector"], ["Llanowar Elves", "Hill Giant"]);
        var protector = t.Play(t.A, "Den Protector");
        var elves = t.Play(t.B, "Llanowar Elves");
        var giant = t.Play(t.B, "Hill Giant");
        Assert.NotNull(Rules.CantBlock(t.G, protector, elves, t.B));
        Assert.Null(Rules.CantBlock(t.G, protector, giant, t.B));
    }

    [Fact]
    public void InspiredSphinx_DrawsOneForEachOpponent()
    {
        var t = new TestGame(["Inspired Sphinx"]);
        var hand = t.A.Hand.Count;
        var sphinx = t.Play(t.A, "Inspired Sphinx");
        t.Resolve(sphinx);
        Assert.Equal(hand + 1, t.A.Hand.Count);
    }

    [Fact]
    public void CrushContraband_OneOrBothModes()
    {
        var t = new TestGame(["Crush Contraband"], ["Ornithopter", "Primal Vigor"]);
        var thopter = t.Play(t.B, "Ornithopter");
        var vigor = t.Play(t.B, "Primal Vigor");
        var spell = t.CastSpell(t.A, "Crush Contraband");
        var ab = t.PendingFrom(spell).Of;
        Assert.True(ab.Supported);
        t.Resolve(spell, TestGame.Pick(thopter), TestGame.Pick(vigor));
        Assert.Equal(Zone.Exile, t.ZoneOf(thopter));
        Assert.Equal(Zone.Exile, t.ZoneOf(vigor));
    }

    [Fact]
    public void DragonMage_WheelsEveryone()
    {
        var t = new TestGame(["Dragon Mage"]);
        var mage = t.Play(t.A, "Dragon Mage");
        t.ToHand(t.B, "Forest");
        Rules.DealtCombatDamage(t.G, mage, t.A, 2);
        t.Resolve(mage);
        Assert.Equal(7, t.A.Hand.Count);
        Assert.Equal(7, t.B.Hand.Count);
        Assert.Contains(t.B.Graveyard, c => c.Id.Name == "Forest");
    }

    [Fact]
    public void FluxChanneler_Proliferates()
    {
        var t = new TestGame(["Flux Channeler", "Grizzly Bears"]);
        var channeler = t.Play(t.A, "Flux Channeler");
        var bears = t.Play(t.A, "Grizzly Bears");
        bears.Counters["+1/+1"] = 1;
        var ab = TestGame.AbilityOf("Flux Channeler", "Whenever");
        Assert.True(ab.Supported);
        Rules.Custom(t.G, 1, channeler, ab);
        t.Resolve(t.PendingFor(t.A), TestGame.Pick(bears));
        Assert.Equal(2, bears.Counters["+1/+1"]);
    }

    [Fact]
    public void BrashTaunter_Fights()
    {
        var t = new TestGame(["Brash Taunter"], ["Grizzly Bears"]);
        t.AllLands(t.A);
        var taunter = t.Play(t.A, "Brash Taunter");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Activate(taunter, "{2}{R}", TestGame.Pick(bears));
        Assert.Equal(1, t.Toughness(bears));
        Assert.Equal(-1, t.Toughness(taunter));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(taunter)); // indestructible
        // "Whenever this creature is dealt damage, it deals that much damage to target opponent."
        t.Resolve(taunter, TestGame.PlayerChoice(t.B));
        Assert.Equal(18, t.B.Life);
    }

    [Fact]
    public void BeastWithin_ItsControllerGetsTheBeast()
    {
        var t = new TestGame(["Beast Within"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var spell = t.CastSpell(t.A, "Beast Within");
        t.Resolve(spell, TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(1, t.Tokens(t.B));
        Assert.Equal(0, t.Tokens(t.A));
    }

    [Fact]
    public void FieryConfluence_TheSameModeThreeTimes()
    {
        var t = new TestGame(["Fiery Confluence"]);
        var spell = t.CastSpell(t.A, "Fiery Confluence");
        // Mode 2 ("2 damage to each opponent"), picked three times.
        t.Resolve(spell, [2, 2, 2]);
        Assert.Equal(14, t.B.Life);
        Assert.Equal(20, t.A.Life);
    }

    [Fact]
    public void DreadCacodemon_OnlyWhenCastFromHand()
    {
        var t = new TestGame(["Dread Cacodemon"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var demon = t.Play(t.A, "Dread Cacodemon"); // put onto the battlefield, not cast
        Assert.Null(t.MaybePendingFrom(demon));
        t.MoveTo(t.A, demon, Zone.Hand);
        demon.CastFromHandTurn = t.G.Turn; // as CastAction stamps it
        t.Play(t.A, demon);
        t.Resolve(demon);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
    }

    [Fact]
    public void SecretsOfTheDead_DrawsForASpellCastFromTheGraveyard()
    {
        var t = new TestGame(["Secrets of the Dead", "Moment's Peace", "Lightning Bolt"]);
        var secrets = t.Play(t.A, "Secrets of the Dead");
        t.Lands(t.A, "Forest", "Forest", "Forest", "Mountain");
        t.Cast(t.A, "Lightning Bolt");
        Assert.Null(t.MaybePendingFrom(secrets));
        var peace = t.ToGraveyard(t.A, "Moment's Peace");
        t.G.ActiveSeat = 1;
        t.Do(1, new CastAction(peace.CardId));
        Assert.NotNull(t.MaybePendingFrom(secrets));
    }

    [Fact]
    public void Kraum_TriggersOnAnOpponentsSecondSpell()
    {
        var t = new TestGame(["Kraum, Ludevic's Opus"], ["Lightning Bolt"]);
        var kraum = t.Play(t.A, "Kraum, Ludevic's Opus");
        var bolt = t.Unused(t.B, "Lightning Bolt");
        Rules.Cast(t.G, bolt, t.B);
        Assert.Null(t.MaybePendingFrom(kraum));
        Rules.Cast(t.G, bolt, t.B);
        Assert.NotNull(t.MaybePendingFrom(kraum));
    }

    [Fact]
    public void Mutavault_BecomesATwoTwoWithAllCreatureTypes()
    {
        var t = new TestGame(["Mutavault"]);
        t.Lands(t.A, "Forest");
        var vault = t.Play(t.A, "Mutavault");
        t.Activate(vault, "{1}");
        Assert.True(Rules.IsCreature(vault));
        Assert.Equal(2, t.Power(vault));
        Assert.True(Rules.HasKeyword(t.G, vault, "changeling"));
    }

    [Fact]
    public void Changeling_IsEveryCreatureType()
    {
        var t = new TestGame(["Elvish Archdruid", "Universal Automaton"]);
        t.Play(t.A, "Elvish Archdruid");
        var automaton = t.Play(t.A, "Universal Automaton");
        Assert.Equal(2, t.Power(automaton));
        Assert.True(Rules.HasSubtype(automaton, "Elf"));
        Assert.False(Rules.HasSubtype(automaton, "Forest"));
    }

    [Fact]
    public void InspiringCall_DrawsForEachCreatureWithACounter()
    {
        var t = new TestGame(["Inspiring Call", "Grizzly Bears", "Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Play(t.A, "Hill Giant");
        bears.Counters["+1/+1"] = 1;
        var spell = t.CastSpell(t.A, "Inspiring Call");
        var hand = t.A.Hand.Count;
        t.Resolve(spell);
        Assert.Equal(hand + 1, t.A.Hand.Count);
    }

    [Fact]
    public void VindictiveLich_OneOrMoreModes()
    {
        var t = new TestGame(["Vindictive Lich"]);
        var lich = t.Play(t.A, "Vindictive Lich");
        t.MoveTo(t.A, lich, Zone.Graveyard);
        // Mode 3 only: target opponent loses 5 life.
        var pending = t.PendingFrom(lich);
        var slot = Array.FindIndex(pending.Of.Choices, c => c.Kind == ChoiceKind.Mode);
        var answers = pending.Of.Choices.Select((c, i) => i == slot ? new[] { 3 } : c.Kind == ChoiceKind.Player && i == pending.Of.Choices.Length - 1 ? TestGame.PlayerChoice(t.B) : []).ToArray();
        t.Resolve(pending, answers);
        Assert.Equal(15, t.B.Life);
    }
}
