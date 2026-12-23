namespace MagicTable.Tests;

/// <summary>The phases of a turn: moving on by hand (PhaseAction), by what the active player does, and what each
/// phase's beginning sets off.</summary>
public class PhaseTests
{
    [Fact]
    public void Turn_StartsAtUpkeep_AndNextTurnStartsOver()
    {
        var t = new TestGame([]);
        Assert.Equal(TurnPhase.Upkeep, t.G.Phase);
        t.Do(1, new PhaseAction(TurnPhase.Main2));
        Assert.Equal(TurnPhase.Main2, t.G.Phase);

        t.Do(1, new NextTurnAction());
        Assert.Equal(2, t.G.ActiveSeat);
        Assert.Equal(TurnPhase.Upkeep, t.G.Phase);
    }

    [Fact]
    public void PhaseAction_GoesForwardOnly_ForTheActivePlayer()
    {
        var t = new TestGame([]);
        t.Do(1, new PhaseAction());
        Assert.Equal(TurnPhase.Draw, t.G.Phase);
        t.Do(1, new PhaseAction(TurnPhase.Combat));
        Assert.Equal(TurnPhase.Combat, t.G.Phase);

        Assert.Throws<GameRuleException>(() => t.Do(1, new PhaseAction(TurnPhase.Main1)));
        Assert.Throws<GameRuleException>(() => t.Do(1, new PhaseAction(TurnPhase.Combat)));
        Assert.Throws<GameRuleException>(() => t.Do(2, new PhaseAction(TurnPhase.End)));

        t.Do(1, new PhaseAction(TurnPhase.End));
        Assert.Throws<GameRuleException>(() => t.Do(1, new PhaseAction())); // past the end step is the next turn
    }

    [Fact]
    public void Playing_MovesThePhaseAlong()
    {
        var t = new TestGame(["Grizzly Bears", "Hill Giant"]);
        t.Do(1, new DrawAction());
        Assert.Equal(TurnPhase.Draw, t.G.Phase);

        t.Lands(t.A, "Forest", "Forest", "Mountain", "Mountain", "Mountain", "Mountain");
        t.Cast(t.A, "Grizzly Bears");
        Assert.Equal(TurnPhase.Main1, t.G.Phase);

        var bears = t.Card(t.A, "Grizzly Bears");
        bears.EnteredTurn = 0;
        t.Attack(bears, t.B);
        Assert.Equal(TurnPhase.Combat, t.G.Phase);
        t.CombatDamage();
        Assert.Equal(TurnPhase.Combat, t.G.Phase);

        // A creature after combat: the second main phase.
        t.Cast(t.A, "Hill Giant");
        Assert.Equal(TurnPhase.Main2, t.G.Phase);
    }

    [Fact]
    public void LandFromHand_IsAMainPhaseThing()
    {
        var t = new TestGame([]);
        var forest = t.ToHand(t.A, "Forest");
        t.Do(1, new MoveAction(forest.CardId, Zone.Battlefield, 1));
        Assert.Equal(TurnPhase.Main1, t.G.Phase);
    }

    [Fact]
    public void EndStep_NoSorcerySpeedCasts()
    {
        var t = new TestGame(["Grizzly Bears", "Giant Growth"]);
        t.Lands(t.A, "Forest", "Forest");
        t.Do(1, new PhaseAction(TurnPhase.End));
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Grizzly Bears"));
        var forest = t.ToHand(t.A, "Forest");
        Assert.Throws<GameRuleException>(() => t.Do(1, new CastAction(forest.CardId)));
        // An instant is fine.
        var growth = t.ToHand(t.A, "Giant Growth");
        CastAction.Check(t.G, 1, t.A, Zone.Hand, growth, 0);
    }

    [Fact]
    public void BlackMarket_TriggersAtTheFirstMainPhase()
    {
        var t = new TestGame(["Black Market"]);
        var market = t.Play(t.A, "Black Market");
        t.Do(1, new PhaseAction(TurnPhase.Draw));
        Assert.Null(t.MaybePendingFrom(market));
        t.Do(1, new PhaseAction(TurnPhase.Main1));
        Assert.NotNull(t.MaybePendingFrom(market));
    }

    [Fact]
    public void LegionWarboss_TriggersAtTheBeginningOfCombat_AndIsDroppedIfLeft()
    {
        var t = new TestGame(["Legion Warboss"]);
        var warboss = t.Play(t.A, "Legion Warboss");
        t.Do(1, new PhaseAction(TurnPhase.Main1));
        Assert.Null(t.MaybePendingFrom(warboss));
        t.Do(1, new PhaseAction(TurnPhase.Combat));
        Assert.NotNull(t.MaybePendingFrom(warboss));

        // Left waiting as the turn passes: dropped, like anything else from before the end step.
        var log = t.Do(1, new NextTurnAction());
        Assert.Null(t.MaybePendingFrom(warboss));
        Assert.Contains("|", log);
    }

    [Fact]
    public void EndStep_TriggersOnce_AndStaysWaitingIntoTheNextTurn()
    {
        var t = new TestGame(["Trostani Discordant"]);
        var trostani = t.Play(t.A, "Trostani Discordant");
        t.G.Pending.Clear(); // its enters trigger
        t.Do(1, new PhaseAction(TurnPhase.End));
        var waiting = t.PendingFrom(trostani);

        t.Do(1, new NextTurnAction());
        Assert.Equal(waiting, t.PendingFrom(trostani)); // not dropped, not triggered a second time
    }

    [Fact]
    public void NextTurn_WithoutAnEndStep_StillHasOne()
    {
        var t = new TestGame(["Trostani Discordant"]);
        var trostani = t.Play(t.A, "Trostani Discordant");
        t.G.Pending.Clear();
        t.Do(1, new NextTurnAction());
        Assert.NotNull(t.MaybePendingFrom(trostani));
    }

    [Fact]
    public void Kirri_ReturnsAPlantTreefolkOrLand_AtTheSecondMainPhase_EvenWithoutCombat()
    {
        var t = new TestGame(["Kirri, Talented Sprout", "Kirri, Talented Sprout", "Grizzly Bears"]);
        var kirri = t.Play(t.A, "Kirri, Talented Sprout");
        var forest = t.ToGraveyard(t.A, "Forest");
        var plant = t.ToGraveyard(t.A, "Kirri, Talented Sprout");
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");

        t.Do(1, new PhaseAction(TurnPhase.Combat));
        Assert.Null(t.MaybePendingFrom(kirri));
        t.Do(1, new PhaseAction(TurnPhase.Main2));
        var trigger = t.PendingFrom(kirri);
        Assert.True(trigger.Of.Supported);
        var options = Rules.Options(t.G, 1, trigger.Of.Choices[0], kirri).Select(o => o.Id).ToList();
        Assert.Contains(forest.CardId, options);
        Assert.Contains(plant.CardId, options);
        Assert.DoesNotContain(bears.CardId, options);

        t.Resolve(kirri, TestGame.Pick(forest));
        Assert.Equal(Zone.Hand, t.ZoneOf(forest));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(plant));
        // Once a turn, and not on another player's.
        t.Do(1, new PhaseAction(TurnPhase.End));
        Assert.Null(t.MaybePendingFrom(kirri));
        t.Do(1, new NextTurnAction());
        t.Do(2, new PhaseAction(TurnPhase.Main2));
        Assert.Null(t.MaybePendingFrom(kirri));
    }

    [Fact]
    public void SecondMainPhaseTrigger_AfterCombat_IsKeptWhenTheTurnIsPassedStraightAway()
    {
        var t = new TestGame(["Kirri, Talented Sprout"]);
        var kirri = t.Play(t.A, "Kirri, Talented Sprout");
        t.Do(1, new PhaseAction(TurnPhase.Combat));
        t.Do(1, new NextTurnAction());
        Assert.NotNull(t.MaybePendingFrom(kirri));

        // Seen in the second main phase and left waiting: dropped.
        t.G.Pending.Clear();
        t.Do(2, new NextTurnAction());
        t.Do(1, new PhaseAction(TurnPhase.Main2));
        Assert.NotNull(t.MaybePendingFrom(kirri));
        t.Do(1, new NextTurnAction());
        Assert.Null(t.MaybePendingFrom(kirri));
    }
}
