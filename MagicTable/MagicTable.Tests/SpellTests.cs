using MagicTable.Lobby;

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

    // ---- Copying spells ----

    [Fact]
    public void Twincast_CopiesAnOpponentsSpell_WithNewTargets()
    {
        var t = new TestGame(["Twincast"], ["Shock"]);
        var shock = t.CastSpell(t.B, "Shock");
        var twincast = t.CastSpell(t.A, "Twincast");
        Assert.True(t.PendingFrom(twincast).Of.Supported);
        t.Resolve(twincast, TestGame.Pick(shock));

        var copy = t.G.Pending.Single(p => p.SourceCardId == shock.CardId && p.Seat == t.A.Seat);
        var (lifeA, lifeB) = (t.A.Life, t.B.Life);
        t.Resolve(copy, TestGame.PlayerChoice(t.B));
        Assert.Equal(lifeB - 2, t.B.Life);
        t.Resolve(t.PendingFrom(shock), TestGame.PlayerChoice(t.A));
        Assert.Equal(lifeA - 2, t.A.Life);
    }

    [Fact]
    public void NivixGuildmage_CopiesOnlySpellsYouControl()
    {
        var t = new TestGame(["Nivix Guildmage", "Shock"], ["Shock"]);
        t.AllLands(t.A);
        var mage = t.Play(t.A, "Nivix Guildmage");
        var theirs = t.CastSpell(t.B, "Shock");
        var mine = t.CastSpell(t.A, "Shock");
        var copy = Rules.Abilities(mage).Single(a => a.Text.StartsWith("{2}{U}{R}"));
        Assert.True(copy.Supported);

        Assert.Equal([mine.CardId], Rules.Options(t.G, t.A.Seat, copy.Choices[0], mage).Select(o => o.Id));
        Assert.DoesNotContain(theirs.CardId, Rules.Options(t.G, t.A.Seat, copy.Choices[0], mage).Select(o => o.Id));
        t.Activate(mage, "{2}{U}{R}", TestGame.Pick(mine));
        Assert.Equal(2, t.G.Pending.Count(p => p.SourceCardId == mine.CardId && p.Seat == t.A.Seat));
    }

    [Fact]
    public void NarsetsReversal_CopiesTheSpell_AndReturnsItToItsOwnersHand()
    {
        var t = new TestGame(["Narset's Reversal"], ["Shock"]);
        var shock = t.CastSpell(t.B, "Shock");
        t.Resolve(t.CastSpell(t.A, "Narset's Reversal"), TestGame.Pick(shock));

        Assert.Equal(Zone.Hand, t.ZoneOf(shock));
        Assert.Contains(shock, t.B.Hand);
        var only = Assert.Single(t.G.Pending, p => p.SourceCardId == shock.CardId);
        Assert.Equal(t.A.Seat, only.Seat);
    }

    [Fact]
    public void SwarmIntelligence_CopiesInstantsYouCast()
    {
        var t = new TestGame(["Swarm Intelligence", "Shock"]);
        t.AllLands(t.A);
        t.Play(t.A, "Swarm Intelligence");
        t.Cast(t.A, "Shock");
        var shock = t.Card(t.A, "Shock");
        var trigger = t.PendingFrom(t.Card(t.A, "Swarm Intelligence"));
        Assert.True(trigger.Of.Supported);
        t.Resolve(trigger);
        Assert.Equal(2, t.G.Pending.Count(p => p.SourceCardId == shock.CardId));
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

    private static (TestGame T, GameCard Spell) Flowering(int x, params string[] tokens)
    {
        var t = new TestGame(["Full Flowering", "Hill Giant", "Grizzly Bears", .. Enumerable.Repeat("Forest", 2 * x + 1)]);
        foreach (var name in tokens)
        {
            var c = t.Play(t.A, name);
            t.Do(1, new CopyAction(c.CardId));
            t.MoveTo(t.A, c, Zone.Exile);
        }
        // {X}{X}{G}: two Forests for each X.
        t.Lands(t.A, Enumerable.Repeat("Forest", 2 * x + 1).ToArray());
        t.G.Pending.Clear();
        var spell = t.ToHand(t.A, "Full Flowering");
        t.Do(1, new CastAction(spell.CardId, X: x));
        return (t, spell);
    }

    [Fact]
    public void FullFlowering_OneKindOfToken_PopulatesXTimesWithoutAsking()
    {
        var (t, spell) = Flowering(3, "Hill Giant");
        Assert.True(t.PendingFrom(spell).Of.Supported);
        t.Resolve(spell);
        Assert.Equal(4, t.Tokens(t.A));
        Assert.All(t.A.Battlefield.Where(c => c.IsToken), c => Assert.Equal("Hill Giant", c.Id.Name));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void FullFlowering_PicksTheTokenEachTime()
    {
        var (t, spell) = Flowering(3, "Hill Giant", "Grizzly Bears");
        GameCard Token(string name) => t.A.Battlefield.Last(c => c.IsToken && c.Id.Name == name);
        t.Resolve(spell);
        Assert.Equal(2, t.Tokens(t.A));
        t.Resolve(spell, TestGame.Pick(Token("Hill Giant")));
        t.Resolve(spell, TestGame.Pick(Token("Hill Giant"))); // the copy just made
        t.Resolve(spell, TestGame.Pick(Token("Grizzly Bears")));
        Assert.Equal(3, t.A.Battlefield.Count(c => c.IsToken && c.Id.Name == "Hill Giant"));
        Assert.Equal(2, t.A.Battlefield.Count(c => c.IsToken && c.Id.Name == "Grizzly Bears"));
        Assert.Empty(t.G.Pending);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, false)]
    public void FullFlowering_XIsZeroOrNoTokens_DoesNothing(int x, bool token)
    {
        var (t, spell) = Flowering(x, token ? ["Hill Giant"] : []);
        t.Resolve(spell);
        Assert.Equal(token ? 1 : 0, t.Tokens(t.A));
        Assert.Empty(t.G.Pending);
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
    public void Terminus_PutsAllCreaturesOnTheBottomOfTheirOwnersLibraries()
    {
        var t = new TestGame(["Terminus", "Grizzly Bears", "Sol Ring"], ["Hill Giant", "Serra Angel", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var ring = t.Play(t.A, "Sol Ring");
        var giant = t.Play(t.B, "Hill Giant");
        var angel = t.Play(t.B, "Serra Angel");
        t.Do(t.A.Seat, new MoveAction(angel.CardId, Zone.Battlefield, t.A.Seat)); // stolen: still goes to B's library
        var token = t.Play(t.B, "Grizzly Bears");
        token.IsToken = true;
        t.Resolve(t.CastSpell(t.A, "Terminus"));
        Assert.Same(bears, t.A.Library[^1]);
        Assert.Equivalent(new[] { giant.CardId, angel.CardId }, t.B.Library.TakeLast(2).Select(c => c.CardId));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(ring));
        Assert.Null(t.G.TryFind(token.CardId));
        Assert.Empty(t.B.Battlefield);
    }

    [Fact]
    public void Terminus_ACommanderGoesToTheCommandZone_UnlessItsOwnerPutsItOnTheBottom()
    {
        var t = new TestGame(["Terminus"], ["Hill Giant", "Serra Angel"]);
        t.G.Setup = t.G.Setup with { Format = GameFormat.Commander };
        var giant = t.Play(t.B, "Hill Giant");
        var angel = t.Play(t.B, "Serra Angel");
        giant.IsCommander = angel.IsCommander = true;
        t.Resolve(t.CastSpell(t.A, "Terminus"));
        Assert.Equal(Zone.Command, t.ZoneOf(giant));
        Assert.Equal(t.B.Seat, t.PendingFrom(giant).Seat);
        t.Skip(t.PendingFrom(giant));
        t.Resolve(t.PendingFrom(angel));
        Assert.Equal(Zone.Command, t.ZoneOf(giant));
        Assert.Same(angel, t.B.Library[^1]);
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
