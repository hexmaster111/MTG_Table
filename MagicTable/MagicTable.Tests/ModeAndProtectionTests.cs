namespace MagicTable.Tests;

/// <summary>Modal spells and triggers with their own rules (the Confluences, Drown in Dreams, Vindictive Lich), and
/// protection from a quality (DEBT: damage, enchant/equip, block, target).</summary>
public class ModeAndProtectionTests
{
    // ---- Modes ----

    [Fact]
    public void FieryConfluence_OffersEachModeOnce()
    {
        var t = new TestGame(["Fiery Confluence"]);
        var mode = t.PendingFrom(t.CastSpell(t.A, "Fiery Confluence")).Of.Choices[0];
        Assert.True(mode.Repeat);
        Assert.Equal(3, mode.Labels!.Length);
        Assert.Equal(3, mode.Max);
    }

    [Fact]
    public void FieryConfluence_TheSameTargetedModeTwice_EachWithItsOwnTarget()
    {
        var t = new TestGame(["Fiery Confluence"], ["Sol Ring", "Alhammarret's Archive"]);
        var ring = t.Play(t.B, "Sol Ring");
        var stone = t.Play(t.B, "Alhammarret's Archive");
        var spell = t.CastSpell(t.A, "Fiery Confluence");
        var choices = t.PendingFrom(spell).Of.Choices;
        // Slots: the modes, then "target artifact" for the first, second and third pick of mode 3.
        var artifact = Enumerable.Range(0, choices.Length).Where(i => choices[i].ForMode == 3).ToArray();
        Assert.Equal(3, artifact.Length);
        var answers = choices.Select(_ => Array.Empty<int>()).ToArray();
        answers[0] = [3, 3, 2];
        answers[artifact[0]] = TestGame.Pick(ring);
        answers[artifact[1]] = TestGame.Pick(stone);
        answers[artifact[2]] = TestGame.Pick(ring); // a third copy not picked: ignored
        t.Resolve(spell, answers);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(ring));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(stone));
        Assert.Equal(18, t.B.Life);
    }

    [Fact]
    public void FieryConfluence_NoMoreThanThreePicks()
    {
        var t = new TestGame(["Fiery Confluence"]);
        var spell = t.CastSpell(t.A, "Fiery Confluence");
        Assert.Throws<GameRuleException>(() => t.Resolve(spell, [2, 2, 2, 2]));
    }

    [Fact]
    public void DrownInDreams_BothModesOnlyWithACommander()
    {
        var t = new TestGame(["Drown in Dreams", "Grizzly Bears"], ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        var spell = t.Unused(t.A, "Drown in Dreams");
        t.MoveTo(t.A, spell, Zone.Graveyard);
        Rules.SpellCast(t.G, t.A.Seat, spell, 2); // X = 2
        var pending = t.PendingFrom(spell);
        int[][] both = [[1, 2], TestGame.PlayerChoice(t.A), TestGame.PlayerChoice(t.B)];
        Assert.Equal(1, Rules.Views(t.G, t.A.Seat, pending.Of, spell)[0].Max);
        Assert.Throws<GameRuleException>(() => t.Resolve(pending, both));

        t.Play(t.A, "Grizzly Bears").IsCommander = true;
        Assert.Equal(2, Rules.Views(t.G, t.A.Seat, pending.Of, spell)[0].Max);
        var hand = t.A.Hand.Count;
        var library = t.B.Library.Count;
        t.Resolve(pending, both);
        Assert.Equal(hand + 2, t.A.Hand.Count); // draws X
        Assert.Equal(library - 4, t.B.Library.Count); // mills twice X
    }

    [Fact]
    public void VindictiveLich_EachModeMustTargetADifferentPlayer()
    {
        var t = new TestGame(["Vindictive Lich"]);
        var lich = t.Play(t.A, "Vindictive Lich");
        t.MoveTo(t.A, lich, Zone.Graveyard);
        var pending = t.PendingFrom(lich);
        var mode = Array.FindIndex(pending.Of.Choices, c => c.Kind == ChoiceKind.Mode);
        Assert.True(pending.Of.Choices[mode].DifferentPlayers);
        // Modes 2 and 3 at the same opponent: not allowed.
        var answers = pending.Of.Choices.Select((c, i) => i == mode ? new[] { 2, 3 }
            : c.ForMode is 2 or 3 && c.Kind == ChoiceKind.Player ? TestGame.PlayerChoice(t.B) : []).ToArray();
        Assert.Throws<GameRuleException>(() => t.Resolve(pending, answers));
        Assert.Equal(20, t.B.Life);
    }

    // ---- Protection ----

    [Fact]
    public void Protection_KeepsWhatItIsFrom()
    {
        var info = TestGame.Info("Paladin en-Vec");
        Assert.Contains("protection from black", info.Keywords);
        Assert.Contains("protection from red", info.Keywords);
        Assert.Contains("first", info.Keywords);
    }

    [Fact]
    public void Protection_CantBeTargetedByThatColor()
    {
        var t = new TestGame(["Lightning Bolt"], ["Paladin en-Vec", "Grizzly Bears"]);
        var paladin = t.Play(t.B, "Paladin en-Vec");
        var bears = t.Play(t.B, "Grizzly Bears");
        var bolt = t.CastSpell(t.A, "Lightning Bolt");
        var options = Rules.Options(t.G, t.A.Seat, t.PendingFrom(bolt).Of.Choices[0], bolt).Select(o => o.Id).ToList();
        Assert.DoesNotContain(paladin.CardId, options);
        Assert.Contains(bears.CardId, options);
    }

    [Fact]
    public void Protection_DamageFromThatColorIsPrevented()
    {
        var t = new TestGame(["Fiery Confluence"], ["Paladin en-Vec", "Grizzly Bears"]);
        var paladin = t.Play(t.B, "Paladin en-Vec");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Fiery Confluence"), [1, 1, 1]); // 1 damage to each creature, three times
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(paladin));
        Assert.Equal(2, t.Toughness(paladin));
    }

    [Fact]
    public void Protection_CantBeBlockedByThatColor()
    {
        var t = new TestGame(["Paladin en-Vec"], ["Ghoulraiser", "Grizzly Bears"]);
        var paladin = t.Play(t.A, "Paladin en-Vec");
        Assert.NotNull(Rules.CantBlock(t.G, paladin, t.Play(t.B, "Ghoulraiser"), t.B));
        Assert.Null(Rules.CantBlock(t.G, paladin, t.Play(t.B, "Grizzly Bears"), t.B));
    }

    [Fact]
    public void Protection_CombatDamageFromThatColorIsPrevented()
    {
        var t = new TestGame(["Hill Giant"], ["Paladin en-Vec"]);
        var giant = t.Play(t.A, "Hill Giant");
        var paladin = t.Play(t.B, "Paladin en-Vec");
        t.TurnOf(t.A.Seat);
        t.Attack(giant, t.B);
        t.Block(paladin, giant);
        t.CombatDamage();
        Assert.Equal(Zone.Battlefield, t.ZoneOf(paladin));
        Assert.Equal(2, t.Toughness(paladin));
        Assert.Equal(1, t.Toughness(giant));
    }
}
