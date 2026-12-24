namespace MagicTable.Tests;

/// <summary>Flip cards (Game/Rules/Flip.cs): a permanent becomes the other half of its card.</summary>
public class FlipTests
{
    private const string Graverobber = "Nezumi Graverobber // Nighteyes the Desecrator";
    private const string Exile = "{1}{B}", Reanimate = "{4}{B}";

    private static GameCard FlippedGraverobber(TestGame t)
    {
        var rat = t.Play(t.A, Graverobber);
        t.Activate(rat, Exile, TestGame.Pick(t.ToGraveyard(t.B, "Grizzly Bears")));
        Assert.True(rat.Flipped);
        t.UntapAll();
        return rat;
    }

    [Fact]
    public void Unflipped_IsOnlyTheNormalHalf()
    {
        var t = new TestGame([Graverobber]);
        var rat = t.Play(t.A, Graverobber);
        Assert.Equal((2, 1), (t.Power(rat), t.Toughness(rat)));
        Assert.Equal("Creature — Rat Rogue", rat.Type);
        Assert.Single(Rules.Abilities(rat));
        Assert.All(Rules.Abilities(rat), a => Assert.True(a.Supported));
    }

    [Fact]
    public void Graverobber_FlipsOnlyWhenThatGraveyardIsEmpty()
    {
        var t = new TestGame([Graverobber, "Hill Giant"], ["Grizzly Bears", "Serra Angel"]);
        t.AllLands(t.A);
        var rat = t.Play(t.A, Graverobber);
        var bears = t.ToGraveyard(t.B, "Grizzly Bears");
        var angel = t.ToGraveyard(t.B, "Serra Angel");
        t.ToGraveyard(t.A, "Hill Giant"); // not that graveyard
        rat.Counters["+1/+1"] = 1;

        t.Activate(rat, Exile, TestGame.Pick(bears));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
        Assert.False(rat.Flipped);

        t.UntapAll();
        t.Activate(rat, Exile, TestGame.Pick(angel));
        Assert.Equal(Zone.Exile, t.ZoneOf(angel));
        Assert.True(rat.Flipped);
        Assert.Equal((5, 3), (t.Power(rat), t.Toughness(rat))); // 4/2, and its counter stays
        Assert.Equal("Legendary Creature — Rat Wizard", rat.Type);
        Assert.Equal(("B", 2.0, "{1}{B}"), (rat.Colors, rat.Info.ManaValue, rat.Info.ManaCost));
        Assert.StartsWith(Reanimate, Assert.Single(Rules.Abilities(rat)).Text);
        var view = TableGame.View(t.G, rat, t.A.Seat, t.A.Seat);
        Assert.Equal((true, true, "4", "2"), (view.Flipped, view.FlipCard, view.Power, view.Toughness));
    }

    [Fact]
    public void Graverobber_LooksAtTheGraveyardTheCardWasIn()
    {
        var t = new TestGame([Graverobber], ["Grizzly Bears"], ["Serra Angel"]);
        t.AllLands(t.A);
        var rat = t.Play(t.A, Graverobber);
        t.ToGraveyard(t.C, "Serra Angel");
        t.Activate(rat, Exile, TestGame.Pick(t.ToGraveyard(t.B, "Grizzly Bears")));
        Assert.True(rat.Flipped);
    }

    [Fact]
    public void Nighteyes_TakesACreatureFromAnyGraveyard()
    {
        var t = new TestGame([Graverobber], ["Grizzly Bears", "Serra Angel"]);
        t.AllLands(t.A);
        var rat = FlippedGraverobber(t);
        var angel = t.ToGraveyard(t.B, "Serra Angel");
        t.Activate(rat, Reanimate, TestGame.Pick(angel));
        Assert.Equal((Zone.Battlefield, t.A), (t.ZoneOf(angel), t.ControllerOf(angel)));
    }

    [Fact]
    public void LeavingTheBattlefield_ItIsTheNormalHalfAgain()
    {
        var t = new TestGame([Graverobber], ["Grizzly Bears"]);
        t.AllLands(t.A);
        var rat = FlippedGraverobber(t);
        t.MoveTo(t.A, rat, Zone.Hand);
        Assert.False(rat.Flipped);
        t.Play(t.A, rat);
        Assert.Equal((2, 1), (t.Power(rat), t.Toughness(rat)));
        Assert.StartsWith(Exile, Assert.Single(Rules.Abilities(rat)).Text);
    }

    [Fact]
    public void ACopyOfAFlippedOne_IsNotFlipped()
    {
        var t = new TestGame([Graverobber, "Shapesharer"], ["Grizzly Bears"]);
        t.AllLands(t.A);
        var rat = FlippedGraverobber(t);
        var sharer = t.Play(t.A, "Shapesharer");
        t.Activate(sharer, "{2}{U}", TestGame.Pick(sharer), TestGame.Pick(rat));
        Assert.Equal((Graverobber, 2, 1), (sharer.Id.Name, t.Power(sharer), t.Toughness(sharer)));
        var token = Rules.CopyToken(t.G, t.A, rat, [], false);
        Assert.Equal((false, 2, 1), (token.Flipped, t.Power(token), t.Toughness(token)));
        Assert.Equal((true, 4, 2), (rat.Flipped, t.Power(rat), t.Toughness(rat)));
    }

    [Fact]
    public void LosingItsAbilitiesForATurn_StaysFlipped_AndIsNormalOnceItLeft()
    {
        var t = new TestGame([Graverobber], ["Grizzly Bears", "Turn to Frog"]);
        t.AllLands(t.A);
        var rat = FlippedGraverobber(t);
        t.Resolve(t.CastSpell(t.B, "Turn to Frog"), TestGame.Pick(rat));
        Assert.Equal((1, 1), (t.Power(rat), t.Toughness(rat)));
        Assert.Empty(Rules.Abilities(rat));
        t.Do(t.A.Seat, new NextTurnAction());
        Assert.Equal((4, 2), (t.Power(rat), t.Toughness(rat)));
        Assert.StartsWith(Reanimate, Assert.Single(Rules.Abilities(rat)).Text);
        t.MoveTo(t.A, rat, Zone.Hand);
        Assert.Equal("2", rat.Info.Power);
    }

    [Fact]
    public void Lignify_FallingOff_LeavesItFlipped_AndNormalOnceItLeft()
    {
        var t = new TestGame([Graverobber, "Lignify"], ["Grizzly Bears"]);
        t.AllLands(t.A);
        var rat = FlippedGraverobber(t);
        var aura = t.Play(t.A, "Lignify");
        t.Do(t.A.Seat, new AttachAction(aura.CardId, rat.CardId));
        Assert.Equal((0, 4), (t.Power(rat), t.Toughness(rat)));
        t.MoveTo(t.A, aura, Zone.Graveyard);
        Assert.Equal((4, 2), (t.Power(rat), t.Toughness(rat)));
        t.MoveTo(t.A, rat, Zone.Hand);
        Assert.Equal("2", rat.Info.Power);
    }

    [Fact]
    public void ByHand_FlipsAndBack()
    {
        var t = new TestGame([Graverobber, "Grizzly Bears"]);
        var rat = t.Play(t.A, Graverobber);
        Assert.Contains("Nighteyes the Desecrator", t.Do(t.A.Seat, new TransformAction(rat.CardId)));
        Assert.Equal(4, t.Power(rat));
        t.Do(t.A.Seat, new TransformAction(rat.CardId));
        Assert.Equal(2, t.Power(rat));
        Assert.Throws<GameRuleException>(() => t.Do(t.A.Seat, new TransformAction(t.Play(t.A, "Grizzly Bears").CardId)));
    }

    [Fact]
    public void BudokaGardener_FlipsWithTenLands()
    {
        const string gardener = "Budoka Gardener // Dokai, Weaver of Life";
        var t = new TestGame([gardener]);
        var monk = t.Play(t.A, gardener);
        t.Lands(t.A, "Forest", "Forest", "Forest", "Forest", "Island", "Island", "Island", "Island");
        t.Activate(monk, "{T}", TestGame.Pick(t.ToHand(t.A, "Swamp")));
        Assert.False(monk.Flipped); // nine
        t.UntapAll();
        t.Activate(monk, "{T}", TestGame.Pick(t.ToHand(t.A, "Swamp")));
        Assert.True(monk.Flipped);
        Assert.Equal((3, 3), (t.Power(monk), t.Toughness(monk)));
        t.UntapAll();
        t.Activate(monk, "{4}{G}{G}");
        var token = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal((10, 10), (t.Power(token), t.Toughness(token)));
    }

    [Fact]
    public void JushiApprentice_FlipsWithNineCardsInHand()
    {
        const string apprentice = "Jushi Apprentice // Tomoya the Revealer";
        var t = new TestGame([apprentice]);
        t.Lands(t.A, "Island", "Island", "Island");
        var wizard = t.Play(t.A, apprentice);
        while (t.A.Hand.Count < 7) t.MoveTo(t.A, t.A.Library[0], Zone.Hand);
        t.Activate(wizard, "{2}{U}");
        Assert.Equal((8, false), (t.A.Hand.Count, wizard.Flipped));
        t.UntapAll();
        t.Activate(wizard, "{2}{U}");
        Assert.Equal((9, true), (t.A.Hand.Count, wizard.Flipped));
    }

    [Fact]
    public void BudokaPupil_MayFlipAtTheEndStep()
    {
        const string pupil = "Budoka Pupil // Ichiga, Who Topples Oaks";
        var t = new TestGame([pupil]);
        var monk = t.Play(t.A, pupil);
        monk.Counters["ki"] = 2;
        Assert.False(Rules.HasKeyword(t.G, monk, "trample"));
        Rules.ToPhase(t.G, TurnPhase.End);
        t.Resolve(monk);
        Assert.True(monk.Flipped);
        Assert.Equal((4, 3), (t.Power(monk), t.Toughness(monk)));
        Assert.True(Rules.HasKeyword(t.G, monk, "trample"));
        Assert.Equal(2, monk.Counters["ki"]);
    }
}
