using MagicTable.API;

namespace MagicTable.Tests;

/// <summary>"You may choose not to untap this creature during your untap step", and control taken for as long as it remains tapped.</summary>
public class StayTappedTests
{
    private const string Ask = "Untap Rubinia Soulsinger?";

    /// <summary>A's Rubinia has taken B's Hill Giant, and it's A's next turn: she and a Forest are tapped.</summary>
    private static (TestGame T, GameCard Rubinia, GameCard Giant, GameCard Forest) Taken()
    {
        var t = new TestGame(["Rubinia Soulsinger", "Grizzly Bears"], ["Hill Giant"]);
        var rubinia = t.Play(t.A, "Rubinia Soulsinger");
        var forest = t.Play(t.A, "Forest");
        var giant = t.Play(t.B, "Hill Giant");
        t.Activate(rubinia, "{T}: Gain control", TestGame.Pick(giant));
        Assert.True(rubinia.Tapped);
        Assert.Contains(giant, t.A.Battlefield);
        t.Do(1, new NextTurnAction());
        t.Do(2, new NextTurnAction());
        Assert.Contains(giant, t.A.Battlefield);
        forest.Tapped = true;
        return (t, rubinia, giant, forest);
    }

    [Fact]
    public void Untap_all_asks_and_she_may_stay_tapped()
    {
        var (t, rubinia, giant, forest) = Taken();
        t.Do(1, new UntapAllAction());
        Assert.False(forest.Tapped);
        Assert.True(rubinia.Tapped);
        var ask = t.PendingFrom(rubinia);
        Assert.StartsWith(Ask, ask.Of.Text);
        Assert.DoesNotContain("untap", Advisor.Reminders(t.G, t.A));
        // Pressed again while she waits: still only the one question.
        t.Do(1, new UntapAllAction());
        Assert.True(rubinia.Tapped);
        Assert.Single(t.G.Pending);
        t.Do(1, new ResolveAction(ask.Id, Skip: true));
        Assert.True(rubinia.Tapped);
        Assert.Empty(t.G.Pending);
        Assert.Contains(giant, t.A.Battlefield);
    }

    [Fact]
    public void Untapping_her_gives_the_creature_back()
    {
        var (t, rubinia, giant, _) = Taken();
        t.Do(1, new UntapAllAction());
        t.Resolve(rubinia);
        Assert.False(rubinia.Tapped);
        Assert.Contains(giant, t.B.Battlefield);
        // Tapped again later: that doesn't take it back.
        t.Do(1, new TapAction(rubinia.CardId, true));
        Assert.Contains(giant, t.B.Battlefield);
    }

    [Fact]
    public void Untapping_her_by_hand_or_losing_her_gives_it_back_too()
    {
        var (t, rubinia, giant, _) = Taken();
        t.Do(1, new TapAction(rubinia.CardId, false));
        Assert.Contains(giant, t.B.Battlefield);

        (t, rubinia, giant, _) = Taken();
        t.Do(1, new MoveAction(rubinia.CardId, Zone.Graveyard));
        Assert.Contains(giant, t.B.Battlefield);

        (t, rubinia, giant, _) = Taken();
        t.Do(1, new MoveAction(rubinia.CardId, Zone.Battlefield, 2));
        Assert.Contains(giant, t.B.Battlefield);
    }

    [Fact]
    public void Only_the_untap_step_asks()
    {
        var (t, rubinia, _, forest) = Taken();
        // Everything untapped on another player's turn: that is some effect, without a choice.
        t.G.ActiveSeat = 2;
        t.Do(1, new UntapAllAction());
        Assert.False(rubinia.Tapped);
        Assert.False(forest.Tapped);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void Unanswered_she_stays_tapped()
    {
        var (t, rubinia, giant, _) = Taken();
        t.Do(1, new UntapAllAction());
        t.Do(1, new NextTurnAction());
        Assert.True(rubinia.Tapped);
        Assert.Empty(t.G.Pending);
        Assert.Contains(giant, t.A.Battlefield);
    }

    [Fact]
    public void As_long_as_it_remains_tapped_whoever_controls_it()
    {
        var t = new TestGame(["Grizzly Bears"], ["Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        bears.Info = GameApi.InfoFrom(TestCards.Cards["Grizzly Bears"] with
            { Text = "{T}: Gain control of target creature for as long as this creature remains tapped." });
        t.Activate(bears, "{T}: Gain control", TestGame.Pick(giant));
        t.Do(1, new MoveAction(bears.CardId, Zone.Battlefield, 2));
        Assert.Contains(giant, t.A.Battlefield);
        t.Do(2, new TapAction(bears.CardId, false));
        Assert.Contains(giant, t.B.Battlefield);
    }

    [Fact]
    public void A_duration_that_isnt_known_is_not_control_for_good()
    {
        var info = GameApi.InfoFrom(TestCards.Cards["Grizzly Bears"] with
            { Text = "{T}: Gain control of target creature for as long as you control a Forest." });
        Assert.False(Assert.Single(info.Abilities).Supported);
    }
}
