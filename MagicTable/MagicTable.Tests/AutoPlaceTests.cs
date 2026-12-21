namespace MagicTable.Tests;

/// <summary>Where cards land on the battlefield when nobody dropped them somewhere (GameState.FreeSpot), and the camera
/// that frames them (GameState.Frame): one card fills the field, the next goes beside it, and it pulls back smoothly
/// as more arrive; never on the front line, never on top of each other.</summary>
public class AutoPlaceTests
{
    private static List<GameCard> PlayBears(TestGame t, int n) => Enumerable.Range(0, n).Select(_ => t.Play(t.A, "Grizzly Bears")).ToList();

    private static void AssertSpreadOut(GamePlayer p, IReadOnlyList<GameCard> cards)
    {
        // At least as far apart as cards are drawn wide or tall at the camera's zoom.
        for (var i = 0; i < cards.Count; i++)
        for (var j = i + 1; j < cards.Count; j++)
            Assert.True(Math.Abs(cards[i].X - cards[j].X) >= 0.1 * p.Zoom - 1e-6 || Math.Abs(cards[i].Y - cards[j].Y) >= 0.22 * p.Zoom - 1e-6,
                $"{i} and {j} overlap at zoom {p.Zoom}");
        Assert.All(cards, c => Assert.InRange(c.X, 0, 1));
        Assert.All(cards, c => Assert.InRange(c.Y, 0.29, 1));
        Assert.All(cards, c => Assert.False(c.InCombat));
    }

    [Fact]
    public void TheFirstCard_FillsTheField()
    {
        var t = new TestGame(["Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.Equal(GameState.ZoomMax, t.A.Zoom, 6);
        Assert.Equal(0.5, bears.X, 6);
        Assert.False(bears.InCombat);
    }

    [Fact]
    public void TheNextCards_GoBesideIt_InOneRow_Centered()
    {
        var t = new TestGame([.. Enumerable.Repeat("Grizzly Bears", 3)]);
        var placed = PlayBears(t, 3);
        Assert.Single(placed.Select(c => c.Y).Distinct());
        Assert.Equal(0.5, (placed.Min(c => c.X) + placed.Max(c => c.X)) / 2, 6);
        // Left to right in the order they came.
        Assert.True(placed[1].X > placed[0].X);
        AssertSpreadOut(t.A, placed);
    }

    [Fact]
    public void TheCameraPullsBack_SmoothlyAsCardsArrive()
    {
        var t = new TestGame([.. Enumerable.Repeat("Grizzly Bears", 40)]);
        var zooms = new List<double>();
        var placed = new List<GameCard>();
        for (var i = 0; i < 40; i++)
        {
            placed.Add(t.Play(t.A, "Grizzly Bears"));
            zooms.Add(t.A.Zoom);
        }
        // Never closer than before, and a little at a time: many different zooms, not a few steps.
        Assert.All(zooms.Zip(zooms.Skip(1)), z => Assert.True(z.Second <= z.First + 1e-9));
        Assert.True(zooms[^1] < 1);
        Assert.True(zooms.Distinct().Count() > 10);
        AssertSpreadOut(t.A, placed);
        // The other player's camera didn't move.
        Assert.Equal(GameState.ZoomMax, t.B.Zoom, 6);
    }

    [Fact]
    public void ClearingTheField_ZoomsBackIn()
    {
        var t = new TestGame([.. Enumerable.Repeat("Grizzly Bears", 30)]);
        var placed = PlayBears(t, 30);
        var far = t.A.Zoom;
        foreach (var c in placed.Skip(1)) t.Do(1, new MoveAction(c.CardId, Zone.Graveyard));
        Assert.True(t.A.Zoom > far);
        Assert.Equal(GameState.ZoomMax, t.A.Zoom, 6);
        AssertSpreadOut(t.A, placed.Take(1).ToList());
    }

    [Fact]
    public void MovingCardsByHand_DoesNotMoveTheCamera()
    {
        var t = new TestGame([.. Enumerable.Repeat("Grizzly Bears", 3)]);
        var placed = PlayBears(t, 3);
        var zoom = t.A.Zoom;
        t.Do(1, new PlaceAction(placed[0].CardId, 0.1, 0.9));
        Assert.Equal((0.1, 0.9), (placed[0].X, placed[0].Y));
        Assert.Equal(zoom, t.A.Zoom);
    }

    [Fact]
    public void TheCamera_LeavesTheFrontLineAlone_AndKeepsItsCardsWayHome()
    {
        var t = new TestGame([.. Enumerable.Repeat("Grizzly Bears", 12)]);
        var placed = PlayBears(t, 4);
        var attacker = placed[0];
        t.Do(1, new PlaceAction(attacker.CardId, 0.3, 0.16));
        Assert.True(attacker.InCombat);
        PlayBears(t, 8);
        Assert.Equal((0.3, 0.16), (attacker.X, attacker.Y));
        // Its way home moved with the camera: back off the front line, it lands clear of the others.
        t.Do(1, new PlaceAction(attacker.CardId, 0.5, 0.5, Home: true));
        Assert.False(attacker.InCombat);
        AssertSpreadOut(t.A, t.A.Battlefield.Where(c => !c.Docked).ToList());
    }

    [Fact]
    public void Lands_GoToTheManaBar()
    {
        var t = new TestGame([]);
        t.Lands(t.A, "Forest");
        Assert.True(t.A.Battlefield.Single().Docked);
        Assert.Equal(GameState.ZoomMax, t.A.Zoom, 6);
    }

    [Fact]
    public void FaceDown_IsPlacedOnTheField()
    {
        var t = new TestGame(["Sol Ring"]);
        var ring = t.Unused(t.A, "Sol Ring");
        t.Do(1, new MoveAction(ring.CardId, Zone.Battlefield, FaceDown: true));
        Assert.False(ring.Docked);
        Assert.False(ring.InCombat);
    }

    [Fact]
    public void OutOfTheManaBar_GoesToAFreeSpot()
    {
        var t = new TestGame(["Sol Ring", "Grizzly Bears"]);
        var ring = t.Play(t.A, "Sol Ring");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Do(1, new PlaceAction(ring.CardId, 0, 0, Docked: true));
        Assert.True(ring.Docked);

        t.Do(1, new PlaceAction(ring.CardId, 0.5, 0.5, Auto: true));
        Assert.False(ring.Docked);
        AssertSpreadOut(t.A, [ring, bears]);
    }
}
