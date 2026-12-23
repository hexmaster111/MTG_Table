using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Face-down permanents: manifest, manifest dread, and turning them face up.</summary>
public class FaceDownTests
{
    /// <summary>Puts cards of player <paramref name="p"/> on top of their library, the first one on top.</summary>
    private static GameCard[] OnTop(GamePlayer p, params string[] names)
    {
        var cards = names.Select(n => p.Library.First(c => c.Id.Name == n)).ToArray();
        foreach (var c in cards.Reverse())
        {
            p.Library.Remove(c);
            p.Library.Insert(0, c);
        }
        return cards;
    }

    private static GameCard Manifested(TestGame t, string name)
    {
        var card = OnTop(t.A, name)[0];
        t.Resolve(t.CastSpell(t.A, "Soul Summons"));
        return card;
    }

    [Fact]
    public void Manifest_IsAPlainTwoTwo()
    {
        var t = new TestGame(["Soul Summons", "Serra Angel"]);
        var angel = Manifested(t, "Serra Angel");
        Assert.Contains(angel, t.A.Battlefield);
        Assert.True(angel is { FaceDown: true, Manifested: true });
        Assert.Equal((2, 2), (t.Power(angel), t.Toughness(angel)));
        Assert.Equal("", angel.Colors);
        Assert.False(Rules.HasKeyword(t.G, angel, "flying"));
        Assert.True(CardFilter.Parse("colorless creature").Matches(angel));
        Assert.False(CardFilter.Parse("Angel").Matches(angel));
        Assert.DoesNotContain(t.G.Notes, n => n.Contains("Serra Angel"));
    }

    [Fact]
    public void Manifest_ALandOrSpell_IsACreatureThatCantBeTurnedFaceUp()
    {
        var t = new TestGame(["Soul Summons", "Shock"]);
        t.AllLands(t.A);
        var shock = Manifested(t, "Shock");
        Assert.True(Rules.IsCreature(shock));
        Assert.True(CardFilter.Parse("creature").Matches(shock));
        Assert.Null(FaceDownCards.CostOf(shock));
        Assert.Throws<GameRuleException>(() => t.Do(1, new TurnFaceUpAction(shock.CardId)));
    }

    [Fact]
    public void TurnFaceUp_PaysTheManaCost_AnyTime()
    {
        var t = new TestGame(["Soul Summons", "Serra Angel"]);
        var angel = Manifested(t, "Serra Angel");
        Assert.Throws<GameRuleException>(() => t.Do(1, new TurnFaceUpAction(angel.CardId))); // no mana
        t.AllLands(t.A);
        t.G.ActiveSeat = 2;
        Assert.Throws<GameRuleException>(() => t.Do(2, new TurnFaceUpAction(angel.CardId))); // not theirs
        t.Do(1, new TurnFaceUpAction(angel.CardId));
        Assert.False(angel.FaceDown || angel.Manifested);
        Assert.Equal(5, t.A.Battlefield.Count(c => c.Tapped));
        Assert.Equal(4, t.Power(angel));
        Assert.True(Rules.HasKeyword(t.G, angel, "flying"));
    }

    [Fact]
    public void TurnedFaceUp_SetsOffTriggers_NotEntering()
    {
        var t = new TestGame(["Soul Summons", "Sultai Emissary", "Growing Dread", "Mastery of the Unseen"]);
        t.AllLands(t.A);
        var dread = t.Play(t.A, "Growing Dread");
        t.G.Pending.Clear();
        var mastery = t.Play(t.A, "Mastery of the Unseen");
        var emissary = Manifested(t, "Sultai Emissary");
        t.Do(1, new TurnFaceUpAction(emissary.CardId));
        t.Resolve(dread);
        Assert.Equal(1, emissary.Counters.GetValueOrDefault("+1/+1"));
        t.Resolve(mastery);
        Assert.Equal(21, t.A.Life);
    }

    [Fact]
    public void DiesFaceDown_WithoutItsOwnTriggers()
    {
        var t = new TestGame(["Soul Summons", "Sultai Emissary"]);
        var emissary = Manifested(t, "Sultai Emissary");
        t.MoveTo(t.A, emissary, Zone.Graveyard);
        Assert.Empty(t.G.Pending);
        Assert.False(emissary.FaceDown || emissary.LeftFaceDown || emissary.Manifested);
        Assert.Equal("Sultai Emissary", emissary.Id.Name);
        Assert.Contains("Zombie", emissary.Type);
    }

    [Fact]
    public void SultaiEmissary_FaceUp_ManifestsAsItDies()
    {
        var t = new TestGame(["Sultai Emissary"]);
        var emissary = t.Play(t.A, "Sultai Emissary");
        t.MoveTo(t.A, emissary, Zone.Graveyard);
        t.Resolve(emissary);
        Assert.Single(t.A.Battlefield, c => c.Manifested);
    }

    [Fact]
    public void ManifestDread_OnePicked_TheOtherToTheGraveyard()
    {
        var t = new TestGame(["Manifest Dread", "Serra Angel", "Hill Giant", "Paranormal Analyst"]);
        var analyst = t.Play(t.A, "Paranormal Analyst");
        var cards = OnTop(t.A, "Serra Angel", "Hill Giant");
        t.Resolve(t.CastSpell(t.A, "Manifest Dread"), TestGame.Pick(cards[1]));
        Assert.True(cards[1].Manifested);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(cards[0]));
        // "Whenever you manifest dread, put a card you put into your graveyard this way into your hand."
        t.Resolve(analyst);
        Assert.Equal(Zone.Hand, t.ZoneOf(cards[0]));
    }

    [Fact]
    public void ManifestDread_AsAMode()
    {
        var t = new TestGame(["Break Down the Door", "Serra Angel", "Hill Giant"]);
        var cards = OnTop(t.A, "Serra Angel", "Hill Giant");
        var spell = t.CastSpell(t.A, "Break Down the Door");
        var choices = t.PendingFrom(spell).Of.Choices;
        var answers = choices.Select(c => c.Kind == ChoiceKind.Mode ? new[] { 3 } : c.Kind == ChoiceKind.Top ? TestGame.Pick(cards[0]) : []).ToArray();
        t.Resolve(spell, answers);
        Assert.True(cards[0].Manifested);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(cards[1]));
    }

    [Fact]
    public void Equipment_AttachesToWhatItManifested()
    {
        var t = new TestGame(["Cursed Windbreaker", "Serra Angel", "Hill Giant"]);
        var cards = OnTop(t.A, "Hill Giant", "Serra Angel");
        var windbreaker = t.Play(t.A, "Cursed Windbreaker");
        t.Resolve(windbreaker, TestGame.Pick(cards[0]));
        Assert.Equal(cards[0].CardId, windbreaker.AttachedTo);
        // Face down it has no abilities of its own, but it does have the ones it is given.
        Assert.True(Rules.HasKeyword(t.G, cards[0], "flying"));
    }

    [Fact]
    public void Cloudform_BecomesAnAura_AndFallsOff()
    {
        var t = new TestGame(["Cloudform", "Hill Giant"]);
        var giant = OnTop(t.A, "Hill Giant")[0];
        var form = t.Play(t.A, "Cloudform");
        t.Resolve(form);
        Assert.Equal(giant.CardId, form.AttachedTo);
        Assert.True(Rules.HasKeyword(t.G, giant, "flying"));
        var target = new ChoiceSpec(ChoiceKind.Card, "target creature", CardFilter.Parse("creature"), Zone.Battlefield, Whose.Any, 1, 1);
        Assert.Empty(Rules.Options(t.G, 2, target, form)); // hexproof
        t.MoveTo(t.A, giant, Zone.Graveyard);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(form));
    }

    [Fact]
    public void Wildcall_XCountersOnIt()
    {
        var t = new TestGame(["Wildcall", "Hill Giant"]);
        var giant = OnTop(t.A, "Hill Giant")[0];
        var spell = t.Unused(t.A, "Wildcall");
        t.Do(1, new MoveAction(spell.CardId, Zone.Graveyard));
        Rules.SpellCast(t.G, 1, spell, 3);
        t.Resolve(spell);
        Assert.Equal(5, t.Power(giant));
    }

    [Fact]
    public void RealityShift_ItsControllerManifests()
    {
        var t = new TestGame(["Reality Shift"], ["Grizzly Bears", "Hill Giant"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var giant = OnTop(t.B, "Hill Giant")[0];
        t.Resolve(t.CastSpell(t.A, "Reality Shift"), TestGame.Pick(bears));
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
        Assert.True(giant.Manifested);
        Assert.Contains(giant, t.B.Battlefield);
    }

    [Fact]
    public void UnwantedRemake_ItsControllerPicksOnTheirOwn()
    {
        var t = new TestGame(["Unwanted Remake"], ["Grizzly Bears", "Hill Giant", "Serra Angel"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var cards = OnTop(t.B, "Hill Giant", "Serra Angel");
        t.Resolve(t.CastSpell(t.A, "Unwanted Remake"), TestGame.Pick(bears));
        t.Resolve(t.PendingFor(t.B), TestGame.Pick(cards[1]));
        Assert.Contains(cards[1], t.B.Battlefield);
        Assert.Contains(cards[0], t.B.Graveyard);
    }

    [Fact]
    public void FearOfImpostors_TheSpellsControllerManifestsDread()
    {
        var t = new TestGame(["Fear of Impostors"], ["Shock"]);
        t.Lands(t.B, "Mountain");
        var shock = t.Unused(t.B, "Shock");
        t.Cast(t.B, "Shock");
        var fear = t.Play(t.A, "Fear of Impostors");
        t.Resolve(fear, TestGame.Pick(shock));
        var dread = t.PendingFor(t.B);
        t.Resolve(dread, TestGame.Pick(t.B.Library[1]));
        Assert.Single(t.B.Battlefield, c => c.Manifested);
    }

    [Fact]
    public void ValgavothsOnslaught_XTimes_WithXCountersEach()
    {
        var t = new TestGame(["Valgavoth's Onslaught"]);
        var spell = t.Unused(t.A, "Valgavoth's Onslaught");
        t.Do(1, new MoveAction(spell.CardId, Zone.Graveyard));
        Rules.SpellCast(t.G, 1, spell, 2);
        t.Resolve(spell);
        Assert.Equal(2, t.G.Pending.Count);
        while (t.G.Pending.Count > 0) t.Resolve(t.G.Pending[0], TestGame.Pick(t.A.Library[0]));
        var made = t.A.Battlefield.Where(c => c.Manifested).ToList();
        Assert.Equal(2, made.Count);
        Assert.All(made, c => Assert.Equal(4, t.Power(c)));
        Assert.Equal(3, t.A.Graveyard.Count);
    }

    [Fact]
    public void WriteIntoBeing_TheOtherOnTheBottom()
    {
        var t = new TestGame(["Write into Being", "Hill Giant", "Serra Angel"]);
        var cards = OnTop(t.A, "Hill Giant", "Serra Angel");
        t.Resolve(t.CastSpell(t.A, "Write into Being"), TestGame.Pick(cards[1]), [2]);
        Assert.True(cards[1].Manifested);
        Assert.Same(cards[0], t.A.Library[^1]);
    }

    [Fact]
    public void ScrollOfFate_FromTheHand()
    {
        var t = new TestGame(["Scroll of Fate", "Hill Giant"]);
        var scroll = t.Play(t.A, "Scroll of Fate");
        var giant = t.ToHand(t.A, "Hill Giant");
        t.Activate(scroll, "{T}", TestGame.Pick(giant));
        Assert.True(giant.Manifested);
    }

    [Fact]
    public void ThievingAmalgam_ManifestsAnOpponentsCard_UnderYourControl()
    {
        var t = new TestGame(["Thieving Amalgam"], ["Hill Giant"]);
        var amalgam = t.Play(t.A, "Thieving Amalgam");
        var giant = OnTop(t.B, "Hill Giant")[0];
        Rules.TurnEvent(t.G, TriggerEvent.Upkeep, 2);
        t.Resolve(amalgam);
        Assert.Contains(giant, t.A.Battlefield);
        Assert.True(giant.Manifested);
        t.MoveTo(t.A, giant, Zone.Graveyard);
        Assert.Contains(giant, t.B.Graveyard);
    }

    [Fact]
    public void GhastlyConscription_AllCreatureCardsOfAGraveyard()
    {
        var t = new TestGame(["Ghastly Conscription"], ["Hill Giant", "Grizzly Bears", "Shock"]);
        var giant = t.ToGraveyard(t.B, "Hill Giant");
        var bears = t.ToGraveyard(t.B, "Grizzly Bears");
        var shock = t.ToGraveyard(t.B, "Shock");
        t.Resolve(t.CastSpell(t.A, "Ghastly Conscription"), TestGame.PlayerChoice(t.B));
        Assert.All([giant, bears], c => Assert.True(c.Manifested && t.A.Battlefield.Contains(c)));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(shock));
    }

    [Fact]
    public void HauntwoodsShrieker_TurnsACreatureCardFaceUp_NotAnother()
    {
        var t = new TestGame(["Hauntwoods Shrieker", "Soul Summons", "Soul Summons", "Serra Angel", "Shock"]);
        t.AllLands(t.A);
        var shrieker = t.Play(t.A, "Hauntwoods Shrieker");
        var angel = Manifested(t, "Serra Angel");
        t.Activate(shrieker, "{1}{G}", TestGame.Pick(angel));
        Assert.False(angel.FaceDown);
        var shock = OnTop(t.A, "Shock")[0];
        t.Resolve(t.CastSpell(t.A, "Soul Summons"));
        t.Activate(shrieker, "{1}{G}", TestGame.Pick(shock));
        Assert.True(shock.FaceDown);
        Assert.Throws<GameRuleException>(() => t.Activate(shrieker, "{1}{G}", TestGame.Pick(angel))); // face up: no target
    }

    [Fact]
    public void Omarthis_ManifestsAsManyAsItsCounters()
    {
        var t = new TestGame(["Omarthis, Ghostfire Initiate"]);
        var omarthis = t.Unused(t.A, "Omarthis, Ghostfire Initiate");
        omarthis.CastX = 3;
        t.Play(t.A, omarthis);
        t.MoveTo(t.A, omarthis, Zone.Graveyard);
        t.Resolve(omarthis);
        Assert.Equal(3, t.A.Battlefield.Count(c => c.Manifested));
    }

    [Fact]
    public void JeskaiInfiltrator_AndTheTopCard_FaceDown()
    {
        var t = new TestGame(["Jeskai Infiltrator", "Hill Giant"]);
        var monk = t.Play(t.A, "Jeskai Infiltrator");
        var giant = OnTop(t.A, "Hill Giant")[0];
        t.Attack(monk, t.B);
        t.CombatDamage();
        t.Resolve(monk);
        Assert.True(monk.Manifested && giant.Manifested);
    }

    [Fact]
    public void ArashinWarBeast_OnceForAllItsBlockers()
    {
        var t = new TestGame(["Arashin War Beast"], ["Grizzly Bears", "Hill Giant"]);
        var beast = t.Play(t.A, "Arashin War Beast");
        var bears = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        t.Attack(beast, t.B);
        t.Block(bears, beast);
        t.Block(giant, beast);
        t.CombatDamage();
        t.Resolve(beast);
        Assert.Single(t.A.Battlefield, c => c.Manifested);
    }

    [Fact]
    public void DiesInCombat_FaceDown_WithoutItsOwnDamageTriggers()
    {
        var t = new TestGame(["Soul Summons", "Arashin War Beast"], ["Hill Giant"]);
        var beast = Manifested(t, "Arashin War Beast");
        beast.EnteredTurn = 0;
        var giant = t.Play(t.B, "Hill Giant");
        t.Attack(beast, t.B);
        t.Block(giant, beast);
        t.CombatDamage();
        Assert.Equal(Zone.Graveyard, t.ZoneOf(beast));
        Assert.Empty(t.G.Pending);
        Assert.False(beast.LeftFaceDown);
    }

    [Fact]
    public void ThreatsAroundEveryCorner_SeesAFaceDownPermanentEnter()
    {
        var t = new TestGame(["Threats Around Every Corner", "Soul Summons", "Hill Giant"]);
        var threats = t.Play(t.A, "Threats Around Every Corner");
        t.G.Pending.Clear();
        t.Play(t.A, "Hill Giant");
        Assert.Empty(t.G.Pending);
        t.Resolve(t.CastSpell(t.A, "Soul Summons"));
        Assert.StartsWith("Whenever a face-down permanent", t.PendingFrom(threats).Of.Text);
    }

    [Fact]
    public void DisturbingMirth_AndDefiantSurvivor()
    {
        var t = new TestGame(["Disturbing Mirth", "Defiant Survivor"]);
        var mirth = t.Play(t.A, "Disturbing Mirth");
        t.G.Pending.Clear();
        Rules.Sacrifice(t.G, 1, mirth);
        t.Resolve(mirth, TestGame.Pick(t.A.Library[0]));
        Assert.Single(t.A.Battlefield, c => c.Manifested);

        var survivor = t.Play(t.A, "Defiant Survivor");
        Rules.TurnEvent(t.G, TriggerEvent.SecondMain, 1);
        Assert.Empty(t.G.Pending);
        survivor.Tapped = true;
        Rules.TurnEvent(t.G, TriggerEvent.SecondMain, 1);
        t.Resolve(survivor, TestGame.Pick(t.A.Library[0]));
        Assert.Equal(2, t.A.Battlefield.Count(c => c.Manifested));
    }
}
