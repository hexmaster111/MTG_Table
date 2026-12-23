using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Illusionary Mask: a creature card cast face down for {X}, turned face up as it would deal damage, be dealt
/// damage or become tapped.</summary>
public class IllusionaryMaskTests
{
    private static string Use(TestGame t, int x, GameCard? card, int[]? sources = null) =>
        t.Do(1, new ActivateAction(t.Card(t.A, "Illusionary Mask").CardId, 0, [card == null ? [] : [card.CardId]], Sources: sources, X: x));

    private static int Tapped(GamePlayer p) => p.Battlefield.Count(c => c.Tapped);

    /// <summary>A's creature, on the battlefield face down by the Mask (all of A's lands are out, untapped again).</summary>
    private static (TestGame, GameCard) Masked(string card, int x, params string[] b)
    {
        var t = new TestGame(["Illusionary Mask", card, "Prey Upon", "Shock"], b);
        t.Play(t.A, "Illusionary Mask");
        t.AllLands(t.A);
        var c = t.ToHand(t.A, card);
        Use(t, x, c);
        Assert.True(c is { FaceDown: true, Masked: true });
        t.UntapAll();
        c.EnteredTurn = 0;
        return (t, c);
    }

    [Fact]
    public void CastsItFaceDown_AndTheOthersDontSeeWhat()
    {
        var t = new TestGame(["Illusionary Mask", "Phyrexian Dreadnought"]);
        t.Play(t.A, "Illusionary Mask");
        t.Lands(t.A, "Forest", "Forest", "Forest");
        var c = t.ToHand(t.A, "Phyrexian Dreadnought");
        var log = Use(t, 2, c);
        Assert.DoesNotContain("Dreadnought", log);
        Assert.Contains(c, t.A.Battlefield);
        Assert.Equal((2, 2), (t.Power(c), t.Toughness(c)));
        Assert.Equal(2, Tapped(t.A)); // more than it costs is fine
        Assert.Equal(1, t.A.CreatureSpellsThisTurn);
        Assert.Empty(t.G.Pending); // it entered with no abilities
        Assert.Null(TableGame.View(t.G, c, 2, 1).Name);
        Assert.Empty(FaceDownCards.CostsOf(c)); // no morph: it can't be paid to turn face up
    }

    [Fact]
    public void TheManaHasToFitItsCost()
    {
        var t = new TestGame(["Illusionary Mask", "White Knight"]);
        t.Play(t.A, "Illusionary Mask");
        t.Lands(t.A, "Forest", "Forest", "Plains");
        var knight = t.ToHand(t.A, "White Knight");
        Assert.Throws<GameRuleException>(() => Use(t, 2, knight));
        Assert.Throws<GameRuleException>(() => Use(t, 3, knight));
        Assert.Equal(0, Tapped(t.A));
        t.Lands(t.A, "Plains");
        Assert.Throws<GameRuleException>(() => Use(t, 1, knight));
        var forests = t.A.Battlefield.Where(c => c.Id.Name == "Forest").Select(c => c.CardId).ToArray();
        Assert.Throws<GameRuleException>(() => Use(t, 2, knight, forests)); // picked the wrong mana
        Use(t, 2, knight); // the Plains, not the Forests that are first
        Assert.True(knight.Masked);
        Assert.All(t.A.Battlefield.Where(c => c.IsLand), c => Assert.Equal(c.Id.Name == "Plains", c.Tapped));
    }

    [Fact]
    public void OnlyCreatureCards_AsASorcery_AndItMayBeNone()
    {
        var t = new TestGame(["Illusionary Mask", "Shock", "Grizzly Bears"]);
        t.Play(t.A, "Illusionary Mask");
        t.AllLands(t.A);
        var bears = t.ToHand(t.A, "Grizzly Bears");
        Assert.Throws<GameRuleException>(() => Use(t, 1, t.ToHand(t.A, "Shock")));
        Use(t, 1, null);
        Assert.Contains(bears, t.A.Hand);
        t.G.ActiveSeat = 2;
        Assert.Throws<GameRuleException>(() => Use(t, 2, bears));
    }

    [Fact]
    public void Tapping_TurnsItFaceUp()
    {
        var (t, c) = Masked("Serra Angel", 5);
        var log = t.Do(1, new TapAction(c.CardId, true));
        Assert.Contains("Serra Angel is turned face up", log);
        Assert.True(c is { FaceDown: false, Masked: false, Tapped: true });
        Assert.Equal(4, t.Power(c));
    }

    [Fact]
    public void TurnedFaceUpOnce_ItIsAnOrdinaryCreature()
    {
        var (t, c) = Masked("Serra Angel", 5);
        t.Do(1, new FaceDownAction(c.CardId));
        t.Do(1, new FaceDownAction(c.CardId)); // face down again, by something else
        t.Do(1, new TapAction(c.CardId, true));
        Assert.True(c.FaceDown);
    }

    [Fact]
    public void Attacking_TurnsItFaceUp_AndItDealsItsOwnDamage()
    {
        var (t, c) = Masked("Phyrexian Dreadnought", 1);
        t.Attack(c, t.B);
        Assert.False(c.FaceDown);
        t.CombatDamage();
        Assert.Equal(8, t.B.Life);
        Assert.Contains(c, t.A.Battlefield); // it didn't enter: nothing to sacrifice
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void WithVigilance_ItStaysFaceDown_UntilItDealsDamage()
    {
        var (t, c) = Masked("Hypnotic Specter", 3);
        c.TempKeywords.Add("vigilance");
        t.ToHand(t.B, "Forest");
        t.Attack(c, t.B);
        Assert.True(c.FaceDown);
        Assert.Contains("Hypnotic Specter is turned face up", t.CombatDamage());
        Assert.Equal(18, t.B.Life);
        Assert.NotNull(t.MaybePendingFrom(c)); // it dealt the damage as itself
    }

    [Fact]
    public void Blocking_IsNotTapping_ButTheDamageTurnsItUp()
    {
        var (t, c) = Masked("Serra Angel", 5, "Hill Giant");
        var giant = t.Play(t.B, "Hill Giant");
        t.TurnOf(2);
        t.Attack(giant, t.A);
        t.Block(c, giant);
        Assert.True(c.FaceDown);
        t.CombatDamage();
        Assert.False(c.FaceDown);
        Assert.Contains(c, t.A.Battlefield); // a 4/4, not a 2/2
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
    }

    [Fact]
    public void FirstStrikeItGetsFromTurningUp_IsTooLate()
    {
        var (t, c) = Masked("White Knight", 2, "Grizzly Bears");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.TurnOf(2);
        t.Attack(bears, t.A);
        t.Block(c, bears);
        t.CombatDamage();
        Assert.Equal((Zone.Graveyard, Zone.Graveyard), (t.ZoneOf(c), t.ZoneOf(bears))); // together
    }

    [Fact]
    public void DoubleStrikeItGetsFromTurningUp_StrikesOnce()
    {
        var (t, c) = Masked("Fencing Ace", 2);
        c.TempKeywords.Add("vigilance");
        t.Attack(c, t.B);
        t.CombatDamage();
        Assert.False(c.FaceDown);
        Assert.Equal(19, t.B.Life);
    }

    [Fact]
    public void DamageFromASpell_TurnsItUpFirst()
    {
        var (t, c) = Masked("Serra Angel", 5);
        t.Resolve(t.CastSpell(t.A, "Shock"), TestGame.Pick(c));
        Assert.False(c.FaceDown);
        Assert.Contains(c, t.A.Battlefield);
        Assert.Equal(2, t.Toughness(c));
    }

    [Fact]
    public void Fighting_IsWithItsOwnPower()
    {
        var (t, c) = Masked("Serra Angel", 5, "Hill Giant");
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Prey Upon"), TestGame.Pick(c), TestGame.Pick(giant));
        Assert.False(c.FaceDown);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant)); // 4 damage, not 2
        Assert.Contains(c, t.A.Battlefield);
    }

    [Fact]
    public void XInItsCost_IsZero()
    {
        var (t, c) = Masked("Hooded Hydra", 2);
        Assert.Equal(0, c.CastX);
        Assert.Single(FaceDownCards.CostsOf(c)); // its morph cost still works
    }

    [Fact]
    public void AMorphCastTheUsualWay_StaysFaceDown()
    {
        var t = new TestGame(["Grim Haruspex"]);
        t.Lands(t.A, "Forest", "Forest", "Forest");
        var c = t.ToHand(t.A, "Grim Haruspex");
        t.Do(1, new CastAction(c.CardId, FaceDown: true));
        t.Do(1, new TapAction(c.CardId, true));
        Assert.True(c.FaceDown);
    }
}
