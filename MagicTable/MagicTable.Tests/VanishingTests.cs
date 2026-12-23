namespace MagicTable.Tests;

/// <summary>Vanishing and fading: counters that run out, one each upkeep.</summary>
public class VanishingTests
{
    private static void Upkeep(TestGame t) => Rules.TurnEvent(t.G, TriggerEvent.Upkeep, t.G.ActiveSeat);

    /// <summary>Deep Forest Hermit, with its Squirrels made.</summary>
    private static GameCard Hermit(TestGame t)
    {
        var hermit = t.Play(t.A, "Deep Forest Hermit");
        t.Resolve(hermit);
        return hermit;
    }

    [Fact]
    public void Vanishing_CountsDownThenSacrifices()
    {
        var t = new TestGame(["Deep Forest Hermit"]);
        var hermit = Hermit(t);
        Assert.Equal(3, hermit.Counters["time"]);
        Assert.Equal(4, t.A.Battlefield.Count(c => c.IsToken));
        for (var left = 2; left >= 0; left--)
        {
            Upkeep(t);
            t.Resolve(hermit);
            Assert.Equal(left, hermit.Counters.GetValueOrDefault("time"));
            Assert.Equal(Zone.Battlefield, t.ZoneOf(hermit));
        }
        t.Resolve(hermit); // "When the last is removed, sacrifice it."
        Assert.Equal(Zone.Graveyard, t.ZoneOf(hermit));
        Assert.Equal(4, t.A.Battlefield.Count(c => c.IsToken));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void Vanishing_OnlyOnItsControllersUpkeep()
    {
        var t = new TestGame(["Deep Forest Hermit"]);
        Hermit(t);
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, t.B.Seat);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void Vanishing_LastCounterRemovedAnotherWay_SacrificesIt()
    {
        var t = new TestGame(["Deep Forest Hermit"]);
        var hermit = Hermit(t);
        t.Do(t.A.Seat, new CounterAction(hermit.CardId, "time", -2));
        Assert.Empty(t.G.Pending);
        t.Do(t.A.Seat, new CounterAction(hermit.CardId, "time", -1));
        t.Resolve(hermit);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(hermit));
    }

    /// <summary>Vanishing without a number, and no counters: nothing to remove, so it stays.</summary>
    [Fact]
    public void Vanishing_WithoutCounters_DoesNothing()
    {
        var t = new TestGame(["Tidewalker"]);
        var walker = t.Play(t.A, "Tidewalker");
        t.G.Pending.Clear();
        walker.Counters.Clear();
        Upkeep(t);
        Assert.Empty(t.G.Pending);
        walker.Counters["time"] = 1;
        Upkeep(t);
        t.Resolve(walker);
        t.Resolve(walker);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(walker));
    }

    [Fact]
    public void Fading_IsSacrificedWhenNoneIsLeftToRemove()
    {
        var t = new TestGame(["Blastoderm"]);
        var beast = t.Play(t.A, "Blastoderm");
        Assert.Equal(3, beast.Counters["fade"]);
        for (var i = 0; i < 3; i++) { Upkeep(t); t.Resolve(beast); }
        Assert.False(beast.Counters.ContainsKey("fade"));
        Assert.Empty(t.G.Pending);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(beast));
        Upkeep(t);
        Assert.Contains("sacrificed", t.Resolve(beast));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(beast));
    }

    [Fact]
    public void Fading_CountersSpentAsACost_DontSacrificeItYet()
    {
        var t = new TestGame(["Parallax Wave"], ["Grizzly Bears"]);
        var wave = t.Play(t.A, "Parallax Wave");
        var bears = t.Play(t.B, "Grizzly Bears");
        wave.Counters["fade"] = 1;
        t.Activate(wave, "Remove a fade counter", TestGame.Pick(bears));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
        Assert.Equal(0, wave.Counters.GetValueOrDefault("fade"));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(wave));
        Upkeep(t);
        t.Resolve(t.G.Pending.Single(p => p.Of.Effects is [CountdownEffect]));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(wave));
    }

    [Fact]
    public void LastCounterRemoved_IsATriggerForOtherKindsToo()
    {
        var mine = TestGame.Info("Orcish Mine").Abilities.Single(a => a.Trigger?.Event == TriggerEvent.LastCounterRemoved);
        Assert.Equal("ore", mine.Trigger!.CounterKind);
    }
}
