namespace MagicTable.Tests;

/// <summary>"Exile the top card of your library", then what becomes of it: "If it's a land card, ... Otherwise, ...", and
/// "you may play it until the end of your next turn" (<see cref="GameCard.PlayableNextTurnOf"/>).</summary>
public class ExiledTopTests
{
    [Theory]
    [InlineData("Bruse Tarl, Roving Rancher")]
    [InlineData("Reckless Impulse")]
    [InlineData("Rundvelt Hordemaster")]
    [InlineData("Clockwork Percussionist")]
    public void IsSupported(string name) => Assert.Empty(CardCoverage.Gaps(TestCards.Cards[name]));

    private static GameCard OnTop(GamePlayer p, string name)
    {
        var c = p.Library.First(x => x.Id.Name == name);
        p.Library.Remove(c);
        p.Library.Insert(0, c);
        return c;
    }

    private static bool Playable(TestGame t, GamePlayer p, GameCard c) =>
        c.PlayableTurn == t.G.Turn && c.PlayableSeat == p.Seat && t.ZoneOf(c) == Zone.Exile;

    private static void NextTurn(TestGame t) => t.Do(t.G.ActiveSeat, new NextTurnAction());

    private static TestGame Game()
    {
        var t = new TestGame(["Bruse Tarl, Roving Rancher", "Reckless Impulse", "Rundvelt Hordemaster", "Grizzly Bears"]);
        t.TurnOf(t.A.Seat);
        return t;
    }

    [Fact]
    public void BruseTarl_MakesAnOxForALand_EnteringAndAttacking()
    {
        var t = Game();
        var bruse = t.Play(t.A, "Bruse Tarl, Roving Rancher");
        var land = OnTop(t.A, "Mountain");
        t.Resolve(bruse);
        Assert.Equal(1, t.Tokens(t.A));
        var ox = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal(2, t.Power(ox));
        Assert.True(Rules.HasKeyword(t.G, ox, "double")); // "Oxen you control have double strike."
        Assert.False(Rules.HasKeyword(t.G, bruse, "double"));
        Assert.Equal(Zone.Exile, t.ZoneOf(land));
        Assert.False(Playable(t, t.A, land));

        var bears = OnTop(t.A, "Grizzly Bears");
        t.Attack(bruse, t.B);
        t.Resolve(bruse);
        Assert.Equal(1, t.Tokens(t.A));
        Assert.True(Playable(t, t.A, bears));
    }

    [Fact]
    public void BruseTarl_LetsYouCastANonlandUntilTheEndOfYourNextTurn()
    {
        var t = Game();
        var bruse = t.Play(t.A, "Bruse Tarl, Roving Rancher");
        var bears = OnTop(t.A, "Grizzly Bears");
        t.Resolve(bruse);
        Assert.Equal(0, t.Tokens(t.A));
        Assert.True(Playable(t, t.A, bears));
        NextTurn(t);
        Assert.True(Playable(t, t.A, bears));
        NextTurn(t);
        Assert.Equal(t.A.Seat, t.G.ActiveSeat);
        Assert.True(Playable(t, t.A, bears));

        t.AllLands(t.A);
        t.G.Phase = TurnPhase.Main1;
        Assert.Contains(bears.CardId, Advisor.For(t.G, t.A.Seat).SelectMany(h => h.CardIds));
        t.Do(t.A.Seat, new CastAction(bears.CardId));
        Assert.Contains(bears, t.A.Battlefield);
        Assert.Contains(t.A.Battlefield, c => c.Tapped); // paid for
        // Exiled again, it isn't the card that could be cast.
        t.MoveTo(t.A, bears, Zone.Exile);
        Assert.False(Playable(t, t.A, bears));
    }

    [Fact]
    public void ThePermissionEndsWithYourNextTurn()
    {
        var t = Game();
        var bruse = t.Play(t.A, "Bruse Tarl, Roving Rancher");
        var bears = OnTop(t.A, "Grizzly Bears");
        t.Resolve(bruse);
        for (var i = 0; i < 3; i++) NextTurn(t);
        Assert.False(Playable(t, t.A, bears));
        NextTurn(t);
        Assert.False(Playable(t, t.A, bears));
    }

    [Fact]
    public void BruseTarl_EmptyLibrary_DoesNothing()
    {
        var t = Game();
        var bruse = t.Play(t.A, "Bruse Tarl, Roving Rancher");
        t.A.Library.Clear();
        t.Resolve(bruse);
        Assert.Equal(0, t.Tokens(t.A));
    }

    [Fact]
    public void RecklessImpulse_PlaysLandsToo()
    {
        var t = Game();
        var spell = t.CastSpell(t.A, "Reckless Impulse");
        var bears = OnTop(t.A, "Grizzly Bears");
        var land = OnTop(t.A, "Mountain");
        t.Resolve(spell);
        Assert.True(Playable(t, t.A, bears));
        NextTurn(t);
        NextTurn(t);
        t.G.Phase = TurnPhase.Main1;
        Assert.True(Playable(t, t.A, land));
        t.Do(t.A.Seat, new CastAction(land.CardId));
        Assert.Contains(land, t.A.Battlefield);
        Assert.Equal(1, t.A.LandsPlayed);
    }

    [Fact]
    public void RundveltHordemaster_OnlyAGoblinCreatureCard()
    {
        var t = Game();
        var master = t.Play(t.A, "Rundvelt Hordemaster");
        var bears = OnTop(t.A, "Grizzly Bears");
        t.MoveTo(t.A, master, Zone.Graveyard);
        t.Resolve(master);
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
        Assert.False(Playable(t, t.A, bears));
    }
}
