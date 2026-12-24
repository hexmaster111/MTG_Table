namespace MagicTable.Tests;

/// <summary>Spells from the Commander precons that each do something of their own.</summary>
public class OneOffSpellTests
{
    /// <summary>Cast the quick way with X (no mana paid): it waits to resolve.</summary>
    private static GameCard CastX(TestGame t, GamePlayer p, string name, int x)
    {
        var c = t.Unused(p, name);
        t.MoveTo(p, c, Zone.Graveyard);
        Rules.SpellCast(t.G, p.Seat, c, x);
        return c;
    }

    private static void OnTop(GamePlayer p, params GameCard[] cards)
    {
        foreach (var c in cards.Reverse())
        {
            p.Library.Remove(c);
            p.Library.Insert(0, c);
        }
    }

    [Fact]
    public void AetherSnap_RemovesCountersAndExilesTokens()
    {
        var t = new TestGame(["Aether Snap", "Grizzly Bears", "Brass's Bounty"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        bears.Counters["+1/+1"] = 2;
        t.Lands(t.A, "Forest");
        t.Resolve(t.CastSpell(t.A, "Brass's Bounty"));
        Assert.Equal(1, t.Tokens(t.A));
        t.Resolve(t.CastSpell(t.A, "Aether Snap"));
        Assert.Empty(bears.Counters);
        Assert.Equal(0, t.Tokens(t.A));
    }

    [Fact]
    public void AllIsDust_OnlyColoredPermanents()
    {
        var t = new TestGame(["All Is Dust", "Grizzly Bears", "Sol Ring"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var ring = t.Play(t.A, "Sol Ring");
        t.Resolve(t.CastSpell(t.A, "All Is Dust"));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(ring));
    }

    [Fact]
    public void BrassBounty_ATreasureForEachLand()
    {
        var t = new TestGame(["Brass's Bounty"]);
        t.Lands(t.A, "Forest", "Forest", "Mountain");
        t.Resolve(t.CastSpell(t.A, "Brass's Bounty"));
        Assert.Equal(3, t.Tokens(t.A));
    }

    [Fact]
    public void ConsignToDust_AnyNumberOfTargets()
    {
        var t = new TestGame(["Consign to Dust"], ["Sol Ring", "Darksteel Ingot"]);
        var ring = t.Play(t.B, "Sol Ring");
        var ingot = t.Play(t.B, "Darksteel Ingot");
        var spell = t.CastSpell(t.A, "Consign to Dust");
        var ids = Rules.Options(t.G, t.A.Seat, t.PendingFrom(spell).Of.Choices[0], spell).Select(o => o.Id).ToList();
        Assert.Contains(ring.CardId, ids);
        Assert.Contains(ingot.CardId, ids);
        t.Resolve(spell, TestGame.Pick(ring, ingot));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(ring));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(ingot)); // indestructible
    }

    [Fact]
    public void CurseOfTheSwine_ABoarForEachCreatureExiled()
    {
        var t = new TestGame(["Curse of the Swine"], ["Grizzly Bears", "Hill Giant"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(CastX(t, t.A, "Curse of the Swine", 2), TestGame.Pick(bears, giant));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
        Assert.Equal(Zone.Exile, t.ZoneOf(giant));
        Assert.Equal(2, t.Tokens(t.B));
        Assert.Equal(0, t.Tokens(t.A));
    }

    [Fact]
    public void CurseOfTheSwine_NoMoreThanX()
    {
        var t = new TestGame(["Curse of the Swine"], ["Grizzly Bears", "Hill Giant"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        var spell = CastX(t, t.A, "Curse of the Swine", 1);
        Assert.Throws<GameRuleException>(() => t.Resolve(spell, TestGame.Pick(bears, giant)));
    }

    [Fact]
    public void DistortingWake_BouncesXPermanents()
    {
        var t = new TestGame(["Distorting Wake"], ["Grizzly Bears", "Sol Ring"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var ring = t.Play(t.B, "Sol Ring");
        t.Resolve(CastX(t, t.A, "Distorting Wake", 2), TestGame.Pick(bears, ring));
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));
        Assert.Equal(Zone.Hand, t.ZoneOf(ring));
    }

    [Fact]
    public void EntreatTheDead_ReturnsXCreatures()
    {
        var t = new TestGame(["Entreat the Dead", "Grizzly Bears", "Hill Giant"]);
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var giant = t.ToGraveyard(t.A, "Hill Giant");
        t.Resolve(CastX(t, t.A, "Entreat the Dead", 2), TestGame.Pick(bears, giant));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(giant));
    }

    [Fact]
    public void FallOfTheHammer_OneSided()
    {
        var t = new TestGame(["Fall of the Hammer", "Hill Giant"], ["Grizzly Bears"]);
        var giant = t.Play(t.A, "Hill Giant");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Fall of the Hammer"), TestGame.Pick(giant), TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(3, t.Toughness(giant));
    }

    [Fact]
    public void GoldenRatio_DrawsForEachDifferentPower()
    {
        var t = new TestGame(["Golden Ratio", "Grizzly Bears", "Grizzly Bears", "Hill Giant"]);
        t.Play(t.A, "Grizzly Bears");
        t.Play(t.A, "Grizzly Bears");
        t.Play(t.A, "Hill Giant");
        var hand = t.A.Hand.Count;
        t.Resolve(t.CastSpell(t.A, "Golden Ratio"));
        Assert.Equal(hand + 2, t.A.Hand.Count);
    }

    [Fact]
    public void GrappleWithThePast_MillsThenMayReturn()
    {
        var t = new TestGame(["Grapple with the Past", "Grizzly Bears"]);
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var spell = t.CastSpell(t.A, "Grapple with the Past");
        var library = t.A.Library.Count;
        t.Resolve(spell, TestGame.Pick(bears));
        Assert.Equal(library - 3, t.A.Library.Count);
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));

        var t2 = new TestGame(["Grapple with the Past"]);
        t2.Resolve(t2.CastSpell(t2.A, "Grapple with the Past"), []); // returning one is optional
        Assert.Equal(3, t2.A.Graveyard.Count(c => c.Id.Name != "Grapple with the Past"));
    }

    [Fact]
    public void Insurrection_TakesAndUntapsEveryCreature()
    {
        var t = new TestGame(["Insurrection"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        bears.Tapped = true;
        t.Resolve(t.CastSpell(t.A, "Insurrection"));
        Assert.Same(t.A, t.ControllerOf(bears));
        Assert.False(bears.Tapped);
        Assert.True(Rules.HasKeyword(t.G, bears, "haste"));
    }

    [Fact]
    public void Mulch_LandsToHandRestToGraveyard()
    {
        var t = new TestGame(["Mulch", "Grizzly Bears", "Hill Giant"]);
        var bears = t.Unused(t.A, "Grizzly Bears");
        var giant = t.Unused(t.A, "Hill Giant");
        var forest = t.Unused(t.A, "Forest");
        var swamp = t.Unused(t.A, "Swamp");
        OnTop(t.A, bears, forest, giant, swamp);
        t.Resolve(t.CastSpell(t.A, "Mulch"));
        Assert.Equal(Zone.Hand, t.ZoneOf(forest));
        Assert.Equal(Zone.Hand, t.ZoneOf(swamp));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
    }

    [Fact]
    public void Mutilate_MinusOneForEachSwamp()
    {
        var t = new TestGame(["Mutilate"], ["Grizzly Bears", "Hill Giant"]);
        t.Lands(t.A, "Swamp", "Swamp");
        var bears = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Mutilate"));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(1, t.Toughness(giant));
    }

    [Fact]
    public void RushOfKnowledge_DrawsTheGreatestManaValue()
    {
        var t = new TestGame(["Rush of Knowledge", "Hill Giant", "Grizzly Bears"]);
        t.Play(t.A, "Hill Giant");
        t.Play(t.A, "Grizzly Bears");
        var hand = t.A.Hand.Count;
        t.Resolve(t.CastSpell(t.A, "Rush of Knowledge"));
        Assert.Equal(hand + 4, t.A.Hand.Count);
    }

    [Fact]
    public void SoulsMajesty_DrawsItsPower()
    {
        var t = new TestGame(["Soul's Majesty", "Hill Giant"]);
        var giant = t.Play(t.A, "Hill Giant");
        var hand = t.A.Hand.Count;
        t.Resolve(t.CastSpell(t.A, "Soul's Majesty"), TestGame.Pick(giant));
        Assert.Equal(hand + 3, t.A.Hand.Count);
    }

    [Fact]
    public void SpoilsOfBlood_AHorrorAsBigAsTheDeathsThisTurn()
    {
        var t = new TestGame(["Spoils of Blood", "Grizzly Bears"], ["Hill Giant"]);
        t.MoveTo(t.A, t.Play(t.A, "Grizzly Bears"), Zone.Graveyard);
        t.MoveTo(t.B, t.Play(t.B, "Hill Giant"), Zone.Graveyard);
        t.Resolve(t.CastSpell(t.A, "Spoils of Blood"));
        var horror = t.A.Battlefield.Single(c => c.IsToken);
        Assert.Equal(2, t.Power(horror));
    }

    [Theory]
    [InlineData(TurnPhase.Main1, 17)]
    [InlineData(TurnPhase.Combat, 18)]
    public void SulfurousBlast_MoreDuringYourMainPhase(TurnPhase phase, int life)
    {
        var t = new TestGame(["Sulfurous Blast"]);
        t.G.Phase = phase;
        t.Resolve(t.CastSpell(t.A, "Sulfurous Blast"));
        Assert.Equal(life, t.B.Life);
    }

    [Fact]
    public void TellingTime_OneToHandOneOnTopOneOnTheBottom()
    {
        var t = new TestGame(["Telling Time", "Grizzly Bears", "Hill Giant", "Sol Ring"]);
        var (bears, giant, ring) = (t.Unused(t.A, "Grizzly Bears"), t.Unused(t.A, "Hill Giant"), t.Unused(t.A, "Sol Ring"));
        OnTop(t.A, bears, giant, ring);
        t.Resolve(t.CastSpell(t.A, "Telling Time"), TestGame.Pick(ring), TestGame.Pick(bears));
        Assert.Equal(Zone.Hand, t.ZoneOf(ring));
        Assert.Same(giant, t.A.Library.First());
        Assert.Same(bears, t.A.Library.Last());
    }

    [Fact]
    public void TurnToFrog_AOneOneFrogWithNoAbilities_UntilItLeaves()
    {
        var t = new TestGame(["Turn to Frog"], ["Hill Giant", "Paladin en-Vec"]);
        var paladin = t.Play(t.B, "Paladin en-Vec");
        t.Resolve(t.CastSpell(t.A, "Turn to Frog"), TestGame.Pick(paladin));
        Assert.Equal(1, t.Power(paladin));
        Assert.Equal(1, t.Toughness(paladin));
        Assert.False(Rules.HasKeyword(t.G, paladin, "first"));
        Assert.Empty(Rules.Protections(t.G, paladin));
        Assert.Contains("Frog", paladin.Type);
        t.MoveTo(t.B, paladin, Zone.Hand);
        Assert.Contains("Knight", paladin.Type);
        Assert.Contains("first", paladin.Info.Keywords);
    }

    [Fact]
    public void PolymorphistsJest_EveryCreatureThePlayerControls()
    {
        var t = new TestGame(["Polymorphist's Jest"], ["Hill Giant", "Grizzly Bears"]);
        var giant = t.Play(t.B, "Hill Giant");
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Resolve(t.CastSpell(t.A, "Polymorphist's Jest"), TestGame.PlayerChoice(t.B));
        Assert.Equal(1, t.Power(giant));
        Assert.Equal(1, t.Power(bears));
    }

    [Fact]
    public void UrzasRuinousBlast_SparesLegendsAndLands()
    {
        var t = new TestGame(["Urza's Ruinous Blast", "Grizzly Bears", "Emmara, Soul of the Accord"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var emmara = t.Play(t.A, "Emmara, Soul of the Accord");
        t.Lands(t.A, "Forest");
        t.Resolve(t.CastSpell(t.A, "Urza's Ruinous Blast"));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(emmara));
        Assert.Single(t.A.Battlefield, c => c.Id.Name == "Forest");
    }

    [Fact]
    public void WakeTheDead_BackUntilTheNextEndStep()
    {
        var t = new TestGame(["Wake the Dead", "Grizzly Bears"]);
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var delayed = t.G.Delayed.Count;
        t.Resolve(CastX(t, t.A, "Wake the Dead", 1), TestGame.Pick(bears));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(bears));
        Assert.Equal(delayed + 1, t.G.Delayed.Count);
    }

    [Fact]
    public void CauldronDance_OneBackToHandAndOneSacrificedAtTheNextEndStep()
    {
        var t = new TestGame(["Cauldron Dance", "Grizzly Bears", "Hill Giant"]);
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var giant = t.ToHand(t.A, "Hill Giant");
        t.TurnOf(t.A.Seat);
        t.G.Phase = TurnPhase.Combat;
        var dance = t.CastSpell(t.A, "Cauldron Dance");
        Assert.True(t.PendingFrom(dance).Of.Supported);
        t.Resolve(dance, TestGame.Pick(bears), TestGame.Pick(giant));
        foreach (var c in new[] { bears, giant })
        {
            Assert.Equal(Zone.Battlefield, t.ZoneOf(c));
            Assert.Contains("haste", c.TempKeywords);
        }

        Rules.ToPhase(t.G, TurnPhase.End);
        foreach (var p in t.G.Pending.ToList()) t.Resolve(p);
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
    }

    [Fact]
    public void CauldronDance_NothingFromHand_AndADeadCreatureStaysDead()
    {
        var t = new TestGame(["Cauldron Dance", "Grizzly Bears", "Hill Giant"]);
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        var giant = t.ToHand(t.A, "Hill Giant");
        var delayed = t.G.Delayed.Count;
        t.Resolve(t.CastSpell(t.A, "Cauldron Dance"), TestGame.Pick(bears), TestGame.Pick());
        Assert.Equal(Zone.Hand, t.ZoneOf(giant));
        Assert.Equal(delayed + 1, t.G.Delayed.Count); // only the return
        t.Do(t.A.Seat, new MoveAction(bears.CardId, Zone.Graveyard));

        Rules.ToPhase(t.G, TurnPhase.End);
        foreach (var p in t.G.Pending.ToList()) t.Resolve(p);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
    }

    [Fact]
    public void SurpriseDeployment_BackToHandAtTheNextEndStep()
    {
        var t = new TestGame(["Surprise Deployment", "Hill Giant"]);
        var giant = t.ToHand(t.A, "Hill Giant");
        var spell = t.CastSpell(t.A, "Surprise Deployment");
        Assert.True(t.PendingFrom(spell).Of.Supported);
        t.Resolve(spell, TestGame.Pick(giant));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(giant));
        Rules.ToPhase(t.G, TurnPhase.End);
        t.Resolve(t.G.Pending.Last());
        Assert.Equal(Zone.Hand, t.ZoneOf(giant));
    }

    [Fact]
    public void HarvestSeason_SearchesABasicForEachTappedCreatureYouControl()
    {
        var t = new TestGame(["Harvest Season", "Grizzly Bears", "Llanowar Elves", "Garza's Assassin"], ["Grizzly Bears"]);
        t.Play(t.A, "Grizzly Bears").Tapped = true;
        t.Play(t.A, "Llanowar Elves").Tapped = true;
        t.Play(t.A, "Garza's Assassin"); // untapped: not counted
        t.Play(t.B, "Grizzly Bears").Tapped = true; // not yours
        t.Lands(t.A, "Forest");
        t.A.Battlefield.Single(c => c.IsLand).Tapped = true; // not a creature
        var spell = t.CastSpell(t.A, "Harvest Season");
        Assert.True(t.PendingFrom(spell).Of.Supported);
        var basics = t.A.Library.Where(c => c.IsLand).Take(3).ToArray();
        Assert.Throws<GameRuleException>(() => t.Resolve(spell, TestGame.Pick(basics)));
        t.Resolve(spell, TestGame.Pick(basics[..2]));
        Assert.All(basics[..2], c => Assert.Equal(Zone.Battlefield, t.ZoneOf(c)));
        Assert.All(basics[..2], c => Assert.True(c.Tapped));
        Assert.Equal(Zone.Library, t.ZoneOf(basics[2]));
    }

    [Fact]
    public void HarvestSeason_FindsNothingWithoutTappedCreatures()
    {
        var t = new TestGame(["Harvest Season", "Grizzly Bears"]);
        t.Play(t.A, "Grizzly Bears");
        var spell = t.CastSpell(t.A, "Harvest Season");
        var basic = t.A.Library.First(c => c.IsLand);
        Assert.Throws<GameRuleException>(() => t.Resolve(spell, TestGame.Pick(basic)));
    }

    [Fact]
    public void BoundlessRealms_DoublesYourLands()
    {
        var t = new TestGame(["Boundless Realms"]);
        t.Lands(t.A, "Forest", "Forest");
        var spell = t.CastSpell(t.A, "Boundless Realms");
        Assert.True(t.PendingFrom(spell).Of.Supported);
        var basics = t.A.Library.Where(c => c.IsLand).Take(3).ToArray();
        Assert.Throws<GameRuleException>(() => t.Resolve(spell, TestGame.Pick(basics)));
        t.Resolve(spell, TestGame.Pick(basics[..2]));
        Assert.All(basics[..2], c => Assert.True(c.Tapped));
        Assert.Equal(4, t.A.Battlefield.Count(c => c.IsLand));
    }
}
