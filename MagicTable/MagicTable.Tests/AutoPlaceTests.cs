namespace MagicTable.Tests;

/// <summary>Where cards land on the battlefield when nobody dropped them somewhere (GameState.FreeSpot): each kind of
/// card in its own area, never on the front line, never on top of each other.</summary>
public class AutoPlaceTests
{
    [Fact]
    public void Creatures_GoToTheRowNearestTheFrontLine_LeftToRight()
    {
        var t = new TestGame(["Grizzly Bears", "Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.A, "Hill Giant");
        Assert.Equal(GameState.CreatureRow, bears.Y);
        Assert.Equal(GameState.CreatureRow, giant.Y);
        Assert.True(giant.X > bears.X);
        Assert.False(bears.InCombat);
    }

    [Fact]
    public void Noncreatures_GoToTheBackRow()
    {
        var t = new TestGame(["Sol Ring", "Ghostly Prison", "Grizzly Bears"]);
        var ring = t.Play(t.A, "Sol Ring");
        var prison = t.Play(t.A, "Ghostly Prison");
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.False(ring.Docked);
        Assert.Equal(GameState.BackRow, ring.Y);
        Assert.Equal(GameState.BackRow, prison.Y);
        Assert.True(prison.X > ring.X);
        // The creature isn't pushed along by them: it starts its own row at the left.
        Assert.Equal(GameState.CreatureRow, bears.Y);
        Assert.Equal(ring.X, bears.X);
    }

    [Fact]
    public void Lands_GoToTheManaBar()
    {
        var t = new TestGame([]);
        t.Lands(t.A, "Forest");
        Assert.True(t.A.Battlefield.Single().Docked);
    }

    [Fact]
    public void FaceDown_IsPlacedWithTheCreatures()
    {
        var t = new TestGame(["Sol Ring"]);
        var ring = t.Unused(t.A, "Sol Ring");
        t.Do(1, new MoveAction(ring.CardId, Zone.Battlefield, FaceDown: true));
        Assert.Equal(GameState.CreatureRow, ring.Y);
    }

    [Fact]
    public void AFullCreatureRow_SpillsIntoTheNextRow_WithoutOverlapping()
    {
        var t = new TestGame([.. Enumerable.Repeat("Grizzly Bears", 12)]);
        var placed = Enumerable.Range(0, 12).Select(_ => t.Play(t.A, "Grizzly Bears")).ToList();
        Assert.Equal(9, placed.Count(c => c.Y == GameState.CreatureRow));
        Assert.Equal(3, placed.Count(c => c.Y == GameState.MiddleRow));
        Assert.Equal(placed.Count, placed.Select(c => (c.X, c.Y)).Distinct().Count());
        Assert.All(placed, c => Assert.False(c.InCombat));
    }

    [Fact]
    public void OutOfTheManaBar_GoesToAFreeSpotInItsArea()
    {
        var t = new TestGame(["Sol Ring", "Grizzly Bears"]);
        var ring = t.Play(t.A, "Sol Ring");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Do(1, new PlaceAction(ring.CardId, 0, 0, Docked: true));
        Assert.True(ring.Docked);

        t.Do(1, new PlaceAction(ring.CardId, 0.5, 0.5, Auto: true));
        Assert.False(ring.Docked);
        Assert.Equal(GameState.BackRow, ring.Y);
        Assert.NotEqual((bears.X, bears.Y), (ring.X, ring.Y));
    }
}
