namespace MagicTable.Tests;

/// <summary>Recover: a creature put into your graveyard from the battlefield lets you pay for the card's return, or it is exiled.</summary>
public class RecoverTests
{
    private static void Dies(TestGame t, GameCard c) => t.Do(t.ControllerOf(c).Seat, new MoveAction(c.CardId, Zone.Graveyard));

    private static PendingTrigger[] Waiting(TestGame t) => t.G.Pending.Where(p => p.Of.Effects is [RecoverEffect]).ToArray();

    private static int TappedLands(GamePlayer p) => p.Battlefield.Count(c => c.IsLand && c.Tapped);

    [Fact]
    public void Paid_ReturnsToHand()
    {
        var t = new TestGame(["Grim Harvest", "Grizzly Bears"]);
        var harvest = t.ToGraveyard(t.A, "Grim Harvest");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.AllLands(t.A);
        Dies(t, bears);
        t.Resolve(Assert.Single(Waiting(t)));
        Assert.Equal(Zone.Hand, t.ZoneOf(harvest));
        Assert.Equal(3, TappedLands(t.A));
    }

    [Fact]
    public void NotPaid_IsExiled()
    {
        var t = new TestGame(["Grim Harvest", "Grizzly Bears"]);
        var harvest = t.ToGraveyard(t.A, "Grim Harvest");
        Dies(t, t.Play(t.A, "Grizzly Bears"));
        Assert.Contains("exiled", t.Skip(Assert.Single(Waiting(t))));
        Assert.Equal(Zone.Exile, t.ZoneOf(harvest));
    }

    [Fact]
    public void WithoutTheMana_CantBePaid()
    {
        var t = new TestGame(["Grim Harvest", "Grizzly Bears"]);
        var harvest = t.ToGraveyard(t.A, "Grim Harvest");
        Dies(t, t.Play(t.A, "Grizzly Bears"));
        Assert.Throws<GameRuleException>(() => t.Resolve(harvest));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(harvest));
    }

    [Fact]
    public void LeftUntilTheTurnIsOver_IsExiled()
    {
        var t = new TestGame(["Grim Harvest", "Grizzly Bears"]);
        var harvest = t.ToGraveyard(t.A, "Grim Harvest");
        t.TurnOf(t.A.Seat);
        Dies(t, t.Play(t.A, "Grizzly Bears"));
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Equal(Zone.Exile, t.ZoneOf(harvest));
    }

    [Fact]
    public void OnlyForCreaturesIntoItsOwnersGraveyard()
    {
        var t = new TestGame(["Grim Harvest", "Grizzly Bears", "Mystic Remora"], ["Grizzly Bears"]);
        t.ToGraveyard(t.A, "Grim Harvest");
        Dies(t, t.Play(t.B, "Grizzly Bears"));
        Dies(t, t.Play(t.A, "Mystic Remora"));
        t.ToGraveyard(t.A, "Grizzly Bears"); // not from the battlefield
        Assert.Empty(Waiting(t));
    }

    [Fact]
    public void NotFromTheBattlefieldOrHand()
    {
        var t = new TestGame(["Grim Harvest", "Garza's Assassin", "Grizzly Bears"]);
        t.ToHand(t.A, "Grim Harvest");
        t.Play(t.A, "Garza's Assassin");
        Dies(t, t.Play(t.A, "Grizzly Bears"));
        Assert.Empty(Waiting(t));
    }

    /// <summary>Two creatures, two triggers: once the card is back in hand, the other has nothing to do, even if the card
    /// has been to the graveyard again.</summary>
    [Fact]
    public void SecondTrigger_DoesNothingOnceItIsBack()
    {
        var t = new TestGame(["Grim Harvest", "Grizzly Bears", "Grizzly Bears"]);
        var harvest = t.ToGraveyard(t.A, "Grim Harvest");
        var (one, two) = (t.Play(t.A, "Grizzly Bears"), t.Play(t.A, "Grizzly Bears"));
        t.AllLands(t.A);
        Dies(t, one);
        Dies(t, two);
        Assert.Equal(2, Waiting(t).Length);
        t.Resolve(Waiting(t)[1]);
        t.MoveTo(t.A, harvest, Zone.Graveyard);
        t.Skip(Assert.Single(Waiting(t)));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(harvest));
        Assert.Equal(3, TappedLands(t.A));
    }

    /// <summary>A spell is on the stack until it has resolved, so it doesn't see what dies before that.</summary>
    [Fact]
    public void NotWhileOnTheStack()
    {
        var t = new TestGame(["Krovikan Rot", "Grizzly Bears", "Grizzly Bears"]);
        var (one, two) = (t.Play(t.A, "Grizzly Bears"), t.Play(t.A, "Grizzly Bears"));
        var third = t.CastSpell(t.A, "Krovikan Rot");
        Dies(t, one);
        Assert.Empty(Waiting(t));
        t.Resolve(third, TestGame.Pick(two));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(two));
        Assert.Empty(Waiting(t));
    }

    [Fact]
    public void HalfLife_RoundedUp()
    {
        var t = new TestGame(["Garza's Assassin", "Grizzly Bears"]);
        var assassin = t.Play(t.A, "Garza's Assassin");
        Dies(t, assassin);
        Assert.Empty(Waiting(t)); // "another creature"
        Dies(t, t.Play(t.A, "Grizzly Bears"));
        t.A.Life = 15;
        t.Resolve(Assert.Single(Waiting(t)));
        Assert.Equal(7, t.A.Life);
        Assert.Equal(Zone.Hand, t.ZoneOf(assassin));
    }

    /// <summary>Dying together with the others, it wasn't in the graveyard to see them die.</summary>
    [Fact]
    public void WrathOfGod_TakesItAlong()
    {
        var t = new TestGame(["Garza's Assassin", "Grim Harvest", "Grizzly Bears", "Wrath of God"]);
        t.Play(t.A, "Garza's Assassin");
        t.Play(t.A, "Grizzly Bears");
        var harvest = t.ToGraveyard(t.A, "Grim Harvest");
        t.Resolve(t.CastSpell(t.A, "Wrath of God"));
        Assert.Equal(2, Waiting(t).Length); // the Harvest, for each of them
        Assert.All(Waiting(t), p => Assert.Equal(harvest.CardId, p.SourceCardId));
    }
}
