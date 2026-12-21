using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Explore: reveal the top card; a land goes into the hand, else a +1/+1 counter and the card goes back or into the graveyard.</summary>
public class ExploreTests
{
    private static readonly int[] Back = [1], Graveyard = [2];

    /// <summary>Puts cards of player <paramref name="p"/> on top of their library, the first one on top.</summary>
    private static GameCard[] OnTop(GamePlayer p, params string[] names)
    {
        var cards = new List<GameCard>();
        foreach (var n in names) cards.Add(p.Library.First(c => c.Id.Name == n && !cards.Contains(c)));
        foreach (var c in Enumerable.Reverse(cards))
        {
            p.Library.Remove(c);
            p.Library.Insert(0, c);
        }
        return cards.ToArray();
    }

    private static int Counters(GameCard c) => c.Counters.GetValueOrDefault("+1/+1");

    [Fact]
    public void Land_GoesIntoTheHand_NoCounter()
    {
        var t = new TestGame(["Merfolk Branchwalker"]);
        var scout = t.Play(t.A, "Merfolk Branchwalker");
        var land = OnTop(t.A, "Forest")[0];
        t.Resolve(scout);
        Assert.Contains(land, t.A.Hand);
        Assert.Equal(0, Counters(scout));
        Assert.Empty(t.G.Pending);
        Assert.Equal(land.CardId, t.G.Revealed!.Card.CardId);
    }

    [Theory]
    [InlineData(1, Zone.Library)]
    [InlineData(2, Zone.Graveyard)]
    public void Nonland_ACounter_AndTheCardGoesWhereItsControllerSays(int where, Zone zone)
    {
        var t = new TestGame(["Merfolk Branchwalker", "Shock"]);
        var scout = t.Play(t.A, "Merfolk Branchwalker");
        var shock = OnTop(t.A, "Shock")[0];
        t.Resolve(scout);
        Assert.Equal(1, Counters(scout));
        Assert.Contains("Shock", t.PendingFrom(scout).Of.Text);
        Assert.Contains(shock, t.A.Library);
        t.Resolve(scout, [where]);
        Assert.Equal(zone, t.ZoneOf(shock));
        if (zone == Zone.Library) Assert.Same(shock, t.A.Library[0]);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void ExploresAgain_AfterTheFirstCardIsDealtWith()
    {
        var t = new TestGame(["Jadelight Ranger", "Shock"]);
        var ranger = t.Play(t.A, "Jadelight Ranger");
        var cards = OnTop(t.A, "Shock", "Forest");
        t.Resolve(ranger);
        Assert.Contains(cards[1], t.A.Library);
        t.Resolve(ranger, Graveyard);
        Assert.Contains(cards[0], t.A.Graveyard);
        Assert.Contains(cards[1], t.A.Hand);
        Assert.Equal(1, Counters(ranger));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void Skipped_TheCardStays_AndTheRestStillHappens()
    {
        var t = new TestGame(["Jadelight Ranger", "Shock"]);
        var ranger = t.Play(t.A, "Jadelight Ranger");
        var shock = OnTop(t.A, "Shock")[0];
        t.Resolve(ranger);
        t.Skip(t.PendingFrom(ranger));
        Assert.Same(shock, t.A.Library[0]);
        Assert.Equal(2, Counters(ranger)); // the same card again
        Assert.Single(t.G.Pending);
    }

    [Fact]
    public void EmptyLibrary_StillACounter()
    {
        var t = new TestGame(["Merfolk Branchwalker"]);
        var scout = t.Play(t.A, "Merfolk Branchwalker");
        t.A.Library.Clear();
        t.Resolve(scout);
        Assert.Equal(1, Counters(scout));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void LeftTheBattlefield_StillExplores()
    {
        var t = new TestGame(["Merfolk Branchwalker"]);
        var scout = t.Play(t.A, "Merfolk Branchwalker");
        var land = OnTop(t.A, "Forest")[0];
        t.MoveTo(t.A, scout, Zone.Graveyard);
        t.Resolve(scout);
        Assert.Contains(land, t.A.Hand);
    }

    [Fact]
    public void SecondExplore_WhileTheFirstWaits_ComesAfterIt()
    {
        var t = new TestGame(["Path of Discovery", "Merfolk Branchwalker", "Shock"]);
        var path = t.Play(t.A, "Path of Discovery");
        var scout = t.Play(t.A, "Merfolk Branchwalker");
        var cards = OnTop(t.A, "Shock", "Forest");
        t.Resolve(path);
        t.Resolve(t.G.Pending.First(p => p.Custom == null));
        Assert.Contains(cards[1], t.A.Library);
        t.Resolve(t.G.Pending.Single(), Graveyard);
        Assert.Contains(cards[0], t.A.Graveyard);
        Assert.Contains(cards[1], t.A.Hand);
        Assert.Equal(1, Counters(scout));
    }

    [Fact]
    public void TopographyTracker_ExploresTwice()
    {
        var t = new TestGame(["Topography Tracker", "Merfolk Branchwalker"]);
        t.Play(t.A, "Topography Tracker");
        var scout = t.Play(t.A, "Merfolk Branchwalker");
        var lands = OnTop(t.A, "Forest", "Forest");
        t.Resolve(scout);
        Assert.All(lands, l => Assert.Contains(l, t.A.Hand));
    }

    [Fact]
    public void TwistsAndTurns_ScriesFirst()
    {
        var t = new TestGame(["Twists and Turns // Mycoid Maze", "Merfolk Branchwalker", "Shock"]);
        t.Play(t.A, "Twists and Turns // Mycoid Maze");
        var scout = t.Play(t.A, "Merfolk Branchwalker");
        var cards = OnTop(t.A, "Shock", "Forest");
        t.Resolve(scout);
        t.Resolve(scout, TestGame.Pick(cards[0])); // to the bottom
        Assert.Same(cards[0], t.A.Library[^1]);
        Assert.Contains(cards[1], t.A.Hand);
        Assert.Equal(0, Counters(scout));
    }

    [Fact]
    public void ExploreTriggers_LandAndNonland()
    {
        var t = new TestGame(["Nicanzil, Current Conductor", "Wildgrowth Walker", "Merfolk Cave-Diver", "Jadelight Ranger", "Shock"]);
        var nicanzil = t.Play(t.A, "Nicanzil, Current Conductor");
        var walker = t.Play(t.A, "Wildgrowth Walker");
        var diver = t.Play(t.A, "Merfolk Cave-Diver");
        var ranger = t.Play(t.A, "Jadelight Ranger");
        OnTop(t.A, "Forest", "Shock");
        t.Resolve(ranger);
        Assert.Contains("a land card", t.PendingFrom(nicanzil).Of.Text);
        Assert.Single(t.G.Pending, p => p.SourceCardId == walker.CardId);
        t.Resolve(ranger, Back);
        Assert.Contains(t.G.Pending, p => p.SourceCardId == nicanzil.CardId && p.Of.Text.Contains("a nonland card"));
        t.Resolve(t.G.Pending.First(p => p.SourceCardId == walker.CardId));
        Assert.Equal((1, 23), (Counters(walker), t.A.Life));
        var power = t.Power(diver);
        t.Resolve(t.G.Pending.First(p => p.SourceCardId == diver.CardId));
        Assert.Equal(power + 1, t.Power(diver));
    }

    [Fact]
    public void ExploreTriggers_OnlyForItsController()
    {
        var t = new TestGame(["Merfolk Branchwalker"], ["Wildgrowth Walker"]);
        var walker = t.Play(t.B, "Wildgrowth Walker");
        var scout = t.Play(t.A, "Merfolk Branchwalker");
        OnTop(t.A, "Forest");
        t.Resolve(scout);
        Assert.Null(t.MaybePendingFrom(walker));
    }

    [Fact]
    public void Hakbal_EachMerfolkExplores_OneAfterTheOther()
    {
        var t = new TestGame(["Hakbal of the Surging Soul", "Merfolk Branchwalker", "Grizzly Bears", "Shock"]);
        var hakbal = t.Play(t.A, "Hakbal of the Surging Soul");
        var scout = t.Play(t.A, "Merfolk Branchwalker");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.G.Pending.Clear();
        OnTop(t.A, "Shock");
        Rules.TurnEvent(t.G, TriggerEvent.BeginCombat, 1);
        t.Resolve(hakbal);
        t.Resolve(t.G.Pending.Single(), Back);
        t.Resolve(t.G.Pending.Single(), Graveyard);
        Assert.Equal((1, 1, 0), (Counters(hakbal), Counters(scout), Counters(bears)));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void MapToken_TargetCreatureExplores()
    {
        var t = new TestGame(["Spyglass Siren"]);
        t.AllLands(t.A);
        var siren = t.Play(t.A, "Spyglass Siren");
        t.Resolve(siren);
        var map = t.A.Battlefield.Single(c => c.IsToken);
        t.G.ActiveSeat = 1;
        t.A.Library.Clear();
        t.Activate(map, "{1}, {T}, Sacrifice", TestGame.Pick(siren));
        Assert.Equal(1, Counters(siren));
        Assert.DoesNotContain(map, t.A.Battlefield);
    }

    [Fact]
    public void SubterraneanSchooner_OnlyACreatureThatCrewedIt()
    {
        var t = new TestGame(["Subterranean Schooner", "Grizzly Bears", "Hill Giant"]);
        var ship = t.Play(t.A, "Subterranean Schooner");
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.A, "Hill Giant");
        t.G.ActiveSeat = 1;
        t.Activate(ship, "Crew", TestGame.Pick(bears));
        t.Attack(ship, t.B);
        t.A.Library.Clear();
        Assert.Throws<GameRuleException>(() => t.Resolve(ship, TestGame.Pick(giant)));
        t.Resolve(ship, TestGame.Pick(bears));
        Assert.Equal(1, Counters(bears));
    }

    [Fact]
    public void GlowcapLantern_TheEquippedCreatureExplores_AndTheTopCardIsSeen()
    {
        var t = new TestGame(["Glowcap Lantern", "Grizzly Bears"]);
        var lantern = t.Play(t.A, "Glowcap Lantern");
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.False(Rules.SeesTop(t.A));
        lantern.AttachedTo = bears.CardId;
        Assert.True(Rules.SeesTop(t.A));
        t.G.ActiveSeat = 1;
        t.A.Library.Clear();
        t.Attack(bears, t.B);
        t.Resolve(lantern);
        Assert.Equal((1, 0), (Counters(bears), Counters(lantern)));
    }

    [Theory]
    [InlineData(17, false)]
    [InlineData(16, true)]
    public void Amalia_DestroysTheOthers_AtExactlyTwentyPower(int counters, bool alive)
    {
        var t = new TestGame(["Amalia Benavides Aguirre", "Grizzly Bears"]);
        var amalia = t.Play(t.A, "Amalia Benavides Aguirre");
        var bears = t.Play(t.A, "Grizzly Bears");
        amalia.Counters["+1/+1"] = counters;
        t.A.Library.Clear();
        Rules.GainLife(t.G, 1, 1);
        t.Resolve(amalia);
        Assert.Equal(alive, t.A.Battlefield.Contains(bears));
        Assert.Contains(amalia, t.A.Battlefield);
    }

    [Fact]
    public void JadelightSpelunker_ExploresXTimes()
    {
        var t = new TestGame(["Jadelight Spelunker"]);
        var c = t.Play(t.A, "Jadelight Spelunker");
        c.CastX = 3;
        var lands = OnTop(t.A, "Forest", "Forest", "Forest", "Forest");
        t.Resolve(c);
        Assert.Equal(3, lands.Count(t.A.Hand.Contains));
    }

    [Fact]
    public void Defossilize_TheReturnedCreatureExploresTwice()
    {
        var t = new TestGame(["Defossilize", "Grizzly Bears"]);
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var spell = t.CastSpell(t.A, "Defossilize");
        t.A.Library.Clear();
        t.Resolve(spell, TestGame.Pick(bears));
        Assert.Equal(2, Counters(bears));
    }

    [Theory]
    [InlineData("Francisco, Fowl Marauder", "Whenever one or more")]
    [InlineData("Captain Kathryn Janeway", "Whenever Captain Janeway")]
    [InlineData("Lurking Chupacabra", "Whenever a creature")]
    public void OtherWordings_AreRead(string card, string text) => Assert.True(TestGame.AbilityOf(card, text).Supported);
}
