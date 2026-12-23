namespace MagicTable.Tests;

/// <summary>"Gains / loses all creature types until end of turn" and base power and toughness until end of turn.</summary>
public class CreatureTypeTests
{
    private const string Gain = "{T}: Target creature gains", Lose = "{T}: Target creature loses";

    private static void EndTurn(TestGame t) => t.Do(t.G.ActiveSeat, new NextTurnAction());

    [Fact]
    public void AmoeboidChangeling_LosesAllCreatureTypes_UntilEndOfTurn()
    {
        var t = new TestGame(["Amoeboid Changeling", "Elvish Archdruid", "Llanowar Elves"]);
        var amoeboid = t.Play(t.A, "Amoeboid Changeling");
        t.Play(t.A, "Elvish Archdruid"); // other Elves get +1/+1
        var elf = t.Play(t.A, "Llanowar Elves");
        Assert.All(Rules.Abilities(amoeboid), a => Assert.True(a.Supported));
        Assert.Equal(2, t.Power(elf));

        t.Activate(amoeboid, Lose, TestGame.Pick(elf));
        Assert.Equal(1, t.Power(elf));
        Assert.False(Rules.HasSubtype(elf, "Elf"));
        Assert.False(CardFilter.Parse("Elf").Matches(elf));
        Assert.True(Rules.IsCreature(elf));
        Assert.Equal("Creature", elf.Type);

        EndTurn(t);
        Assert.Equal(2, t.Power(elf));
        Assert.True(Rules.HasSubtype(elf, "Druid"));
    }

    [Fact]
    public void AmoeboidChangeling_GainsAllCreatureTypes_UntilEndOfTurn()
    {
        var t = new TestGame(["Amoeboid Changeling", "Elvish Archdruid", "Hill Giant"]);
        var amoeboid = t.Play(t.A, "Amoeboid Changeling");
        t.Play(t.A, "Elvish Archdruid");
        var giant = t.Play(t.A, "Hill Giant");
        t.Activate(amoeboid, Gain, TestGame.Pick(giant));
        Assert.Equal(4, t.Power(giant));
        EndTurn(t);
        Assert.Equal(3, t.Power(giant));
    }

    [Fact]
    public void TheNewestOfGainingAndLosingCounts()
    {
        var t = new TestGame(["Amoeboid Changeling", "Llanowar Elves"]);
        var amoeboid = t.Play(t.A, "Amoeboid Changeling");
        var elf = t.Play(t.A, "Llanowar Elves");
        void Use(string ability, GameCard on)
        {
            amoeboid.Tapped = false;
            t.Activate(amoeboid, ability, TestGame.Pick(on));
        }
        Use(Gain, elf);
        Assert.True(Rules.HasSubtype(elf, "Goblin"));
        Use(Lose, elf);
        Assert.False(Rules.HasSubtype(elf, "Goblin"));
        Assert.False(Rules.HasSubtype(elf, "Elf"));
        Use(Gain, elf);
        Assert.True(Rules.HasSubtype(elf, "Goblin"));
        // Changeling itself doesn't help.
        Use(Lose, amoeboid);
        Assert.False(Rules.HasSubtype(amoeboid, "Shapeshifter"));
        Assert.False(Rules.SharesCreatureType(amoeboid, elf));
    }

    [Fact]
    public void ATypeAddedAfterLosingThemStays()
    {
        var t = new TestGame(["Amoeboid Changeling", "Llanowar Elves"]);
        var amoeboid = t.Play(t.A, "Amoeboid Changeling");
        var elf = t.Play(t.A, "Llanowar Elves");
        Rules.AddTypes(t.G, elf, "Pirate", "");
        t.Activate(amoeboid, Lose, TestGame.Pick(elf));
        Assert.Equal("Creature", elf.Type);
        Rules.AddTypes(t.G, elf, "Zombie", "B");
        Assert.Equal("Creature — Zombie", elf.Type);
        EndTurn(t);
        Assert.Equal("Creature — Elf Druid Pirate Zombie", elf.Type);
    }

    [Theory]
    [InlineData("Artifact Creature — Equipment Elf", "Artifact Creature — Equipment")]
    [InlineData("Land Creature — Forest Dryad", "Land Creature — Forest")]
    [InlineData("Creature — Human // Creature — Werewolf", "Creature // Creature")]
    [InlineData("Legendary Planeswalker — Jace", "Legendary Planeswalker — Jace")]
    public void OnlyCreatureTypesGo(string type, string left) => Assert.Equal(left, CardFilter.WithoutCreatureTypes(type));

    [Fact]
    public void NamelessInversion_ShrinksAndTakesTheTypes()
    {
        var t = new TestGame(["Nameless Inversion", "Nameless Inversion"], ["Llanowar Elves", "Serra Angel"]);
        var elf = t.Play(t.B, "Llanowar Elves");
        var angel = t.Play(t.B, "Serra Angel");
        t.Resolve(t.CastSpell(t.A, "Nameless Inversion"), TestGame.Pick(angel));
        Assert.Equal((7, 1), (t.Power(angel), t.Toughness(angel)));
        Assert.False(Rules.HasSubtype(angel, "Angel"));
        t.Resolve(t.CastSpell(t.A, "Nameless Inversion"), TestGame.Pick(elf));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(elf));
        Assert.True(Rules.HasSubtype(elf, "Elf")); // itself again there
    }

    [Fact]
    public void ShieldsOfVelisVel_OnlyTheTargetPlayersCreatures()
    {
        var t = new TestGame(["Shields of Velis Vel", "Hill Giant"], ["Hill Giant", "Llanowar Elves"]);
        var mine = t.Play(t.A, "Hill Giant");
        var theirs = t.Play(t.B, "Hill Giant");
        var elf = t.Play(t.B, "Llanowar Elves");
        t.Resolve(t.CastSpell(t.A, "Shields of Velis Vel"), TestGame.PlayerChoice(t.B));
        Assert.Equal((3, 4), (t.Power(theirs), t.Toughness(theirs)));
        Assert.Equal((1, 2), (t.Power(elf), t.Toughness(elf)));
        Assert.True(Rules.HasSubtype(theirs, "Elf"));
        Assert.Equal(3, t.Toughness(mine));
        Assert.False(Rules.HasSubtype(mine, "Elf"));
    }

    [Fact]
    public void MirrorEntity_BasePowerAndToughnessX_CountersStillAdd()
    {
        var t = new TestGame(["Mirror Entity", "Hill Giant", "Forest", "Forest", "Forest", "Forest", "Forest"], ["Hill Giant"]);
        t.Lands(t.A, "Forest", "Forest", "Forest", "Forest", "Forest");
        var entity = t.Play(t.A, "Mirror Entity");
        var giant = t.Play(t.A, "Hill Giant");
        var theirs = t.Play(t.B, "Hill Giant");
        giant.Counters["+1/+1"] = 1;
        t.Do(t.A.Seat, new ActivateAction(entity.CardId, Rules.Abilities(entity).ToList().FindIndex(a => a.Text.StartsWith("{X}")), [], X: 5));
        Assert.Equal((5, 5), (t.Power(entity), t.Toughness(entity)));
        Assert.Equal((6, 6), (t.Power(giant), t.Toughness(giant)));
        Assert.True(Rules.HasSubtype(giant, "Elf"));
        Assert.Equal(3, t.Power(theirs));
        EndTurn(t);
        Assert.Equal((4, 4), (t.Power(giant), t.Toughness(giant)));
        Assert.False(Rules.HasSubtype(giant, "Elf"));
    }

    [Fact]
    public void MirrorEntity_XZero_KillsYourCreatures()
    {
        var t = new TestGame(["Mirror Entity", "Hill Giant"]);
        var entity = t.Play(t.A, "Mirror Entity");
        var giant = t.Play(t.A, "Hill Giant");
        t.Activate(entity, "{X}");
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(entity));
    }

    [Fact]
    public void BasePowerAndToughness_OtherThanThisCreature_IsNotItself()
    {
        var info = Parser.Parse("Test Card", "Creature — Human Wizard", "{T}: Target creature other than this creature has base power and toughness 0/2 until end of turn.");
        var ability = Assert.Single(info.Abilities);
        Assert.True(ability.Supported);
        Assert.True(Assert.Single(ability.Choices).Other);
        Assert.False(ability.Choices[0].Filter.Loose);
    }
}
