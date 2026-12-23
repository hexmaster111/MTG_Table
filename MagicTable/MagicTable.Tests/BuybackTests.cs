using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Buyback: an additional cost that puts the card into its owner's hand as the spell resolves.</summary>
public class BuybackTests
{
    private static string Buyback(TestGame t, GameCard c) => t.Do(c.Owner, new CastAction(c.CardId, Kicks: 1));

    private static int Tapped(GamePlayer p) => p.Battlefield.Count(c => c.Tapped);

    private static PendingTrigger Spell(TestGame t, GameCard c) => t.G.Pending.First(p => p.SourceCardId == c.CardId && p.Custom == null);

    private static PendingTrigger Cost(TestGame t, GameCard c) => t.G.Pending.Single(p => p.SourceCardId == c.CardId && p.Custom != null);

    private static (TestGame T, GameCard Capsize, GameCard Bears) Capsize(params string[] more)
    {
        var t = new TestGame(["Capsize", "Island", "Island", "Island", "Island", "Island", "Island", .. more], ["Grizzly Bears", "Counterspell"]);
        t.Lands(t.A, "Island", "Island", "Island", "Island", "Island", "Island");
        return (t, t.ToHand(t.A, "Capsize"), t.Play(t.B, "Grizzly Bears"));
    }

    [Fact]
    public void Capsize_BoughtBack_ReturnsToHand_AsItResolves()
    {
        var (t, capsize, bears) = Capsize();
        var view = TableGame.View(t.G, capsize, 1);
        Assert.True(view.Buyback);
        Assert.Equal("{3}", view.Kicker);
        Assert.Equal(1, view.MaxKicks);
        Buyback(t, capsize);
        Assert.Equal(6, Tapped(t.A));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(capsize)); // waiting to resolve
        t.Resolve(capsize, TestGame.Pick(bears));
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));
        Assert.Equal(Zone.Hand, t.ZoneOf(capsize));
        Assert.Contains(capsize, t.A.Hand);
        Assert.Equal(0, capsize.Kicked);

        // Cast again without it: nothing is left of the buyback.
        t.UntapAll();
        t.Do(1, new CastAction(capsize.CardId));
        Assert.Equal(3, Tapped(t.A));
        t.Resolve(capsize, TestGame.Pick(t.A.Battlefield[0]));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(capsize));
    }

    [Fact]
    public void Capsize_WithoutTheMana_CantBeBoughtBack()
    {
        var (t, capsize, _) = Capsize();
        t.A.Battlefield[0].Tapped = true;
        Assert.Equal(0, TableGame.View(t.G, capsize, 1).MaxKicks);
        Assert.Throws<GameRuleException>(() => Buyback(t, capsize));
        Assert.Throws<GameRuleException>(() => t.Do(1, new CastAction(capsize.CardId, Kicks: 2)));
        Assert.Equal(Zone.Hand, t.ZoneOf(capsize));
    }

    [Fact]
    public void Capsize_Countered_StaysInTheGraveyard()
    {
        var (t, capsize, bears) = Capsize();
        Buyback(t, capsize);
        t.Resolve(t.CastSpell(t.B, "Counterspell"), TestGame.Pick(capsize));
        Assert.Empty(t.G.Pending);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(capsize));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
    }

    [Fact]
    public void Capsize_CounteredByWard_StaysInTheGraveyard()
    {
        var (t, capsize, bears) = Capsize();
        bears.Info = bears.Info with { Keywords = ["ward 2"] };
        Buyback(t, capsize); // no mana left for ward
        t.Resolve(capsize, TestGame.Pick(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(capsize));
    }

    [Fact]
    public void Capsize_ACopyDoesntReturnIt()
    {
        var (t, capsize, bears) = Capsize();
        Buyback(t, capsize);
        new CopySpellEffect(0).Apply(new EffectContext { G = t.G, Seat = 1, Source = bears, Answers = [[capsize.CardId]], Seed = 0 });
        t.Resolve(t.G.Pending[^1], TestGame.Pick(bears));
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(capsize));
        t.Resolve(capsize, TestGame.Pick(t.A.Battlefield[0]));
        Assert.Equal(Zone.Hand, t.ZoneOf(capsize));
    }

    [Fact]
    public void ItLeavesTheStack_NotTheGraveyard()
    {
        var (t, capsize, bears) = Capsize("Llanowar Elves");
        var elves = t.Play(t.A, "Llanowar Elves");
        elves.Info = elves.Info with { Abilities = Parser.Parse("Test", "Creature", "Whenever one or more cards leave your graveyard, you gain 1 life.").Abilities };
        Buyback(t, capsize);
        t.Resolve(capsize, TestGame.Pick(bears));
        Assert.Equal(Zone.Hand, t.ZoneOf(capsize));
        Assert.Null(t.MaybePendingFrom(elves));
        // Really leaving it does trigger.
        t.MoveTo(t.A, capsize, Zone.Graveyard);
        t.MoveTo(t.A, capsize, Zone.Exile);
        Assert.NotNull(t.MaybePendingFrom(elves));
    }

    [Fact]
    public void ConstantMists_SacrificesALand_BeforeItResolves()
    {
        var t = new TestGame(["Constant Mists", "Forest", "Forest"]);
        t.Lands(t.A, "Forest", "Forest");
        var mists = t.ToHand(t.A, "Constant Mists");
        Buyback(t, mists);
        Assert.Equal(2, Tapped(t.A)); // no extra mana
        Assert.Throws<GameRuleException>(() => t.Resolve(Spell(t, mists)));
        var forest = t.A.Battlefield[0];
        t.Resolve(Cost(t, mists), TestGame.Pick(forest));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(forest));
        t.Resolve(mists);
        Assert.Equal(Zone.Hand, t.ZoneOf(mists));
    }

    [Fact]
    public void ConstantMists_CostSkipped_IsNotBoughtBack()
    {
        var t = new TestGame(["Constant Mists", "Forest", "Forest"]);
        t.Lands(t.A, "Forest", "Forest");
        var mists = t.ToHand(t.A, "Constant Mists");
        Buyback(t, mists);
        t.Skip(Cost(t, mists));
        t.Resolve(mists);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(mists));
        Assert.Equal(2, t.A.Battlefield.Count);
    }

    [Fact]
    public void Forbid_DiscardsTwoOtherCards()
    {
        var t = new TestGame(["Forbid", "Llanowar Elves", "Grizzly Bears", "Island", "Island", "Island"], ["Counterspell", "Lightning Bolt"]);
        t.Lands(t.A, "Island", "Island", "Island");
        foreach (var c in t.A.Hand.ToList()) t.MoveTo(t.A, c, Zone.Library);
        var forbid = t.ToHand(t.A, "Forbid");
        var elves = t.ToHand(t.A, "Llanowar Elves");
        var bolt = t.CastSpell(t.B, "Lightning Bolt");
        Assert.Throws<GameRuleException>(() => Buyback(t, forbid)); // Forbid itself doesn't count
        var bears = t.ToHand(t.A, "Grizzly Bears");
        Buyback(t, forbid);
        t.Resolve(Cost(t, forbid), TestGame.Pick(elves, bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(elves));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        t.Resolve(forbid, TestGame.Pick(bolt));
        Assert.Null(t.MaybePendingFrom(bolt));
        Assert.Equal([forbid], t.A.Hand);
    }
}
