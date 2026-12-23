namespace MagicTable.Tests;

/// <summary>"Choose a creature type. [Do something to] all creatures that aren't of the chosen type" (<see cref="OfChosenType"/>).</summary>
public class ChosenTypeSpellTests
{
    private static readonly string[] Mine = ["Llanowar Elves", "Grizzly Bears", "Sol Ring", "Darksteel Myr"];
    private static readonly string[] Theirs = ["Llanowar Elves", "Hill Giant", "Woodland Changeling", "Forest"];

    private static (TestGame T, GameCard[] A, GameCard[] B) Board(string spell)
    {
        var t = new TestGame([spell, .. Mine], Theirs);
        return (t, [.. Mine.Select(n => t.Play(t.A, n))], [.. Theirs.Select(n => t.Play(t.B, n))]);
    }

    [Theory]
    [InlineData("Kindred Dominance")]
    [InlineData("Raise the Palisade")]
    public void IsSupported(string name) => Assert.Empty(CardCoverage.Gaps(TestCards.Cards[name]));

    [Fact]
    public void KindredDominance_DestroysEveryCreatureNotOfTheType()
    {
        var (t, a, b) = Board("Kindred Dominance");
        t.Resolve(t.CastSpell(t.A, "Kindred Dominance"), [Rules.CreatureTypeId("Elf")]);

        // The Elves, the noncreature and the indestructible one stay; the Changeling is an Elf too.
        Assert.Equal([Zone.Battlefield, Zone.Graveyard, Zone.Battlefield, Zone.Battlefield], a.Select(t.ZoneOf));
        Assert.Equal([Zone.Battlefield, Zone.Graveyard, Zone.Battlefield, Zone.Battlefield], b.Select(t.ZoneOf));
    }

    [Fact]
    public void RaiseThePalisade_ReturnsEveryCreatureNotOfTheType()
    {
        var (t, a, b) = Board("Raise the Palisade");
        t.Resolve(t.CastSpell(t.A, "Raise the Palisade"), [Rules.CreatureTypeId("Giant")]);

        Assert.Equal([Zone.Hand, Zone.Hand, Zone.Battlefield, Zone.Hand], a.Select(t.ZoneOf));
        Assert.Equal([Zone.Hand, Zone.Battlefield, Zone.Battlefield, Zone.Battlefield], b.Select(t.ZoneOf));
        Assert.Contains(b[0], t.B.Hand);
    }
}
