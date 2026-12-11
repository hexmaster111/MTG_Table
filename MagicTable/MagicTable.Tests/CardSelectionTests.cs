namespace MagicTable.Tests;

/// <summary>Looting, looking at the top cards, tutoring to the top.</summary>
public class CardSelectionTests
{
    [Fact]
    public void MerfolkLooter_DrawsThenAsksForADiscard()
    {
        var t = new TestGame(["Merfolk Looter"]);
        t.Lands(t.A, "Island");
        var looter = t.Play(t.A, "Merfolk Looter");
        t.Activate(looter, "{T}");
        Assert.Single(t.A.Hand);

        var discard = t.PendingFor(t.A);
        Assert.Contains(discard.Of.Effects, e => e is DiscardChosenEffect);
        t.Resolve(discard, TestGame.Pick(t.A.Hand[0]));
        Assert.Empty(t.A.Hand);
    }

    [Fact]
    public void RavenFamiliar_OneOfTheTopThreeToHand_RestOnTheBottom()
    {
        var t = new TestGame(["Raven Familiar"]);
        var raven = t.Unused(t.A, "Raven Familiar");
        t.MoveTo(t.A, raven, Zone.Hand);
        var top3 = t.A.Library.Take(3).ToList();
        t.Play(t.A, raven);
        t.Resolve(raven, TestGame.Pick(top3[1]));

        Assert.Equal(Zone.Hand, t.ZoneOf(top3[1]));
        Assert.Equal(new[] { top3[0], top3[2] }.ToHashSet(), t.A.Library.TakeLast(2).ToHashSet());
    }

    [Fact]
    public void EnlightenedTutor_PutsTheCardOnTop()
    {
        var t = new TestGame(["Enlightened Tutor", "Oblivion Ring"]);
        var ring = t.Card(t.A, "Oblivion Ring");
        t.Resolve(t.CastSpell(t.A, "Enlightened Tutor"), TestGame.Pick(ring));
        Assert.Same(ring, t.A.Library.First());
    }

    [Fact]
    public void CoilingOracle_LandGoesOntoTheBattlefield()
    {
        var t = new TestGame(["Coiling Oracle"]);
        var top = t.A.Library.First(c => c.IsLand);
        t.MoveTo(t.A, top, Zone.Hand);
        t.Do(1, new MoveAction(top.CardId, Zone.Library));
        Assert.Same(top, t.A.Library.First());

        var oracle = t.Play(t.A, "Coiling Oracle");
        t.Resolve(oracle);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(top));
    }
}
