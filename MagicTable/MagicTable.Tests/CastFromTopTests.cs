using MagicTable.API;

namespace MagicTable.Tests;

/// <summary>"You may cast [creature] spells [of the chosen type] from the top of your library"
/// (<see cref="CastFromTopEffect"/>, <see cref="Rules.TopCastSource"/>).</summary>
public class CastFromTopTests
{
    private static void OnTop(GamePlayer p, GameCard c)
    {
        p.Library.Remove(c);
        p.Library.Insert(0, c);
    }

    private static TestGame Elves(out GameCard walker, params string[] more)
    {
        var t = new TestGame(["Realmwalker", "Llanowar Elves", "Grizzly Bears", "Giant Growth", "Forest", "Forest", "Forest", "Forest", "Forest", .. more]);
        walker = t.Play(t.A, "Realmwalker");
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        for (var i = 0; i < 4; i++) t.Lands(t.A, "Forest");
        return t;
    }

    private static bool Offered(TestGame t, GameCard c, string kind = "cast") =>
        Advisor.For(t.G, 1).Any(h => h.Kind == kind && h.CardIds.Contains(c.CardId));

    [Fact]
    public void Realmwalker_IsSupported() => Assert.Empty(CardCoverage.Gaps(TestCards.Cards["Realmwalker"]));

    [Fact]
    public void Realmwalker_CastsCreaturesOfTheChosenType_FromTheTop()
    {
        var t = Elves(out var walker);
        var elves = t.Unused(t.A, "Llanowar Elves");
        OnTop(t.A, elves);
        Assert.Null(Rules.TopCastSource(t.A, elves)); // nothing chosen yet
        Assert.False(Offered(t, elves));
        t.Resolve(walker, [Rules.CreatureTypeId("Elf")]);
        Assert.Equal("Realmwalker", Rules.TopCastSource(t.A, elves));
        Assert.True(Offered(t, elves));

        t.Do(1, new CastAction(elves.CardId));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(elves));
        Assert.Equal(1, t.A.Battlefield.Count(c => c.Id.Name == "Forest" && c.Tapped));
        Assert.Equal(0, elves.CastFromHandTurn);
    }

    [Fact]
    public void Realmwalker_NotOtherCards_NorDeeperInTheLibrary()
    {
        var t = Elves(out var walker, "Woodland Changeling");
        t.Resolve(walker, [Rules.CreatureTypeId("Elf")]);
        var elves = t.Unused(t.A, "Llanowar Elves");
        foreach (var other in new[] { "Grizzly Bears", "Giant Growth", "Forest" })
        {
            var card = t.Unused(t.A, other);
            OnTop(t.A, elves);
            OnTop(t.A, card);
            Assert.Null(Rules.TopCastSource(t.A, card));
            Assert.Null(Rules.TopCastSource(t.A, elves)); // second from the top
            Assert.False(Offered(t, card) || Offered(t, card, "land") || Offered(t, elves));
        }
        // Every creature type.
        var changeling = t.Unused(t.A, "Woodland Changeling");
        OnTop(t.A, changeling);
        Assert.True(Offered(t, changeling));
        // Still at sorcery speed, and not without Realmwalker.
        t.G.ActiveSeat = 2;
        Assert.False(Offered(t, changeling));
        Assert.Throws<GameRuleException>(() => t.Do(1, new CastAction(changeling.CardId)));
        t.G.ActiveSeat = 1;
        t.MoveTo(t.A, walker, Zone.Graveyard);
        Assert.Null(Rules.TopCastSource(t.A, changeling));
        Assert.False(Offered(t, changeling));
    }

    [Fact]
    public void Realmwalker_EvokesFromTheTop()
    {
        var t = new TestGame(["Realmwalker", "Shriekmaw", "Swamp", "Swamp"], ["Grizzly Bears"]);
        var walker = t.Play(t.A, "Realmwalker");
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        t.AllLands(t.A);
        var maw = t.Unused(t.A, "Shriekmaw");
        OnTop(t.A, maw);
        Assert.Throws<GameRuleException>(() => t.Do(1, new CastAction(maw.CardId, Evoke: true)));
        t.Resolve(walker, [Rules.CreatureTypeId("Elemental")]);
        Assert.True(Offered(t, maw, "evoke"));
        t.Do(1, new CastAction(maw.CardId, Evoke: true));
        Assert.NotEqual(Zone.Library, t.ZoneOf(maw));
    }

    private static CastFromTopEffect[] Read(string text)
    {
        var info = GameApi.InfoFrom(TestCards.Cards["Grizzly Bears"] with { Name = "Test Card", Text = text });
        return info.Abilities.Where(a => a.Supported).SelectMany(a => a.Effects).OfType<CastFromTopEffect>().ToArray();
    }

    [Theory]
    [InlineData("You may cast instant and sorcery spells from the top of your library.", "Giant Growth", "Grizzly Bears")]
    [InlineData("You may cast Elf spells and noncreature spells from the top of your library.", "Giant Growth", "Grizzly Bears")]
    [InlineData("You may cast Cleric, Elf, and Wizard spells from the top of your library.", "Llanowar Elves", "Grizzly Bears")]
    [InlineData("You may cast creature spells with power 2 or greater from the top of your library.", "Grizzly Bears", "Llanowar Elves")]
    [InlineData("You may play lands and cast spells from the top of your library.", "Giant Growth", null)]
    [InlineData("You may look at the top card of your library any time, and you may play lands from the top of your library.", null, "Grizzly Bears")]
    public void OtherWordings(string text, string? yes, string? no)
    {
        var effects = Read(text);
        Assert.NotEmpty(effects);
        var t = new TestGame(["Giant Growth", "Grizzly Bears", "Llanowar Elves"]);
        bool Allowed(string name) => effects.Any(e => e.Filter?.Matches(t.Card(t.A, name)) == true);
        if (yes != null) Assert.True(Allowed(yes));
        if (no != null) Assert.False(Allowed(no));
        Assert.Equal(text.Contains("play lands"), effects.Any(e => e.Lands != null));
    }

    [Fact]
    public void ALandFromTheTop_IsTheTurnsLandPlay()
    {
        var t = Elves(out var walker);
        walker.Info = GameApi.InfoFrom(TestCards.Cards["Realmwalker"] with { Name = "Test Card", Text = "You may look at the top card of your library any time.\nYou may play lands from the top of your library." });
        var forest = t.Unused(t.A, "Forest");
        OnTop(t.A, forest);
        Assert.True(Offered(t, forest, "land"));
        t.Do(1, new CastAction(forest.CardId));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(forest));
        Assert.Equal(1, t.A.LandsPlayed);
    }
}
