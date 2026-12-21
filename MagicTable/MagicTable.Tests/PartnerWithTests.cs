namespace MagicTable.Tests;

/// <summary>Partner with: when it enters, target player may search their library for the card it names.</summary>
public class PartnerWithTests
{
    private static PendingTrigger SearchOf(TestGame t) => t.G.Pending.Single(p => p.Of.Effects is [SearchEffect]);

    /// <summary><paramref name="name"/> enters under A's control, and its trigger targets <paramref name="target"/>.</summary>
    private static PendingTrigger Enter(TestGame t, string name, GamePlayer target)
    {
        var c = t.ToHand(t.A, name);
        t.Do(t.A.Seat, new MoveAction(c.CardId, Zone.Battlefield, null));
        t.Resolve(t.PendingFrom(c), TestGame.PlayerChoice(target));
        return SearchOf(t);
    }

    private static List<int> Found(TestGame t, PendingTrigger s) =>
        Rules.Options(t.G, s.Seat, s.Of.Choices[0], t.G.TryFind(s.SourceCardId)!.Value.Card).Select(o => o.Id).ToList();

    [Theory]
    [InlineData("Gorm the Great", "Virtus the Veiled")]
    [InlineData("Virtus the Veiled", "Gorm the Great")]
    [InlineData("Will Kenrith", "Rowan Kenrith")] // planeswalkers
    public void FindsOnlyThePartner_ToHand(string name, string partner)
    {
        var t = new TestGame([name, partner, "Grizzly Bears"]);
        var search = Enter(t, name, t.A);
        var card = t.Card(t.A, partner);
        Assert.Equal(t.A.Seat, search.Seat);
        Assert.Equal([card.CardId], Found(t, search));
        Assert.Contains(partner, t.Resolve(search, TestGame.Pick(card))); // revealed
        Assert.Equal(Zone.Hand, t.ZoneOf(card));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void TargetPlayer_SearchesTheirOwnLibrary()
    {
        var t = new TestGame(["Gorm the Great", "Virtus the Veiled"], ["Virtus the Veiled"]);
        var search = Enter(t, "Gorm the Great", t.B);
        var theirs = t.Card(t.B, "Virtus the Veiled");
        Assert.Equal(t.B.Seat, search.Seat);
        Assert.Equal([theirs.CardId], Found(t, search));
        t.Resolve(search, TestGame.Pick(theirs));
        Assert.Contains(theirs, t.B.Hand);
        Assert.Equal(Zone.Library, t.ZoneOf(t.Card(t.A, "Virtus the Veiled")));
    }

    [Fact]
    public void MayDecline_OrFindNothing()
    {
        var t = new TestGame(["Gorm the Great", "Virtus the Veiled"]);
        t.Skip(Enter(t, "Gorm the Great", t.A));
        Assert.Equal(Zone.Library, t.ZoneOf(t.Card(t.A, "Virtus the Veiled")));

        var none = new TestGame(["Gorm the Great", "Grizzly Bears"]);
        var search = Enter(none, "Gorm the Great", none.A);
        Assert.Empty(Found(none, search));
        none.Resolve(search, []);
        Assert.Empty(none.G.Pending);
    }

    [Fact]
    public void Itself_FindsAnotherCopy()
    {
        var t = new TestGame(["Mothers Yamazaki", "Mothers Yamazaki"]);
        var search = Enter(t, "Mothers Yamazaki", t.A);
        var other = t.A.Library.Single(c => c.Id.Name == "Mothers Yamazaki");
        Assert.Equal([other.CardId], Found(t, search));
    }

    /// <summary>"Partner with Knight": "You don't search for a Knight when this enters the battlefield."</summary>
    [Fact]
    public void AnyKnight_DoesNotSearch()
    {
        var t = new TestGame(["The Knight of Land Drops"]);
        var c = t.ToHand(t.A, "The Knight of Land Drops");
        t.Do(t.A.Seat, new MoveAction(c.CardId, Zone.Battlefield, null));
        Assert.Contains("partner with", c.Info.Keywords);
        Assert.Empty(t.G.Pending);
    }
}
