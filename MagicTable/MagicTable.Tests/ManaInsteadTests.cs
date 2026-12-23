namespace MagicTable.Tests;

/// <summary>"{T}: Add {G}. If you control four or more creatures, add {G}{G} instead." (Leafkin Druid) and the like.</summary>
public class ManaInsteadTests
{
    private static int Mana(TestGame t, GamePlayer p) => ManaPayment.Amount(ManaPayment.Sources(t.G, p));

    private static bool CanPay(TestGame t, GamePlayer p, string cost) =>
        ManaPayment.Pay(ManaPayment.Parse(cost), ManaPayment.Sources(t.G, p), p.Life) != null;

    [Fact]
    public void LeafkinDruid_MakesTwoWithFourCreatures()
    {
        var t = new TestGame(["Leafkin Druid", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears", "Sol Ring"], ["Grizzly Bears", "Hill Giant"]);
        var druid = t.Play(t.A, "Leafkin Druid");
        t.Play(t.A, "Grizzly Bears");
        t.Play(t.A, "Grizzly Bears");
        t.Play(t.B, "Grizzly Bears"); // not yours
        t.Play(t.B, "Hill Giant");
        Assert.Equal(1, Mana(t, t.A));
        Assert.False(CanPay(t, t.A, "{G}{G}"));

        var fourth = t.Play(t.A, "Grizzly Bears"); // the Druid counts itself
        Assert.Equal("GG", druid.InsteadUnits);
        Assert.Equal(2, ManaPayment.MadeBy(t.G, druid));
        Assert.True(CanPay(t, t.A, "{G}{G}"));
        Assert.False(CanPay(t, t.A, "{2}{G}"));

        t.MoveTo(t.A, fourth, Zone.Graveyard);
        Assert.Equal("", druid.InsteadUnits);
        Assert.Equal(1, Mana(t, t.A));
    }

    [Fact]
    public void LeafkinDruid_CastsATwoManaSpellAlone()
    {
        var t = new TestGame(["Leafkin Druid", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears"]);
        var druid = t.Play(t.A, "Leafkin Druid");
        t.Play(t.A, "Grizzly Bears");
        t.Play(t.A, "Grizzly Bears");
        var hand = t.ToHand(t.A, "Grizzly Bears"); // {1}{G}
        Assert.ThrowsAny<Exception>(() => t.Cast(t.A, "Grizzly Bears"));
        Assert.False(druid.Tapped);
        t.Play(t.A, "Grizzly Bears");
        t.Cast(t.A, "Grizzly Bears");
        Assert.True(druid.Tapped);
        Assert.NotEqual(Zone.Hand, t.ZoneOf(hand));
    }

    [Fact]
    public void RaucousAudience_NeedsPowerFour()
    {
        var t = new TestGame(["Raucous Audience", "Grizzly Bears", "Serra Angel"]);
        t.Play(t.A, "Raucous Audience");
        t.Play(t.A, "Grizzly Bears");
        Assert.Equal(1, Mana(t, t.A));
        t.Play(t.A, "Serra Angel");
        Assert.True(CanPay(t, t.A, "{G}{G}"));
    }

    [Fact]
    public void UrzasLands_NeedAllThree()
    {
        var t = new TestGame(["Urza's Mine", "Urza's Mine", "Urza's Power Plant", "Urza's Tower"], ["Urza's Tower"]);
        var mine = t.Play(t.A, "Urza's Mine");
        t.Play(t.A, "Urza's Mine");
        var plant = t.Play(t.A, "Urza's Power Plant");
        t.Play(t.B, "Urza's Tower");
        Assert.Equal(3, Mana(t, t.A));
        var tower = t.Play(t.A, "Urza's Tower");
        Assert.Equal(("CC", "CC", "CCC"), (mine.InsteadUnits, plant.InsteadUnits, tower.InsteadUnits));
        Assert.Equal(9, Mana(t, t.A));
        Assert.Equal(1, Mana(t, t.B));
    }

    [Fact]
    public void UrzasTower_NotWithAnUlamogsPowerPlant()
    {
        var t = new TestGame(["Urza's Mine", "Processing Plant", "Urza's Tower"]);
        var tower = t.Play(t.A, "Urza's Tower");
        t.Play(t.A, "Urza's Mine");
        t.Play(t.A, "Processing Plant");
        Assert.Equal("", tower.InsteadUnits);
    }

    /// <summary>The same kind of condition on a static ability.</summary>
    [Fact]
    public void JorKadeen_NeedsThreeArtifacts()
    {
        var t = new TestGame(["Jor Kadeen, the Prevailer", "Grizzly Bears", "Sol Ring", "Sol Ring", "Sol Ring"]);
        t.Play(t.A, "Jor Kadeen, the Prevailer");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Play(t.A, "Sol Ring");
        t.Play(t.A, "Sol Ring");
        Assert.Equal((2, 2), (t.Power(bears), t.Toughness(bears)));
        t.Play(t.A, "Sol Ring");
        Assert.Equal((5, 2), (t.Power(bears), t.Toughness(bears)));
    }
}
