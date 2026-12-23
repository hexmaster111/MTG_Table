namespace MagicTable.Tests;

/// <summary>Combat damage and what it sets off: fog, damage triggers, regeneration, attack taxes.</summary>
public class CombatTests
{
    [Fact]
    public void MomentsPeace_NoCombatDamageThisTurn()
    {
        var t = new TestGame(["Moment's Peace"], ["Hill Giant"]);
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Moment's Peace"));
        t.TurnOf(2);
        t.G.FogTurn = t.G.Turn; // the fog was cast this turn
        t.Attack(giant, t.A);
        t.CombatDamage();
        Assert.Equal(20, t.A.Life);
    }

    [Fact]
    public void DruidsDeliverance_NoCombatDamageToTheCasterThisTurn()
    {
        var t = new TestGame(["Druid's Deliverance", "Grizzly Bears"], ["Hill Giant", "Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        var other = t.Play(t.B, "Hill Giant");
        t.TurnOf(2);
        t.Attack(giant, t.A);
        t.Attack(other, t.A);
        t.Block(bears, other);
        // Cast once attackers are out, as at the table.
        var spell = t.CastSpell(t.A, "Druid's Deliverance");
        t.Resolve(t.PendingFrom(spell), []);
        Assert.Equal(t.G.Turn, t.G.PlayerFogTurn[t.A.Seat]);
        t.CombatDamage();
        Assert.Equal(20, t.A.Life);
        // Only damage to the player: the blocking Bears still take the Giant's 3.
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        // Next turn it's gone.
        t.TurnOf(2);
        t.Attack(giant, t.A);
        t.CombatDamage();
        Assert.True(t.A.Life < 20);
    }

    /// <summary>The phone's Block sheet sends its blocks as one batch, for several attackers.</summary>
    [Fact]
    public void BatchOfBlocks_EachBlocksItsAttacker_NoDamageGetsThrough()
    {
        var t = new TestGame(["Hill Giant", "Grizzly Bears", "Hornet Nest"], ["Hill Giant", "Grizzly Bears"]);
        var blockers = new[] { "Hill Giant", "Grizzly Bears", "Hornet Nest" }.Select(n => t.Play(t.A, n)).ToArray();
        var giant = t.Play(t.B, "Hill Giant");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.TurnOf(2);
        t.Attack(giant, t.A);
        t.Attack(bears, t.A);
        t.Do(1, new BatchAction([
            new PlaceAction(blockers[0].CardId, 1 / 3.0, 0.16, Blocks: giant.CardId),
            new PlaceAction(blockers[1].CardId, 2 / 3.0, 0.16, Blocks: giant.CardId),
            new PlaceAction(blockers[2].CardId, 0.5, 0.16, Blocks: bears.CardId)]));

        Assert.Equal([giant.CardId, giant.CardId, bears.CardId], blockers.Select(b => b.Blocking));
        Assert.All(blockers, b => Assert.False(b.Tapped));
        t.CombatDamage();
        Assert.Equal(20, t.A.Life);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
    }

    [Fact]
    public void HornetNest_MakesAnInsectPerDamage()
    {
        var t = new TestGame(["Hornet Nest"], ["Hill Giant"]);
        var nest = t.Play(t.A, "Hornet Nest");
        var giant = t.Play(t.B, "Hill Giant");
        t.TurnOf(2);
        t.Attack(giant, t.A);
        t.Block(nest, giant);
        t.CombatDamage();

        var trigger = t.PendingFrom(nest);
        Assert.Equal(3, trigger.X);
        t.Resolve(trigger);
        Assert.Equal(3, t.Tokens(t.A));
        Assert.All(t.A.Battlefield.Where(c => c.IsToken), c => Assert.True(Rules.IsCreature(c)));
    }

    [Fact]
    public void StinkweedImp_DestroysTheCreatureItDamaged()
    {
        var t = new TestGame(["Stinkweed Imp"], ["Serra Angel"]);
        var imp = t.Play(t.A, "Stinkweed Imp");
        var angel = t.Play(t.B, "Serra Angel");
        t.TurnOf(2);
        t.Attack(angel, t.A);
        t.Block(imp, angel);
        t.CombatDamage();

        var trigger = t.PendingFrom(imp);
        Assert.Equal(angel.CardId, trigger.EventCardId);
        t.Resolve(trigger);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(angel));
    }

    [Fact]
    public void ArmadilloCloak_GainsLifeForTheDamageDealt()
    {
        var t = new TestGame(["Armadillo Cloak", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var cloak = t.Play(t.A, "Armadillo Cloak");
        t.G.Pending.Clear();
        t.Do(1, new AttachAction(cloak.CardId, bears.CardId));
        t.Attack(bears, t.B);
        t.CombatDamage();

        t.Resolve(cloak);
        Assert.Equal(24, t.A.Life);
        Assert.Equal(16, t.B.Life);
    }

    [Fact]
    public void ArmadilloCloak_AlsoForDamageToCreatures()
    {
        var t = new TestGame(["Armadillo Cloak", "Grizzly Bears"], ["Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var cloak = t.Play(t.A, "Armadillo Cloak");
        t.G.Pending.Clear();
        t.Do(1, new AttachAction(cloak.CardId, bears.CardId));
        var giant = t.Play(t.B, "Hill Giant");
        t.Attack(bears, t.B);
        t.Block(giant, bears);
        t.CombatDamage();

        // A 4/4 trampler: 3 to the Giant, 1 over to B; a trigger for each, 4 life in all.
        var triggers = t.G.Pending.Where(p => p.SourceCardId == cloak.CardId).ToList();
        Assert.Equal([3, 1], triggers.Select(p => p.X));
        foreach (var p in triggers) t.Resolve(p);
        Assert.Equal(24, t.A.Life);
    }

    [Fact]
    public void Regeneration_SavesFromLethalCombatDamage_Once()
    {
        var t = new TestGame(["Twisted Abomination"], ["Serra Angel", "Hill Giant"]);
        t.Lands(t.A, "Swamp", "Swamp");
        var abomination = t.Play(t.A, "Twisted Abomination");
        var angel = t.Play(t.B, "Serra Angel");
        t.Activate(abomination, "{B}");

        abomination.Boosts.Add(new Boost(0, -9, null, Damage: true));
        Rules.CheckDeaths(t.G, [abomination.CardId]);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(abomination));
        Assert.True(abomination.Tapped);
        Assert.DoesNotContain(abomination.Boosts, b => b.Damage);

        abomination.Boosts.Add(new Boost(0, -9, null, Damage: true));
        Rules.CheckDeaths(t.G, [abomination.CardId]);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(abomination));
    }

    [Fact]
    public void Regeneration_InCombat()
    {
        var t = new TestGame(["Twisted Abomination"], ["Hill Giant"]);
        t.Lands(t.A, "Swamp");
        var abomination = t.Play(t.A, "Twisted Abomination");
        var giant = t.Play(t.B, "Hill Giant");
        giant.Counters["+1/+1"] = 3; // 6/6: kills the 5/3
        t.TurnOf(2);
        t.Activate(abomination, "{B}"); // during the opponent's turn: the shield lasts only this turn
        t.Attack(giant, t.A);
        t.Block(abomination, giant);
        t.CombatDamage();
        Assert.Equal(Zone.Battlefield, t.ZoneOf(abomination));
        Assert.True(abomination.Tapped);
    }

    [Fact]
    public void GhostlyPrison_NotPaid_TheAttackerLeavesCombat()
    {
        var t = new TestGame(["Ghostly Prison"], ["Grizzly Bears"]);
        t.Play(t.A, "Ghostly Prison");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.TurnOf(2);
        t.Attack(bears, t.A);

        var tax = t.PendingFor(t.B);
        Assert.Contains(tax.Of.Effects, e => e is PayEffect { Cost: "{2}" });
        t.Skip(tax);
        Assert.False(bears.InCombat);
    }

    [Fact]
    public void GhostlyPrison_Paid_StillAttacking()
    {
        var t = new TestGame(["Ghostly Prison"], ["Grizzly Bears"]);
        t.Play(t.A, "Ghostly Prison");
        t.Lands(t.B, "Forest", "Forest");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.TurnOf(2);
        t.Attack(bears, t.A);
        t.Resolve(t.PendingFor(t.B));

        Assert.True(bears.InCombat);
        Assert.All(t.B.Battlefield.Where(c => c.IsLand), l => Assert.True(l.Tapped));
    }

    [Fact]
    public void GhostlyPrison_OnlyForAttacksOnItsController()
    {
        var t = new TestGame(["Grizzly Bears"], ["Ghostly Prison"]);
        t.Play(t.B, "Ghostly Prison");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Attack(bears, t.B);
        Assert.Single(t.G.Pending);

        var t2 = new TestGame(["Ghostly Prison", "Grizzly Bears"]);
        t2.Play(t2.A, "Ghostly Prison");
        var mine = t2.Play(t2.A, "Grizzly Bears");
        t2.Attack(mine, t2.B);
        Assert.Empty(t2.G.Pending);
    }

    [Fact]
    public void OverwhelmingInstinct_DrawsWithThreeAttackers()
    {
        var t = new TestGame(["Overwhelming Instinct", "Grizzly Bears", "Hill Giant", "Serra Angel"]);
        var instinct = t.Play(t.A, "Overwhelming Instinct");
        var attackers = new[] { "Grizzly Bears", "Hill Giant", "Serra Angel" }.Select(n => t.Play(t.A, n)).ToList();
        t.Attack(attackers[0], t.B);
        var trigger = t.PendingFrom(instinct);
        t.Attack(attackers[1], t.B);
        t.Attack(attackers[2], t.B);
        Assert.Single(t.G.Pending, p => p.SourceCardId == instinct.CardId);

        t.Resolve(trigger);
        Assert.Single(t.A.Hand);
    }

    [Fact]
    public void OverwhelmingInstinct_TwoAttackersAreNotEnough()
    {
        var t = new TestGame(["Overwhelming Instinct", "Grizzly Bears", "Hill Giant"]);
        var instinct = t.Play(t.A, "Overwhelming Instinct");
        t.Attack(t.Play(t.A, "Grizzly Bears"), t.B);
        t.Attack(t.Play(t.A, "Hill Giant"), t.B);
        t.Resolve(instinct);
        Assert.Empty(t.A.Hand);
    }

    [Fact]
    public void MyrBattlesphere_TapsMyrForPowerAndDamageToTheDefender()
    {
        var t = new TestGame(["Myr Battlesphere"], []);
        var sphere = t.Play(t.A, "Myr Battlesphere");
        t.Resolve(sphere);
        var myr = t.A.Battlefield.Where(c => c.IsToken).ToArray();
        Assert.Equal(4, myr.Length);
        t.TurnOf(t.A.Seat);
        t.Attack(sphere, t.B);
        var trigger = t.PendingFrom(sphere);
        Assert.True(trigger.Of.Supported);
        t.Resolve(trigger, TestGame.Pick(myr[0], myr[1], myr[2]));
        Assert.Equal(17, t.B.Life);
        Assert.Equal(7, t.Power(sphere));
        Assert.Equal(3, myr.Count(c => c.Tapped));
    }

    [Fact]
    public void MyrBattlesphere_TappingNoneDoesNothing()
    {
        var t = new TestGame(["Myr Battlesphere"], []);
        var sphere = t.Play(t.A, "Myr Battlesphere");
        t.Resolve(sphere);
        t.TurnOf(t.A.Seat);
        t.Attack(sphere, t.B);
        t.Resolve(t.PendingFrom(sphere), []);
        Assert.Equal(20, t.B.Life);
        Assert.Equal(4, t.Power(sphere));
    }

    [Fact]
    public void Hellrider_DamagesThePlayerTheCreatureAttacks()
    {
        var t = new TestGame(["Hellrider", "Hill Giant"], []);
        var rider = t.Play(t.A, "Hellrider");
        var giant = t.Play(t.A, "Hill Giant");
        t.TurnOf(t.A.Seat);
        t.Attack(giant, t.B);
        var trigger = t.PendingFrom(rider);
        Assert.True(trigger.Of.Supported);
        t.Resolve(trigger);
        Assert.Equal(19, t.B.Life);
    }
}
