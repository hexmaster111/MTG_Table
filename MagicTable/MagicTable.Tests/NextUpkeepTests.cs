using MagicTable.API;
using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>"... at the beginning of the next turn's upkeep".</summary>
public class NextUpkeepTests
{
    /// <summary>A counters B's spell on A's turn; then the turn passes to B.</summary>
    private static (TestGame T, GameCard Denial, int A, int B) Denied()
    {
        var t = new TestGame(["Arcane Denial", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears"], ["Lightning Bolt", "Hill Giant", "Hill Giant", "Hill Giant"]);
        t.TurnOf(t.A.Seat);
        var bolt = t.CastSpell(t.B, "Lightning Bolt");
        var denial = t.CastSpell(t.A, "Arcane Denial");
        Assert.True(t.PendingFrom(denial).Of.Supported);
        var (a, b) = (t.A.Hand.Count, t.B.Hand.Count);
        t.Resolve(denial, TestGame.Pick(bolt));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bolt));
        Assert.Empty(t.G.Pending);
        Assert.Equal((a, b), (t.A.Hand.Count, t.B.Hand.Count));
        // Not at the end step.
        t.Do(t.A.Seat, new PhaseAction(TurnPhase.End));
        Assert.Empty(t.G.Pending);
        Assert.Equal(2, t.G.Delayed.Count);
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Empty(t.G.Delayed);
        Assert.Equal(2, t.G.Pending.Count);
        return (t, denial, t.A.Hand.Count, t.B.Hand.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ArcaneDenial_BothDraw_AtTheNextUpkeep(int n)
    {
        var (t, _, a, b) = Denied();
        t.Resolve(t.PendingFor(t.A));
        Assert.Equal((a + 1, b), (t.A.Hand.Count, t.B.Hand.Count));
        t.Resolve(t.PendingFor(t.B), [n]);
        Assert.Equal((a + 1, b + n), (t.A.Hand.Count, t.B.Hand.Count));
        // Only that once.
        t.Do(t.B.Seat, new NextTurnAction());
        Assert.Empty(t.G.Pending);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ArcaneDenial_TheCounteredSpellsController_MayDrawNone(bool skip)
    {
        var (t, _, a, b) = Denied();
        var theirs = t.PendingFor(t.B);
        Assert.True(theirs.Of.Optional);
        Assert.False(t.PendingFor(t.A).Of.Optional);
        if (skip) t.Skip(theirs);
        else t.Resolve(theirs, [[]]);
        Assert.Equal((a, b), (t.A.Hand.Count, t.B.Hand.Count));
    }

    [Fact]
    public void ArcaneDenial_OfAPlayerWhoIsOut_NothingWaits()
    {
        var t = new TestGame(["Arcane Denial"], ["Lightning Bolt"], ["Hill Giant"]);
        t.TurnOf(t.A.Seat);
        var bolt = t.CastSpell(t.B, "Lightning Bolt");
        t.Resolve(t.CastSpell(t.A, "Arcane Denial"), TestGame.Pick(bolt));
        t.B.Lost = true;
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Equal(t.A.Seat, Assert.Single(t.G.Pending).Seat);
    }

    [Fact]
    public void CarrierPigeons_DrawsAtTheNextUpkeep()
    {
        var t = new TestGame(["Carrier Pigeons", "Grizzly Bears", "Grizzly Bears"], ["Hill Giant", "Hill Giant"]);
        t.TurnOf(t.A.Seat);
        var pigeons = t.Play(t.A, "Carrier Pigeons");
        t.Resolve(pigeons);
        var hand = t.A.Hand.Count;
        t.Do(t.A.Seat, new NextTurnAction());
        t.Resolve(pigeons);
        Assert.Equal(hand + 1, t.A.Hand.Count);
    }

    /// <summary>Sapphire Charm's first mode.</summary>
    [Fact]
    public void TheTargetPlayerDraws()
    {
        var t = new TestGame(["Grizzly Bears"], ["Hill Giant", "Hill Giant"]);
        t.TurnOf(t.A.Seat);
        var info = GameApi.InfoFrom(TestCards.Cards["Lightning Bolt"] with { Name = "Test Card", Text = "Target player draws a card at the beginning of the next turn's upkeep." });
        Rules.Custom(t.G, t.A.Seat, t.Play(t.A, "Grizzly Bears"), info.Abilities.Single() with { Kind = AbilityKind.Triggered });
        t.Resolve(t.PendingFor(t.A), TestGame.PlayerChoice(t.B));
        t.Do(t.A.Seat, new NextTurnAction());
        var hand = t.B.Hand.Count;
        t.Resolve(t.PendingFor(t.B));
        Assert.Equal(hand + 1, t.B.Hand.Count);
    }
}
