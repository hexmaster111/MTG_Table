using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>"Change the target of target spell or ability with a single target".</summary>
public class RedirectTests
{
    private const string Ping = "{T}: This creature deals 1 damage";

    private static int[] Ability(PendingTrigger t) => [AbilityTarget.FirstId + t.Id];

    /// <summary>B has a face-down Willbender and lands to turn it up.</summary>
    private static (TestGame T, GameCard Bender) Start(params string[] cards)
    {
        var t = new TestGame([.. cards, "Grizzly Bears"], ["Willbender", "Serra Angel"]);
        var bender = t.Play(t.B, "Willbender");
        bender.FaceDown = true;
        t.Lands(t.B, "Island", "Island");
        return (t, bender);
    }

    private static PendingTrigger TurnUp(TestGame t, GameCard bender)
    {
        t.Do(2, new TurnFaceUpAction(bender.CardId));
        return t.PendingFrom(bender);
    }

    [Fact]
    public void Spell_ItsOnlyTargetIsPickedByTheOtherPlayer()
    {
        var (t, bender) = Start("Lightning Bolt");
        var bolt = t.CastSpell(t.A, "Lightning Bolt");
        t.Resolve(TurnUp(t, bender), TestGame.Pick(t.G.TryFind(bolt.CardId)!.Value.Card));
        Assert.Equal((1, 2), (t.PendingFrom(bolt).Seat, t.PendingFrom(bolt).Chooser));
        t.Resolve(bolt, TestGame.PlayerChoice(t.A));
        Assert.Equal((17, 20), (t.A.Life, t.B.Life));
    }

    [Fact]
    public void ActivatedAbility_WaitsAndGetsAnotherTarget()
    {
        var (t, bender) = Start("Prodigal Sorcerer");
        var tim = t.Play(t.A, "Prodigal Sorcerer");
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B));
        t.Resolve(TurnUp(t, bender), Ability(t.PendingFrom(tim)));
        var ping = t.PendingFrom(tim);
        Assert.Throws<GameRuleException>(() => t.Do(1, new ResolveAction(ping.Id, []))); // not theirs to pick
        Assert.Throws<GameRuleException>(() => t.Resolve(ping, TestGame.PlayerChoice(t.B))); // has to be another one
        Assert.Throws<GameRuleException>(() => t.Resolve(ping, [])); // and one has to be picked
        t.Resolve(ping, TestGame.PlayerChoice(t.A));
        Assert.Equal((19, 20), (t.A.Life, t.B.Life));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void ActivatedAbility_DoesNotWaitWithoutTheManaForMorph_OrAFaceDownCreature()
    {
        var (t, bender) = Start("Prodigal Sorcerer");
        var tim = t.Play(t.A, "Prodigal Sorcerer");
        bender.FaceDown = false;
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B));
        Assert.Equal(19, t.B.Life);
        tim.Tapped = false;
        bender.FaceDown = true;
        foreach (var l in t.B.Battlefield.Where(c => c.IsLand)) l.Tapped = true;
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.B));
        Assert.Equal(18, t.B.Life);
    }

    [Fact]
    public void TriggeredAbility()
    {
        var (t, bender) = Start("Man-o'-War");
        var bears = t.Play(t.A, "Grizzly Bears");
        var war = t.Play(t.A, "Man-o'-War");
        t.Resolve(TurnUp(t, bender), Ability(t.PendingFrom(war)));
        t.Resolve(t.PendingFrom(war), TestGame.Pick(bears));
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bender));
    }

    [Fact]
    public void NoTarget_CantBePicked()
    {
        var (t, bender) = Start("Elvish Visionary");
        var draw = t.PendingFrom(t.Play(t.A, "Elvish Visionary"));
        var trigger = TurnUp(t, bender);
        Assert.Empty(Assert.Single(Rules.Views(t.G, 2, trigger.Of, bender)).Options); // nor its own trigger
        Assert.Contains(draw, t.G.Pending);
    }

    [Fact]
    public void ModalSpell_CasterPicksTheMode_ThenItsTargetIsChanged()
    {
        var (t, bender) = Start("Funeral Charm");
        var bears = t.Play(t.A, "Grizzly Bears");
        var charm = t.CastSpell(t.A, "Funeral Charm");
        t.Resolve(TurnUp(t, bender), TestGame.Pick(t.G.TryFind(charm.CardId)!.Value.Card));
        t.Resolve(charm, [], TestGame.Pick(bender), []);
        Assert.Equal(2, t.PendingFrom(charm).Chooser);
        Assert.Equal(1, t.Power(bender));
        t.Resolve(charm, TestGame.Pick(bears));
        Assert.Equal((1, 4), (t.Power(bender), t.Power(bears)));
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void AuraSpell()
    {
        var (t, bender) = Start("Pacifism");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Lands(t.A, "Plains", "Plains");
        t.Cast(t.A, "Pacifism");
        var aura = t.Card(t.A, "Pacifism");
        t.Resolve(TurnUp(t, bender), TestGame.Pick(aura));
        t.Resolve(aura, TestGame.Pick(bender));
        Assert.Null(aura.AttachedTo);
        t.Resolve(aura, TestGame.Pick(bears));
        Assert.Equal(bears.CardId, aura.AttachedTo);
    }

    [Fact]
    public void NoOtherLegalTarget_StaysTheSame()
    {
        var (t, bender) = Start("Funeral Charm");
        var charm = t.CastSpell(t.A, "Funeral Charm");
        t.Resolve(TurnUp(t, bender), TestGame.Pick(t.G.TryFind(charm.CardId)!.Value.Card));
        t.Resolve(charm, [], TestGame.Pick(bender), []); // the only creature
        Assert.Empty(t.G.Pending);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bender));
        Assert.Equal(3, t.Power(bender));
    }

    [Fact]
    public void RedirectorLeaves_ControllerResolvesItAsItWas()
    {
        var (t, bender) = Start("Prodigal Sorcerer");
        var tim = t.Play(t.A, "Prodigal Sorcerer");
        t.Activate(tim, Ping, TestGame.PlayerChoice(t.A));
        t.Resolve(TurnUp(t, bender), Ability(t.PendingFrom(tim)));
        Rules.RedirectorLeft(t.G, 2);
        t.Resolve(tim);
        Assert.Equal(19, t.A.Life);
    }

    [Theory]
    [InlineData("Willbender", true, true, true)]
    [InlineData("Bolt Bend", true, true, true)]
    [InlineData("Reroute", true, false, false)]
    public void WhatItCanTarget(string card, bool activated, bool triggered, bool spells)
    {
        var ability = TestGame.Info(card).Abilities.Single(a => a.Effects.Any(e => e is RedirectSpellEffect));
        Assert.True(ability.Supported);
        var choice = Assert.Single(ability.Choices);
        Assert.True(choice.SingleTarget);
        Assert.Equal((activated, triggered, spells), (choice.Abilities!.Activated, choice.Abilities.Triggered, choice.Abilities.Spells));
    }
}
