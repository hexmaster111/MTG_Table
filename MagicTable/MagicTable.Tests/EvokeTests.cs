using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Evoke: cast for another cost, then sacrificed when it enters.</summary>
public class EvokeTests
{
    private static string Evoke(TestGame t, GameCard c) => t.Do(c.Owner, new CastAction(c.CardId, Evoke: true));

    private static int Tapped(GamePlayer p) => p.Battlefield.Count(c => c.Tapped);

    private static PendingTrigger Sacrifice(TestGame t, GameCard c) =>
        t.G.Pending.Single(p => p.SourceCardId == c.CardId && p.Custom?.Effects is [EvokeSacrificeEffect]);

    private static PendingTrigger Enters(TestGame t, GameCard c) => t.G.Pending.Single(p => p.SourceCardId == c.CardId && p.Custom == null);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Shriekmaw_CostsTwo_DestroysAndIsSacrificed_InEitherOrder(bool sacrificeFirst)
    {
        var t = new TestGame(["Shriekmaw"], ["Grizzly Bears"]);
        t.AllLands(t.A);
        var bears = t.Play(t.B, "Grizzly Bears");
        var maw = t.ToHand(t.A, "Shriekmaw");
        Evoke(t, maw);
        Assert.Equal(2, Tapped(t.A));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(maw));

        if (sacrificeFirst) t.Resolve(Sacrifice(t, maw));
        t.Resolve(Enters(t, maw), TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        if (!sacrificeFirst) t.Resolve(Sacrifice(t, maw));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(maw));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void CastNormally_ItCostsAllItsMana_AndStays()
    {
        var t = new TestGame(["Shriekmaw"]);
        t.AllLands(t.A);
        t.Cast(t.A, "Shriekmaw");
        Assert.Equal(5, Tapped(t.A));
        Assert.DoesNotContain(t.G.Pending, p => p.Custom != null);
    }

    [Fact]
    public void Blinked_ItIsNewAndStays()
    {
        var t = new TestGame(["Mulldrifter", "Momentary Blink"]);
        t.AllLands(t.A);
        var drifter = t.ToHand(t.A, "Mulldrifter");
        Evoke(t, drifter);
        Assert.Equal(3, Tapped(t.A));
        var sacrifice = Sacrifice(t, drifter);
        t.Resolve(t.CastSpell(t.A, "Momentary Blink"), TestGame.Pick(drifter));
        t.Resolve(sacrifice);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(drifter));
    }

    [Fact]
    public void Countered_NothingIsLeftWaiting()
    {
        var t = new TestGame(["Mulldrifter"], ["Counterspell"]);
        t.AllLands(t.A);
        var drifter = t.ToHand(t.A, "Mulldrifter");
        Evoke(t, drifter);
        t.Resolve(t.CastSpell(t.B, "Counterspell"), TestGame.Pick(drifter));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(drifter));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void Grief_ExilesABlackCardFromTheHand()
    {
        var t = new TestGame(["Grief", "Shriekmaw", "Grizzly Bears"]);
        foreach (var c in t.A.Hand.ToList()) t.MoveTo(t.A, c, Zone.Library);
        var grief = t.ToHand(t.A, "Grief");
        var bears = t.ToHand(t.A, "Grizzly Bears");
        // Grief is black itself, but it's being cast.
        Assert.Throws<GameRuleException>(() => Evoke(t, grief));
        Assert.NotNull(TableGame.View(t.G, grief, 1).Evoke!.Blocked);

        var maw = t.ToHand(t.A, "Shriekmaw");
        Evoke(t, grief); // no lands at all
        var cost = t.G.Pending.First();
        Assert.Throws<GameRuleException>(() => t.Resolve(cost, TestGame.Pick(bears)));
        t.Resolve(cost, TestGame.Pick(maw));
        Assert.Equal(Zone.Exile, t.ZoneOf(maw));
        t.Resolve(Sacrifice(t, grief));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(grief));
    }

    [Fact]
    public void LifeAndMana()
    {
        var t = new TestGame(["Grizzly Bears"]);
        var evoke = Parser.Parse("Test", "Creature", "Evoke—{1}{B}{B}, Pay 3 life.").Evoke!;
        Assert.Equal(("{1}{B}{B}", 3), (evoke.Mana, evoke.Life));
        t.AllLands(t.A);
        var bears = t.ToHand(t.A, "Grizzly Bears");
        bears.Info = bears.Info with { Evoke = evoke };
        t.A.Life = 2;
        Assert.Throws<GameRuleException>(() => Evoke(t, bears));
        t.A.Life = 20;
        Evoke(t, bears);
        Assert.Equal(17, t.A.Life);
        Assert.Equal(3, Tapped(t.A));
    }

    [Fact]
    public void ThePhoneOffersIt_WhenOnlyEvokeCanBePaid()
    {
        var t = new TestGame(["Shriekmaw"], ["Grizzly Bears"]);
        t.Lands(t.A, "Swamp", "Swamp");
        var maw = t.ToHand(t.A, "Shriekmaw");
        var view = TableGame.View(t.G, maw, 1);
        Assert.NotNull(view.CastBlocked);
        Assert.Equal("{1}{B}", view.Evoke!.Cost);
        Assert.Null(view.Evoke.Blocked);
        Assert.Equal(2, view.Evoke.PayWith!.Length);
        Assert.Null(TableGame.View(t.G, maw, 2).Evoke); // hidden from the others
        Assert.Contains(Advisor.For(t.G, 1), h => h.Kind == "evoke" && h.CardIds.Contains(maw.CardId));
    }

    [Fact]
    public void OnlyCardsWithEvoke()
    {
        var t = new TestGame(["Grizzly Bears"]);
        t.AllLands(t.A);
        Assert.Throws<GameRuleException>(() => Evoke(t, t.ToHand(t.A, "Grizzly Bears")));
    }
}
