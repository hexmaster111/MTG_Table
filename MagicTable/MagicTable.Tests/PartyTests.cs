using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>"This spell costs {1} less to cast for each creature in your party" and for each of other things; "chooses a party".</summary>
public class PartyTests
{
    private const string Cleric = "Old Way Phyrexian", Rogue = "Merfolk Looter", Warrior = "Glistener Elf", Wizard = "Flux Channeler",
        Changeling = "Woodland Changeling";

    [Theory]
    [InlineData(0)]
    [InlineData(1, Cleric)]
    [InlineData(1, Wizard, "Grim Haruspex")] // two Wizards
    [InlineData(0, "Grizzly Bears")]
    [InlineData(4, Cleric, Rogue, Warrior, Wizard)]
    [InlineData(4, Cleric, Rogue, Warrior, Wizard, Changeling)]
    // A changeling is any one of them, whichever is missing, but only one.
    [InlineData(1, Changeling)]
    [InlineData(2, Changeling, Cleric)]
    [InlineData(4, Changeling, Cleric, Rogue, Warrior)]
    [InlineData(2, Changeling, Wizard, "Grim Haruspex")]
    public void PartySize_IsUpToOneOfEach(int size, params string[] creatures)
    {
        var t = new TestGame(creatures);
        foreach (var c in creatures) t.Play(t.A, c);
        Assert.Equal(size, Rules.PartySize(t.A));
        Assert.Equal(0, Rules.PartySize(t.B));
    }

    [Fact]
    public void PartySize_LeavesOutFaceDownCreatures()
    {
        var t = new TestGame([Cleric]);
        t.Play(t.A, Cleric).FaceDown = true;
        Assert.Equal(0, Rules.PartySize(t.A));
    }

    [Fact]
    public void SpoilsOfAdventure_CostsOneLessForEachInTheParty()
    {
        var t = new TestGame(["Spoils of Adventure", Cleric, Rogue, "Grizzly Bears", "Forest", "Forest", "Forest"], [Warrior, Wizard]);
        t.Play(t.A, Cleric);
        t.Play(t.A, Rogue);
        t.Play(t.A, "Grizzly Bears");
        // Another player's creatures aren't in it.
        t.Play(t.B, Warrior);
        t.Play(t.B, Wizard);
        foreach (var l in new[] { "Plains", "Island", "Swamp" }) t.Play(t.A, l);
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Spoils of Adventure"));
        t.Play(t.A, "Swamp");
        t.Cast(t.A, "Spoils of Adventure");
        Assert.Equal(4, t.A.Battlefield.Count(c => c.Tapped));
        var (life, hand) = (t.A.Life, t.A.Hand.Count);
        t.Resolve(t.PendingFor(t.A));
        Assert.Equal(life + 3, t.A.Life);
        Assert.Equal(hand + 3, t.A.Hand.Count);
    }

    [Fact]
    public void StickTogether_EachPlayerKeepsAParty_AndSacrificesTheirOtherCreatures()
    {
        var t = new TestGame(["Stick Together", Cleric, Wizard, "Grim Haruspex", Changeling, "Grizzly Bears", "Forest"], [Warrior, "Hill Giant", "Serra Angel"]);
        var cleric = t.Play(t.A, Cleric);
        var wizard = t.Play(t.A, Wizard);
        var haruspex = t.Play(t.A, "Grim Haruspex");
        var changeling = t.Play(t.A, Changeling);
        var bears = t.Play(t.A, "Grizzly Bears");
        var forest = t.Play(t.A, "Forest");
        var warrior = t.Play(t.B, Warrior);
        t.Play(t.B, "Hill Giant");
        var spell = t.CastSpell(t.A, "Stick Together");
        Assert.True(Rules.Abilities(spell)[0].Supported);
        t.Resolve(spell);

        var mine = t.PendingFor(t.A);
        Assert.Equal(4, mine.Of.Choices.Length); // the changeling can be any of them
        Assert.Equal([cleric.CardId, changeling.CardId], Rules.Options(t.G, t.A.Seat, mine.Of.Choices[0], spell).Select(o => o.Id));
        Assert.Throws<GameRuleException>(() => t.Resolve(mine, TestGame.Pick(bears)));
        Assert.Throws<GameRuleException>(() => t.Resolve(mine, [], [], [], TestGame.Pick(wizard, haruspex)));
        t.Resolve(mine, TestGame.Pick(cleric), TestGame.Pick(changeling), [], TestGame.Pick(haruspex));
        Assert.Equal([cleric, haruspex, changeling, forest], t.A.Battlefield.OrderBy(c => Array.IndexOf([cleric, haruspex, changeling, forest], c)));
        Assert.Contains(wizard, t.A.Graveyard);
        Assert.Contains(bears, t.A.Graveyard);

        var theirs = t.PendingFor(t.B);
        Assert.Single(theirs.Of.Choices);
        t.Resolve(theirs, TestGame.Pick(warrior));
        Assert.Equal([warrior], t.B.Battlefield);
    }

    [Fact]
    public void StickTogether_WithoutPartyCreatures_AllAreSacrificed_FaceDownOnesToo()
    {
        var t = new TestGame(["Stick Together", "Forest"], [Cleric, "Grizzly Bears", "Forest"]);
        t.Play(t.A, "Forest");
        t.Play(t.B, Cleric).FaceDown = true;
        t.Play(t.B, "Grizzly Bears");
        var forest = t.Play(t.B, "Forest");
        t.Resolve(t.CastSpell(t.A, "Stick Together"));
        // Nothing to choose or sacrifice for the player without creatures.
        var theirs = Assert.Single(t.G.Pending);
        Assert.Equal(t.B.Seat, theirs.Seat);
        Assert.Empty(theirs.Of.Choices);
        t.Resolve(theirs);
        Assert.Equal([forest], t.B.Battlefield);
    }

    [Fact]
    public void StickTogether_APlayerMayKeepNone()
    {
        var t = new TestGame(["Stick Together", Cleric]);
        t.Play(t.A, Cleric);
        t.Resolve(t.CastSpell(t.A, "Stick Together"));
        t.Resolve(t.PendingFor(t.A));
        Assert.Empty(t.A.Battlefield);
    }

    [Fact]
    public void SpoilsOfAdventure_StillNeedsItsColoredMana()
    {
        var t = new TestGame(["Spoils of Adventure", Cleric, Rogue, Warrior, Wizard]);
        foreach (var c in new[] { Cleric, Rogue, Warrior, Wizard }) t.Play(t.A, c);
        t.Play(t.A, "Plains");
        t.Play(t.A, "Swamp");
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Spoils of Adventure"));
        t.Play(t.A, "Island");
        t.Cast(t.A, "Spoils of Adventure");
        Assert.Equal(2, t.A.Battlefield.Count(c => c.Tapped));
    }

    [Fact]
    public void Tazri_CostsLessAsACreatureSpell()
    {
        var t = new TestGame(["Tazri, Beacon of Unity", Rogue, Changeling]);
        var tazri = t.ToHand(t.A, "Tazri, Beacon of Unity");
        Assert.Equal(0, Rules.CostReduction(t.G, t.A, tazri));
        t.Play(t.A, Rogue);
        t.Play(t.A, Changeling);
        Assert.Equal(2, Rules.CostReduction(t.G, t.A, tazri));
    }

    [Fact]
    public void BlasphemousAct_CountsEveryonesCreatures()
    {
        var t = new TestGame(["Blasphemous Act", "Grizzly Bears"], ["Hill Giant", "Serra Angel"]);
        var act = t.ToHand(t.A, "Blasphemous Act");
        t.Play(t.A, "Grizzly Bears");
        t.Play(t.B, "Hill Giant");
        t.Play(t.B, "Serra Angel");
        Assert.Equal(3, Rules.CostReduction(t.G, t.A, act));
    }

    [Fact]
    public void Ghoultree_CountsTheOtherCreatureCardsInYourGraveyard()
    {
        var t = new TestGame(["Ghoultree", "Grizzly Bears", "Shock"], ["Hill Giant"]);
        var tree = t.ToHand(t.A, "Ghoultree");
        foreach (var n in new[] { "Grizzly Bears", "Shock" }) t.Play(t.A, n);
        foreach (var c in t.A.Battlefield.ToList()) new MoveAction(c.CardId, Zone.Graveyard) { Seat = 0 }.Apply(t.G);
        new MoveAction(t.Play(t.B, "Hill Giant").CardId, Zone.Graveyard) { Seat = 1 }.Apply(t.G);
        Assert.Equal(1, Rules.CostReduction(t.G, t.A, tree));
        // Cast from the graveyard, it isn't there any more when the cost is worked out.
        new MoveAction(tree.CardId, Zone.Graveyard) { Seat = 0 }.Apply(t.G);
        Assert.Equal(1, Rules.CostReduction(t.G, t.A, tree));
    }
}
