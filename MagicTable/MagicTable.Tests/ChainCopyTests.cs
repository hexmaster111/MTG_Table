using MagicTable.Game;

namespace MagicTable.Tests;

/// <summary>The Chains: whoever was hit may pay to copy the spell, with a new target.</summary>
public class ChainCopyTests
{
    [Fact]
    public void ChainLightning_ThePlayerHit_PaysToCopyIt_AndTheNextOneIsAsked()
    {
        var t = new TestGame(["Chain Lightning", "Mountain", "Mountain"], ["Mountain", "Mountain"]);
        t.Lands(t.A, "Mountain", "Mountain");
        t.Lands(t.B, "Mountain", "Mountain");
        var (lifeA, lifeB) = (t.A.Life, t.B.Life);
        var chain = t.CastSpell(t.A, "Chain Lightning");
        Assert.Null(t.PendingFrom(chain).Of.ByHand);
        t.Resolve(chain, TestGame.PlayerChoice(t.B));
        Assert.Equal(lifeB - 3, t.B.Life);

        var ask = t.PendingFrom(chain);
        Assert.Equal((t.B.Seat, true), (ask.Seat, ask.Of.Optional));
        Assert.Contains("{R}{R}", ask.Of.Text);
        t.Resolve(ask);
        Assert.Equal(2, t.B.Battlefield.Count(c => c.Tapped));

        // The copy is B's, and on the stack like any spell.
        var copy = t.PendingFrom(chain);
        Assert.Equal(t.B.Seat, copy.Seat);
        Assert.True(Rules.IsOnStack(copy));
        t.Resolve(copy, TestGame.PlayerChoice(t.A));
        Assert.Equal((lifeA - 3, lifeB - 3), (t.A.Life, t.B.Life));

        // Now A may, and doesn't.
        Assert.Equal(t.A.Seat, t.PendingFrom(chain).Seat);
        t.Skip(t.PendingFrom(chain));
        Assert.Empty(t.G.Pending);
        Assert.DoesNotContain(t.A.Battlefield, c => c.Tapped);
        Assert.Equal(Zone.Graveyard, t.ZoneOf(chain));
    }

    [Fact]
    public void ChainLightning_AsksTheControllerOfTheCreatureItKilled_WhoCantCopyWithoutTheMana()
    {
        var t = new TestGame(["Chain Lightning"], ["Grizzly Bears", "Mountain"]);
        t.Lands(t.B, "Mountain");
        var bears = t.Play(t.B, "Grizzly Bears");
        var chain = t.CastSpell(t.A, "Chain Lightning");
        t.Resolve(chain, TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));

        var ask = t.PendingFrom(chain);
        Assert.Equal(t.B.Seat, ask.Seat);
        Assert.Throws<GameRuleException>(() => t.Resolve(ask));
        Assert.DoesNotContain(t.G.Pending, Rules.IsOnStack);
    }

    [Fact]
    public void ChainOfVapor_TheControllerOfWhatWasReturned_SacrificesALand()
    {
        var t = new TestGame(["Chain of Vapor", "Sol Ring"], ["Grizzly Bears", "Mountain"]);
        t.Lands(t.B, "Mountain");
        var (ring, bears) = (t.Play(t.A, "Sol Ring"), t.Play(t.B, "Grizzly Bears"));
        var land = t.B.Battlefield.Single(c => c.IsLand);
        var chain = t.CastSpell(t.A, "Chain of Vapor");
        t.Resolve(chain, TestGame.Pick(bears));
        Assert.Equal(Zone.Hand, t.ZoneOf(bears));

        Assert.Equal(t.B.Seat, t.PendingFrom(chain).Seat);
        t.Resolve(chain, TestGame.Pick(land));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(land));
        t.Resolve(chain, TestGame.Pick(ring));
        Assert.Equal(Zone.Hand, t.ZoneOf(ring));
        // A has no land to sacrifice: not asked.
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void ChainOfPlasma_IsCopiedByDiscardingACard()
    {
        var t = new TestGame(["Chain of Plasma"], ["Grizzly Bears"]);
        var bears = t.ToHand(t.B, "Grizzly Bears");
        var chain = t.CastSpell(t.A, "Chain of Plasma");
        t.Resolve(chain, TestGame.PlayerChoice(t.B));
        t.Resolve(chain, TestGame.Pick(bears));
        Assert.Equal(Zone.Graveyard, t.ZoneOf(bears));
        Assert.Equal(t.B.Seat, t.G.Pending.Single(Rules.IsOnStack).Seat);
    }

    [Fact]
    public void ChainOfAcidAndSmog_AreCopiedForNothing()
    {
        var t = new TestGame(["Chain of Acid", "Chain of Smog"], ["Sol Ring"]);
        var ring = t.Play(t.B, "Sol Ring");
        var acid = t.CastSpell(t.A, "Chain of Acid");
        t.Resolve(acid, TestGame.Pick(ring));
        Assert.Equal(t.B.Seat, t.PendingFrom(acid).Seat);
        t.Resolve(acid);
        Assert.Equal(t.B.Seat, t.G.Pending.Single(Rules.IsOnStack).Seat);
        t.G.Pending.Clear();

        var smog = t.CastSpell(t.A, "Chain of Smog");
        t.Resolve(smog, TestGame.PlayerChoice(t.A));
        t.Resolve(t.G.Pending.Single(p => p.SourceCardId == smog.CardId && p.Of.Effects is [CopyThisSpellEffect]));
        Assert.Equal(t.A.Seat, t.G.Pending.Single(Rules.IsOnStack).Seat);
    }
}
