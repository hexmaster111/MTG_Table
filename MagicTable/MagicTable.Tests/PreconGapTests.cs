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
}
