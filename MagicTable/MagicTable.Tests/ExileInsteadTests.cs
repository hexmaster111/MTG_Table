namespace MagicTable.Tests;

/// <summary>"If ... would die this turn, exile it instead", and Cosmic Intervention's return at the next end step.</summary>
public class ExileInsteadTests
{
    private static void Intervene(TestGame t)
    {
        t.G.Phase = TurnPhase.Main1;
        var spell = t.CastSpell(t.A, "Cosmic Intervention");
        Assert.True(t.PendingFrom(spell).Of.Supported);
        t.Resolve(spell);
    }

    [Fact]
    public void CosmicIntervention_YourPermanentsAreExiled_AndReturnTogetherAtTheEndStep()
    {
        var t = new TestGame(["Cosmic Intervention", "Wrath of God", "Grizzly Bears", "Blood Artist"], ["Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var artist = t.Play(t.A, "Blood Artist");
        var giant = t.Play(t.B, "Hill Giant");
        Intervene(t);
        var wrath = t.CastSpell(t.A, "Wrath of God");
        t.Resolve(wrath);
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
        Assert.Equal(Zone.Exile, t.ZoneOf(artist));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant)); // not yours
        Assert.Equal(Zone.Graveyard, t.ZoneOf(wrath)); // not from the battlefield

        Rules.ToPhase(t.G, TurnPhase.End);
        var back = Assert.Single(t.G.Pending, p => p.Name == "Cosmic Intervention");
        t.Resolve(back);
        Assert.Contains(bears, t.A.Battlefield);
        Assert.Contains(artist, t.A.Battlefield);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
    }

    [Fact]
    public void CosmicIntervention_ExiledIsNotDying()
    {
        var t = new TestGame(["Cosmic Intervention", "Blood Artist", "Grizzly Bears"]);
        t.Play(t.A, "Blood Artist");
        Intervene(t);
        // Also what comes onto the battlefield after it.
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Do(t.A.Seat, new MoveAction(bears.CardId, Zone.Graveyard));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void CosmicIntervention_AnythingYouControl_ToItsOwner()
    {
        var t = new TestGame(["Cosmic Intervention", "Forest"], ["Hill Giant"]);
        var forest = t.Play(t.A, "Forest");
        var giant = t.Play(t.B, "Hill Giant");
        t.Do(t.A.Seat, new MoveAction(giant.CardId, Zone.Battlefield, t.A.Seat)); // stolen
        Intervene(t);
        t.Do(t.A.Seat, new MoveAction(forest.CardId, Zone.Graveyard));
        t.Do(t.A.Seat, new MoveAction(giant.CardId, Zone.Graveyard));
        Assert.Equal(Zone.Exile, t.ZoneOf(forest));
        Assert.Equal(Zone.Exile, t.ZoneOf(giant));
        Rules.ToPhase(t.G, TurnPhase.End);
        t.Resolve(t.G.Pending.Single());
        Assert.Contains(forest, t.A.Battlefield);
        Assert.Contains(giant, t.B.Battlefield);
    }

    [Fact]
    public void CosmicIntervention_OnlyThisTurn()
    {
        var t = new TestGame(["Cosmic Intervention", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        Intervene(t);
        t.TurnOf(t.B.Seat);
        t.Do(t.A.Seat, new MoveAction(bears.CardId, Zone.Graveyard));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
    }

    [Fact]
    public void CosmicIntervention_ACounteredCreatureSpellGoesToTheGraveyard()
    {
        var t = new TestGame(["Cosmic Intervention", "Grizzly Bears"], ["Counterspell"]);
        Intervene(t);
        t.AllLands(t.A);
        t.Cast(t.A, "Grizzly Bears");
        var bears = t.A.Battlefield.Single(c => c.Id.Name == "Grizzly Bears");
        t.Resolve(t.CastSpell(t.B, "Counterspell"), TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Empty(t.G.Delayed);
    }

    [Theory]
    [InlineData("Flaying Tendrils", Zone.Exile)]
    [InlineData("Malicious Eclipse", Zone.Graveyard)] // only what an opponent controls
    public void CreaturesThatWouldDieThisTurn_AreExiledForGood(string sweeper, Zone yours)
    {
        var t = new TestGame([sweeper, "Grizzly Bears"], ["Grizzly Bears", "Hill Giant"]);
        var mine = t.Play(t.A, "Grizzly Bears");
        var theirs = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        var spell = t.CastSpell(t.A, sweeper);
        Assert.True(t.PendingFrom(spell).Of.Supported);
        t.Resolve(spell);
        Assert.Equal(yours, t.ZoneOf(mine));
        Assert.Equal(Zone.Exile, t.ZoneOf(theirs));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(giant));
        Assert.Empty(t.G.Delayed);
    }
}
