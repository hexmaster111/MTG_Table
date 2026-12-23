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

    private static readonly string[] MixedDeck =
        [.. Enumerable.Repeat("Grizzly Bears", 8), .. Enumerable.Repeat("Sol Ring", 5), .. Enumerable.Repeat("Hardened Scales", 5), "Jace Beleren", "Liliana, Dreadhorde General"];

    /// <summary>Along the rows, front row first: creatures, other types, artifacts, enchantments.</summary>
    private static void AssertInOrder(GamePlayer p, IReadOnlyList<GameCard> cards)
    {
        var top = cards.Min(c => c.Y);
        var areas = cards.OrderBy(c => Math.Round((c.Y - top) / (0.22 * p.Zoom))).ThenBy(c => c.X).Select(GameState.AreaOf).ToList();
        Assert.Equal(areas.Order(), areas);
    }

    [Theory]
    [InlineData("Grizzly Bears", GameState.FieldArea.Creatures)]
    [InlineData("Sol Ring", GameState.FieldArea.Artifacts)]
    [InlineData("Hardened Scales", GameState.FieldArea.Enchantments)]
    [InlineData("Jace Beleren", GameState.FieldArea.Others)]
    public void EachType_HasItsPlaceInTheOrder(string name, GameState.FieldArea area)
    {
        var t = new TestGame([name]);
        Assert.Equal(area, GameState.AreaOf(t.Play(t.A, name)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void TheSameKindsAreNextToEachOther_AndTheCardsAsBigAsIfAllOneKind(int seed)
    {
        var t = new TestGame(MixedDeck);
        var same = new TestGame([.. Enumerable.Repeat("Grizzly Bears", MixedDeck.Length)]);
        var order = MixedDeck.ToArray();
        new Random(seed).Shuffle(order);
        var placed = new List<GameCard>();
        foreach (var name in order)
        {
            placed.Add(t.Play(t.A, name));
            same.Play(same.A, "Grizzly Bears");
            AssertInOrder(t.A, placed);
            AssertSpreadOut(t.A, placed);
            Assert.Equal(same.A.Zoom, t.A.Zoom, 6);
        }
    }

    [Fact]
    public void AFewCardsOfDifferentKinds_ShareOneRow()
    {
        var t = new TestGame(["Grizzly Bears", "Sol Ring", "Hardened Scales"]);
        var scales = t.Play(t.A, "Hardened Scales");
        var bears = t.Play(t.A, "Grizzly Bears");
        var ring = t.Play(t.A, "Sol Ring");
        Assert.Equal(bears.Y, ring.Y, 6);
        Assert.Equal(ring.Y, scales.Y, 6);
        Assert.True(bears.X < ring.X && ring.X < scales.X);
    }

    [Fact]
    public void ACardMovedByHand_StaysThere_WhenTheOthersArePutInOrder()
    {
        var t = new TestGame(MixedDeck);
        var rings = Enumerable.Range(0, 3).Select(_ => t.Play(t.A, "Sol Ring")).ToList();
        // The player puts one under the others. Two more to compare with stay put relative to it: only the camera moves.
        t.Do(1, new PlaceAction(rings[0].CardId, 0.5, 0.95));
        var before = (rings[0].X, rings[0].Y);
        var spots = rings.Skip(1).Select(r => (X: (r.X - before.X) / t.A.Zoom, Y: (r.Y - before.Y) / t.A.Zoom)).ToList();
        var bear = t.Play(t.A, "Grizzly Bears");
        (double X, double Y) FromRing(GameCard c) => ((c.X - rings[0].X) / t.A.Zoom, (c.Y - rings[0].Y) / t.A.Zoom);
        // The bear is first in the row, or in front of it; a ring that kept its spot is where it was from the moved one.
        Assert.Contains(rings.Skip(1), r => spots.Any(o => Math.Abs(o.X - FromRing(r).X) < 1e-6 && Math.Abs(o.Y - FromRing(r).Y) < 1e-6));
        AssertInOrder(t.A, [bear, rings[1], rings[2]]);
        Assert.True(rings[0].PlacedByHand);
    }

    [Fact]
    public void AnAttackerWhoseSpotIsTraded_GoesBackToTheNewOne()
    {
        var t = new TestGame(MixedDeck);
        var ring = t.Play(t.A, "Sol Ring");
        t.Do(1, new PlaceAction(ring.CardId, 0.3, 0.16));
        var bear = t.Play(t.A, "Grizzly Bears");
        Assert.Equal((0.3, 0.16), (ring.X, ring.Y));
        t.Do(1, new PlaceAction(ring.CardId, 0.5, 0.5, Home: true));
        Assert.False(ring.PlacedByHand);
        AssertInOrder(t.A, [ring, bear]);
        AssertSpreadOut(t.A, [ring, bear]);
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
