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
    public void CorruptedConviction_SacrificesACreatureAndDrawsTwo()
    {
        var t = new TestGame(["Corrupted Conviction", "Hill Giant"]);
        var giant = t.Play(t.A, "Hill Giant");
        var spell = t.CastSpell(t.A, "Corrupted Conviction");
        Assert.True(Rules.Abilities(spell)[0].Supported);
        var hand = t.A.Hand.Count;
        t.Resolve(spell, TestGame.Pick(giant));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
        Assert.Equal(hand + 2, t.A.Hand.Count);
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

    [Fact]
    public void Avacyn_ReturnsADeadCreatureAtTheNextEndStep()
    {
        var t = new TestGame(["Avacyn, Angel of Horror", "Grizzly Bears"]);
        var avacyn = t.Play(t.A, "Avacyn, Angel of Horror");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.MoveTo(t.A, bears, Zone.Graveyard);
        t.Resolve(avacyn);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Rules.ToPhase(t.G, TurnPhase.End);
        t.Resolve(avacyn);
        Assert.Contains(bears, t.A.Battlefield);
    }

    [Fact]
    public void Plaguecrafter_PlayerWithNothingToSacrificeDiscards()
    {
        var t = new TestGame(["Plaguecrafter"], ["Hill Giant"]);
        var crafter = t.Play(t.A, "Plaguecrafter");
        Assert.True(Rules.Abilities(crafter)[0].Supported);
        t.ToHand(t.B, "Hill Giant");
        t.Resolve(crafter);
        var discard = t.PendingFor(t.B);
        Assert.Contains(discard.Custom!.Effects, e => e is DiscardChosenEffect);
        Assert.Contains(t.G.Pending, p => p.Seat == t.A.Seat); // A sacrifices (Plaguecrafter itself)
    }

    [Fact]
    public void ComeBackWrong_StealsTheDestroyedCreature_ThenSacrificesItAtEndStep()
    {
        var t = new TestGame(["Come Back Wrong"], ["Hill Giant"]);
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Come Back Wrong"), TestGame.Pick(giant));
        Assert.Contains(giant, t.A.Battlefield);
        Rules.ToPhase(t.G, TurnPhase.End);
        t.Resolve(t.G.Pending.Last());
        Assert.Contains(giant, t.B.Graveyard);
    }

    [Fact]
    public void StingingStudy_DrawsAndLosesTheCommandersManaValue()
    {
        var t = new TestGame(["Stinging Study", "Hill Giant"]);
        var giant = t.MoveTo(t.A, t.Unused(t.A, "Hill Giant"), Zone.Command);
        giant.IsCommander = true;
        var hand = t.A.Hand.Count;
        t.Resolve(t.CastSpell(t.A, "Stinging Study"));
        Assert.Equal(hand + 4, t.A.Hand.Count);
        Assert.Equal(16, t.A.Life);
    }

    [Fact]
    public void WoeStrider_EscapesFromTheGraveyard_WithTwoCounters()
    {
        var t = new TestGame(["Woe Strider", "Swamp", "Swamp", "Swamp", "Swamp", "Swamp", "Fling", "Fling", "Fling", "Fling", "Sacrifice"]);
        t.AllLands(t.A);
        var strider = t.ToGraveyard(t.A, "Woe Strider");
        foreach (var n in new[] { "Fling", "Fling", "Fling", "Fling", "Sacrifice" }) t.ToGraveyard(t.A, n);
        t.TurnOf(t.A.Seat);
        t.G.Phase = TurnPhase.Main1;
        t.Do(t.A.Seat, new CastAction(strider.CardId));
        Assert.Contains(strider, t.A.Battlefield);
        Assert.Equal(2, strider.Counters["+1/+1"]);
        var cost = t.G.Pending.First(p => p.Custom?.Effects is [ExileFromGraveyardEffect]);
        t.Resolve(cost, TestGame.Pick(t.A.Graveyard.Take(4).ToArray()));
        Assert.Equal(4, t.A.Exile.Count);
        Assert.Single(t.A.Graveyard);
    }

    [Fact]
    public void WoeStrider_CastFromHand_HasNoCounters()
    {
        var t = new TestGame(["Woe Strider", "Swamp", "Swamp", "Swamp"]);
        t.AllLands(t.A);
        t.Cast(t.A, "Woe Strider");
        Assert.Equal(0, t.Card(t.A, "Woe Strider").Counters.GetValueOrDefault("+1/+1"));
    }

    [Fact]
    public void Sidisi_TriggersWhenItExploits()
    {
        var a = TestGame.AbilityOf("Sidisi, Undead Vizier", "When Sidisi exploits");
        Assert.True(a.Supported);
        Assert.Equal(TriggerEvent.Exploits, a.Trigger!.Event);
        Assert.True(a.Trigger.Self);
        Assert.False(a.Trigger.Others);
    }

    [Fact]
    public void ProfaneTransfusion_ExchangesLife_AndMakesTheDifferenceAsAHorror()
    {
        var t = new TestGame(["Profane Transfusion"]);
        t.A.Life = 5;
        t.Resolve(t.CastSpell(t.A, "Profane Transfusion"), [-t.A.Seat, -t.B.Seat]);
        Assert.Equal(20, t.A.Life);
        Assert.Equal(5, t.B.Life);
        var horror = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal(15, t.Power(horror));
    }

    [Fact]
    public void LivingDeath_SwapsGraveyardCreaturesWithTheBattlefield()
    {
        var t = new TestGame(["Living Death", "Grizzly Bears", "Hill Giant"], ["Llanowar Elves"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.ToGraveyard(t.A, "Hill Giant");
        var elves = t.ToGraveyard(t.B, "Llanowar Elves");
        t.Resolve(t.CastSpell(t.A, "Living Death"));
        Assert.Contains(giant, t.A.Battlefield);
        Assert.Contains(elves, t.B.Battlefield);
        Assert.Contains(bears, t.A.Graveyard);
    }

    [Fact]
    public void WhipOfErebos_ReturnsWithHaste_ExiledIfItWouldLeave_AndAtEndStep()
    {
        var t = new TestGame(["Whip of Erebos", "Hill Giant", "Grizzly Bears", "Swamp", "Swamp", "Swamp", "Swamp"]);
        t.AllLands(t.A);
        var whip = t.Play(t.A, "Whip of Erebos");
        var giant = t.ToGraveyard(t.A, "Hill Giant");
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        t.TurnOf(t.A.Seat);
        t.G.Phase = TurnPhase.Main1;
        t.Activate(whip, "{2}{B}{B}", TestGame.Pick(giant));
        Assert.Contains(giant, t.A.Battlefield);
        Assert.True(Rules.HasKeyword(t.G, giant, "haste"));
        t.MoveTo(t.A, giant, Zone.Graveyard);
        Assert.Contains(giant, t.A.Exile);

        whip.Tapped = false;
        t.Activate(whip, "{2}{B}{B}", TestGame.Pick(bears));
        Rules.ToPhase(t.G, TurnPhase.End);
        foreach (var p in t.G.Pending.ToList()) t.Resolve(p);
        Assert.Contains(bears, t.A.Exile);
    }

    [Fact]
    public void Gisa_ExilesOpponentsDyingCreatures_AndBringsThemBackDecayed()
    {
        var t = new TestGame(["Gisa, Glorious Resurrector"], ["Hill Giant", "Grizzly Bears"]);
        var gisa = t.Play(t.A, "Gisa, Glorious Resurrector");
        var giant = t.Play(t.B, "Hill Giant");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.MoveTo(t.B, giant, Zone.Graveyard);
        Assert.Contains(giant, t.B.Exile);
        t.TurnOf(t.A.Seat);
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, t.A.Seat);
        t.Resolve(gisa);
        Assert.Contains(giant, t.A.Battlefield);
        Assert.True(Rules.HasKeyword(t.G, giant, "decayed"));
        Assert.Contains(bears, t.B.Battlefield);
    }

    [Fact]
    public void SibsigCeremony_DestroysCreaturesYouCast_NotOnesPutOut()
    {
        var t = new TestGame(["The Sibsig Ceremony", "Grizzly Bears", "Hill Giant", "Swamp", "Swamp"]);
        t.AllLands(t.A);
        var ceremony = t.Play(t.A, "The Sibsig Ceremony");
        t.Play(t.A, "Hill Giant");
        Assert.Null(t.MaybePendingFrom(ceremony));
        t.Cast(t.A, "Grizzly Bears"); // {1}{G} less {2}: free
        var bears = t.Card(t.A, "Grizzly Bears");
        t.Resolve(ceremony);
        Assert.Contains(bears, t.A.Graveyard);
        Assert.Single(t.A.Battlefield, c => c.IsToken);
    }

    [Fact]
    public void DauthiVoidwalker_ExilesOpponentsCards_ThenPlaysOneFree()
    {
        var t = new TestGame(["Dauthi Voidwalker"], ["Hill Giant"]);
        var dauthi = t.Play(t.A, "Dauthi Voidwalker");
        var giant = t.Play(t.B, "Hill Giant");
        t.MoveTo(t.B, giant, Zone.Graveyard);
        Assert.Contains(giant, t.B.Exile);
        Assert.Equal(1, giant.Counters["void"]);
        t.TurnOf(t.A.Seat);
        t.G.Phase = TurnPhase.Main1;
        t.Activate(dauthi, "{T}, Sacrifice", TestGame.Pick(giant));
        Assert.Contains(dauthi, t.A.Graveyard); // its own owner's graveyard: not exiled
        t.Do(t.A.Seat, new CastAction(giant.CardId)); // no lands: free
        Assert.Contains(giant, t.A.Battlefield);
    }

    [Fact]
    public void CagedSun_AndBubblingMuck_SwampsMakeMore()
    {
        var t = new TestGame(["Caged Sun", "Bubbling Muck", "Swamp"]);
        t.Lands(t.A, "Swamp");
        var swamp = t.A.Battlefield.Single(c => c.Id.Name == "Swamp");
        var sun = t.Play(t.A, "Caged Sun");
        sun.ChosenColor = "B";
        Assert.Equal("B", ManaPayment.Extras(t.G)[swamp.CardId]);
        t.Resolve(t.CastSpell(t.A, "Bubbling Muck"));
        Assert.Equal("BB", ManaPayment.Extras(t.G)[swamp.CardId]);
        t.TurnOf(t.B.Seat);
        Assert.Equal("B", ManaPayment.Extras(t.G)[swamp.CardId]); // the Muck lasts the turn only
    }

    [Fact]
    public void Krrik_BlackPipsCanBePaidWithLife()
    {
        var t = new TestGame(["K'rrik, Son of Yawgmoth"]);
        t.Play(t.A, "K'rrik, Son of Yawgmoth");
        var cost = Rules.AnyColor(t.G, t.A, ManaPayment.Parse("{1}{B}{B}"));
        Assert.All(cost.Pips, p => Assert.True(p.OrLife));
        var pay = ManaPayment.Pay(cost, [], t.A.Life);
        Assert.Null(pay); // the {1} still needs mana
        Assert.NotNull(ManaPayment.Pay(Rules.AnyColor(t.G, t.A, ManaPayment.Parse("{B}{B}")), [], t.A.Life));
    }

    [Fact]
    public void GoldenThrone_ALossIsReplaced_OnceThenTheyAreOut()
    {
        var t = new TestGame(["The Golden Throne"]);
        var throne = t.Play(t.A, "The Golden Throne");
        Assert.True(Rules.Abilities(throne).All(a => a.Supported));
        t.A.Life = -3;
        t.Do(t.A.Seat, new LoseAction());
        Assert.False(t.A.Lost);
        Assert.Equal(1, t.A.Life);
        Assert.Equal(Zone.Exile, t.ZoneOf(throne));
        t.Do(t.A.Seat, new LoseAction());
        Assert.True(t.A.Lost);
    }

    [Fact]
    public void GoldenThrone_DoesNotStopAConcession()
    {
        var t = new TestGame(["The Golden Throne"]);
        var throne = t.Play(t.A, "The Golden Throne");
        t.Do(t.A.Seat, new LoseAction(Concede: true));
        Assert.True(t.A.Lost);
        // Not exiled to save them: it left the game with everything else they own.
        Assert.DoesNotContain(throne, t.A.Battlefield);
        Assert.Contains(t.A.Departed, d => d.Card == throne);
    }

    [Fact]
    public void TevalsJudgment_EachModeOnceATurn()
    {
        var t = new TestGame(["Teval's Judgment", "Grizzly Bears", "Hill Giant", "Llanowar Elves"]);
        var teval = t.Play(t.A, "Teval's Judgment");
        Assert.True(Rules.Abilities(teval)[0].Supported);
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var giant = t.ToGraveyard(t.A, "Hill Giant");
        Assert.Null(t.MaybePendingFrom(teval)); // going into the graveyard isn't leaving it
        t.MoveTo(t.A, bears, Zone.Exile);
        var hand = t.A.Hand.Count;
        t.Resolve(t.PendingFrom(teval), [1]); // draw
        Assert.Equal(hand + 1, t.A.Hand.Count);

        t.MoveTo(t.A, giant, Zone.Exile);
        var pending = t.PendingFrom(teval);
        var modes = Rules.Options(t.G, t.A.Seat, pending.Of.Choices[0], teval).Select(o => o.Id).ToArray();
        Assert.Equal([2, 3], modes);
        t.Resolve(pending, [3]); // the Zombie Druid
        Assert.Single(t.A.Battlefield, c => c.IsToken);

        t.TurnOf(t.B.Seat); // a new turn: all three again
        t.MoveTo(t.A, t.ToGraveyard(t.A, "Llanowar Elves"), Zone.Exile);
        Assert.Equal(3, Rules.Options(t.G, t.A.Seat, t.PendingFrom(teval).Of.Choices[0], teval).Count);
    }

    [Fact]
    public void Liliana_Minus9_EachOpponentKeepsOneOfEachTypeAndSacrificesTheRest()
    {
        var t = new TestGame(["Liliana, Dreadhorde General"], ["Hill Giant", "Grizzly Bears"]);
        var liliana = t.Play(t.A, "Liliana, Dreadhorde General");
        liliana.Counters["loyalty"] = 9;
        var giant = t.Play(t.B, "Hill Giant");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Lands(t.B, "Swamp", "Swamp");
        var swamps = t.B.Battlefield.Where(c => c.Id.Name == "Swamp").ToArray();
        t.TurnOf(t.A.Seat);
        t.Activate(liliana, "[−9]");
        var keep = t.PendingFor(t.B);
        Assert.Equal(2, keep.Of.Choices.Length); // creature, land
        t.Resolve(keep, TestGame.Pick(giant), TestGame.Pick(swamps[0]));
        Assert.Equal([giant, swamps[0]], t.B.Battlefield.ToArray());
        Assert.Contains(bears, t.B.Graveyard);
        Assert.Contains(swamps[1], t.B.Graveyard);
    }

    [Fact]
    public void BreachTheMultiverse_TakesACardFromEachGraveyard_AndMakesYourCreaturesPhyrexian()
    {
        var t = new TestGame(["Breach the Multiverse", "Grizzly Bears", "Llanowar Elves"], ["Hill Giant"]);
        var elves = t.Play(t.A, "Llanowar Elves");
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var giant = t.ToGraveyard(t.B, "Hill Giant");
        var spell = t.CastSpell(t.A, "Breach the Multiverse");
        Assert.True(Rules.Abilities(spell)[0].Supported);
        t.Resolve(spell);
        var pick = t.PendingFor(t.A);
        Assert.Equal(2, pick.Of.Choices.Length); // one per graveyard
        t.Resolve(pick, TestGame.Pick(bears), TestGame.Pick(giant));
        Assert.Contains(bears, t.A.Battlefield);
        Assert.Contains(giant, t.A.Battlefield);
        Assert.All([bears, giant, elves], c => Assert.True(Rules.HasSubtype(c, "Phyrexian")));
    }
}
