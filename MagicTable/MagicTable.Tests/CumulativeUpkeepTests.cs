namespace MagicTable.Tests;

/// <summary>Cumulative upkeep: an age counter each upkeep, then the cost for each of them or the permanent goes.</summary>
public class CumulativeUpkeepTests
{
    /// <summary>The upkeep trigger, done: the counter is on, and what's returned waits to be paid.</summary>
    private static PendingTrigger Age(TestGame t, GameCard c)
    {
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, t.G.ActiveSeat);
        t.Resolve(t.G.Pending.Last(p => p.SourceCardId == c.CardId && p.Of.Effects is [CumulativeUpkeepEffect]));
        return Payment(t, c);
    }

    private static PendingTrigger Payment(TestGame t, GameCard c) =>
        t.G.Pending.Single(p => p.SourceCardId == c.CardId && p.Of.Effects is [CumulativePayEffect]);

    private static string Skip(TestGame t, PendingTrigger p) => t.Do(p.Seat, new ResolveAction(p.Id, null, Skip: true));

    private static int TappedLands(GamePlayer p) => p.Battlefield.Count(c => c.IsLand && c.Tapped);

    [Fact]
    public void Mana_GrowsWithEachAgeCounter()
    {
        var t = new TestGame(["Mystic Remora"]);
        var fish = t.Play(t.A, "Mystic Remora");
        t.AllLands(t.A);
        t.Resolve(Age(t, fish));
        Assert.Equal(1, fish.Counters["age"]);
        Assert.Equal(1, TappedLands(t.A));
        var second = Age(t, fish);
        Assert.Contains("{2}", second.Of.Text);
        t.Resolve(second);
        Assert.Equal(3, TappedLands(t.A));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(fish));
    }

    [Fact]
    public void NotPaying_SacrificesIt()
    {
        var t = new TestGame(["Mystic Remora"]);
        var fish = t.Play(t.A, "Mystic Remora");
        var pay = Age(t, fish);
        Assert.Throws<GameRuleException>(() => t.Resolve(pay)); // no mana
        t.G.Pending.Clear();
        Assert.Contains("sacrificed", Skip(t, Age(t, fish)));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(fish));
    }

    [Fact]
    public void OnlyOnItsControllersUpkeep()
    {
        var t = new TestGame(["Mystic Remora"]);
        t.Play(t.A, "Mystic Remora");
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, t.B.Seat);
        Assert.Empty(t.G.Pending);
    }

    [Theory]
    [InlineData("{1}{U}{U}", 3, "{3}{U}{U}{U}{U}{U}{U}")]
    [InlineData("{G/W}", 2, "{G/W}{G/W}")]
    public void ManaFor_AddsItUp(string mana, int n, string total) => Assert.Equal(total, new CumulativeUpkeepEffect(mana, mana).ManaFor(n));

    [Fact]
    public void EitherColor_IsPickedForEachCounter()
    {
        var t = new TestGame(["Arctic Nishoba"]);
        var cat = t.Play(t.A, "Arctic Nishoba");
        cat.Counters["age"] = 1;
        t.Lands(t.A, "Forest", "Plains");
        t.Resolve(Age(t, cat));
        Assert.Equal(2, TappedLands(t.A));
        var life = t.A.Life;
        t.Do(1, new MoveAction(cat.CardId, Zone.Graveyard));
        t.Resolve(t.PendingFrom(cat));
        Assert.Equal(life + 4, t.A.Life); // "2 life for each age counter on it"
    }

    [Fact]
    public void Life_AndManaWithLife()
    {
        var t = new TestGame(["Dystopia", "Infernal Darkness"]);
        var d = t.Play(t.A, "Dystopia");
        d.Counters["age"] = 2;
        t.Resolve(Age(t, d));
        Assert.Equal(17, t.A.Life);
        t.G.Pending.Clear();
        t.Do(1, new MoveAction(d.CardId, Zone.Exile));
        var dark = t.Play(t.A, "Infernal Darkness");
        t.Lands(t.A, "Swamp");
        t.Resolve(Age(t, dark));
        Assert.Equal(16, t.A.Life);
        Assert.Equal(1, TappedLands(t.A));
    }

    [Fact]
    public void Aboroth_ShrinksUntilItDies()
    {
        var t = new TestGame(["Aboroth"]);
        var a = t.Play(t.A, "Aboroth");
        t.Resolve(Age(t, a));
        t.Resolve(Age(t, a));
        Assert.Equal(3, a.Counters["-1/-1"]);
        Assert.Equal(6, t.Power(a));
    }

    [Fact]
    public void BraidOfFire_AddsMoreEachTurn()
    {
        var t = new TestGame(["Braid of Fire"]);
        var b = t.Play(t.A, "Braid of Fire");
        b.Counters["age"] = 2;
        t.Resolve(Age(t, b));
        Assert.Equal("RRR", t.A.Pool);
    }

    [Fact]
    public void Sacrifice_NeedsACreatureForEachCounter()
    {
        var t = new TestGame(["Phyrexian Soulgorger", "Grizzly Bears", "Hill Giant"]);
        var s = t.Play(t.A, "Phyrexian Soulgorger");
        s.Counters["age"] = 1;
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.A, "Hill Giant");
        var pay = Age(t, s);
        Assert.Throws<GameRuleException>(() => t.Resolve(pay, TestGame.Pick(bears)));
        t.G.Pending.Clear();
        s.Counters["age"] = 1;
        t.Resolve(Age(t, s), TestGame.Pick(bears, giant));
        Assert.Equal([Zone.Graveyard, Zone.Graveyard, Zone.Battlefield], new[] { bears, giant, s }.Select(t.ZoneOf));
    }

    [Fact]
    public void Sacrifice_TooFewToPay()
    {
        var t = new TestGame(["Phyrexian Soulgorger"]);
        var s = t.Play(t.A, "Phyrexian Soulgorger");
        s.Counters["age"] = 1;
        var pay = Age(t, s);
        Assert.Throws<GameRuleException>(() => t.Resolve(pay, TestGame.Pick(s))); // itself is only one of the two
    }

    [Fact]
    public void Discard_AndDrawForAgeCountersAsItDies()
    {
        var t = new TestGame(["Vexing Sphinx", "Hill Giant"]);
        var s = t.Play(t.A, "Vexing Sphinx");
        var giant = t.ToHand(t.A, "Hill Giant");
        t.Resolve(Age(t, s), TestGame.Pick(giant));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
        s.Counters["age"] = 2;
        t.Do(1, new MoveAction(s.CardId, Zone.Graveyard));
        t.Resolve(t.PendingFrom(s));
        Assert.Equal(2, t.A.Hand.Count);
    }

    [Fact]
    public void JotunGrunt_TwoCardsFromOneGraveyard_ForEachCounter()
    {
        var t = new TestGame(["Jötun Grunt", "Grizzly Bears", "Hill Giant"], ["Grizzly Bears", "Hill Giant"]);
        var g = t.Play(t.A, "Jötun Grunt");
        GameCard a1 = t.ToGraveyard(t.A, "Grizzly Bears"), a2 = t.ToGraveyard(t.A, "Hill Giant"),
            b1 = t.ToGraveyard(t.B, "Grizzly Bears"), b2 = t.ToGraveyard(t.B, "Hill Giant");
        var first = Age(t, g);
        Assert.Throws<GameRuleException>(() => t.Resolve(first, TestGame.Pick(a1, b1)));
        t.G.Pending.Clear();
        t.Resolve(Age(t, g), TestGame.Pick(a1, a2), TestGame.Pick(b1, b2));
        Assert.Equal([Zone.Library, Zone.Library], new[] { a1, b2 }.Select(t.ZoneOf));
        Assert.Same(t.B, t.ControllerOf(b2));
        Assert.Contains(t.A.Library.TakeLast(2), c => c == a1);
    }

    [Fact]
    public void Opponents_GetWhatTheCostGivesThem()
    {
        var t = new TestGame(["Varchild's War-Riders", "Wall of Shards", "Sheltering Ancient"], ["Grizzly Bears"]);
        var riders = t.Play(t.A, "Varchild's War-Riders");
        riders.Counters["age"] = 1;
        t.Resolve(Age(t, riders)); // B is the only opponent: not asked
        Assert.Equal(2, t.Tokens(t.B));
        t.G.Pending.Clear();
        t.Resolve(Age(t, t.Play(t.A, "Wall of Shards")));
        Assert.Equal(21, t.B.Life);
        t.G.Pending.Clear();
        var ancient = t.Play(t.A, "Sheltering Ancient");
        ancient.Counters["age"] = 1;
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Resolve(Age(t, ancient), TestGame.Pick(bears), TestGame.Pick(bears));
        Assert.Equal(2, bears.Counters["+1/+1"]);
    }

    [Fact]
    public void Opponents_AreChosenForEachCounter_WithMoreThanOne()
    {
        var t = new TestGame(["Wall of Shards"], [], []);
        var wall = t.Play(t.A, "Wall of Shards");
        wall.Counters["age"] = 1;
        t.Resolve(Age(t, wall), TestGame.PlayerChoice(t.B), TestGame.PlayerChoice(t.C));
        Assert.Equal((21, 21), (t.B.Life, t.C.Life));
    }

    [Fact]
    public void HeraldOfLeshrac_TakesLands()
    {
        var t = new TestGame(["Herald of Leshrac"]);
        var h = t.Play(t.A, "Herald of Leshrac");
        t.Lands(t.B, "Forest");
        var land = t.B.Battlefield.Single();
        t.Resolve(Age(t, h), TestGame.Pick(land));
        Assert.Same(t.A, t.ControllerOf(land));
    }

    [Fact]
    public void KarplusanMinotaur_FlipsACoinForEachCounter()
    {
        var t = new TestGame(["Karplusan Minotaur"]);
        var m = t.Play(t.A, "Karplusan Minotaur");
        m.Counters["age"] = 2;
        t.Resolve(Age(t, m));
        Assert.Equal((2, 3), (t.G.LastRoll!.Sides, t.G.LastRoll.Results.Length));
        Assert.Equal(3, t.G.Pending.Count(p => p.SourceCardId == m.CardId)); // one for each, won or lost
    }

    [Fact]
    public void ThoughtLash_ExilesTheTopCards_OrTheLibraryWhenNotPaid()
    {
        var t = new TestGame(["Thought Lash"]);
        var l = t.Play(t.A, "Thought Lash");
        t.Resolve(Age(t, l));
        Assert.Single(t.A.Exile);
        Skip(t, Age(t, l));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(l));
        t.Resolve(t.PendingFrom(l));
        Assert.Empty(t.A.Library);
    }

    [Fact]
    public void BalduvianFallen_CountsTheBlackAndRedSpent()
    {
        var t = new TestGame(["Balduvian Fallen"]);
        var f = t.Play(t.A, "Balduvian Fallen");
        f.Counters["age"] = 2;
        t.Lands(t.A, "Forest", "Island", "Swamp", "Mountain");
        var power = t.Power(f);
        t.Resolve(Age(t, f));
        t.Resolve(t.G.Pending.Last(p => p.SourceCardId == f.CardId));
        Assert.Equal(power + 2, t.Power(f));
    }

    [Fact]
    public void HibernationsEnd_FindsACreatureOfThatManaValue()
    {
        var t = new TestGame(["Hibernation's End", "Grizzly Bears", "Hill Giant"]);
        var h = t.Play(t.A, "Hibernation's End");
        h.Counters["age"] = 1;
        t.Lands(t.A, "Forest", "Island");
        t.Resolve(Age(t, h));
        var find = t.G.Pending.Last(p => p.SourceCardId == h.CardId);
        Assert.Equal(["Grizzly Bears"], Rules.Views(t.G, 1, find.Of, h)[0].Options.Select(o => o.Label));
        var bears = t.Unused(t.A, "Grizzly Bears");
        t.Resolve(find, TestGame.Pick(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
    }

    [Fact]
    public void EarthenGoo_IsBiggerForEachAgeCounter()
    {
        var t = new TestGame(["Earthen Goo"]);
        var g = t.Play(t.A, "Earthen Goo");
        var power = t.Power(g);
        g.Counters["age"] = 3;
        Assert.Equal(power + 3, t.Power(g));
    }

    [Fact]
    public void GivenByAnotherCard_TheCreatureHasIt()
    {
        var t = new TestGame(["Mana Chains"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Play(t.A, "Mana Chains").AttachedTo = bears.CardId;
        t.G.Pending.Clear();
        t.G.ActiveSeat = 2;
        var pay = Age(t, bears);
        Assert.Equal(2, pay.Seat);
        Skip(t, pay);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
    }

    [Fact]
    public void BreathOfDreams_GivesItToEveryonesGreenCreatures()
    {
        var t = new TestGame(["Breath of Dreams", "Hill Giant"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.A, "Hill Giant");
        t.Play(t.A, "Breath of Dreams");
        Rules.RefreshGrants(t.G);
        Assert.Contains(Rules.Abilities(bears), a => a.Effects is [CumulativeUpkeepEffect]);
        Assert.Empty(Rules.Abilities(giant));
    }

    [Fact]
    public void SnowMana_ComesFromSnowSources()
    {
        var t = new TestGame(["Glacial Plating", "Snow-Covered Forest", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var p = t.Play(t.A, "Glacial Plating");
        p.AttachedTo = bears.CardId;
        t.G.Pending.Clear();
        t.Lands(t.A, "Forest");
        var pay = Age(t, p);
        Assert.Throws<GameRuleException>(() => t.Resolve(pay));
        t.G.Pending.Clear();
        p.Counters.Clear();
        var snow = t.Play(t.A, "Snow-Covered Forest");
        t.Resolve(Age(t, p));
        Assert.True(snow.Tapped);
        Assert.Equal(5, t.Power(bears));
    }

    [Theory]
    [InlineData("Old Fogey")]
    [InlineData("Toy Boat")]
    [InlineData("Psychic Vortex")]
    [InlineData("Firestorm Hellkite")]
    public void Reads(string name) =>
        Assert.Contains(TestGame.Info(name).Abilities, a => a.Supported && a.Trigger?.Event == TriggerEvent.Upkeep && a.Effects is [CumulativeUpkeepEffect]);
}
