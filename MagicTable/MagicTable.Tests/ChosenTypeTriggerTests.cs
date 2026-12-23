namespace MagicTable.Tests;

/// <summary>"Whenever a creature you control of the chosen type ...": triggers that only a card of the type chosen for
/// the permanent sets off (<see cref="TriggerSpec.ChosenType"/>).</summary>
public class ChosenTypeTriggerTests
{
    private static GameCard PlayChoosing(TestGame t, GamePlayer p, string name, string type)
    {
        var c = t.Play(p, name);
        t.Resolve(c, [Rules.CreatureTypeId(type)]);
        Assert.Equal(type, c.ChosenMode);
        return c;
    }

    [Theory]
    [InlineData("Bloodline Pretender")]
    [InlineData("Kindred Discovery")]
    [InlineData("Species Specialist")]
    [InlineData("Vanquisher's Banner")]
    [InlineData("Roots of Life")]
    public void IsSupported(string name) => Assert.Empty(CardCoverage.Gaps(TestCards.Cards[name]));

    /// <summary>Copies of permanent spells aren't made.</summary>
    [Fact]
    public void CopyingAnySpell_IsStillAGap() => Assert.NotEmpty(CardCoverage.Gaps(TestCards.Cards["Reflections of Littjara"]));

    [Fact]
    public void BloodlinePretender_GrowsForAnotherCreatureOfTheTypeYouControl()
    {
        var t = new TestGame(["Bloodline Pretender", "Llanowar Elves", "Elvish Visionary", "Hill Giant", "Woodland Changeling"], ["Llanowar Elves"]);
        var pretender = t.Play(t.A, "Bloodline Pretender");
        Assert.Single(t.G.Pending); // the choice: it isn't "another creature", though it is every type
        t.Play(t.A, "Elvish Visionary"); // nothing chosen yet
        Assert.DoesNotContain(t.G.Pending, p => p.SourceCardId == pretender.CardId && p.Of.Trigger!.Others);
        t.Resolve(pretender, [Rules.CreatureTypeId("Elf")]);

        t.Play(t.A, "Hill Giant");
        t.Play(t.B, "Llanowar Elves");
        Assert.Null(t.MaybePendingFrom(pretender));

        t.Play(t.A, "Llanowar Elves");
        t.Resolve(pretender);
        Assert.Equal(1, pretender.Counters["+1/+1"]);
        t.Play(t.A, "Woodland Changeling");
        t.Resolve(pretender);
        Assert.Equal(2, pretender.Counters["+1/+1"]);
        Assert.Equal(4, t.Power(pretender));
    }

    [Fact]
    public void KindredDiscovery_EntersOrAttacks()
    {
        var t = new TestGame(["Kindred Discovery", "Llanowar Elves", "Hill Giant", "Forest", "Forest", "Forest"], ["Forest"]);
        var discovery = PlayChoosing(t, t.A, "Kindred Discovery", "Elf");
        var giant = t.Play(t.A, "Hill Giant");
        Assert.Null(t.MaybePendingFrom(discovery));
        var elves = t.Play(t.A, "Llanowar Elves");
        var hand = t.A.Hand.Count;
        t.Resolve(discovery);
        Assert.Equal(hand + 1, t.A.Hand.Count);

        t.TurnOf(t.A.Seat);
        t.Attack(giant, t.B);
        Assert.Null(t.MaybePendingFrom(discovery));
        t.Attack(elves, t.B);
        t.Resolve(discovery);
        Assert.Equal(hand + 2, t.A.Hand.Count);
    }

    [Fact]
    public void SpeciesSpecialist_AnyonesCreatureDying_AndItself()
    {
        var t = new TestGame(["Species Specialist", "Species Specialist", "Llanowar Elves", "Hill Giant", "Forest"], ["Elvish Visionary", "Hill Giant"]);
        var elf = PlayChoosing(t, t.A, "Species Specialist", "Elf");
        var human = PlayChoosing(t, t.A, "Species Specialist", "Human");
        t.MoveTo(t.B, t.Play(t.B, "Hill Giant"), Zone.Graveyard);
        Assert.Null(t.MaybePendingFrom(elf));
        t.MoveTo(t.B, t.Play(t.B, "Elvish Visionary"), Zone.Graveyard);
        Assert.NotNull(t.MaybePendingFrom(elf));
        Assert.Null(t.MaybePendingFrom(human));
        t.Resolve(elf);

        t.MoveTo(t.A, elf, Zone.Graveyard); // a Human, but its own chosen type is Elf
        Assert.Null(t.MaybePendingFrom(elf));
        t.Resolve(human);
        t.MoveTo(t.A, human, Zone.Graveyard);
        Assert.NotNull(t.MaybePendingFrom(human));
    }

    [Fact]
    public void VanquishersBanner_CastingASpellOfTheType()
    {
        var t = new TestGame(["Vanquisher's Banner", "Llanowar Elves", "Hill Giant", "Forest", "Mountain", "Mountain", "Mountain", "Mountain", "Forest"], ["Forest"]);
        var banner = PlayChoosing(t, t.A, "Vanquisher's Banner", "Elf");
        t.AllLands(t.A);
        t.Cast(t.A, "Hill Giant");
        Assert.Null(t.MaybePendingFrom(banner));
        t.Cast(t.A, "Llanowar Elves");
        Assert.NotNull(t.MaybePendingFrom(banner));
    }
}
