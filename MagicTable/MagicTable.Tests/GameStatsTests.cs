namespace MagicTable.Tests;

/// <summary>The end-of-game numbers (Game/GameStats.cs): counted as the game is played, and the awards from them.</summary>
public class GameStatsTests
{
    [Fact]
    public void CastsLandsDrawsAndCombatDamage_AreCountedAndAwarded()
    {
        var t = new TestGame(["Grizzly Bears", "Grizzly Bears", "Shock"], ["Grizzly Bears"]);
        t.TurnOf(1);
        t.Do(1, new DrawAction(2));
        var forest = t.ToHand(t.A, "Forest");
        t.Do(1, new MoveAction(forest.CardId, Zone.Battlefield, t.A.Seat));
        t.AllLands(t.A);
        t.Cast(t.A, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Shock"), TestGame.PlayerChoice(t.B));

        var bears = t.Play(t.A, t.Unused(t.A, "Grizzly Bears"));
        t.Attack(bears, t.B);
        t.CombatDamage();

        var s = t.A.Stats;
        Assert.Equal(2, s.CardsDrawn);
        Assert.Equal(1, s.LandsPlayed); // the one played from the hand, not the ones the test put out
        Assert.Equal(1, s.SpellsCast); // the Bears; CastSpell puts Shock on the stack without casting it
        Assert.Equal(4, s.DamageToPlayers); // Shock 2 + Bears 2
        Assert.Equal(2, s.BiggestHit);
        Assert.Equal(1, s.Attackers);

        var view = GameStats.For(t.G);
        Assert.False(view.Over);
        var played = view.Awards.Single(a => a.Key == "cardsPlayed");
        Assert.Equal([t.A.Seat], played.Seats);
        Assert.DoesNotContain(view.Awards, a => a.Key == "lifeGained"); // nobody did: no award
    }

    [Fact]
    public void OnePlayerLeft_IsTheWinner()
    {
        var t = new TestGame(["Grizzly Bears"], ["Grizzly Bears"]);
        t.Do(2, new LoseAction());
        var view = GameStats.For(t.G);
        Assert.True(view.Over);
        Assert.Equal(t.A.Seat, view.Winner);
        Assert.Equal("winner", view.Awards[0].Key);
    }
}
