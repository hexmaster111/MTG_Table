using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Infect: damage to creatures as -1/-1 counters, to players as poison counters.</summary>
public class InfectTests
{
    private static int Poison(GamePlayer p) => p.Counters.GetValueOrDefault("poison");
    private static int Minus(GameCard c) => c.Counters.GetValueOrDefault("-1/-1");

    [Fact]
    public void Unblocked_PoisonNotLife()
    {
        var t = new TestGame(["Glistener Elf"]);
        t.Attack(t.Play(t.A, "Glistener Elf"), t.B);
        var plan = Combat.Plan(t.G)!;
        Assert.Empty(plan.PlayerDamage);
        Assert.Equal(1, plan.PlayerPoison[2]);
        t.CombatDamage();
        Assert.Equal(20, t.B.Life);
        Assert.Equal(1, Poison(t.B));
    }

    [Fact]
    public void Blocked_CountersStayAfterTheTurn()
    {
        var t = new TestGame(["Glistener Elf"], ["Hill Giant"]);
        var elf = t.Play(t.A, "Glistener Elf");
        var giant = t.Play(t.B, "Hill Giant");
        t.Attack(elf, t.B);
        t.Block(giant, elf);
        t.CombatDamage();
        Assert.Equal(Zone.Graveyard, t.ZoneOf(elf));
        Assert.Equal(1, Minus(giant));
        t.TurnOf(2);
        Assert.Equal((2, 2), (t.Power(giant), t.Toughness(giant)));
        Assert.Equal(0, Poison(t.B));
    }

    [Fact]
    public void FirstStrike_TheBlockerHitsBackForLess()
    {
        // Razor Swine 2/1 first strike, infect; Hill Giant 3/3 becomes 1/1 before it deals damage.
        var t = new TestGame(["Razor Swine", "Muscle Sliver"], ["Hill Giant"]);
        var swine = t.Play(t.A, "Razor Swine");
        var giant = t.Play(t.B, "Hill Giant");
        swine.Boosts.Add(new Boost(0, 1, null));
        t.Attack(swine, t.B);
        t.Block(giant, swine);
        t.CombatDamage();
        Assert.Equal(Zone.Battlefield, t.ZoneOf(swine));
        Assert.Equal((1, 1), (t.Power(giant), t.Toughness(giant)));
    }

    [Fact]
    public void Indestructible_DiesWithNoToughness()
    {
        var t = new TestGame(["Glistener Elf"], ["Darksteel Myr"]);
        var elf = t.Play(t.A, "Glistener Elf");
        var myr = t.Play(t.B, "Darksteel Myr");
        t.Attack(elf, t.B);
        t.Block(myr, elf);
        Assert.Contains(myr.CardId, Combat.Plan(t.G)!.Dies);
        t.CombatDamage();
        Assert.Equal(Zone.Graveyard, t.ZoneOf(myr));
    }

    [Fact]
    public void Lifelink_StillGains()
    {
        var t = new TestGame(["Flensermite"]);
        t.Attack(t.Play(t.A, "Flensermite"), t.B);
        t.CombatDamage();
        Assert.Equal((21, 20, 1), (t.A.Life, t.B.Life, Poison(t.B)));
    }

    [Fact]
    public void AbilityDamage_FromAnInfectSource()
    {
        var t = new TestGame(["Fallen Ferromancer"], ["Hill Giant"]);
        t.AllLands(t.A);
        var ferro = t.Play(t.A, "Fallen Ferromancer");
        var giant = t.Play(t.B, "Hill Giant");
        t.Activate(ferro, "{1}{R}", TestGame.PlayerChoice(t.B));
        Assert.Equal((20, 1), (t.B.Life, Poison(t.B)));
        ferro.Tapped = false;
        t.UntapAll();
        t.Activate(ferro, "{1}{R}", TestGame.Pick(giant));
        Assert.Equal(1, Minus(giant));
    }

    [Fact]
    public void Given_UntilEndOfTurn_ByAnAura_AndToTokens()
    {
        var t = new TestGame(["Grizzly Bears", "Hill Giant", "Tainted Strike", "Phyresis", "Carrion Call"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Tainted Strike"), TestGame.Pick(bears));
        Assert.True(Rules.HasKeyword(t.G, bears, "infect"));
        var giant = t.Play(t.A, "Hill Giant");
        var aura = t.Play(t.A, "Phyresis");
        t.Resolve(aura, TestGame.Pick(giant));
        Assert.True(Rules.HasKeyword(t.G, giant, "infect"));
        t.Resolve(t.CastSpell(t.A, "Carrion Call"));
        Assert.Equal(2, t.A.Battlefield.Count(c => c.IsToken && Rules.HasKeyword(t.G, c, "infect")));
        t.Attack(bears, t.B);
        t.Attack(giant, t.B);
        t.CombatDamage();
        Assert.Equal((20, 6), (t.B.Life, Poison(t.B)));
    }

    [Fact]
    public void InkmothNexus_BecomesAnInfectCreature()
    {
        var t = new TestGame(["Inkmoth Nexus"]);
        t.AllLands(t.A);
        var nexus = t.Play(t.A, "Inkmoth Nexus");
        t.Activate(nexus, "{1}");
        Assert.True(Rules.IsCreature(nexus) && Rules.HasKeyword(t.G, nexus, "infect") && Rules.HasKeyword(t.G, nexus, "flying"));
    }

    [Fact]
    public void HandOfThePraetors_LordAndTrigger()
    {
        var t = new TestGame(["Hand of the Praetors", "Glistener Elf", "Grizzly Bears", "Hill Giant", "Phyresis"]);
        t.AllLands(t.A);
        var hand = t.Play(t.A, "Hand of the Praetors");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Cast(t.A, "Glistener Elf");
        t.Resolve(hand, TestGame.PlayerChoice(t.B));
        Assert.Equal(1, Poison(t.B));
        Assert.Equal((2, 2, 3), (t.Power(t.Card(t.A, "Glistener Elf")), t.Power(bears), t.Power(hand)));
        // Infect it was given counts too.
        t.Resolve(t.Play(t.A, "Phyresis"), TestGame.Pick(bears));
        Assert.Equal(3, t.Power(bears));
        t.UntapAll();
        t.Cast(t.A, "Hill Giant");
        Assert.Null(t.MaybePendingFrom(hand));
    }

    [Fact]
    public void PoisonCounters_IchorRats_Swarmlord_Proliferate()
    {
        var t = new TestGame(["Ichor Rats", "Phyrexian Swarmlord", "Core Prowler"]);
        t.Resolve(t.Play(t.A, "Ichor Rats"));
        Assert.Equal((1, 1), (Poison(t.A), Poison(t.B)));
        var prowler = t.Play(t.A, "Core Prowler");
        t.MoveTo(t.A, prowler, Zone.Graveyard);
        t.Resolve(prowler, TestGame.PlayerChoice(t.B));
        Assert.Equal((1, 2), (Poison(t.A), Poison(t.B)));
        var lord = t.Play(t.A, "Phyrexian Swarmlord");
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, 1);
        t.Resolve(lord);
        Assert.Equal(2, t.A.Battlefield.Count(c => c.IsToken && Rules.HasKeyword(t.G, c, "infect")));
    }

    [Fact]
    public void BurnTheImpure_ControllerToo()
    {
        var t = new TestGame(["Burn the Impure", "Burn the Impure"], ["Glistener Elf", "Hill Giant"]);
        var elf = t.Play(t.B, "Glistener Elf");
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Burn the Impure"), TestGame.Pick(giant));
        Assert.Equal(20, t.B.Life);
        t.Resolve(t.CastSpell(t.A, "Burn the Impure"), TestGame.Pick(elf));
        Assert.Equal(17, t.B.Life);
    }

    [Fact]
    public void Melira_NoPoisonNoCountersNoInfect()
    {
        var t = new TestGame(["Glistener Elf", "Fallen Ferromancer", "Ichor Rats"], ["Melira, Sylvok Outcast", "Glistener Elf"]);
        var melira = t.Play(t.B, "Melira, Sylvok Outcast");
        var elf = t.Play(t.A, "Glistener Elf");
        Assert.False(Rules.HasKeyword(t.G, elf, "infect"));
        Assert.DoesNotContain("infect", Rules.KeywordsOf(t.G, elf));
        Assert.True(Rules.HasKeyword(t.G, t.Play(t.B, "Glistener Elf"), "infect"));
        t.Attack(elf, t.B);
        t.CombatDamage();
        Assert.Equal((19, 0), (t.B.Life, Poison(t.B)));
        t.Resolve(t.Play(t.A, "Ichor Rats"));
        Assert.Equal((1, 0), (Poison(t.A), Poison(t.B)));
        Rules.PutMinusCounters(t.G, melira, 1, 1);
        Assert.Equal(0, Minus(melira));
    }

    [Fact]
    public void PhyrexianUnlife_PoisonAtZeroLife()
    {
        var t = new TestGame(["Lightning Bolt", "Grizzly Bears"], ["Phyrexian Unlife"]);
        t.Play(t.B, "Phyrexian Unlife");
        t.B.Life = 2;
        t.Resolve(t.CastSpell(t.A, "Lightning Bolt"), TestGame.PlayerChoice(t.B));
        Assert.Equal((-1, 0), (t.B.Life, Poison(t.B)));
        t.Attack(t.Play(t.A, "Grizzly Bears"), t.B);
        t.CombatDamage();
        Assert.Equal((-1, 2), (t.B.Life, Poison(t.B)));
    }

    [Fact]
    public void PhyrexianHydra_CountersInsteadOfDamage()
    {
        var t = new TestGame(["Hill Giant"], ["Phyrexian Hydra"]);
        var giant = t.Play(t.A, "Hill Giant");
        var hydra = t.Play(t.B, "Phyrexian Hydra");
        t.Attack(giant, t.B);
        t.Block(hydra, giant);
        t.CombatDamage();
        Assert.Equal(3, Minus(hydra));
        Assert.Equal((4, 4), (t.Power(hydra), t.Toughness(hydra)));
    }

    [Fact]
    public void Poisoned_SepticRats_ViridianBetrayers_Throatseeker()
    {
        var t = new TestGame(["Septic Rats", "Viridian Betrayers", "Chained Throatseeker"]);
        var rats = t.Play(t.A, "Septic Rats");
        var betrayers = t.Play(t.A, "Viridian Betrayers");
        var seeker = t.Play(t.A, "Chained Throatseeker");
        Assert.Contains(2, Rules.CantAttackSeats(t.G, seeker));
        Assert.False(Rules.HasKeyword(t.G, betrayers, "infect"));
        t.B.Counters["poison"] = 1;
        Assert.DoesNotContain(2, Rules.CantAttackSeats(t.G, seeker));
        Assert.True(Rules.HasKeyword(t.G, betrayers, "infect"));
        t.Attack(rats, t.B);
        t.Resolve(rats);
        Assert.Equal(3, t.Power(rats));
    }

    [Fact]
    public void SepticRats_NoTriggerWithoutPoison()
    {
        var t = new TestGame(["Septic Rats"]);
        var rats = t.Play(t.A, "Septic Rats");
        t.Attack(rats, t.B);
        Assert.Null(t.MaybePendingFrom(rats));
    }

    [Fact]
    public void ReaperOfSheoldred_SourcesController()
    {
        var t = new TestGame(["Hill Giant"], ["Reaper of Sheoldred"]);
        var giant = t.Play(t.A, "Hill Giant");
        var reaper = t.Play(t.B, "Reaper of Sheoldred");
        t.Attack(giant, t.B);
        t.Block(reaper, giant);
        t.CombatDamage();
        t.Resolve(reaper);
        Assert.Equal((1, 0), (Poison(t.A), Poison(t.B)));
    }

    [Fact]
    public void WhisperingSpecter_DiscardsForEachPoison()
    {
        var t = new TestGame(["Whispering Specter"], ["Hill Giant", "Grizzly Bears", "Glistener Elf"]);
        foreach (var n in new[] { "Hill Giant", "Grizzly Bears", "Glistener Elf" }) t.ToHand(t.B, n);
        t.B.Counters["poison"] = 1;
        var specter = t.Play(t.A, "Whispering Specter");
        t.Attack(specter, t.B);
        t.CombatDamage();
        t.Resolve(specter);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(specter));
        Assert.Equal(2, t.PendingFor(t.B).Of.Choices[0].Min); // one from the damage, one before
    }

    [Fact]
    public void Spinebiter_AssignsAsThoughUnblocked()
    {
        var t = new TestGame(["Spinebiter"], ["Hill Giant"]);
        var biter = t.Play(t.A, "Spinebiter");
        var giant = t.Play(t.B, "Hill Giant");
        t.Attack(biter, t.B);
        t.Block(giant, biter);
        t.CombatDamage();
        Assert.Equal((3, 0), (Poison(t.B), Minus(giant)));
    }

    [Fact]
    public void OldWayPhyrexian_ToxicBecomesInfect()
    {
        var t = new TestGame(["Old Way Phyrexian", "Crawling Chorus", "Grizzly Bears"]);
        t.Play(t.A, "Old Way Phyrexian");
        var chorus = t.Play(t.A, "Crawling Chorus");
        Assert.Contains("infect", Rules.KeywordsOf(t.G, chorus));
        Assert.DoesNotContain("toxic", Rules.KeywordsOf(t.G, chorus));
        Assert.False(Rules.HasKeyword(t.G, t.Play(t.A, "Grizzly Bears"), "infect"));
    }

    [Fact]
    public void CorpseCur_OnlyCardsWithInfect()
    {
        var t = new TestGame(["Corpse Cur", "Glistener Elf", "Grizzly Bears"]);
        var elf = t.ToGraveyard(t.A, "Glistener Elf");
        t.ToGraveyard(t.A, "Grizzly Bears");
        var cur = t.Play(t.A, "Corpse Cur");
        var ab = t.PendingFrom(cur).Of;
        Assert.Equal([elf.CardId], Rules.Options(t.G, 1, ab.Choices[0], cur).Select(o => o.Id));
    }

    [Fact]
    public void Fight_InfectGivesCounters()
    {
        var t = new TestGame(["Prey Upon", "Glistener Elf"], ["Hill Giant"]);
        var elf = t.Play(t.A, "Glistener Elf");
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Prey Upon"), TestGame.Pick(elf), TestGame.Pick(giant));
        Assert.Equal(1, Minus(giant));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(elf));
    }
}
