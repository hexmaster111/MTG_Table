namespace MagicTable.Tests;

/// <summary>Mana abilities that cost mana: "{1}, {T}: Add {B}{G}." (the Signets), Twilight Mire, Cabal Coffers.</summary>
public class PaidManaTests
{
    private const string Signet = "Golgari Signet", Mire = "Twilight Mire", Coffers = "Cabal Coffers";

    private static ManaPayment.Payment? Pay(TestGame t, string cost) =>
        ManaPayment.Pay(ManaPayment.Parse(cost), ManaPayment.Sources(t.G, t.A), t.A.Life);

    private static string? Tapped(TestGame t, string cost) =>
        Pay(t, cost) is { } p ? string.Join(", ", p.Tapped.Select(c => c.Id.Name).Order()) : null;

    private static int Amount(TestGame t) => ManaPayment.Amount(ManaPayment.Sources(t.G, t.A));

    [Fact]
    public void Signet_ByHand_PaysAndFillsThePool()
    {
        var t = new TestGame([Signet]);
        var signet = t.Play(t.A, Signet);
        Assert.ThrowsAny<Exception>(() => t.Activate(signet, "{1}, {T}")); // nothing to pay {1} with
        Assert.False(signet.Tapped);
        t.Lands(t.A, "Island");
        t.Activate(signet, "{1}, {T}");
        Assert.True(signet.Tapped);
        Assert.True(t.A.Battlefield.Single(c => c.Id.Name == "Island").Tapped);
        Assert.Equal("BG", t.A.Pool);
        Assert.Equal("", Tapped(t, "{B}{G}") is { } names ? names.Replace(Strings.Get("mana.pool"), "").Trim(',', ' ') : null);
    }

    [Fact]
    public void Signet_NeedsManaForItsCost()
    {
        var t = new TestGame([Signet]);
        t.Play(t.A, Signet);
        Assert.Null(Pay(t, "{1}"));
        Assert.Null(Pay(t, "{B}"));
        Assert.Equal(0, Amount(t));
        t.Lands(t.A, "Island");
        Assert.Equal(2, Amount(t));
        Assert.Equal("Golgari Signet, Island", Tapped(t, "{B}{G}"));
        Assert.Equal("Golgari Signet, Island", Tapped(t, "{2}"));
        Assert.Equal("Island", Tapped(t, "{1}")); // not used when it isn't needed
        Assert.Null(Pay(t, "{B}{B}")); // one of each
        Assert.Null(Pay(t, "{U}{B}")); // the Island pays for the Signet
        Assert.Null(Pay(t, "{3}"));
    }

    [Fact]
    public void Signet_PaidWithTheLandThatIsntNeeded()
    {
        var t = new TestGame([Signet]);
        t.Play(t.A, Signet);
        t.Lands(t.A, "Swamp", "Forest");
        Assert.NotNull(Pay(t, "{B}{B}{G}")); // the Forest pays
        Assert.NotNull(Pay(t, "{B}{G}{G}")); // the Swamp pays
        Assert.Null(Pay(t, "{B}{B}{G}{G}"));
    }

    [Fact]
    public void Signets_PayForEachOther_ButNotInACircle()
    {
        var t = new TestGame([Signet, "Rakdos Signet"]);
        t.Play(t.A, Signet);
        t.Play(t.A, "Rakdos Signet");
        Assert.Null(Pay(t, "{2}"));
        t.Lands(t.A, "Island");
        Assert.Equal(3, Amount(t));
        Assert.Equal("Golgari Signet, Island, Rakdos Signet", Tapped(t, "{B}{B}{R}"));
        Assert.NotNull(Pay(t, "{1}{B}{G}"));
        Assert.Null(Pay(t, "{B}{G}{R}{1}"));
        Assert.NotNull(Pay(t, "{G}{B}{R}")); // {B} of either pays for the other
    }

    [Fact]
    public void Signet_CastsASpell()
    {
        var t = new TestGame(["Rakdos Signet", "Shock"]);
        var signet = t.Play(t.A, "Rakdos Signet");
        t.ToHand(t.A, "Shock");
        Assert.ThrowsAny<Exception>(() => t.Cast(t.A, "Shock"));
        t.Lands(t.A, "Plains");
        t.Cast(t.A, "Shock");
        Assert.True(signet.Tapped);
        Assert.True(t.A.Battlefield.Single(c => c.Id.Name == "Plains").Tapped);
    }

    [Fact]
    public void Catacombs_WithUrborg_TapsForBlackWithoutPaying()
    {
        var t = new TestGame(["Darkwater Catacombs", "Urborg, Tomb of Yawgmoth"]);
        t.Play(t.A, "Darkwater Catacombs");
        Assert.Null(Pay(t, "{B}"));
        t.Play(t.A, "Urborg, Tomb of Yawgmoth");
        Assert.NotNull(Pay(t, "{B}{B}"));
        Assert.NotNull(Pay(t, "{U}{B}"));
        Assert.Null(Pay(t, "{U}{B}{B}"));
    }

    [Fact]
    public void TwilightMire_TwoOfEither()
    {
        var t = new TestGame([Mire]);
        var mire = t.Play(t.A, Mire);
        Assert.NotNull(Pay(t, "{C}"));
        Assert.Null(Pay(t, "{B}")); // {T} alone makes {C}
        t.Lands(t.A, "Island");
        Assert.Null(Pay(t, "{B}{G}")); // {U} can't pay {B/G}
        t.Lands(t.A, "Swamp");
        foreach (var cost in new[] { "{B}{B}", "{B}{G}", "{G}{G}", "{U}{G}{G}" }) Assert.NotNull(Pay(t, cost));
        Assert.Null(Pay(t, "{B}{G}{G}"));

        t.Activate(mire, "{B/G}, {T}", [3]);
        Assert.Equal("GG", t.A.Pool);
        Assert.False(t.A.Battlefield.Single(c => c.Id.Name == "Island").Tapped);
    }

    [Fact]
    public void CabalCoffers_CountsSwamps()
    {
        var t = new TestGame([Coffers, "Urborg, Tomb of Yawgmoth"]);
        var coffers = t.Play(t.A, Coffers);
        t.Lands(t.A, "Swamp", "Swamp");
        Assert.Null(Pay(t, "{3}"));
        t.Lands(t.A, "Swamp");
        Assert.Equal(4, Amount(t));
        Assert.NotNull(Pay(t, "{B}{B}{B}{B}"));
        Assert.Null(Pay(t, "{5}"));
        t.Play(t.A, "Urborg, Tomb of Yawgmoth"); // itself, the Coffers: 5 Swamps
        Assert.NotNull(Pay(t, "{7}"));
        Assert.Null(Pay(t, "{8}"));
        t.Activate(coffers, "{2}, {T}");
        Assert.Equal("BBBBB", t.A.Pool);
    }

    [Fact]
    public void PrismaticLens_AnyColorForAPrice()
    {
        var t = new TestGame(["Prismatic Lens"]);
        var lens = t.Play(t.A, "Prismatic Lens");
        Assert.Null(Pay(t, "{R}"));
        Assert.NotNull(Pay(t, "{1}"));
        t.Lands(t.A, "Island");
        Assert.NotNull(Pay(t, "{R}"));
        Assert.Equal("Island, Prismatic Lens", Tapped(t, "{2}"));
        Assert.Null(Pay(t, "{R}{1}"));
        t.Activate(lens, "{1}, {T}", [4]);
        Assert.Equal("R", t.A.Pool);
    }

    [Fact]
    public void KnotvineMystic_IsACreature()
    {
        var t = new TestGame(["Knotvine Mystic"]);
        var mystic = t.Play(t.A, "Knotvine Mystic");
        t.Lands(t.A, "Island");
        Assert.NotNull(Pay(t, "{R}{G}{W}"));
        mystic.EnteredTurn = t.G.Turn + 1;
        Assert.Null(Pay(t, "{R}{G}{W}"));
    }

    [Fact]
    public void WildGrowth_AddsToAPaidLand()
    {
        var t = new TestGame(["Darkwater Catacombs", "Wild Growth"]);
        var land = t.Play(t.A, "Darkwater Catacombs");
        var growth = t.Play(t.A, "Wild Growth");
        t.G.Pending.Clear();
        t.Do(1, new AttachAction(growth.CardId, land.CardId));
        Assert.Null(Pay(t, "{G}")); // it can't pay for itself
        t.Lands(t.A, "Island");
        Assert.NotNull(Pay(t, "{U}{B}{G}"));
        t.Activate(land, "{1}, {T}");
        Assert.Equal("BGU", string.Concat(t.A.Pool.Order()));
    }

    [Fact]
    public void RestrictedMana_DoesntPayForASignet()
    {
        var t = new TestGame([Signet]);
        t.Play(t.A, Signet);
        t.Lands(t.A, "Island");
        var sources = ManaPayment.Sources(t.G, t.A).Select(s => s.Card.Id.Name == "Island" ? s with { Open = "" } : s).ToList();
        Assert.NotNull(ManaPayment.Pay(ManaPayment.Parse("{U}"), sources, 20));
        Assert.Null(ManaPayment.Pay(ManaPayment.Parse("{B}"), sources, 20));
    }

    [Fact]
    public void ExoticOrchard_SeesPaidColors()
    {
        var t = new TestGame(["Exotic Orchard"], ["Darkwater Catacombs"]);
        var orchard = t.Play(t.A, "Exotic Orchard");
        t.Play(t.B, "Darkwater Catacombs");
        Assert.NotNull(Pay(t, "{U}"));
        Assert.Equal("UB", orchard.LandMana);
    }

    [Fact]
    public void ManySignets_AreQuick()
    {
        var t = new TestGame([.. Enumerable.Repeat(Signet, 6), .. Enumerable.Repeat("Rakdos Signet", 6), Mire, Coffers, "Prismatic Lens"]);
        foreach (var c in t.A.Library.Where(c => c.Id.Name is Signet or "Rakdos Signet" or Mire or Coffers or "Prismatic Lens").ToList()) t.Play(t.A, c);
        t.Lands(t.A, "Island", "Swamp");
        Assert.NotNull(Pay(t, "{3}{B}{B}{G}{R}"));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(Pay(t, "{W}{W}{G}{R}{R}{B}"));
        Assert.True(clock.ElapsedMilliseconds < 2000, $"{clock.ElapsedMilliseconds} ms");
    }
}
