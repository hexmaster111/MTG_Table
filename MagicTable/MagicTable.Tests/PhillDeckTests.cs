namespace MagicTable.Tests;

/// <summary>The cards of Phill's deck (Storage/Decks "Phills Deck (Mono balck abisin)"): each of its abilities runs.</summary>
public class PhillDeckTests
{
    [Fact]
    public void Sacrifice_AddsBlackEqualToTheSacrificedCreaturesManaValue()
    {
        var t = new TestGame(["Sacrifice", "Hill Giant"]);
        var giant = t.Play(t.A, "Hill Giant");
        var spell = t.CastSpell(t.A, "Sacrifice");
        Assert.True(Rules.Abilities(spell)[0].Supported);
        t.Resolve(spell, TestGame.Pick(giant));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
        Assert.Equal("BBBB", t.A.Pool); // Hill Giant: {3}{R}
    }

    [Fact]
    public void Sacrifice_NothingSacrificed_AddsNothing()
    {
        var t = new TestGame(["Sacrifice"]);
        t.Resolve(t.CastSpell(t.A, "Sacrifice"), []);
        Assert.Equal("", t.A.Pool);
    }

    [Fact]
    public void Fling_DealsTheSacrificedCreaturesPower()
    {
        var t = new TestGame(["Fling", "Hill Giant"]);
        var giant = t.Play(t.A, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Fling"), TestGame.Pick(giant), TestGame.PlayerChoice(t.B));
        Assert.Equal(17, t.B.Life);
    }

    [Fact]
    public void LifesLegacy_DrawsTheSacrificedCreaturesPower()
    {
        var t = new TestGame(["Life's Legacy", "Hill Giant"]);
        var giant = t.Play(t.A, "Hill Giant");
        var hand = t.A.Hand.Count;
        t.Resolve(t.CastSpell(t.A, "Life's Legacy"), TestGame.Pick(giant));
        Assert.Equal(hand + 3, t.A.Hand.Count);
    }

    [Fact]
    public void AltarOfDementia_MillsTheSacrificedCreaturesPower()
    {
        var t = new TestGame(["Altar of Dementia", "Hill Giant"]);
        var altar = t.Play(t.A, "Altar of Dementia");
        var giant = t.Play(t.A, "Hill Giant");
        Assert.True(Rules.Abilities(altar)[0].Supported);
        var library = t.B.Library.Count;
        t.Activate(altar, "Sacrifice", TestGame.Pick(giant), TestGame.PlayerChoice(t.B));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
        Assert.Equal(library - 3, t.B.Library.Count);
    }

    [Fact]
    public void VampireHexmage_RemovesAllCountersFromTheTarget()
    {
        var t = new TestGame(["Vampire Hexmage", "Grizzly Bears", "Hill Giant"]);
        var hexmage = t.Play(t.A, "Vampire Hexmage");
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.A, "Hill Giant");
        bears.Counters["+1/+1"] = 2;
        bears.Counters["stun"] = 1;
        giant.Counters["+1/+1"] = 1;
        t.Activate(hexmage, "Sacrifice", TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(hexmage));
        Assert.Empty(bears.Counters.Where(c => c.Value != 0));
        Assert.Equal(1, giant.Counters["+1/+1"]); // only the target
    }

    [Fact]
    public void Jadar_MakesADecayedZombie_OnlyWhenThereIsNone()
    {
        var t = new TestGame(["Jadar, Ghoulcaller of Nephalia"]);
        var jadar = t.Play(t.A, "Jadar, Ghoulcaller of Nephalia");
        Assert.True(Rules.Abilities(jadar)[0].Supported);
        Rules.ToPhase(t.G, TurnPhase.End);
        t.Resolve(jadar);
        var zombie = t.A.Battlefield.Single(c => c.IsToken);
        Assert.True(Rules.HasKeyword(t.G, zombie, "decayed"));

        // Next end step: there is one already.
        t.TurnOf(t.A.Seat);
        t.G.Phase = TurnPhase.Main1;
        Rules.ToPhase(t.G, TurnPhase.End);
        if (t.MaybePendingFrom(jadar) is { } p) t.Resolve(p);
        Assert.Single(t.A.Battlefield, c => c.IsToken);
    }

    [Fact]
    public void Decayed_CantBlock_AndIsSacrificedAtEndOfCombatAfterAttacking()
    {
        var t = new TestGame(["Jadar, Ghoulcaller of Nephalia"], ["Grizzly Bears"]);
        var jadar = t.Play(t.A, "Jadar, Ghoulcaller of Nephalia");
        Rules.ToPhase(t.G, TurnPhase.End);
        t.Resolve(jadar);
        var zombie = t.A.Battlefield.Single(c => c.IsToken);
        var bears = t.Play(t.B, "Grizzly Bears");
        Assert.NotNull(Rules.CantBlock(t.G, bears, zombie, t.A));

        t.TurnOf(t.A.Seat);
        zombie.EnteredTurn = -1;
        t.Attack(zombie, t.B);
        t.CombatDamage();
        Assert.Equal(18, t.B.Life);
        Assert.DoesNotContain(zombie, t.A.Battlefield);
        Assert.Contains(jadar, t.A.Battlefield); // didn't attack
    }

    [Fact]
    public void AbhorrentOverlord_MakesHarpiesEqualToDevotionToBlack()
    {
        var t = new TestGame(["Abhorrent Overlord"]);
        var overlord = t.Play(t.A, "Abhorrent Overlord"); // {5}{B}{B}
        t.Resolve(t.PendingFrom(overlord));
        var harpies = t.A.Battlefield.Where(c => c.IsToken).ToList();
        Assert.Equal(2, harpies.Count);
        Assert.All(harpies, h => Assert.True(Rules.HasKeyword(t.G, h, "flying")));
    }
}
