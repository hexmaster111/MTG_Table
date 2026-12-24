using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>"Cast this spell only during combat on an opponent's turn." (<see cref="CastTiming"/>)</summary>
public class CastTimingTests
{
    [Fact]
    public void WakeTheDead_OnlyInCombatOnAnOpponentsTurn()
    {
        var t = new TestGame(["Wake the Dead", "Grizzly Bears", "Hill Giant", "Swamp", "Swamp", "Swamp", "Swamp"]);
        t.AllLands(t.A);
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var giant = t.ToGraveyard(t.A, "Hill Giant");
        var wake = t.ToHand(t.A, "Wake the Dead");
        void Refused()
        {
            var e = Assert.Throws<GameRuleException>(() => t.Do(t.A.Seat, new CastAction(wake.CardId, X: 2)));
            Assert.Contains("only during combat on an opponent's turn", e.Message);
            Assert.Equal(Zone.Hand, t.ZoneOf(wake));
            Assert.DoesNotContain(t.A.Battlefield, c => c.Tapped);
        }

        // Combat, but their own.
        t.TurnOf(t.A.Seat);
        t.G.Phase = TurnPhase.Combat;
        Refused();
        // The opponent's turn, before and after combat.
        t.TurnOf(t.B.Seat);
        t.G.Phase = TurnPhase.Main1;
        Refused();
        t.G.Phase = TurnPhase.Main2;
        Refused();

        t.G.Phase = TurnPhase.Combat;
        t.Do(t.A.Seat, new CastAction(wake.CardId, X: 2));
        Assert.Equal(4, t.A.Battlefield.Count(c => c.Tapped));
        t.Resolve(wake, TestGame.Pick(bears, giant));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(giant));

        Rules.ToPhase(t.G, TurnPhase.End);
        t.Resolve(t.G.Pending.Last());
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
    }

    [Theory]
    [InlineData("during combat", "yours: Combat; theirs: Combat")]
    [InlineData("during combat on your turn", "yours: Combat; theirs: ")]
    [InlineData("during combat on an opponent's turn", "yours: ; theirs: Combat")]
    [InlineData("after combat", "yours: Main2 End; theirs: Main2 End")]
    [InlineData("before the combat damage step", "yours: Upkeep Draw Main1 Combat; theirs: Upkeep Draw Main1 Combat")]
    [InlineData("during an opponent's upkeep", "yours: ; theirs: Upkeep")]
    [InlineData("during your end step", "yours: End; theirs: ")]
    [InlineData("during your turn", "yours: Upkeep Draw Main1 Combat Main2 End; theirs: ")]
    [InlineData("during an opponent's turn", "yours: ; theirs: Upkeep Draw Main1 Combat Main2 End")]
    public void WhenItCanBeCast(string when, string expected)
    {
        var t = new TestGame([]);
        var timing = CastTiming.Parse($"Cast this spell only {when}.")!;
        string Phases(int active)
        {
            t.G.ActiveSeat = active;
            return string.Join(" ", Enum.GetValues<TurnPhase>().Where(p =>
            {
                t.G.Phase = p;
                return timing.Met(t.G, t.A.Seat);
            }));
        }
        Assert.Equal(expected, $"yours: {Phases(t.A.Seat)}; theirs: {Phases(t.B.Seat)}");
    }

    /// <summary>The game has no steps within combat to tell these by.</summary>
    [Theory]
    [InlineData("Cast this spell only during the declare blockers step.")]
    [InlineData("Cast this spell only during combat before blockers are declared.")]
    [InlineData("Cast this spell only if you control a creature.")]
    public void OtherTimesArentRead(string line) => Assert.Null(CastTiming.Parse(line));
}
