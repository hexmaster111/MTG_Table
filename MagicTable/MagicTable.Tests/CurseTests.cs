namespace MagicTable.Tests;

/// <summary>Curses set off by attacks on the enchanted player: per creature (Predation, Forsaken), per attacking
/// player done by that player (Shallow Graves, Inertia), and done by the curse's controller and the attacker (Disturbance).</summary>
public class CurseTests
{
    private static (TestGame T, GameCard Bears, GameCard Curse) Cursed(string curse, bool threePlayers = false)
    {
        var t = threePlayers ? new TestGame(["Grizzly Bears"], [curse], []) : new TestGame(["Grizzly Bears"], [curse]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var c = t.Play(t.B, curse);
        c.EnchantedSeat = threePlayers ? t.C.Seat : t.A.Seat; // B cursed A (or C)
        t.G.Pending.Clear(); // its "Enchant player" pick: set above
        return (t, bears, c);
    }

    [Fact]
    public void CurseOfPredation_EachCreatureAttackingTheCursedPlayer()
    {
        var t = new TestGame(["Grizzly Bears"], ["Curse of Predation"], []);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Play(t.B, "Curse of Predation").EnchantedSeat = t.C.Seat;
        t.G.Pending.Clear();
        t.Attack(bears, t.B);
        Assert.Empty(t.G.Pending);
        t.Do(t.A.Seat, new PlaceAction(bears.CardId, 0.3, 0.6)); // back off the front line
        t.Attack(bears, t.C);
        t.Resolve(t.PendingFor(t.B));
        Assert.Equal(1, bears.Counters.GetValueOrDefault("+1/+1"));
    }

    [Fact]
    public void CurseOfTheForsaken_AttackersControllerGainsLife()
    {
        var (t, bears, curse) = Cursed("Curse of the Forsaken", threePlayers: true);
        t.Attack(bears, t.C);
        t.Resolve(t.PendingFrom(curse));
        Assert.Equal(21, t.A.Life);
    }

    [Fact]
    public void CurseOfShallowGraves_TheAttackingPlayerMakesTheZombie()
    {
        var (t, bears, curse) = Cursed("Curse of Shallow Graves", threePlayers: true);
        t.Attack(bears, t.C);
        var p = t.PendingFrom(curse);
        Assert.Equal(t.A.Seat, p.Seat);
        t.Resolve(p);
        Assert.Equal(1, t.Tokens(t.A));
        Assert.True(t.A.Battlefield.Single(c => c.IsToken).Tapped);
    }

    [Fact]
    public void CurseOfShallowGraves_OncePerAttackingPlayer()
    {
        var t = new TestGame(["Grizzly Bears", "Grizzly Bears"], ["Curse of Shallow Graves"], []);
        var one = t.Play(t.A, t.Unused(t.A, "Grizzly Bears"));
        var two = t.Play(t.A, t.Unused(t.A, "Grizzly Bears"));
        t.Play(t.B, "Curse of Shallow Graves").EnchantedSeat = t.C.Seat;
        t.G.Pending.Clear();
        t.Attack(one, t.C);
        t.Do(t.A.Seat, new PlaceAction(two.CardId, 0.6, 0.05, AttackTarget: t.C.Seat));
        Assert.Single(t.G.Pending);
    }

    [Fact]
    public void CurseOfInertia_TapsOrUntapsWhatTheAttackerPicks()
    {
        var (t, bears, curse) = Cursed("Curse of Inertia", threePlayers: true);
        var forest = t.Play(t.B, "Forest");
        t.Attack(bears, t.C);
        t.Resolve(t.PendingFrom(curse), TestGame.Pick(forest));
        Assert.True(forest.Tapped);
    }

    [Fact]
    public void CurseOfDisturbance_CursesControllerAndTheAttackerEachGetAZombie()
    {
        var (t, bears, curse) = Cursed("Curse of Disturbance", threePlayers: true);
        t.Attack(bears, t.C);
        var p = t.PendingFrom(curse);
        Assert.Equal(t.B.Seat, p.Seat);
        t.Resolve(p);
        Assert.Equal(1, t.Tokens(t.B));
        Assert.Equal(1, t.Tokens(t.A));
    }
}
