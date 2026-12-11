namespace MagicTable.Tests;

/// <summary>Cruel Reality: "Enchant player. At the beginning of enchanted player's upkeep, that player sacrifices a
/// creature or planeswalker of their choice. If the player can't, they lose 5 life."</summary>
public class CruelRealityTests
{
    private static GameCard CurseB(TestGame t)
    {
        t.AllLands(t.A);
        t.Cast(t.A, "Cruel Reality");
        var curse = t.Card(t.A, "Cruel Reality");
        t.Resolve(t.G.Pending.Last(p => p.SourceCardId == curse.CardId), TestGame.PlayerChoice(t.B));
        Assert.Equal(t.B.Seat, curse.EnchantedSeat);
        return curse;
    }

    [Fact]
    public void CruelReality_EnchantedPlayerDoesIt_AndSacrifices()
    {
        var t = new TestGame(["Cruel Reality"], ["Golgari Thug"]);
        var thug = t.Play(t.B, "Golgari Thug");
        var curse = CurseB(t);

        t.Do(1, new NextTurnAction());
        var upkeep = t.PendingFrom(curse);
        Assert.Equal(t.A.Seat, upkeep.Seat);     // still the curse controller's trigger
        Assert.Equal(t.B.Seat, upkeep.Chooser);  // but asked of the cursed player
        t.Resolve(upkeep);

        var sac = t.PendingFrom(curse);
        Assert.Equal(t.B.Seat, sac.Seat);
        t.Resolve(sac, TestGame.Pick(thug));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(thug));
        Assert.Equal(20, t.A.Life);
    }

    [Fact]
    public void CruelReality_NoCreature_EnchantedPlayerLosesFive()
    {
        var t = new TestGame(["Cruel Reality", "Golgari Thug"]);
        t.Play(t.A, "Golgari Thug");
        var curse = CurseB(t);

        t.Do(1, new NextTurnAction());
        t.Resolve(t.PendingFrom(curse));
        Assert.Equal(15, t.B.Life);
        Assert.Equal(20, t.A.Life);
        Assert.Single(t.A.Battlefield, c => c.Id.Name == "Golgari Thug");
    }

    [Fact]
    public void CruelReality_NotOnTheCasterUpkeep()
    {
        var t = new TestGame(["Cruel Reality"]);
        var curse = CurseB(t);
        t.Do(1, new NextTurnAction()); // B's turn
        t.Resolve(t.PendingFrom(curse));
        t.Do(2, new NextTurnAction()); // A's turn
        Assert.Null(t.MaybePendingFrom(curse));
    }
}
