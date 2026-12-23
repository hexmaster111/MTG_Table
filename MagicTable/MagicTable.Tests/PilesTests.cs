namespace MagicTable.Tests;

/// <summary>Cards separated into two piles (Piles.cs): one player separates, another chooses, and the rest of the ability
/// waits for both.</summary>
public class PilesTests
{
    [Fact]
    public void Fact_or_Fiction_opponent_separates_you_choose()
    {
        var t = new TestGame(["Fact or Fiction"]);
        var spell = t.CastSpell(t.A, "Fact or Fiction");
        var (top, sixth, hand) = (t.A.Library.Take(5).ToArray(), t.A.Library[5], t.A.Hand.Count);
        t.Resolve(spell, TestGame.PlayerChoice(t.B));

        // Revealed to everyone, still in the library.
        Assert.Equal(top.Select(c => c.CardId), t.G.Played!.Cards.Select(c => c.CardId));
        Assert.All(top, c => Assert.Equal(Zone.Library, t.ZoneOf(c)));

        var separate = t.PendingFrom(spell);
        Assert.Equal(t.B.Seat, separate.Seat);
        Assert.Throws<GameRuleException>(() => t.Resolve(separate, TestGame.Pick(sixth)));
        t.Resolve(separate, TestGame.Pick(top[1], top[3]));

        var choose = t.PendingFrom(spell);
        Assert.Equal(t.A.Seat, choose.Seat);
        Assert.Throws<GameRuleException>(() => t.Resolve(choose)); // has to choose one
        t.Resolve(choose, [2]);

        Assert.All(new[] { top[0], top[2], top[4] }, c => Assert.Contains(c, t.A.Hand));
        Assert.All(new[] { top[1], top[3] }, c => Assert.Contains(c, t.A.Graveyard));
        Assert.Equal(hand + 3, t.A.Hand.Count);
        Assert.Same(sixth, t.A.Library[0]);
        Assert.Empty(t.G.Pending);
    }

    [Fact]
    public void A_pile_can_be_empty()
    {
        var t = new TestGame(["Fact or Fiction"]);
        var spell = t.CastSpell(t.A, "Fact or Fiction");
        var top = t.A.Library.Take(5).ToArray();
        t.Resolve(spell, TestGame.PlayerChoice(t.B));
        t.Resolve(t.PendingFrom(spell), TestGame.Pick());
        t.Resolve(t.PendingFrom(spell), [1]); // the empty one
        Assert.All(top, c => Assert.Contains(c, t.A.Graveyard));
    }

    [Fact]
    public void Separator_out_of_the_game_leaves_the_choice()
    {
        var t = new TestGame(["Fact or Fiction"], null, ["Forest"]);
        var spell = t.CastSpell(t.A, "Fact or Fiction");
        var top = t.A.Library.Take(5).ToArray();
        t.Resolve(spell, TestGame.PlayerChoice(t.B));
        t.Do(t.B.Seat, new LoseAction());
        t.Resolve(t.PendingFrom(spell), [2]);
        Assert.All(top, c => Assert.Contains(c, t.A.Hand));
    }

    [Fact]
    public void Steam_Augury_you_separate_opponent_chooses()
    {
        var t = new TestGame(["Steam Augury"]);
        var spell = t.CastSpell(t.A, "Steam Augury");
        var top = t.A.Library.Take(5).ToArray();
        t.Resolve(spell, TestGame.PlayerChoice(t.B));
        Assert.Equal(t.A.Seat, t.PendingFrom(spell).Seat);
        t.Resolve(t.PendingFrom(spell), TestGame.Pick(top[0]));
        Assert.Equal(t.B.Seat, t.PendingFrom(spell).Seat);
        t.Resolve(t.PendingFrom(spell), [1]);
        Assert.Contains(top[0], t.A.Hand);
        Assert.All(top[1..], c => Assert.Contains(c, t.A.Graveyard));
    }

    [Fact]
    public void Fortunes_Favor_hides_the_face_down_pile()
    {
        var t = new TestGame(["Fortune's Favor"]);
        var spell = t.CastSpell(t.A, "Fortune's Favor");
        var top = t.A.Library.Take(4).ToArray();
        t.Resolve(spell, TestGame.PlayerChoice(t.B));
        Assert.Null(t.G.Played); // only the opponent looks
        t.Resolve(t.PendingFrom(spell), TestGame.Pick(top[0]));

        var labels = t.PendingFrom(spell).Of.Choices[0].Labels!;
        Assert.Equal(top[0].Id.Name, labels[0]);
        Assert.Equal("3 cards face down", labels[1]);
        t.Resolve(t.PendingFrom(spell), [2]);
        Assert.All(top[1..], c => Assert.Contains(c, t.A.Hand));
        Assert.Contains(top[0], t.A.Graveyard);
    }

    [Fact]
    public void Jace_puts_the_other_pile_on_the_bottom()
    {
        var t = new TestGame(["Jace, Architect of Thought"]);
        var jace = t.Play(t.A, "Jace, Architect of Thought");
        jace.Counters["loyalty"] = 4;
        var top = t.A.Library.Take(3).ToArray();
        t.Activate(jace, "[−2]", TestGame.PlayerChoice(t.B));
        t.Resolve(t.PendingFrom(jace), TestGame.Pick(top[2]));
        t.Resolve(t.PendingFrom(jace), [1]);
        Assert.Contains(top[2], t.A.Hand);
        Assert.Equal(top[..2], t.A.Library.TakeLast(2));
    }

    [Theory]
    [InlineData("Epiphany at the Drownyard", -1, 1)]
    [InlineData("Sauron's Ransom", 4, 0)]
    public void Reads_the_other_wordings(string card, int n, int plus)
    {
        var piles = TestGame.Info(card).Abilities.SelectMany(a => a.Effects).OfType<PilesEffect>().Single();
        Assert.Equal((n, plus), (piles.N, piles.Plus));
    }
}
