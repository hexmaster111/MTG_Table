namespace MagicTable.Tests;

/// <summary>Devoid ("This card has no color"), printed or given by another card, and the "colorless" and "with devoid"
/// wordings that look for it.</summary>
public class DevoidTests
{
    [Fact]
    public void PrintedDevoid_IsColorless()
    {
        var t = new TestGame(["Reaver Drone", "Llanowar Elves", "Ornithopter"]);
        var drone = t.Play(t.A, "Reaver Drone"); // {B}
        var elves = t.Play(t.A, "Llanowar Elves");
        var colorless = CardFilter.Parse("colorless creature");
        Assert.False(colorless.Loose);
        Assert.Equal("", drone.Colors);
        Assert.True(colorless.Matches(drone));
        Assert.True(colorless.Matches(t.Play(t.A, "Ornithopter")));
        Assert.False(colorless.Matches(elves));
        Assert.False(CardFilter.Parse("black creature").Matches(drone));
        Assert.True(CardFilter.Parse("spell with devoid").Matches(drone));
        Assert.False(CardFilter.Parse("spell with devoid").Matches(t.Card(t.A, "Ornithopter")));
        // Colors an effect adds later stay.
        Rules.AddTypes(t.G, drone, "Zombie", "B");
        Assert.False(colorless.Matches(drone));
    }

    [Fact]
    public void SlivdraziMonstrosity_GivesSliversDevoid()
    {
        var t = new TestGame(["Slivdrazi Monstrosity", "Muscle Sliver", "Llanowar Elves"], ["Winged Sliver"]);
        var muscle = t.Play(t.A, "Muscle Sliver");
        var elves = t.Play(t.A, "Llanowar Elves");
        var theirs = t.Play(t.B, "Winged Sliver");
        Assert.Equal("G", muscle.Colors);
        var lord = t.Play(t.A, "Slivdrazi Monstrosity");
        Assert.True(Rules.HasKeyword(t.G, muscle, "devoid"));
        Assert.Equal("", muscle.Colors);
        Assert.False(CardFilter.Parse("green creature").Matches(muscle));
        Assert.True(CardFilter.Parse("colorless creature").Matches(muscle));
        Assert.Equal("G", elves.Colors);
        Assert.Equal("U", theirs.Colors);
        // Its own colors come back when the lord leaves.
        t.MoveTo(t.A, lord, Zone.Graveyard);
        Assert.Equal("G", muscle.Colors);
    }

    [Fact]
    public void DevoidUntilEndOfTurn_IsColorless()
    {
        var t = new TestGame(["Llanowar Elves"]);
        var elves = t.Play(t.A, "Llanowar Elves");
        elves.TempKeywords.Add("devoid");
        Assert.Equal("", elves.Colors);
        elves.TempKeywords.Clear();
        Assert.Equal("G", elves.Colors);
    }

    [Fact]
    public void CorruptedCrossroads_ColoredManaOnlyForDevoid_CostsLife()
    {
        var t = new TestGame(["Corrupted Crossroads", "Reaver Drone", "Llanowar Elves"]);
        var land = t.Play(t.A, "Corrupted Crossroads");
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Llanowar Elves"));
        var life = t.A.Life;
        t.Cast(t.A, "Reaver Drone");
        Assert.Equal(Zone.Battlefield, t.ZoneOf(t.Card(t.A, "Reaver Drone")));
        Assert.True(land.Tapped);
        Assert.Equal(life - 1, t.A.Life);
    }

    [Fact]
    public void ColorlessLordAndCount()
    {
        var t = new TestGame(["Ruination Guide", "Vile Aggregate", "Llanowar Elves"], ["Ornithopter"]);
        var guide = t.Play(t.A, "Ruination Guide");
        var vile = t.Play(t.A, "Vile Aggregate");
        var elves = t.Play(t.A, "Llanowar Elves");
        t.Play(t.B, "Ornithopter");
        Assert.Equal(3, t.Power(guide)); // "other"
        Assert.Equal(1, t.Power(elves));
        Assert.Equal(3, t.Power(vile)); // two colorless creatures, +1 from Ruination Guide
    }

    [Fact]
    public void DominatorDrone_NeedsAnotherColorlessCreature()
    {
        var t = new TestGame(["Dominator Drone", "Dominator Drone", "Llanowar Elves"], ["Mountain"]);
        t.Play(t.A, "Llanowar Elves");
        var first = t.Card(t.A, "Dominator Drone");
        t.AllLands(t.A);
        t.Cast(t.A, "Dominator Drone");
        Assert.Null(t.MaybePendingFrom(first)); // itself doesn't count, nor does a green creature
        var life = t.B.Life;
        var second = t.Unused(t.A, "Dominator Drone");
        t.UntapAll();
        t.Cast(t.A, "Dominator Drone");
        t.Resolve(second);
        Assert.Equal(life - 2, t.B.Life);
    }

    [Fact]
    public void EldraziAggressor_HasteWithAnotherColorlessCreature()
    {
        var t = new TestGame(["Eldrazi Aggressor", "Llanowar Elves", "Ornithopter"]);
        var aggressor = t.Play(t.A, "Eldrazi Aggressor");
        t.Play(t.A, "Llanowar Elves");
        Assert.False(Rules.HasHaste(t.G, t.A, aggressor));
        var thopter = t.Play(t.A, "Ornithopter");
        Assert.True(Rules.HasHaste(t.G, t.A, aggressor));
        Assert.False(Rules.HasHaste(t.G, t.A, thopter));
    }

    [Fact]
    public void ReaverDrone_LosesLifeUnlessAnotherColorlessCreature()
    {
        var ability = TestGame.AbilityOf("Reaver Drone", "At the beginning of your upkeep");
        Assert.True(ability.Supported);
        var t = new TestGame(["Reaver Drone", "Ornithopter"]);
        var drone = t.Play(t.A, "Reaver Drone");
        var cond = Assert.IsType<IfStateEffect>(ability.Effects.Single()).Cond;
        Assert.True(cond.Holds(t.G, t.A.Seat, drone));
        t.Play(t.A, "Ornithopter");
        Assert.False(cond.Holds(t.G, t.A.Seat, drone));
    }

    [Fact]
    public void Skitterskin_ActivateOnlyWithAnotherColorlessCreature()
    {
        var t = new TestGame(["Skitterskin", "Ornithopter"]);
        var skin = t.Play(t.A, "Skitterskin");
        t.AllLands(t.A);
        Assert.Throws<GameRuleException>(() => t.Activate(skin, "{1}{B}"));
        t.Play(t.A, "Ornithopter");
        t.Activate(skin, "{1}{B}");
    }

    [Fact]
    public void ColorlessSpells_CostLessAndTrigger()
    {
        var t = new TestGame(["Herald of Kozilek", "Nettle Drone", "Reaver Drone", "Eldrazi Aggressor", "Grizzly Bears"]);
        t.Play(t.A, "Herald of Kozilek");
        var nettle = t.Play(t.A, "Nettle Drone");
        Assert.True(Rules.Abilities(nettle).All(a => a.Supported));
        t.Lands(t.A, "Mountain", "Mountain");
        t.Cast(t.A, "Eldrazi Aggressor"); // {2}{R} for two lands
        Assert.NotNull(t.MaybePendingFrom(nettle));
    }

    [Fact]
    public void ForerunnerOfSlaughter_TargetsOnlyColorless()
    {
        var t = new TestGame(["Forerunner of Slaughter", "Llanowar Elves", "Ornithopter"]);
        var fore = t.Play(t.A, "Forerunner of Slaughter");
        var elves = t.Play(t.A, "Llanowar Elves");
        var thopter = t.Play(t.A, "Ornithopter");
        t.AllLands(t.A);
        Assert.Throws<GameRuleException>(() => t.Activate(fore, "{1}", TestGame.Pick(elves)));
        t.Activate(fore, "{1}", TestGame.Pick(thopter));
        Assert.Contains("haste", thopter.TempKeywords);
    }
}
