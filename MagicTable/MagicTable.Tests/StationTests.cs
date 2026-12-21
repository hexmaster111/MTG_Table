using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Station: tapping creatures puts charge counters on a Spacecraft or Planet, which does more the more it has.</summary>
public class StationTests
{
    private const string Guideline = "Infinite Guideline Station", Evendo = "Evendo, Waking Haven", Elevator = "The Eternity Elevator",
        Frigate = "Lumen-Class Frigate", Sawship = "Galvanizing Sawship", Hearthhull = "Hearthhull, the Worldseed",
        Sarcophagus = "Sarcophagus, Ship of the Dead", Warden = "Tapestry Warden", Broodship = "Exploration Broodship";

    private static int Charge(GameCard c) => c.Counters.GetValueOrDefault("charge");

    private static GameCard PlayCharged(TestGame t, string name, int charge)
    {
        var c = t.Play(t.A, name);
        t.G.Pending.Clear();
        t.Do(1, new CounterAction(c.CardId, "charge", charge));
        return c;
    }

    [Fact]
    public void TapsACreature_ForItsPowerInChargeCounters()
    {
        var t = new TestGame([Frigate, "Hill Giant", "Grizzly Bears"]);
        var ship = t.Play(t.A, Frigate);
        var giant = t.Play(t.A, "Hill Giant");
        giant.EnteredTurn = t.G.Turn; // summoning sick: it can still station
        t.Activate(ship, "Station", TestGame.Pick(giant));
        Assert.True(giant.Tapped);
        Assert.False(ship.Tapped);
        Assert.Equal(3, Charge(ship));
        // Tapped already.
        Assert.Throws<GameRuleException>(() => t.Activate(ship, "Station", TestGame.Pick(giant)));
    }

    [Fact]
    public void OnlyAsASorcery()
    {
        var t = new TestGame([Frigate, "Hill Giant"]);
        var ship = t.Play(t.A, Frigate);
        var giant = t.Play(t.A, "Hill Giant");
        t.TurnOf(2);
        Assert.Throws<GameRuleException>(() => t.Activate(ship, "Station", TestGame.Pick(giant)));
    }

    [Fact]
    public void EachNumber_WorksFromThatManyCounters()
    {
        var t = new TestGame([Frigate, "Grizzly Bears"]);
        var ship = PlayCharged(t, Frigate, 1);
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.Equal(2, t.Power(bears));
        t.Activate(ship, "Station", TestGame.Pick(bears)); // 3: "2+ | Other creatures you control get +1/+1."
        Assert.Equal(3, t.Power(bears));
        Assert.False(Rules.IsCreature(ship));
        Assert.False(Rules.HasKeyword(t.G, ship, "flying"));

        t.Do(1, new CounterAction(ship.CardId, "charge", 9)); // 12
        Assert.True(Rules.IsCreature(ship));
        Assert.True(Rules.HasKeyword(t.G, ship, "flying"));
        Assert.True(Rules.HasKeyword(t.G, ship, "lifelink"));
        Assert.Equal((3, 5), (t.Power(ship), t.Toughness(ship)));

        t.Do(1, new CounterAction(ship.CardId, "charge", -1));
        Assert.False(Rules.IsCreature(ship));
        Assert.False(Rules.HasKeyword(t.G, ship, "flying"));
    }

    [Fact]
    public void AStationedSpacecraft_IsSummoningSick_UnlessItHasHaste()
    {
        var t = new TestGame([Sawship, Frigate]);
        var (sawship, frigate) = (PlayCharged(t, Sawship, 3), PlayCharged(t, Frigate, 12));
        sawship.EnteredTurn = frigate.EnteredTurn = t.G.Turn;
        Assert.False(Rules.Sick(t.G, t.A, sawship)); // "3+ | Flying, haste"
        Assert.True(Rules.Sick(t.G, t.A, frigate));
    }

    [Fact]
    public void InfiniteGuidelineStation_CountsMulticoloredPermanents()
    {
        var t = new TestGame([Guideline, Hearthhull, "Grizzly Bears"]);
        t.Play(t.A, Hearthhull);
        t.Play(t.A, "Grizzly Bears");
        var station = t.Play(t.A, Guideline);
        Assert.All(Rules.Abilities(station), a => Assert.True(a.Supported));
        t.Resolve(station);
        Assert.Equal(2, t.Tokens(t.A)); // itself and Hearthhull
        Assert.All(t.A.Battlefield.Where(c => c.IsToken), c => Assert.True(c.Tapped));

        t.Do(1, new CounterAction(station.CardId, "charge", 12));
        var hand = t.A.Hand.Count;
        t.Attack(station, t.B);
        t.Resolve(station);
        Assert.Equal(hand + 2, t.A.Hand.Count);
        Assert.Equal(7, t.Power(station));
    }

    [Fact]
    public void Hearthhull_ActivatedAndTriggeredAbilities_WaitForTheirNumbers()
    {
        var t = new TestGame([Hearthhull]);
        t.Lands(t.A, "Forest", "Forest", "Mountain");
        var ship = t.Play(t.A, Hearthhull);
        Assert.DoesNotContain(Rules.Abilities(ship), a => a.Text.StartsWith("{1}"));
        t.Do(1, new CounterAction(ship.CardId, "charge", 2));
        var hand = t.A.Hand.Count;
        t.Activate(ship, "{1}, {T}", TestGame.Pick(t.A.Battlefield.First(c => c.Id.Name == "Mountain")));
        Assert.Equal(hand + 2, t.A.Hand.Count);
        Assert.Empty(t.G.Pending); // "Whenever you sacrifice a land" needs 8
    }

    [Fact]
    public void Evendo_ManaForEachCreature_OnceStationed()
    {
        var t = new TestGame([Evendo, "Grizzly Bears", "Hill Giant"]);
        t.Lands(t.A, "Forest");
        t.Play(t.A, "Grizzly Bears");
        t.Play(t.A, "Hill Giant");
        var planet = PlayCharged(t, Evendo, 11);
        planet.Tapped = false;
        Assert.Equal("G", planet.Info.Produces);
        Assert.DoesNotContain(Rules.Abilities(planet), a => a.Text.StartsWith("{G}"));
        t.Do(1, new CounterAction(planet.CardId, "charge", 1));
        t.Activate(planet, "{G}, {T}");
        Assert.Equal("GG", t.A.Pool);
        Assert.True(planet.Tapped);
        Assert.False(Rules.IsCreature(planet)); // a Planet never is
    }

    [Fact]
    public void EternityElevator_ManaOfOneColor()
    {
        var t = new TestGame([Elevator]);
        var elevator = PlayCharged(t, Elevator, 20);
        Assert.Equal(("C", "CCC"), (elevator.Info.Produces, elevator.Info.ManaUnits));
        t.Activate(elevator, "{T}: Add X", [4]); // red
        Assert.Equal(new string('R', 20), t.A.Pool);
        Assert.False(Rules.IsCreature(elevator)); // no power and toughness
    }

    [Fact]
    public void Sarcophagus_ChargesFromDeaths_UntilItIsACreature_AndDiesAsOne()
    {
        var t = new TestGame([Sarcophagus, Frigate, "Grizzly Bears", "Hill Giant"]);
        var ship = t.Play(t.A, Sarcophagus);
        t.MoveTo(t.A, t.Play(t.A, "Grizzly Bears"), Zone.Graveyard);
        t.Resolve(ship);
        Assert.Equal(1, Charge(ship));

        // A stationed Spacecraft dying is a creature dying; one that isn't stationed doesn't.
        var frigate = PlayCharged(t, Frigate, 12);
        t.MoveTo(t.A, frigate, Zone.Graveyard);
        t.Resolve(ship);
        Assert.Equal(2, Charge(ship));
        Assert.False(Rules.IsCreature(frigate));

        t.Do(1, new CounterAction(ship.CardId, "charge", 8));
        t.MoveTo(t.A, t.Play(t.A, "Hill Giant"), Zone.Graveyard);
        if (t.G.Pending.Count > 0) t.Resolve(ship);
        Assert.Equal(10, Charge(ship));
    }

    [Fact]
    public void TapestryWarden_StationsWithToughness()
    {
        var t = new TestGame([Frigate, Warden]);
        var ship = t.Play(t.A, Frigate);
        var warden = t.Play(t.A, Warden);
        Assert.True(t.Toughness(warden) > t.Power(warden));
        var expected = t.Toughness(warden);
        t.Activate(ship, "Station", TestGame.Pick(warden));
        Assert.Equal(expected, Charge(ship));
    }

    [Fact]
    public void ExplorationBroodship_ExtraLand_FromThreeCounters()
    {
        var t = new TestGame([Broodship]);
        var ship = PlayCharged(t, Broodship, 2);
        Assert.Empty(Rules.StaticsOf<ExtraLandEffect>(t.A));
        t.Do(1, new CounterAction(ship.CardId, "charge", 1));
        Assert.Single(Rules.StaticsOf<ExtraLandEffect>(t.A));
    }

    [Theory]
    [InlineData(Frigate, 12)]
    [InlineData(Guideline, 12)]
    [InlineData(Sawship, 3)]
    [InlineData(Elevator, 0)]
    [InlineData(Evendo, 0)]
    public void BecomesACreatureAt(string card, int n) => Assert.Equal(n, TestGame.Info(card).StationCreature);
}
