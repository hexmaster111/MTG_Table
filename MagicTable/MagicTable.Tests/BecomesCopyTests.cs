namespace MagicTable.Tests;

/// <summary>A permanent on the battlefield "becomes a copy of ..." (Shapesharer, Mirage Mirror).</summary>
public class BecomesCopyTests
{
    private const string Share = "{2}{U}";

    [Fact]
    public void Shapesharer_CopiesUntilYourNextTurn()
    {
        var t = new TestGame(["Shapesharer", "Grizzly Bears"], ["Serra Angel", "Universal Automaton"]);
        var sharer = t.Play(t.A, "Shapesharer");
        var bears = t.Play(t.A, "Grizzly Bears");
        var angel = t.Play(t.B, "Serra Angel");
        var automaton = t.Play(t.B, "Universal Automaton");
        t.AllLands(t.A);
        // Any Shapeshifter (a changeling is one), and any creature.
        var ability = Rules.Abilities(sharer).Single(a => a.Text.StartsWith(Share));
        int[] Options(int i) => Rules.Options(t.G, t.A.Seat, ability.Choices[i], sharer).Select(o => o.Id).Order().ToArray();
        Assert.Equal(new[] { sharer.CardId, automaton.CardId }.Order(), Options(0));
        Assert.Equal(new[] { sharer.CardId, bears.CardId, angel.CardId, automaton.CardId }.Order(), Options(1));

        sharer.Counters["+1/+1"] = 1;
        t.Activate(sharer, Share, TestGame.Pick(sharer), TestGame.Pick(angel));
        Assert.Equal(("Serra Angel", 5, 5), (sharer.Id.Name, t.Power(sharer), t.Toughness(sharer))); // its counter stays
        Assert.True(Rules.HasKeyword(t.G, sharer, "flying"));
        Assert.DoesNotContain(Rules.Abilities(sharer), a => a.Text.StartsWith(Share));
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Equal("Serra Angel", sharer.Id.Name); // B's turn: still
        t.Do(t.B.Seat, new NextTurnAction());
        Assert.Equal(("Shapesharer", 2, 2), (sharer.Id.Name, t.Power(sharer), t.Toughness(sharer)));
        Assert.False(Rules.HasKeyword(t.G, sharer, "flying"));
        Assert.Contains(Rules.Abilities(sharer), a => a.Text.StartsWith(Share));
        Assert.Null(sharer.Printed);
        Assert.Empty(sharer.CopyLayers);
    }

    [Fact]
    public void Shapesharer_LeavingTheBattlefield_IsItself()
    {
        var t = new TestGame(["Shapesharer"], ["Serra Angel"]);
        var sharer = t.Play(t.A, "Shapesharer");
        var angel = t.Play(t.B, "Serra Angel");
        t.AllLands(t.A);
        t.Activate(sharer, Share, TestGame.Pick(sharer), TestGame.Pick(angel));
        t.MoveTo(t.A, sharer, Zone.Hand);
        Assert.Equal("Shapesharer", sharer.Id.Name);
        t.Play(t.A, sharer);
        t.Do(t.A.Seat, new NextTurnAction());
        t.Do(t.B.Seat, new NextTurnAction());
        Assert.Equal(("Shapesharer", 1), (sharer.Id.Name, t.Power(sharer)));
    }

    [Fact]
    public void Shapesharer_OnAClone_IsTheCloneAgain()
    {
        var t = new TestGame(["Shapesharer", "Clone"], ["Universal Automaton", "Serra Angel"]);
        var sharer = t.Play(t.A, "Shapesharer");
        var automaton = t.Play(t.B, "Universal Automaton");
        var angel = t.Play(t.B, "Serra Angel");
        var clone = t.Play(t.A, "Clone");
        t.Resolve(clone, TestGame.Pick(automaton));
        t.AllLands(t.A);
        t.Activate(sharer, Share, TestGame.Pick(clone), TestGame.Pick(angel));
        Assert.Equal("Serra Angel", clone.Id.Name);
        t.Do(t.A.Seat, new NextTurnAction());
        t.Do(t.B.Seat, new NextTurnAction());
        Assert.Equal("Universal Automaton", clone.Id.Name);
        t.MoveTo(t.A, clone, Zone.Hand);
        Assert.Equal("Clone", clone.Id.Name);
    }

    [Fact]
    public void ATokenCopy_OfACopy_StaysOne()
    {
        var t = new TestGame(["Shapesharer"], ["Serra Angel"]);
        var sharer = t.Play(t.A, "Shapesharer");
        var angel = t.Play(t.B, "Serra Angel");
        t.AllLands(t.A);
        t.Activate(sharer, Share, TestGame.Pick(sharer), TestGame.Pick(angel));
        t.Do(t.A.Seat, new CopyAction(sharer.CardId));
        var token = t.A.Battlefield.Single(c => c.IsToken);
        t.Do(t.A.Seat, new NextTurnAction());
        t.Do(t.B.Seat, new NextTurnAction());
        Assert.Equal(("Shapesharer", "Serra Angel"), (sharer.Id.Name, token.Id.Name));
    }

    [Fact]
    public void WhenItEnds_DiesOfWhatTheCopySurvived()
    {
        var t = new TestGame(["Shapesharer"], ["Serra Angel"]);
        var sharer = t.Play(t.A, "Shapesharer");
        var angel = t.Play(t.B, "Serra Angel");
        t.AllLands(t.A);
        t.Activate(sharer, Share, TestGame.Pick(sharer), TestGame.Pick(angel));
        sharer.Counters["-1/-1"] = 2;
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Equal(Zone.Battlefield, t.ZoneOf(sharer));
        t.Do(t.B.Seat, new NextTurnAction());
        Assert.Equal(Zone.Graveyard, t.ZoneOf(sharer));
    }

    [Fact]
    public void MirageMirror_UntilEndOfTurn_OverALongerCopy()
    {
        var t = new TestGame(["Shapesharer", "Mirage Mirror"], ["Serra Angel", "Universal Automaton"]);
        var sharer = t.Play(t.A, "Shapesharer");
        var mirror = t.Play(t.A, "Mirage Mirror");
        var angel = t.Play(t.B, "Serra Angel");
        var automaton = t.Play(t.B, "Universal Automaton");
        t.AllLands(t.A);
        t.Activate(mirror, "{2}", TestGame.Pick(automaton));
        Assert.True(Rules.IsCreature(mirror));
        t.UntapAll();
        t.Activate(sharer, Share, TestGame.Pick(mirror), TestGame.Pick(angel)); // a Shapeshifter this turn
        Assert.Equal("Serra Angel", mirror.Id.Name);
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Equal("Serra Angel", mirror.Id.Name); // the older one ended under it
        t.Do(t.B.Seat, new NextTurnAction());
        Assert.Equal("Mirage Mirror", mirror.Id.Name);
        Assert.False(Rules.IsCreature(mirror));
    }

    [Fact]
    public void ThespiansStage_ForGood_KeepsItsAbility()
    {
        var t = new TestGame(["Thespian's Stage"], ["Island", "Forest"]);
        var stage = t.Play(t.A, "Thespian's Stage");
        var island = t.Play(t.B, "Island");
        var forest = t.Play(t.B, "Forest");
        t.AllLands(t.A);
        t.Activate(stage, "{2}, {T}", TestGame.Pick(island));
        Assert.Equal(("Island", "U"), (stage.Id.Name, stage.Info.Produces));
        t.Do(t.A.Seat, new NextTurnAction());
        t.Do(t.B.Seat, new NextTurnAction());
        t.UntapAll();
        Assert.Equal("Island", stage.Id.Name);
        t.Activate(stage, "{2}, {T}", TestGame.Pick(forest)); // again
        Assert.Equal("Forest", stage.Id.Name);
        Assert.Single(Rules.Abilities(stage), a => a.Text.StartsWith("{2}, {T}"));
    }

    [Fact]
    public void Mirrorweave_EachOtherCreature_UntilEndOfTurn()
    {
        var t = new TestGame(["Mirrorweave", "Grizzly Bears"], ["Serra Angel", "Grizzly Bears"]);
        var mine = t.Play(t.A, "Grizzly Bears");
        var angel = t.Play(t.B, "Serra Angel");
        var theirs = t.Play(t.B, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Mirrorweave"), TestGame.Pick(angel));
        Assert.All([mine, angel, theirs], c => Assert.Equal("Serra Angel", c.Id.Name));
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Equal(("Grizzly Bears", "Serra Angel", "Grizzly Bears"), (mine.Id.Name, angel.Id.Name, theirs.Id.Name));
    }

    [Fact]
    public void UnstableShapeshifter_IsEachCreatureThatEnters()
    {
        var t = new TestGame(["Unstable Shapeshifter"], ["Serra Angel", "Grizzly Bears"]);
        var shifter = t.Play(t.A, "Unstable Shapeshifter");
        t.Play(t.B, "Serra Angel");
        t.Resolve(shifter);
        Assert.Equal("Serra Angel", shifter.Id.Name);
        t.Play(t.B, "Grizzly Bears"); // it kept the ability
        t.Resolve(shifter);
        Assert.Equal(("Grizzly Bears", 2), (shifter.Id.Name, t.Power(shifter)));
        Assert.Single(Rules.Abilities(shifter));
    }

    [Fact]
    public void ACopyUntilTheNextTurnOfAPlayerWhoIsOut_EndsWhenItWouldHaveCome()
    {
        var t = new TestGame(["Universal Automaton"], ["Serra Angel"], ["Island"]);
        var automaton = t.Play(t.A, "Universal Automaton");
        var angel = t.Play(t.B, "Serra Angel");
        automaton.BecomeCopy(angel, [], CopyUntil.YourNextTurn, t.B.Seat);
        t.B.Lost = true;
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Equal("Universal Automaton", automaton.Id.Name);
    }
}
