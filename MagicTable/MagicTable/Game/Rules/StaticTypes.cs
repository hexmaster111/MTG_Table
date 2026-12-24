using System.Text.RegularExpressions;

namespace MagicTable.Game;

// Creature types that cards have for as long as another card says so: "Creatures you control are the chosen type in
// addition to their other types. The same is true for creature spells you control and creature cards you own that aren't
// on the battlefield" (Arcane Adaptation), "... are every creature type" (Maskwood Nexus), "... are the chosen type"
// (Conspiracy: instead of their own). Worked out for every card by Rules.RefreshTypes and kept on it
// (GameCard.StaticTypes), so whatever asks for a card's types sees them, in any zone.

/// <summary>Creature types other cards give a card: <see cref="Added"/>, or all of them (<see cref="Every"/>);
/// <see cref="Replaced"/>: it has lost its own.</summary>
public sealed record StaticTypes(string[] Added, bool Every, bool Replaced)
{
    public static readonly StaticTypes None = new([], false, false);

    /// <summary>A type line with these. Only a creature has creature types.</summary>
    public string On(string line)
    {
        if (Added.Length == 0 && !Replaced) return line;
        return string.Join(" // ", line.Split(" // ").Select(face =>
        {
            if (!Regex.IsMatch(face, @"\bCreature\b")) return face;
            if (Replaced) face = CardFilter.WithoutCreatureTypes(face);
            var has = face.Split(' ');
            var more = Added.Where(t => !has.Contains(t)).ToArray();
            return more.Length == 0 ? face : face + (face.Contains('—') ? " " : " — ") + string.Join(" ", more);
        }));
    }
}

/// <summary>What <see cref="AddCreatureTypeEffect"/> gives: a named type, the one chosen for the card, or all of them.</summary>
public enum TypeGiven { Named, Chosen, Every }

/// <summary>"Creatures you control are the chosen type in addition to their other types": permanents matching any of
/// <see cref="Filters"/> (none: no permanents).</summary>
public record AddCreatureTypeEffect(CardFilter[] Filters, TypeGiven Given, string? Type = null) : Effect
{
    /// <summary>"This creature is ...": only itself.</summary>
    public bool Self { get; init; }
    /// <summary>"Other creatures ...".</summary>
    public bool Other { get; init; }
    /// <summary>Without "you control": everyone's.</summary>
    public bool AllPlayers { get; init; }
    /// <summary>"The same is true for creature spells you control and creature cards you own that aren't on the battlefield."</summary>
    public bool Elsewhere { get; init; }
    /// <summary>"Each creature card in your graveyard ...".</summary>
    public bool Graveyard { get; init; }
    /// <summary>Conspiracy: instead of their other creature types.</summary>
    public bool Replaces { get; init; }

    /// <summary>Who gets it depends on creature types (Rukarumel's "Slivers you control").</summary>
    internal bool ByType => Filters.Any(f => f.Types.Concat(f.NoneOf).Concat(f.OneOf ?? []).Any(CardFilter.IsCreatureType));

    public override void Apply(EffectContext x) { }
}

public static partial class Rules
{
    /// <summary>Work out <see cref="GameCard.StaticTypes"/> of every card, in every zone. Part of <see cref="RefreshGrants"/>.</summary>
    public static void RefreshTypes(GameState g)
    {
        foreach (var p in g.Players)
        foreach (var zone in new[] { Zone.Battlefield, Zone.Graveyard, Zone.Hand, Zone.Exile, Zone.Library, Zone.Command })
        foreach (var c in p.Cards(zone)) c.StaticTypes = c.LeftTypes ?? StaticTypes.None;

        // In the order they arrived, but the ones that look at creature types after the others.
        var sources = g.Players.SelectMany(p => p.Battlefield.Where(s => !s.FaceDown && !s.Transformed)
                .SelectMany(s => Leveled(s, s.Info.Abilities).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects).OfType<AddCreatureTypeEffect>()
                    .Where(e => e.Given != TypeGiven.Chosen || s.ChosenMode != null)
                    .Select(e => (Seat: p.Seat, Card: s, Effect: e))))
            .OrderBy(s => s.Effect.ByType).ThenBy(s => s.Card.Stamp).ToList();
        foreach (var (seat, source, e) in sources)
        {
            // Found first, set after: who gets it doesn't depend on who got it already.
            var given = g.Players.SelectMany(p => new[] { Zone.Battlefield, Zone.Graveyard, Zone.Hand, Zone.Exile, Zone.Library, Zone.Command }
                .SelectMany(zone => p.Cards(zone).Where(c => c.LeftTypes == null
                    && (zone == Zone.Battlefield ? OnBattlefield(e, source, seat, c, p.Seat) : OffBattlefield(g, e, seat, c, zone))))).ToList();
            foreach (var c in given)
            {
                var had = c.StaticTypes;
                var type = e.Given == TypeGiven.Chosen ? source.ChosenMode : e.Type;
                c.StaticTypes = e.Given == TypeGiven.Every ? had with { Every = true }
                    : e.Replaces ? new StaticTypes([type!], false, true)
                    : had.Added.Contains(type) ? had : had with { Added = [.. had.Added, type!] };
            }
        }
    }

    private static bool OnBattlefield(AddCreatureTypeEffect e, GameCard source, int seat, GameCard c, int controller)
    {
        if (e.Self ? c != source : e.Other && c == source || !e.AllPlayers && controller != seat) return false;
        // Its types were set or lost after this one gave it some (Lignify, Nameless Inversion): the newer one counts.
        if ((c.AllCreatureTypes == false || c.TrueInfo != null) && source.Stamp < c.TypesSetAt) return false;
        return e.Self || e.Filters.Any(f => f.Matches(c));
    }

    /// <summary>A creature card its owner has the effect for, or one that player may cast from another's zone: it is
    /// looked at as their spell where it still is (what it costs, which mana may pay for it).</summary>
    private static bool OffBattlefield(GameState g, AddCreatureTypeEffect e, int seat, GameCard c, Zone zone)
    {
        if (!e.Elsewhere && !(e.Graveyard && zone == Zone.Graveyard)) return false;
        if (c.IsToken || c.FaceDown && zone == Zone.Exile || !c.Info.FrontType.Contains("Creature")) return false;
        return c.Owner == seat || e.Elsewhere && (zone == Zone.Exile && c.PlayableTurn == g.Turn && c.PlayableSeat == seat
            || zone == Zone.Graveyard && c.GraveyardCastTurn == g.Turn && c.GraveyardCastSeat == seat);
    }
}

public static partial class Parser
{
    private const string SameElsewhere = @"\. The same is true for creature spells you control and creature cards you own that aren't on the battlefield";

    /// <summary>"[creatures] are the chosen type / every creature type / Assassins in addition to their other types", here
    /// and maybe in every other zone. Null: not one of these.</summary>
    private static Ability? TypesStatic(string line, string s, string self)
    {
        var m = Regex.Match(s, $@"^(?<who>[^.,:""]+?) (?:are|is|has) (?:(?<every>every creature type)|(?:(?<chosen>the chosen(?: creature)? type)|(?:an? )?(?<type>[A-Z][a-z]+))(?<add> in addition to (?:its|their) other (?:creature )?types)?)(?<same>{SameElsewhere})?$");
        if (!m.Success) return null;
        var (every, chosen, add, same) = (m.Groups["every"].Success, m.Groups["chosen"].Success, m.Groups["add"].Success, m.Groups["same"].Success);
        string? type = null;
        if (!every && !chosen)
        {
            type = m.Groups["type"].Value;
            if (s[..m.Groups["type"].Index].EndsWith(" are ")) type = CardFilter.Singular(type);
            // "Heroes" and the like aren't read right; "are Swamps" is something else.
            if (!add || m.Groups["type"].Value.EndsWith("oes") || !CardFilter.IsCreatureType(type)) return null;
        }
        var e = new AddCreatureTypeEffect([], every ? TypeGiven.Every : chosen ? TypeGiven.Chosen : TypeGiven.Named, type) { Elsewhere = same, Replaces = chosen && !add };
        Ability S(AddCreatureTypeEffect effect) => new(AbilityKind.Static, line, [effect], true, []);

        var who = m.Groups["who"].Value;
        if (who == "Each creature card in your graveyard") return same ? null : S(e with { Graveyard = true });
        // "This land is the chosen type": a land type.
        if (Regex.IsMatch(who, $"^{self}$")) return who == "This creature" && !same ? S(e with { Self = true }) : null;

        var other = Regex.Match(who, @"^(?:(?<other>Other)|Each|All) ");
        if (other.Success) who = who[other.Length..];
        var yours = who.EndsWith(" you control");
        if (same && !yours) return null;
        // Rukarumel: "Slivers you control and nontoken creatures you control".
        var parts = yours ? who[..^" you control".Length].Split(" you control and ") : [who];
        if (parts.Any(p => Regex.IsMatch(p, @"\b(?:you|your|own|control|controls|but|this|that|enchanted|equipped)\b", RegexOptions.IgnoreCase))) return null;
        var filters = parts.Select(CardFilter.Parse).ToArray();
        // Only creatures: "Lands you control are the chosen type".
        if (filters.Any(f => f.Loose || !f.Types.Any(t => t.Equals("creature", StringComparison.OrdinalIgnoreCase) || CardFilter.IsCreatureType(t)))) return null;
        return S(e with { Filters = filters, Other = other.Groups["other"].Success, AllPlayers = !yours });
    }
}
