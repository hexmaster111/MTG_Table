namespace MagicTable.Tests;

/// <summary>Mana abilities that tap something else: "{T}, Tap an untapped creature you control: Add one mana of any color."</summary>
public class TapForManaTests
{
    private const string Settlement = "Holdout Settlement", Sentinel = "Jaspera Sentinel", Stalwart = "Citanul Stalwart";
    private const string Bears = "Grizzly Bears", Elves = "Llanowar Elves";

    private static ManaPayment.Payment? Pay(TestGame t, string cost) =>
        ManaPayment.Pay(ManaPayment.Parse(cost), ManaPayment.Sources(t.G, t.A), t.A.Life);

    private static int Amount(TestGame t) => ManaPayment.Amount(ManaPayment.Sources(t.G, t.A));

    [Fact]
    public void ByHand_TapsThePickedCreature()
    {
        var t = new TestGame([Settlement, Bears, Elves]);
        var land = t.Play(t.A, Settlement);
        Assert.ThrowsAny<Exception>(() => t.Activate(land, "{T}, Tap", [], [4]));
        Assert.False(land.Tapped);
        var bears = t.Play(t.A, Bears);
        var elves = t.Play(t.A, Elves);
        elves.EnteredTurn = t.G.Turn + 1; // summoning sick: its own {T} isn't used
        t.Activate(land, "{T}, Tap", TestGame.Pick(elves), [4]);
        Assert.True(land.Tapped);
        Assert.True(elves.Tapped);
        Assert.False(bears.Tapped);
        Assert.Equal("R", t.A.Pool);
    }

    [Fact]
    public void Settlement_ColorlessAlone_AnyColorWithACreature()
    {
        var t = new TestGame([Settlement, Bears], [Elves]);
        t.Play(t.A, Settlement);
        t.Play(t.B, Elves); // not yours
        Assert.NotNull(Pay(t, "{C}"));
        Assert.Null(Pay(t, "{R}"));
        var bears = t.Play(t.A, Bears);
        Assert.Empty(Pay(t, "{1}")!.Helpers); // {T}: Add {C} will do
        Assert.Equal([bears], Pay(t, "{R}")!.Helpers);
        Assert.Null(Pay(t, "{R}{1}"));
        Assert.Equal(1, Amount(t));
        bears.Tapped = true;
        Assert.Null(Pay(t, "{R}"));
    }

    [Fact]
    public void CastingASpell_TapsTheCreatureToo()
    {
        var t = new TestGame([Settlement, Bears, "Shock"]);
        var land = t.Play(t.A, Settlement);
        t.ToHand(t.A, "Shock");
        Assert.ThrowsAny<Exception>(() => t.Cast(t.A, "Shock"));
        var bears = t.Play(t.A, Bears);
        bears.EnteredTurn = t.G.Turn + 1;
        t.Cast(t.A, "Shock");
        Assert.True(land.Tapped);
        Assert.True(bears.Tapped);
        Assert.Equal("", t.A.Pool);
    }

    [Fact]
    public void TwoOfThem_NeedTwoCreatures()
    {
        var t = new TestGame([Settlement, Settlement, Bears, Bears]);
        t.Play(t.A, Settlement);
        t.Play(t.A, Settlement);
        t.Play(t.A, Bears);
        Assert.NotNull(Pay(t, "{1}{R}"));
        Assert.Null(Pay(t, "{R}{G}"));
        t.Play(t.A, Bears);
        Assert.Equal(2, Pay(t, "{R}{G}")!.Helpers.Distinct().Count());
    }

    [Fact]
    public void ACreatureIsTappedForItsManaOrForTheLand_NotBoth()
    {
        var t = new TestGame([Settlement, Elves]);
        t.Play(t.A, Settlement);
        t.Play(t.A, Elves);
        Assert.NotNull(Pay(t, "{1}{G}"));
        Assert.NotNull(Pay(t, "{R}"));
        Assert.Null(Pay(t, "{1}{R}"));
        t.Lands(t.A, "Forest");
        // The Forest pays the {G} or the {1}, and the Elves are left for the land.
        Assert.NotNull(Pay(t, "{G}{R}"));
        Assert.NotNull(Pay(t, "{1}{R}"));
        Assert.Null(Pay(t, "{1}{G}{R}"));
    }

    [Fact]
    public void Sentinel_CantTapItself()
    {
        var t = new TestGame([Sentinel, Sentinel, Bears]);
        var sentinel = t.Play(t.A, Sentinel);
        Assert.Null(Pay(t, "{1}"));
        Assert.Equal(0, Amount(t));
        Assert.ThrowsAny<Exception>(() => t.Activate(sentinel, "{T}, Tap", TestGame.Pick(sentinel), [4]));
        t.Play(t.A, Sentinel);
        Assert.NotNull(Pay(t, "{U}"));
        Assert.Null(Pay(t, "{2}")); // each would need the other
        Assert.Equal(1, Amount(t));
        t.Play(t.A, Bears);
        Assert.Null(Pay(t, "{2}"));
        sentinel.EnteredTurn = t.G.Turn + 1; // sick: it can still be tapped for the other
        Assert.NotNull(Pay(t, "{U}"));
    }

    [Fact]
    public void Stalwart_TapsAnArtifact_WithoutSacrificingIt()
    {
        var t = new TestGame([Stalwart, "Sol Ring", "Shock"]);
        t.Play(t.A, Stalwart);
        var ring = t.Play(t.A, "Sol Ring");
        t.ToHand(t.A, "Shock");
        Assert.Null(Pay(t, "{2}{R}"));
        t.Cast(t.A, "Shock");
        Assert.True(ring.Tapped);
        Assert.Contains(ring, t.A.Battlefield);
    }

    [Fact]
    public void Convoke_EachCreatureTapsOnce()
    {
        var t = new TestGame([Settlement, Sentinel, Bears, "Stoke the Flames"]); // {2}{R}{R}
        t.Play(t.A, Settlement);
        t.Play(t.A, Sentinel);
        t.Play(t.A, Bears);
        t.ToHand(t.A, "Stoke the Flames");
        t.Lands(t.A, "Mountain");
        // Four things to tap for {2}{R}{R}, and only the Mountain makes {R} without a creature.
        Assert.ThrowsAny<Exception>(() => t.Cast(t.A, "Stoke the Flames"));
        t.Lands(t.A, "Mountain");
        t.Cast(t.A, "Stoke the Flames"); // Mountains, and two of the others
        Assert.Equal(4, t.A.Battlefield.Count(c => c.Tapped));
    }
}
