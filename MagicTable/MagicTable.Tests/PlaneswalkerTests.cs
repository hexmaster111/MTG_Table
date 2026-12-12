namespace MagicTable.Tests;

/// <summary>Planeswalkers: attacked instead of their controller, combat and other damage taking loyalty off, and going
/// to the graveyard with no loyalty left.</summary>
public class PlaneswalkerTests
{
    private static void AttackWalker(TestGame t, GameCard attacker, GameCard walker) =>
        t.Do(t.ControllerOf(attacker).Seat, new PlaceAction(attacker.CardId, 0.3, 0.05, AttackWalker: walker.CardId));

    private static int Loyalty(GameCard c) => c.Counters.GetValueOrDefault("loyalty");

    [Fact]
    public void Unblocked_DamageComesOffLoyaltyNotLife()
    {
        var t = new TestGame(["Grizzly Bears"], ["Jace Beleren"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var jace = t.Play(t.B, "Jace Beleren");
        t.TurnOf(t.A.Seat);
        AttackWalker(t, bears, jace);
        Assert.Equal(t.B.Seat, bears.AttackTarget); // the defending player is the walker's controller
        Assert.Equal(jace.CardId, bears.AttackWalker);

        var plan = Combat.Plan(t.G)!;
        Assert.Equal(2, plan.WalkerDamage[jace.CardId]);
        Assert.Empty(plan.PlayerDamage);
        t.CombatDamage();

        Assert.Equal(1, Loyalty(jace));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(jace));
        Assert.Equal(20, t.B.Life);
    }

    [Fact]
    public void EnoughDamage_PutsItInTheGraveyard()
    {
        var t = new TestGame(["Hill Giant"], ["Jace Beleren"]);
        var giant = t.Play(t.A, "Hill Giant");
        var jace = t.Play(t.B, "Jace Beleren");
        t.TurnOf(t.A.Seat);
        AttackWalker(t, giant, jace);
        Assert.Contains(jace.CardId, Combat.Plan(t.G)!.Dies);
        t.CombatDamage();

        Assert.Equal(Zone.Graveyard, t.ZoneOf(jace));
        Assert.Equal(20, t.B.Life);
    }

    [Fact]
    public void Blocked_TheWalkerTakesNothing()
    {
        var t = new TestGame(["Grizzly Bears"], ["Jace Beleren", "Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var jace = t.Play(t.B, "Jace Beleren");
        var giant = t.Play(t.B, "Hill Giant");
        t.TurnOf(t.A.Seat);
        AttackWalker(t, bears, jace);
        t.Block(giant, bears);
        t.CombatDamage();

        Assert.Equal(3, Loyalty(jace));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
    }

    [Fact]
    public void PickingThePlayer_StopsAttackingTheWalker()
    {
        var t = new TestGame(["Grizzly Bears"], ["Jace Beleren"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var jace = t.Play(t.B, "Jace Beleren");
        t.TurnOf(t.A.Seat);
        AttackWalker(t, bears, jace);
        t.Attack(bears, t.B);
        Assert.Null(bears.AttackWalker);
        t.CombatDamage();

        Assert.Equal(3, Loyalty(jace));
        Assert.Equal(18, t.B.Life);
    }

    [Fact]
    public void WalkerGone_TheAttackerDealsNoDamage()
    {
        var t = new TestGame(["Grizzly Bears"], ["Jace Beleren"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var jace = t.Play(t.B, "Jace Beleren");
        t.TurnOf(t.A.Seat);
        AttackWalker(t, bears, jace);
        t.MoveTo(t.B, jace, Zone.Graveyard);
        Assert.True(Combat.Plan(t.G)!.Attacks.Single().WalkerGone);
        t.CombatDamage();

        Assert.Equal(20, t.B.Life);
    }

    [Fact]
    public void CantAttackYourOwnWalker()
    {
        var t = new TestGame(["Grizzly Bears", "Jace Beleren"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var jace = t.Play(t.A, "Jace Beleren");
        t.TurnOf(t.A.Seat);
        Assert.Throws<GameRuleException>(() => AttackWalker(t, bears, jace));
    }

    [Fact]
    public void Hellrider_HitsThePlaneswalkerTheCreatureAttacks()
    {
        var t = new TestGame(["Hellrider", "Hill Giant"], ["Jace Beleren"]);
        var rider = t.Play(t.A, "Hellrider");
        var giant = t.Play(t.A, "Hill Giant");
        var jace = t.Play(t.B, "Jace Beleren");
        t.TurnOf(t.A.Seat);
        AttackWalker(t, giant, jace);
        t.Resolve(t.PendingFrom(rider));

        Assert.Equal(2, Loyalty(jace));
        Assert.Equal(20, t.B.Life);
    }

    [Fact]
    public void LoyaltyAbility_DownToZero_ItGoes()
    {
        var t = new TestGame(["Jace Beleren"]);
        var jace = t.Play(t.A, "Jace Beleren");
        t.TurnOf(t.A.Seat);
        jace.Counters["loyalty"] = 1;
        t.Activate(jace, "[−1]", TestGame.PlayerChoice(t.A));

        Assert.Equal(Zone.Graveyard, t.ZoneOf(jace));
    }

    [Fact]
    public void ManualCounters_DownToZero_ItGoes()
    {
        var t = new TestGame(["Jace Beleren"]);
        var jace = t.Play(t.A, "Jace Beleren");
        t.Do(t.A.Seat, new CounterAction(jace.CardId, "loyalty", -3));

        Assert.Equal(Zone.Graveyard, t.ZoneOf(jace));
    }
}
