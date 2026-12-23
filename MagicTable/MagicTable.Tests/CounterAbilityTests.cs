using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>"Counter target activated ability": activated abilities wait on the stack while another player could counter
/// them, and resolve at once otherwise.</summary>
public class CounterAbilityTests
{
    private const string Guildmage = "Azorius Guildmage", Counter = "{2}{U}: Counter", Ping = "{T}: This creature deals 1 damage";

    private static int[] Ability(PendingTrigger t) => [AbilityTarget.FirstId + t.Id];

    /// <summary>A has a Prodigal Sorcerer, B an Azorius Guildmage and the lands to use it.</summary>
    private static (TestGame T, GameCard Tim, GameCard Mage) Start(params string[] more)
    {
        var t = new TestGame(["Prodigal Sorcerer", "Grizzly Bears", .. more], [Guildmage, .. more]);
        var tim = t.Play(t.A, "Prodigal Sorcerer");
        var mage = t.Play(t.B, Guildmage);
        t.AllLands(t.B);
        return (t, tim, mage);
    }

    [Fact]
    public void Guildmage_BothAbilitiesSupported() =>
        Assert.All(TestGame.Info(Guildmage).Abilities, a => Assert.True(a.Supported));

    [Fact]
    public void Countered_CostStaysPaid_NothingHappens()
    {
        var (t, tim, mage) = Start();
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B));
        Assert.Equal(20, t.B.Life);
        Assert.True(tim.Tapped);
        var waiting = t.PendingFrom(tim);
        Assert.Same(waiting, Rules.StackTop(t.G));
        t.Activate(mage, Counter, Ability(waiting));
        Assert.Empty(t.G.Pending);
        Assert.Equal(20, t.B.Life);
        Assert.True(tim.Tapped);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(tim));
    }

    [Fact]
    public void NotCountered_ResolvesWithWhatWasPicked()
    {
        var (t, tim, _) = Start();
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B));
        t.Resolve(tim);
        Assert.Equal(19, t.B.Life);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void TargetGone_DoesNothing()
    {
        var (t, tim, mage) = Start();
        t.Activate(tim, Ping, TestGame.Pick(mage));
        t.MoveTo(t.B, mage, Zone.Hand);
        t.Resolve(tim);
        Assert.Empty(t.G.Pending);
        Assert.Equal(Zone.Hand, t.ZoneOf(mage));
    }

    [Fact]
    public void NobodyCanCounter_ResolvesAtOnce()
    {
        var (t, tim, _) = Start();
        foreach (var l in t.B.Battlefield.Where(c => c.IsLand)) l.Tapped = true;
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B));
        Assert.Equal(19, t.B.Life);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void OwnGuildmage_DoesNotHoldItUp()
    {
        var t = new TestGame(["Prodigal Sorcerer", Guildmage]);
        var tim = t.Play(t.A, "Prodigal Sorcerer");
        t.Play(t.A, Guildmage);
        t.AllLands(t.A);
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B));
        Assert.Equal(19, t.B.Life);
    }

    [Fact]
    public void SacrificedSource_ItsAbilityCanStillBeCountered()
    {
        var (t, _, mage) = Start("Evolving Wilds");
        var wilds = t.Play(t.A, "Evolving Wilds");
        var library = t.A.Library.Count;
        t.Activate(wilds, "{T}, Sacrifice", TestGame.Pick(t.A.Library.First(c => c.Id.Name == "Forest")));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(wilds));
        t.Activate(mage, Counter, Ability(t.PendingFrom(wilds)));
        Assert.Equal(library, t.A.Library.Count);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void GuildmagesFightOverIt()
    {
        var (t, tim, mage) = Start(Guildmage);
        var mine = t.Play(t.A, Guildmage);
        t.AllLands(t.A);
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B));
        t.Activate(mage, Counter, Ability(t.PendingFrom(tim))); // A could counter this one: it waits too
        var counter = t.PendingFrom(mage);
        Assert.Throws<GameRuleException>(() => t.Resolve(tim)); // the counter is on top
        t.Activate(mine, Counter, Ability(counter));
        // B still has the lands for another, so A's waits as well.
        if (t.MaybePendingFrom(mine) is { } waiting) t.Resolve(waiting);
        t.Resolve(tim);
        Assert.Equal(19, t.B.Life);
    }

    [Fact]
    public void ActivatedOnly_NotATriggeredOne()
    {
        var (t, _, mage) = Start("Elvish Visionary");
        var elf = t.Play(t.A, "Elvish Visionary");
        var draw = t.PendingFrom(elf);
        Assert.Throws<GameRuleException>(() => t.Activate(mage, Counter, Ability(draw)));
        Assert.Contains(draw, t.G.Pending);
    }

    [Fact]
    public void Stifle_CountersATriggeredAbility()
    {
        var t = new TestGame(["Elvish Visionary"], ["Stifle"]);
        var elf = t.Play(t.A, "Elvish Visionary");
        var hand = t.A.Hand.Count;
        var draw = t.PendingFrom(elf);
        t.Resolve(t.CastSpell(t.B, "Stifle"), Ability(draw));
        Assert.Empty(t.G.Pending);
        Assert.Equal(hand, t.A.Hand.Count);
    }

    [Fact]
    public void Stifle_InTheDeck_AbilityWaitsOnlyWithTheManaForIt()
    {
        var t = new TestGame(["Prodigal Sorcerer"], ["Stifle"]);
        var tim = t.Play(t.A, "Prodigal Sorcerer");
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B));
        Assert.Equal(19, t.B.Life);
        t.Lands(t.B, "Island");
        tim.Tapped = false;
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B));
        t.Resolve(t.CastSpell(t.B, "Stifle"), Ability(t.PendingFrom(tim)));
        Assert.Equal(19, t.B.Life);
    }

    [Fact]
    public void Voidslime_SpellOrAbility()
    {
        var t = new TestGame(["Lightning Bolt", "Elvish Visionary"], ["Voidslime"]);
        var elf = t.Play(t.A, "Elvish Visionary");
        var draw = t.PendingFrom(elf);
        var bolt = t.CastSpell(t.A, "Lightning Bolt");
        t.Resolve(t.CastSpell(t.B, "Voidslime"), TestGame.Pick(t.G.TryFind(bolt.CardId)!.Value.Card));
        Assert.Null(t.MaybePendingFrom(bolt));
        Assert.Contains(draw, t.G.Pending);
    }

    [Fact]
    public void ArtifactSource_NotACreatures()
    {
        var t = new TestGame(["Prodigal Sorcerer", "Rod of Ruin"], ["Brown Ouphe"]);
        var tim = t.Play(t.A, "Prodigal Sorcerer");
        var rod = t.Play(t.A, "Rod of Ruin");
        var ouphe = t.Play(t.B, "Brown Ouphe");
        t.AllLands(t.A);
        t.AllLands(t.B);
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B)); // not from an artifact: nothing to wait for
        Assert.Equal(19, t.B.Life);
        t.Activate(rod, "{3}, {T}", TestGame.PlayerChoice(t.B));
        t.Activate(ouphe, "{1}{G}, {T}", Ability(t.PendingFrom(rod)));
        Assert.Equal(19, t.B.Life);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void Ertai_TheAbilitysControllerDraws()
    {
        var t = new TestGame(["Elvish Visionary"], ["Ertai Resurrected"]);
        var draw = t.PendingFrom(t.Play(t.A, "Elvish Visionary"));
        var (a, b) = (t.A.Hand.Count, t.B.Hand.Count);
        t.Resolve(t.Play(t.B, "Ertai Resurrected"), [1], Ability(draw), []);
        Assert.Empty(t.G.Pending);
        Assert.Equal((a + 1, b), (t.A.Hand.Count, t.B.Hand.Count));
    }

    [Theory]
    [InlineData("Stifle", true, true, false)]
    [InlineData("Voidslime", true, true, true)]
    [InlineData("Tale's End", true, true, true)]
    [InlineData("Azorius Guildmage", true, false, false)]
    public void WhatItCanTarget(string card, bool activated, bool triggered, bool spells)
    {
        var what = TestGame.Info(card).Abilities.SelectMany(a => a.Choices).Single(c => c.Kind == ChoiceKind.Ability).Abilities!;
        Assert.Equal((activated, triggered, spells), (what.Activated, what.Triggered, what.Spells));
    }
}
