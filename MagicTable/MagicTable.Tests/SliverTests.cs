namespace MagicTable.Tests;

/// <summary>The Sliver deck: abilities Slivers give each other ("All Slivers have "..."", mana, keywords), and the
/// lands that came with it.</summary>
public class SliverTests
{
    private static string Makes(TestGame t, GameCard c) => ManaPayment.Produces(c, ManaPayment.AllLandTypes(t.G));

    // ---- Mana ----

    [Fact]
    public void GemhideSliver_EverySliverTapsForAnyColor()
    {
        var t = new TestGame(["Gemhide Sliver", "Muscle Sliver", "Grizzly Bears", "Grizzly Bears"], ["Winged Sliver"]);
        var gem = t.Play(t.A, "Gemhide Sliver");
        var muscle = t.Play(t.A, "Muscle Sliver");
        var bears = t.Play(t.A, "Grizzly Bears");
        var winged = t.Play(t.B, "Winged Sliver");
        Assert.Equal("*", Makes(t, gem));
        Assert.Equal("*", Makes(t, muscle));
        Assert.Equal("*", Makes(t, winged)); // "All Slivers": the opponent's too
        Assert.Equal("", Makes(t, bears));

        // The Slivers pay for a spell (no lands out).
        t.Cast(t.A, "Grizzly Bears");
        Assert.True(gem.Tapped && muscle.Tapped);
    }

    [Fact]
    public void GemhideSliver_SummoningSickSliversCantTap()
    {
        var t = new TestGame(["Gemhide Sliver", "Muscle Sliver"]);
        t.Play(t.A, "Gemhide Sliver");
        var muscle = t.Play(t.A, "Muscle Sliver");
        muscle.EnteredTurn = t.G.Turn;
        Assert.DoesNotContain(ManaPayment.Sources(t.G, t.A), s => s.Card == muscle);
    }

    [Fact]
    public void ManaweftSliver_OnlyYourSlivers()
    {
        var t = new TestGame(["Manaweft Sliver", "Muscle Sliver"], ["Winged Sliver"]);
        t.Play(t.A, "Manaweft Sliver");
        var muscle = t.Play(t.A, "Muscle Sliver");
        var winged = t.Play(t.B, "Winged Sliver");
        Assert.Equal("*", Makes(t, muscle));
        Assert.Equal("", Makes(t, winged));
    }

    [Fact]
    public void SliverHive_ColoredManaOnlyForSliverSpells()
    {
        var t = new TestGame(["Sliver Hive", "Muscle Sliver", "Grizzly Bears"]);
        var hive = t.Play(t.A, "Sliver Hive");
        t.Lands(t.A, "Mountain");
        Assert.Equal("C", Makes(t, hive));
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Grizzly Bears"));
        t.Cast(t.A, "Muscle Sliver");
        Assert.Equal(Zone.Battlefield, t.ZoneOf(t.Card(t.A, "Muscle Sliver")));
    }

    [Fact]
    public void SliverHive_TokenOnlyWhileYouControlASliver()
    {
        var t = new TestGame(["Sliver Hive", "Muscle Sliver"]);
        var hive = t.Play(t.A, "Sliver Hive");
        t.AllLands(t.A);
        Assert.Throws<GameRuleException>(() => t.Activate(hive, "{5}"));
        t.Play(t.A, "Muscle Sliver");
        t.Activate(hive, "{5}");
        Assert.Equal(1, t.Tokens(t.A));
    }

    [Fact]
    public void CavernOfSouls_ChosenTypeGetsColoredMana()
    {
        var t = new TestGame(["Cavern of Souls", "Muscle Sliver", "Grizzly Bears"]);
        var cavern = t.Play(t.A, "Cavern of Souls");
        t.Resolve(cavern, [Rules.CreatureTypeId("Sliver")]);
        Assert.Equal("Sliver", cavern.ChosenMode);
        t.Lands(t.A, "Mountain");
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, "Grizzly Bears"));
        t.Cast(t.A, "Muscle Sliver");
    }

    [Fact]
    public void ShivanReef_ColoredManaCostsALife()
    {
        var t = new TestGame(["Shivan Reef", "Shock"]);
        var reef = t.Play(t.A, "Shivan Reef");
        Assert.Equal("URC", Makes(t, reef));
        t.Cast(t.A, "Shock");
        Assert.Equal(19, t.A.Life);

        t.UntapAll();
        t.Do(1, new TapAction(reef.CardId, true, "U"));
        Assert.Equal(18, t.A.Life);
        t.UntapAll();
        t.Do(1, new TapAction(reef.CardId, true, "C"));
        Assert.Equal(18, t.A.Life);
    }

    // ---- Lands entering ----

    [Fact]
    public void TempleGarden_PayTwoLifeToUntap()
    {
        var t = new TestGame(["Temple Garden"]);
        var garden = t.Play(t.A, "Temple Garden");
        Assert.True(garden.Tapped);
        t.Resolve(t.PendingFrom(garden));
        Assert.False(garden.Tapped);
        Assert.Equal(18, t.A.Life);
    }

    [Fact]
    public void TempleGarden_SkippedStaysTapped()
    {
        var t = new TestGame(["Temple Garden"]);
        var garden = t.Play(t.A, "Temple Garden");
        t.Skip(t.PendingFrom(garden));
        Assert.True(garden.Tapped);
        Assert.Equal(20, t.A.Life);
    }

    [Fact]
    public void MorphicPool_TappedWithOneOpponent()
    {
        var t = new TestGame(["Morphic Pool"]);
        Assert.True(t.Play(t.A, "Morphic Pool").Tapped);
    }

    // ---- Abilities Slivers give ----

    [Fact]
    public void HarmonicSliver_EachSliverEnteringDestroysAnArtifact()
    {
        var t = new TestGame(["Harmonic Sliver", "Muscle Sliver"], ["Sol Ring", "Pacifism"]);
        var ring = t.Play(t.B, "Sol Ring");
        var harmonic = t.Play(t.A, "Harmonic Sliver");
        t.Resolve(harmonic, TestGame.Pick(ring));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(ring));

        var pacifism = t.Play(t.B, "Pacifism");
        var muscle = t.Play(t.A, "Muscle Sliver");
        var trigger = t.PendingFrom(muscle);
        Assert.StartsWith("When this permanent enters", trigger.Of.Text);
        t.Resolve(trigger, TestGame.Pick(pacifism));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(pacifism));
    }

    [Fact]
    public void NecroticSliver_AnySliverCanSacrificeToDestroy()
    {
        var t = new TestGame(["Necrotic Sliver"], ["Muscle Sliver"]);
        var necrotic = t.Play(t.A, "Necrotic Sliver");
        var muscle = t.Play(t.B, "Muscle Sliver");
        t.Lands(t.B, "Plains", "Plains", "Plains");
        t.Activate(muscle, "{3}, Sacrifice", TestGame.Pick(necrotic));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(muscle));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(necrotic));
    }

    [Fact]
    public void NecroticSliver_GoneTakesTheAbilityAway()
    {
        var t = new TestGame(["Necrotic Sliver", "Muscle Sliver"]);
        var necrotic = t.Play(t.A, "Necrotic Sliver");
        var muscle = t.Play(t.A, "Muscle Sliver");
        Assert.Contains(Rules.Abilities(muscle), a => a.Text.StartsWith("{3}, Sacrifice"));
        t.MoveTo(t.A, necrotic, Zone.Graveyard);
        Assert.DoesNotContain(Rules.Abilities(muscle), a => a.Text.StartsWith("{3}, Sacrifice"));
    }

    [Fact]
    public void SpitefulSliver_DamageDealtIsDealtBack()
    {
        var t = new TestGame(["Spiteful Sliver", "Muscle Sliver"], ["Shock"]);
        var spiteful = t.Play(t.A, "Spiteful Sliver");
        t.Play(t.A, "Muscle Sliver"); // Spiteful Sliver is 3/3 with it
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(spiteful));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(spiteful));
        var trigger = t.PendingFrom(spiteful);
        Assert.Equal(2, trigger.X);
        t.Resolve(trigger, TestGame.PlayerChoice(t.B));
        Assert.Equal(18, t.B.Life);
    }

    [Fact]
    public void LavabellySliver_EachSliverPingsAndGains()
    {
        var t = new TestGame(["Lavabelly Sliver", "Muscle Sliver"]);
        var lava = t.Play(t.A, "Lavabelly Sliver");
        t.Resolve(lava, TestGame.PlayerChoice(t.B));
        var muscle = t.Play(t.A, "Muscle Sliver");
        t.Resolve(muscle, TestGame.PlayerChoice(t.B));
        Assert.Equal(18, t.B.Life);
        Assert.Equal(22, t.A.Life);
    }

    [Fact]
    public void HibernationSliver_PayTwoLifeToReturnToHand()
    {
        var t = new TestGame(["Hibernation Sliver", "Muscle Sliver"]);
        t.Play(t.A, "Hibernation Sliver");
        var muscle = t.Play(t.A, "Muscle Sliver");
        t.Activate(muscle, "Pay 2 life");
        Assert.Equal(Zone.Hand, t.ZoneOf(muscle));
        Assert.Equal(18, t.A.Life);
    }

    [Fact]
    public void ConstrictingSliver_ExilesUntilThatSliverLeaves()
    {
        var t = new TestGame(["Constricting Sliver", "Muscle Sliver"], ["Hill Giant"]);
        var giant = t.Play(t.B, "Hill Giant");
        t.Play(t.A, "Constricting Sliver");
        t.Skip(t.G.Pending.Single());
        var muscle = t.Play(t.A, "Muscle Sliver");
        t.Resolve(muscle, TestGame.Pick(giant));
        Assert.Equal(Zone.Exile, t.ZoneOf(giant));
        t.MoveTo(t.A, muscle, Zone.Graveyard);
        Assert.Equal(Zone.Battlefield, t.ZoneOf(giant));
    }

    [Fact]
    public void SliverGravemother_SliversInTheGraveyardHaveEncore()
    {
        var t = new TestGame(["Sliver Gravemother", "Muscle Sliver"]);
        t.Play(t.A, "Sliver Gravemother");
        var muscle = t.ToGraveyard(t.A, "Muscle Sliver");
        t.Lands(t.A, "Forest", "Forest");
        t.Activate(muscle, "Encore {2}");
        Assert.Equal(Zone.Exile, t.ZoneOf(muscle));
        var copy = t.A.Battlefield.Single(c => c.IsToken && c.Id.Name == "Muscle Sliver");
        Assert.True(Rules.HasHaste(t.G, t.A, copy));
        Assert.Equal(t.B.Seat, copy.AttackTarget);
        Assert.Single(t.G.Delayed);
    }

    // ---- Keywords and other statics ----

    [Fact]
    public void WingedSliver_EverySliverFlies()
    {
        var t = new TestGame(["Winged Sliver", "Grizzly Bears"], ["Muscle Sliver"]);
        t.Play(t.A, "Winged Sliver");
        var bears = t.Play(t.A, "Grizzly Bears");
        var muscle = t.Play(t.B, "Muscle Sliver");
        Assert.True(Rules.HasKeyword(t.G, muscle, "flying"));
        Assert.False(Rules.HasKeyword(t.G, bears, "flying"));
    }

    [Fact]
    public void SliverLegion_PlusOneForEachOtherSliver()
    {
        var t = new TestGame(["Sliver Legion", "Muscle Sliver"], ["Winged Sliver"]);
        var legion = t.Play(t.A, "Sliver Legion");
        var muscle = t.Play(t.A, "Muscle Sliver");
        t.Play(t.B, "Winged Sliver");
        // Muscle Sliver 1/1: +1/+1 from itself, +2/+2 from Legion (Legion and Winged Sliver are the others).
        Assert.Equal(4, t.Power(muscle));
        Assert.Equal(7 + 1 + 2, t.Power(legion));
    }

    [Fact]
    public void ShiftingSliver_OnlySliversBlockSlivers()
    {
        var t = new TestGame(["Shifting Sliver", "Muscle Sliver"], ["Grizzly Bears", "Winged Sliver"]);
        t.Play(t.A, "Shifting Sliver");
        var muscle = t.Play(t.A, "Muscle Sliver");
        var bears = t.Play(t.B, "Grizzly Bears");
        var winged = t.Play(t.B, "Winged Sliver");
        t.Attack(muscle, t.B);
        Assert.Throws<GameRuleException>(() => t.Block(bears, muscle));
        t.Block(winged, muscle);
    }

    [Fact]
    public void CrystallineSliver_SliversCantBeTargeted()
    {
        var t = new TestGame(["Crystalline Sliver", "Muscle Sliver", "Grizzly Bears"], ["Shock"]);
        t.Play(t.A, "Crystalline Sliver");
        var muscle = t.Play(t.A, "Muscle Sliver");
        var bears = t.Play(t.A, "Grizzly Bears");
        var shock = t.CastSpell(t.B, "Shock");
        Assert.Throws<GameRuleException>(() => t.Resolve(shock, TestGame.Pick(muscle)));
        t.Resolve(shock, TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
    }

    [Fact]
    public void VirulentSliver_CombatDamageGivesPoison()
    {
        var t = new TestGame(["Virulent Sliver", "Muscle Sliver"]);
        t.Play(t.A, "Virulent Sliver");
        var muscle = t.Play(t.A, "Muscle Sliver");
        t.Attack(muscle, t.B);
        t.CombatDamage();
        Assert.Equal(1, t.B.Counters.GetValueOrDefault("poison"));
        Assert.Equal(18, t.B.Life); // Muscle Sliver 1/1, +1/+1 from itself
    }

    [Fact]
    public void LazotepSliver_AfflictWhenBlocked()
    {
        var t = new TestGame(["Lazotep Sliver", "Muscle Sliver"], ["Grizzly Bears", "Hill Giant"]);
        t.Play(t.A, "Lazotep Sliver");
        var muscle = t.Play(t.A, "Muscle Sliver");
        var bears = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        t.Attack(muscle, t.B);
        t.Block(bears, muscle);
        Assert.Equal(18, t.B.Life);
        t.Block(giant, muscle); // a second blocker: not again
        Assert.Equal(18, t.B.Life);
    }

    [Fact]
    public void QuickSliver_SliversCastOnAnyTurn()
    {
        var t = new TestGame(["Quick Sliver", "Muscle Sliver", "Grizzly Bears"]);
        t.Play(t.A, "Quick Sliver");
        t.Lands(t.A, "Forest", "Forest", "Forest", "Forest");
        var muscle = t.ToHand(t.A, "Muscle Sliver");
        var bears = t.ToHand(t.A, "Grizzly Bears");
        t.TurnOf(2);
        t.Do(1, new CastAction(muscle.CardId));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(muscle));
        Assert.Throws<GameRuleException>(() => t.Do(1, new CastAction(bears.CardId)));
    }

    [Fact]
    public void RootSliver_SliverSpellsCantBeCountered()
    {
        var t = new TestGame(["Root Sliver", "Muscle Sliver"], ["Counterspell"]);
        t.Play(t.A, "Root Sliver");
        t.Lands(t.A, "Forest", "Forest");
        t.Cast(t.A, "Muscle Sliver");
        var muscle = t.Card(t.A, "Muscle Sliver");
        t.Resolve(t.CastSpell(t.B, "Counterspell"), TestGame.Pick(muscle));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(muscle));
    }

    [Fact]
    public void HatcherySliver_ReplicateMakesTokenCopies()
    {
        var t = new TestGame(["Hatchery Sliver", "Muscle Sliver"]);
        t.Play(t.A, "Hatchery Sliver");
        t.AllLands(t.A);
        var muscle = t.ToHand(t.A, "Muscle Sliver");
        Assert.Equal(new KickerInfo("{1}{G}", true) { Replicate = true }, Rules.KickerOf(t.G, t.A.Seat, muscle));
        t.Do(1, new CastAction(muscle.CardId, Kicks: 2));
        Assert.Equal(3, t.A.Battlefield.Count(c => c.Id.Name == "Muscle Sliver"));
        Assert.Equal(2, t.A.Battlefield.Count(c => c.Id.Name == "Muscle Sliver" && c.IsToken));
    }

    [Fact]
    public void HatcherySliver_ReplicatePaymentCoversTheCopies()
    {
        var t = new TestGame(["Hatchery Sliver", "Muscle Sliver"]);
        t.Play(t.A, "Hatchery Sliver");
        t.AllLands(t.A);
        var muscle = t.ToHand(t.A, "Muscle Sliver");
        var once = CastAction.Check(t.G, t.A.Seat, t.A, Zone.Hand, muscle, 0);
        var twice = CastAction.Check(t.G, t.A.Seat, t.A, Zone.Hand, muscle, 0, kicks: 1);
        Assert.Equal(2, once.Payment.Tapped.Length);
        Assert.Equal(4, twice.Payment.Tapped.Length);
    }

    [Fact]
    public void ThrummingHivepool_AffinityForSliversCountsSlivers()
    {
        var t = new TestGame(["Thrumming Hivepool", "Muscle Sliver", "Hatchery Sliver"]);
        var pool = t.ToHand(t.A, "Thrumming Hivepool");
        Assert.Equal(0, Rules.CostReduction(t.G, t.A, pool));
        t.Play(t.A, "Muscle Sliver");
        t.Play(t.A, "Hatchery Sliver");
        Assert.Equal(2, Rules.CostReduction(t.G, t.A, pool));
    }

    [Fact]
    public void DiffusionSliver_OpponentPaysTwoOrIsCountered()
    {
        var t = new TestGame(["Diffusion Sliver", "Muscle Sliver"], ["Shock", "Shock"]);
        t.Play(t.A, "Diffusion Sliver");
        var muscle = t.Play(t.A, "Muscle Sliver");

        // Can't pay: countered, no damage.
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(muscle));
        Assert.Empty(muscle.Boosts);

        // Pays {2} with their lands.
        t.Lands(t.B, "Mountain", "Mountain");
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(muscle));
        Assert.All(t.B.Battlefield.Where(c => c.IsLand), l => Assert.True(l.Tapped));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(muscle));
    }

    [Fact]
    public void UnsettledMariner_TaxesTargetingYouOrYourPermanents()
    {
        var t = new TestGame(["Unsettled Mariner", "Forest", "Shock"], ["Shock", "Shock", "Shock", "Shock", "Grizzly Bears"]);
        var mariner = t.Play(t.A, "Unsettled Mariner");
        var bears = t.Play(t.B, "Grizzly Bears");
        Assert.True(Rules.Abilities(mariner).All(a => a.Supported));

        // The player: countered, then paid for.
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.PlayerChoice(t.A));
        Assert.Equal(20, t.A.Life);
        t.Lands(t.B, "Mountain");
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.PlayerChoice(t.A));
        Assert.Equal(18, t.A.Life);
        Assert.All(t.B.Battlefield.Where(c => c.IsLand), l => Assert.True(l.Tapped));

        // A permanent (itself too): no mana left.
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(mariner));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(mariner));

        // Their own creature, and what the Mariner's controller targets, cost nothing.
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        t.Resolve(t.CastSpell(t.A, "Shock"), TestGame.PlayerChoice(t.A));
        Assert.Equal(16, t.A.Life);
    }

    [Fact]
    public void UnsettledMariner_CountersAnActivatedAbility()
    {
        var t = new TestGame(["Unsettled Mariner"], ["Prodigal Sorcerer"]);
        t.Play(t.A, "Unsettled Mariner");
        var tim = t.Play(t.B, "Prodigal Sorcerer");
        t.Activate(tim, "{T}", TestGame.PlayerChoice(t.A));
        Assert.Equal(20, t.A.Life);
        Assert.True(tim.Tapped);
        tim.Tapped = false;
        t.Lands(t.B, "Mountain");
        t.Activate(tim, "{T}", TestGame.PlayerChoice(t.A));
        Assert.Equal(19, t.A.Life);
    }

    [Fact]
    public void UnsettledMariner_CountersAnAuraSpell_NotOnePutOntoTheBattlefield()
    {
        var t = new TestGame(["Unsettled Mariner"], ["Pacifism", "Pacifism"]);
        var mariner = t.Play(t.A, "Unsettled Mariner");
        t.Lands(t.B, "Plains", "Plains");
        t.Cast(t.B, "Pacifism"); // taps both
        var cast = t.B.Battlefield.Single(c => c.Id.Name == "Pacifism");
        t.Resolve(cast, TestGame.Pick(mariner));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(cast));

        var put = t.Play(t.B, "Pacifism");
        t.Resolve(put, TestGame.Pick(mariner));
        Assert.Equal(mariner.CardId, put.AttachedTo);
    }

    [Fact]
    public void FrostTitan_TaxesOnlyTargetingItself()
    {
        var t = new TestGame(["Frost Titan", "Grizzly Bears"], ["Shock", "Shock", "Shock"]);
        var titan = t.Play(t.A, "Frost Titan");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.G.Pending.Clear();
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(titan));
        Assert.Empty(titan.Boosts);
        t.Lands(t.B, "Mountain", "Mountain");
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(titan));
        Assert.Equal(-2, titan.Boosts.Single().Toughness);
    }

    [Fact]
    public void SliverOverlord_TakesASliverForGood()
    {
        var t = new TestGame(["Sliver Overlord"], ["Muscle Sliver"]);
        var overlord = t.Play(t.A, "Sliver Overlord");
        var muscle = t.Play(t.B, "Muscle Sliver");
        t.Lands(t.A, "Island", "Island", "Island");
        t.Activate(overlord, "{3}: Gain control", TestGame.Pick(muscle));
        Assert.Equal(t.A, t.ControllerOf(muscle));
        Assert.Equal(0, muscle.ControlUntilTurn);
        Assert.Null(muscle.ControlUntilGone);
    }

    [Fact]
    public void Sliversmith_MakesAMetallicSliver()
    {
        var t = new TestGame(["Sliversmith", "Grizzly Bears"]);
        var smith = t.Play(t.A, "Sliversmith");
        t.Lands(t.A, "Plains");
        var bears = t.ToHand(t.A, "Grizzly Bears");
        t.Activate(smith, "{1}, {T}, Discard", TestGame.Pick(bears));
        var token = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal("Metallic Sliver", token.Id.Name);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
    }

    [Fact]
    public void MosswortBridge_NeedsTotalPowerTen()
    {
        var t = new TestGame(["Mosswort Bridge", "Sliver Legion", "Hill Giant"]);
        var bridge = t.Play(t.A, "Mosswort Bridge");
        Assert.True(bridge.Tapped);
        var top = t.A.Library[0];
        t.Resolve(bridge, TestGame.Pick(top));
        Assert.Equal(top.CardId, bridge.HideawayCardId);
        t.UntapAll();
        t.Lands(t.A, "Forest");
        t.Play(t.A, "Sliver Legion"); // 7
        Assert.Throws<GameRuleException>(() => t.Activate(bridge, "{G}, {T}"));
        t.Play(t.A, "Hill Giant"); // 10
        t.Activate(bridge, "{G}, {T}");
        Assert.NotEqual(Zone.Exile, t.ZoneOf(top));
    }

    // ---- The same "have "{T}: Add ..."" on other decks' cards ----

    [Fact]
    public void MirarisWake_EachLandMakesOneMore()
    {
        var t = new TestGame(["Mirari's Wake", "Grizzly Bears"]);
        t.Lands(t.A, "Forest");
        Assert.Equal(1, ManaPayment.Amount(ManaPayment.Sources(t.G, t.A)));
        t.Play(t.A, "Mirari's Wake");
        Assert.Equal(2, ManaPayment.Amount(ManaPayment.Sources(t.G, t.A)));
        // {1}{G} from one Forest.
        t.Cast(t.A, "Grizzly Bears");
        Assert.Equal(Zone.Battlefield, t.ZoneOf(t.Card(t.A, "Grizzly Bears")));
    }

    [Fact]
    public void KarametrasFavor_TheEnchantedCreatureTapsForAnyColor()
    {
        var t = new TestGame(["Karametra's Favor", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var favor = t.Play(t.A, "Karametra's Favor");
        t.Resolve(t.G.Pending.Single(p => p.SourceCardId == favor.CardId && p.Of.Choices.Length > 0), TestGame.Pick(bears));
        Assert.Equal("*", Makes(t, bears));
        Assert.Equal("", Makes(t, favor));
    }

    [Fact]
    public void Rishkar_CreaturesWithCountersTapForGreen()
    {
        var t = new TestGame(["Rishkar, Peema Renegade", "Grizzly Bears", "Hill Giant"]);
        var rishkar = t.Play(t.A, "Rishkar, Peema Renegade");
        t.Resolve(rishkar, TestGame.Pick(t.Play(t.A, "Grizzly Bears")));
        var bears = t.A.Battlefield.Single(c => c.Id.Name == "Grizzly Bears");
        var giant = t.Play(t.A, "Hill Giant");
        Assert.Equal("G", Makes(t, bears));
        Assert.Equal("", Makes(t, giant));
    }

    [Fact]
    public void ChromaticLantern_ItselfAndEveryLandTapForAnyColor()
    {
        var t = new TestGame(["Chromatic Lantern"]);
        var lantern = t.Play(t.A, "Chromatic Lantern");
        t.Lands(t.A, "Forest");
        Assert.Equal("*", Makes(t, lantern));
        Assert.Equal("*", Makes(t, t.A.Battlefield.Single(c => c.Id.Name == "Forest")));
    }

    [Fact]
    public void CitanulHierophants_YourCreaturesTapForGreen()
    {
        var t = new TestGame(["Citanul Hierophants", "Grizzly Bears"], ["Hill Giant"]);
        var druids = t.Play(t.A, "Citanul Hierophants");
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        Assert.Equal("G", Makes(t, druids));
        Assert.Equal("G", Makes(t, bears));
        Assert.Equal("", Makes(t, giant));
    }

    [Fact]
    public void TalismanOfUnity_ColoredManaCostsALife()
    {
        var t = new TestGame(["Talisman of Unity", "Grizzly Bears"]);
        t.Play(t.A, "Talisman of Unity");
        t.Lands(t.A, "Mountain");
        t.Cast(t.A, "Grizzly Bears");
        Assert.Equal(19, t.A.Life);
    }
}
