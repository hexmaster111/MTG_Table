namespace MagicTable.Tests;

/// <summary>Echo: the upkeep after a permanent came under its controller's control, its cost is paid or it goes.</summary>
public class EchoTests
{
    /// <summary>On the battlefield this turn (<see cref="TestGame.Play(GamePlayer, string)"/> makes it an old one).</summary>
    private static GameCard Enter(TestGame t, GamePlayer p, string name)
    {
        var c = t.Unused(p, name);
        t.Do(p.Seat, new MoveAction(c.CardId, Zone.Battlefield, p.Seat));
        t.G.Pending.Clear();
        return c;
    }

    private static void EndTurn(TestGame t) => t.Do(t.G.ActiveSeat, new NextTurnAction());

    /// <summary>To A's next upkeep (it's A's turn).</summary>
    private static void Round(TestGame t)
    {
        EndTurn(t);
        EndTurn(t);
        Assert.Equal(t.A.Seat, t.G.ActiveSeat);
        t.UntapAll();
    }

    private static PendingTrigger? Asked(TestGame t, GameCard c) =>
        t.G.Pending.SingleOrDefault(p => p.SourceCardId == c.CardId && p.Of.Effects is [EchoEffect]);

    private static int TappedLands(GamePlayer p) => p.Battlefield.Count(c => c.IsLand && c.Tapped);

    [Fact]
    public void Paid_ItStays_AndIsNotAskedAgain()
    {
        var t = new TestGame(["Keldon Vandals"]);
        var vandals = Enter(t, t.A, "Keldon Vandals");
        t.AllLands(t.A);
        EndTurn(t);
        Assert.Null(Asked(t, vandals)); // B's upkeep
        EndTurn(t);
        t.UntapAll();
        var echo = Asked(t, vandals)!;
        Assert.Contains("{2}{R}", echo.Of.Text);
        t.Resolve(echo);
        Assert.Equal(3, TappedLands(t.A));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(vandals));
        Round(t);
        Assert.Null(Asked(t, vandals));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(vandals));
    }

    [Fact]
    public void WithoutTheMana_CantBePaid()
    {
        var t = new TestGame(["Keldon Vandals"]);
        var vandals = Enter(t, t.A, "Keldon Vandals");
        Round(t);
        Assert.Throws<GameRuleException>(() => t.Resolve(Asked(t, vandals)!)); // no mana
        Assert.Equal(Zone.Battlefield, t.ZoneOf(vandals));
    }

    [Fact]
    public void Skipped_IsSacrificed()
    {
        var t = new TestGame(["Keldon Vandals"]);
        var vandals = Enter(t, t.A, "Keldon Vandals");
        Round(t);
        Assert.Contains("echo not paid", t.Skip(Asked(t, vandals)!));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(vandals));
    }

    [Fact]
    public void LeftUntilTheTurnIsOver_IsSacrificed()
    {
        var t = new TestGame(["Keldon Vandals"]);
        var vandals = Enter(t, t.A, "Keldon Vandals");
        Round(t);
        EndTurn(t);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(vandals));
    }

    [Fact]
    public void ANewController_PaysToo()
    {
        var t = new TestGame(["Forest"], ["Keldon Vandals"]);
        var vandals = t.Play(t.B, "Keldon Vandals");
        t.G.Pending.Clear();
        Round(t);
        Round(t);
        Assert.Null(Asked(t, vandals));
        Rules.TakeControl(t.G, t.A.Seat, vandals, null, forever: true);
        Round(t);
        Assert.Equal(t.A.Seat, Asked(t, vandals)!.Seat);
    }

    [Fact]
    public void BlinkedInTheMeantime_NotPayingDoesNothing()
    {
        var t = new TestGame(["Keldon Vandals"]);
        var vandals = Enter(t, t.A, "Keldon Vandals");
        Round(t);
        var echo = Asked(t, vandals)!;
        t.Do(t.A.Seat, new MoveAction(vandals.CardId, Zone.Exile));
        t.Do(t.A.Seat, new MoveAction(vandals.CardId, Zone.Battlefield, t.A.Seat));
        if (t.G.Pending.Contains(echo)) t.Skip(echo);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(vandals));
    }

    [Fact]
    public void Discard_IsPaidWithACard()
    {
        var t = new TestGame(["Rakdos Headliner", "Forest"]);
        var devil = Enter(t, t.A, "Rakdos Headliner");
        Round(t);
        var card = t.ToHand(t.A, "Forest");
        Assert.Throws<GameRuleException>(() => t.Resolve(Asked(t, devil)!, []));
        t.Resolve(Asked(t, devil)!, TestGame.Pick(card));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(card));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(devil));
    }

    [Fact]
    public void Sacrifice_TakesTwoLands()
    {
        var t = new TestGame(["Skizzik Surger", "Forest", "Mountain"]);
        var surger = Enter(t, t.A, "Skizzik Surger");
        var (a, b) = (t.Play(t.A, "Forest"), t.Play(t.A, "Mountain"));
        Round(t);
        Assert.Throws<GameRuleException>(() => t.Resolve(Asked(t, surger)!, TestGame.Pick(a)));
        t.Resolve(Asked(t, surger)!, TestGame.Pick(a, b));
        Assert.Equal((Zone.Graveyard, Zone.Graveyard), (t.ZoneOf(a), t.ZoneOf(b)));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(surger));
    }

    [Fact]
    public void VolcanoHellion_CostsTheLifeTotal()
    {
        var t = new TestGame(["Volcano Hellion"]);
        var hellion = Enter(t, t.A, "Volcano Hellion");
        t.AllLands(t.A);
        Round(t);
        t.A.Life = 2;
        t.Resolve(Asked(t, hellion)!);
        Assert.Equal(2, TappedLands(t.A));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(hellion));
    }

    [Fact]
    public void ThickSkinnedGoblin_MakesItFree()
    {
        var t = new TestGame(["Thick-Skinned Goblin", "Keldon Vandals", "Skizzik Surger"]);
        t.Play(t.A, "Thick-Skinned Goblin");
        var (vandals, surger) = (Enter(t, t.A, "Keldon Vandals"), Enter(t, t.A, "Skizzik Surger"));
        Round(t);
        Assert.Contains("{0}", Asked(t, vandals)!.Of.Text);
        t.Resolve(Asked(t, vandals)!);
        t.Resolve(Asked(t, surger)!, []);
        Assert.Equal((Zone.Battlefield, Zone.Battlefield), (t.ZoneOf(vandals), t.ZoneOf(surger)));
    }

    [Fact]
    public void ShahOfNaarIsle_TriggersWhenPaid()
    {
        var t = new TestGame(["Shah of Naar Isle"]);
        var shah = Enter(t, t.A, "Shah of Naar Isle");
        Round(t);
        t.Resolve(Asked(t, shah)!);
        Assert.Equal(TriggerEvent.EchoPaid, t.PendingFrom(shah).Of.Trigger?.Event);
    }

    [Theory]
    [InlineData("Keldon Vandals")]
    [InlineData("Rakdos Headliner")]
    [InlineData("Skizzik Surger")]
    [InlineData("Thick-Skinned Goblin")]
    public void EveryLineIsRead(string card) => Assert.Empty(CardCoverage.Gaps(TestCards.Cards[card]));
}
