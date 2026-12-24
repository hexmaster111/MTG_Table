namespace MagicTable.Tests;

/// <summary>"Create a token that's a copy of ..., except ..." (Brenard, Feldon, Heat Shimmer).</summary>
public class CopyTokenTests
{
    private static GameCard Token(TestGame t, GamePlayer p) => p.Battlefield.Single(c => c.IsToken);

    [Fact]
    public void Brenard_ACreatureThatDied_IsAFoodGolem()
    {
        var t = new TestGame(["Brenard, Ginger Sculptor", "Serra Angel"]);
        var brenard = t.Play(t.A, "Brenard, Ginger Sculptor");
        var angel = t.Play(t.A, "Serra Angel");
        Assert.True(Rules.Abilities(brenard).All(a => a.Supported));
        Assert.Equal(4, t.Power(angel)); // no Food, no Golem
        t.MoveTo(t.A, angel, Zone.Graveyard);
        t.Resolve(brenard);
        Assert.Equal(Zone.Exile, t.ZoneOf(angel));
        var token = Token(t, t.A);
        Assert.Equal("Serra Angel", token.Id.Name);
        Assert.Equal("Artifact Creature — Angel Food Golem", token.Type);
        Assert.Equal((3, 3), (t.Power(token), t.Toughness(token))); // 1/1, and Brenard's +2/+2
        Assert.True(Rules.HasKeyword(t.G, token, "flying"));
        Assert.True(Rules.HasKeyword(t.G, token, "trample"));
        Assert.False(Rules.HasKeyword(t.G, brenard, "trample"));
        // It is eaten: a token, so Brenard doesn't make another.
        t.AllLands(t.A);
        token.EnteredTurn = 0;
        var life = t.A.Life;
        t.Activate(token, "{2}, {T}, Sacrifice this token");
        Assert.Equal(life + 3, t.A.Life);
        Assert.Equal(0, t.Tokens(t.A));
        Assert.Null(t.MaybePendingFrom(brenard));
    }

    [Fact]
    public void Brenard_Declined_OrTheCardIsGone_NoToken()
    {
        var t = new TestGame(["Brenard, Ginger Sculptor", "Serra Angel", "Grizzly Bears"], ["Grizzly Bears"]);
        var brenard = t.Play(t.A, "Brenard, Ginger Sculptor");
        var angel = t.Play(t.A, "Serra Angel");
        var bears = t.Play(t.A, "Grizzly Bears");
        t.MoveTo(t.A, angel, Zone.Graveyard);
        t.Skip(t.PendingFrom(brenard));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(angel));
        // "If you do": it was taken out of the graveyard in response.
        t.MoveTo(t.A, bears, Zone.Graveyard);
        t.MoveTo(t.A, bears, Zone.Hand);
        t.Resolve(brenard);
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));
        Assert.Equal(0, t.Tokens(t.A));
        // Another player's creature.
        t.MoveTo(t.B, t.Play(t.B, "Grizzly Bears"), Zone.Graveyard);
        Assert.Null(t.MaybePendingFrom(brenard));
    }

    [Fact]
    public void Brenard_ACloneThatDied_IsCopiedAsWhatItWas()
    {
        var t = new TestGame(["Brenard, Ginger Sculptor", "Clone"], ["Serra Angel"]);
        var brenard = t.Play(t.A, "Brenard, Ginger Sculptor");
        var angel = t.Play(t.B, "Serra Angel");
        var clone = t.Play(t.A, "Clone");
        t.Resolve(clone, TestGame.Pick(angel));
        t.MoveTo(t.A, clone, Zone.Graveyard);
        t.Resolve(brenard);
        Assert.Equal("Clone", clone.Id.Name);
        var token = Token(t, t.A);
        Assert.Equal("Serra Angel", token.Id.Name);
        Assert.Equal(3, t.Power(token));
        Assert.Empty(t.G.Pending); // it isn't asked what to copy
    }

    [Fact]
    public void Brenard_AFaceDownCreatureThatDied_IsANamelessCreature()
    {
        var t = new TestGame(["Brenard, Ginger Sculptor", "Serra Angel"]);
        var brenard = t.Play(t.A, "Brenard, Ginger Sculptor");
        var angel = t.Play(t.A, "Serra Angel");
        angel.FaceDown = true;
        t.MoveTo(t.A, angel, Zone.Graveyard);
        t.Resolve(brenard);
        var token = Token(t, t.A);
        Assert.NotEqual("Serra Angel", token.Id.Name);
        Assert.False(Rules.HasKeyword(t.G, token, "flying"));
        Assert.Equal("Artifact Creature — Food Golem", token.Type);
        Assert.Equal(3, t.Power(token));
    }

    [Fact]
    public void Lovisa_OneOfThreeTypes_Everyones()
    {
        var f = CardFilter.Parse("creature that's a Barbarian, a Warrior, or a Berserker");
        Assert.False(f.Loose);
        Assert.True(CardFilter.Parse("creature that's a token or a Rabbit").Loose);
        Assert.True(f.Matches(new CardInfo("Creature — Elf Warrior", "1", "1"), false));
        Assert.False(f.Matches(new CardInfo("Creature — Elf", "1", "1"), false));
        Assert.False(f.Matches(new CardInfo("Artifact — Berserker", null, null), false));
        var t = new TestGame(["Lovisa Coldeyes", "Grizzly Bears"], ["Grizzly Bears"]);
        var lovisa = t.Play(t.A, "Lovisa Coldeyes");
        var bears = t.Play(t.A, "Grizzly Bears");
        var theirs = t.Play(t.B, "Grizzly Bears");
        theirs.Info = theirs.Info with { Type = "Creature — Bear Warrior" };
        Assert.Equal((3, 2, 4), (t.Power(lovisa), t.Power(bears), t.Power(theirs)));
        Assert.True(Rules.HasKeyword(t.G, theirs, "haste"));
        Assert.False(Rules.HasKeyword(t.G, bears, "haste"));
    }

    [Fact]
    public void Feldon_ACardInTheGraveyard_StaysThere()
    {
        var t = new TestGame(["Feldon of the Third Path", "Serra Angel"]);
        var feldon = t.Play(t.A, "Feldon of the Third Path");
        var angel = t.ToGraveyard(t.A, "Serra Angel");
        t.AllLands(t.A);
        t.Activate(feldon, "{2}{R}, {T}", TestGame.Pick(angel));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(angel));
        var token = Token(t, t.A);
        Assert.Equal("Artifact Creature — Angel", token.Type);
        Assert.True(Rules.HasKeyword(t.G, token, "haste")); // the token, not the card
        Assert.DoesNotContain("haste", angel.TempKeywords);
        // Sacrificed at the end step: the token.
        var sacrifice = Assert.IsType<SacrificeIdsEffect>(Assert.Single(Assert.Single(t.G.Delayed).Of.Effects));
        Assert.Equal([token.CardId], sacrifice.Ids);
        Assert.True(feldon.Info.Abilities.All(a => a.Supported));
    }

    [Fact]
    public void HeatShimmer_HasteAndAnAbility()
    {
        var t = new TestGame(["Heat Shimmer"], ["Serra Angel"]);
        var angel = t.Play(t.B, "Serra Angel");
        t.Resolve(t.CastSpell(t.A, "Heat Shimmer"), TestGame.Pick(angel));
        var token = Token(t, t.A);
        Assert.Equal(t.A.Seat, t.ControllerOf(token).Seat);
        Assert.True(Rules.HasKeyword(t.G, token, "haste"));
        Assert.False(Rules.HasKeyword(t.G, angel, "haste"));
        Assert.Contains(Rules.Abilities(token), a => a.Trigger?.Event == TriggerEvent.EndStep);
        Assert.Equal(4, t.Power(token));
    }

    [Fact]
    public void PatronOfTheVein_ExilesTheCreatureThatDied()
    {
        var t = new TestGame(["Patron of the Vein"], ["Grizzly Bears", "Serra Angel"]);
        var bears = t.Play(t.B, "Grizzly Bears");
        var patron = t.Play(t.A, "Patron of the Vein");
        t.G.Pending.Clear(); // its own entering
        t.MoveTo(t.B, bears, Zone.Graveyard);
        t.Resolve(patron);
        Assert.Equal(Zone.Exile, t.ZoneOf(bears));
        Assert.Equal(1, patron.Counters["+1/+1"]);
    }
}
