using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Extort: "Whenever you cast a spell, you may pay {W/B}. If you do, each opponent loses 1 life and you gain that much life."</summary>
public class ExtortTests
{
    private static PendingTrigger[] Extort(TestGame t, GameCard c) =>
        t.G.Pending.Where(p => p.SourceCardId == c.CardId && p.Of.Text.StartsWith("Extort")).ToArray();

    [Fact]
    public void Paying_DrainsEachOpponent()
    {
        var t = new TestGame(["Crypt Ghast", "Shock"], [], []);
        var ghast = t.Play(t.A, "Crypt Ghast");
        t.Lands(t.A, "Plains");
        var (a, b, c) = (t.A.Life, t.B.Life, t.C.Life);
        Rules.Cast(t.G, t.CastSpell(t.A, "Shock"), t.A);
        var extort = Extort(t, ghast).Single();
        Assert.True(extort.Of.Optional);
        Assert.Contains("{W/B}", extort.Of.Text);
        t.Resolve(extort); // before the Shock does
        Assert.Equal((a + 2, b - 1, c - 1), (t.A.Life, t.B.Life, t.C.Life));
        Assert.True(t.A.Battlefield.Single(c => c.Id.Name == "Plains").Tapped);
    }

    [Fact]
    public void WithoutTheMana_ItCantBePaid()
    {
        var t = new TestGame(["Crypt Ghast", "Shock"]);
        var ghast = t.Play(t.A, "Crypt Ghast");
        t.Lands(t.A, "Mountain"); // neither white nor black
        var (a, b) = (t.A.Life, t.B.Life);
        Rules.Cast(t.G, t.CastSpell(t.A, "Shock"), t.A);
        Assert.Throws<GameRuleException>(() => t.Resolve(Extort(t, ghast).Single()));
        Assert.Equal((a, b), (t.A.Life, t.B.Life));
        Assert.False(t.A.Battlefield.Single(c => c.Id.Name == "Mountain").Tapped);
    }

    [Fact]
    public void Declined_NothingHappens()
    {
        var t = new TestGame(["Crypt Ghast", "Sol Ring"]);
        t.AllLands(t.A);
        var ghast = t.Play(t.A, "Crypt Ghast");
        t.Cast(t.A, "Sol Ring");
        var (a, b, tapped) = (t.A.Life, t.B.Life, t.A.Battlefield.Count(c => c.Tapped));
        t.Skip(Extort(t, ghast).Single());
        Assert.Empty(Extort(t, ghast));
        Assert.Equal((a, b, tapped), (t.A.Life, t.B.Life, t.A.Battlefield.Count(c => c.Tapped)));
    }

    [Fact]
    public void AllAtOnce_WithManaForOne_LeavesTheOtherWaiting()
    {
        var t = new TestGame(["Pontiff of Blight", "Crypt Ghast", "Shock"]);
        t.Play(t.A, "Pontiff of Blight");
        var ghast = t.Play(t.A, "Crypt Ghast");
        t.Lands(t.A, "Plains");
        var b = t.B.Life;
        Rules.Cast(t.G, t.CastSpell(t.A, "Shock"), t.A);
        Rules.ResolveAll(t.G, 1, Extort(t, ghast)[0].Id, null, false, 7);
        Assert.Equal(b - 1, t.B.Life);
        Assert.Single(Extort(t, ghast));
    }

    [Fact]
    public void AnySpellOfItsController_ButNotItself()
    {
        var t = new TestGame(["Crypt Ghast", "Grizzly Bears", "Sol Ring"], ["Sol Ring"]);
        t.AllLands(t.A);
        t.AllLands(t.B);
        t.Cast(t.A, "Crypt Ghast");
        var ghast = t.Card(t.A, "Crypt Ghast");
        Assert.Equal(Zone.Battlefield, t.ZoneOf(ghast));
        Assert.Empty(Extort(t, ghast));
        t.Cast(t.A, "Grizzly Bears");
        Assert.Single(Extort(t, ghast));
        t.Cast(t.A, "Sol Ring");
        Assert.Equal(2, Extort(t, ghast).Length);
        t.Cast(t.B, "Sol Ring");
        Assert.Equal(2, Extort(t, ghast).Length);
    }

    [Fact]
    public void OnAnEnchantment()
    {
        var t = new TestGame(["Blind Obedience", "Sol Ring"]);
        t.AllLands(t.A);
        var obedience = t.Play(t.A, "Blind Obedience");
        var b = t.B.Life;
        t.Cast(t.A, "Sol Ring");
        t.Resolve(Extort(t, obedience).Single());
        Assert.Equal(b - 1, t.B.Life);
    }

    [Fact]
    public void Pontiff_GivesOthersExtort_OnTopOfTheirOwn()
    {
        var t = new TestGame(["Pontiff of Blight", "Crypt Ghast", "Grizzly Bears", "Sol Ring"]);
        t.AllLands(t.A);
        var pontiff = t.Play(t.A, "Pontiff of Blight");
        var ghast = t.Play(t.A, "Crypt Ghast");
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.All(Rules.Abilities(pontiff), a => Assert.True(a.Supported, a.Text));
        var (a, b) = (t.A.Life, t.B.Life);
        t.Cast(t.A, "Sol Ring");
        Assert.Single(Extort(t, pontiff));
        Assert.Single(Extort(t, bears));
        var twice = Extort(t, ghast);
        Assert.Equal(2, twice.Length);
        Assert.Equal(2, Rules.SameAs(t.G, twice[0]).Count());
        foreach (var p in twice) t.Resolve(p);
        Assert.Equal((a + 2, b - 2), (t.A.Life, t.B.Life));
    }
}
