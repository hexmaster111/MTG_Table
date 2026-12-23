using System.Text.RegularExpressions;

namespace MagicTable.Game;

/// <summary>Massacre, Submerge, the Legates: "If an opponent controls a Plains and you control a Swamp, you may cast this
/// spell without paying its mana cost." (<see cref="Rules.FreeCastBy"/>)</summary>
/// <param name="Theirs">The basic land type an opponent has to control.</param>
/// <param name="Yours">The one the caster has to control.</param>
public record FreeIfLands(string Theirs, string Yours)
{
    private const string Types = "Plains|Island|Swamp|Mountain|Forest";

    public static FreeIfLands? Parse(string line) =>
        Regex.Match(line, $@"^If an opponent controls an? (?<theirs>{Types}) and you control an? (?<yours>{Types}), you may cast this spell without paying its mana cost\.?$")
            is { Success: true } m ? new(m.Groups["theirs"].Value, m.Groups["yours"].Value) : null;

    /// <summary>The caster's land that meets the condition, or null if it isn't met.</summary>
    public GameCard? Met(GameState g, GamePlayer p)
    {
        // Urborg, Tomb of Yawgmoth: every land is a Swamp too.
        var everyLand = ManaPayment.AllLandTypes(g);
        bool Is(GameCard c, string type) => !c.FaceDown && (Rules.HasSubtype(c, type) || c.IsLand && everyLand.Contains(type));
        return g.Players.Any(q => q != p && !q.Lost && q.Battlefield.Any(c => Is(c, Theirs)))
            ? p.Battlefield.FirstOrDefault(c => Is(c, Yours))
            : null;
    }
}
