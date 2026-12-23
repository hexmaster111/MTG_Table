using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Flashback costs that aren't only mana (Game/Rules/Flashback.cs).</summary>
public class FlashbackTests
{
    private static string Flashback(TestGame t, GameCard c)
    {
        t.TurnOf(c.Owner);
        t.G.Phase = TurnPhase.Main1;
        return t.Do(c.Owner, new CastAction(c.CardId));
    }

    private static int Tapped(GamePlayer p) => p.Battlefield.Count(c => c.Tapped);

    private static PendingTrigger Spell(TestGame t, GameCard c) => t.G.Pending.Single(p => p.SourceCardId == c.CardId && p.Custom == null);

    private static PendingTrigger Cost(TestGame t, GameCard c) => t.G.Pending.Single(p => p.SourceCardId == c.CardId && p.Custom != null);

    [Fact]
    public void DeepAnalysis_ManaAndLife_ThenExiled()
    {
        var t = new TestGame(["Deep Analysis", "Island", "Island", "Island", "Island", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears"]);
        t.Lands(t.A, "Island", "Island", "Island", "Island");
        var deep = t.ToGraveyard(t.A, "Deep Analysis");
        var view = TableGame.View(t.G, deep, 1).Flashback!;
        Assert.Equal(("{1}{U}, Pay 3 life", "{1}{U}"), (view.Cost, view.Mana));
        Flashback(t, deep);
        Assert.Equal(17, t.A.Life);
        Assert.Equal(2, Tapped(t.A));
        Assert.Equal(Zone.Exile, t.ZoneOf(deep));
        var hand = t.A.Hand.Count;
        t.Resolve(deep, TestGame.PlayerChoice(t.A));
        Assert.Equal(hand + 2, t.A.Hand.Count);
        Assert.Equal(Zone.Exile, t.ZoneOf(deep));
    }

    [Fact]
    public void DeepAnalysis_FromHand_CostsNoLife()
    {
        var t = new TestGame(["Deep Analysis", "Island", "Island", "Island", "Island"]);
        t.Lands(t.A, "Island", "Island", "Island", "Island");
        t.Cast(t.A, "Deep Analysis");
        Assert.Equal(20, t.A.Life);
        Assert.Equal(4, Tapped(t.A));
        var deep = t.Card(t.A, "Deep Analysis");
        Assert.Equal(Zone.Graveyard, t.ZoneOf(deep));
    }

    [Fact]
    public void DeepAnalysis_NeedsTheLife()
    {
        var t = new TestGame(["Deep Analysis", "Island", "Island"]);
        t.Lands(t.A, "Island", "Island");
        var deep = t.ToGraveyard(t.A, "Deep Analysis");
        t.TurnOf(1);
        t.G.Phase = TurnPhase.Main1;
        Assert.Contains(Advisor.For(t.G, 1), h => h.Kind == "cast" && h.CardIds.Contains(deep.CardId));
        t.A.Life = 2;
        Assert.DoesNotContain(Advisor.For(t.G, 1), h => h.Kind == "cast" && h.CardIds.Contains(deep.CardId));
        Assert.Throws<GameRuleException>(() => Flashback(t, deep));
        Assert.Equal((2, 0, Zone.Graveyard), (t.A.Life, Tapped(t.A), t.ZoneOf(deep)));
        t.A.Life = 3;
        Flashback(t, deep);
        Assert.Equal(0, t.A.Life);
    }

    [Fact]
    public void DreadReturn_SacrificesThreeCreatures_BeforeItResolves()
    {
        var t = new TestGame(["Dread Return", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears", "Shriekmaw"]);
        var dread = t.ToGraveyard(t.A, "Dread Return");
        var maw = t.ToGraveyard(t.A, "Shriekmaw");
        GameCard[] bears = [t.Play(t.A, "Grizzly Bears"), t.Play(t.A, "Grizzly Bears")];
        Assert.Throws<GameRuleException>(() => Flashback(t, dread));
        bears = [.. bears, t.Play(t.A, "Grizzly Bears")];
        Flashback(t, dread); // no lands at all
        Assert.Throws<GameRuleException>(() => t.Resolve(Spell(t, dread), TestGame.Pick(maw)));
        Assert.Throws<GameRuleException>(() => t.Resolve(Cost(t, dread), TestGame.Pick(bears[0], bears[1])));
        t.Resolve(Cost(t, dread), TestGame.Pick(bears));
        Assert.All(bears, b => Assert.Equal(Zone.Graveyard, t.ZoneOf(b)));
        t.Resolve(Spell(t, dread), TestGame.Pick(maw));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(maw));
        Assert.Equal(Zone.Exile, t.ZoneOf(dread));
    }

    [Fact]
    public void LavaDart_SacrificesAMountain()
    {
        var t = new TestGame(["Lava Dart", "Mountain", "Island"]);
        t.Lands(t.A, "Island");
        var dart = t.ToGraveyard(t.A, "Lava Dart");
        Assert.Throws<GameRuleException>(() => Flashback(t, dart));
        t.Lands(t.A, "Mountain");
        var mountain = t.A.Battlefield.Single(c => c.Id.Name == "Mountain");
        Flashback(t, dart);
        Assert.Throws<GameRuleException>(() => t.Resolve(Cost(t, dart), TestGame.Pick(t.A.Battlefield.Single(c => c.Id.Name == "Island"))));
        t.Resolve(Cost(t, dart), TestGame.Pick(mountain));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(mountain));
        t.Resolve(Spell(t, dart), TestGame.PlayerChoice(t.B));
        Assert.Equal(19, t.B.Life);
    }

    [Fact]
    public void BattleScreech_TapsThreeWhiteCreatures()
    {
        var t = new TestGame(["Battle Screech", "Battle Screech", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears"); // not white
        var first = t.CastSpell(t.A, "Battle Screech");
        t.Resolve(first);
        Assert.Throws<GameRuleException>(() => Flashback(t, first)); // two Birds
        t.Resolve(t.CastSpell(t.A, "Battle Screech"));
        var birds = t.A.Battlefield.Where(c => c.IsToken).ToArray();
        Assert.Equal(4, birds.Length);
        Flashback(t, first);
        Assert.Throws<GameRuleException>(() => t.Resolve(Cost(t, first), TestGame.Pick(birds[0], birds[1], bears)));
        t.Resolve(Cost(t, first), TestGame.Pick(birds[0], birds[1], birds[2]));
        Assert.Equal(3, Tapped(t.A));
        t.Resolve(Spell(t, first));
        Assert.Equal(6, t.Tokens(t.A));
        Assert.Equal(Zone.Exile, t.ZoneOf(first));
    }

    [Fact]
    public void Discard_WithMana()
    {
        var info = TestGame.Info("Twinned Vision");
        Assert.NotNull(info.Flashback);
        var pick = info.FlashbackExtra!.Pick!;
        Assert.Equal((Zone.Hand, 1, 1), (pick.Zone, pick.Min, pick.Max));
        var t = new TestGame(["Twinned Vision", "Island", "Island", "Island", "Grizzly Bears"]);
        t.Lands(t.A, "Island", "Island", "Island");
        var vision = t.ToGraveyard(t.A, "Twinned Vision");
        var bears = t.ToHand(t.A, "Grizzly Bears");
        Flashback(t, vision);
        Assert.Equal(3, Tapped(t.A));
        t.Resolve(Cost(t, vision), TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
    }
}
