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

    [Fact]
    public void Undos_AreAStatWithAnAward()
    {
        var t = new TestGame(["Grizzly Bears"], ["Grizzly Bears"]);
        t.B.Stats.Undos = 3; // kept by TableGame, which presses undo (not an action)
        var view = GameStats.For(t.G);
        Assert.Equal(3, view.Players.Single(p => p.Seat == t.B.Seat).Lines.Single(l => l.Key == "undos").Value);
        Assert.Equal([t.B.Seat], view.Awards.Single(a => a.Key == "undos").Seats);
    }

    [Fact]
    public void FirstTurnMana_CountsManaMadeOnlyOnTheirFirstTurn()
    {
        var t = new TestGame(["Sol Ring", "Grizzly Bears"], ["Grizzly Bears"]);
        Assert.Equal(1, t.A.Stats.Turns); // A starts: this is A's first turn
        t.Lands(t.A, "Forest");
        t.Play(t.A, "Sol Ring");
        t.Cast(t.A, "Grizzly Bears"); // {1}{G}: the Forest and Sol Ring ({C}{C}) tapped
        Assert.Equal(3, t.A.Stats.FirstTurnMana);
        t.Lands(t.A, "Forest");
        var forest = t.A.Battlefield.First(c => c.Id.Name == "Forest" && !c.Tapped);
        t.Do(1, new TapAction(forest.CardId, true)); // tapping a land by hand
        Assert.Equal(4, t.A.Stats.FirstTurnMana);

        t.Do(1, new NextTurnAction()); // B's first turn; A's mana from now on doesn't count
        t.Lands(t.B, "Forest");
        t.Do(2, new TapAction(t.B.Battlefield.Single(c => c.Id.Name == "Forest").CardId, true));
        Assert.Equal(1, t.B.Stats.FirstTurnMana);
        t.Do(2, new NextTurnAction());
        var again = t.A.Battlefield.First(c => c.Id.Name == "Forest").CardId;
        t.Do(1, new TapAction(again, false));
        t.Do(1, new TapAction(again, true)); // A's second turn: not counted
        Assert.Equal(4, t.A.Stats.FirstTurnMana);

        var award = GameStats.For(t.G).Awards.Single(a => a.Key == "firstTurnMana");
        Assert.Equal([t.A.Seat], award.Seats);
        Assert.Equal(4, award.Value);
    }

    [Fact]
    public void MostActions_IsTheBusiestOwnTurn()
    {
        var t = new TestGame(["Grizzly Bears"], ["Grizzly Bears"]);
        // As TableGame.Run does: apply, then count it against the turn it was done in.
        void Act(int seat, GameAction a)
        {
            var (turn, active) = (t.G.Turn, t.G.ActiveSeat);
            t.Do(seat, a);
            GameStats.Acted(t.G, a with { Seat = seat }, turn, active);
        }

        Act(1, new DrawAction());
        Act(1, new LifeAction(1, t.A.Seat));
        Act(1, new LifeAction(1, t.A.Seat));
        Act(2, new LifeAction(-1, t.B.Seat)); // B on A's turn: not counted
        Assert.Equal(3, t.A.Stats.MostActions);
        Act(1, new NextTurnAction()); // ending the turn isn't counted
        Assert.Equal(3, t.A.Stats.MostActions);
        Assert.Equal(0, t.B.Stats.MostActions);

        Act(2, new DrawAction());
        Act(2, new NextTurnAction());
        Act(1, new DrawAction()); // A's second turn starts over from 0
        Assert.Equal(1, t.B.Stats.MostActions);
        Assert.Equal(3, t.A.Stats.MostActions);

        var award = GameStats.For(t.G).Awards.Single(a => a.Key == "mostActions");
        Assert.Equal([t.A.Seat], award.Seats);
        Assert.Equal(3, award.Value);
    }

    [Fact]
    public void LifeLost_CountsAnyWayItGoes()
    {
        var t = new TestGame(["Grizzly Bears"], ["Grizzly Bears"]);
        t.Do(1, new LifeAction(-3, t.B.Seat));
        t.Do(1, new LifeAction(2, t.B.Seat)); // gaining it back doesn't take it back off
        t.Do(1, new LifeAction(-1, t.B.Seat));
        Assert.Equal(4, t.B.Stats.LifeLost);
        Assert.Equal(0, t.A.Stats.LifeLost);
    }

    [Fact]
    public void Mulligans_CountOnlyHandsSentBack()
    {
        var t = new TestGame(["Grizzly Bears"], ["Grizzly Bears"]);
        foreach (var c in t.A.Hand.ToList()) t.Do(1, new MoveAction(c.CardId, Zone.Library, t.A.Seat));
        t.Do(1, new MulliganAction(7)); // the opening hand: not a mulligan
        t.Do(1, new MulliganAction(6));
        t.Do(1, new MulliganAction(5));
        Assert.Equal(2, t.A.Stats.Mulligans);
    }

    [Fact]
    public void TopRolls_CountDiceThatComeUpHighest()
    {
        var t = new TestGame(["Grizzly Bears"], ["Grizzly Bears"]);
        t.Do(1, new RollAction(6, 1, RollAction.MaxCount));
        var sixes = t.G.LastRoll!.Results.Count(r => r == 6);
        Assert.True(sixes > 0);
        Assert.Equal(sixes, t.A.Stats.TopRolls);
        t.Do(1, new RollAction(2, 1, RollAction.MaxCount)); // coins have no top
        Assert.Equal(sixes, t.A.Stats.TopRolls);
    }

    [Fact]
    public void CommanderDamage_CountsForTheCommandersOwner_InCombatAndByHand()
    {
        var t = new TestGame(["Grizzly Bears"], ["Grizzly Bears"]);
        t.TurnOf(1);
        var commander = t.Play(t.A, "Grizzly Bears");
        commander.IsCommander = true;
        t.Attack(commander, t.B);
        t.CombatDamage();
        Assert.Equal(2, t.A.Stats.CommanderDamage);
        t.Do(2, new CommanderDamageAction(commander.CardId, 3));
        t.Do(2, new CommanderDamageAction(commander.CardId, -1)); // a mistake, taken back
        Assert.Equal(4, t.A.Stats.CommanderDamage);
        Assert.Equal(0, t.B.Stats.CommanderDamage);
    }
}
