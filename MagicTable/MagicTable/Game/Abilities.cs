using System.Text.RegularExpressions;

namespace MagicTable.Game;

/// <summary>
/// "Search your library for a basic land card, put it onto the battlefield tapped, then shuffle": fetch lands,
/// Cultivate, Grim Tutor, Buried Alive, typecycling... One sentence of an effect (<see cref="SearchEffect"/>).
/// </summary>
/// <param name="Text">What it searches for, as printed ("a basic land", "an Island or Swamp").</param>
/// <param name="Reveal">Found cards are shown (named in the log) even when going into the hand.</param>
/// <param name="Tapped">Found cards enter the battlefield tapped.</param>
/// <param name="Basic">Only basic cards.</param>
/// <param name="Types">The card must have one of these words in its type line ("Land", "Forest"); empty = any card.</param>
/// <param name="Count">How many it may find (always "up to": failing to find is allowed).</param>
/// <param name="To">Battlefield, Hand or Graveyard.</param>
/// <param name="Split">Cultivate / Kodama's Reach: the first one onto the battlefield tapped, the rest into the hand.</param>
/// <param name="UntapIfFourLands">Fabled Passage: untap it if you control four or more lands.</param>
/// <param name="GainLife">Life gained afterwards (the Capenna sacrifice lands).</param>
public record SearchAbility(string Text, bool Reveal, bool Tapped, bool Basic, string[] Types, int Count, Zone To,
    bool Split = false, bool UntapIfFourLands = false, int GainLife = 0)
{
    /// <summary>Archdruid's Charm: "Put it onto the battlefield tapped if it's a land card. Otherwise, put it into your
    /// hand.": a land found goes onto the battlefield tapped, anything else to the hand (<see cref="To"/>).</summary>
    public bool LandsToBattlefield { get; init; }
    /// <summary>Vivien, Monsters' Advocate: "a creature card with lesser mana value": at most this mana value.</summary>
    public int? MaxManaValue { get; init; }
    /// <summary>Hibernation's End: "with mana value equal to the number of age counters on this enchantment": exactly as
    /// many as the source has of this kind.</summary>
    public string? ManaValueCounters { get; init; }
    /// <summary>Partner with: "a card named Virtus the Veiled" (its front face's name).</summary>
    public string? Name { get; init; }

    private static readonly Regex Sentence = new(
        @"^search your library for (?<what>.+?) cards?(?: that share a land type| with [^,]+)?, " +
        @"(?<reveal>reveal (?:it|them|that card|those cards), )?" +
        @"(?:put (?:it|them|that card|those cards) (?<dest>onto the battlefield|into your hand|into your graveyard)(?<tapped> tapped)?(?: under your control)?" +
        @"|(?<split>put one onto the battlefield tapped and the other into your hand))" +
        @", then shuffle(?<rest>.*)$", RegexOptions.IgnoreCase);

    // Enlightened Tutor: "search your library for an artifact or enchantment card, reveal it, then shuffle and put that card on top".
    private static readonly Regex OnTop = new(
        @"^search your library for (?<what>.+?) cards?, (?<reveal>reveal (?:it|that card), )?then shuffle and put that card on top$", RegexOptions.IgnoreCase);

    /// <summary>One sentence ("search your library for ..., then shuffle[ and you gain 1 life]"), or null.</summary>
    public static SearchAbility? Parse(string sentence)
    {
        if (OnTop.Match(sentence.Trim().TrimEnd('.')) is { Success: true } top && !top.Groups["what"].Value.StartsWith("any number"))
        {
            var w = top.Groups["what"].Value;
            return new SearchAbility(w, top.Groups["reveal"].Success, false, Regex.IsMatch(w, @"\bbasic\b"), TypesOf(w), 1, Zone.Library);
        }
        var m = Sentence.Match(sentence.Trim().TrimEnd('.'));
        if (!m.Success) return null;
        var what = m.Groups["what"].Value;
        // Type words: capitalized subtypes ("Forest", "God") and card types in lower case. "a card": any.
        var types = TypesOf(what);
        // Nissa, The World Tree: "any number of Forest cards": as many as there are.
        if (what.StartsWith("any number") && (types.Length == 0 || m.Groups["split"].Success)) return null;
        var count = what.StartsWith("any number") ? 250
            : Regex.Match(what, @"up to (\w+)") is { Success: true } upTo ? Math.Max(1, Parser.Number(upTo.Groups[1].Value) ?? 1)
            : what.Contains(" and ") ? 2 // "a Forest card and a Plains card", "an Aura card and/or an Equipment card"
            : 1;
        var rest = m.Groups["rest"].Value;
        return new SearchAbility(
            Text: what,
            Reveal: m.Groups["reveal"].Success,
            Tapped: m.Groups["tapped"].Success,
            Basic: Regex.IsMatch(what, @"\bbasic\b"),
            Types: types,
            Count: count,
            To: m.Groups["split"].Success ? Zone.Battlefield
                : m.Groups["dest"].Value switch { "into your hand" => Zone.Hand, "into your graveyard" => Zone.Graveyard, _ => Zone.Battlefield },
            Split: m.Groups["split"].Success,
            GainLife: Regex.Match(rest, @"you gain (\d+) life") is { Success: true } gain ? int.Parse(gain.Groups[1].Value) : 0)
        {
            ManaValueCounters = Regex.Match(sentence, @" with mana value equal to the number of (\S+) counters on (?:this \w+|it),") is { Success: true } mvc ? mvc.Groups[1].Value : null,
        };
    }

    private static string[] TypesOf(string what) =>
        Regex.Matches(what, @"\b(?:[A-Z][a-z]+|land|artifact|creature|enchantment|instant|sorcery|planeswalker|battle)\b")
            .Select(t => t.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Whether this card has the type and name searched for.</summary>
    public bool Finds(GameCard card) =>
        (Finds(card.FrontType) || !Basic && Rules.IsChangeling(card) && Types.Any(CardFilter.IsCreatureType)) && (Name == null || card.Id.Name.Split(" // ")[0] == Name);

    /// <summary>Whether a card with this type line can be found.</summary>
    public bool Finds(string type) =>
        (!Basic || Regex.IsMatch(type, @"\bBasic\b")) &&
        (Types.Length == 0 || Types.Any(t => Regex.IsMatch(type, $@"\b{Regex.Escape(t)}\b", RegexOptions.IgnoreCase)));
}
