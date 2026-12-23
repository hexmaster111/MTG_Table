namespace MagicTable.Tests;

/// <summary>"{T}: Add one mana of any color that a land an opponent controls could produce." (Exotic Orchard) and the like.</summary>
public class LandManaTests
{
    private static string Makes(TestGame t, GameCard c) => ManaPayment.Produces(c, ManaPayment.AllLandTypes(t.G));

    private static bool CanPay(TestGame t, GamePlayer p, string cost) =>
        ManaPayment.Pay(ManaPayment.Parse(cost), ManaPayment.Sources(t.G, p), p.Life) != null;

    [Fact]
    public void ExoticOrchard_MakesOnlyTheColorsOfOpponentsLands()
    {
        var t = new TestGame(["Exotic Orchard"], ["Shivan Reef"]);
        var orchard = t.Play(t.A, "Exotic Orchard");
        t.Lands(t.A, "Forest");
        Assert.Equal("", Makes(t, orchard)); // its controller's own lands don't count
        Assert.False(CanPay(t, t.A, "{1}{G}"));

        t.Lands(t.B, "Swamp");
        Assert.Equal("B", Makes(t, orchard));
        Assert.True(CanPay(t, t.A, "{B}{G}"));
        Assert.False(CanPay(t, t.A, "{G}{G}"));

        var reef = t.Play(t.B, "Shivan Reef"); // {C} isn't a color
        Assert.Equal("UBR", Makes(t, orchard));
        t.Do(2, new TapAction(reef.CardId, true)); // tapped: it still could
        Assert.Equal("UBR", Makes(t, orchard));
        t.MoveTo(t.B, reef, Zone.Graveyard);
        Assert.Equal("B", Makes(t, orchard));
    }

    [Fact]
    public void ExoticOrchard_CastsASpellWithAnOpponentsColor()
    {
        var t = new TestGame(["Exotic Orchard", "Shock"], []);
        var orchard = t.Play(t.A, "Exotic Orchard");
        t.ToHand(t.A, "Shock");
        t.Lands(t.B, "Island");
        Assert.ThrowsAny<Exception>(() => t.Cast(t.A, "Shock"));
        t.Lands(t.B, "Mountain");
        t.Cast(t.A, "Shock");
        Assert.True(orchard.Tapped);
    }

    [Fact]
    public void LandsThatLookAtEachOther()
    {
        var t = new TestGame(["Exotic Orchard", "Fellwar Stone"], ["Exotic Orchard", "Reflecting Pool"]);
        var mine = t.Play(t.A, "Exotic Orchard");
        var theirs = t.Play(t.B, "Exotic Orchard");
        var pool = t.Play(t.B, "Reflecting Pool");
        Assert.Equal(("", "", ""), (Makes(t, mine), Makes(t, theirs), Makes(t, pool)));

        // Their Orchard sees the Forest, their Pool sees their Orchard, and mine (and the Stone) sees them both.
        t.Lands(t.A, "Forest");
        var stone = t.Play(t.A, "Fellwar Stone");
        Assert.Equal(("G", "G", "G", "G"), (Makes(t, mine), Makes(t, theirs), Makes(t, pool), Makes(t, stone)));
    }

    [Fact]
    public void AnyColor_FromCavernOfSoulsAndUrborg()
    {
        var t = new TestGame(["Exotic Orchard", "Fellwar Stone"], ["Cavern of Souls", "Urborg, Tomb of Yawgmoth"]);
        var stone = t.Play(t.A, "Fellwar Stone");
        t.Play(t.B, "Urborg, Tomb of Yawgmoth");
        Assert.Equal("B", Makes(t, stone));
        t.Play(t.B, "Cavern of Souls");
        Assert.Equal("*", Makes(t, stone));
    }

    [Fact]
    public void ReflectingPool_MakesColorlessToo()
    {
        var t = new TestGame(["Reflecting Pool", "Wastes"], []);
        var pool = t.Play(t.A, "Reflecting Pool");
        t.Lands(t.B, "Forest");
        t.Play(t.A, "Wastes");
        Assert.Equal("C", Makes(t, pool));
        t.Lands(t.A, "Plains");
        Assert.Equal("WC", Makes(t, pool));
    }

    [Fact]
    public void OnlyTheLandsItNames()
    {
        var t = new TestGame(["Gond Gate", "Star Compass", "Azorius Guildgate"], []);
        var gate = t.Play(t.A, "Gond Gate");
        var compass = t.Play(t.A, "Star Compass");
        t.Lands(t.A, "Forest");
        Assert.Equal(("C", "G"), (Makes(t, gate), Makes(t, compass)));
        t.Play(t.A, "Azorius Guildgate");
        Assert.Equal(("WUC", "G"), (Makes(t, gate), Makes(t, compass)));
    }

    [Fact]
    public void HorizonOfProgress_CostsLife()
    {
        var t = new TestGame(["Horizon of Progress"], []);
        var horizon = t.Play(t.A, "Horizon of Progress");
        t.Lands(t.A, "Forest");
        t.Do(1, new TapAction(horizon.CardId, true, "G"));
        Assert.Equal(19, t.A.Life);
        t.Do(1, new TapAction(horizon.CardId, false));
        Assert.Equal(1, ManaPayment.Pay(ManaPayment.Parse("{G}{G}"), ManaPayment.Sources(t.G, t.A), t.A.Life)!.Life);
    }
}
