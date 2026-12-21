namespace MagicTable.Tests;

/// <summary>The cards of the mschf deck (Storage/Decks "mschf_BG") the engine didn't run before.</summary>
public class MschfDeckTests
{
    [Fact]
    public void WitchsOven_OneFood_TwoForToughnessFourOrMore()
    {
        var t = new TestGame(["Witch's Oven", "Grizzly Bears", "Serra Angel"]);
        var oven = t.Play(t.A, "Witch's Oven");
        var bears = t.Play(t.A, "Grizzly Bears");
        var angel = t.Play(t.A, "Serra Angel");
        Assert.All(Rules.Abilities(oven), a => Assert.True(a.Supported));

        t.Activate(oven, "{T}, Sacrifice a creature", TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(1, t.A.Battlefield.Count(c => c.Id.Name == "Food"));

        oven.Tapped = false;
        t.Activate(oven, "{T}, Sacrifice a creature", TestGame.Pick(angel));
        Assert.Equal(3, t.A.Battlefield.Count(c => c.Id.Name == "Food"));
    }

    [Fact]
    public void TendershootDryad_Ascend_SaprolingsGetTwoTwo_OnceTenPermanents()
    {
        var t = new TestGame(["Tendershoot Dryad"]);
        var dryad = t.Play(t.A, "Tendershoot Dryad");
        Assert.All(Rules.Abilities(dryad), a => Assert.True(a.Supported));
        t.Do(1, new NextTurnAction()); // B's upkeep: A still gets one
        t.Resolve(t.PendingFrom(dryad));
        var saproling = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal(1, t.Power(saproling));

        // Dryad + Saproling + 7 lands: nine permanents, no blessing yet.
        foreach (var f in t.A.Library.Where(c => c.Id.Name is "Forest" or "Swamp").Take(7).ToList()) t.Play(t.A, f);
        Assert.False(t.A.CityBlessing);
        Assert.Equal(1, t.Power(saproling));

        // The tenth.
        t.Play(t.A, t.A.Library.First(c => c.Id.Name == "Forest"));
        Assert.True(t.A.CityBlessing);
        Assert.Equal(3, t.Power(saproling));
        Assert.Equal(3, t.Toughness(saproling));

        // For the rest of the game: losing permanents keeps it.
        foreach (var l in t.A.Battlefield.Where(c => c.IsLand).ToList()) t.MoveTo(t.A, l, Zone.Graveyard);
        Assert.True(t.A.CityBlessing);
        Assert.Equal(3, t.Power(saproling));
    }

    [Fact]
    public void Shriekmaw_Fear_OnlyArtifactOrBlackCreaturesBlock()
    {
        var t = new TestGame(["Shriekmaw"], ["Grizzly Bears", "Ornithopter", "Shriekmaw"]);
        var maw = t.Play(t.A, "Shriekmaw");
        Assert.True(Rules.HasKeyword(t.G, maw, "fear"));
        Assert.NotNull(Rules.CantBlock(t.G, maw, t.Play(t.B, "Grizzly Bears"), t.B));
        Assert.Null(Rules.CantBlock(t.G, maw, t.Play(t.B, "Ornithopter"), t.B));
        Assert.Null(Rules.CantBlock(t.G, maw, t.Play(t.B, "Shriekmaw"), t.B));
    }

    [Fact]
    public void KrosanGrip_SplitSecond_NoSpellsOrAbilitiesUntilItResolves()
    {
        var t = new TestGame(["Giant Growth", "Witch's Oven", "Grizzly Bears"], ["Krosan Grip"]);
        t.AllLands(t.A);
        var oven = t.Play(t.A, "Witch's Oven");
        var bears = t.Play(t.A, "Grizzly Bears");
        var grip = t.CastSpell(t.B, "Krosan Grip");
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Giant Growth"));
        Assert.Throws<GameRuleException>(() => t.Activate(oven, "{T}, Sacrifice a creature", TestGame.Pick(bears)));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));

        t.Resolve(t.PendingFrom(grip), TestGame.Pick(oven));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(oven));
        t.Cast(t.A, "Giant Growth"); // the stack is clear again
    }
}
