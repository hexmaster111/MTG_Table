using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Prepare cards: while the creature is prepared its controller may cast a copy of its spell, which unprepares it.</summary>
public class PrepareTests
{
    private const string Eater = "Adventurous Eater // Have a Bite", Conflict = "Emeritus of Conflict // Lightning Bolt";

    /// <summary>Cast a copy of a prepared creature's spell; returns the spell waiting to resolve.</summary>
    private static PendingTrigger CastCopy(TestGame t, GameCard c, int x = 0)
    {
        t.Do(t.ControllerOf(c).Seat, new CastAction(c.CardId, X: x, Half: 1));
        return t.G.Pending.Last(p => p.Of.Kind == AbilityKind.Spell);
    }

    [Fact]
    public void ReadAsACreatureWithAPrepareSpell()
    {
        var info = TestGame.Info(Eater);
        Assert.Equal("Creature — Human Warlock", info.Type);
        Assert.Equal("Have a Bite", info.PrepareSpell);
        Assert.False(info.HasHalves);
        Assert.Equal(("Sorcery", "{B}", "B", 1.0), (info.Other!.Type, info.Other.ManaCost, info.Other.Colors, info.Other.ManaValue));
        Assert.All(info.Abilities.Concat(info.Other.Abilities), a => Assert.True(a.Supported));
    }

    [Fact]
    public void EntersPrepared_CastACopy_Unprepares()
    {
        var t = new TestGame([Eater]);
        t.AllLands(t.A);
        t.Cast(t.A, Eater);
        var eater = t.Card(t.A, Eater);
        Assert.True(eater.Prepared);
        t.UntapAll();
        var (hand, graveyard) = (t.A.Hand.Count, t.A.Graveyard.Count);
        var bite = CastCopy(t, eater);
        Assert.False(eater.Prepared);
        Assert.Equal("Have a Bite", bite.Name);
        Assert.Single(t.A.Battlefield, c => c.Tapped); // {B}
        t.Resolve(bite, TestGame.Pick(eater));
        Assert.Equal(1, eater.Counters["+1/+1"]);
        Assert.Equal(21, t.A.Life);
        // The copy was never a card in any zone.
        Assert.Equal((hand, graveyard, 0), (t.A.Hand.Count, t.A.Graveyard.Count, t.A.Exile.Count));
        Assert.Equal(Zone.Battlefield, t.ZoneOf(eater));
        Assert.Throws<GameRuleException>(() => CastCopy(t, eater));
    }

    [Fact]
    public void CastAtTheSpellsTiming_OnlyByItsController_AndForItsCost()
    {
        var t = new TestGame([Eater, Conflict]);
        var eater = t.Play(t.A, Eater);
        var emeritus = t.Play(t.A, Conflict);
        emeritus.Prepared = true;
        Assert.Throws<GameRuleException>(() => CastCopy(t, eater)); // no mana
        t.AllLands(t.A);
        Assert.Throws<GameRuleException>(() => t.Do(2, new CastAction(eater.CardId, Half: 1)));
        t.TurnOf(2);
        Assert.Throws<GameRuleException>(() => CastCopy(t, eater)); // a sorcery
        Assert.True(eater.Prepared);
        t.Resolve(CastCopy(t, emeritus), TestGame.PlayerChoice(t.B)); // an instant
        Assert.Equal(17, t.B.Life);
    }

    [Fact]
    public void FromTheHand_OnlyTheCreatureIsCast()
    {
        var t = new TestGame([Eater]);
        t.AllLands(t.A);
        Assert.Throws<GameRuleException>(() => t.Cast(t.A, Eater, half: 1));
    }

    [Fact]
    public void LeavingTheBattlefieldUnprepares_AndATokenCopyIsNotPreparedByCopying()
    {
        var t = new TestGame([Eater, Conflict]);
        var emeritus = t.Play(t.A, Conflict);
        emeritus.Prepared = true;
        t.Do(1, new CopyAction(emeritus.CardId));
        Assert.False(t.A.Battlefield.Single(c => c.IsToken).Prepared);
        // "Enters prepared" is for a token copy too.
        var eater = t.Play(t.A, Eater);
        eater.Prepared = false;
        t.Do(1, new CopyAction(eater.CardId));
        Assert.True(t.A.Battlefield.Last(c => c.IsToken).Prepared);
        t.MoveTo(t.A, emeritus, Zone.Hand);
        Assert.False(emeritus.Prepared);
    }

    [Fact]
    public void XSpell()
    {
        const string healer = "Infirmary Healer // Stream of Life";
        var t = new TestGame([healer]);
        t.AllLands(t.A);
        t.Resolve(CastCopy(t, t.Play(t.A, healer), x: 3), TestGame.PlayerChoice(t.A));
        Assert.Equal(23, t.A.Life);
        Assert.Equal(4, t.A.Battlefield.Count(c => c.Tapped));
    }

    [Fact]
    public void TheCopyIsASpellCast_AndCanBeCountered()
    {
        var t = new TestGame([Eater, "Monastery Swiftspear"], ["Counterspell"]);
        t.AllLands(t.A);
        var monk = t.Play(t.A, "Monastery Swiftspear");
        var eater = t.Play(t.A, Eater);
        var bite = CastCopy(t, eater);
        Assert.Equal(1, t.A.OtherSpellsThisTurn);
        t.Resolve(monk); // prowess
        Assert.Equal(2, t.Power(monk));
        t.CastSpell(t.B, "Counterspell");
        var log = t.Resolve(t.PendingFor(t.B), [bite.SourceCardId]);
        Assert.Contains("Have a Bite", log);
        Assert.Empty(t.G.Pending);
        Assert.False(eater.Prepared);
    }

    [Fact]
    public void Codie_CopiesPreparedSpells_AndPreparesAll()
    {
        var t = new TestGame(["Codie, Ravenous Codex", Conflict, "Shock", "Grizzly Bears"]);
        t.AllLands(t.A);
        var codie = t.Play(t.A, "Codie, Ravenous Codex");
        var emeritus = t.Play(t.A, Conflict);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Activate(codie, "{W}{U}{B}{R}{G}");
        Assert.True(emeritus.Prepared);
        Assert.False(bears.Prepared); // no prepare spell
        t.Cast(t.A, "Shock");
        Assert.Null(t.MaybePendingFrom(codie));
        t.Skip(t.G.Pending.Single());
        CastCopy(t, emeritus);
        t.Resolve(codie);
        Assert.Equal(2, t.G.Pending.Count);
        while (t.G.Pending.Count > 0) t.Resolve(t.G.Pending.Last(), TestGame.PlayerChoice(t.B));
        Assert.Equal(14, t.B.Life);
    }

    [Fact]
    public void Tomekeeper_PreparesOrUnprepares()
    {
        var t = new TestGame(["Biblioplex Tomekeeper", Conflict], [Eater]);
        var emeritus = t.Play(t.A, Conflict);
        var eater = t.Play(t.B, Eater);
        var keeper = t.Play(t.A, "Biblioplex Tomekeeper");
        t.Resolve(keeper, [1], TestGame.Pick(emeritus), []);
        Assert.True(emeritus.Prepared);
        t.MoveTo(t.A, keeper, Zone.Hand);
        t.Play(t.A, keeper);
        t.Resolve(keeper, [2], [], TestGame.Pick(eater));
        Assert.False(eater.Prepared);
        t.MoveTo(t.A, keeper, Zone.Hand);
        t.Play(t.A, keeper);
        t.Resolve(keeper, [], [], []); // up to one
    }

    [Fact]
    public void Lands_PrepareATarget()
    {
        var t = new TestGame(["Skycoach Waypoint", "Hexhaven Dueling Arena", Conflict]);
        t.AllLands(t.A);
        var emeritus = t.Play(t.A, Conflict);
        t.Activate(t.Play(t.A, "Skycoach Waypoint"), "{3}, {T}", TestGame.Pick(emeritus));
        Assert.True(emeritus.Prepared);
        emeritus.Prepared = false;
        var arena = t.Play(t.A, "Hexhaven Dueling Arena");
        Assert.Throws<GameRuleException>(() => t.Activate(arena, "{2}, {T}", TestGame.Pick(emeritus))); // hasn't attacked
        t.Attack(emeritus, t.B);
        t.Activate(arena, "{2}, {T}", TestGame.Pick(emeritus));
        Assert.True(emeritus.Prepared);
    }

    [Fact]
    public void InfiniteCoursework_TapsAndUnpreparesItsCreature()
    {
        var t = new TestGame(["Infinite Coursework"], [Eater]);
        var eater = t.Play(t.B, Eater);
        var aura = t.Play(t.A, "Infinite Coursework");
        t.Resolve(t.G.Pending.First(p => p.SourceCardId == aura.CardId), TestGame.Pick(eater));
        t.Resolve(aura);
        Assert.True(eater.Tapped);
        Assert.False(eater.Prepared);
    }

    // ---- What prepares them ----

    [Fact]
    public void Abigale_CreatureSpells()
    {
        const string name = "Abigale, Poet Laureate // Heroic Stanza";
        var t = new TestGame([name, "Grizzly Bears", "Shock"]);
        t.AllLands(t.A);
        var abigale = t.Play(t.A, name);
        t.Cast(t.A, "Grizzly Bears");
        t.Resolve(abigale);
        Assert.True(abigale.Prepared);
    }

    [Fact]
    public void Tam_Landfall()
    {
        const string name = "Tam, Observant Sequencer // Deep Sight";
        var t = new TestGame([name]);
        var tam = t.Play(t.A, name);
        t.Lands(t.A, "Forest");
        t.Resolve(tam);
        Assert.True(tam.Prepared);
    }

    [Fact]
    public void ParadoxShaper_OnlyWhenUnprepared()
    {
        const string name = "Paradox Shaper // Omit Variables";
        var t = new TestGame([name]);
        var shaper = t.Play(t.A, name);
        t.Do(1, new NextTurnAction());
        t.Do(2, new NextTurnAction());
        t.Resolve(shaper);
        Assert.True(shaper.Prepared);
        t.Do(1, new NextTurnAction());
        t.Do(2, new NextTurnAction());
        Assert.Null(t.MaybePendingFrom(shaper));
    }

    [Fact]
    public void Duskmage_SecondDrawOnly()
    {
        const string name = "Defacing Duskmage // Vandal's Edit";
        var t = new TestGame([name]);
        var mage = t.Play(t.A, name);
        t.Do(2, new DrawAction());
        Assert.Null(t.MaybePendingFrom(mage));
        t.Do(2, new DrawAction(2));
        t.Resolve(mage); // once, for the second of three
        Assert.True(mage.Prepared);
    }

    [Fact]
    public void LeechCollector_FirstLifeGainEachTurn()
    {
        const string name = "Leech Collector // Bloodletting";
        var t = new TestGame([name, "Infirmary Healer // Stream of Life", Eater]);
        t.AllLands(t.A);
        var leech = t.Play(t.A, name);
        var healer = t.Play(t.A, "Infirmary Healer // Stream of Life");
        t.Resolve(CastCopy(t, healer, x: 1), TestGame.PlayerChoice(t.A));
        t.Resolve(leech);
        Assert.True(leech.Prepared);
        t.Resolve(CastCopy(t, t.Play(t.A, Eater)), TestGame.Pick(leech));
        Assert.Null(t.MaybePendingFrom(leech));
    }

    [Fact]
    public void Recollector_ThreeCreaturesDied()
    {
        const string name = "Bloodline Recollector // Ancestral Craving";
        var t = new TestGame([name, "Grizzly Bears", "Grizzly Bears"], ["Grizzly Bears"]);
        var recollector = t.Play(t.A, name);
        GameCard[] bears = [t.Play(t.A, "Grizzly Bears"), t.Play(t.A, "Grizzly Bears"), t.Play(t.B, "Grizzly Bears")];
        t.MoveTo(t.A, bears[0], Zone.Graveyard);
        t.MoveTo(t.A, bears[1], Zone.Graveyard);
        t.Do(1, new PhaseAction(TurnPhase.End));
        Assert.Null(t.MaybePendingFrom(recollector));
        t.Do(1, new NextTurnAction());
        foreach (var b in bears.Take(2)) t.MoveTo(t.A, b, Zone.Battlefield);
        foreach (var b in bears) t.MoveTo(t.ControllerOf(b), b, Zone.Graveyard);
        t.Do(2, new PhaseAction(TurnPhase.End));
        t.Resolve(recollector);
        Assert.True(recollector.Prepared);
    }

    [Fact]
    public void Focusmage_CountsX_AndOnlySpellsFromTheHand()
    {
        const string name = "Dirgur Focusmage // Braingeyser";
        var t = new TestGame([name, "Shock", "Distorting Wake"]);
        t.AllLands(t.A);
        var mage = t.Play(t.A, name);
        t.Cast(t.A, "Shock");
        Assert.Null(t.MaybePendingFrom(mage));
        // From the hand only: its own copy (mana value 5 with X = 3) isn't.
        t.Skip(t.G.Pending.Single());
        mage.Prepared = true;
        t.Skip(CastCopy(t, mage, x: 3));
        Assert.Null(t.MaybePendingFrom(mage));
        // {X}{U}{U}{U} is mana value 3, 5 with X = 2.
        foreach (var x in new[] { 1, 2 })
        {
            t.UntapAll();
            var wake = t.Card(t.A, "Distorting Wake");
            t.MoveTo(t.A, wake, Zone.Hand);
            t.Do(1, new CastAction(wake.CardId, X: x));
            Assert.Equal(x == 2, t.MaybePendingFrom(mage) != null);
            t.Skip(t.PendingFrom(wake));
        }
    }

    [Fact]
    public void Ideation_ExilesAllEightOrNothing()
    {
        const string name = "Emeritus of Ideation // Ancestral Recall";
        var t = new TestGame([name]);
        var emeritus = t.Play(t.A, name);
        emeritus.Prepared = false;
        t.Do(1, new MillAction(3));
        t.Attack(emeritus, t.B);
        t.Resolve(emeritus, TestGame.Pick([.. t.A.Graveyard]));
        Assert.False(emeritus.Prepared);
        Assert.Equal(3, t.A.Graveyard.Count);
        t.Do(1, new MillAction(5));
        t.TurnOf(1);
        emeritus.Y = 0.7;
        t.Attack(emeritus, t.B);
        t.Resolve(emeritus, TestGame.Pick([.. t.A.Graveyard]));
        Assert.True(emeritus.Prepared);
        Assert.Empty(t.A.Graveyard);
    }

    [Fact]
    public void Lluwen_ExilesACreatureCardAsTheCost()
    {
        const string name = "Lluwen, Exchange Student // Pest Friend";
        var t = new TestGame([name, "Grizzly Bears"]);
        var lluwen = t.Play(t.A, name);
        lluwen.Prepared = false;
        Assert.Throws<GameRuleException>(() => t.Activate(lluwen, "Exile a creature card"));
        var bears = t.ToGraveyard(t.A, "Grizzly Bears");
        t.Activate(lluwen, "Exile a creature card", TestGame.Pick(bears));
        Assert.True(lluwen.Prepared);
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
    }

    [Fact]
    public void Enthusiast_OnceForTokensTogether()
    {
        const string name = "Spiritcall Enthusiast // Scrollboost";
        var t = new TestGame([name]);
        var enthusiast = t.Play(t.A, name);
        t.Do(1, new TokenAction("2/2 Bear", 3));
        t.Resolve(enthusiast); // Single: once
        Assert.True(enthusiast.Prepared);
    }

    [Fact]
    public void Skypainter_EntersAndTokensDealingCombatDamage()
    {
        const string name = "Inspired Skypainter // Maestro's Gift";
        var t = new TestGame([name, "Grizzly Bears"]);
        var painter = t.Play(t.A, name);
        t.Resolve(painter);
        Assert.True(painter.Prepared);
        painter.Prepared = false;
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Attack(bears, t.B);
        t.CombatDamage();
        Assert.Null(t.MaybePendingFrom(painter)); // not a token
        t.TurnOf(1);
        bears.Y = 0.7;
        t.Do(1, new CopyAction(bears.CardId));
        var token = t.A.Battlefield.Single(c => c.IsToken);
        token.EnteredTurn = 0;
        t.Attack(token, t.B);
        t.CombatDamage();
        t.Resolve(painter);
        Assert.True(painter.Prepared);
    }

    /// <summary>The same trigger with "that player": the one dealt the damage.</summary>
    [Fact]
    public void FelineSovereign_ThatPlayersArtifact()
    {
        var t = new TestGame(["Feline Sovereign", "Sol Ring"], ["Sol Ring"]);
        var cat = t.Play(t.A, "Feline Sovereign");
        var (mine, theirs) = (t.Play(t.A, "Sol Ring"), t.Play(t.B, "Sol Ring"));
        t.Attack(cat, t.B);
        t.CombatDamage();
        Assert.Throws<GameRuleException>(() => t.Resolve(cat, TestGame.Pick(mine)));
        t.Resolve(cat, TestGame.Pick(theirs));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(theirs));
    }

    [Fact]
    public void Bloomsage_ChecksThePowerAfterTheCounter()
    {
        const string name = "Yavimaya Bloomsage // Channel";
        var t = new TestGame([name, "Grizzly Bears"]);
        var sage = t.Play(t.A, name);
        var bears = t.Play(t.A, "Grizzly Bears");
        bears.Counters["+1/+1"] = 3; // 5/5
        foreach (var prepared in new[] { false, true })
        {
            t.G.Phase = TurnPhase.Main1;
            t.Do(1, new PhaseAction(TurnPhase.End));
            t.Resolve(sage, TestGame.Pick(bears));
            Assert.Equal(prepared, sage.Prepared);
        }
    }

    [Fact]
    public void Sanguinist_WatchesTheCreature()
    {
        const string name = "Stensian Sanguinist // Exsanguinate";
        var t = new TestGame([name, "Grizzly Bears"]);
        var sanguinist = t.Play(t.A, name);
        var bears = t.Play(t.A, "Grizzly Bears");
        t.Attack(bears, t.B);
        t.Resolve(sanguinist, TestGame.Pick(bears));
        t.CombatDamage();
        t.Resolve(bears);
        Assert.True(sanguinist.Prepared);
    }

    [Fact]
    public void MarkedByHand()
    {
        var t = new TestGame([Eater, "Grizzly Bears"]);
        var eater = t.Play(t.A, Eater);
        t.Do(1, new PrepareAction(eater.CardId));
        Assert.False(eater.Prepared);
        t.Do(1, new PrepareAction(eater.CardId));
        Assert.True(eater.Prepared);
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.Throws<GameRuleException>(() => t.Do(1, new PrepareAction(bears.CardId)));
    }

    [Fact]
    public void AdvisorOffersThePreparedSpell()
    {
        var t = new TestGame([Eater]);
        var eater = t.Play(t.A, Eater);
        bool Offered() => Advisor.For(t.G, 1).Any(h => h.Kind == "cast" && h.CardIds.Contains(eater.CardId));
        Assert.False(Offered());
        t.AllLands(t.A);
        Assert.True(Offered());
    }
}
