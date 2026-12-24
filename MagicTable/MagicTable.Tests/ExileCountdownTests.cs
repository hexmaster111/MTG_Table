namespace MagicTable.Tests;

/// <summary>Cards that exile themselves with counters on them, and what happens as those run out.</summary>
public class ExileCountdownTests
{
    private static void Upkeep(TestGame t, GamePlayer p) => Rules.TurnEvent(t.G, TriggerEvent.Upkeep, p.Seat);

    private static GameCard Eve(TestGame t)
    {
        var eve = t.CastSpell(t.A, "All Hallow's Eve");
        t.Resolve(eve);
        return eve;
    }

    private static void Bury(TestGame t, GameCard c) => t.Do(c.Owner, new MoveAction(c.CardId, Zone.Graveyard));

    [Fact]
    public void AllHallowsEve_ReturnsEveryonesCreaturesWhenTheLastCounterGoes()
    {
        var t = new TestGame(["All Hallow's Eve", "Wild Mongrel", "Inspiring Refrain"], ["Willbender"]);
        var (mine, sorcery, theirs) = (t.Card(t.A, "Wild Mongrel"), t.Card(t.A, "Inspiring Refrain"), t.Card(t.B, "Willbender"));
        foreach (var c in new[] { mine, sorcery, theirs }) Bury(t, c);
        var eve = Eve(t);
        Assert.Equal(Zone.Exile, t.ZoneOf(eve));
        Assert.Equal(2, eve.Counters["scream"]);

        Upkeep(t, t.B); // not its owner's
        Assert.Empty(t.G.Pending);

        Upkeep(t, t.A);
        t.Resolve(eve);
        Assert.Equal(1, eve.Counters["scream"]);
        Assert.Equal(Zone.Exile, t.ZoneOf(eve));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(mine));

        Upkeep(t, t.A);
        t.Resolve(eve);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(eve));
        Assert.Empty(eve.Counters);
        Assert.Contains(mine, t.A.Battlefield);
        Assert.Contains(theirs, t.B.Battlefield);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(sorcery));

        Upkeep(t, t.A); // over
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void AllHallowsEve_GoneFromExile_DoesNothing()
    {
        var t = new TestGame(["All Hallow's Eve", "Wild Mongrel"]);
        var mine = t.Card(t.A, "Wild Mongrel");
        Bury(t, mine);
        var eve = Eve(t);
        Upkeep(t, t.A);
        t.Do(t.A.Seat, new MoveAction(eve.CardId, Zone.Hand)); // with the trigger waiting
        Assert.Empty(eve.Counters);
        t.Resolve(eve);
        Assert.Equal(Zone.Hand, t.ZoneOf(eve));
        // Exiled some other way, without counters: no trigger.
        t.Do(t.A.Seat, new MoveAction(eve.CardId, Zone.Exile));
        Upkeep(t, t.A);
        Assert.Empty(t.G.Pending);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(mine));
    }

    /// <summary>With suspend, the time counters suspend it again.</summary>
    [Fact]
    public void InspiringRefrain_SuspendsItselfAgain()
    {
        var t = new TestGame(["Inspiring Refrain"]);
        var refrain = t.CastSpell(t.A, "Inspiring Refrain");
        t.Resolve(refrain);
        for (var round = 0; round < 2; round++)
        {
            Assert.Equal(Zone.Exile, t.ZoneOf(refrain));
            Assert.Equal(3, refrain.Counters["time"]);
            for (var i = 0; i < 3; i++) Rules.SuspendUpkeep(t.G, t.A.Seat);
            t.Resolve(refrain); // cast for free
            t.Resolve(refrain); // the spell
        }
        Assert.Equal(3, refrain.Counters["time"]);
    }

    [Fact]
    public void RoarOfReclamation_EachPlayerGetsTheirOwnArtifacts()
    {
        var t = new TestGame(["Roar of Reclamation", "Sol Ring", "Wild Mongrel"], ["Sol Ring"]);
        var (mine, creature, theirs) = (t.Card(t.A, "Sol Ring"), t.Card(t.A, "Wild Mongrel"), t.Card(t.B, "Sol Ring"));
        foreach (var c in new[] { mine, creature, theirs }) Bury(t, c);
        t.Resolve(t.CastSpell(t.A, "Roar of Reclamation"));
        Assert.Contains(mine, t.A.Battlefield);
        Assert.Contains(theirs, t.B.Battlefield);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(creature));
    }
}
