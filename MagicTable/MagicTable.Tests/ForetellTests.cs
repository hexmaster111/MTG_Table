using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Foretell: pay {2} to exile a card from the hand face down; cast it on a later turn for its foretell cost.</summary>
public class ForetellTests
{
    private static GameCard Foretell(TestGame t, GamePlayer p, string name)
    {
        var c = t.ToHand(p, name);
        t.Do(p.Seat, new ForetellAction(c.CardId));
        return c;
    }

    private static string CastIt(TestGame t, GamePlayer p, GameCard c, int x = 0) => t.Do(p.Seat, new CastAction(c.CardId, X: x));

    private static int Tapped(GamePlayer p) => p.Battlefield.Count(c => c.Tapped);

    [Fact]
    public void Foretold_ForTwo_FaceDownInExile_AndNotNamed()
    {
        var t = new TestGame(["Behold the Multiverse"]);
        t.AllLands(t.A);
        var c = t.ToHand(t.A, "Behold the Multiverse");
        var log = t.Do(1, new ForetellAction(c.CardId));
        Assert.Equal(Zone.Exile, t.ZoneOf(c));
        Assert.True(c.Foretold);
        Assert.Equal(2, Tapped(t.A));
        Assert.DoesNotContain("Behold", log);

        // Only its owner sees what it is, with what it costs to cast.
        foreach (var viewer in new int?[] { null, 2 })
        {
            var theirs = TableGame.View(t.G, c, viewer);
            Assert.Null(theirs.Name);
            Assert.Null(theirs.ArtUuid);
            Assert.Null(theirs.ManaCost);
            Assert.True(theirs.FaceDown);
        }
        var mine = TableGame.View(t.G, c, 1);
        Assert.Equal("Behold the Multiverse", mine.Name);
        Assert.Equal("{1}{U}", mine.ManaCost);
        Assert.NotNull(mine.CastBlocked);
    }

    [Fact]
    public void CastOnALaterTurn_ForItsForetellCost()
    {
        var t = new TestGame(["Augury Raven"]);
        t.AllLands(t.A);
        var raven = Foretell(t, t.A, "Augury Raven");
        Assert.Throws<GameRuleException>(() => CastIt(t, t.A, raven));

        t.TurnOf(2);
        Assert.Throws<GameRuleException>(() => CastIt(t, t.A, raven)); // a creature: not on another player's turn
        t.TurnOf(1);
        Assert.Contains(Advisor.For(t.G, 1), h => h.Kind == "cast" && h.CardIds.Contains(raven.CardId));
        CastIt(t, t.A, raven);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(raven));
        Assert.False(raven.Foretold);
        Assert.Equal(2, Tapped(t.A)); // {1}{U}, not {3}{U}
    }

    [Fact]
    public void AnInstant_CanBeCastOnAnotherPlayersTurn_ButOnlyByItsOwner()
    {
        var t = new TestGame(["Behold the Multiverse"]);
        t.AllLands(t.A);
        t.AllLands(t.B);
        var c = Foretell(t, t.A, "Behold the Multiverse");
        t.TurnOf(2);
        Assert.Throws<GameRuleException>(() => CastIt(t, t.B, c));
        CastIt(t, t.A, c);
        Assert.NotNull(t.PendingFrom(c));
    }

    [Fact]
    public void Foretelling_OnlyOnYourTurn_OnlyWithForetell_OnlyWithTheMana()
    {
        var t = new TestGame(["Augury Raven", "Shock"]);
        var raven = t.ToHand(t.A, "Augury Raven");
        var shock = t.ToHand(t.A, "Shock");
        Assert.Throws<GameRuleException>(() => t.Do(1, new ForetellAction(raven.CardId))); // no mana
        t.AllLands(t.A);
        Assert.Throws<GameRuleException>(() => t.Do(1, new ForetellAction(shock.CardId)));
        Assert.Null(TableGame.View(t.G, shock, 1).Foretell);
        Assert.Equal([raven.CardId], Advisor.For(t.G, 1).Single(h => h.Kind == "foretell").CardIds);
        t.TurnOf(2);
        Assert.Throws<GameRuleException>(() => t.Do(1, new ForetellAction(raven.CardId)));
        Assert.NotNull(TableGame.View(t.G, raven, 1).Foretell!.Blocked);
        Assert.Equal(Zone.Hand, t.ZoneOf(raven));
    }

    [Fact]
    public void Foretelling_WithASpellWaiting()
    {
        var t = new TestGame(["Augury Raven", "Shock"]);
        t.AllLands(t.A);
        t.CastSpell(t.A, "Shock");
        Assert.True(Foretell(t, t.A, "Augury Raven").Foretold);
    }

    [Fact]
    public void MovedOutOfExile_NoLongerForetold()
    {
        var t = new TestGame(["Augury Raven"]);
        t.AllLands(t.A);
        var raven = Foretell(t, t.A, "Augury Raven");
        Assert.DoesNotContain("Raven", t.Do(1, new MoveAction(raven.CardId, Zone.Hand)));
        Assert.False(raven.Foretold);
        t.Do(1, new MoveAction(raven.CardId, Zone.Exile));
        Assert.Equal("Augury Raven", TableGame.View(t.G, raven, 2).Name);
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    public void StarnheimUnleashed_XTokensInstead_IfForetold(bool foretold, int angels)
    {
        var t = new TestGame(["Starnheim Unleashed"]);
        if (foretold)
        {
            t.AllLands(t.A);
            var c = Foretell(t, t.A, "Starnheim Unleashed");
            t.TurnOf(1);
            Assert.True(TableGame.View(t.G, c, 1).MaxX >= 3);
            CastIt(t, t.A, c, x: 3);
            Assert.Equal(7, Tapped(t.A)); // {X}{X}{W}
            t.Resolve(c);
        }
        else t.Resolve(t.CastSpell(t.A, "Starnheim Unleashed"));
        Assert.Equal(angels, t.Tokens(t.A));
    }

    [Theory]
    [InlineData(true, 5)]
    [InlineData(false, 2)]
    public void DelayedBlastFireball_MoreDamage_IfCastFromExile(bool foretold, int damage)
    {
        var t = new TestGame(["Delayed Blast Fireball"]);
        var life = t.B.Life;
        GameCard c;
        if (foretold)
        {
            t.AllLands(t.A);
            c = Foretell(t, t.A, "Delayed Blast Fireball");
            t.TurnOf(1);
            CastIt(t, t.A, c);
        }
        else c = t.CastSpell(t.A, "Delayed Blast Fireball");
        t.Resolve(c);
        Assert.Equal(life - damage, t.B.Life);
    }

    [Fact]
    public void PoisonTheCup_IsReadWhole()
    {
        var ab = TestGame.AbilityOf("Poison the Cup", "Destroy");
        Assert.True(ab.Supported);
        Assert.Null(ab.ByHand);
        Assert.Equal("foretold", Assert.IsType<IfStateEffect>(ab.Effects[^1]).Cond.Kind);
    }

    [Fact]
    public void DreamDevourer_GivesForetell_ForTwoLess_AndTriggers()
    {
        var t = new TestGame(["Dream Devourer", "Hill Giant", "Shock"]);
        var forest = t.ToHand(t.A, "Forest");
        t.AllLands(t.A);
        var devourer = t.Play(t.A, "Dream Devourer");
        var power = t.Power(devourer);
        Assert.Throws<GameRuleException>(() => t.Do(1, new ForetellAction(forest.CardId)));
        t.UntapAll();
        var giant = Foretell(t, t.A, "Hill Giant");
        t.Resolve(devourer);
        Assert.Equal(power + 2, t.Power(devourer));
        // Even once Dream Devourer is gone.
        t.MoveTo(t.A, devourer, Zone.Graveyard);
        t.TurnOf(1);
        Assert.Equal("{1}{R}", TableGame.View(t.G, giant, 1).ManaCost);
        CastIt(t, t.A, giant);
        Assert.Equal(2, Tapped(t.A));
    }

    [Theory]
    [InlineData("{4}{U}{U}", "{2}{U}{U}")]
    [InlineData("{1}{R}", "{R}")]
    [InlineData("{2}", "{0}")]
    [InlineData("{X}{G}", "{X}{G}")]
    public void ManaCostReduced(string cost, string reduced) => Assert.Equal(reduced, Foretelling.Reduced(cost, 2));

    [Fact]
    public void CosmosCharger_OneLess_OnAnyTurn()
    {
        var t = new TestGame(["Cosmos Charger", "Augury Raven"]);
        t.AllLands(t.A);
        t.Play(t.A, "Cosmos Charger");
        t.TurnOf(2);
        Assert.True(Foretell(t, t.A, "Augury Raven").Foretold);
        Assert.Equal(1, Tapped(t.A));
    }

    [Fact]
    public void Ranar_TheFirstEachTurnIsFree()
    {
        var t = new TestGame(["Ranar the Ever-Watchful", "Augury Raven", "Behold the Multiverse"]);
        t.AllLands(t.A);
        t.Play(t.A, "Ranar the Ever-Watchful");
        Foretell(t, t.A, "Augury Raven");
        Assert.Equal(0, Tapped(t.A));
        Foretell(t, t.A, "Behold the Multiverse");
        Assert.Equal(2, Tapped(t.A));
    }

    [Fact]
    public void KarfellHarbinger_PaysForForetelling()
    {
        var t = new TestGame(["Karfell Harbinger", "Augury Raven"]);
        t.Lands(t.A, "Island");
        var harbinger = t.Play(t.A, "Karfell Harbinger");
        Foretell(t, t.A, "Augury Raven");
        Assert.True(harbinger.Tapped);
        // Not for a creature spell.
        t.UntapAll();
        Assert.DoesNotContain(ManaPayment.Sources(t.G, t.A, null, t.A.Exile.Single()), s => s.Card == harbinger);
    }

    [Fact]
    public void EtherealValkyrie_ACardFromTheHand_BecomesForetold()
    {
        var t = new TestGame(["Ethereal Valkyrie", "Hill Giant"]);
        t.Lands(t.A, "Mountain", "Mountain");
        var giant = t.ToHand(t.A, "Hill Giant");
        var valkyrie = t.Play(t.A, "Ethereal Valkyrie");
        var hand = t.A.Hand.Count;
        t.Resolve(valkyrie);
        Assert.Equal(hand + 1, t.A.Hand.Count);
        t.Resolve(valkyrie, TestGame.Pick(giant));
        Assert.True(giant.Foretold);
        Assert.Null(TableGame.View(t.G, giant, 2).Name);
        t.TurnOf(1);
        CastIt(t, t.A, giant);
        Assert.Equal(2, Tapped(t.A));
    }

    [Fact]
    public void TheForetoldSoldier_DealingDamage_IsForetoldAgain()
    {
        var t = new TestGame(["The Foretold Soldier"]);
        t.AllLands(t.A);
        var soldier = t.Play(t.A, "The Foretold Soldier");
        t.TurnOf(1);
        t.Attack(soldier, t.B);
        t.CombatDamage();
        t.Resolve(soldier);
        Assert.Equal(Zone.Exile, t.ZoneOf(soldier));
        Assert.True(soldier.Foretold);
        t.TurnOf(1);
        CastIt(t, t.A, soldier);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(soldier));
    }

    [Fact]
    public void ForetoldCardsAreCounted_AndCardsWithForetellFound()
    {
        var t = new TestGame(["Alrund, God of the Cosmos // Hakka, Whispering Raven", "Augury Raven", "Niko Defies Destiny"]);
        t.AllLands(t.A);
        var alrund = t.Play(t.A, "Alrund, God of the Cosmos // Hakka, Whispering Raven");
        t.ToHand(t.A, "Augury Raven");
        var power = t.Power(alrund);
        Foretell(t, t.A, "Augury Raven");
        Assert.Equal(power, t.Power(alrund)); // from the hand to exile, still counted

        Assert.Equal(1, Rules.CountX(t.G, 1, new XCount { Foretold = true }));
        Assert.True(TestGame.AbilityOf("Niko Defies Destiny", "I —").Supported);
        var f = TestGame.AbilityOf("Niko Defies Destiny", "III —").Choices[0].Filter;
        Assert.True(f.Matches(TestGame.Info("Augury Raven"), false));
        Assert.False(f.Matches(TestGame.Info("Hill Giant"), false));
    }

    [Fact]
    public void SageOfTheBeyond_ForetoldCardsCostTwoLess()
    {
        var t = new TestGame(["Sage of the Beyond", "Battle Mammoth"]);
        t.AllLands(t.A);
        var mammoth = Foretell(t, t.A, "Battle Mammoth");
        t.Play(t.A, "Sage of the Beyond");
        t.TurnOf(1);
        CastIt(t, t.A, mammoth);
        Assert.Equal(2, Tapped(t.A)); // {2}{G}{G} less {2}
    }
}
