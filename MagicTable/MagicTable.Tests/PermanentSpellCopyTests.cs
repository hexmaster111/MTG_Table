using MagicTable.Cards;

namespace MagicTable.Tests;

/// <summary>Copies of permanent spells (<see cref="PermanentSpell"/>): Double Down, "Whenever you cast an outlaw spell,
/// copy that spell"; and what an outlaw is.</summary>
public class PermanentSpellCopyTests
{
    private static GameCard TokenOf(GamePlayer p, string name) => Assert.Single(p.Battlefield, c => c.IsToken && c.Id.Name == name);

    [Fact]
    public void DoubleDown_IsSupported() => Assert.Empty(CardCoverage.Gaps(TestCards.Cards["Double Down"]));

    [Fact]
    public void OutlawCreature_TheCopyIsATokenThatEntersButWasNotCastOrCreated()
    {
        var t = new TestGame(["Double Down", "Prosperous Pirates"]);
        t.AllLands(t.A);
        var down = t.Play(t.A, "Double Down");
        t.Cast(t.A, "Prosperous Pirates");
        var created = t.A.Stats.TokensCreated;
        t.Resolve(down);

        var token = TokenOf(t.A, "Prosperous Pirates");
        Assert.Equal(3, t.Power(token));
        Assert.Equal(created, t.A.Stats.TokensCreated);
        Assert.Null(t.MaybePendingFrom(down)); // the copy isn't cast
        t.Resolve(token);
        Assert.Equal(2, t.A.Battlefield.Count(c => c.Id.Name.Contains("Treasure")));
    }

    [Fact]
    public void OnlyYourOutlawSpells()
    {
        var t = new TestGame(["Double Down", "Hill Giant", "Woodland Changeling"], ["Merfolk Looter"]);
        t.AllLands(t.A);
        t.AllLands(t.B);
        var down = t.Play(t.A, "Double Down");
        t.Cast(t.A, "Hill Giant");
        t.Cast(t.B, "Merfolk Looter");
        Assert.Null(t.MaybePendingFrom(down));
        t.UntapAll();
        t.Cast(t.A, "Woodland Changeling"); // every creature type
        t.Resolve(down);
        TokenOf(t.A, "Woodland Changeling");
    }

    [Fact]
    public void OutlawSorcery_TheCopyWaitsToResolve()
    {
        var t = new TestGame(["Double Down", "Morsel Theft"]);
        t.AllLands(t.A);
        var down = t.Play(t.A, "Double Down");
        t.Cast(t.A, "Morsel Theft");
        t.Resolve(down);
        var theft = t.Card(t.A, "Morsel Theft");
        Assert.Equal(2, t.G.Pending.Count(p => p.SourceCardId == theft.CardId));
        Assert.Equal(0, t.Tokens(t.A));
    }

    [Fact]
    public void CopiedEvenIfThePermanentIsGone()
    {
        var t = new TestGame(["Double Down", "Merfolk Looter"]);
        t.AllLands(t.A);
        var down = t.Play(t.A, "Double Down");
        t.Cast(t.A, "Merfolk Looter");
        t.MoveTo(t.A, t.Card(t.A, "Merfolk Looter"), Zone.Graveyard);
        t.Resolve(down);
        TokenOf(t.A, "Merfolk Looter");
    }

    private static GameCard Reflections(TestGame t, string type)
    {
        t.AllLands(t.A);
        var r = t.Play(t.A, "Reflections of Littjara");
        t.Resolve(r, [Rules.CreatureTypeId(type)]);
        return r;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void KickedSpell_TheCopyIsKickedToo(int kicks)
    {
        var t = new TestGame(["Reflections of Littjara", "Gatekeeper of Malakir"]);
        var r = Reflections(t, "Vampire");
        var keeper = t.ToHand(t.A, "Gatekeeper of Malakir");
        t.Do(1, new CastAction(keeper.CardId, Kicks: kicks));
        t.Resolve(r);
        var token = TokenOf(t.A, "Gatekeeper of Malakir");
        Assert.Equal(kicks, token.Kicked);
        Assert.Equal(kicks == 1, t.MaybePendingFrom(token) != null);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public void SpellWithX_TheCopyHasTheSameX(int x)
    {
        var t = new TestGame(["Reflections of Littjara", "Hangarback Walker"]);
        var r = Reflections(t, "Construct");
        var walker = t.ToHand(t.A, "Hangarback Walker");
        t.Do(1, new CastAction(walker.CardId, X: x));
        if (x > 0) t.Do(1, new CounterAction(walker.CardId, "+1/+1", 1)); // not copied: the spell didn't have it
        t.Resolve(r);
        if (x == 0) Assert.DoesNotContain(t.A.Battlefield, c => c.IsToken && c.Id.Name == "Hangarback Walker"); // a 0/0
        else Assert.Equal(2, t.Power(TokenOf(t.A, "Hangarback Walker")));
    }

    [Fact]
    public void CopyOfAClone_ChoosesForItself()
    {
        var t = new TestGame(["Reflections of Littjara", "Clone", "Merfolk Looter"], ["Hill Giant"]);
        var r = Reflections(t, "Shapeshifter");
        var looter = t.Play(t.A, "Merfolk Looter");
        var giant = t.Play(t.B, "Hill Giant");
        t.Cast(t.A, "Clone");
        var clone = t.Card(t.A, "Clone");
        t.Resolve(clone, [giant.CardId]);
        t.Resolve(r);
        var token = TokenOf(t.A, "Clone");
        t.Resolve(token, [looter.CardId]);
        Assert.Equal("Merfolk Looter", token.Id.Name);
        Assert.Equal("Hill Giant", clone.Id.Name);
    }

    [Theory]
    [InlineData("outlaw", "Merfolk Looter", true)]
    [InlineData("outlaw creature", "Morsel Theft", false)]
    [InlineData("outlaw card", "Morsel Theft", true)]
    [InlineData("outlaws", "Hill Giant", false)]
    [InlineData("Giant or outlaw", "Hill Giant", true)]
    [InlineData("Giant or outlaw", "Merfolk Looter", true)]
    [InlineData("non-outlaw creature", "Merfolk Looter", false)]
    [InlineData("non-outlaw creature", "Woodland Changeling", false)]
    [InlineData("non-outlaw creature", "Hill Giant", true)]
    public void OutlawFilter(string phrase, string card, bool matches)
    {
        var f = CardFilter.Parse(phrase);
        Assert.False(f.Loose);
        Assert.Equal(matches, f.Matches(TestGame.Info(card), false));
    }

    [Fact]
    public void ShootTheSheriff_OnlyNonOutlaws()
    {
        var t = new TestGame(["Shoot the Sheriff"], ["Merfolk Looter", "Hill Giant"]);
        var looter = t.Play(t.B, "Merfolk Looter");
        var giant = t.Play(t.B, "Hill Giant");
        var shot = t.CastSpell(t.A, "Shoot the Sheriff");
        Assert.Throws<GameRuleException>(() => t.Resolve(shot, [looter.CardId]));
        t.Resolve(shot, [giant.CardId]);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(giant));
    }
}
