namespace MagicTable.Tests;

/// <summary>"Becomes the color of your choice" (Wild Mongrel, Scuttlemutt, Prismatic Lace): the colors chosen replace the
/// ones it had, until end of turn or for good.</summary>
public class BecomesColorTests
{
    private const int White = 1, Blue = 2, Black = 3, Red = 4;

    private static bool Is(GameCard c, string what) => CardFilter.Parse(what + " creature").Matches(c);

    /// <summary>Gives a card the abilities of this text.</summary>
    private static void Text(GameCard c, string text) =>
        c.Info = c.Info with { Abilities = Parser.Parse(c.Id.Name, c.Info.Type, text).Abilities };

    [Fact]
    public void WildMongrel_IsOnlyTheChosenColor_UntilEndOfTurn()
    {
        var t = new TestGame(["Wild Mongrel", "Forest", "Island"], ["Terror"]);
        t.TurnOf(1);
        var mongrel = t.Play(t.A, "Wild Mongrel");
        t.Activate(mongrel, "Discard", TestGame.Pick(t.ToHand(t.A, "Forest")), [Black]);
        Assert.Equal("B", mongrel.Colors);
        Assert.True(Is(mongrel, "black"));
        Assert.False(Is(mongrel, "green"));
        Assert.False(Is(mongrel, "nonblack"));
        Assert.Contains(t.G.Notes, n => n.Contains("becomes black until end of turn"));

        Assert.Equal("black", TableGame.View(t.G, mongrel, 1).Chosen);

        // Terror: "target nonartifact, nonblack creature".
        var terror = t.CastSpell(t.B, "Terror");
        var pending = t.PendingFrom(terror);
        Assert.DoesNotContain(Rules.Options(t.G, 2, pending.Of.Choices[0], terror), o => o.Id == mongrel.CardId);

        // Again: the last color counts.
        t.Activate(mongrel, "Discard", TestGame.Pick(t.ToHand(t.A, "Island")), [Red]);
        Assert.Equal("R", mongrel.Colors);
        Assert.Equal(4, t.Power(mongrel));
        Assert.Contains(Rules.Options(t.G, 2, pending.Of.Choices[0], terror), o => o.Id == mongrel.CardId);
        t.Skip(pending);

        t.Do(1, new NextTurnAction());
        Assert.Equal("G", mongrel.Colors);
        Assert.True(Is(mongrel, "green"));
        Assert.Equal(2, t.Power(mongrel));
    }

    [Fact]
    public void ColorsOfYourChoice_OnATarget_MayBeSeveral()
    {
        var t = new TestGame(["Merfolk Looter"], ["Llanowar Elves"]);
        t.TurnOf(1);
        var looter = t.Play(t.A, "Merfolk Looter");
        var elves = t.Play(t.B, "Llanowar Elves");
        Text(looter, "{T}: Target creature becomes the color or colors of your choice until end of turn."); // Scuttlemutt
        t.Activate(looter, "{T}", TestGame.Pick(elves), [Red, White]);
        Assert.Equal("WR", elves.Colors);
        Assert.True(Is(elves, "multicolored"));
        Assert.Equal("U", looter.Colors);
        t.Do(1, new NextTurnAction());
        Assert.Equal("G", elves.Colors);
    }

    [Fact]
    public void ForGood_StaysAfterTheTurn_UntilItLeaves()
    {
        var t = new TestGame(["Merfolk Looter", "Llanowar Elves"]);
        t.TurnOf(1);
        var looter = t.Play(t.A, "Merfolk Looter");
        var elves = t.Play(t.A, "Llanowar Elves");
        Text(looter, "{T}: Target permanent you control becomes the color of your choice."); // Alchor's Tomb
        t.Activate(looter, "{T}", TestGame.Pick(elves), [Blue]);
        elves.SetColors("R", true);
        Assert.Equal("R", elves.Colors);
        t.Do(1, new NextTurnAction());
        Assert.Equal("U", elves.Colors);
        t.MoveTo(t.A, elves, Zone.Hand);
        Assert.Equal("G", elves.Colors);
    }

    [Fact]
    public void ColorsAddedByOtherEffects_AreReplaced_OrAddedAfterwards()
    {
        var t = new TestGame(["Llanowar Elves"]);
        t.TurnOf(1);
        var elves = t.Play(t.A, "Llanowar Elves");
        Rules.AddTypes(t.G, elves, "Zombie", "B");
        elves.SetColors("W", true);
        Assert.Equal("W", elves.Colors);
        Assert.False(Is(elves, "black"));
        Rules.AddTypes(t.G, elves, "", "R");
        Assert.Equal("WR", elves.Colors);
        t.Do(1, new NextTurnAction());
        Assert.Equal("GBR", elves.Colors);
    }

    [Fact]
    public void TurnToFrog_AfterAColorChange_IsBlue()
    {
        var t = new TestGame(["Wild Mongrel", "Turn to Frog", "Forest"]);
        t.TurnOf(1);
        var mongrel = t.Play(t.A, "Wild Mongrel");
        t.Activate(mongrel, "Discard", TestGame.Pick(t.ToHand(t.A, "Forest")), [Black]);
        t.Resolve(t.CastSpell(t.A, "Turn to Frog"), TestGame.Pick(mongrel));
        Assert.Equal("U", mongrel.Colors);
        t.Do(1, new NextTurnAction());
        Assert.Equal("G", mongrel.Colors);
    }

    [Theory]
    [InlineData("{1}: This creature becomes the color of your choice until end of turn.", 1, true)] // Rainbow Crow
    [InlineData("{2}: This creature becomes the colors of your choice until end of turn.", 5, true)] // Greater Morphling
    [InlineData("When this creature enters, target permanent becomes the color or colors of your choice until end of turn.", 5, true)] // Prismwake Merrow
    [InlineData("At the beginning of your upkeep, you may have this creature become the color or colors of your choice.", 5, false)] // Shyft
    public void Wordings(string text, int max, bool endOfTurn)
    {
        var ability = Assert.Single(Parser.Parse("Test Card", "Creature — Bird", text).Abilities);
        Assert.True(ability.Supported);
        Assert.Equal(endOfTurn, Assert.IsType<BecomeColorEffect>(Assert.Single(ability.Effects)).EndOfTurn);
        Assert.Equal(max, ability.Choices[^1].Max);
        Assert.Equal(ChoiceKind.Color, ability.Choices[^1].Kind);
    }
}
