namespace MagicTable.Tests;

/// <summary>Instants and sorceries: counterspells, conditions, X from the game, split cards.</summary>
public class SpellTests
{
    // ---- Counterspells ----

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void Hinder_PutsTheSpellOnTopOrBottom(int mode, bool top)
    {
        var t = new TestGame(["Hinder"], ["Giant Growth"]);
        var growth = t.CastSpell(t.B, "Giant Growth");
        t.Resolve(t.CastSpell(t.A, "Hinder"), TestGame.Pick(growth), [mode]);

        Assert.DoesNotContain(t.G.Pending, p => p.SourceCardId == growth.CardId);
        Assert.Same(growth, top ? t.B.Library.First() : t.B.Library.Last());
    }

    [Fact]
    public void OverwhelmingIntellect_CountersTheCreatureJustCast_AndDrawsItsManaValue()
    {
        var t = new TestGame(["Overwhelming Intellect"], ["Hill Giant"]);
        t.AllLands(t.B);
        t.Cast(t.B, "Hill Giant");
        var giant = t.Card(t.B, "Hill Giant");
        Assert.Equal(Zone.Battlefield, t.ZoneOf(giant));

        t.Resolve(t.CastSpell(t.A, "Overwhelming Intellect"), TestGame.Pick(giant));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
        Assert.Equal(4, t.A.Hand.Count);
    }

    [Fact]
    public void CreatureSpellCounter_OnlyTheLastPermanentCast()
    {
        var t = new TestGame(["Overwhelming Intellect"], ["Hill Giant", "Grizzly Bears"]);
        t.AllLands(t.B);
        t.Cast(t.B, "Hill Giant");
        t.Cast(t.B, "Grizzly Bears");
        var spell = t.CastSpell(t.A, "Overwhelming Intellect");
        var choice = t.PendingFrom(spell).Of.Choices[0];

        var options = Rules.Options(t.G, 1, choice, spell).Select(o => o.Id).ToList();
        Assert.Equal([t.Card(t.B, "Grizzly Bears").CardId], options);
    }

    [Fact]
    public void CreatureSpellCounter_NotForInstants()
    {
        var t = new TestGame(["Overwhelming Intellect"], ["Giant Growth"]);
        t.CastSpell(t.B, "Giant Growth");
        var spell = t.CastSpell(t.A, "Overwhelming Intellect");
        Assert.Empty(Rules.Options(t.G, 1, t.PendingFrom(spell).Of.Choices[0], spell));
    }

    // ---- Discard, search, X ----

    [Fact]
    public void CompulsiveResearch_OneLandIsEnough()
    {
        var t = new TestGame(["Compulsive Research"]);
        t.Resolve(t.CastSpell(t.A, "Compulsive Research"), TestGame.PlayerChoice(t.A));
        Assert.Equal(3, t.A.Hand.Count);

        var land = t.A.Hand.First(c => c.IsLand);
        t.Resolve(t.PendingFor(t.A), TestGame.Pick(land));
        Assert.Equal(2, t.A.Hand.Count);
    }

    [Fact]
    public void CompulsiveResearch_OneNonlandIsNot()
    {
        var t = new TestGame(["Compulsive Research", "Grizzly Bears"]);
        var bears = t.ToHand(t.A, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Compulsive Research"), TestGame.PlayerChoice(t.A));
        Assert.Throws<GameRuleException>(() => t.Resolve(t.PendingFor(t.A), TestGame.Pick(bears)));
    }

    [Fact]
    public void EdgeOfAutumn_SearchesWithFewLands()
    {
        var t = new TestGame(["Edge of Autumn"]);
        t.Lands(t.A, "Forest", "Forest");
        var forest = t.A.Library.First(c => c.Id.Name == "Forest");
        t.Resolve(t.CastSpell(t.A, "Edge of Autumn"), TestGame.Pick(forest));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(forest));
        Assert.True(forest.Tapped);
    }

    [Fact]
    public void EdgeOfAutumn_NothingWithFiveLands()
    {
        var t = new TestGame(["Edge of Autumn"]);
        t.Lands(t.A, "Forest", "Forest", "Forest", "Forest", "Plains");
        var island = t.A.Library.First(c => c.Id.Name == "Island");
        t.Resolve(t.CastSpell(t.A, "Edge of Autumn"), TestGame.Pick(island));
        Assert.Equal(Zone.Library, t.ZoneOf(island));
    }

    [Fact]
    public void AuraMutation_SaprolingsForTheManaValue()
    {
        var t = new TestGame(["Aura Mutation"], ["Pacifism"]);
        var pacifism = t.Play(t.B, "Pacifism");
        t.G.Pending.Clear();
        t.Resolve(t.CastSpell(t.A, "Aura Mutation"), TestGame.Pick(pacifism));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(pacifism));
        Assert.Equal(2, t.Tokens(t.A));
    }

    [Fact]
    public void RootbornDefenses_PopulatesAndGivesIndestructible()
    {
        var t = new TestGame(["Rootborn Defenses", "Felidar Retreat"]);
        var retreat = t.Play(t.A, "Felidar Retreat");
        t.Lands(t.A, "Plains");
        t.Resolve(retreat, [1]);
        var cat = t.A.Battlefield.Single(c => c.IsToken);

        t.Resolve(t.CastSpell(t.A, "Rootborn Defenses"), TestGame.Pick(cat));
        Assert.Equal(2, t.A.Battlefield.Count(c => c.Id.Name == cat.Id.Name));
        Assert.All(t.A.Battlefield.Where(c => c.IsToken), c => Assert.True(Rules.HasKeyword(t.G, c, "indestructible")));
    }

    // ---- Regeneration and "can't be regenerated" ----

    [Fact]
    public void Terror_IgnoresRegeneration()
    {
        var t = new TestGame(["Terror"], ["Hill Giant"]);
        var giant = t.Play(t.B, "Hill Giant");
        (giant.RegenShields, giant.RegenTurn) = (1, t.G.Turn);
        t.Resolve(t.CastSpell(t.A, "Terror"), TestGame.Pick(giant));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
    }

    [Fact]
    public void WrathOfGod_IgnoresRegeneration()
    {
        var t = new TestGame(["Wrath of God"], ["Hill Giant"]);
        var giant = t.Play(t.B, "Hill Giant");
        (giant.RegenShields, giant.RegenTurn) = (1, t.G.Turn);
        t.Resolve(t.CastSpell(t.A, "Wrath of God"));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
    }

    [Fact]
    public void RegenerationShield_LastsOnlyThisTurn()
    {
        var t = new TestGame(["Swords to Plowshares", "Twisted Abomination"]);
        t.Lands(t.A, "Swamp");
        var abomination = t.Play(t.A, "Twisted Abomination");
        t.Activate(abomination, "{B}");
        t.G.Turn++;
        abomination.Boosts.Add(new Boost(0, -9, null, Damage: true));
        Rules.CheckDeaths(t.G, [abomination.CardId]);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(abomination));
    }

    // ---- Split cards ----

    [Fact]
    public void FindFinality_CastsEitherHalf()
    {
        var t = new TestGame(["Find // Finality"]);
        t.Lands(t.A, "Swamp", "Forest");
        t.Cast(t.A, "Find // Finality", half: 0);
        var card = t.Card(t.A, "Find // Finality");
        Assert.Contains(t.G.Pending, p => p.SourceCardId == card.CardId);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(card));
        Assert.NotNull(card.Info.Other); // back to the whole card after casting a half
    }

    [Fact]
    public void FindFinality_SecondHalfIsFinality()
    {
        var info = TestGame.Info("Find // Finality");
        Assert.NotNull(info.Other);
        Assert.Contains(info.Other!.Abilities[0].Effects, e => e is PumpEffect { P: -4, T: -4 });
        Assert.Equal(6, info.Other.ManaValue);
    }
}
