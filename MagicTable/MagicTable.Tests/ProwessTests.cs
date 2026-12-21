using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Prowess: "Whenever you cast a noncreature spell, this creature gets +1/+1 until end of turn."</summary>
public class ProwessTests
{
    private static PendingTrigger[] Prowess(TestGame t, GameCard c) =>
        t.G.Pending.Where(p => p.SourceCardId == c.CardId && p.Of.Text.StartsWith("Prowess")).ToArray();

    [Fact]
    public void NoncreatureSpell_PumpsUntilEndOfTurn()
    {
        var t = new TestGame(["Monastery Swiftspear", "Shock", "Sol Ring", "Grizzly Bears"]);
        t.AllLands(t.A);
        var monk = t.Play(t.A, "Monastery Swiftspear");
        t.Cast(t.A, "Shock");
        t.Resolve(Prowess(t, monk).Single()); // before the Shock does
        Assert.Equal(2, t.Power(monk));
        t.Skip(t.G.Pending.Single()); // the Shock
        t.Cast(t.A, "Sol Ring");
        t.Resolve(monk);
        Assert.Equal(3, t.Power(monk));
        t.Cast(t.A, "Grizzly Bears");
        Assert.Empty(Prowess(t, monk));
        t.Do(1, new NextTurnAction());
        Assert.Equal(1, t.Power(monk));
    }

    [Fact]
    public void OnlyItsControllersSpells()
    {
        var t = new TestGame(["Monastery Swiftspear"], ["Sol Ring"]);
        t.AllLands(t.B);
        var monk = t.Play(t.A, "Monastery Swiftspear");
        t.Cast(t.B, "Sol Ring");
        Assert.Empty(Prowess(t, monk));
    }

    [Fact]
    public void PrintedTwice_TriggersTwice_ResolvedTogether()
    {
        var t = new TestGame(["Reverend Mother Jessica", "Sol Ring"]);
        t.AllLands(t.A);
        var jessica = t.Play(t.A, "Reverend Mother Jessica");
        t.Cast(t.A, "Sol Ring");
        var waiting = Prowess(t, jessica);
        Assert.Equal(2, waiting.Length);
        Assert.Equal(2, Rules.SameAs(t.G, waiting[0]).Count());
        foreach (var p in waiting) t.Resolve(p);
        Assert.Equal(4, t.Power(jessica));
    }

    [Fact]
    public void Bria_GivesOthersProwess_OnTopOfTheirOwn()
    {
        var t = new TestGame(["Bria, Riptide Rogue", "Monastery Swiftspear", "Grizzly Bears", "Sol Ring"]);
        t.AllLands(t.A);
        var bria = t.Play(t.A, "Bria, Riptide Rogue");
        var monk = t.Play(t.A, "Monastery Swiftspear");
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.All(Rules.Abilities(bria), a => Assert.True(a.Supported, a.Text));
        t.Cast(t.A, "Sol Ring");
        Assert.Single(Prowess(t, bria));
        Assert.Equal(2, Prowess(t, monk).Length);
        Assert.Single(Prowess(t, bears));
    }

    [Fact]
    public void Sokka_GivesOtherAlliesMenaceAndProwess()
    {
        var t = new TestGame(["Sokka, Tenacious Tactician", "Sol Ring", "Shock", "Grizzly Bears"]);
        t.AllLands(t.A);
        var sokka = t.Play(t.A, "Sokka, Tenacious Tactician");
        var bears = t.Play(t.A, "Grizzly Bears");
        Assert.All(Rules.Abilities(sokka), a => Assert.True(a.Supported, a.Text));
        t.Cast(t.A, "Sol Ring");
        Assert.Empty(Prowess(t, bears));
        t.Resolve(t.G.Pending.Single(p => p.Of.Text.Contains("create a 1/1")));
        var ally = t.A.Battlefield.Single(c => c.IsToken);
        Assert.True(Rules.HasKeyword(t.G, ally, "menace"));
        t.Cast(t.A, "Shock");
        Assert.Single(Prowess(t, ally));
    }

    [Fact]
    public void TokensWithProwess_TriggerOnceEach()
    {
        var t = new TestGame(["Goblin Wizardry", "Sol Ring"]);
        t.AllLands(t.A);
        t.Resolve(t.CastSpell(t.A, "Goblin Wizardry"));
        t.Cast(t.A, "Sol Ring");
        var goblins = t.A.Battlefield.Where(c => c.IsToken).ToArray();
        Assert.Equal(2, goblins.Length);
        Assert.All(goblins, c => Assert.Single(Prowess(t, c)));
    }

    [Fact]
    public void WizardsStaff_GivesItToTheEquippedCreature()
    {
        var t = new TestGame(["Wizard's Staff", "Grizzly Bears", "Sol Ring"]);
        t.AllLands(t.A);
        var bears = t.Play(t.A, "Grizzly Bears");
        var staff = t.Play(t.A, "Wizard's Staff");
        staff.AttachedTo = bears.CardId;
        t.Cast(t.A, "Sol Ring");
        Assert.Single(Prowess(t, bears));
    }

    [Fact]
    public void TritonWavebreaker_HasProwessAsACreature()
    {
        var t = new TestGame(["Triton Wavebreaker", "Sol Ring"]);
        t.AllLands(t.A);
        var triton = t.Play(t.A, "Triton Wavebreaker");
        t.Cast(t.A, "Sol Ring");
        Assert.Single(Prowess(t, triton));
    }
}
