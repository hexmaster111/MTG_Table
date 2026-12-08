using System.Text.RegularExpressions;

namespace MagicTable.Game;

/// <summary>
/// What the game knows about a card's printed face, worked out once when the game is set up.
/// </summary>
/// <param name="Type">MTGJson type line ("" when unknown).</param>
/// <param name="Power">Printed power, e.g. "3", "*", "1+*"; double-faced cards are "front // back". Null if none.</param>
/// <param name="Produces">Mana it can tap for, WUBRG order plus C for colorless; "*" = any color; "" = none.</param>
public record CardInfo(string Type, string? Power = null, string? Toughness = null, string Produces = "")
{
    public static readonly CardInfo Unknown = new("");

    private static readonly Regex AddClause = new(@"\bAdd ((?:\{[WUBRGC]\}|,| |or)+)", RegexOptions.Compiled);
    private static readonly Regex Symbol = new(@"\{([WUBRGC])\}", RegexOptions.Compiled);

    private static readonly (string LandType, char Color)[] BasicTypes =
        [("Plains", 'W'), ("Island", 'U'), ("Swamp", 'B'), ("Mountain", 'R'), ("Forest", 'G')];

    /// <summary>Mana a card taps for, from its type line (basic land types) and rules text ("Add {G} or {U}.").</summary>
    public static string ManaOf(string type, string? text)
    {
        var colors = new HashSet<char>();
        foreach (var (landType, color) in BasicTypes)
            if (Regex.IsMatch(type, $@"\b{landType}\b"))
                colors.Add(color);
        if (text != null)
        {
            if (Regex.IsMatch(text, @"Add (one mana|.{0,20}mana) of any (one )?colou?r", RegexOptions.IgnoreCase)) return "*";
            foreach (Match m in AddClause.Matches(text))
            foreach (Match s in Symbol.Matches(m.Groups[1].Value))
                colors.Add(s.Groups[1].Value[0]);
        }
        return string.Concat("WUBRGC".Where(colors.Contains));
    }

    /// <summary>"2/2 Zombie" -> ("2", "2") for tokens typed by name.</summary>
    public static (string? Power, string? Toughness) StatsFromName(string name)
    {
        var m = Regex.Match(name, @"(?:^|\s)(\d+)/(\d+)(?:\s|$)");
        return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : (null, null);
    }

    /// <summary>One face of a "front // back" value.</summary>
    public static string? Face(string? joined, bool back)
    {
        if (joined == null) return null;
        var parts = joined.Split(" // ");
        var v = back ? (parts.Length > 1 ? parts[1] : null) : parts[0];
        return string.IsNullOrEmpty(v) ? null : v;
    }
}
