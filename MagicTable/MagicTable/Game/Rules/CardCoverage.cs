using System.Text.Json;
using System.Text.RegularExpressions;
using MagicTable.API;
using MagicTable.Cards;

namespace MagicTable.Game;

/// <summary>
/// What a card's text says that the game doesn't do, for Tools/deckcards.cs and the DeckCardTests. Stricter than
/// <see cref="Ability.Supported"/>, which only knows about text the parser made an ability of: the parser takes keyword
/// lines ("Banding"), mana abilities and casting costs without making one, and doesn't read back faces. Here every
/// printed line has to be accounted for, by a supported ability or by a rule below; one that isn't is a gap.
/// </summary>
public static class CardCoverage
{
    /// <summary>Keywords without a number or cost that the engine acts on. Being in the parser's lists isn't enough: add one
    /// here when the engine does what it says (a keyword the parser makes an ability of doesn't need to be here).</summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "flying", "reach", "deathtouch", "trample", "haste", "vigilance", "lifelink", "menace", "hexproof", "indestructible",
        "first strike", "double strike", "defender", "shroud", "forestwalk", "swampwalk", "islandwalk", "mountainwalk",
        "plainswalk", "intimidate", "fear", "skulk", "decayed", "devoid", "prowess", "infect", "changeling", "convoke",
        "exploit", "enlist", "training", "evolve", "ascend", "storm", "split second", "umbra armor", "totem armor", "flash",
        "paradigm", "extort", "undaunted", "shadow", "undying", "persist",
        "partner", // only about building the deck
    };

    /// <summary>Tap abilities the mana bar and the automatic payment do exactly. Other mana lines are taken as "one mana
    /// of its colors", without their cost, condition or amount ("{T}: Add three mana of any one color").</summary>
    private static readonly Regex[] ExactMana =
    [
        new(@"^\{T\}: Add \{\w\}(?:(?:, \{\w\})*,? or \{\w\})?\.$"), // "Add {W}, {U}, or {B}."
        new(@"^\{T\}: Add (?:\{\w\}){2,}\.$"), // "Add {C}{C}."
        // Any color, not just the commander's: the deck has no use for the others.
        new(@"^\{T\}: Add one mana of (?:any color|any color in your commander's color identity|the chosen color)\.$"),
        new(@"^\{T\}, Pay 1 life: Add \{\w\}\.$"),
        // CardInfo.ManaFromLands (LandManaSource reads the same wordings).
        new(@"^\{T\}(?:, Pay 1 life)?: Add one mana of any (?:color|type) that a (?:land|basic land|Gate) (?:you control|an opponent controls) could produce\.$"),
        new(@"^\{T\}: Add \{\w\}(?: or \{\w\})?\. This (?:land|artifact|creature) deals 1 damage to you\.$"),
        new(@"^\{T\}: Add \{\w\} for each \S+ counter on this \w+\.$"),
        new(@"^(?:\{T\}, )?Sacrifice this \w+: Add (?:\{\w\}|one mana of any color)\.$"),
    ];

    /// <summary>The gaps, as Tools/deckgaps.cs writes them: "! text" for what isn't done at all, "~ text" for what is
    /// done only partly (the rest is by hand, or it makes mana but not as printed). Empty: all of the card is supported.
    /// Hand-written rules (CardRules/manual) are taken at their word: only their own abilities are checked.</summary>
    public static string[] Gaps(CardSummary c)
    {
        var info = GameApi.InfoFrom(c);
        var gaps = AbilityGaps(info).Concat(info.Other is { } o ? AbilityGaps(o) : []).Concat(info.Flip is { } f ? AbilityGaps(f) : []).ToList();
        if (CardRulesFile.Manual(c.Name) == null)
        {
            var faces = (c.Text ?? "").Split("\n—\n");
            gaps.AddRange(LineGaps(info, faces[0]));
            // The second half of a split card or a flip card has rules of its own; any other back face has none (Rules.Abilities).
            if (faces.Length > 1 && info.Other != null) gaps.AddRange(LineGaps(info.Other with { Fused = info.Fused }, faces[1]));
            else if (faces.Length > 1 && info.Flip != null) gaps.AddRange(LineGaps(info.Flip, faces[1]));
            else gaps.AddRange(faces.Skip(1).SelectMany(Lines).Select(l => "! (back face) " + l));
        }
        return gaps.Distinct().ToArray();
    }

    private static IEnumerable<string> AbilityGaps(CardInfo info)
    {
        foreach (var a in info.Abilities)
        {
            if (!a.Supported) yield return "! " + a.Text;
            else
                foreach (var e in a.Effects.SelectMany(GameApi.EachEffect).OfType<ByHandEffect>())
                    yield return "~ " + e.Text;
        }
    }

    private static IEnumerable<string> Lines(string text) => text.Split('\n').Select(l => Parser.StripReminder(l).Trim()).Where(l => l != "");

    /// <summary>The lines of a face that no ability has and no rule below explains.</summary>
    private static IEnumerable<string> LineGaps(CardInfo info, string text)
    {
        var lines = Lines(text).ToArray();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            // "Choose one —": each of its bullets is checked.
            if (i + 1 < lines.Length && lines[i + 1].StartsWith('•') && Regex.IsMatch(line, @"\bchoose\b", RegexOptions.IgnoreCase)) continue;
            if (HasAbility(info, line) || Explained(info, line)) continue;
            // A list of keywords: only the ones not done.
            var parts = line.TrimEnd('.').Split(", ");
            if (parts.Length > 1 && parts.Any(p => Explained(info, p)))
                foreach (var p in parts.Where(p => !Explained(info, p))) yield return "! " + p;
            else yield return (Regex.IsMatch(line, @"^[^:""]*\{T\}[^:""]*: Add ") && info.Produces != "" ? "~ " : "! ") + line;
        }
    }

    /// <summary>Whether an ability was made of the line (<see cref="AbilityGaps"/> says if it isn't supported).</summary>
    private static bool HasAbility(CardInfo info, string line)
    {
        line = line.TrimStart('•', ' ');
        // The parser leaves out "Landfall — " and "8+ | ".
        var bare = Regex.Replace(Regex.Replace(line, @"^\d+\+ \| ", ""), @"^[A-Z0-9][\w'!,. -]{0,40} — (?=\S)", "");
        // A sentence may be part of a longer text (a spell's lines are one ability); keywords have to match whole.
        return line.EndsWith('.') || line.EndsWith('"')
            ? info.Abilities.Any(a => a.Text.Contains(line) || a.Text.Contains(bare))
            : info.Abilities.Any(a => a.Text == line || a.Text == bare || a.Text.Contains("• " + line));
    }

    /// <summary>As JSON: a filter's arrays aren't equal by value.</summary>
    private static bool Same(CostLessPer? a, CostLessPer b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

    /// <summary>Lines the parser reads into something other than an ability.</summary>
    private static bool Explained(CardInfo info, string line)
    {
        if (Keywords.Contains(line)) return true;
        bool Is(string pattern) => Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase);
        // With a number, a cost or a quality.
        if (Is(@"^protection from [\w ]+$")) return info.Keywords.Contains("protection from " + line["protection from ".Length..]);
        if (Is(@"^ward \{\d+\}$") || Is(@"^(?:poisonous|afflict) \d+$")) return true;
        if (info.Abilities.Any(a => a.Text.Equals(line, StringComparison.OrdinalIgnoreCase))) return true; // "backup 1, backup 1"
        // Both halves together, all of it: not one the game can only do by itself.
        if (Is(@"^Fuse$")) return info.Fused is { Supported: true } fused && !fused.Effects.SelectMany(GameApi.EachEffect).Any(e => e is ByHandEffect);
        if (Is(@"^Flashback\b")) return info.Flashback != null;
        if (Is(@"^Miracle\b")) return info.Miracle != null;
        if (Is(@"^Dredge \d+$")) return info.Dredge > 0;
        if (Is(@"^Foretell\b")) return info.Foretell != null;
        if (Is(@"^Evoke\b")) return info.Evoke != null;
        if (Is(@"^(?:Mega)?morph\b")) return info.Morph != null;
        if (Is(@"^Suspend\b")) return info.Suspend != null;
        if (Is(@"^Escape—")) return info.Escape != null;
        if (Is(@"^(?:Kicker|Multikicker|Replicate|Gift)\b")) return info.Kicker is { Buyback: false, Squad: false };
        if (Is(@"^Buyback(?: \{|—)")) return info.Kicker is { Buyback: true };
        if (Is(@"^Squad(?: \{|—)")) return info.Kicker is { Squad: true };
        if (Is(@"^Affinity for\b")) return info.AffinityFor is { Loose: false };
        if (Parser.CostLessOf(line) is { } costLess) return Same(info.CostLess, costLess);
        // How it may be cast.
        if (Is(@"^If you control a commander, you may cast this spell without paying its mana cost\.$")) return info.FreeIfCommander;
        if (FreeIfLands.Parse(line) is { } freeLands) return info.FreeIfLands == freeLands;
        if (CastTiming.Parse(line) is { } timing) return info.CastTiming == timing;
        if (SpellLifeCost.Parse(line) is { } lifeCost) return info.LifeCost == lifeCost;
        if (Regex.Match(line, @"^As an additional cost to cast this spell, (?<s>sacrifice an? [\w ]+\.)$") is { Success: true } sac)
            return info.Abilities.Any(a => a.Kind == AbilityKind.Spell && a.Text.StartsWith(sac.Groups["s"].Value, StringComparison.OrdinalIgnoreCase));
        // Mana.
        if (info.ManaInstead != null && ManaInstead.Parse(line) != null) return true; // Leafkin Druid
        if (info.ManaIf.Any(i => i.Line == line)) return true; // Tainted Field
        if (line.Contains("Spend this mana only")) return info.SpendOnly != null && (info.SpendOnlyUncounterable || !line.Contains("can't be countered"));
        // Path of Ancestry: the mana, and a trigger made of the rest (AbilityGaps says if that isn't supported).
        if (Regex.Match(line, @"^(?<mana>\{T\}: Add [^.]+\.) (?<when>When that mana is spent to cast .+)$") is { Success: true } spent)
            return ExactMana.Any(r => r.IsMatch(spent.Groups["mana"].Value))
                && info.Abilities.Any(a => a.Trigger?.Event == TriggerEvent.ManaSpent && a.Text == spent.Groups["when"].Value);
        return ExactMana.Any(r => r.IsMatch(line));
    }
}
