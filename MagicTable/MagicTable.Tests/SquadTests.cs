using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Squad: an extra cost paid any number of times, a token copy for each when the creature enters.</summary>
public class SquadTests
{
    private static GameCard Cast(TestGame t, string name, int times)
    {
        var c = t.ToHand(t.A, name);
        t.Do(t.A.Seat, new CastAction(c.CardId, Kicks: times));
        return c;
    }

    private static PendingTrigger Squad(TestGame t, GameCard c) =>
        t.G.Pending.Single(p => p.SourceCardId == c.CardId && p.Custom?.Effects is [SquadEffect]);

    private static PendingTrigger Cost(TestGame t, GameCard c) =>
        t.G.Pending.Single(p => p.SourceCardId == c.CardId && p.Custom?.OnSkip is [ForgoSquadEffect]);

    private static GameCard[] Tokens(TestGame t, string name) => t.A.Battlefield.Where(c => c.IsToken && c.Id.Name == name).ToArray();

    private static int Tapped(GamePlayer p) => p.Battlefield.Count(c => c.Tapped);

    [Theory]
    [InlineData("Gary Clone")]
    [InlineData("Ruthless Radrat")]
    [InlineData("Wasteland Raider")]
    public void IsSupported(string card) => Assert.Empty(CardCoverage.Gaps(TestCards.Cards[card]));

    [Fact]
    public void GaryClone_PaidTwice_MakesTwoTokens_ThatMakeNoMore()
    {
        var t = new TestGame(["Gary Clone"]);
        t.AllLands(t.A);
        var gary = Cast(t, "Gary Clone", 2);
        Assert.Equal(6, Tapped(t.A)); // {1}{W} + {2} + {2}
        Assert.Equal(0, gary.Kicked);
        Assert.Empty(Tokens(t, "Gary Clone")); // a trigger, not as it is cast
        t.Resolve(Squad(t, gary));
        Assert.Equal(2, Tokens(t, "Gary Clone").Length);
        Assert.Equal(2, t.A.Stats.TokensCreated);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void NotPaid_NoTrigger()
    {
        var t = new TestGame(["Gary Clone"]);
        t.AllLands(t.A);
        Cast(t, "Gary Clone", 0);
        Assert.Equal(2, Tapped(t.A));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void CantBePaidMoreOftenThanTheManaAllows()
    {
        var t = new TestGame(["Gary Clone", "Plains", "Plains", "Plains"]);
        t.Lands(t.A, "Plains", "Plains", "Plains");
        var gary = t.ToHand(t.A, "Gary Clone");
        Assert.Throws<GameRuleException>(() => CastAction.Check(t.G, t.A.Seat, t.A, Zone.Hand, gary, 0, kicks: 1));
    }

    [Fact]
    public void TheCreatureIsGone_TheTokensAreStillMade()
    {
        var t = new TestGame(["Gary Clone"], ["Shock"]);
        t.AllLands(t.A);
        var gary = Cast(t, "Gary Clone", 1);
        var squad = Squad(t, gary);
        t.Do(t.A.Seat, new MoveAction(gary.CardId, Zone.Graveyard));
        t.Resolve(squad);
        var token = Assert.Single(Tokens(t, "Gary Clone"));
        Assert.Equal(gary.Info.Power, token.Info.Power);
        Assert.Equal(1, t.A.Stats.TokensCreated);
    }

    [Fact]
    public void TokenDoublersCount()
    {
        var t = new TestGame(["Gary Clone", "Adrix and Nev, Twincasters"]);
        t.AllLands(t.A);
        t.Play(t.A, "Adrix and Nev, Twincasters");
        t.Resolve(Squad(t, Cast(t, "Gary Clone", 1)));
        Assert.Equal(2, Tokens(t, "Gary Clone").Length);
    }

    [Fact]
    public void WastelandRaider_EachTokenHasItsOwnEntersTrigger()
    {
        var t = new TestGame(["Wasteland Raider"]);
        t.AllLands(t.A);
        t.Resolve(Squad(t, Cast(t, "Wasteland Raider", 1)));
        var token = Assert.Single(Tokens(t, "Wasteland Raider"));
        Assert.Contains(t.G.Pending, p => p.SourceCardId == token.CardId);
    }

    [Fact]
    public void RuthlessRadrat_ExilesFourCardsForEachTime()
    {
        var t = new TestGame(["Ruthless Radrat", .. Enumerable.Repeat("Shock", 9)]);
        t.AllLands(t.A);
        var shocks = Enumerable.Range(0, 9).Select(_ => t.ToGraveyard(t.A, "Shock")).ToArray();
        var rat = t.ToHand(t.A, "Ruthless Radrat");
        Assert.Throws<GameRuleException>(() => t.Do(t.A.Seat, new CastAction(rat.CardId, Kicks: 3)));
        t.Do(t.A.Seat, new CastAction(rat.CardId, Kicks: 2));
        var (cost, squad) = (Cost(t, rat), Squad(t, rat));
        Assert.Throws<GameRuleException>(() => t.Resolve(squad)); // the cost first
        Assert.Throws<GameRuleException>(() => t.Resolve(cost, TestGame.Pick(shocks[..4])));
        t.Resolve(cost, TestGame.Pick(shocks[..8]));
        Assert.Equal(8, shocks.Count(c => t.ZoneOf(c) == Zone.Exile));
        t.Resolve(squad);
        Assert.Equal(2, Tokens(t, "Ruthless Radrat").Length);
    }

    [Fact]
    public void ThrillKillDisciple_CostSkipped_NoTokens()
    {
        var t = new TestGame(["Thrill-Kill Disciple", "Shock"]);
        t.AllLands(t.A);
        t.ToHand(t.A, "Shock");
        var disciple = Cast(t, "Thrill-Kill Disciple", 1);
        t.Do(t.A.Seat, new ResolveAction(Cost(t, disciple).Id, Skip: true));
        Assert.Empty(t.G.Pending);
        Assert.Empty(Tokens(t, "Thrill-Kill Disciple"));
    }

    [Fact]
    public void ThrillKillDisciple_DiscardsACard_AndACopyOfTheSpellHasSquadPaidToo()
    {
        var t = new TestGame(["Thrill-Kill Disciple", "Shock", "Double Down"]);
        t.AllLands(t.A);
        var down = t.Play(t.A, "Double Down");
        var shock = t.ToHand(t.A, "Shock");
        var disciple = Cast(t, "Thrill-Kill Disciple", 1);
        t.Resolve(Cost(t, disciple), TestGame.Pick(shock));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(shock));
        t.Resolve(down); // copies the spell: an outlaw
        var copy = Assert.Single(Tokens(t, "Thrill-Kill Disciple"));
        t.Resolve(Squad(t, disciple));
        t.Resolve(Squad(t, copy));
        Assert.Equal(3, Tokens(t, "Thrill-Kill Disciple").Length);
    }

    [Fact]
    public void ThePhoneIsOfferedAsManyTimesAsCanBePaid()
    {
        var t = new TestGame(["Ruthless Radrat", .. Enumerable.Repeat("Shock", 9)]);
        t.AllLands(t.A);
        for (var i = 0; i < 9; i++) t.ToGraveyard(t.A, "Shock");
        var rat = t.ToHand(t.A, "Ruthless Radrat");
        var view = TableGame.View(t.G, rat, 1);
        Assert.True(view.Squad);
        Assert.True(view.Multikicker);
        Assert.Equal("Exile four cards from your graveyard", view.KickerExtra);
        Assert.Equal(2, view.MaxKicks);
    }
}
