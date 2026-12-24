using System.Runtime.CompilerServices;

namespace MagicTable.Tests;

/// <summary>
/// One test for each card in DeckCards.txt (cards of the saved decks): the game supports everything the card says
/// (<see cref="CardCoverage"/>). Tools/deckcards.cs adds a card once it has no gaps, and lists the others in
/// deck_card_gaps.tsv. The text comes from the card's file in CardRules/generated, so no card database is needed.
/// This checks that every line is read and has rules, not that the rules play out right: the other tests do that.
/// </summary>
public class DeckCardTests
{
    private static string Here([CallerFilePath] string here = "") => Path.GetDirectoryName(here)!;

    public static TheoryData<string> Cards() =>
        new(File.ReadAllLines(Path.Combine(Here(), "DeckCards.txt")).Where(l => l.Trim() != ""));

    [Theory]
    [MemberData(nameof(Cards))]
    public void Every_ability_is_supported(string card)
    {
        var path = Path.Combine(Here(), "../MagicTable/CardRules/generated", CardRulesFile.FileName(card));
        Assert.True(File.Exists(path), $"{card} has no file in CardRules/generated: run Tools/deckcards.cs");
        var saved = CardRulesFile.FromJson(File.ReadAllText(path)).Card;
        Assert.Equal(card, saved.Name);
        var gaps = CardCoverage.Gaps(saved.ToSummary());
        Assert.True(gaps.Length == 0, $"{card} isn't fully supported:\n{string.Join("\n", gaps)}");
    }

    private static string[] Gaps(string card) => CardCoverage.Gaps(TestCards.Cards[card]);

    private static string[] Gaps(string type, string text) =>
        CardCoverage.Gaps(TestCards.Cards["Grizzly Bears"] with { Name = "Test Card", Type = type, Text = text });

    [Fact]
    public void Coverage_accepts_cards_that_are_fully_read()
    {
        Assert.Empty(Gaps("Grizzly Bears"));
        Assert.Empty(Gaps("Serra Angel")); // keywords
        Assert.Empty(Gaps("Spoils of Adventure"));
        Assert.Empty(Gaps("Blasphemous Act"));
        Assert.Empty(Gaps("Wake the Dead"));
        Assert.Empty(Gaps("Instant", "Cast this spell only during combat.\nDraw a card."));
        Assert.Empty(Gaps("Nezumi Graverobber // Nighteyes the Desecrator")); // both halves
        Assert.Empty(Gaps("Forest")); // reminder text only
        Assert.Empty(Gaps("Land", "{T}: Add {W}, {U}, or {B}."));
        Assert.Empty(Gaps("Land", "{T}: Add {B}.\n{T}: Add {R}. Activate only if you control a Swamp or a Mountain.")); // Blazemire Verge
        Assert.Empty(Gaps("Creature — Elf", "First strike, protection from red"));
        Assert.Empty(Gaps("Creature — Elf", "If an opponent controls an Island and you control a Forest, you may cast this spell without paying its mana cost.")); // Rushwood Legate
    }

    /// <summary>Text the parser takes without a word, though the game does nothing with it.</summary>
    [Theory]
    [InlineData("Creature — Elf", "Echo {X}", "! Echo {X}")]
    [InlineData("Instant", "Exile target creature. Return it to its owner's hand at the beginning of the next end step.", "~ Return it to its owner's hand at the beginning of the next end step.")]
    [InlineData("Creature — Elf", "Echo—Celebrate an opponent.", "! Echo—Celebrate an opponent.")]
    [InlineData("Creature — Elf", "Flying, banding", "! banding")]
    [InlineData("Instant", "Cast this spell only during combat after blockers are declared.\nDraw a card.", "! Cast this spell only during combat after blockers are declared.")]
    [InlineData("Instant", "Draw a card.\nRecover—Discard a card.", "~ Recover—Discard a card.")]
    [InlineData("Instant", "Draw a card.\nRecover {X}{B}", "! Recover {X}{B}")]
    [InlineData("Instant", "Draw a card.\nFuse", "! Fuse")] // no other half
    [InlineData("Creature — Elf", "Vanishing—Discard a card.", "! Vanishing—Discard a card.")]
    [InlineData("Creature — Elf", "Fading X", "! Fading X")]
    [InlineData("Creature — Elf", "Cycling—Discard a card.", "! Cycling—Discard a card.")]
    [InlineData("Creature — Elf", "Shadow, banding", "! banding")]
    [InlineData("Creature — Elf", "Shadow {2}", "! Shadow {2}")]
    [InlineData("Creature — Elf", "Undying {2}", "! Undying {2}")]
    [InlineData("Creature — Elf", "Evoke—Celebrate an opponent.", "! Evoke—Celebrate an opponent.")]
    [InlineData("Instant", "Draw a card.\nFlashback—{1}{R}, Behold three Elementals.", "! Flashback—{1}{R}, Behold three Elementals.")]
    [InlineData("Instant", "Draw a card.\nFlashback—{R}{R}, Discard X cards.", "! Flashback—{R}{R}, Discard X cards.")]
    [InlineData("Sorcery", "As an additional cost to cast this spell, pay 5 life or pay {2}.\nDraw a card.", "! As an additional cost to cast this spell, pay 5 life or pay {2}.")]
    [InlineData("Sorcery", "As an additional cost to cast this spell, pay X life or X speed.\nDraw a card.", "! As an additional cost to cast this spell, pay X life or X speed.")]
    [InlineData("Creature — Elf", "Morph—Discard a card.", "! Morph—Discard a card.")]
    [InlineData("Creature — Elf", "Morph {X}{B}{B}", "! Morph {X}{B}{B}")]
    [InlineData("Instant", "Buyback—Pay 3 life, Discard a card at random.\nDraw a card.", "~ Buyback—Pay 3 life, Discard a card at random.")]
    [InlineData("Instant", "Kicker {2}\nBuyback {4}\nDraw a card.", "! Buyback {4}")]
    [InlineData("Creature — Elf", "Squad {X}", "! Squad {X}")]
    [InlineData("Creature — Elf", "Squad—Celebrate an opponent.", "! Squad—Celebrate an opponent.")]
    [InlineData("Creature — Elf", "Kicker {1}\nSquad—{1}, Discard a card at random.", "! Squad—{1}, Discard a card at random.")]
    [InlineData("Creature — Elf", "Opponent dredge 4", "! Opponent dredge 4")]
    [InlineData("Creature — Elf", "You may choose not to untap this creature during your untap step. If you do, put a pause counter on it, then you lose 1 life for each pause counter on it.",
        "! You may choose not to untap this creature during your untap step. If you do, put a pause counter on it, then you lose 1 life for each pause counter on it.")]
    [InlineData("Creature — Elf", "Made-up keyword", "! Made-up keyword")]
    [InlineData("Creature — Elf", "Extort {2}", "! Extort {2}")]
    [InlineData("Instant", "If you control two or more green permanents that share an artist, you may cast this spell without paying its mana cost.\nDraw a card.",
        "! If you control two or more green permanents that share an artist, you may cast this spell without paying its mana cost.")]
    [InlineData("Instant", "Undaunted {2}\nDraw a card.", "! Undaunted {2}")]
    [InlineData("Land", "{T}, Sacrifice a creature: Add {B}{B}. Spend this mana only to cast Elf spells.", "! {T}, Sacrifice a creature: Add {B}{B}. Spend this mana only to cast Elf spells.")]
    [InlineData("Land", "{T}, Sacrifice a creature, Exile a card you own: Add {B}{B}.", "! {T}, Sacrifice a creature, Exile a card you own: Add {B}{B}.")]
    [InlineData("Artifact", "{1}, {T}: Add {B}{G}. Spend this mana only to cast Elf spells.", "! {1}, {T}: Add {B}{G}. Spend this mana only to cast Elf spells.")]
    [InlineData("Land", "{T}, Pay 2 life, Tap X untapped tokens you control: Add X mana in any combination of colors.", "! {T}, Pay 2 life, Tap X untapped tokens you control: Add X mana in any combination of colors.")]
    [InlineData("Land", "{T}, Tap an untapped creature you control: Add one mana of any color. Spend this mana only to cast Elf spells.", "! {T}, Tap an untapped creature you control: Add one mana of any color. Spend this mana only to cast Elf spells.")]
    [InlineData("Creature — Elf", "{T}: Add X mana of any one color, where X is the greatest toughness among other creatures you control.",
        "~ {T}: Add X mana of any one color, where X is the greatest toughness among other creatures you control.")]
    [InlineData("Creature — Elf", "{T}: Add X {G} or X {W}, where X is the number of other creatures you control.",
        "! {T}: Add X {G} or X {W}, where X is the number of other creatures you control.")]
    // A condition that isn't understood; and more mana than another ability, of another color.
    [InlineData("Land", "{T}: Add {C}.\n{T}: Add {W} or {B}. Activate only if you control a Swamp named Bob.", "~ {T}: Add {W} or {B}. Activate only if you control a Swamp named Bob.")]
    [InlineData("Land", "{T}: Add {C}.\n{T}: Add {G}{G}. Activate only if you control a Forest.", "~ {T}: Add {G}{G}. Activate only if you control a Forest.")]
    [InlineData("Land", "{T}: Add {U}. If you played a land this turn, add {B} instead.", "~ {T}: Add {U}. If you played a land this turn, add {B} instead.")]
    [InlineData("Land", "{T}: Add {C}. If you control creatures named Mine Worker and Power Plant Worker, add {C}{C}{C} instead.", "~ {T}: Add {C}. If you control creatures named Mine Worker and Power Plant Worker, add {C}{C}{C} instead.")]
    [InlineData("Artifact", "{1}, {T}, Discard a card: Add {B}{G}.", "~ {1}, {T}, Discard a card: Add {B}{G}.")]
    [InlineData("Creature — Elf", "{T}: Add one mana of any type that a land you control could produce. If this creature has a +1/+1 counter on it, add three mana of that type instead.",
        "~ {T}: Add one mana of any type that a land you control could produce. If this creature has a +1/+1 counter on it, add three mana of that type instead.")]
    [InlineData("Land", "{T}, Pay 2 life: Add {C}. If that mana is spent on an instant or sorcery spell, that spell can't be countered.",
        "~ {T}, Pay 2 life: Add {C}. If that mana is spent on an instant or sorcery spell, that spell can't be countered.")]
    [InlineData("Artifact", "{T}, Untap a tapped land an opponent controls: Add one mana of any type that land could produce.",
        "! {T}, Untap a tapped land an opponent controls: Add one mana of any type that land could produce.")]
    [InlineData("Instant", "This spell costs {1} less to cast for each creature you attacked with this turn.\nDraw a card.",
        "! This spell costs {1} less to cast for each creature you attacked with this turn.")]
    // Only one of them is counted.
    [InlineData("Creature — Elf", "This spell costs {1} less to cast for each creature in your party.\nThis spell costs {1} less to cast for each creature on the battlefield.",
        "! This spell costs {1} less to cast for each creature on the battlefield.")]
    [InlineData("Instant", "This spell costs {G} less to cast for each creature in your party.\nDraw a card.",
        "! This spell costs {G} less to cast for each creature in your party.")]
    [InlineData("Land", "{T}: Add {G}. When that mana is spent to activate an ability, scry 1.", "~ {T}: Add {G}. When that mana is spent to activate an ability, scry 1.")]
    [InlineData("Creature — Elf", "Whenever one or more creatures you control of the chosen type deal combat damage to a player, draw a card.",
        "! Whenever one or more creatures you control of the chosen type deal combat damage to a player, draw a card.")]
    [InlineData("Creature — Elf", "You may cast spells from the top of your library by removing a counter from a creature you control in addition to paying their other costs.",
        "! You may cast spells from the top of your library by removing a counter from a creature you control in addition to paying their other costs.")]
    // Cast there and then, for nothing: not a permission that lasts.
    [InlineData("Creature — Elf", "When this creature enters, exile the top card of your library. If it's a land card, create a 2/2 white Ox creature token. Otherwise, you may cast it without paying its mana cost.",
        "! When this creature enters, exile the top card of your library. If it's a land card, create a 2/2 white Ox creature token. Otherwise, you may cast it without paying its mana cost.")]
    // Without what turns it face up, it isn't Illusionary Mask's.
    [InlineData("Artifact", "{X}: You may choose a creature card in your hand whose mana cost could be paid by some amount of, or all of, the mana you spent on {X}. If you do, you may cast that card face down as a 2/2 creature spell without paying its mana cost. Activate only as a sorcery.",
        "! {X}: You may choose a creature card in your hand whose mana cost could be paid by some amount of, or all of, the mana you spent on {X}. If you do, you may cast that card face down as a 2/2 creature spell without paying its mana cost. Activate only as a sorcery.")]
    [InlineData("Enchantment", "Whenever you cast an outlaw spell with three targets, copy that spell.", "! Whenever you cast an outlaw spell with three targets, copy that spell.")]
    // A named token with more than keywords.
    [InlineData("Creature — Elf", "When this creature enters, create Vecna, a legendary 8/8 black Zombie God creature token with indestructible and all triggered abilities of the exiled cards.",
        "! When this creature enters, create Vecna, a legendary 8/8 black Zombie God creature token with indestructible and all triggered abilities of the exiled cards.")]
    // A copy with another name.
    [InlineData("Creature — Elf", "{1}: This creature becomes a copy of target creature, except its name is Lazav and it has this ability.", "! {1}: This creature becomes a copy of target creature, except its name is Lazav and it has this ability.")]
    [InlineData("Land", "As long as you control the biggest land, lands you control have \"{T}: Add one mana of any color.\"",
        "! As long as you control the biggest land, lands you control have \"{T}: Add one mana of any color.\"")]
    // Only the next turn's upkeep, whoever's it is.
    [InlineData("Instant", "Draw a card at the beginning of your next upkeep.", "! Draw a card at the beginning of your next upkeep.")]
    // Not a mana cost.
    [InlineData("Creature — Elf", "Whenever you or a permanent you control becomes the target of a spell or ability an opponent controls, counter that spell or ability unless that player pays 4 life.",
        "! Whenever you or a permanent you control becomes the target of a spell or ability an opponent controls, counter that spell or ability unless that player pays 4 life.")]
    [InlineData("Creature — Elf", "Each creature you control that's a token or a Rabbit gets +1/+1.", "! Each creature you control that's a token or a Rabbit gets +1/+1.")]
    [InlineData("Creature — Elf", "When this creature enters, create a token that's a copy of target creature, except it's a Food artifact and it loses all other card types.",
        "! When this creature enters, create a token that's a copy of target creature, except it's a Food artifact and it loses all other card types.")]
    [InlineData("Creature — Elf", "Flying\n—\nHaste", "! (back face) Haste")]
    // Not flipping a card.
    [InlineData("Artifact", "{2}, {T}: Flip a coin. If you win the flip, destroy all nonland permanents.", "! {2}, {T}: Flip a coin. If you win the flip, destroy all nonland permanents.")]
    public void Coverage_reports_text_the_parser_skips(string type, string text, string gap) =>
        Assert.Equal([gap], Gaps(type, text));

    [Theory]
    [InlineData("Flying", "Flying, banding", "! banding")]
    [InlineData("{1}{B}: Exile target card from an opponent's graveyard. If only lands are in that graveyard, flip this creature.", "Flying", "~ If only lands are in that graveyard, flip this creature.")]
    [InlineData("{1}: Target opponent loses 1 life. If no cards are in that graveyard, flip this creature.", "Flying", "~ If no cards are in that graveyard, flip this creature.")]
    public void Coverage_checks_both_halves_of_a_flip_card(string normal, string flipped, string gap) =>
        Assert.Equal([gap], CardCoverage.Gaps(TestCards.Cards["Nezumi Graverobber // Nighteyes the Desecrator"] with { Name = "Test Card // Other Card", Text = normal + "\n—\n" + flipped }));
}
