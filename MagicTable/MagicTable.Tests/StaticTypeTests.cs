namespace MagicTable.Tests;

/// <summary>Creature types given for as long as a permanent says so, in every zone (Arcane Adaptation, Maskwood Nexus,
/// Conspiracy, Rukarumel).</summary>
public class StaticTypeTests
{
    private const string Lose = "{T}: Target creature loses";

    /// <summary>Puts it onto the battlefield and chooses the type as it enters.</summary>
    private static GameCard PlayChoosing(TestGame t, GamePlayer p, string name, string type)
    {
        var c = t.Play(p, name);
        t.Resolve(c, [Rules.CreatureTypeId(type)]);
        Assert.Equal(type, c.ChosenMode);
        return c;
    }

    [Theory]
    [InlineData("Arcane Adaptation")]
    [InlineData("Maskwood Nexus")]
    [InlineData("Rukarumel, Biologist")]
    [InlineData("Conspiracy")]
    [InlineData("Xenograft")]
    public void IsSupported(string name) => Assert.Empty(CardCoverage.Gaps(TestCards.Cards[name]));

    [Fact]
    public void ArcaneAdaptation_CreaturesYouControlAreTheChosenTypeToo()
    {
        var t = new TestGame(["Arcane Adaptation", "Muscle Sliver", "Hill Giant", "Forest"], ["Grizzly Bears"]);
        t.Play(t.A, "Muscle Sliver"); // all Slivers get +1/+1
        var giant = t.Play(t.A, "Hill Giant");
        var bears = t.Play(t.B, "Grizzly Bears");
        var forest = t.Play(t.A, "Forest");
        Assert.Equal(3, t.Power(giant));
        var adaptation = PlayChoosing(t, t.A, "Arcane Adaptation", "Sliver");
        Assert.Equal(4, t.Power(giant));
        Assert.Equal("Creature — Giant Sliver", giant.Type);
        Assert.True(Rules.HasSubtype(giant, "Giant"));
        Assert.Equal(2, t.Power(bears)); // not B's
        Assert.False(Rules.HasSubtype(forest, "Sliver"));
        Assert.False(Rules.HasSubtype(adaptation, "Sliver"));

        // Only while its controller has it.
        t.Do(t.B.Seat, new MoveAction(giant.CardId, Zone.Battlefield, t.B.Seat));
        Assert.Equal(3, t.Power(giant));
        t.Do(t.A.Seat, new MoveAction(giant.CardId, Zone.Battlefield, t.A.Seat));
        Assert.Equal(4, t.Power(giant));
        t.Do(t.A.Seat, new MoveAction(adaptation.CardId, Zone.Graveyard));
        Assert.Equal(3, t.Power(giant));
        Assert.Equal("Creature — Giant", giant.Type);
    }

    [Fact]
    public void ArcaneAdaptation_CardsInEveryZone_AndCreatureSpells()
    {
        var t = new TestGame(["Arcane Adaptation", "Cavern of Souls", "Muscle Sliver", "Grizzly Bears", "Hill Giant", "Shock"], ["Hill Giant"]);
        var hand = t.ToHand(t.A, "Grizzly Bears");
        var shock = t.ToHand(t.A, "Shock");
        var theirs = t.ToHand(t.B, "Hill Giant");
        var library = t.A.Library.Single(c => c.Id.Name == "Hill Giant");
        PlayChoosing(t, t.A, "Cavern of Souls", "Sliver");
        t.Lands(t.A, "Mountain");
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Grizzly Bears")); // the Cavern's mana is for Slivers
        PlayChoosing(t, t.A, "Arcane Adaptation", "Sliver");
        var sliver = CardFilter.Parse("Sliver");
        Assert.True(sliver.Matches(hand));
        Assert.True(sliver.Matches(library));
        Assert.False(sliver.Matches(shock));
        Assert.False(sliver.Matches(theirs));
        t.Do(t.A.Seat, new MoveAction(library.CardId, Zone.Graveyard));
        Assert.True(sliver.Matches(library));
        t.Cast(t.A, "Grizzly Bears");
        Assert.Equal(Zone.Battlefield, t.ZoneOf(hand));
    }

    [Fact]
    public void ArcaneAdaptation_SearchesFindTheCards()
    {
        var t = new TestGame(["Arcane Adaptation", "Goblin Matron", "Hill Giant", "Shock"]);
        var giant = t.A.Library.Single(c => c.Id.Name == "Hill Giant");
        PlayChoosing(t, t.A, "Arcane Adaptation", "Goblin");
        var matron = t.Play(t.A, "Goblin Matron");
        t.Resolve(matron, TestGame.Pick(giant));
        Assert.Equal(Zone.Hand, t.ZoneOf(giant));
    }

    [Fact]
    public void ArcaneAdaptation_DiesAsTheChosenType_EvenAnothersCard()
    {
        var t = new TestGame(["Arcane Adaptation", "Rotlung Reanimator"], ["Hill Giant", "Grizzly Bears"]);
        var reanimator = t.Play(t.A, "Rotlung Reanimator");
        PlayChoosing(t, t.A, "Arcane Adaptation", "Cleric");
        var giant = t.Play(t.B, "Hill Giant");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Do(t.A.Seat, new MoveAction(bears.CardId, Zone.Graveyard));
        Assert.DoesNotContain(t.G.Pending, p => p.SourceCardId == reanimator.CardId);
        t.Do(t.A.Seat, new MoveAction(giant.CardId, Zone.Battlefield, t.A.Seat));
        t.Do(t.A.Seat, new MoveAction(giant.CardId, Zone.Graveyard)); // into B's graveyard, where it's no Cleric
        Assert.Contains(t.G.Pending, p => p.SourceCardId == reanimator.CardId);
        Assert.False(Rules.HasSubtype(giant, "Cleric"));
    }

    [Fact]
    public void TheNewerEffectCounts()
    {
        var t = new TestGame(["Arcane Adaptation", "Xenograft", "Amoeboid Changeling", "Hill Giant", "Muscle Sliver"]);
        var amoeboid = t.Play(t.A, "Amoeboid Changeling");
        t.Play(t.A, "Muscle Sliver");
        var giant = t.Play(t.A, "Hill Giant");
        PlayChoosing(t, t.A, "Arcane Adaptation", "Sliver");
        t.Activate(amoeboid, Lose, TestGame.Pick(giant));
        Assert.False(Rules.HasSubtype(giant, "Sliver"));
        Assert.Equal("Creature", giant.Type);
        PlayChoosing(t, t.A, "Xenograft", "Sliver"); // since it lost them
        Assert.Equal("Creature — Sliver", giant.Type);
        t.Do(t.G.ActiveSeat, new NextTurnAction());
        Assert.Equal("Creature — Giant Sliver", giant.Type);
    }

    [Fact]
    public void MaskwoodNexus_EveryCreatureType()
    {
        var t = new TestGame(["Maskwood Nexus", "Muscle Sliver", "Hill Giant", "Grizzly Bears"], ["Grizzly Bears"]);
        t.Play(t.A, "Muscle Sliver");
        var giant = t.Play(t.A, "Hill Giant");
        var bears = t.Play(t.B, "Grizzly Bears");
        var hand = t.ToHand(t.A, "Grizzly Bears");
        var nexus = t.Play(t.A, "Maskwood Nexus");
        Assert.Equal(4, t.Power(giant));
        Assert.True(Rules.HasSubtype(hand, "Elf"));
        Assert.False(Rules.HasSubtype(giant, "Equipment"));
        Assert.False(Rules.HasSubtype(nexus, "Elf"));
        Assert.True(Rules.SharesCreatureType(giant, bears));
        Assert.False(Rules.HasSubtype(bears, "Elf"));
    }

    [Fact]
    public void Conspiracy_InsteadOfTheirOwnTypes()
    {
        var t = new TestGame(["Conspiracy", "Amoeboid Changeling", "Llanowar Elves", "Hill Giant"]);
        var changeling = t.Play(t.A, "Amoeboid Changeling");
        var elf = t.Play(t.A, "Llanowar Elves");
        PlayChoosing(t, t.A, "Conspiracy", "Giant");
        Assert.Equal("Creature — Giant", elf.Type);
        Assert.False(Rules.HasSubtype(elf, "Elf"));
        Assert.True(Rules.HasSubtype(changeling, "Giant"));
        Assert.False(Rules.HasSubtype(changeling, "Elf"));
    }

    [Fact]
    public void Rukarumel_SliverTokensButNoOthers()
    {
        var t = new TestGame(["Rukarumel, Biologist", "Hill Giant", "Llanowar Elves"]);
        var giant = t.Play(t.A, "Hill Giant");
        var elf = t.Play(t.A, "Llanowar Elves");
        var rukarumel = PlayChoosing(t, t.A, "Rukarumel, Biologist", "Elf");
        Assert.True(Rules.HasSubtype(giant, "Elf"));
        Assert.True(Rules.HasSubtype(rukarumel, "Elf"));
        t.Do(t.A.Seat, new CopyAction(elf.CardId));
        GameCard Token() => t.A.Battlefield.Last(c => c.IsToken);
        t.Do(t.A.Seat, new CopyAction(giant.CardId));
        Assert.False(Rules.HasSubtype(Token(), "Elf"));
        Token().ExtraTypes = " Sliver";
        Rules.RefreshGrants(t.G);
        Assert.True(Rules.HasSubtype(Token(), "Elf"));
    }

    [Fact]
    public void Xenograft_OnlyOnTheBattlefield_AndAdaptiveAutomatonOnlyItself()
    {
        var t = new TestGame(["Xenograft", "Adaptive Automaton", "Hill Giant", "Grizzly Bears", "Llanowar Elves"]);
        var giant = t.Play(t.A, "Hill Giant");
        var hand = t.ToHand(t.A, "Grizzly Bears");
        var automaton = PlayChoosing(t, t.A, "Adaptive Automaton", "Elf");
        Assert.True(Rules.HasSubtype(automaton, "Elf"));
        Assert.False(Rules.HasSubtype(giant, "Elf"));
        PlayChoosing(t, t.A, "Xenograft", "Elf");
        Assert.True(Rules.HasSubtype(giant, "Elf"));
        Assert.False(Rules.HasSubtype(hand, "Elf"));
    }

    [Theory]
    [InlineData("Lands you control are the chosen type in addition to their other types.")]
    [InlineData("Creatures you control but don't own are Mercenaries in addition to their other types.")]
    [InlineData("Creatures you control are artifacts in addition to their other types. The same is true for creature spells you control and creature cards you own that aren't on the battlefield.")]
    public void OthersAreStillGaps(string text) =>
        Assert.NotEmpty(CardCoverage.Gaps(TestCards.Cards["Grizzly Bears"] with { Name = "Test Card", Type = "Enchantment", Text = text }));
}
