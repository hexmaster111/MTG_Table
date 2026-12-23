namespace MagicTable.Tests;

/// <summary>"When that mana is spent to cast ...": a trigger of the card whose mana paid for the spell (Rules.ManaSpentOn).</summary>
public class ManaSpentTests
{
    /// <summary>Path of Ancestry as the only land, and <paramref name="commander"/> in the command zone.</summary>
    private static (TestGame T, GameCard Path) Path(string commander, params string[] others)
    {
        var t = new TestGame(["Path of Ancestry", commander, .. others]);
        var path = t.Play(t.A, "Path of Ancestry");
        path.Tapped = false;
        t.MoveTo(t.A, t.Unused(t.A, commander), Zone.Command).IsCommander = true;
        return (t, path);
    }

    [Fact]
    public void PathOfAncestry_ScriesWhenItPaysForACreatureOfTheCommandersType()
    {
        var (t, path) = Path("Elvish Mystic", "Llanowar Elves", "Forest", "Mountain", "Hill Giant");
        t.Cast(t.A, "Llanowar Elves");
        Assert.True(path.Tapped);
        var scry = t.PendingFrom(path);
        Assert.True(scry.Of.Supported);
        var top = t.A.Library[0];
        t.Resolve(scry, TestGame.Pick(top));
        Assert.Same(top, t.A.Library[^1]);
        Assert.Null(t.MaybePendingFrom(path));
    }

    [Fact]
    public void PathOfAncestry_NotForAnotherTypeOrWithoutACommander()
    {
        var (t, path) = Path("Hill Giant", "Llanowar Elves", "Lightning Bolt");
        t.Cast(t.A, "Llanowar Elves");
        Assert.True(path.Tapped);
        Assert.Null(t.MaybePendingFrom(path));
        path.Tapped = false;
        t.Cast(t.A, "Lightning Bolt"); // not a creature spell
        Assert.True(path.Tapped);
        Assert.Null(t.MaybePendingFrom(path));

        t = new TestGame(["Path of Ancestry", "Llanowar Elves"]);
        path = t.Play(t.A, "Path of Ancestry");
        path.Tapped = false;
        t.Cast(t.A, "Llanowar Elves");
        Assert.Null(t.MaybePendingFrom(path));
    }

    [Fact]
    public void PathOfAncestry_NotWhenOtherManaPaid()
    {
        var (t, path) = Path("Elvish Mystic", "Llanowar Elves", "Forest");
        t.Lands(t.A, "Forest");
        t.Cast(t.A, "Llanowar Elves");
        Assert.False(path.Tapped);
        Assert.Null(t.MaybePendingFrom(path));
    }

    [Fact]
    public void PathOfAncestry_CastingTheCommanderItselfCounts()
    {
        var (t, path) = Path("Elvish Mystic");
        t.TurnOf(t.A.Seat);
        t.Do(t.A.Seat, new CastAction(t.Card(t.A, "Elvish Mystic").CardId));
        Assert.NotNull(t.MaybePendingFrom(path));
    }

    [Fact]
    public void SharesCreatureType_ChangelingAndFaceDown()
    {
        var t = new TestGame(["Woodland Changeling", "Llanowar Elves", "Hill Giant", "Forest"]);
        GameCard changeling = t.Card(t.A, "Woodland Changeling"), elf = t.Card(t.A, "Llanowar Elves"), giant = t.Card(t.A, "Hill Giant");
        Assert.True(Rules.SharesCreatureType(changeling, elf));
        Assert.True(Rules.SharesCreatureType(giant, changeling));
        Assert.False(Rules.SharesCreatureType(giant, elf));
        Assert.False(Rules.SharesCreatureType(changeling, t.Card(t.A, "Forest")));
        elf.FaceDown = true;
        Assert.False(Rules.SharesCreatureType(changeling, elf));
    }

    [Fact]
    public void PyromancersGoggles_CopiesTheRedSpellItPaidFor()
    {
        var t = new TestGame(["Pyromancer's Goggles", "Lightning Bolt"]);
        var goggles = t.Play(t.A, "Pyromancer's Goggles");
        t.Cast(t.A, "Lightning Bolt");
        var life = t.B.Life;
        Assert.True(t.PendingFrom(goggles).Of.Supported);
        t.Resolve(goggles);
        var bolt = t.Card(t.A, "Lightning Bolt");
        while (t.MaybePendingFrom(bolt) is { } p) t.Resolve(p, TestGame.PlayerChoice(t.B));
        Assert.Equal(life - 6, t.B.Life);
    }
}
