namespace MagicTable.Tests;

/// <summary>What the parser reads from rules text: which abilities the game runs, and the shape of the tricky ones.</summary>
public class ParserTests
{
    /// <summary>Cards whose every ability the game runs (nothing left to do by hand).</summary>
    [Theory]
    [InlineData("Terror")]
    [InlineData("Swords to Plowshares")]
    [InlineData("Condemn")]
    [InlineData("Oblivion Ring")]
    [InlineData("Conclave Tribunal")]
    [InlineData("Momentary Blink")]
    [InlineData("Mistmeadow Witch")]
    [InlineData("Path to Exile")]
    [InlineData("Golgari Thug")]
    [InlineData("Merfolk Looter")]
    [InlineData("Raven Familiar")]
    [InlineData("Coiling Oracle")]
    [InlineData("Enlightened Tutor")]
    [InlineData("Werebear")]
    [InlineData("Empyrial Armor")]
    [InlineData("Thunderfoot Baloth")]
    [InlineData("Jungle Lion")]
    [InlineData("Moment's Peace")]
    [InlineData("Faith's Fetters")]
    [InlineData("Emmara, Soul of the Accord")]
    [InlineData("Overwhelming Instinct")]
    [InlineData("Resounding Thunder")]
    [InlineData("Krosan Tusker")]
    [InlineData("Decree of Justice")]
    [InlineData("Hornet Nest")]
    [InlineData("Stinkweed Imp")]
    [InlineData("Armadillo Cloak")]
    [InlineData("Rupture Spire")]
    [InlineData("Treva's Ruins")]
    [InlineData("Court Hussar")]
    [InlineData("Twisted Abomination")]
    [InlineData("Golgari Grave-Troll")]
    [InlineData("Phantom Centaur")]
    [InlineData("Hinder")]
    [InlineData("Overwhelming Intellect")]
    [InlineData("Anger")]
    [InlineData("Brawn")]
    [InlineData("Concordant Crossroads")]
    [InlineData("Champion of Lambholt")]
    [InlineData("Confiscate")]
    [InlineData("Felidar Retreat")]
    [InlineData("Miren, the Moaning Well")]
    [InlineData("Hissing Iguanar")]
    [InlineData("Great Oak Guardian")]
    [InlineData("Relic of Progenitus")]
    [InlineData("Slate of Ancestry")]
    [InlineData("Voice of Many")]
    [InlineData("Aura Mutation")]
    [InlineData("Trostani Discordant")]
    [InlineData("Prison Term")]
    [InlineData("Genesis")]
    [InlineData("Rhystic Study")]
    [InlineData("Rootborn Defenses")]
    [InlineData("Ghostly Prison")]
    [InlineData("Avatar of Woe")]
    [InlineData("Compulsive Research")]
    [InlineData("Edge of Autumn")]
    [InlineData("Wrath of God")]
    [InlineData("Find // Finality")]
    [InlineData("Sheoldred, the Apocalypse")]
    public void FullyRead(string card)
    {
        var info = TestGame.Info(card);
        Assert.All(info.Abilities.Concat(info.Other?.Abilities ?? []), a =>
        {
            Assert.True(a.Supported, $"not read: {a.Text}");
            Assert.Null(a.ByHand);
        });
    }

    [Fact]
    public void WildMongrel_PumpAndColorChange()
    {
        var ab = TestGame.AbilityOf("Wild Mongrel", "Discard a card");
        Assert.True(ab.Supported);
        Assert.Empty(ab.ByHand ?? []);
        Assert.Contains(ab.Effects, e => e is BecomeColorEffect { Card.Self: true, EndOfTurn: true, Slot: 1 });
        Assert.Contains(ab.Effects, e => e is PumpEffect { P: 1, T: 1 });
    }

    /// <summary>"that many" is how much damage only on damage triggers; elsewhere it's a count the parser doesn't keep.</summary>
    [Theory]
    [InlineData("Day of the Dragons", "When this enchantment enters")]
    [InlineData("Vengeful Regrowth", "Return up to three")]
    public void ThatMany_OutsideDamageTriggers_StaysByHand(string card, string ability)
    {
        var ab = TestGame.AbilityOf(card, ability);
        Assert.Contains(ab.ByHand ?? [], t => t.Contains("that many"));
        Assert.DoesNotContain(ab.Effects, e => e is TokenEffect);
    }

    [Fact]
    public void HornetNest_ThatManyIsTheDamage()
    {
        var ab = TestGame.AbilityOf("Hornet Nest", "Whenever this creature is dealt damage");
        Assert.Equal(TriggerEvent.IsDealtDamage, ab.Trigger!.Event);
        Assert.Contains(ab.Effects, e => e is TokenEffect { N: -1 });
    }

    /// <summary>Ever After: "Put Ever After on the bottom" is the spell itself, not the creatures it returned.</summary>
    [Fact]
    public void EverAfter_SelfOnBottom_IsNotReadAsTheReturnedCards()
    {
        var ab = TestGame.Info("Ever After").Abilities[0];
        Assert.DoesNotContain(ab.Effects, e => e is MoveEffect { To: Zone.Library, What.Slot: >= 0 });
    }

    [Fact]
    public void PathToExile_SearchIsTheOtherPlayers()
    {
        var ab = TestGame.Info("Path to Exile").Abilities[0];
        Assert.Contains(ab.Effects, e => e is EachSearchEffect { Who: Who.ControllerOf, Optional: true });
    }

    [Fact]
    public void Terror_CantBeRegenerated()
    {
        Assert.Contains(TestGame.Info("Terror").Abilities[0].Effects, e => e is MoveEffect { Destroy: true, NoRegen: true });
        Assert.Contains(TestGame.Info("Wrath of God").Abilities[0].Effects, e => e is DestroyAllEffect { NoRegen: true });
    }

    [Fact]
    public void Hinder_AsksTopOrBottom()
    {
        var ab = TestGame.Info("Hinder").Abilities[0];
        var counter = Assert.Single(ab.Effects.OfType<CounterSpellEffect>());
        Assert.NotNull(counter.LibrarySlot);
        Assert.Equal(["top", "bottom"], ab.Choices[counter.LibrarySlot!.Value].Labels!);
    }

    [Fact]
    public void Genesis_TriggersOnlyFromTheGraveyard()
    {
        var ab = TestGame.AbilityOf("Genesis", "At the beginning of your upkeep");
        Assert.True(ab.FromGraveyard);
        Assert.True(ab.Optional);
    }

    [Fact]
    public void SacrificeUnless_SkippingSacrifices()
    {
        foreach (var card in new[] { "Rupture Spire", "Treva's Ruins", "Court Hussar" })
        {
            var ab = TestGame.Info(card).Abilities.Single(a => a.Text.Contains("sacrifice it unless"));
            Assert.Equal([typeof(SacrificeSelfEffect)], ab.OnSkip!.Select(e => e.GetType()));
        }
    }

    [Fact]
    public void FelidarRetreat_LandfallIsModal()
    {
        var ab = Assert.Single(TestGame.Info("Felidar Retreat").Abilities);
        Assert.Equal(TriggerEvent.Enters, ab.Trigger!.Event);
        var modes = Assert.Single(ab.Effects.OfType<ModesEffect>());
        Assert.Equal(2, modes.Modes.Length);
    }
}
