namespace MagicTable.Tests;

/// <summary>"Spend this mana only to cast ..., and that spell can't be countered" (Payment.ForSpell, Rules.ManaSpentOn).</summary>
public class UncounterableManaTests
{
    private static (TestGame T, GameCard Cavern) Cavern(string type, params string[] others)
    {
        var t = new TestGame(["Cavern of Souls", .. others], ["Counterspell"]);
        var cavern = t.Play(t.A, "Cavern of Souls");
        t.Resolve(cavern, [Rules.CreatureTypeId(type)]);
        return (t, cavern);
    }

    /// <summary>Counter the spell just cast: whether it is still there.</summary>
    private static bool Survives(TestGame t, string name)
    {
        var card = t.Card(t.A, name);
        t.Resolve(t.CastSpell(t.B, "Counterspell"), TestGame.Pick(card));
        return t.ZoneOf(card) == Zone.Battlefield;
    }

    [Fact]
    public void CavernOfSouls_SpellOfTheChosenTypeCantBeCountered()
    {
        Assert.Empty(CardCoverage.Gaps(TestCards.Cards["Cavern of Souls"]));
        var (t, cavern) = Cavern("Elf", "Llanowar Elves");
        Assert.Contains("can't be countered", t.Cast(t.A, "Llanowar Elves"));
        Assert.True(cavern.Tapped);
        Assert.True(Survives(t, "Llanowar Elves"));
    }

    [Fact]
    public void CavernOfSouls_PayingGenericManaCountsToo()
    {
        var (t, cavern) = Cavern("Bear", "Grizzly Bears", "Forest");
        t.Lands(t.A, "Forest");
        t.Cast(t.A, "Grizzly Bears");
        Assert.True(cavern.Tapped);
        Assert.True(Survives(t, "Grizzly Bears"));
    }

    [Fact]
    public void CavernOfSouls_AnotherTypeCanBeCountered()
    {
        var (t, cavern) = Cavern("Elf", "Grizzly Bears", "Llanowar Elves", "Forest");
        t.Lands(t.A, "Forest");
        t.Cast(t.A, "Grizzly Bears"); // its {C}
        Assert.True(cavern.Tapped);
        Assert.False(Survives(t, "Grizzly Bears"));
    }

    [Fact]
    public void CavernOfSouls_NotWhenOtherManaPaid()
    {
        var (t, cavern) = Cavern("Elf", "Llanowar Elves", "Forest");
        t.Lands(t.A, "Forest");
        t.Cast(t.A, "Llanowar Elves");
        Assert.False(cavern.Tapped);
        Assert.False(Survives(t, "Llanowar Elves"));
    }

    [Fact]
    public void CavernOfSouls_ColorlessManaDoesntCount()
    {
        // {3}{C}: only Cavern can make the {C}, and that is its other ability.
        var (t, cavern) = Cavern("Eldrazi", "Thought-Knot Seer", "Forest", "Forest", "Forest");
        t.Lands(t.A, "Forest", "Forest", "Forest");
        t.Cast(t.A, "Thought-Knot Seer");
        Assert.True(cavern.Tapped);
        Assert.False(Survives(t, "Thought-Knot Seer"));
    }

    [Fact]
    public void CavernOfSouls_OnlyForThatCasting()
    {
        var (t, cavern) = Cavern("Elf", "Llanowar Elves", "Forest");
        t.Cast(t.A, "Llanowar Elves");
        var elves = t.Card(t.A, "Llanowar Elves");
        Assert.True(Rules.Uncounterable(t.G, elves));
        t.MoveTo(t.A, elves, Zone.Hand);
        Assert.False(Rules.Uncounterable(t.G, elves));
        t.Lands(t.A, "Forest");
        t.Do(1, new CastAction(elves.CardId));
        Assert.True(cavern.Tapped);
        Assert.False(Survives(t, "Llanowar Elves"));
    }

    [Fact]
    public void DelightedHalfling_LegendarySpells()
    {
        Assert.Empty(CardCoverage.Gaps(TestCards.Cards["Delighted Halfling"]));
        var t = new TestGame(["Delighted Halfling", "Isamaru, Hound of Konda", "Llanowar Elves"], ["Counterspell"]);
        var halfling = t.Play(t.A, "Delighted Halfling");
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Llanowar Elves"));
        t.Cast(t.A, "Isamaru, Hound of Konda");
        Assert.True(halfling.Tapped);
        Assert.True(Survives(t, "Isamaru, Hound of Konda"));
    }
}
