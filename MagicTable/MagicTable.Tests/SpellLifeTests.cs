using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>"As an additional cost to cast this spell, pay X life." (Game/Rules/SpellLife.cs).</summary>
public class SpellLifeTests
{
    private static string Cast(TestGame t, GamePlayer p, string name, int x = 0)
    {
        var c = t.ToHand(p, name);
        t.TurnOf(p.Seat);
        t.G.Phase = TurnPhase.Main1;
        return t.Do(p.Seat, new CastAction(c.CardId, x));
    }

    private static int Tapped(GamePlayer p) => p.Battlefield.Count(c => c.Tapped);

    [Theory]
    [InlineData("Toxic Deluge")]
    [InlineData("Hatred")]
    [InlineData("Withering Boon")]
    [InlineData("Fumarole")]
    [InlineData("Bond of Agony")]
    public void No_gaps(string card) => Assert.Empty(CardCoverage.Gaps(TestCards.Cards[card]));

    [Fact]
    public void ToxicDeluge_PaysX_AndShrinksByX()
    {
        var t = new TestGame(["Toxic Deluge", "Swamp", "Swamp", "Swamp", "Grizzly Bears"], ["Serra Angel"]);
        t.Lands(t.A, "Swamp", "Swamp", "Swamp");
        var bears = t.Play(t.A, "Grizzly Bears");
        var angel = t.Play(t.B, "Serra Angel");
        var log = Cast(t, t.A, "Toxic Deluge", 3);
        Assert.Contains("X = 3", log);
        Assert.Equal((17, 20, 3), (t.A.Life, t.B.Life, Tapped(t.A))); // paid as it is cast, only by its caster
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        t.Resolve(t.Card(t.A, "Toxic Deluge"));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal((1, 1), (Rules.Power(t.G, t.B, angel), Rules.Toughness(t.G, t.B, angel, false)));
        Assert.Equal(17, t.A.Life);
    }

    [Fact]
    public void ToxicDeluge_XIsAtMostYourLife()
    {
        var t = new TestGame(["Toxic Deluge", "Swamp", "Swamp", "Swamp"]);
        t.Lands(t.A, "Swamp", "Swamp", "Swamp");
        var deluge = t.ToHand(t.A, "Toxic Deluge");
        t.A.Life = 4;
        var view = TableGame.View(t.G, deluge, 1);
        Assert.Equal(("X", 4), (view.PayLife, view.MaxX));
        Assert.Throws<GameRuleException>(() => Cast(t, t.A, "Toxic Deluge", 5));
        Assert.Equal((4, 0, Zone.Hand), (t.A.Life, Tapped(t.A), t.ZoneOf(deluge)));
        t.Do(1, new CastAction(deluge.CardId, 0)); // X = 0 costs nothing
        Assert.Equal((4, 3), (t.A.Life, Tapped(t.A)));
    }

    [Fact]
    public void WitheringBoon_PaysAFixedAmount()
    {
        var t = new TestGame(["Withering Boon", "Swamp", "Swamp"]);
        t.Lands(t.A, "Swamp", "Swamp");
        t.A.Life = 2;
        Assert.Throws<GameRuleException>(() => Cast(t, t.A, "Withering Boon"));
        Assert.Equal((2, 0), (t.A.Life, Tapped(t.A)));
        t.A.Life = 5;
        t.Do(1, new CastAction(t.Card(t.A, "Withering Boon").CardId));
        Assert.Equal((2, 2), (t.A.Life, Tapped(t.A)));
    }

    [Fact]
    public void BondOfAgony_PaysManaAndLifeForTheSameX()
    {
        var t = new TestGame(["Bond of Agony", "Swamp", "Swamp", "Swamp", "Swamp"]);
        t.Lands(t.A, "Swamp", "Swamp", "Swamp", "Swamp");
        var bond = t.ToHand(t.A, "Bond of Agony");
        Assert.Equal(3, TableGame.View(t.G, bond, 1).MaxX); // the mana
        t.A.Life = 2;
        Assert.Equal(2, TableGame.View(t.G, bond, 1).MaxX); // the life
        t.A.Life = 20;
        Cast(t, t.A, "Bond of Agony", 3);
        Assert.Equal((17, 4), (t.A.Life, Tapped(t.A)));
        t.Resolve(bond);
        Assert.Equal((17, 17), (t.A.Life, t.B.Life));
    }

    /// <summary>Cast by an effect without paying its mana cost: the life is still to be paid, X picked before it resolves.</summary>
    [Fact]
    public void ToxicDeluge_CastForFree_StillCostsTheLife()
    {
        var t = new TestGame(["Toxic Deluge", "Grizzly Bears"], ["Serra Angel"]);
        var angel = t.Play(t.B, "Serra Angel");
        var deluge = t.MoveTo(t.A, t.ToHand(t.A, "Toxic Deluge"), Zone.Exile);
        Rules.Custom(t.G, 1, deluge, new Ability(AbilityKind.Triggered, "cast it", [new CastFreeEffect()], true, []));
        t.Resolve(t.G.Pending.Single());
        var spell = t.G.Pending.Single(p => p.Custom == null);
        var cost = t.G.Pending.Single(p => p.Custom != null);
        Assert.Throws<GameRuleException>(() => t.Resolve(spell));
        t.Resolve(cost, [5]); // X = 4
        Assert.Equal(16, t.A.Life);
        t.Resolve(t.G.Pending.Single());
        Assert.Equal(Zone.Graveyard, t.ZoneOf(angel));
    }
}
