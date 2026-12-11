namespace MagicTable.Tests;

/// <summary>Lands in the mana bar ("docked") and what is attached to them (Wild Growth).</summary>
public class ManaBarTests
{
    [Fact]
    public void WildGrowth_OnADockedLand_IsDockedWithIt()
    {
        var t = new TestGame(["Wild Growth"]);
        t.Lands(t.A, "Forest");
        var forest = t.A.Battlefield.Single(c => c.Id.Name == "Forest");
        Assert.True(forest.Docked);

        var growth = t.Play(t.A, "Wild Growth");
        t.G.Pending.Clear();
        t.Do(1, new AttachAction(growth.CardId, forest.CardId));
        Assert.Equal(forest.CardId, growth.AttachedTo);
        Assert.True(growth.Docked);
    }

    [Fact]
    public void WildGrowth_StaysAttached_ThroughTapAndMovingTheLand()
    {
        var t = new TestGame(["Wild Growth"]);
        t.Lands(t.A, "Forest");
        var forest = t.A.Battlefield.Single(c => c.Id.Name == "Forest");
        var growth = t.Play(t.A, "Wild Growth");
        t.G.Pending.Clear();
        t.Do(1, new AttachAction(growth.CardId, forest.CardId));

        t.Do(1, new TapAction(forest.CardId, true));
        Assert.Equal(forest.CardId, growth.AttachedTo);

        t.Do(1, new PlaceAction(forest.CardId, 0.5, 0.6));
        Assert.False(forest.Docked);
        Assert.False(growth.Docked);
        Assert.Equal(forest.CardId, growth.AttachedTo);

        t.Do(1, new PlaceAction(forest.CardId, 0, 0, Docked: true));
        Assert.True(growth.Docked);
        Assert.Equal(forest.CardId, growth.AttachedTo);
    }

    [Fact]
    public void Aura_FallingOffADockedLand_GoesToTheField()
    {
        var t = new TestGame(["Wild Growth"]);
        t.Lands(t.A, "Forest");
        var forest = t.A.Battlefield.Single(c => c.Id.Name == "Forest");
        var growth = t.Play(t.A, "Wild Growth");
        t.G.Pending.Clear();
        t.Do(1, new AttachAction(growth.CardId, forest.CardId));

        t.MoveTo(t.A, forest, Zone.Graveyard);
        Assert.Null(growth.AttachedTo);
        Assert.False(growth.Docked);
    }
}
