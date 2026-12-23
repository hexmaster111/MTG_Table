using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Mana abilities that cost only the tap, for an amount counted from the game: "{T}: Add X mana of any one color,
/// where X is the number of Allies you control."</summary>
public class CountedManaTests
{
    private const string Druid = "Harabaz Druid", Changeling = "Fire-Belly Changeling", Bears = "Grizzly Bears";

    private static ManaPayment.Payment? Pay(TestGame t, string cost) =>
        ManaPayment.Pay(ManaPayment.Parse(cost), ManaPayment.Sources(t.G, t.A), t.A.Life);

    private static int Amount(TestGame t) => ManaPayment.Amount(ManaPayment.Sources(t.G, t.A));

    [Fact]
    public void HarabazDruid_ByHand_AddsOnePerAlly()
    {
        var t = new TestGame([Druid, Changeling, Bears], [Changeling]);
        var druid = t.Play(t.A, Druid);
        t.Play(t.A, Bears);
        t.Play(t.B, Changeling); // not yours
        t.Play(t.A, Changeling); // every creature type
        t.Activate(druid, "{T}: Add X", [3]);
        Assert.True(druid.Tapped);
        Assert.Equal("BB", t.A.Pool);
    }

    [Fact]
    public void HarabazDruid_PaysAutomatically_OneColorPerTap()
    {
        var t = new TestGame([Druid, Druid, Changeling]);
        var druid = t.Play(t.A, Druid);
        Assert.Equal(1, Amount(t));
        Assert.NotNull(Pay(t, "{G}"));
        Assert.Null(Pay(t, "{2}"));
        t.Play(t.A, Changeling);
        Assert.Equal(2, Amount(t));
        Assert.NotNull(Pay(t, "{U}{U}"));
        Assert.Null(Pay(t, "{U}{R}")); // any one color
        Assert.Null(Pay(t, "{3}"));
        t.Play(t.A, Druid);
        Assert.Equal(6, Amount(t));
        Assert.NotNull(Pay(t, "{U}{U}{U}{R}{R}{R}"));
        Assert.Null(Pay(t, "{U}{R}{W}"));
        druid.Tapped = true;
        Assert.Equal(3, Amount(t));
    }

    [Fact]
    public void HarabazDruid_SummoningSick_MakesNothing()
    {
        var t = new TestGame([Druid]);
        var druid = t.Play(t.A, Druid);
        druid.EnteredTurn = t.G.Turn + 1;
        Assert.Null(Pay(t, "{1}"));
        Assert.ThrowsAny<Exception>(() => t.Activate(druid, "{T}: Add X", [3]));
        Assert.Equal("", t.A.Pool);
    }

    [Fact]
    public void ElvishArchdruid_CountsElves()
    {
        var t = new TestGame(["Elvish Archdruid", "Llanowar Elves", Bears]);
        var archdruid = t.Play(t.A, "Elvish Archdruid");
        t.Play(t.A, Bears);
        t.Play(t.A, "Llanowar Elves");
        Assert.Equal(3, Amount(t));
        Assert.NotNull(Pay(t, "{G}{G}{G}"));
        Assert.Null(Pay(t, "{4}"));
        t.Activate(archdruid, "{T}: Add {G}");
        Assert.Equal("GG", t.A.Pool);
    }

    [Theory]
    [InlineData("Viridian Joiner", 1)]
    [InlineData("Kami of Whispered Hopes", 1)]
    public void ItsOwnPower_WithCounters(string name, int power)
    {
        var t = new TestGame([name]);
        var c = t.Play(t.A, name);
        Assert.Equal(power, Amount(t));
        c.Counters["+1/+1"] = 2;
        Assert.Equal(power + 2, Amount(t));
        Assert.NotNull(Pay(t, "{G}{G}{G}"));
        Assert.Null(Pay(t, "{5}"));
        if (name == "Viridian Joiner") t.Activate(c, "{T}: Add");
        else t.Activate(c, "{T}: Add", [5]);
        Assert.Equal(new string('G', power + 2), t.A.Pool);
    }

    [Fact]
    public void NoPower_NoMana()
    {
        var t = new TestGame(["Viridian Joiner"]);
        t.Play(t.A, "Viridian Joiner").Counters["-1/-1"] = 1;
        Assert.Equal(0, Amount(t));
        Assert.Null(Pay(t, "{G}"));
    }
}
