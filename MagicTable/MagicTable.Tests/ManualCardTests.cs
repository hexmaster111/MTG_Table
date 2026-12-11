using MagicTable.API;

namespace MagicTable.Tests;

/// <summary>Cards the parser can't read, played from their hand-written rules (MagicTable/CardRules/manual).</summary>
public class ManualCardTests
{
    [Fact]
    public void Decimate_DestroysAnArtifactACreatureAnEnchantmentAndALand()
    {
        // The parser leaves Decimate to be done by hand; its manual file makes it four targeted destroys.
        Assert.False(GameApi.ParsedInfoFrom(TestCards.Cards["Decimate"]).Abilities[0].Supported);
        Assert.True(TestGame.Info("Decimate").Abilities[0].Supported);

        var t = new TestGame(["Decimate"], ["Sol Ring", "Grizzly Bears", "Concordant Crossroads"]);
        var ring = t.Play(t.B, "Sol Ring");
        var bears = t.Play(t.B, "Grizzly Bears");
        var crossroads = t.Play(t.B, "Concordant Crossroads");
        var forest = t.Play(t.B, "Forest");

        t.Resolve(t.CastSpell(t.A, "Decimate"), TestGame.Pick(ring), TestGame.Pick(bears), TestGame.Pick(crossroads), TestGame.Pick(forest));

        foreach (var c in new[] { ring, bears, crossroads, forest }) Assert.Equal(Zone.Graveyard, t.ZoneOf(c));
    }
}
