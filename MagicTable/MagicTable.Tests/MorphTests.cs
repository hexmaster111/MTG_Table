using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Morph: cast face down for {3}, turned face up for the morph cost.</summary>
public class MorphTests
{
    private static string CastFaceDown(TestGame t, GameCard c) => t.Do(c.Owner, new CastAction(c.CardId, FaceDown: true));
    private static int Tapped(GamePlayer p) => p.Battlefield.Count(c => c.Tapped);

    private static void Untap(GamePlayer p) { foreach (var c in p.Battlefield) c.Tapped = false; }

    [Fact]
    public void CastFaceDown_ForThreeOfAnyMana_IsAHiddenTwoTwo()
    {
        var t = new TestGame(["Grim Haruspex"]);
        t.Lands(t.A, "Forest", "Forest", "Forest");
        var haruspex = t.ToHand(t.A, "Grim Haruspex");
        var log = CastFaceDown(t, haruspex);
        Assert.DoesNotContain("Haruspex", log);
        Assert.DoesNotContain(t.G.Notes, n => n.Contains("Haruspex"));
        Assert.Contains(haruspex, t.A.Battlefield);
        Assert.True(haruspex is { FaceDown: true, Manifested: false });
        Assert.Equal((2, 2), (t.Power(haruspex), t.Toughness(haruspex)));
        Assert.Equal(3, Tapped(t.A));
        Assert.Equal(1, t.A.CreatureSpellsThisTurn);
        // What the table shows as just cast: only its controller sees which card.
        var played = Assert.Single(t.G.Played!.Cards);
        Assert.Null(TableGame.View(t.G, played, 2).Name);
        Assert.Null(TableGame.View(t.G, played, null).Name);
    }

    [Fact]
    public void ItsAbilityWorksOnlyFaceUp()
    {
        var t = new TestGame(["Grim Haruspex", "Grizzly Bears", "Serra Angel"]);
        t.Lands(t.A, "Swamp", "Swamp", "Swamp");
        var haruspex = t.ToHand(t.A, "Grim Haruspex");
        CastFaceDown(t, haruspex);
        t.Do(1, new MoveAction(t.Play(t.A, "Grizzly Bears").CardId, Zone.Graveyard));
        Assert.Empty(t.G.Pending);

        Assert.Throws<GameRuleException>(() => t.Do(1, new TurnFaceUpAction(haruspex.CardId))); // no mana left
        Untap(t.A);
        t.G.ActiveSeat = 2; // at any time
        t.Do(1, new TurnFaceUpAction(haruspex.CardId));
        Assert.False(haruspex.FaceDown);
        Assert.Equal(1, Tapped(t.A)); // {B}, not its mana cost
        Assert.Equal((3, 2), (t.Power(haruspex), t.Toughness(haruspex)));
        Assert.Empty(haruspex.Counters);

        var angel = t.Play(t.A, "Serra Angel");
        var hand = t.A.Hand.Count;
        t.Do(1, new MoveAction(angel.CardId, Zone.Graveyard));
        t.Resolve(haruspex);
        Assert.Equal(hand + 1, t.A.Hand.Count);
    }

    [Fact]
    public void ACastThatFails_LeavesTheCardAsItWas()
    {
        var t = new TestGame(["Grim Haruspex", "Grizzly Bears"]);
        t.Lands(t.A, "Swamp", "Swamp");
        var haruspex = t.ToHand(t.A, "Grim Haruspex");
        Assert.Throws<GameRuleException>(() => CastFaceDown(t, haruspex)); // {3}
        Assert.False(haruspex.FaceDown);
        Assert.Contains(haruspex, t.A.Hand);
        t.AllLands(t.A);
        t.G.ActiveSeat = 2;
        Assert.Throws<GameRuleException>(() => CastFaceDown(t, haruspex)); // sorcery speed
        t.G.ActiveSeat = 1;
        Assert.Throws<GameRuleException>(() => CastFaceDown(t, t.ToHand(t.A, "Grizzly Bears"))); // no morph
    }

    [Fact]
    public void CastFaceUp_IsStillItself()
    {
        var t = new TestGame(["Grim Haruspex"]);
        t.AllLands(t.A);
        var haruspex = t.Cast(t.A, "Grim Haruspex");
        Assert.False(t.Card(t.A, "Grim Haruspex").FaceDown);
        Assert.Equal(3, Tapped(t.A));
    }

    [Fact]
    public void Megamorph_AddsACounter()
    {
        var t = new TestGame(["Ainok Survivalist"]);
        t.Lands(t.A, "Forest", "Forest", "Forest");
        var ainok = t.ToHand(t.A, "Ainok Survivalist");
        CastFaceDown(t, ainok);
        Untap(t.A);
        t.Do(1, new TurnFaceUpAction(ainok.CardId));
        Assert.Equal(2, Tapped(t.A));
        Assert.Equal(1, ainok.Counters.GetValueOrDefault("+1/+1"));
        Assert.Equal((3, 2), (t.Power(ainok), t.Toughness(ainok)));
    }

    [Fact]
    public void Manifested_CanBeTurnedUpForEitherCost()
    {
        var t = new TestGame(["Grim Haruspex"]);
        t.AllLands(t.A);
        var haruspex = t.Play(t.A, "Grim Haruspex");
        haruspex.FaceDown = haruspex.Manifested = true;
        Assert.Equal(["{B}", "{2}{B}"], TableGame.View(t.G, haruspex, 1, 1).FaceUp!.Select(f => f.Cost));
        t.Do(1, new TurnFaceUpAction(haruspex.CardId, Option: 1));
        Assert.Equal(3, Tapped(t.A));
        Assert.False(haruspex.FaceDown || haruspex.Manifested);
    }

    [Fact]
    public void ALandWithMorph_IsCast_NotPlayed()
    {
        var t = new TestGame(["Zoetic Cavern"]);
        t.Lands(t.A, "Forest", "Forest", "Forest");
        var played = t.A.LandsPlayed;
        var cavern = t.ToHand(t.A, "Zoetic Cavern");
        CastFaceDown(t, cavern);
        Assert.True(Rules.IsCreature(cavern));
        Assert.Equal(played, t.A.LandsPlayed);
        Untap(t.A);
        t.Do(1, new TurnFaceUpAction(cavern.CardId));
        Assert.False(Rules.IsCreature(cavern));
        Assert.True(cavern.IsLand);
    }

    [Fact]
    public void ThePhoneOffersIt()
    {
        var t = new TestGame(["Grim Haruspex"]);
        t.Lands(t.A, "Forest", "Forest", "Forest");
        var haruspex = t.ToHand(t.A, "Grim Haruspex");
        var view = TableGame.View(t.G, haruspex, 1);
        Assert.NotNull(view.CastBlocked); // no black mana
        Assert.Null(view.Morph!.Blocked);
        Assert.Equal(3, view.Morph.PayWith!.Length);
        Assert.False(haruspex.FaceDown);
        Assert.Null(TableGame.View(t.G, haruspex, 2).Morph);
        Assert.Contains(Advisor.For(t.G, 1), h => h.Kind == "morph" && h.CardIds.Contains(haruspex.CardId));

        CastFaceDown(t, haruspex);
        Assert.NotNull(TableGame.View(t.G, haruspex, 1, 1).FaceUp!.Single().Blocked);
        Untap(t.A);
        t.Lands(t.A, "Swamp");
        Assert.Null(TableGame.View(t.G, haruspex, 1, 1).FaceUp!.Single().Blocked);
        Assert.Null(TableGame.View(t.G, haruspex, 2, 1).FaceUp); // the others don't see its cost
        Assert.Contains(Advisor.For(t.G, 1), h => h.Kind == "faceUp" && h.CardIds.Contains(haruspex.CardId));
    }
}
