using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Fuse: both halves of a split card cast together from the hand, as one spell.</summary>
public class FuseTests
{
    private const string WearTear = "Wear // Tear";

    private static GameCard CastFused(TestGame t, string name)
    {
        t.Cast(t.A, name, half: Fusing.Both);
        return t.Card(t.A, name);
    }

    [Fact]
    public void WearTear_Fused_PaysBothCosts_DestroysBoth()
    {
        var t = new TestGame([WearTear], ["Sol Ring", "Rhystic Study"]);
        var (ring, study) = (t.Play(t.B, "Sol Ring"), t.Play(t.B, "Rhystic Study"));
        t.Lands(t.A, "Mountain", "Mountain", "Plains");
        var card = CastFused(t, WearTear);
        Assert.All(t.A.Battlefield, l => Assert.True(l.Tapped));
        var spell = Assert.Single(t.G.Pending, p => p.SourceCardId == card.CardId); // one spell
        Assert.Equal(2, spell.Of.Choices.Length);
        Assert.Equal(3, spell.Info.ManaValue);
        t.Resolve(spell, TestGame.Pick(ring), TestGame.Pick(study));
        Assert.Equal((Zone.Graveyard, Zone.Graveyard, Zone.Graveyard), (t.ZoneOf(ring), t.ZoneOf(study), t.ZoneOf(card)));
        Assert.NotNull(card.Info.Fused); // the whole card again
        Assert.NotNull(card.Info.Other);
    }

    [Fact]
    public void WearTear_Fused_NeedsTheManaForBoth()
    {
        var t = new TestGame([WearTear], ["Sol Ring"]);
        var ring = t.Play(t.B, "Sol Ring");
        t.Lands(t.A, "Mountain", "Mountain");
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, WearTear, half: Fusing.Both));
        var card = t.Card(t.A, WearTear);
        Assert.Equal(Zone.Hand, t.ZoneOf(card));
        t.Cast(t.A, WearTear); // Wear alone
        Assert.Single(t.PendingFrom(card).Of.Choices);
        t.Resolve(card, TestGame.Pick(ring));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(ring));
    }

    [Fact]
    public void WearTear_Fused_OneTargetGone_TheOtherIsStillDestroyed()
    {
        var t = new TestGame([WearTear], ["Sol Ring", "Rhystic Study"]);
        var (ring, study) = (t.Play(t.B, "Sol Ring"), t.Play(t.B, "Rhystic Study"));
        t.AllLands(t.A);
        var card = CastFused(t, WearTear);
        t.MoveTo(t.B, ring, Zone.Hand);
        t.Resolve(card, [], TestGame.Pick(study));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(study));
    }

    [Fact]
    public void OnlyFromTheHand_AndOnlyWithFuse()
    {
        var t = new TestGame([WearTear, "Find // Finality"]);
        t.AllLands(t.A);
        var card = t.ToGraveyard(t.A, WearTear);
        Assert.Throws<GameRuleException>(() => CastAction.AsHalf(card, Zone.Graveyard, Fusing.Both, () => 0));
        Assert.Equal(0, CastAction.AsHalf(card, Zone.Hand, Fusing.Both, () => 0));
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Find // Finality", half: Fusing.Both));
    }

    [Fact]
    public void Fused_CounteredAsOneSpell()
    {
        var t = new TestGame([WearTear], ["Counterspell", "Sol Ring"]);
        var ring = t.Play(t.B, "Sol Ring");
        t.AllLands(t.A);
        var card = CastFused(t, WearTear);
        t.Resolve(t.CastSpell(t.B, "Counterspell"), TestGame.Pick(card));
        Assert.Null(t.MaybePendingFrom(card));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(ring));
    }

    /// <summary>Trouble isn't read: Toil is done, and Trouble is left to do by hand, which isn't full support of fuse.</summary>
    [Fact]
    public void ToilTrouble_HalfNotRead_IsLeftByHand()
    {
        var t = new TestGame(["Toil // Trouble"]);
        t.AllLands(t.A);
        var card = CastFused(t, "Toil // Trouble");
        var hand = t.B.Hand.Count;
        var spell = t.PendingFrom(card);
        Assert.IsType<ByHandEffect>(spell.Of.Effects[1]);
        t.Resolve(spell, spell.Of.Choices.Select(_ => TestGame.PlayerChoice(t.B)).ToArray());
        Assert.Equal(hand + 2, t.B.Hand.Count);
        Assert.Contains("! Fuse", CardCoverage.Gaps(TestCards.Cards["Toil // Trouble"]));
    }

    /// <summary>The right half asks for its card once the left one has milled.</summary>
    [Fact]
    public void BreakingEntering_MillsThenReanimates()
    {
        var t = new TestGame(["Breaking // Entering"], ["Grizzly Bears"]);
        t.AllLands(t.A);
        var bears = t.ToGraveyard(t.B, "Grizzly Bears");
        var card = CastFused(t, "Breaking // Entering");
        var library = t.B.Library.Count;
        t.Resolve(card, TestGame.PlayerChoice(t.B));
        t.Resolve(card, TestGame.Pick(bears)); // asked after the milling
        Assert.Equal(library - 8, t.B.Library.Count);
        Assert.Contains(bears, t.A.Battlefield);
    }

    /// <summary>The left half's token is there for the right half.</summary>
    [Fact]
    public void AliveWell_CountsTheNewCentaur()
    {
        var t = new TestGame(["Alive // Well"]);
        t.AllLands(t.A);
        var life = t.A.Life;
        t.Resolve(CastFused(t, "Alive // Well"));
        Assert.Contains(t.A.Battlefield, c => c.IsToken);
        Assert.Equal(life + 2, t.A.Life);
    }
}
