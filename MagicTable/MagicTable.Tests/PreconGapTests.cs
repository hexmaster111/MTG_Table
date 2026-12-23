namespace MagicTable.Tests;

/// <summary>Cards from the Commander precons the engine didn't run before: the Vows, Chaos Warp, Oblation, Brainstorm,
/// Syphon Mind, Windfall, Rite of Replication, Aether Gale, Fog Bank, Baloth Woodcrasher.</summary>
public class PreconGapTests
{
    [Fact]
    public void VowOfDuty_AttackingTheAurasController_Warns()
    {
        var t = new TestGame(["Vow of Duty"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var vow = t.Play(t.A, "Vow of Duty");
        vow.AttachedTo = bears.CardId;
        Assert.Equal(4, t.Power(bears));
        t.TurnOf(t.B.Seat);
        Assert.Contains("can't attack A", t.Do(t.B.Seat, new PlaceAction(bears.CardId, 0.3, 0.05, AttackTarget: t.A.Seat)));
    }

    [Fact]
    public void ChaosWarp_ShufflesItAway_AndPutsAPermanentFromTheTop()
    {
        var t = new TestGame(["Chaos Warp"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var lands = t.B.Battlefield.Count;
        t.Resolve(t.CastSpell(t.A, "Chaos Warp"), TestGame.Pick(bears));
        // B's library is all basics and the bears: whatever is on top is a permanent.
        Assert.Equal(lands, t.B.Battlefield.Count);
        Assert.Equal(TestGame.BasicsEach * 5 + 1 - 1, t.B.Library.Count);
    }

    [Fact]
    public void Oblation_OwnerShufflesItIn_AndDrawsTwo()
    {
        var t = new TestGame(["Oblation"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Oblation"), TestGame.Pick(bears));
        Assert.Empty(t.B.Battlefield);
        Assert.Equal(2, t.B.Hand.Count);
        Assert.Empty(t.A.Hand);
    }

    [Fact]
    public void Brainstorm_DrawsThree_ThenTwoBackOnTop()
    {
        var t = new TestGame(["Brainstorm"]);
        var spell = t.CastSpell(t.A, "Brainstorm");
        t.Resolve(spell);
        Assert.Equal(3, t.A.Hand.Count);
        var (first, second) = (t.A.Hand[0], t.A.Hand[1]);
        t.Resolve(t.PendingFor(t.A), TestGame.Pick(first, second));
        Assert.Single(t.A.Hand);
        Assert.Same(first, t.A.Library[0]);
        Assert.Same(second, t.A.Library[1]);
    }

    [Fact]
    public void SyphonMind_EachOtherPlayerDiscards_YouDrawThatMany()
    {
        var t = new TestGame(["Syphon Mind"], ["Grizzly Bears"], []);
        t.ToHand(t.B, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Syphon Mind"));
        Assert.Single(t.A.Hand); // C had nothing to discard
        t.Resolve(t.PendingFor(t.B), TestGame.Pick(t.B.Hand[0]));
        Assert.Empty(t.B.Hand);
    }

    [Fact]
    public void Windfall_EveryoneDrawsTheMostDiscarded()
    {
        var t = new TestGame(["Windfall", "Grizzly Bears"], ["Grizzly Bears"]);
        t.ToHand(t.B, "Grizzly Bears");
        t.ToHand(t.B, "Forest");
        t.ToHand(t.B, "Island");
        t.ToHand(t.A, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Windfall"));
        Assert.Equal(3, t.A.Hand.Count);
        Assert.Equal(3, t.B.Hand.Count);
        Assert.Contains(t.B.Graveyard, c => c.Id.Name == "Grizzly Bears");
    }

    [Fact]
    public void RiteOfReplication_OneCopy_FiveWhenKicked()
    {
        var t = new TestGame(["Rite of Replication", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var spell = t.CastSpell(t.A, "Rite of Replication");
        t.Resolve(spell, TestGame.Pick(bears));
        Assert.Equal(1, t.Tokens(t.A));
        spell.Kicked = 1;
        Rules.SpellCast(t.G, t.A.Seat, spell, 0);
        t.Resolve(spell, TestGame.Pick(bears));
        Assert.Equal(6, t.Tokens(t.A));
    }

    [Fact]
    public void AetherGale_UpToSixTargets()
    {
        var t = new TestGame(["Aether Gale"]);
        var spell = t.CastSpell(t.A, "Aether Gale");
        Assert.Equal(6, t.PendingFrom(spell).Of.Choices[0].Max);
    }

    [Fact]
    public void FogBank_NoCombatDamageToOrByIt()
    {
        var t = new TestGame(["Grizzly Bears"], ["Fog Bank"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var bank = t.Play(t.B, "Fog Bank");
        t.Attack(bears, t.B);
        t.Block(bank, bears);
        t.CombatDamage();
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bank));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Equal(20, t.B.Life);
    }

    [Fact]
    public void GetsAndGainsUntilEndOfTurn_PumpsToo()
    {
        var t = new TestGame(["Baloth Woodcrasher"]);
        var baloth = t.Play(t.A, "Baloth Woodcrasher");
        t.Play(t.A, "Forest");
        t.Resolve(t.PendingFrom(baloth));
        Assert.Equal(8, t.Power(baloth));
        Assert.True(Rules.HasKeyword(t.G, baloth, "trample"));
    }

    /// <summary>Undaunted: {1} less for each opponent, counting only those still in the game, and never less colored mana.</summary>
    [Theory]
    [InlineData(false, false, 5)]
    [InlineData(true, false, 4)]
    [InlineData(true, true, 5)]
    public void Undaunted_CostsOneLessForEachOpponentInTheGame(bool threePlayers, bool oneLost, int lands)
    {
        var t = new TestGame(["Curtains' Call"], ["Grizzly Bears", "Serra Angel"], threePlayers ? [] : null);
        var bears = t.Play(t.B, "Grizzly Bears");
        var angel = t.Play(t.B, "Serra Angel");
        if (oneLost) t.C.Lost = true;
        // One Swamp for the {B}, and one land too few in all.
        t.Play(t.A, "Swamp");
        for (var i = 0; i < lands - 2; i++) t.Play(t.A, "Plains");
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Curtains' Call"));
        t.Play(t.A, "Island");
        t.Cast(t.A, "Curtains' Call");
        Assert.Equal(lands, t.A.Battlefield.Count(c => c.Tapped));
        t.Resolve(t.PendingFor(t.A), TestGame.Pick(bears, angel));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(angel));
    }

    [Fact]
    public void Undaunted_StillNeedsTheColoredMana()
    {
        var t = new TestGame(["Curtains' Call"], [], []);
        for (var i = 0; i < 4; i++) t.Play(t.A, "Plains");
        for (var i = 0; i < 2; i++) t.Play(t.A, "Island");
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Curtains' Call"));
        t.Play(t.A, "Swamp");
        t.Cast(t.A, "Curtains' Call");
        Assert.Equal(4, t.A.Battlefield.Count(c => c.Tapped));
    }

    /// <summary>Overseer with quest counters on it and on another permanent, its combat trigger waiting.</summary>
    private static (TestGame T, GameCard Overseer, GameCard Bears, GameCard Theirs) Vault76(int onOverseer, int onBears)
    {
        var t = new TestGame(["Overseer of Vault 76", "Grizzly Bears"], ["Hill Giant"]);
        var overseer = t.Play(t.A, "Overseer of Vault 76");
        var bears = t.Play(t.A, "Grizzly Bears");
        var theirs = t.Play(t.B, "Hill Giant");
        t.G.Pending.Clear();
        if (onOverseer > 0) overseer.Counters["quest"] = onOverseer;
        if (onBears > 0) bears.Counters["quest"] = onBears;
        theirs.Counters["quest"] = 5;
        Rules.TurnEvent(t.G, TriggerEvent.BeginCombat, 1);
        return (t, overseer, bears, theirs);
    }

    private static int Quests(GameCard c) => c.Counters.GetValueOrDefault("quest");

    [Fact]
    public void OverseerOfVault76_GetsAQuestCounterForItselfAndSmallCreatures()
    {
        var t = new TestGame(["Overseer of Vault 76", "Grizzly Bears", "Serra Angel"]);
        var overseer = t.Play(t.A, "Overseer of Vault 76");
        t.Resolve(overseer);
        t.Play(t.A, "Serra Angel");
        Assert.Null(t.MaybePendingFrom(overseer));
        t.Play(t.A, "Grizzly Bears");
        t.Resolve(overseer);
        Assert.Equal(2, Quests(overseer));
    }

    [Fact]
    public void OverseerOfVault76_RemovesThePickedCounters_AndYourCreaturesGrowWithVigilance()
    {
        var (t, overseer, bears, theirs) = Vault76(2, 2);
        var trigger = t.PendingFrom(overseer);
        Assert.True(trigger.Of.Supported);
        Assert.True(trigger.Of.Optional);
        var view = Rules.Views(t.G, 1, trigger.Of, overseer).Single();
        Assert.True(view.Repeat);
        Assert.Equal([(overseer.CardId, 2), (bears.CardId, 2)], view.Options.Select(o => (o.Id, o.Times ?? 0)));
        t.Resolve(trigger, TestGame.Pick(bears, overseer, bears));
        Assert.Equal((1, 0, 5), (Quests(overseer), Quests(bears), Quests(theirs)));
        foreach (var c in new[] { overseer, bears })
        {
            Assert.Equal(1, c.Counters["+1/+1"]);
            Assert.True(Rules.HasKeyword(t.G, c, "vigilance"));
        }
        Assert.False(theirs.Counters.ContainsKey("+1/+1"));
        Assert.False(Rules.HasKeyword(t.G, theirs, "vigilance"));
    }

    [Fact]
    public void OverseerOfVault76_CountersNotPicked_ComeFromThePickedCardsThenItself()
    {
        var (t, overseer, bears, _) = Vault76(3, 2);
        t.Resolve(overseer, TestGame.Pick(bears));
        Assert.Equal((2, 0), (Quests(overseer), Quests(bears)));
        (t, overseer, bears, _) = Vault76(3, 2);
        t.Resolve(overseer);
        Assert.Equal((0, 2), (Quests(overseer), Quests(bears)));
    }

    [Fact]
    public void OverseerOfVault76_NeedsThreeCounters_AndNoMoreThanACardHas()
    {
        var (t, overseer, bears, _) = Vault76(1, 1);
        Assert.Throws<GameRuleException>(() => t.Resolve(overseer));
        Assert.False(bears.Counters.ContainsKey("+1/+1"));
        (t, overseer, bears, _) = Vault76(3, 1);
        Assert.Throws<GameRuleException>(() => t.Resolve(overseer, TestGame.Pick(bears, bears)));
    }

    [Fact]
    public void OverseerOfVault76_MayBeDeclined()
    {
        var (t, overseer, bears, _) = Vault76(3, 0);
        t.Skip(t.PendingFrom(overseer));
        Assert.Equal(3, Quests(overseer));
        Assert.False(bears.Counters.ContainsKey("+1/+1"));
    }

    /// <summary>The player's library is these cards, the first on top.</summary>
    private static void Library(TestGame t, GamePlayer p, params string[] names)
    {
        var cards = names.Select(n => t.Unused(p, n)).ToList();
        p.Library.Clear();
        p.Library.AddRange(cards);
    }

    [Fact]
    public void Realmbreaker_MillsThenPicksALandFromThatGraveyard_ExiledWhenItLeaves()
    {
        var t = new TestGame(["Realmbreaker, the Invasion Tree", "Plains", "Plains", "Swamp"], ["Island", "Forest", "Grizzly Bears", "Hill Giant"]);
        t.Lands(t.A, "Plains", "Plains");
        var tree = t.Play(t.A, "Realmbreaker, the Invasion Tree");
        var mine = t.ToGraveyard(t.A, "Swamp");
        var old = t.ToGraveyard(t.B, "Forest");
        Library(t, t.B, "Island", "Grizzly Bears", "Hill Giant", "Swamp");
        var top = t.B.Library.Take(3).ToList();
        t.Activate(tree, "{2}, {T}", TestGame.PlayerChoice(t.B));
        Assert.All(top, c => Assert.Equal(Zone.Graveyard, t.ZoneOf(c)));

        var pick = t.PendingFrom(tree);
        Assert.Equal(t.A.Seat, pick.Seat);
        Assert.False(pick.Of.Optional);
        Assert.Throws<GameRuleException>(() => t.Resolve(pick, TestGame.Pick(mine))); // not their graveyard
        Assert.Throws<GameRuleException>(() => t.Resolve(pick, TestGame.Pick(t.Card(t.B, "Grizzly Bears")))); // not a land
        var island = t.Card(t.B, "Island"); // milled just now
        t.Resolve(pick, TestGame.Pick(island));
        Assert.Contains(island, t.A.Battlefield);
        Assert.True(island.Tapped);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(old));

        t.MoveTo(t.A, island, Zone.Hand);
        Assert.Contains(island, t.B.Exile);
    }

    [Fact]
    public void Realmbreaker_WithNoLandInTheirGraveyard_OnlyMills()
    {
        var t = new TestGame(["Realmbreaker, the Invasion Tree", "Plains", "Plains"], ["Grizzly Bears", "Hill Giant"]);
        t.Lands(t.A, "Plains", "Plains");
        var tree = t.Play(t.A, "Realmbreaker, the Invasion Tree");
        Library(t, t.B, "Grizzly Bears", "Hill Giant");
        t.Activate(tree, "{2}, {T}", TestGame.PlayerChoice(t.B));
        Assert.Equal(2, t.B.Graveyard.Count);
        Assert.Null(t.MaybePendingFrom(tree));
    }

    [Fact]
    public void GraspingTentacles_ThePickMayBeDeclined_TheMillingNot()
    {
        var t = new TestGame(["Grasping Tentacles"], ["Sol Ring", "Hill Giant"]);
        Library(t, t.B, "Sol Ring", "Hill Giant");
        var spell = t.CastSpell(t.A, "Grasping Tentacles");
        Assert.False(t.PendingFrom(spell).Of.Optional);
        t.Resolve(spell, TestGame.PlayerChoice(t.B));
        Assert.Equal(2, t.B.Graveyard.Count);
        t.Skip(t.PendingFrom(spell));
        Assert.Equal(2, t.B.Graveyard.Count);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void ExtractFromDarkness_PicksFromAnyGraveyard()
    {
        var t = new TestGame(["Extract from Darkness", "Hill Giant"], ["Grizzly Bears"]);
        var spell = t.CastSpell(t.A, "Extract from Darkness");
        Library(t, t.A, "Hill Giant");
        Library(t, t.B, "Grizzly Bears");
        t.Resolve(spell);
        var bears = t.Card(t.B, "Grizzly Bears");
        Assert.Equal(Zone.Graveyard, t.ZoneOf(t.Card(t.A, "Hill Giant")));
        t.Resolve(t.PendingFrom(spell), TestGame.Pick(bears));
        Assert.Contains(bears, t.A.Battlefield);
        Assert.False(bears.Tapped);
        t.MoveTo(t.A, bears, Zone.Graveyard); // nothing says to exile it
        Assert.Contains(bears, t.B.Graveyard);
    }

    [Fact]
    public void GethThaneOfContracts_TheReturnedCreatureIsExiledWhenItLeaves()
    {
        var t = new TestGame(["Geth, Thane of Contracts", "Hill Giant", "Swamp", "Swamp", "Swamp"]);
        t.AllLands(t.A);
        var geth = t.Play(t.A, "Geth, Thane of Contracts");
        var giant = t.ToGraveyard(t.A, "Hill Giant");
        t.TurnOf(t.A.Seat);
        t.G.Phase = TurnPhase.Main1;
        t.Activate(geth, "{1}{B}{B}", TestGame.Pick(giant));
        Assert.Contains(giant, t.A.Battlefield);
        t.MoveTo(t.A, giant, Zone.Graveyard);
        Assert.Contains(giant, t.A.Exile);
    }
}
