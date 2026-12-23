namespace MagicTable.Tests;

/// <summary>"You may have this enter as a copy of ..." (Clone, Copy Enchantment).</summary>
public class EntersAsCopyTests
{
    [Fact]
    public void CopyEnchantment_IsTheEnchantmentUntilItLeaves()
    {
        var t = new TestGame(["Copy Enchantment", "Grizzly Bears"], ["Rhystic Study", "Grizzly Bears", "Grizzly Bears"]);
        var study = t.Play(t.B, "Rhystic Study");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.AllLands(t.A);
        t.Cast(t.A, "Copy Enchantment");
        var copy = t.Card(t.A, "Copy Enchantment");
        var ask = t.PendingFrom(copy);
        var options = Rules.Options(t.G, t.A.Seat, ask.Of.Choices[0], copy).Select(o => o.Id).ToArray();
        Assert.Equal([study.CardId], options); // not itself, not a creature
        Assert.ThrowsAny<Exception>(() => t.Resolve(ask, TestGame.Pick(bears)));
        t.Resolve(ask, TestGame.Pick(study));
        Assert.Equal("Rhystic Study", copy.Id.Name);
        Assert.Equal(Rules.Abilities(study), Rules.Abilities(copy));
        t.G.Pending.Clear(); // B's Rhystic Study saw it cast
        // It works: A's own Rhystic Study sees B's spell.
        t.AllLands(t.B);
        t.Cast(t.B, "Grizzly Bears");
        Assert.Equal(t.A.Seat, t.PendingFrom(copy).Seat);
        t.MoveTo(t.A, copy, Zone.Hand);
        Assert.Equal("Copy Enchantment", copy.Id.Name);
        Assert.Contains("enter as a copy", copy.Info.Abilities.Single().Text);
        Assert.Null(copy.Printed);
    }

    [Fact]
    public void CopyEnchantment_NothingToCopy_OrDeclined_StaysItself()
    {
        var t = new TestGame(["Copy Enchantment", "Copy Enchantment", "Rhystic Study"]);
        var first = t.Play(t.A, "Copy Enchantment");
        Assert.Empty(t.G.Pending);
        t.Play(t.A, "Rhystic Study");
        var second = t.Play(t.A, "Copy Enchantment");
        t.Skip(t.PendingFrom(second));
        Assert.Empty(t.G.Pending);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(second));
        Assert.Equal(("Copy Enchantment", "Copy Enchantment"), (first.Id.Name, second.Id.Name));
    }

    [Fact]
    public void CopyEnchantment_OfAnAura_IsAttached()
    {
        var t = new TestGame(["Copy Enchantment", "Grizzly Bears"], ["Pacifism", "Serra Angel"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var angel = t.Play(t.B, "Serra Angel");
        var pacifism = t.Play(t.B, "Pacifism");
        t.Resolve(pacifism, TestGame.Pick(bears));
        var copy = t.Play(t.A, "Copy Enchantment");
        t.Resolve(copy, TestGame.Pick(pacifism));
        t.Resolve(copy, TestGame.Pick(angel)); // what it enchants
        Assert.Equal(angel.CardId, copy.AttachedTo);
        t.MoveTo(t.B, angel, Zone.Graveyard);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(copy));
        Assert.Equal("Copy Enchantment", copy.Id.Name);
    }

    [Fact]
    public void CopyEnchantment_AsItEnters_ChoosesForItself()
    {
        var t = new TestGame(["Copy Enchantment", "Arcane Adaptation"]);
        var adaptation = t.Play(t.A, "Arcane Adaptation");
        t.G.Pending.Clear();
        var copy = t.Play(t.A, "Copy Enchantment");
        t.Resolve(copy, TestGame.Pick(adaptation));
        Assert.Equal(ChoiceKind.CreatureType, t.PendingFrom(copy).Of.Choices[0].Kind);
    }

    [Fact]
    public void Clone_EntersAsTheCreature_AndDiesAsIt()
    {
        var t = new TestGame(["Clone", "Blood Artist"], ["Elvish Visionary"]);
        var elf = t.Play(t.B, "Elvish Visionary");
        t.G.Pending.Clear();
        elf.Counters["+1/+1"] = 2;
        var clone = t.Play(t.A, "Clone");
        t.Resolve(clone, TestGame.Pick(elf));
        Assert.Equal((1, 1), (t.Power(clone), t.Toughness(clone))); // no counters
        var hand = t.A.Hand.Count;
        t.Resolve(clone); // "When this creature enters, draw a card."
        Assert.Equal(hand + 1, t.A.Hand.Count);
        var artist = t.Play(t.A, "Blood Artist");
        t.G.Pending.Clear();
        t.MoveTo(t.A, clone, Zone.Graveyard);
        Assert.NotNull(t.MaybePendingFrom(artist));
        Assert.Equal(("Clone", "0"), (clone.Id.Name, clone.Info.Power));
    }

    [Fact]
    public void Clone_OfADyingTriggerCreature_TriggersItself()
    {
        var t = new TestGame(["Clone"], ["Blood Artist"]);
        var artist = t.Play(t.B, "Blood Artist");
        var clone = t.Play(t.A, "Clone");
        t.Resolve(clone, TestGame.Pick(artist));
        t.MoveTo(t.A, clone, Zone.Graveyard);
        Assert.Equal(t.A.Seat, t.PendingFrom(clone).Seat); // "Whenever this creature or another creature dies"
    }

    [Fact]
    public void Clone_Declined_Dies()
    {
        var t = new TestGame(["Clone", "Grizzly Bears"]);
        t.Play(t.A, "Grizzly Bears");
        var clone = t.Play(t.A, "Clone");
        t.Skip(t.PendingFrom(clone));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(clone));
    }

    [Fact]
    public void Clone_OfAFaceDownCreature_GivesNothingAway()
    {
        var t = new TestGame(["Clone"], ["Serra Angel"]);
        var angel = t.Play(t.B, "Serra Angel");
        angel.FaceDown = true;
        var clone = t.Play(t.A, "Clone");
        t.Resolve(clone, TestGame.Pick(angel));
        Assert.Equal("Clone", clone.Id.Name);
        Assert.Equal((2, 2), (t.Power(clone), t.Toughness(clone)));
        Assert.Empty(clone.Info.Keywords);
    }

    [Fact]
    public void Moritte_ExtraTypes_AndCountersOnACreature()
    {
        var t = new TestGame(["Moritte of the Frost", "Serra Angel"]);
        var angel = t.Play(t.A, "Serra Angel");
        var moritte = t.Play(t.A, "Moritte of the Frost");
        t.Resolve(moritte, TestGame.Pick(angel));
        Assert.Equal("Legendary Snow Creature — Angel", moritte.Info.Type.Replace("Snow Legendary", "Legendary Snow"));
        Assert.Equal((6, 6), (t.Power(moritte), t.Toughness(moritte)));
        Assert.True(Rules.IsChangeling(moritte));
        Assert.False(Rules.IsChangeling(angel));
        Assert.Contains("flying", moritte.Info.Keywords);
    }

    [Fact]
    public void Moritte_AsALand_HasNoCounters()
    {
        var t = new TestGame(["Moritte of the Frost"]);
        t.Lands(t.A, "Forest");
        var forest = t.Card(t.A, "Forest");
        var moritte = t.Play(t.A, "Moritte of the Frost");
        t.Resolve(moritte, TestGame.Pick(t.A.Battlefield.First(c => c.Id.Name == "Forest")));
        Assert.Contains("Snow", moritte.Info.Type);
        Assert.Contains("Forest", moritte.Info.Type);
        Assert.Empty(moritte.Counters);
        Assert.False(Rules.IsChangeling(moritte));
        Assert.True(moritte.Docked);
    }

    [Fact]
    public void BodyDouble_CopiesFromAGraveyard()
    {
        var t = new TestGame(["Body Double"], ["Serra Angel"]);
        var angel = t.ToGraveyard(t.B, "Serra Angel");
        var body = t.Play(t.A, "Body Double");
        t.Resolve(body, TestGame.Pick(angel));
        Assert.Equal((4, 4), (t.Power(body), t.Toughness(body)));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(angel));
    }

    [Fact]
    public void SparkDouble_NotLegendary_WithACounter()
    {
        var t = new TestGame(["Spark Double", "Moritte of the Frost", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var moritte = t.Play(t.A, "Moritte of the Frost");
        t.Resolve(moritte, TestGame.Pick(bears));
        var spark = t.Play(t.A, "Spark Double");
        t.Resolve(spark, TestGame.Pick(moritte));
        Assert.DoesNotContain("Legendary", spark.Info.Type);
        // What Moritte's copy has is copied too ("enters with two additional"), and one more.
        Assert.Equal(3, spark.Counters["+1/+1"]);
    }

    [Fact]
    public void SparkDouble_OfAPlaneswalker_HasOneMoreLoyalty()
    {
        var t = new TestGame(["Spark Double", "Jace Beleren"]);
        var jace = t.Play(t.A, "Jace Beleren");
        t.Do(t.A.Seat, new CounterAction(jace.CardId, "loyalty", -2));
        var spark = t.Play(t.A, "Spark Double");
        t.Resolve(spark, TestGame.Pick(jace));
        Assert.Equal((1, 4), (jace.Counters["loyalty"], spark.Counters["loyalty"]));
        Assert.False(spark.Counters.ContainsKey("+1/+1"));
    }

    [Fact]
    public void GivenAbility_ReturnsItToHand()
    {
        var t = new TestGame(["Mercurial Pretender", "Serra Angel"]);
        var angel = t.Play(t.A, "Serra Angel");
        var mimic = t.Play(t.A, "Mercurial Pretender");
        t.Resolve(mimic, TestGame.Pick(angel));
        Assert.Empty(Rules.Abilities(angel));
        t.AllLands(t.A);
        t.Activate(mimic, "{2}{U}{U}");
        if (t.MaybePendingFrom(mimic) is { } waiting) t.Resolve(waiting);
        Assert.Equal((Zone.Hand, "Mercurial Pretender"), (t.ZoneOf(mimic), mimic.Id.Name));
    }

    [Fact]
    public void ATokenOfACopy_StaysWhatItIs()
    {
        var t = new TestGame(["Copy Enchantment", "Rhystic Study"]);
        var study = t.Play(t.A, "Rhystic Study");
        var copy = t.Play(t.A, "Copy Enchantment");
        t.Resolve(copy, TestGame.Pick(study));
        t.Do(t.A.Seat, new CopyAction(copy.CardId));
        var token = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal(("Rhystic Study", null), (token.Id.Name, token.Printed));
        Assert.Empty(t.G.Pending);
    }

    [Theory]
    [InlineData("You may have this creature enter as a copy of any creature on the battlefield, except it's a Spirit in addition to its other types.", true)]
    [InlineData("You may have this creature enter as a copy of a creature you control with power 4 or greater, except it's a Dragon in addition to its other types and it has flying.", true)]
    [InlineData("You may have this creature enter as a copy of any creature on the battlefield, except it's 7/7.", true)]
    [InlineData("You may have this creature enter as a copy of any creature on the battlefield, except it has haste and dethrone.", false)]
    [InlineData("You may have this creature enter as a copy of any creature on the battlefield, except it has vanishing 3 if that creature doesn't have vanishing.", false)]
    [InlineData("You may have this creature enter as a copy of any creature on the battlefield, except it isn't legendary, is an artifact in addition to its other types, and has myriad.", false)]
    [InlineData("You may have this creature enter as a copy of a creature card in exile with a takeover counter on it.", false)]
    public void Wordings(string text, bool supported)
    {
        var gaps = CardCoverage.Gaps(TestCards.Cards["Grizzly Bears"] with { Name = "Test Card", Text = text });
        Assert.Equal(supported ? [] : ["! " + text], gaps);
    }
}
