namespace MagicTable.Tests;

/// <summary>Numbers on the table and what's allowed: P/T bonuses, keywords given, can't block, control, cost.</summary>
public class StaticAbilityTests
{
    [Fact]
    public void Werebear_GetsPlus3WithThreshold()
    {
        var t = new TestGame(["Werebear"]);
        var bear = t.Play(t.A, "Werebear");
        Assert.Equal(1, t.Power(bear));
        foreach (var c in t.A.Library.Take(7).ToList()) t.MoveTo(t.A, c, Zone.Graveyard);
        Assert.Equal(4, t.Power(bear));
        Assert.Equal(4, t.Toughness(bear));
    }

    [Fact]
    public void EmpyrialArmor_PlusOneForEachCardInHand()
    {
        var t = new TestGame(["Empyrial Armor", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var armor = t.Play(t.A, "Empyrial Armor");
        t.G.Pending.Clear();
        t.Do(1, new AttachAction(armor.CardId, bears.CardId));
        foreach (var c in t.A.Library.Take(3).ToList()) t.MoveTo(t.A, c, Zone.Hand);
        Assert.Equal(5, t.Power(bears));
        Assert.Equal(5, t.Toughness(bears));
    }

    [Fact]
    public void ThunderfootBaloth_NoBonusWithoutYourCommander()
    {
        var t = new TestGame(["Thunderfoot Baloth", "Grizzly Bears"]);
        var baloth = t.Play(t.A, "Thunderfoot Baloth");
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.Equal(5, t.Power(baloth));
        Assert.Equal(2, t.Power(bears));
        Assert.False(Rules.HasKeyword(t.G, bears, "trample"));
    }

    [Fact]
    public void JungleLion_CantBlock()
    {
        var t = new TestGame(["Jungle Lion"], ["Grizzly Bears"]);
        var lion = t.Play(t.A, "Jungle Lion");
        var bears = t.Play(t.B, "Grizzly Bears");
        Assert.NotNull(Rules.CantBlock(t.G, bears, lion, t.A));
    }

    [Fact]
    public void FaithsFetters_CantBlock_AndNoActivatedAbilities()
    {
        var t = new TestGame(["Faith's Fetters", "Grizzly Bears"], ["Merfolk Looter"]);
        var looter = t.Play(t.B, "Merfolk Looter");
        var fetters = t.Play(t.A, "Faith's Fetters");
        t.G.Pending.Clear();
        t.Do(1, new AttachAction(fetters.CardId, looter.CardId));
        var bears = t.Play(t.A, "Grizzly Bears");

        Assert.NotNull(Rules.CantBlock(t.G, bears, looter, t.B));
        Assert.Throws<GameRuleException>(() => t.Activate(looter, "{T}"));
    }

    [Fact]
    public void Anger_GivesHasteFromTheGraveyard_WithAMountain()
    {
        var t = new TestGame(["Anger", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var anger = t.ToGraveyard(t.A, "Anger");
        Assert.False(Rules.HasKeyword(t.G, bears, "haste"));

        t.Lands(t.A, "Mountain");
        Assert.True(Rules.HasKeyword(t.G, bears, "haste"));

        t.Play(t.A, anger);
        Assert.False(Rules.HasKeyword(t.G, bears, "haste"), "only from the graveyard");
    }

    [Fact]
    public void Brawn_GivesTrampleFromTheGraveyard_WithAForest()
    {
        var t = new TestGame(["Brawn", "Grizzly Bears"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.ToGraveyard(t.A, "Brawn");
        t.Lands(t.A, "Forest");
        Assert.True(Rules.HasKeyword(t.G, bears, "trample"));
    }

    [Fact]
    public void ConcordantCrossroads_EveryonesCreaturesHaveHaste()
    {
        var t = new TestGame(["Concordant Crossroads"], ["Grizzly Bears"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        t.Play(t.A, "Concordant Crossroads");
        Assert.True(Rules.HasKeyword(t.G, bears, "haste"));
    }

    [Fact]
    public void ChampionOfLambholt_SmallerCreaturesCantBlock()
    {
        var t = new TestGame(["Champion of Lambholt", "Grizzly Bears"], ["Hill Giant", "Serra Angel"]);
        var champion = t.Play(t.A, "Champion of Lambholt");
        champion.Counters["+1/+1"] = 3; // a 4/4
        var bears = t.Play(t.A, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        var angel = t.Play(t.B, "Serra Angel");

        Assert.NotNull(Rules.CantBlock(t.G, bears, giant, t.B));
        Assert.Null(Rules.CantBlock(t.G, bears, angel, t.B));
    }

    [Fact]
    public void Confiscate_TakesControl_UntilItLeaves()
    {
        var t = new TestGame(["Confiscate"], ["Serra Angel"]);
        var angel = t.Play(t.B, "Serra Angel");
        var confiscate = t.Play(t.A, "Confiscate");
        t.G.Pending.Clear();
        t.Do(1, new AttachAction(confiscate.CardId, angel.CardId));
        Assert.Same(t.A, t.ControllerOf(angel));

        t.MoveTo(t.A, confiscate, Zone.Graveyard);
        Assert.Same(t.B, t.ControllerOf(angel));
    }

    [Fact]
    public void AvatarOfWoe_CostsSixLess_WithTenCreatureCardsInAllGraveyards()
    {
        string[] creatures = ["Grizzly Bears", "Hill Giant", "Serra Angel", "Llanowar Elves", "Jungle Lion"];
        var t = new TestGame(["Avatar of Woe", .. creatures], creatures);
        var avatar = t.Card(t.A, "Avatar of Woe");
        foreach (var c in creatures) t.ToGraveyard(t.A, c);
        foreach (var c in creatures.Take(4)) t.ToGraveyard(t.B, c);
        Assert.Equal(0, Rules.CostReduction(t.G, t.A, avatar));

        t.ToGraveyard(t.B, "Jungle Lion");
        Assert.Equal(6, Rules.CostReduction(t.G, t.A, avatar));
    }

    [Fact]
    public void PhantomCentaur_PreventsDamage_LosingACounter()
    {
        var t = new TestGame(["Phantom Centaur"], ["Shock"]);
        var centaur = t.Play(t.A, "Phantom Centaur");
        Assert.Equal(3, centaur.Counters["+1/+1"]);
        t.Resolve(t.CastSpell(t.B, "Shock"), TestGame.Pick(centaur));
        Assert.Equal(2, centaur.Counters["+1/+1"]);
        Assert.DoesNotContain(centaur.Boosts, b => b.Damage);
    }

    [Fact]
    public void GolgariGraveTroll_EntersWithACounterPerCreatureCardInYourGraveyard()
    {
        var t = new TestGame(["Golgari Grave-Troll", "Grizzly Bears", "Hill Giant", "Terror"]);
        t.ToGraveyard(t.A, "Grizzly Bears");
        t.ToGraveyard(t.A, "Hill Giant");
        t.ToGraveyard(t.A, "Terror");
        var troll = t.Play(t.A, "Golgari Grave-Troll");
        Assert.Equal(2, troll.Counters["+1/+1"]);
    }

    [Fact]
    public void KeywordsOf_PrintedGainedAndGiven_EachOnce()
    {
        var t = new TestGame(["Serra Angel", "Muscle Sliver", "Winged Sliver", "Winged Sliver"]);
        var angel = t.Play(t.A, "Serra Angel");
        Assert.Equal(["flying", "vigilance"], Rules.KeywordsOf(t.G, angel).Order());

        var muscle = t.Play(t.A, "Muscle Sliver");
        Assert.Empty(Rules.KeywordsOf(t.G, muscle));
        t.Play(t.A, "Winged Sliver");
        t.Play(t.A, "Winged Sliver");
        Assert.Equal(["flying"], Rules.KeywordsOf(t.G, muscle));

        muscle.TempKeywords.Add("deathtouch");
        Assert.Equal(["deathtouch", "flying"], Rules.KeywordsOf(t.G, muscle).Order());

        muscle.FaceDown = true;
        Assert.Empty(Rules.KeywordsOf(t.G, muscle));
    }

    [Fact]
    public void DarksteelMutation_AnIndestructibleZeroOneInsectArtifact_WhileAttached()
    {
        var t = new TestGame(["Darksteel Mutation"], ["Paladin en-Vec"]);
        var paladin = t.Play(t.B, "Paladin en-Vec");
        var aura = t.Play(t.A, "Darksteel Mutation");
        Assert.All(Rules.Abilities(aura), a => Assert.True(a.Supported));
        aura.AttachedTo = paladin.CardId;
        Rules.RefreshGrants(t.G);
        Assert.Equal(0, t.Power(paladin));
        Assert.Equal(1, t.Toughness(paladin));
        Assert.Equal("Artifact Creature — Insect", paladin.Type);
        Assert.True(Rules.HasKeyword(t.G, paladin, "indestructible"));
        Assert.False(Rules.HasKeyword(t.G, paladin, "first"));
        Assert.Empty(Rules.Protections(t.G, paladin));
        Assert.Empty(Rules.Abilities(paladin));
        t.Do(1, new NextTurnAction());
        Assert.Equal("Artifact Creature — Insect", paladin.Type);
        t.MoveTo(t.A, aura, Zone.Graveyard);
        Assert.Contains("Knight", paladin.Type);
        Assert.True(Rules.HasKeyword(t.G, paladin, "first"));
        Assert.Equal(2, t.Power(paladin));
    }

    [Fact]
    public void LignifyAndKenrithsTransformation_KeepCardTypes_ReplaceCreatureTypesAndColor()
    {
        var t = new TestGame(["Lignify", "Kenrith's Transformation"], ["Paladin en-Vec", "Hill Giant"]);
        var paladin = t.Play(t.B, "Paladin en-Vec");
        var giant = t.Play(t.B, "Hill Giant");
        var lignify = t.Play(t.A, "Lignify");
        var elk = t.Play(t.A, "Kenrith's Transformation");
        lignify.AttachedTo = paladin.CardId;
        elk.AttachedTo = giant.CardId;
        Rules.RefreshGrants(t.G);
        Assert.Equal("Creature — Treefolk", paladin.Type);
        Assert.Equal(0, t.Power(paladin));
        Assert.Equal(4, t.Toughness(paladin));
        Assert.False(Rules.HasKeyword(t.G, paladin, "first"));
        Assert.Equal("Creature — Elk", giant.Type);
        Assert.Equal("G", giant.Info.Colors);
        Assert.Equal(3, t.Toughness(giant));
    }

    [Fact]
    public void CoatOfArms_CountsOtherCreaturesSharingAType_OnBothSides()
    {
        var t = new TestGame(["Coat of Arms", "Llanowar Elves", "Goblin Matron", "Grizzly Bears"], ["Elvish Mystic", "Woodland Changeling", "Hill Giant"]);
        var elves = t.Play(t.A, "Llanowar Elves"); // Elf Druid
        var mystic = t.Play(t.B, "Elvish Mystic"); // Elf Druid: two types in common still count once
        var bears = t.Play(t.A, "Grizzly Bears");
        var coat = t.Play(t.A, "Coat of Arms");
        Assert.Equal((2, 2), (t.Power(elves), t.Toughness(elves)));
        Assert.Equal((2, 2), (t.Power(mystic), t.Toughness(mystic)));
        Assert.Equal((2, 2), (t.Power(bears), t.Toughness(bears)));

        // A changeling shares a type with each of them.
        var changeling = t.Play(t.B, "Woodland Changeling");
        Assert.Equal(3, t.Power(elves));
        Assert.Equal(3, t.Power(bears));
        Assert.Equal((2 + 3, 2 + 3), (t.Power(changeling), t.Toughness(changeling)));

        // Not while it is face down: no creature types.
        changeling.FaceDown = true;
        Assert.Equal(2, t.Power(elves));
        Assert.Equal(2, t.Power(bears));
        changeling.FaceDown = false;

        t.MoveTo(t.B, mystic, Zone.Graveyard);
        Assert.Equal(2, t.Power(elves));
        t.MoveTo(t.A, coat, Zone.Graveyard);
        Assert.Equal(1, t.Power(elves));
        Assert.Equal(2, t.Power(changeling));
    }

    [Fact]
    public void CoatOfArms_CountsTokens()
    {
        var t = new TestGame(["Coat of Arms", "Goblin Wizardry", "Goblin Matron"]);
        t.Play(t.A, "Coat of Arms");
        var matron = t.Play(t.A, "Goblin Matron");
        t.Resolve(t.CastSpell(t.A, "Goblin Wizardry")); // two 1/1 Goblin Wizards
        Assert.Equal(1 + 2, t.Power(matron));
        Assert.All(t.A.Battlefield.Where(c => c.IsToken), c => Assert.Equal(1 + 2, t.Power(c)));
    }

    [Fact]
    public void AlphaStatus_And_StoneforgeMasterwork_BoostOnlyTheAttachedCreature()
    {
        var t = new TestGame(["Alpha Status", "Stoneforge Masterwork", "Llanowar Elves", "Woodland Changeling"], ["Elvish Mystic"]);
        var elves = t.Play(t.A, "Llanowar Elves");
        var changeling = t.Play(t.A, "Woodland Changeling");
        t.Play(t.B, "Elvish Mystic");
        var status = t.Play(t.A, "Alpha Status");
        var masterwork = t.Play(t.A, "Stoneforge Masterwork");
        status.AttachedTo = elves.CardId;
        Assert.Equal((1 + 4, 1 + 4), (t.Power(elves), t.Toughness(elves))); // +2/+2 for each, an opponent's too
        Assert.Equal(2, t.Power(changeling));
        status.AttachedTo = null;
        masterwork.AttachedTo = elves.CardId;
        Assert.Equal((1 + 1, 1 + 1), (t.Power(elves), t.Toughness(elves))); // only those you control
        Assert.Equal(2, t.Power(changeling));
    }
}
