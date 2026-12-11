namespace MagicTable.Tests;

/// <summary>Removal and blinks: destroy, exile (for good, until it leaves, until the end step), to the library.</summary>
public class RemovalTests
{
    [Fact]
    public void Terror_DestroysTarget()
    {
        var t = new TestGame(["Terror"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Terror"), TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
    }

    [Fact]
    public void SwordsToPlowshares_ExilesAndItsControllerGainsItsPower()
    {
        var t = new TestGame(["Swords to Plowshares"], ["Hill Giant"]);
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Swords to Plowshares"), TestGame.Pick(giant));
        Assert.Equal(Zone.Exile, t.ZoneOf(giant));
        Assert.Equal(23, t.B.Life);
        Assert.Equal(20, t.A.Life);
    }

    [Fact]
    public void Condemn_PutsAttackerOnTheBottom_AndItsControllerGainsItsToughness()
    {
        var t = new TestGame(["Condemn"], ["Serra Angel"]);
        var angel = t.Play(t.B, "Serra Angel");
        t.TurnOf(2);
        t.Attack(angel, t.A);
        t.Resolve(t.CastSpell(t.A, "Condemn"), TestGame.Pick(angel));
        Assert.Equal(Zone.Library, t.ZoneOf(angel));
        Assert.Same(angel, t.B.Library.Last());
        Assert.Equal(24, t.B.Life);
    }

    [Fact]
    public void Condemn_OnlyTargetsAttackers()
    {
        var t = new TestGame(["Condemn"], ["Serra Angel"]);
        var angel = t.Play(t.B, "Serra Angel");
        var spell = t.PendingFrom(t.CastSpell(t.A, "Condemn"));
        Assert.Throws<GameRuleException>(() => t.Resolve(spell, TestGame.Pick(angel)));
    }

    [Fact]
    public void OblivionRing_ExilesThenReturnsWhenItLeaves()
    {
        var t = new TestGame(["Oblivion Ring"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var ring = t.Play(t.A, "Oblivion Ring");
        t.Resolve(ring, TestGame.Pick(bears));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));

        t.MoveTo(t.A, ring, Zone.Graveyard);
        t.Resolve(ring);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Same(t.B, t.ControllerOf(bears));
    }

    [Fact]
    public void ConclaveTribunal_ReturnsTheMomentItLeaves()
    {
        var t = new TestGame(["Conclave Tribunal"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var tribunal = t.Play(t.A, "Conclave Tribunal");
        t.Resolve(tribunal, TestGame.Pick(bears));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));

        t.MoveTo(t.A, tribunal, Zone.Graveyard);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void ConclaveTribunal_LeavingBeforeItResolves_ExilesNothing()
    {
        var t = new TestGame(["Conclave Tribunal"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var tribunal = t.Play(t.A, "Conclave Tribunal");
        var trigger = t.PendingFrom(tribunal);
        t.MoveTo(t.A, tribunal, Zone.Graveyard);
        t.Resolve(trigger, TestGame.Pick(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
    }

    [Fact]
    public void MomentaryBlink_ReturnsItAtOnce()
    {
        var t = new TestGame(["Momentary Blink", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Momentary Blink"), TestGame.Pick(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
    }

    [Fact]
    public void MistmeadowWitch_ReturnsAtTheNextEndStep()
    {
        var t = new TestGame(["Mistmeadow Witch"], ["Grizzly Bears"]);
        t.AllLands(t.A);
        var bears = t.Play(t.B, "Grizzly Bears");
        var witch = t.Play(t.A, "Mistmeadow Witch");
        t.Activate(witch, "{2}{W}{U}", TestGame.Pick(bears));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));

        t.Do(1, new NextTurnAction());
        var back = Assert.Single(t.G.Pending);
        t.Resolve(back);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Same(t.B, t.ControllerOf(bears));
    }

    [Fact]
    public void PathToExile_ItsControllerMaySearchForATappedBasic()
    {
        var t = new TestGame(["Path to Exile"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Path to Exile"), TestGame.Pick(bears));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));

        var search = t.PendingFor(t.B);
        Assert.True(search.Of.Optional);
        var forest = t.B.Library.First(c => c.Id.Name == "Forest");
        t.Resolve(search, TestGame.Pick(forest));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(forest));
        Assert.True(forest.Tapped);
    }

    [Fact]
    public void GolgariThug_PutsACreatureFromTheGraveyardOnTop()
    {
        var t = new TestGame(["Golgari Thug", "Grizzly Bears"]);
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var thug = t.Play(t.A, "Golgari Thug");
        t.MoveTo(t.A, thug, Zone.Graveyard);
        t.Resolve(thug, TestGame.Pick(bears));
        Assert.Same(bears, t.A.Library.First());
    }
}
