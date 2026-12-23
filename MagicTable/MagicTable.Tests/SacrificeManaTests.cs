using MagicTable.API;

namespace MagicTable.Tests;

/// <summary>"{T}, Sacrifice a creature: Add {B}{B}." (Phyrexian Tower) and its variants: abilities whose mana goes to the pool,
/// which the automatic payment never uses by itself.</summary>
public class SacrificeManaTests
{
    private const string Tower = "Phyrexian Tower", Bears = "Grizzly Bears", Throne = "The Golden Throne";

    private static ManaPayment.Payment? Pay(TestGame t, string cost) =>
        ManaPayment.Pay(ManaPayment.Parse(cost), ManaPayment.Sources(t.G, t.A), t.A.Life);

    [Fact]
    public void Tower_SacrificesACreatureForTwoBlack()
    {
        var t = new TestGame([Tower, Bears]);
        var tower = t.Play(t.A, Tower);
        var bears = t.Play(t.A, Bears);
        t.Activate(tower, "{T}, Sacrifice a creature", TestGame.Pick(bears));
        Assert.True(tower.Tapped);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal("BB", t.A.Pool);
        Assert.NotNull(Pay(t, "{B}{B}"));
        Assert.Null(Pay(t, "{B}{B}{1}")); // tapped: no {C} too
    }

    [Fact]
    public void Tower_NeedsACreature_AndToBeUntapped()
    {
        var t = new TestGame([Tower, Bears], [Bears]);
        var tower = t.Play(t.A, Tower);
        var theirs = t.Play(t.B, Bears);
        Assert.ThrowsAny<Exception>(() => t.Activate(tower, "{T}, Sacrifice", TestGame.Pick(theirs)));
        Assert.False(tower.Tapped);
        var bears = t.Play(t.A, Bears);
        t.Do(t.A.Seat, new TapAction(tower.CardId, true, "C"));
        Assert.ThrowsAny<Exception>(() => t.Activate(tower, "{T}, Sacrifice", TestGame.Pick(bears)));
        Assert.Contains(bears, t.A.Battlefield);
        Assert.Equal("", t.A.Pool);
    }

    [Fact]
    public void Tower_TappedAutomatically_MakesOnlyColorless()
    {
        var t = new TestGame([Tower, Bears]);
        var tower = t.Play(t.A, Tower);
        t.Play(t.A, Bears);
        Assert.Equal("C", tower.Info.Produces);
        Assert.NotNull(Pay(t, "{1}"));
        Assert.Null(Pay(t, "{B}"));
        Assert.Null(Pay(t, "{2}"));
    }

    [Fact]
    public void Tower_WithWildGrowth_AddsItsManaToo()
    {
        var t = new TestGame([Tower, Bears, "Wild Growth"]);
        var tower = t.Play(t.A, Tower);
        var bears = t.Play(t.A, Bears);
        var growth = t.Play(t.A, "Wild Growth");
        t.Do(t.A.Seat, new AttachAction(growth.CardId, tower.CardId));
        t.Activate(tower, "{T}, Sacrifice", TestGame.Pick(bears));
        Assert.Equal("BBG", t.A.Pool);
    }

    [Fact]
    public void ReflectingPool_SeesTheTowersBlack()
    {
        var t = new TestGame([Tower, "Reflecting Pool"]);
        t.Play(t.A, Tower);
        t.Play(t.A, "Reflecting Pool");
        Assert.NotNull(Pay(t, "{B}{1}"));
        Assert.Null(Pay(t, "{B}{B}"));
        Assert.Null(Pay(t, "{G}"));
    }

    [Fact]
    public void Tower_IsNotAmongTheHints()
    {
        var t = new TestGame([Tower, Bears]);
        var tower = t.Play(t.A, Tower);
        t.Play(t.A, Bears);
        Assert.DoesNotContain(Advisor.For(t.G, t.A.Seat), h => h.Kind == "ability" && h.CardIds.Contains(tower.CardId));
    }

    [Fact]
    public void GoldenThrone_PicksAColorForEachMana()
    {
        var t = new TestGame([Throne, Bears]);
        var throne = t.Play(t.A, Throne);
        var bears = t.Play(t.A, Bears);
        Assert.Equal("", throne.Info.Produces);
        t.Activate(throne, "{T}, Sacrifice a creature", TestGame.Pick(bears), [1], [3], [3]);
        Assert.Equal("WBB", t.A.Pool);
        Assert.Empty(CardCoverage.Gaps(TestCards.Cards[Throne]));
    }

    [Fact]
    public void PriestOfYawgmoth_CountsTheSacrificedManaValue()
    {
        var t = new TestGame(["Priest of Yawgmoth", "Ashnod's Altar"]);
        var priest = t.Play(t.A, "Priest of Yawgmoth");
        var altar = t.Play(t.A, "Ashnod's Altar"); // {3}
        t.Activate(priest, "{T}, Sacrifice an artifact", TestGame.Pick(altar));
        Assert.Equal("BBB", t.A.Pool);
    }

    [Fact]
    public void Lumberjack_PicksAMixOfTwoColors()
    {
        var t = new TestGame(["Orcish Lumberjack", "Forest"]);
        var jack = t.Play(t.A, "Orcish Lumberjack");
        t.Lands(t.A, "Forest");
        t.Activate(jack, "{T}, Sacrifice a Forest", TestGame.Pick(t.A.Battlefield.Single(c => c.Id.Name == "Forest")), [2]);
        Assert.Equal("RRG", t.A.Pool);
    }

    [Fact]
    public void AnyOneColor_AddsThatManyOfIt()
    {
        var ability = Parser.Parse("Test Card", "Artifact", "{T}, Sacrifice an artifact: Add three mana of any one color.").Abilities.Single();
        Assert.True(ability.Supported);
        Assert.Equal(3, Assert.IsType<AddManaEffect>(ability.Effects.Single()).Times);
    }

    /// <summary>Two mana for {1}, of any colors: the automatic payment uses it like a Signet.</summary>
    [Theory]
    [InlineData("{1}, {T}: Add two mana in any combination of colors.", true)]
    [InlineData("{1}, {T}: Add two mana of any one color.", false)]
    public void PaidMana_OfAnyColors(string text, bool mixed)
    {
        var t = new TestGame(["Golgari Signet", "Island"]);
        var signet = t.Play(t.A, "Golgari Signet");
        signet.Info = GameApi.InfoFrom(TestCards.Cards["Golgari Signet"] with { Name = "Test Card", Text = text });
        t.Lands(t.A, "Island");
        Assert.NotNull(Pay(t, "{R}{R}"));
        Assert.Equal(mixed, Pay(t, "{R}{W}") != null);
        Assert.Null(Pay(t, "{3}"));
    }

    [Theory]
    [InlineData("{T}, Sacrifice another Goblin: Add {B}{R}.")]
    [InlineData("{T}, Sacrifice an artifact: Add three mana of any one color.")]
    [InlineData("{T}, Sacrifice a land: Add {R}{R}.")]
    [InlineData("{T}, Sacrifice a Swamp: Add {B}{B}{B}{B}.")]
    [InlineData("{T}, Sacrifice a Food: Add one mana of any color.")]
    [InlineData("{T}, Sacrifice a creature: Add an amount of {G} equal to the sacrificed creature's power.")]
    [InlineData("{T}, Sacrifice a black or artifact creature: Add an amount of {B} equal to the sacrificed creature's mana value.")]
    [InlineData("{B}, {T}, Sacrifice a creature: Add {C}{C}{C}.")]
    [InlineData("Secrets of the Soul — {T}, Sacrifice another creature: Add an amount of {B} equal to the sacrificed creature's mana value.")]
    [InlineData("{T}, Sacrifice X Goats: Add X mana of any one color.")]
    public void Variants_AreAbilities_NotTappedForMana(string text)
    {
        var card = TestCards.Cards["Sol Ring"] with { Name = "Test Card", Text = text };
        Assert.Empty(CardCoverage.Gaps(card));
        Assert.Equal("", GameApi.InfoFrom(card).Produces);
    }
}
