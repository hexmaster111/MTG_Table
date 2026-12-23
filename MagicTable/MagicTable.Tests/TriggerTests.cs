namespace MagicTable.Tests;

/// <summary>Triggered abilities: what sets them off, and what resolving or skipping them does.</summary>
public class TriggerTests
{
    // ---- Cycling ----

    [Fact]
    public void ResoundingThunder_CyclingDealsSix()
    {
        var t = new TestGame(["Resounding Thunder"]);
        t.Lands(t.A, "Swamp", "Mountain", "Forest", "Plains", "Plains", "Island", "Island", "Swamp");
        var thunder = t.ToHand(t.A, "Resounding Thunder");
        t.Activate(thunder, "Cycling");
        Assert.Equal(Zone.Graveyard, t.ZoneOf(thunder));
        Assert.Single(t.A.Hand); // the cycling draw

        t.Resolve(thunder, TestGame.PlayerChoice(t.B));
        Assert.Equal(14, t.B.Life);
    }

    [Fact]
    public void KrosanTusker_CyclingSearchesForABasic()
    {
        var t = new TestGame(["Krosan Tusker"]);
        t.Lands(t.A, "Forest", "Forest", "Forest");
        var tusker = t.ToHand(t.A, "Krosan Tusker");
        t.Activate(tusker, "Cycling");
        var forest = t.A.Library.First(c => c.Id.Name == "Forest");
        t.Resolve(tusker, TestGame.Pick(forest));
        Assert.Equal(Zone.Hand, t.ZoneOf(forest));
    }

    [Fact]
    public void Cycling_TriggersOnlyOnCycling()
    {
        var t = new TestGame(["Resounding Thunder"]);
        var thunder = t.ToHand(t.A, "Resounding Thunder");
        t.MoveTo(t.A, thunder, Zone.Graveyard); // discarded, not cycled
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void EdgeOfAutumn_CyclesBySacrificingALand()
    {
        var t = new TestGame(["Edge of Autumn", "Grizzly Bears"]);
        t.Lands(t.A, "Forest", "Plains");
        var bears = t.Play(t.A, "Grizzly Bears");
        var edge = t.ToHand(t.A, "Edge of Autumn");
        var plains = t.A.Battlefield.First(c => c.Id.Name == "Plains");
        var hand = t.A.Hand.Count;
        Assert.Throws<GameRuleException>(() => t.Activate(edge, "Cycling", TestGame.Pick(bears))); // not a land
        Assert.Throws<GameRuleException>(() => t.Activate(edge, "Cycling", TestGame.Pick())); // has to be paid

        t.Activate(edge, "Cycling", TestGame.Pick(plains));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(plains));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(edge));
        Assert.Equal(hand, t.A.Hand.Count); // itself for the card drawn
        Assert.False(Assert.Single(t.A.Battlefield, c => c.Id.Name == "Forest").Tapped); // no mana
    }

    [Fact]
    public void EdgeOfAutumn_CannotBeCycledWithoutALand()
    {
        var t = new TestGame(["Edge of Autumn"]);
        var edge = t.ToHand(t.A, "Edge of Autumn");
        Assert.Throws<GameRuleException>(() => t.Activate(edge, "Cycling", TestGame.Pick()));
        Assert.Equal(Zone.Hand, t.ZoneOf(edge));
    }

    [Fact]
    public void StreetWraith_CyclesForLife()
    {
        var t = new TestGame(["Street Wraith"]);
        var wraith = t.ToHand(t.A, "Street Wraith");
        var hand = t.A.Hand.Count;
        t.Activate(wraith, "Cycling");
        Assert.Equal(18, t.A.Life);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(wraith));
        Assert.Equal(hand, t.A.Hand.Count);
    }

    // ---- Tapped, drawn ----

    [Fact]
    public void Emmara_TriggersWhenTapped_NotUntapped()
    {
        var t = new TestGame(["Emmara, Soul of the Accord"]);
        var emmara = t.Play(t.A, "Emmara, Soul of the Accord");
        t.Do(1, new TapAction(emmara.CardId, true));
        Assert.Single(t.G.Pending);
        t.Do(1, new TapAction(emmara.CardId, false));
        Assert.Single(t.G.Pending);
        t.Resolve(emmara);
        Assert.Equal(1, t.Tokens(t.A));
    }

    [Fact]
    public void Sheoldred_TriggersOnADraw()
    {
        var t = new TestGame(["Sheoldred, the Apocalypse"]);
        var sheoldred = t.Play(t.A, "Sheoldred, the Apocalypse");
        t.Do(2, new DrawAction(1));
        t.Resolve(sheoldred);
        Assert.Equal(18, t.B.Life);
    }

    // ---- Sacrifice unless ----

    [Fact]
    public void RuptureSpire_PaidStays()
    {
        var t = new TestGame(["Rupture Spire"]);
        t.Lands(t.A, "Forest");
        var spire = t.Play(t.A, "Rupture Spire");
        t.Resolve(spire);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(spire));
    }

    [Fact]
    public void RuptureSpire_SkippedIsSacrificed()
    {
        var t = new TestGame(["Rupture Spire"]);
        var spire = t.Play(t.A, "Rupture Spire");
        t.Skip(t.PendingFrom(spire));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(spire));
    }

    [Fact]
    public void RuptureSpire_CantPayWithoutMana()
    {
        var t = new TestGame(["Rupture Spire"]);
        var spire = t.Play(t.A, "Rupture Spire");
        spire.Tapped = true;
        Assert.Throws<GameRuleException>(() => t.Resolve(spire));
    }

    [Fact]
    public void TrevasRuins_BouncesALand()
    {
        var t = new TestGame(["Treva's Ruins"]);
        t.Lands(t.A, "Forest");
        var forest = t.A.Battlefield.Single(c => c.Id.Name == "Forest");
        var ruins = t.Play(t.A, "Treva's Ruins");
        t.Resolve(ruins, TestGame.Pick(forest));
        Assert.Equal(Zone.Hand, t.ZoneOf(forest));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(ruins));
    }

    [Fact]
    public void CourtHussar_AskedAboutTheWhiteMana()
    {
        var t = new TestGame(["Court Hussar"]);
        var hussar = t.Play(t.A, "Court Hussar");
        var trigger = t.G.Pending.Single(p => p.Of.Text.Contains("sacrifice it unless"));
        t.Skip(trigger);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(hussar));
    }

    // ---- Others ----

    [Fact]
    public void FelidarRetreat_LandfallMakesACat()
    {
        var t = new TestGame(["Felidar Retreat"]);
        var retreat = t.Play(t.A, "Felidar Retreat");
        t.Lands(t.A, "Plains");
        t.Resolve(retreat, [1]);
        Assert.Equal(1, t.Tokens(t.A));
    }

    [Fact]
    public void FelidarRetreat_OrCountersAndVigilance()
    {
        var t = new TestGame(["Felidar Retreat", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var retreat = t.Play(t.A, "Felidar Retreat");
        t.Lands(t.A, "Plains");
        t.Resolve(retreat, [2]);
        Assert.Equal(1, bears.Counters["+1/+1"]);
        Assert.True(Rules.HasKeyword(t.G, bears, "vigilance"));
    }

    [Fact]
    public void Genesis_ReturnsACreature_FromTheGraveyardOnly()
    {
        var t = new TestGame(["Genesis", "Hill Giant"]);
        t.Lands(t.A, "Forest", "Forest", "Forest");
        var genesis = t.ToGraveyard(t.A, "Genesis");
        var giant = t.ToGraveyard(t.A, "Hill Giant");
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, 1);
        t.Resolve(genesis, TestGame.Pick(giant));
        Assert.Equal(Zone.Hand, t.ZoneOf(giant));

        t.Play(t.A, genesis);
        t.G.Pending.Clear();
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, 1);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void RhysticStudy_TheCasterMayPay_OrYouDraw()
    {
        var t = new TestGame(["Rhystic Study"], ["Grizzly Bears", "Hill Giant"]);
        var study = t.Play(t.A, "Rhystic Study");
        t.AllLands(t.B);

        t.Cast(t.B, "Grizzly Bears");
        t.Resolve(study);
        t.Skip(t.PendingFor(t.B));
        Assert.Single(t.A.Hand);

        t.Cast(t.B, "Hill Giant");
        t.Resolve(study);
        t.Resolve(t.PendingFor(t.B));
        Assert.Single(t.A.Hand);
    }

    [Fact]
    public void RhysticStudy_NotForYourOwnSpells()
    {
        var t = new TestGame(["Rhystic Study", "Grizzly Bears"]);
        t.Play(t.A, "Rhystic Study");
        t.AllLands(t.A);
        t.Cast(t.A, "Grizzly Bears");
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void PrisonTerm_MovesToANewOpposingCreature()
    {
        var t = new TestGame(["Prison Term"], ["Grizzly Bears", "Hill Giant"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var term = t.Play(t.A, "Prison Term");
        t.G.Pending.Clear();
        t.Do(1, new AttachAction(term.CardId, bears.CardId));
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(term);
        Assert.Equal(giant.CardId, term.AttachedTo);
    }

    [Fact]
    public void HissingIguanar_PingsWhenAnotherCreatureDies()
    {
        var t = new TestGame(["Hissing Iguanar"], ["Grizzly Bears"]);
        var iguanar = t.Play(t.A, "Hissing Iguanar");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.MoveTo(t.B, bears, Zone.Graveyard);
        t.Resolve(iguanar, TestGame.PlayerChoice(t.B));
        Assert.Equal(19, t.B.Life);
    }

    [Fact]
    public void TrostaniDiscordant_GivesStolenCreaturesBack()
    {
        var t = new TestGame(["Trostani Discordant"], ["Serra Angel"]);
        var angel = t.Play(t.B, "Serra Angel");
        var trostani = t.Play(t.A, "Trostani Discordant");
        t.G.Pending.Clear();
        Rules.TakeControl(t.G, 1, angel, trostani.CardId);
        Assert.Same(t.A, t.ControllerOf(angel));

        Rules.TurnEvent(t.G, TriggerEvent.EndStep, 1);
        t.Resolve(trostani);
        Assert.Same(t.B, t.ControllerOf(angel));
    }

    [Fact]
    public void VoiceOfMany_DrawsForEachOpponentWithFewerCreatures()
    {
        var t = new TestGame(["Voice of Many", "Grizzly Bears"], ["Hill Giant"]);
        t.Play(t.A, "Grizzly Bears");
        var voice = t.Play(t.A, "Voice of Many");
        t.Resolve(voice);
        Assert.Single(t.A.Hand);

        var t2 = new TestGame(["Voice of Many"], ["Hill Giant", "Grizzly Bears"]);
        t2.Play(t2.B, "Hill Giant");
        t2.Play(t2.B, "Grizzly Bears");
        t2.Resolve(t2.Play(t2.A, "Voice of Many"));
        Assert.Empty(t2.A.Hand);
    }

    [Fact]
    public void OreskosExplorer_SearchesAPlainsForEachPlayerWithMoreLands()
    {
        var t = new TestGame(["Oreskos Explorer"]);
        t.Lands(t.A, "Plains");
        t.Lands(t.B, "Swamp", "Swamp");
        var explorer = t.Play(t.A, "Oreskos Explorer");
        Assert.True(t.PendingFrom(explorer).Of.Supported);
        var plains = t.A.Library.Where(c => c.Id.Name == "Plains").Take(2).ToArray();
        Assert.Throws<GameRuleException>(() => t.Resolve(explorer, TestGame.Pick(plains)));
        t.Resolve(explorer, TestGame.Pick(plains[0]));
        Assert.Equal(Zone.Hand, t.ZoneOf(plains[0]));

        var t2 = new TestGame(["Oreskos Explorer"]);
        t2.Lands(t2.A, "Plains", "Plains");
        t2.Lands(t2.B, "Swamp", "Swamp");
        var explorer2 = t2.Play(t2.A, "Oreskos Explorer");
        var plains2 = t2.A.Library.First(c => c.Id.Name == "Plains");
        Assert.Throws<GameRuleException>(() => t2.Resolve(explorer2, TestGame.Pick(plains2)));
    }

    [Fact]
    public void GreatOakGuardian_PumpsAndUntapsAPlayersCreatures()
    {
        var t = new TestGame(["Great Oak Guardian", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        bears.Tapped = true;
        var guardian = t.Play(t.A, "Great Oak Guardian");
        t.Resolve(guardian, TestGame.PlayerChoice(t.A));
        Assert.Equal(4, t.Power(bears));
        Assert.False(bears.Tapped);
    }

    [Fact]
    public void JiangYanggu_MakesMowu_AndUntapsTokens()
    {
        var t = new TestGame(["Jiang Yanggu, Never Alone", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var jiang = t.Play(t.A, "Jiang Yanggu, Never Alone");
        Assert.True(t.PendingFrom(jiang).Of.Supported);
        t.Resolve(jiang);
        var mowu = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal("Mowu", mowu.Id.Name);
        Assert.Equal("Token Legendary Creature — Dog", mowu.Type);
        Assert.Equal((3, 3), (t.Power(mowu), t.Toughness(mowu)));

        mowu.Tapped = bears.Tapped = true;
        Rules.TurnEvent(t.G, TriggerEvent.EndStep, 1);
        t.Resolve(jiang);
        Assert.False(mowu.Tapped);
        Assert.True(bears.Tapped);
    }

    [Fact]
    public void SophiaDoggedDetective_MakesTinyWithTrample()
    {
        var t = new TestGame(["Sophia, Dogged Detective"]);
        t.Resolve(t.Play(t.A, "Sophia, Dogged Detective"));
        var tiny = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal("Tiny", tiny.Id.Name);
        Assert.Equal((2, 2), (t.Power(tiny), t.Toughness(tiny)));
        Assert.Contains("trample", tiny.Info.Keywords);
    }
}
