namespace MagicTable.Tests;

/// <summary>Dredge N (Dredge.cs): asked before each card that would be drawn, with the rest of the draw and of the
/// ability waiting for the answer.</summary>
public class DredgeTests
{
    private static bool IsDredge(PendingTrigger t) => t.Custom?.Effects is [DredgeEffect];

    private static PendingTrigger Asked(TestGame t) => t.G.Pending.Single(IsDredge);

    [Fact]
    public void Turn_draw_dredges_instead()
    {
        var t = new TestGame(["Life from the Loam"]);
        var loam = t.ToGraveyard(t.A, "Life from the Loam");
        var (hand, library, top) = (t.A.Hand.Count, t.A.Library.Count, t.A.Library.Take(3).ToArray());

        t.Do(1, new DrawAction());
        Assert.Equal(hand, t.A.Hand.Count); // nothing yet
        t.Resolve(Asked(t), TestGame.Pick(loam));

        Assert.Equal(Zone.Hand, t.ZoneOf(loam));
        Assert.Equal(hand + 1, t.A.Hand.Count);
        Assert.Equal(library - 3, t.A.Library.Count);
        Assert.All(top, c => Assert.Equal(Zone.Graveyard, t.ZoneOf(c)));
        Assert.NotEqual(t.G.Turn, t.A.DrewTurn); // it wasn't a draw
        Assert.DoesNotContain(t.G.Pending, IsDredge);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Not_dredging_draws_the_card(bool skip)
    {
        var t = new TestGame(["Life from the Loam"]);
        var loam = t.ToGraveyard(t.A, "Life from the Loam");
        var (library, top) = (t.A.Library.Count, t.A.Library[0]);
        t.Do(1, new DrawAction());
        if (skip) t.Skip(Asked(t));
        else t.Resolve(Asked(t), []);
        Assert.Equal(Zone.Hand, t.ZoneOf(top));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(loam));
        Assert.Equal(library - 1, t.A.Library.Count);
        Assert.Equal(1, t.A.DrawnThisTurn);
    }

    [Fact]
    public void Not_offered_without_enough_cards_to_mill_or_to_another_player()
    {
        var t = new TestGame(["Life from the Loam"]);
        t.ToGraveyard(t.A, "Life from the Loam");
        t.Do(2, new DrawAction());
        Assert.Empty(t.G.Pending);
        t.A.Library.RemoveRange(2, t.A.Library.Count - 2);
        t.Do(1, new DrawAction());
        Assert.Empty(t.G.Pending);
        Assert.Single(t.A.Library);
    }

    [Fact]
    public void Not_offered_while_it_is_being_cast()
    {
        var t = new TestGame(["Life from the Loam"]);
        t.CastSpell(t.A, "Life from the Loam");
        t.Do(1, new DrawAction());
        Assert.DoesNotContain(t.G.Pending, IsDredge);
    }

    [Fact]
    public void Each_card_of_a_spells_draw_is_asked_and_the_discard_waits()
    {
        var t = new TestGame(["Life from the Loam", "Stinkweed Imp", "Faithless Looting"]);
        var loam = t.ToGraveyard(t.A, "Life from the Loam");
        var imp = t.ToGraveyard(t.A, "Stinkweed Imp");
        var library = t.A.Library.Count;
        var looting = t.CastSpell(t.A, "Faithless Looting"); // draw two cards, then discard two cards
        library = t.A.Library.Count;
        var hand = t.A.Hand.Count;
        t.Resolve(looting);

        t.Resolve(Assert.Single(t.G.Pending), TestGame.Pick(loam));
        var second = Assert.Single(t.G.Pending); // no discard before the second card
        Assert.True(IsDredge(second));
        t.Resolve(second, TestGame.Pick(imp));

        Assert.Equal(library - 8, t.A.Library.Count);
        Assert.Equal(hand + 2, t.A.Hand.Count);
        var discard = Assert.Single(t.G.Pending);
        Assert.False(IsDredge(discard));
        t.Resolve(discard, TestGame.Pick(loam, imp));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(loam));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(imp));
    }

    [Fact]
    public void Another_players_draw_waits_and_isnt_lost_when_they_leave()
    {
        // Windfall: A (3 cards) is asked first; B draws after that.
        var t = new TestGame(["Life from the Loam"], ["Windfall"], ["Forest"]);
        t.ToGraveyard(t.A, "Life from the Loam");
        var windfall = t.CastSpell(t.B, "Windfall");
        var n = t.G.Players.Max(p => p.Hand.Count);
        if (n == 0)
        {
            t.MoveTo(t.B, t.B.Library[0], Zone.Hand);
            n = 1;
        }
        t.Resolve(windfall);
        Assert.Equal(1, Asked(t).Seat);
        Assert.Empty(t.B.Hand);
        t.Do(1, new LoseAction(Concede: true));
        Assert.DoesNotContain(t.G.Pending, IsDredge);
        Assert.Equal(n, t.B.Hand.Count);
        Assert.Equal(n, t.C.Hand.Count);
    }

    [Fact]
    public void Draw_step_triggers_wait_and_an_unanswered_question_draws_as_the_turn_ends()
    {
        var t = new TestGame(["Life from the Loam", "Teferi's Puzzle Box"]);
        t.ToGraveyard(t.A, "Life from the Loam");
        var box = t.Play(t.A, "Teferi's Puzzle Box");
        t.Do(1, new DrawAction());
        Assert.Null(t.MaybePendingFrom(box));
        t.Skip(Asked(t));
        Assert.NotNull(t.MaybePendingFrom(box));

        t.G.Pending.Clear();
        t.Do(1, new DrawAction());
        var library = t.A.Library.Count;
        t.Do(1, new NextTurnAction());
        Assert.DoesNotContain(t.G.Pending, IsDredge);
        Assert.Equal(library - 1, t.A.Library.Count);
    }

    [Fact]
    public void Dredge_is_covered_only_as_printed()
    {
        Assert.Equal(3, TestGame.Info("Life from the Loam").Dredge);
        Assert.Equal(5, TestGame.Info("Stinkweed Imp").Dredge);
        Assert.Empty(CardCoverage.Gaps(TestCards.Cards["Life from the Loam"]));
    }
}
