using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>Shadow: "This creature can block or be blocked by only creatures with shadow."</summary>
public class ShadowTests
{
    [Fact]
    public void OnlyBlockedByShadow()
    {
        var t = new TestGame(["Dauthi Voidwalker"], ["Grizzly Bears", "Serra Angel", "Looter il-Kor"]);
        var dauthi = t.Play(t.A, "Dauthi Voidwalker");
        var bears = t.Play(t.B, "Grizzly Bears");
        var angel = t.Play(t.B, "Serra Angel");
        var looter = t.Play(t.B, "Looter il-Kor");
        t.Attack(dauthi, t.B);

        Assert.Throws<GameRuleException>(() => t.Block(bears, dauthi));
        Assert.Throws<GameRuleException>(() => t.Block(angel, dauthi)); // flying doesn't help
        t.Block(looter, dauthi);
        Assert.Equal(dauthi.CardId, looter.Blocking);
    }

    [Fact]
    public void OnlyBlocksShadow()
    {
        var t = new TestGame(["Grizzly Bears", "Shadow Rift", "Forest"], ["Dauthi Voidwalker"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var dauthi = t.Play(t.B, "Dauthi Voidwalker");
        Assert.NotNull(Rules.CantBlock(t.G, bears, dauthi, t.B));

        // "Target creature gains shadow until end of turn."
        t.Resolve(t.CastSpell(t.A, "Shadow Rift"), TestGame.Pick(bears));
        Assert.Null(Rules.CantBlock(t.G, bears, dauthi, t.B));
        t.Do(t.G.ActiveSeat, new NextTurnAction());
        Assert.NotNull(Rules.CantBlock(t.G, bears, dauthi, t.B));
    }

    [Theory]
    [InlineData("Heartwood Dryad")] // "as though it had shadow"
    [InlineData("Aetherflame Wall")] // "as though they didn't have shadow"
    public void AsThough_BlocksBoth(string blocker)
    {
        var t = new TestGame(["Dauthi Voidwalker", "Grizzly Bears"], [blocker]);
        var dauthi = t.Play(t.A, "Dauthi Voidwalker");
        var bears = t.Play(t.A, "Grizzly Bears");
        var b = t.Play(t.B, blocker);
        Assert.Null(Rules.CantBlock(t.G, dauthi, b, t.B));
        Assert.Null(Rules.CantBlock(t.G, bears, b, t.B));
    }

    [Fact]
    public void AetherWeb_EnchantedCreatureBlocksShadow()
    {
        var t = new TestGame(["Dauthi Voidwalker"], ["Grizzly Bears", "Hill Giant", "Aether Web"]);
        var dauthi = t.Play(t.A, "Dauthi Voidwalker");
        var bears = t.Play(t.B, "Grizzly Bears");
        var giant = t.Play(t.B, "Hill Giant");
        var web = t.Play(t.B, "Aether Web");
        web.AttachedTo = bears.CardId;
        Assert.All(Rules.Abilities(web), a => Assert.True(a.Supported));
        Assert.Null(Rules.CantBlock(t.G, dauthi, bears, t.B));
        Assert.NotNull(Rules.CantBlock(t.G, dauthi, giant, t.B));
    }

    [Fact]
    public void Shadowstorm_HitsOnlyShadow()
    {
        var t = new TestGame(["Shadowstorm", "Grizzly Bears"], ["Looter il-Kor"]);
        var bears = t.Play(t.A, "Grizzly Bears");
        var looter = t.Play(t.B, "Looter il-Kor");
        t.Resolve(t.CastSpell(t.A, "Shadowstorm"));
        Assert.Contains(looter, t.B.Graveyard);
        Assert.Contains(bears, t.A.Battlefield);
    }
}
