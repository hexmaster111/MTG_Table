using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Undying and persist: "When this creature dies, if it had no +1/+1 (-1/-1) counters on it, return it to the
/// battlefield under its owner's control with a +1/+1 (-1/-1) counter on it."</summary>
public class UndyingTests
{
    private static PendingTrigger Trigger(TestGame t, GameCard c, string keyword) =>
        Assert.Single(t.G.Pending, p => p.SourceCardId == c.CardId && p.Of.Text.StartsWith(keyword));

    private static bool HasTrigger(TestGame t, GameCard c) =>
        t.G.Pending.Any(p => p.SourceCardId == c.CardId && (p.Of.Text.StartsWith("Undying") || p.Of.Text.StartsWith("Persist")));

    [Fact]
    public void Mindcrusher_ComesBackOnce_AndMillsAgain()
    {
        var t = new TestGame(["Geralf's Mindcrusher"], ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        var crusher = t.Play(t.A, "Geralf's Mindcrusher");
        t.G.Pending.Clear();
        t.MoveTo(t.A, crusher, Zone.Graveyard);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(crusher)); // a trigger: it waits
        t.Resolve(Trigger(t, crusher, "Undying"));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(crusher));
        Assert.Equal(1, crusher.Counters["+1/+1"]);
        Assert.Equal(6, t.Power(crusher));

        var before = t.B.Graveyard.Count;
        t.Resolve(crusher, TestGame.PlayerChoice(t.B)); // it entered: "target player mills five cards"
        Assert.Equal(before + 5, t.B.Graveyard.Count);

        // It had a +1/+1 counter this time.
        t.MoveTo(t.A, crusher, Zone.Graveyard);
        Assert.False(HasTrigger(t, crusher));
    }

    [Fact]
    public void OnlyFromDying_AndOnlyIfStillInTheGraveyard()
    {
        var t = new TestGame(["Geralf's Mindcrusher"]);
        var crusher = t.Play(t.A, "Geralf's Mindcrusher");
        t.G.Pending.Clear();
        t.MoveTo(t.A, crusher, Zone.Exile);
        Assert.False(HasTrigger(t, crusher));

        t.Play(t.A, crusher);
        t.G.Pending.Clear();
        t.MoveTo(t.A, crusher, Zone.Graveyard);
        var undying = Trigger(t, crusher, "Undying");
        t.MoveTo(t.A, crusher, Zone.Exile);
        t.Resolve(undying);
        Assert.Equal(Zone.Exile, t.ZoneOf(crusher));
        Assert.Empty(crusher.Counters);
    }

    [Fact]
    public void Stolen_TriggersForItsController_ReturnsToItsOwner()
    {
        var t = new TestGame(["Geralf's Mindcrusher"], ["Forest"]);
        var crusher = t.Play(t.A, "Geralf's Mindcrusher");
        t.Do(t.A.Seat, new MoveAction(crusher.CardId, Zone.Battlefield, t.B.Seat));
        t.G.Pending.Clear();
        t.MoveTo(t.B, crusher, Zone.Graveyard);
        var undying = Trigger(t, crusher, "Undying");
        Assert.Equal(t.B.Seat, undying.Seat);
        t.Resolve(undying);
        Assert.Equal(t.A.Seat, t.ControllerOf(crusher).Seat);
    }

    [Fact]
    public void Persist_CountersCancel_SoItComesBackAgain()
    {
        var t = new TestGame(["Kitchen Finks"]);
        var finks = t.Play(t.A, "Kitchen Finks");
        t.G.Pending.Clear();
        t.MoveTo(t.A, finks, Zone.Graveyard);
        t.Resolve(Trigger(t, finks, "Persist"));
        Assert.Equal(1, finks.Counters["-1/-1"]);
        Assert.Equal(2, t.Power(finks));

        t.Do(t.A.Seat, new CounterAction(finks.CardId, "+1/+1", 1));
        Assert.Empty(finks.Counters);
        t.MoveTo(t.A, finks, Zone.Graveyard);
        Assert.True(HasTrigger(t, finks));
    }

    [Fact]
    public void GainedUntilEndOfTurn_WithPersist_OnlyOneBringsItBack()
    {
        var t = new TestGame(["Undying Evil", "Kitchen Finks", "Grizzly Bears"]);
        var finks = t.Play(t.A, "Kitchen Finks");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.G.Pending.Clear();
        t.Resolve(t.CastSpell(t.A, "Undying Evil"), TestGame.Pick(finks));
        t.MoveTo(t.A, finks, Zone.Graveyard);
        t.MoveTo(t.A, bears, Zone.Graveyard);
        Assert.False(HasTrigger(t, bears));
        var persist = Trigger(t, finks, "Persist");
        t.Resolve(Trigger(t, finks, "Undying"));
        Assert.Equal(1, finks.Counters["+1/+1"]);
        Assert.False(Rules.HasKeyword(t.G, finks, "undying")); // a new creature

        // Died again before the first persist was done: that one was for the creature it was.
        t.MoveTo(t.A, finks, Zone.Graveyard);
        t.Resolve(persist);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(finks));
    }

    [Fact]
    public void Mikaeus_GivesItToNonHumans()
    {
        var t = new TestGame(["Mikaeus, the Unhallowed", "Grizzly Bears"], ["Hill Giant"]);
        var mikaeus = t.Play(t.A, "Mikaeus, the Unhallowed");
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        t.MoveTo(t.B, giant, Zone.Graveyard);
        Assert.False(HasTrigger(t, giant));
        t.MoveTo(t.A, bears, Zone.Graveyard);
        t.Resolve(Trigger(t, bears, "Undying"));
        Assert.Equal(4, t.Power(bears)); // 2, +1 from Mikaeus, +1 from the counter
        t.MoveTo(t.A, mikaeus, Zone.Graveyard);
        Assert.False(HasTrigger(t, mikaeus)); // "other"
    }

    [Fact]
    public void CauldronOfSouls_AnyNumberOfCreatures()
    {
        var t = new TestGame(["Cauldron of Souls", "Grizzly Bears"], ["Hill Giant", "Serra Angel"]);
        var cauldron = t.Play(t.A, "Cauldron of Souls");
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        var angel = t.Play(t.B, "Serra Angel");
        t.Activate(cauldron, "{T}: Choose any number", TestGame.Pick(bears, giant));
        foreach (var (p, c) in new[] { (t.A, bears), (t.B, giant), (t.B, angel) }) t.MoveTo(p, c, Zone.Graveyard);
        t.Resolve(Trigger(t, bears, "Persist"));
        Assert.Equal(1, t.Power(bears));
        Assert.True(HasTrigger(t, giant));
        Assert.False(HasTrigger(t, angel));
    }

    [Fact]
    public void Token_StaysGone()
    {
        var t = new TestGame(["Geralf's Mindcrusher"]);
        var crusher = t.Play(t.A, "Geralf's Mindcrusher");
        t.G.Pending.Clear();
        crusher.IsToken = true;
        t.MoveTo(t.A, crusher, Zone.Graveyard);
        Assert.False(HasTrigger(t, crusher));
    }
}
