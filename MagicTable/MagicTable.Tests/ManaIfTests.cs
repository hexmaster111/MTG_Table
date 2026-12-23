namespace MagicTable.Tests;

/// <summary>"{T}: Add {W} or {B}. Activate only if you control a Swamp." (Tainted Field) and the like.</summary>
public class ManaIfTests
{
    private static int Mana(TestGame t, GamePlayer p) => ManaPayment.Amount(ManaPayment.Sources(t.G, p));

    private static bool CanPay(TestGame t, GamePlayer p, string cost) =>
        ManaPayment.Pay(ManaPayment.Parse(cost), ManaPayment.Sources(t.G, p), p.Life) != null;

    private static string Makes(TestGame t, GameCard c) => ManaPayment.Produces(c, ManaPayment.AllLandTypes(t.G));

    [Fact]
    public void TaintedField_NeedsASwampForColors()
    {
        var t = new TestGame(["Tainted Field", "Swamp"], ["Swamp"]);
        var field = t.Play(t.A, "Tainted Field");
        t.Play(t.B, "Swamp"); // not yours
        Assert.Equal("C", Makes(t, field));
        Assert.True(CanPay(t, t.A, "{1}"));
        Assert.True(CanPay(t, t.A, "{C}"));
        Assert.False(CanPay(t, t.A, "{W}"));
        Assert.False(CanPay(t, t.A, "{B}"));

        var swamp = t.Play(t.A, "Swamp");
        Assert.Equal("WBC", Makes(t, field));
        Assert.Equal(2, Mana(t, t.A));
        Assert.True(CanPay(t, t.A, "{W}{B}"));
        Assert.True(CanPay(t, t.A, "{C}{B}"));
        Assert.False(CanPay(t, t.A, "{W}{W}"));
        swamp.Tapped = true; // a tapped one is still controlled
        Assert.True(CanPay(t, t.A, "{W}"));

        t.MoveTo(t.A, swamp, Zone.Graveyard);
        Assert.Equal("C", Makes(t, field));
        Assert.False(CanPay(t, t.A, "{W}"));
    }

    [Fact]
    public void TaintedField_CastsASpellWithItsColor()
    {
        var t = new TestGame(["Tainted Field", "Swamp", "Swords to Plowshares"], ["Grizzly Bears"]);
        t.Play(t.B, "Grizzly Bears");
        var field = t.Play(t.A, "Tainted Field");
        t.ToHand(t.A, "Swords to Plowshares"); // {W}
        Assert.ThrowsAny<Exception>(() => t.Cast(t.A, "Swords to Plowshares"));
        Assert.False(field.Tapped);
        t.Play(t.A, "Swamp");
        t.Cast(t.A, "Swords to Plowshares");
        Assert.True(field.Tapped);
    }

    /// <summary>Every land is a Swamp, this one too.</summary>
    [Fact]
    public void TaintedField_WithUrborg()
    {
        var t = new TestGame(["Tainted Field"], ["Urborg, Tomb of Yawgmoth"]);
        t.Play(t.A, "Tainted Field");
        Assert.False(CanPay(t, t.A, "{W}"));
        t.Play(t.B, "Urborg, Tomb of Yawgmoth");
        Assert.True(CanPay(t, t.A, "{W}"));
    }

    /// <summary>What a land could produce doesn't depend on whether the ability can be activated.</summary>
    [Fact]
    public void ExoticOrchard_SeesTheColorsWithoutASwamp()
    {
        var t = new TestGame(["Exotic Orchard"], ["Tainted Field"]);
        var orchard = t.Play(t.A, "Exotic Orchard");
        t.Play(t.B, "Tainted Field");
        Assert.Equal("WB", orchard.LandMana);
    }

    [Fact]
    public void TempleOfTheFalseGod_NeedsFiveLands()
    {
        var t = new TestGame(["Temple of the False God", "Plains", "Plains", "Plains", "Plains"]);
        var temple = t.Play(t.A, "Temple of the False God");
        for (var i = 0; i < 3; i++) t.Play(t.A, "Plains");
        Assert.Equal(3, Mana(t, t.A));
        Assert.Equal(0, ManaPayment.MadeBy(t.G, temple));
        Assert.False(CanPay(t, t.A, "{4}"));
        t.Play(t.A, "Plains"); // the Temple counts itself
        Assert.Equal(6, Mana(t, t.A));
        Assert.Equal(2, ManaPayment.MadeBy(t.G, temple));
        Assert.True(CanPay(t, t.A, "{C}{C}{W}"));
    }

    [Fact]
    public void NimbusMaze_EachColorHasItsOwnCondition()
    {
        var t = new TestGame(["Nimbus Maze", "Island", "Plains"]);
        var maze = t.Play(t.A, "Nimbus Maze");
        Assert.Equal("C", Makes(t, maze));
        t.Play(t.A, "Island");
        Assert.Equal("WC", Makes(t, maze));
        t.Play(t.A, "Plains");
        Assert.Equal("WUC", Makes(t, maze));
    }

    [Fact]
    public void MoxOpal_NeedsThreeArtifacts()
    {
        var t = new TestGame(["Mox Opal", "Sol Ring", "Sol Ring"]);
        var mox = t.Play(t.A, "Mox Opal");
        t.Play(t.A, "Sol Ring");
        Assert.Equal("", Makes(t, mox));
        Assert.Equal(2, Mana(t, t.A));
        t.Play(t.A, "Sol Ring");
        Assert.Equal("*", Makes(t, mox));
        Assert.True(CanPay(t, t.A, "{4}{U}"));
    }

    [Fact]
    public void WhispererOfTheWilds_MakesTwoWithPowerFour()
    {
        var t = new TestGame(["Whisperer of the Wilds", "Serra Angel"]);
        t.Play(t.A, "Whisperer of the Wilds");
        Assert.Equal(1, Mana(t, t.A));
        t.Play(t.A, "Serra Angel");
        Assert.True(CanPay(t, t.A, "{G}{G}"));
    }
}
