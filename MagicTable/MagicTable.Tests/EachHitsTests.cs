namespace MagicTable.Tests;

/// <summary>"Each creature ... you control deals damage equal to its power to that permanent" (<see cref="EachHitsEffect"/>), and
/// base power and toughness for good: The Bears of Littjara.</summary>
public class EachHitsTests
{
    private const string Bears = "The Bears of Littjara";

    private static void EndTurn(TestGame t) => t.Do(t.G.ActiveSeat, new NextTurnAction());

    /// <summary>The Saga with chapter <paramref name="n"/> waiting (and nothing of the ones before).</summary>
    private static GameCard Chapter(TestGame t, int n)
    {
        var saga = t.Play(t.A, Bears);
        t.G.Pending.Clear();
        saga.Counters["lore"] = n - 1;
        Rules.AddLore(t.G, saga, t.A);
        return saga;
    }

    [Fact]
    public void Bears_AllChaptersAreSupported()
    {
        var t = new TestGame([Bears]);
        var chapters = Rules.Abilities(t.Card(t.A, Bears));
        Assert.Equal(3, chapters.Length);
        Assert.All(chapters, a => Assert.True(a.Supported));
        Assert.DoesNotContain(chapters.SelectMany(a => a.Effects), e => e is ByHandEffect);
    }

    [Fact]
    public void ChapterTwo_ShapeshiftersAre44_ForGood()
    {
        var t = new TestGame([Bears, "Woodland Changeling", "Amoeboid Changeling", "Fire-Belly Changeling", "Grizzly Bears"], ["Woodland Changeling"]);
        var woodland = t.Play(t.A, "Woodland Changeling");
        var amoeboid = t.Play(t.A, "Amoeboid Changeling");
        var notPicked = t.Play(t.A, "Fire-Belly Changeling");
        var bear = t.Play(t.A, "Grizzly Bears");
        var theirs = t.Play(t.B, "Woodland Changeling");
        woodland.Counters["+1/+1"] = 1;
        var saga = Chapter(t, 2);
        var spec = Assert.Single(t.PendingFrom(saga).Of.Choices);
        Assert.Equal(0, spec.Min);
        var legal = Rules.Options(t.G, t.A.Seat, spec, saga).Select(o => o.Id).ToList();
        Assert.Contains(woodland.CardId, legal);
        Assert.DoesNotContain(bear.CardId, legal);
        Assert.DoesNotContain(theirs.CardId, legal);

        t.Resolve(saga, TestGame.Pick(woodland, amoeboid));
        Assert.Equal((5, 5), (t.Power(woodland), t.Toughness(woodland)));
        Assert.Equal((4, 4), (t.Power(amoeboid), t.Toughness(amoeboid)));
        Assert.Equal(1, t.Power(notPicked));
        EndTurn(t);
        EndTurn(t);
        Assert.Equal((5, 5), (t.Power(woodland), t.Toughness(woodland)));

        // It is another card once it has left.
        t.MoveTo(t.A, woodland, Zone.Hand);
        t.Play(t.A, woodland);
        Assert.Equal(2, t.Power(woodland));
    }

    [Fact]
    public void BaseForGood_ANewerEffectUntilEndOfTurn_CountsOnlyForNow()
    {
        var t = new TestGame([Bears, "Woodland Changeling", "Turn to Frog"]);
        var woodland = t.Play(t.A, "Woodland Changeling");
        t.Resolve(Chapter(t, 2), TestGame.Pick(woodland));
        t.Resolve(t.CastSpell(t.A, "Turn to Frog"), TestGame.Pick(woodland));
        Assert.Equal((1, 1), (t.Power(woodland), t.Toughness(woodland)));
        EndTurn(t);
        Assert.Equal((4, 4), (t.Power(woodland), t.Toughness(woodland)));
    }

    [Fact]
    public void BaseForGood_EndsAnOlderEffectUntilEndOfTurn()
    {
        var t = new TestGame([Bears, "Woodland Changeling"]);
        var woodland = t.Play(t.A, "Woodland Changeling");
        new BasePtEffect(new CardRef(0), 1, 1).Apply(new EffectContext { G = t.G, Seat = t.A.Seat, Source = woodland, Answers = [TestGame.Pick(woodland)] });
        Assert.Equal(1, t.Power(woodland));
        t.Resolve(Chapter(t, 2), TestGame.Pick(woodland));
        Assert.Equal((4, 4), (t.Power(woodland), t.Toughness(woodland)));
    }

    [Fact]
    public void BaseForGood_UnderANewerAura_IsBackOnceThatLeaves()
    {
        var t = new TestGame([Bears, "Woodland Changeling", "Lignify"]);
        var woodland = t.Play(t.A, "Woodland Changeling");
        t.Resolve(Chapter(t, 2), TestGame.Pick(woodland));
        var lignify = t.Play(t.A, "Lignify");
        t.Do(t.A.Seat, new AttachAction(lignify.CardId, woodland.CardId));
        Assert.Equal((0, 4), (t.Power(woodland), t.Toughness(woodland)));
        t.MoveTo(t.A, lignify, Zone.Graveyard);
        t.Do(t.A.Seat, new CounterAction(woodland.CardId, "+1/+1", 1));
        Assert.Equal((5, 5), (t.Power(woodland), t.Toughness(woodland)));
    }

    [Fact]
    public void ChapterThree_EachWithPowerFour_HitsTheCreature()
    {
        var t = new TestGame([Bears, "Serra Angel", "Hill Giant", "Grizzly Bears", "Giant Growth"], ["Serra Angel", "Hill Giant"]);
        t.Play(t.A, "Serra Angel"); // 4
        var giant = t.Play(t.A, "Hill Giant"); // 3
        var bear = t.Play(t.A, "Grizzly Bears"); // 2, 5 for now
        t.Play(t.B, "Serra Angel");
        var target = t.Play(t.B, "Hill Giant");
        target.Counters["+1/+1"] = 20;
        t.Resolve(t.CastSpell(t.A, "Giant Growth"), TestGame.Pick(bear));
        t.Resolve(Chapter(t, 3), TestGame.Pick(target));
        Assert.Equal(23 - 4 - 5, t.Toughness(target)); // not Hill Giant, not their Angel
        Assert.Equal(3, t.Toughness(giant)); // nothing hits back
    }

    [Fact]
    public void ChapterThree_Kills_AndMayHitOneOfTheHitters()
    {
        var t = new TestGame([Bears, "Serra Angel"]);
        var angel = t.Play(t.A, "Serra Angel");
        var saga = Chapter(t, 3);
        t.Resolve(saga, TestGame.Pick(angel)); // 4 damage to itself
        Assert.Equal(Zone.Graveyard, t.ZoneOf(angel));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(saga)); // the last chapter
    }

    [Fact]
    public void ChapterThree_Planeswalker_LosesLoyalty_AndNoTargetIsFine()
    {
        var t = new TestGame([Bears, "Serra Angel"], ["Liliana, Dreadhorde General"]);
        var angel = t.Play(t.A, "Serra Angel");
        var walker = t.Play(t.B, "Liliana, Dreadhorde General");
        var before = walker.Counters["loyalty"];
        t.Resolve(Chapter(t, 3), TestGame.Pick(walker));
        Assert.Equal(before - 4, walker.Counters["loyalty"]);

        t = new TestGame([Bears, "Serra Angel"]);
        angel = t.Play(t.A, "Serra Angel");
        t.Resolve(Chapter(t, 3), []);
        Assert.Equal(4, t.Toughness(angel));
    }

    [Fact]
    public void MoonlightHunt_OnlyWolvesAndWerewolves()
    {
        var t = new TestGame(["Moonlight Hunt", "Woodland Changeling", "Serra Angel"], ["Serra Angel"]);
        t.Play(t.A, "Woodland Changeling"); // every type, so a Wolf
        t.Play(t.A, "Serra Angel");
        var target = t.Play(t.B, "Serra Angel");
        var hunt = t.CastSpell(t.A, "Moonlight Hunt");
        Assert.True(t.PendingFrom(hunt).Of.Supported);
        t.Resolve(hunt, TestGame.Pick(target));
        Assert.Equal(2, t.Toughness(target));
    }

    [Fact]
    public void BartzAndBoko_EachOtherBird()
    {
        var t = new TestGame(["Bartz and Boko", "Woodland Changeling", "Hill Giant"], ["Serra Angel"]);
        t.Play(t.A, "Woodland Changeling");
        t.Play(t.A, "Hill Giant");
        var target = t.Play(t.B, "Serra Angel");
        var bartz = t.Play(t.A, "Bartz and Boko"); // a Bird, but not another one
        t.Resolve(bartz, TestGame.Pick(target));
        Assert.Equal(2, t.Toughness(target));
    }

    [Fact]
    public void SarkhanTheMad_DragonsHitAPlayer()
    {
        var t = new TestGame(["Sarkhan the Mad", "Woodland Changeling", "Hill Giant"]);
        t.Play(t.A, "Woodland Changeling");
        t.Play(t.A, "Hill Giant");
        var sarkhan = t.Play(t.A, "Sarkhan the Mad");
        var life = t.B.Life;
        t.Activate(sarkhan, "[−4]", TestGame.PlayerChoice(t.B));
        Assert.Equal(life - 2, t.B.Life);
    }

    [Fact]
    public void SignatureSlam_ModifiedCreaturesHitTheSecondTarget()
    {
        var t = new TestGame(["Signature Slam", "Grizzly Bears", "Hill Giant"], ["Serra Angel"]);
        var bear = t.Play(t.A, "Grizzly Bears");
        t.Play(t.A, "Hill Giant");
        var target = t.Play(t.B, "Serra Angel");
        t.Resolve(t.CastSpell(t.A, "Signature Slam"), TestGame.Pick(bear), TestGame.Pick(target));
        Assert.Equal(3, t.Power(bear));
        Assert.Equal(1, t.Toughness(target));
    }

    [Theory]
    [InlineData("Each Wolf tapped this way deals damage equal to its power to target creature.")]
    [InlineData("Target creature has base power and toughness 0/2 until your next turn.")]
    public void NotRead(string text)
    {
        var info = Parser.Parse("Test Card", "Sorcery", text);
        Assert.DoesNotContain(info.Abilities.SelectMany(a => a.Effects), e => e is EachHitsEffect or BasePtEffect);
    }
}
