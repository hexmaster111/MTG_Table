namespace MagicTable.Tests;

/// <summary>Goad: goaded by a player until their next turn; it must attack each combat, and someone other than who
/// goaded it when it can (Disrupt Decorum, Geode Rager, Marisi, Sly Instigator, Ghoulish Impetus).</summary>
public class GoadTests
{
    [Fact]
    public void DisruptDecorum_GoadsTheirCreatures_UntilYourNextTurn()
    {
        var t = new TestGame(["Disrupt Decorum", "Grizzly Bears"], ["Grizzly Bears"]);
        var mine = t.Play(t.A, "Grizzly Bears");
        var theirs = t.Play(t.B, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Disrupt Decorum"));
        Assert.Equal([t.A.Seat], Rules.Goaders(t.G, theirs));
        Assert.Empty(Rules.Goaders(t.G, mine));

        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Equal(t.B.Seat, t.G.ActiveSeat);
        Assert.NotEmpty(Rules.Goaders(t.G, theirs)); // still goaded on B's turn
        t.Do(t.B.Seat, new NextTurnAction());
        Assert.Empty(Rules.Goaders(t.G, theirs)); // A's next turn: worn off
    }

    [Fact]
    public void Goaded_ShownAsAKeyword_AndAHintToAttack()
    {
        var t = new TestGame(["Disrupt Decorum"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        bears.EnteredTurn = 0;
        t.Resolve(t.CastSpell(t.A, "Disrupt Decorum"));
        t.Do(t.A.Seat, new NextTurnAction());
        t.G.Phase = TurnPhase.Main1;
        Assert.Contains(Advisor.For(t.G, t.B.Seat), h => h.Kind == "goad" && h.CardIds.Contains(bears.CardId));
        t.Attack(bears, t.A);
        Assert.DoesNotContain(Advisor.For(t.G, t.B.Seat), h => h.Kind == "goad");
    }

    [Fact]
    public void Goaded_AttackingWhoGoadedIt_WarnsWhenSomeoneElseCouldBeAttacked()
    {
        var t = new TestGame(["Disrupt Decorum"], ["Grizzly Bears", "Grizzly Bears"], []);
        var one = t.Play(t.B, t.Unused(t.B, "Grizzly Bears"));
        var two = t.Play(t.B, t.Unused(t.B, "Grizzly Bears"));
        one.EnteredTurn = two.EnteredTurn = 0;
        t.Resolve(t.CastSpell(t.A, "Disrupt Decorum"));
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Contains("goaded", t.Do(t.B.Seat, new PlaceAction(one.CardId, 0.3, 0.05, AttackTarget: t.A.Seat)));
        Assert.DoesNotContain("goaded", t.Do(t.B.Seat, new PlaceAction(two.CardId, 0.5, 0.05, AttackTarget: t.C.Seat)));
    }

    [Fact]
    public void Goaded_TwoPlayers_AttackingWhoGoadedItIsFine()
    {
        var t = new TestGame(["Disrupt Decorum"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        bears.EnteredTurn = 0;
        t.Resolve(t.CastSpell(t.A, "Disrupt Decorum"));
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.DoesNotContain("goaded", t.Do(t.B.Seat, new PlaceAction(bears.CardId, 0.3, 0.05, AttackTarget: t.A.Seat)));
    }

    [Fact]
    public void GeodeRager_Landfall_GoadsEachCreatureOfTargetPlayer()
    {
        var t = new TestGame(["Geode Rager"], ["Grizzly Bears", "Llanowar Elves"]);
        t.Play(t.A, "Geode Rager");
        var bears = t.Play(t.B, "Grizzly Bears");
        var elves = t.Play(t.B, "Llanowar Elves");
        var forest = t.Play(t.A, "Forest");
        t.Resolve(t.PendingFor(t.A), TestGame.PlayerChoice(t.B));
        Assert.Contains(t.A.Seat, Rules.Goaders(t.G, bears));
        Assert.Contains(t.A.Seat, Rules.Goaders(t.G, elves));
        Assert.Empty(Rules.Goaders(t.G, forest));
    }

    [Fact]
    public void Marisi_CombatDamageToAPlayer_GoadsTheirCreatures()
    {
        var t = new TestGame(["Marisi, Breaker of the Coil"], ["Grizzly Bears"]);
        var marisi = t.Play(t.A, "Marisi, Breaker of the Coil");
        marisi.EnteredTurn = 0;
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Attack(marisi, t.B);
        t.CombatDamage();
        t.Resolve(t.PendingFrom(marisi));
        Assert.Contains(t.A.Seat, Rules.Goaders(t.G, bears));
    }

    [Fact]
    public void SlyInstigator_UnblockableAndGoaded_UntilYourNextTurn()
    {
        var t = new TestGame(["Sly Instigator", "Grizzly Bears"], ["Grizzly Bears"]);
        var sly = t.Play(t.A, "Sly Instigator");
        sly.EnteredTurn = 0;
        var mine = t.Play(t.A, "Grizzly Bears");
        var theirs = t.Play(t.B, "Grizzly Bears");
        t.Lands(t.A, "Island");
        t.Activate(sly, "{U}, {T}", TestGame.Pick(theirs));
        Assert.Contains(t.A.Seat, Rules.Goaders(t.G, theirs));
        t.Do(t.A.Seat, new NextTurnAction());
        theirs.EnteredTurn = 0;
        t.Attack(theirs, t.A);
        Assert.Throws<GameRuleException>(() => t.Block(mine, theirs));
        t.Do(t.B.Seat, new NextTurnAction());
        Assert.Equal(0, theirs.UnblockableUntil);
        Assert.Empty(Rules.Goaders(t.G, theirs));
    }

    [Fact]
    public void GhoulishImpetus_GoadedWhileAttached()
    {
        var t = new TestGame(["Ghoulish Impetus"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var aura = t.Play(t.A, "Ghoulish Impetus");
        aura.AttachedTo = bears.CardId;
        Assert.Equal([t.A.Seat], Rules.Goaders(t.G, bears));
        Assert.Equal(3, t.Power(bears));
        t.MoveTo(t.A, aura, Zone.Graveyard);
        Assert.Empty(Rules.Goaders(t.G, bears));
    }
}
