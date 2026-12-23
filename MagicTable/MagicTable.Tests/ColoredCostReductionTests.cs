namespace MagicTable.Tests;

/// <summary>Spells that cost colored mana less: Morophon, Ragemonger (<see cref="CostReduceEffect.Colored"/>).</summary>
public class ColoredCostReductionTests
{
    private static GameCard Morophon(TestGame t, string type)
    {
        var c = t.Play(t.A, "Morophon, the Boundless");
        t.Resolve(c, [Rules.CreatureTypeId(type)]);
        return c;
    }

    private static int Paid(TestGame t, GameCard card, int x = 0) =>
        CastAction.Check(t.G, t.A.Seat, t.A, Zone.Hand, card, x).Payment.Tapped.Length;

    [Fact]
    public void Morophon_ChosenTypeNeedsNoColoredMana_OnlyGeneric()
    {
        var t = new TestGame(["Morophon, the Boundless", "Felhide Petrifier", "Llanowar Elves"]);
        var minotaur = t.ToHand(t.A, "Felhide Petrifier"); // {2}{B}
        var elves = t.ToHand(t.A, "Llanowar Elves");
        t.Lands(t.A, "Island", "Island");
        Assert.Throws<GameRuleException>(() => Paid(t, minotaur));

        Morophon(t, "Minotaur");
        Assert.Throws<GameRuleException>(() => Paid(t, elves)); // another type
        t.Cast(t.A, "Felhide Petrifier");
        Assert.Equal(Zone.Battlefield, t.ZoneOf(minotaur));
        Assert.Equal(2, t.A.Battlefield.Count(c => c.IsLand && c.Tapped)); // the other four colors don't lower {2}
    }

    [Fact]
    public void Morophon_CastsAOneManaSpellForNothing()
    {
        var t = new TestGame(["Morophon, the Boundless", "Llanowar Elves"], ["Llanowar Elves"]);
        var elves = t.ToHand(t.A, "Llanowar Elves");
        Morophon(t, "Elf");
        Assert.Equal(0, Paid(t, elves));
        // Only its controller's spells.
        t.TurnOf(2);
        var theirs = t.ToHand(t.B, "Llanowar Elves");
        Assert.Throws<GameRuleException>(() => CastAction.Check(t.G, t.B.Seat, t.B, Zone.Hand, theirs, 0));
    }

    [Fact]
    public void Morophon_NoTypeChosen_LessForNothing()
    {
        var t = new TestGame(["Morophon, the Boundless", "Llanowar Elves"]);
        var elves = t.ToHand(t.A, "Llanowar Elves");
        t.Play(t.A, "Morophon, the Boundless");
        t.G.Pending.Clear();
        Assert.Throws<GameRuleException>(() => Paid(t, elves));
    }

    [Fact]
    public void Morophon_ChangelingSpellIsOfTheChosenType()
    {
        var t = new TestGame(["Morophon, the Boundless", "Chameleon Colossus", "Llanowar Elves"]);
        var colossus = t.ToHand(t.A, "Chameleon Colossus"); // {2}{G}{G}
        Morophon(t, "Elf");
        t.Lands(t.A, "Forest", "Island", "Island");
        Assert.Equal(3, Paid(t, colossus)); // one {G} less, not both
    }

    [Fact]
    public void Morophon_XSpell_ShowsTheBiggerX()
    {
        var t = new TestGame(["Morophon, the Boundless", "Hungering Hydra"]);
        var hydra = t.ToHand(t.A, "Hungering Hydra"); // {X}{G}
        t.Lands(t.A, "Forest", "Island", "Island");
        int? MaxX() => TableGame.View(t.G, hydra, 1).MaxX;
        Assert.Equal(2, MaxX());
        Morophon(t, "Hydra");
        Assert.Equal(3, MaxX());
        Assert.Equal(3, Paid(t, hydra, 3));
    }

    [Fact]
    public void Morophon_Replicate_CountsTheWholeCost()
    {
        var t = new TestGame(["Morophon, the Boundless", "Hatchery Sliver", "Muscle Sliver"]);
        t.Play(t.A, "Hatchery Sliver");
        var muscle = t.ToHand(t.A, "Muscle Sliver"); // {1}{G}, and as much for each copy
        t.Lands(t.A, "Forest", "Forest", "Forest");
        Assert.Equal(0, TableGame.View(t.G, muscle, 1).MaxKicks);
        Morophon(t, "Sliver");
        Assert.Equal(1, TableGame.View(t.G, muscle, 1).MaxKicks);
        Assert.Equal(3, CastAction.Check(t.G, t.A.Seat, t.A, Zone.Hand, muscle, 0, kicks: 1).Payment.Tapped.Length);
    }

    [Fact]
    public void Ragemonger_TwoOfThem_AndHybrid()
    {
        var t = new TestGame(["Ragemonger", "Ragemonger", "Boros Reckoner"]);
        var reckoner = t.ToHand(t.A, "Boros Reckoner"); // {R/W}{R/W}{R/W}
        t.Lands(t.A, "Plains", "Plains");
        Assert.Throws<GameRuleException>(() => Paid(t, reckoner));
        t.Play(t.A, "Ragemonger");
        Assert.Equal(2, Paid(t, reckoner)); // {R} pays for one, {B} for none
        t.Play(t.A, "Ragemonger");
        Assert.Equal(1, Paid(t, reckoner));
    }

    [Theory]
    [InlineData("{3}{W}{W}", "WUBRG", "", 3, "W")]
    [InlineData("{1}{G/U}{G/U}{G/U}", "WUBRG", "", 1, "GU")]
    [InlineData("{W/U}{U}", "WU", "", 0, "")] // {U} for {U}, so {W} for the hybrid
    [InlineData("{W/U}{W}", "W", "", 0, "WU")] // the plain one first
    [InlineData("{2/W}{B/P}", "WB", "", 0, "")]
    [InlineData("{2}{C}", "WUBRG", "", 2, "C")]
    [InlineData("{4}{R}", "", "WUBRG", 0, "")] // may be generic too
    [InlineData("{4}{R}", "R", "R", 3, "")]
    public void LessColored(string cost, string coloredOnly, string orGeneric, int generic, string pips)
    {
        var less = ManaPayment.LessColored(ManaPayment.Parse(cost), coloredOnly, orGeneric);
        Assert.Equal((generic, pips), (less.Generic, string.Join(",", less.Pips.Select(p => p.Colors))));
    }
}
