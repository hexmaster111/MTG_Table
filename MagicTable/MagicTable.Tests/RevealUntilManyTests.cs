namespace MagicTable.Tests;

/// <summary>"Reveal cards from the top of your library until you reveal X ... cards" (<see cref="RevealUntilManyEffect"/>).</summary>
public class RevealUntilManyTests
{
    /// <summary>Puts these on top of the player's library, in this order.</summary>
    private static GameCard[] Stack(TestGame t, params string[] names)
    {
        List<GameCard> cards = [];
        foreach (var n in names)
        {
            var c = t.A.Library.First(l => l.Id.Name == n);
            t.A.Library.Remove(c);
            cards.Add(c);
        }
        t.A.Library.InsertRange(0, cards);
        return [.. cards];
    }

    private static int[] Type(string type) => [Rules.CreatureTypeId(type)];

    [Fact]
    public void KindredSummons_IsSupported() => Assert.Empty(CardCoverage.Gaps(TestCards.Cards["Kindred Summons"]));

    [Fact]
    public void KindredSummons_PutsAsManyOfTheTypeAsYouControl()
    {
        var t = new TestGame(["Kindred Summons", "Llanowar Elves", "Llanowar Elves", "Llanowar Elves", "Llanowar Elves", "Woodland Changeling", "Grizzly Bears", "Hill Giant"], ["Llanowar Elves"]);
        t.Play(t.A, "Llanowar Elves");
        t.Play(t.A, "Llanowar Elves");
        t.Play(t.A, "Hill Giant");
        t.Play(t.B, "Llanowar Elves"); // not yours: X is 2
        var spell = t.CastSpell(t.A, "Kindred Summons");
        var top = Stack(t, "Grizzly Bears", "Woodland Changeling", "Forest", "Llanowar Elves", "Llanowar Elves");
        var size = t.A.Library.Count;
        t.Resolve(spell, Type("Elf"));

        Assert.Equal([Zone.Library, Zone.Battlefield, Zone.Library, Zone.Battlefield, Zone.Library], top.Select(t.ZoneOf));
        Assert.All([top[1], top[3]], c => { Assert.Contains(c, t.A.Battlefield); Assert.False(c.Tapped); });
        Assert.Equal(size - 2, t.A.Library.Count);
        Assert.False(t.A.Library.Take(3).SequenceEqual([top[0], top[2], top[4]])); // shuffled
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void KindredSummons_TooFewInTheLibrary_PutsAllOfThem()
    {
        var t = new TestGame(["Kindred Summons", "Llanowar Elves", "Llanowar Elves", "Llanowar Elves", "Grizzly Bears"]);
        t.Play(t.A, "Llanowar Elves");
        t.Play(t.A, "Llanowar Elves");
        var size = t.A.Library.Count;
        t.Resolve(t.CastSpell(t.A, "Kindred Summons"), Type("Elf"));

        Assert.Equal(3, t.A.Battlefield.Count(c => c.Id.Name == "Llanowar Elves"));
        Assert.Equal(size - 2, t.A.Library.Count); // the spell and the Elves
    }

    [Fact]
    public void KindredSummons_NoneOfTheTypeControlled_PutsNothing()
    {
        var t = new TestGame(["Kindred Summons", "Llanowar Elves", "Grizzly Bears"]);
        t.Play(t.A, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Kindred Summons"), Type("Elf"));

        Assert.Single(t.A.Battlefield);
    }

    [Fact]
    public void OpenTheWay_PutsXLandsTapped_AndTheRestOnTheBottom()
    {
        var t = new TestGame(["Open the Way", "Grizzly Bears", "Hill Giant"]);
        var c = t.Unused(t.A, "Open the Way");
        t.MoveTo(t.A, c, Zone.Graveyard);
        var top = Stack(t, "Grizzly Bears", "Forest", "Hill Giant", "Island", "Swamp");
        // Its other line ("X can't be greater than ...") is by hand, so the spell doesn't resolve by itself: only this effect.
        var effect = TestGame.AbilityOf("Open the Way", "X can't").Effects.OfType<RevealUntilManyEffect>().Single();
        effect.Apply(new EffectContext { G = t.G, Seat = t.A.Seat, Source = c, Answers = [], Seed = 7, X = 2 });

        Assert.Equal([Zone.Library, Zone.Battlefield, Zone.Library, Zone.Battlefield, Zone.Library], top.Select(t.ZoneOf));
        Assert.True(top[1].Tapped && top[3].Tapped);
        Assert.Same(top[4], t.A.Library[0]);
        Assert.Equal(new[] { top[0], top[2] }.ToHashSet(), t.A.Library.TakeLast(2).ToHashSet());
    }

    [Fact]
    public void TheRingGoesSouth_CountsLegendaryCreatures()
    {
        var a = TestGame.AbilityOf("The Ring Goes South", "The Ring tempts you");
        var at = Array.FindIndex(a.Effects, e => e is RevealUntilManyEffect);
        Assert.True(((RevealUntilManyEffect)a.Effects[at]).Tapped);
        var x = Assert.IsType<RecountXEffect>(a.Effects[at - 1]).From;

        var t = new TestGame(["Felidar Sovereign", "Jiang Yanggu, Never Alone", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.Equal(0, Rules.CountX(t.G, t.A.Seat, x, bears));
        t.Play(t.A, "Jiang Yanggu, Never Alone");
        Assert.Equal(1, Rules.CountX(t.G, t.A.Seat, x, bears));
    }
}
