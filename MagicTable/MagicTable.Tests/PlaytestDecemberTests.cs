using MagicTable.Lobby;

namespace MagicTable.Tests;

/// <summary>What the Dec 17 playtest found (todo.md): Ashnod's Altar, graft, Bear Umbra, trample, miracle, commanders
/// dying, players going out, losing all abilities, Massacre Wurm, decayed, Cruel Reality with three players.</summary>
public class PlaytestDecemberTests
{
    // ---- Ashnod's Altar: "Sacrifice a creature: Add {C}{C}." is not a mana source to tap ----

    [Fact]
    public void AshnodsAltar_IsNotTappedForMana_ItsAbilitySacrificesAndFillsThePool()
    {
        var t = new TestGame(["Ashnod's Altar", "Grizzly Bears", "Nirkana Revenant"]);
        var altar = t.Play(t.A, "Ashnod's Altar");
        Assert.Equal("", altar.Info.Produces);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Lands(t.A, "Swamp", "Swamp", "Swamp", "Swamp");

        // Four Swamps aren't enough for Nirkana Revenant ({4}{B}{B}); the Altar isn't tapped to make up for it.
        var revenant = t.ToHand(t.A, "Nirkana Revenant");
        Assert.Throws<GameRuleException>(() => t.Do(t.A.Seat, new CastAction(revenant.CardId)));
        Assert.False(altar.Tapped);

        // Sacrificing the Bears puts {C}{C} in the pool, which pays the rest.
        t.Activate(altar, "Sacrifice a creature", TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        t.Do(t.A.Seat, new CastAction(revenant.CardId));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(revenant));
        Assert.False(altar.Tapped);
    }

    // ---- Tapping a summoning-sick creature for mana ----

    [Fact]
    public void ManaCreature_JustPlayed_CantBeTappedForMana_ButCanBeTappedByHand()
    {
        var t = new TestGame(["Llanowar Elves"]);
        var elves = t.Unused(t.A, "Llanowar Elves");
        t.Do(t.A.Seat, new MoveAction(elves.CardId, Zone.Battlefield, t.A.Seat));
        Assert.True(Rules.Sick(t.G, t.A, elves));
        Assert.Throws<GameRuleException>(() => t.Do(t.A.Seat, new TapAction(elves.CardId, true, "G")));
        t.Do(t.A.Seat, new TapAction(elves.CardId, true)); // not in the mana bar: just a tap
        Assert.True(elves.Tapped);
    }

    // ---- Graft (Llanowar Reborn, Aquastrand Spider) ----

    [Fact]
    public void Graft_OnALand_MovesItsCounter_AndStopsOnceItHasNone()
    {
        var t = new TestGame(["Llanowar Reborn", "Grizzly Bears", "Hill Giant"]);
        t.Cast(t.A, "Llanowar Reborn");
        var land = t.Card(t.A, "Llanowar Reborn");
        Assert.Equal(1, land.Counters.GetValueOrDefault("+1/+1"));
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Resolve(land);
        Assert.Equal(1, bears.Counters.GetValueOrDefault("+1/+1"));
        Assert.Equal(0, land.Counters.GetValueOrDefault("+1/+1"));
        t.Play(t.A, "Hill Giant");
        Assert.Null(t.MaybePendingFrom(land)); // nothing left to move: no trigger
    }

    [Fact]
    public void Graft_Creature_EntersWithCounters_AndOffersThemToOthers()
    {
        var t = new TestGame(["Aquastrand Spider", "Grizzly Bears"]);
        var spider = t.Play(t.A, "Aquastrand Spider");
        Assert.Equal(2, t.Power(spider));
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Resolve(spider);
        Assert.Equal(1, t.Power(spider));
        Assert.Equal(3, t.Power(bears));
    }

    // ---- Bear Umbra ----

    [Fact]
    public void BearUmbra_Boosts_UntapsLandsOnAttack_AndSavesTheCreature()
    {
        var t = new TestGame(["Bear Umbra", "Grizzly Bears"], ["Wrath of God"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.AllLands(t.A);
        t.Cast(t.A, "Bear Umbra");
        var umbra = t.Card(t.A, "Bear Umbra");
        t.Resolve(t.G.Pending.Last(p => p.SourceCardId == umbra.CardId), TestGame.Pick(bears));
        Assert.Equal(bears.CardId, umbra.AttachedTo);
        Assert.Equal(4, t.Power(bears));
        Assert.All(Rules.Abilities(umbra), a => Assert.True(a.Supported));

        Assert.Contains(t.A.Battlefield, c => c.Type.Contains("Land") && c.Tapped);
        t.Attack(bears, t.B);
        t.Resolve(t.PendingFrom(umbra));
        Assert.DoesNotContain(t.A.Battlefield, c => c.Type.Contains("Land") && c.Tapped);

        // Umbra armor: destroyed, the aura goes instead.
        t.Resolve(t.CastSpell(t.B, "Wrath of God"));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(umbra));
    }

    // ---- Trample: a blocked creature whose blocker is gone stays blocked ----

    [Fact]
    public void BlockerRemoved_AttackerStaysBlocked_OnlyTrampleGetsThrough()
    {
        var t = new TestGame(["Grizzly Bears", "Hill Giant"], ["Serra Angel", "Llanowar Elves"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var angel = t.Play(t.B, "Serra Angel");
        t.Attack(bears, t.B);
        t.Block(angel, bears);
        t.MoveTo(t.B, angel, Zone.Graveyard); // a trick kills the blocker before damage
        t.CombatDamage();
        Assert.Equal(20, t.B.Life);
        t.MoveTo(t.A, bears, Zone.Graveyard);

        t.TurnOf(t.A.Seat);
        var giant = t.Play(t.A, "Hill Giant");
        giant.TempKeywords.Add("trample");
        var elves = t.Play(t.B, "Llanowar Elves");
        t.Attack(giant, t.B);
        t.Block(elves, giant);
        t.MoveTo(t.B, elves, Zone.Graveyard);
        t.CombatDamage();
        Assert.Equal(17, t.B.Life); // all 3 trample over: no blocker left to assign to
    }

    [Fact]
    public void Trample_AssignsLethalToBlocker_RestToPlayer()
    {
        var t = new TestGame(["Hill Giant"], ["Llanowar Elves"]);
        var giant = t.Play(t.A, "Hill Giant");
        giant.TempKeywords.Add("trample");
        var elves = t.Play(t.B, "Llanowar Elves");
        t.Attack(giant, t.B);
        t.Block(elves, giant);
        t.CombatDamage();
        Assert.Equal(18, t.B.Life);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(elves));
    }

    // ---- Miracle ----

    [Fact]
    public void Miracle_FirstDrawOfTheTurn_CastForItsMiracleCost_WithX_EvenOnAnotherPlayersTurn()
    {
        var t = new TestGame(["Entreat the Angels"]);
        t.Lands(t.A, "Plains", "Plains", "Plains");
        var entreat = t.Unused(t.A, "Entreat the Angels");
        t.A.Library.Remove(entreat);
        t.A.Library.Insert(0, entreat);
        t.TurnOf(t.B.Seat);
        t.Do(t.A.Seat, new DrawAction());
        var miracle = t.PendingFrom(entreat);
        Assert.True(miracle.Of.Optional);
        t.Resolve(miracle, [2]); // option 2: X = 1, so {X}{W}{W} is {1}{W}{W}
        Assert.All(t.A.Battlefield.Where(c => c.Id.Name == "Plains"), c => Assert.True(c.Tapped));
        t.Resolve(t.PendingFrom(entreat)); // the spell resolves
        Assert.Equal(1, t.A.Battlefield.Count(c => c.Id.Name.Contains("Angel")));
    }

    [Fact]
    public void Miracle_NotTheFirstCardDrawn_NoTrigger()
    {
        var t = new TestGame(["Terminus"]);
        var terminus = t.Unused(t.A, "Terminus");
        t.Do(t.A.Seat, new DrawAction());
        t.A.Library.Remove(terminus);
        t.A.Library.Insert(0, terminus);
        t.Do(t.A.Seat, new DrawAction());
        Assert.Null(t.MaybePendingFrom(terminus));
    }

    // ---- A commander that dies may stay in the graveyard ----

    [Fact]
    public void Commander_Dies_GoesToCommandZone_UnlessItsOwnerKeepsItInTheGraveyard()
    {
        var t = new TestGame(["Grizzly Bears", "Hill Giant"]);
        t.G.Setup = t.G.Setup with { Format = GameFormat.Commander };
        var bears = t.Play(t.A, "Grizzly Bears");
        bears.IsCommander = true;
        t.MoveTo(t.A, bears, Zone.Graveyard);
        Assert.Equal(Zone.Command, t.ZoneOf(bears));
        t.Skip(t.PendingFrom(bears));
        Assert.Equal(Zone.Command, t.ZoneOf(bears));

        var giant = t.Play(t.A, "Hill Giant");
        giant.IsCommander = true;
        t.MoveTo(t.A, giant, Zone.Graveyard);
        t.Resolve(t.PendingFrom(giant));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
    }

    // ---- A player out of the game: their permanents leave ----

    [Fact]
    public void PlayerOut_TheirPermanentsLeave_AndComeBackIfTheyreBackIn()
    {
        var t = new TestGame(["Grizzly Bears"], ["Hill Giant", "Serra Angel"], ["Llanowar Elves"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        var stolen = t.Play(t.B, "Serra Angel");
        var elves = t.Play(t.C, "Llanowar Elves");
        t.Do(t.B.Seat, new MoveAction(elves.CardId, Zone.Battlefield, t.B.Seat)); // B controls C's Elves
        t.Do(t.A.Seat, new MoveAction(stolen.CardId, Zone.Battlefield, t.A.Seat)); // A controls B's Angel

        t.Do(t.B.Seat, new LoseAction());
        Assert.Null(t.G.TryFind(giant.CardId));
        Assert.Null(t.G.TryFind(stolen.CardId));
        Assert.Equal(t.C.Seat, t.ControllerOf(elves).Seat); // back to its owner
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));

        t.Do(t.B.Seat, new LoseAction(Lost: false));
        Assert.Equal(t.B.Seat, t.ControllerOf(giant).Seat);
        Assert.Equal(t.A.Seat, t.ControllerOf(stolen).Seat);
    }

    // ---- Losing all abilities ----

    [Fact]
    public void KenrithsTransformation_EnchantedCreatureLosesItsAbilities()
    {
        var t = new TestGame(["Kenrith's Transformation"], ["Serra Angel"]);
        var angel = t.Play(t.B, "Serra Angel");
        t.AllLands(t.A);
        t.Cast(t.A, "Kenrith's Transformation");
        var aura = t.Card(t.A, "Kenrith's Transformation");
        t.Resolve(t.G.Pending.First(p => p.SourceCardId == aura.CardId && p.Of.Text.StartsWith("Enchant")), TestGame.Pick(angel));
        Assert.Equal(3, t.Power(angel));
        Assert.False(Rules.HasKeyword(t.G, angel, "flying"));
        Assert.False(Rules.HasKeyword(t.G, angel, "vigilance"));
        t.MoveTo(t.A, aura, Zone.Graveyard);
        Assert.True(Rules.HasKeyword(t.G, angel, "flying"));
    }

    [Fact]
    public void Snakeform_UntilEndOfTurn_LosesAbilities_AndDraws()
    {
        var t = new TestGame(["Snakeform"], ["Serra Angel"]);
        var angel = t.Play(t.B, "Serra Angel");
        Assert.True(TestGame.AbilityOf("Snakeform", "Until end of turn").Supported);
        Assert.Null(TestGame.AbilityOf("Snakeform", "Until end of turn").ByHand);
        var hand = t.A.Hand.Count;
        t.Resolve(t.CastSpell(t.A, "Snakeform"), TestGame.Pick(angel));
        Assert.Equal(1, t.Power(angel));
        Assert.False(Rules.HasKeyword(t.G, angel, "flying"));
        Assert.Contains("Snake", angel.Type);
        Assert.Equal(hand + 1, t.A.Hand.Count);
    }

    [Fact]
    public void SuddenSpoiling_TargetPlayersCreatures_Become02WithNoAbilities()
    {
        var t = new TestGame(["Sudden Spoiling"], ["Serra Angel", "Hill Giant"]);
        var angel = t.Play(t.B, "Serra Angel");
        var giant = t.Play(t.B, "Hill Giant");
        Assert.True(TestGame.AbilityOf("Sudden Spoiling", "Until end of turn").Supported);
        t.Resolve(t.CastSpell(t.A, "Sudden Spoiling"), TestGame.PlayerChoice(t.B));
        Assert.Equal(0, t.Power(angel));
        Assert.Equal(2, t.Toughness(giant));
        Assert.False(Rules.HasKeyword(t.G, angel, "flying"));
        Assert.Contains("Angel", angel.Type);
    }

    // ---- Massacre Wurm ----

    [Fact]
    public void MassacreWurm_ShrinksOpponentsCreatures_AndTheyLoseTwoForEachThatDies()
    {
        var t = new TestGame(["Massacre Wurm"], ["Grizzly Bears", "Llanowar Elves", "Hill Giant"]);
        t.Play(t.B, "Grizzly Bears");
        t.Play(t.B, "Llanowar Elves");
        var giant = t.Play(t.B, "Hill Giant");
        var wurm = t.Play(t.A, "Massacre Wurm");
        t.Resolve(t.PendingFrom(wurm));
        Assert.Equal(1, t.Power(giant));
        Assert.Single(t.B.Battlefield, c => c.Type.Contains("Creature"));
        while (t.MaybePendingFrom(wurm) is { } p) t.Resolve(p);
        Assert.Equal(16, t.B.Life);
        Assert.Equal(20, t.A.Life);
    }

    // ---- Decayed ----

    [Fact]
    public void Decayed_CantBlock_AndIsSacrificedAfterItAttacks()
    {
        var t = new TestGame(["Hobbling Zombie"], ["Grizzly Bears"]);
        var hz = t.Play(t.A, "Hobbling Zombie");
        t.MoveTo(t.A, hz, Zone.Graveyard);
        t.Resolve(t.PendingFrom(hz));
        var token = t.A.Battlefield.Single(c => c.IsToken);
        Assert.True(Rules.HasKeyword(t.G, token, "decayed"));
        token.EnteredTurn = 0;

        t.TurnOf(t.B.Seat);
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Attack(bears, t.A);
        Assert.Throws<GameRuleException>(() => t.Block(token, bears));

        t.TurnOf(t.A.Seat);
        t.Attack(token, t.B);
        t.CombatDamage();
        Assert.Equal(18, t.B.Life);
        Assert.Null(t.G.TryFind(token.CardId));
    }

    // ---- Cruel Reality, three players ----

    [Fact]
    public void CruelReality_ThreePlayers_OnlyTheCursedPlayerSacrifices_OnTheirUpkeep()
    {
        var t = new TestGame(["Cruel Reality", "Grizzly Bears"], ["Grizzly Bears"], ["Hill Giant"]);
        var aBears = t.Play(t.A, "Grizzly Bears");
        var bBears = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.C, "Hill Giant");
        t.AllLands(t.A);
        t.Cast(t.A, "Cruel Reality");
        var curse = t.Card(t.A, "Cruel Reality");
        t.Resolve(t.G.Pending.Last(p => p.SourceCardId == curse.CardId), TestGame.PlayerChoice(t.C));

        t.Do(1, new NextTurnAction()); // B's turn: nothing
        Assert.Null(t.MaybePendingFrom(curse));
        t.Do(2, new NextTurnAction()); // C's turn
        var upkeep = t.PendingFrom(curse);
        Assert.Equal(t.C.Seat, upkeep.Chooser);
        t.Resolve(upkeep);
        var sac = t.PendingFrom(curse);
        Assert.Equal(t.C.Seat, sac.Seat);
        Assert.Equal([giant.CardId], Rules.Views(t.G, sac.Seat, sac.Of, curse).Single().Options.Select(o => o.Id));
        t.Resolve(sac, TestGame.Pick(giant));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(aBears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bBears));

        t.Do(3, new NextTurnAction()); // A
        t.Do(1, new NextTurnAction()); // B
        t.Do(2, new NextTurnAction()); // C again, no creatures: C loses 5
        t.Resolve(t.PendingFrom(curse));
        Assert.Equal(15, t.C.Life);
        Assert.Equal(20, t.A.Life);
        Assert.Equal(20, t.B.Life);
    }

    // ---- The stack: last cast resolves first ----

    [Fact]
    public void Stack_GiantGrowthInResponse_ResolvesFirst_AndTheBoltCantGoBeforeIt()
    {
        var t = new TestGame(["Lightning Bolt"], ["Grizzly Bears", "Giant Growth"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var bolt = t.CastSpell(t.A, "Lightning Bolt");
        var growth = t.CastSpell(t.B, "Giant Growth");
        Assert.Equal(growth.CardId, Rules.StackTop(t.G)!.SourceCardId);
        Assert.Throws<GameRuleException>(() => t.Resolve(bolt, TestGame.Pick(bears)));
        t.Resolve(growth, TestGame.Pick(bears));
        t.Resolve(bolt, TestGame.Pick(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears)); // 5/5 took 3
    }

    [Fact]
    public void Stack_CounterspellOnTop_CountersTheSpellUnderIt()
    {
        var t = new TestGame(["Lightning Bolt"], ["Counterspell"]);
        var bolt = t.CastSpell(t.A, "Lightning Bolt");
        var counter = t.CastSpell(t.B, "Counterspell");
        var target = Rules.Views(t.G, t.B.Seat, t.PendingFrom(counter).Of, counter).Single().Options.Single();
        t.Resolve(counter, [target.Id]);
        Assert.Null(t.MaybePendingFrom(bolt));
        Assert.Null(Rules.StackTop(t.G));
    }

    [Fact]
    public void Stack_SorceryWaitsForTheStack_InstantsDont()
    {
        var t = new TestGame(["Wrath of God", "Shock", "Lightning Bolt"]);
        t.AllLands(t.A);
        t.CastSpell(t.A, "Lightning Bolt");
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Wrath of God"));
        t.Cast(t.A, "Shock");
        Assert.Equal("Shock", Rules.StackTop(t.G)!.Name);
    }

    // ---- Verdant Embrace: the upkeep trigger it gives the enchanted creature ----

    [Fact]
    public void VerdantEmbrace_MakesASaprolingEachUpkeep_ForTheEnchantedCreaturesController()
    {
        var t = new TestGame(["Verdant Embrace", "Grizzly Bears"], ["Hill Giant"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.AllLands(t.A);
        t.Cast(t.A, "Verdant Embrace");
        var embrace = t.Card(t.A, "Verdant Embrace");
        t.Resolve(t.G.Pending.Last(p => p.SourceCardId == embrace.CardId), TestGame.Pick(bears));
        Assert.Equal(bears.CardId, embrace.AttachedTo);
        Assert.Equal(5, t.Power(bears));
        Assert.All(Rules.Abilities(embrace), a => Assert.True(a.Supported));

        // Each upkeep, the opponent's too.
        t.Do(1, new NextTurnAction()); // B's turn
        var upkeep = t.PendingFrom(embrace);
        Assert.Equal(t.A.Seat, upkeep.Seat);
        t.Resolve(upkeep);
        Assert.Equal(1, t.Tokens(t.A));
        t.Do(2, new NextTurnAction()); // A's turn
        t.Resolve(t.PendingFrom(embrace));
        Assert.Equal(2, t.Tokens(t.A));
        Assert.Equal(0, t.Tokens(t.B));
    }

    [Fact]
    public void VerdantEmbrace_OnAnOpponentsCreature_TheyGetTheSaprolings()
    {
        var t = new TestGame(["Verdant Embrace"], ["Hill Giant"]);
        var giant = t.Play(t.B, "Hill Giant");
        t.AllLands(t.A);
        t.Cast(t.A, "Verdant Embrace");
        var embrace = t.Card(t.A, "Verdant Embrace");
        t.Resolve(t.G.Pending.Last(p => p.SourceCardId == embrace.CardId), TestGame.Pick(giant));
        Assert.Equal(giant.CardId, embrace.AttachedTo);

        t.Do(1, new NextTurnAction()); // B's turn
        var upkeep = t.PendingFrom(embrace);
        Assert.Equal(t.B.Seat, upkeep.Seat);
        t.Resolve(upkeep);
        Assert.Equal(1, t.Tokens(t.B));
        Assert.Equal(0, t.Tokens(t.A));
    }
}
