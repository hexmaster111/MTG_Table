using System.Text.RegularExpressions;

namespace MagicTable.Game;

// Station (Spacecraft and Planets): "Tap another creature you control: Put charge counters equal to its power on this
// Spacecraft. Station only as a sorcery." The abilities printed after "N+ |" work only with N or more charge counters on
// it (Ability.Station, looked at by Rules.Abilities), and a Spacecraft with power and toughness is an artifact creature
// from one of those numbers on (CardInfo.StationCreature, GameCard.Stationed).

/// <summary>Station: as many charge counters as the power of the creature tapped for it (choice 0).</summary>
public record StationEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f || x.Slot(0) is not [var by, ..]) return;
        var card = f.Card;
        var args = new { card = card.Id.Name, by = x.G.TryFind(by)?.Card.Id.Name ?? "" };
        var n = Rules.CountersMade(x.G, f.Player, Rules.StationPower(x.G, by), "charge", x.Seat);
        if (n <= 0)
        {
            x.G.Notes.Add(Strings.Get("log.rules.stationedNothing", args));
            return;
        }
        var before = card.Counters.GetValueOrDefault("charge");
        new CounterAction(card.CardId, "charge", n) { Seat = x.Seat }.Apply(x.G);
        var now = card.Counters.GetValueOrDefault("charge");
        x.G.Notes.Add(Strings.Get("log.rules.stationed", new { args.card, args.by, n, total = now }));
        // What it can do from now on.
        var levels = card.Info.Abilities.Select(a => a.Station).Append(card.Info.StationCreature).Where(s => s > before && s <= now).Distinct().Order();
        foreach (var level in levels)
            x.G.Notes.Add(Strings.Get(level == card.Info.StationCreature ? "log.rules.stationCreature" : "log.rules.stationReached", new { args.card, level }));
    }
}

/// <summary>Static, Tapestry Warden: "Each creature you control with toughness greater than its power stations permanents
/// using its toughness rather than its power" (<see cref="Toughness"/>); "Each creature you control crews Vehicles and
/// stations permanents as though its power were 2 greater" (<see cref="Plus"/>, <see cref="Crews"/>).</summary>
public record StationPowerEffect(bool Toughness, int Plus, bool Crews) : Effect;

public static partial class Rules
{
    /// <summary>The power a creature stations with: its own, or what a <see cref="StationPowerEffect"/> makes of it.</summary>
    public static int StationPower(GameState g, int cardId) => TappingPower(g, cardId, false);

    /// <summary>The power a creature counts for when tapped to crew or station.</summary>
    private static int TappingPower(GameState g, int cardId, bool crewing)
    {
        if (g.TryFind(cardId) is not { } f) return 0;
        var power = Power(g, f.Player, f.Card) ?? 0;
        var statics = StaticsOf<StationPowerEffect>(f.Player).Where(e => !crewing || e.Crews).ToList();
        if (statics.Any(e => e.Toughness) && Toughness(g, f.Player, f.Card, false) is { } t && t > power) power = t;
        return Math.Max(0, power + statics.Sum(e => e.Plus));
    }
}

public static partial class Parser
{
    /// <summary>Station: tap another untapped creature you control (one that just came in too), as a sorcery.</summary>
    private static Ability Station()
    {
        var tap = new ChoiceSpec(ChoiceKind.Card, "another untapped creature you control to tap", CardFilter.Parse("creature"),
            Zone.Battlefield, Whose.You, 1, 1, Other: true, Untapped: true) { ShowStationPower = true };
        return new Ability(AbilityKind.Activated, "Station", [new StationEffect()], true, [tap],
            new AbilityCost(null, false, 0, false, false, 0, TapOthers: tap)) { OnlyIf = "sorcery" };
    }

    /// <summary>"8+ | Flying": the number of charge counters, and the first ability printed there. (Mysterious Planet has
    /// a colon instead.) The lines after it belong to that number too, up to the next one.</summary>
    private static (int N, string First)? StationLine(string line) =>
        Regex.Match(line, @"^(?<n>\d+)\+(?: \||:) (?<rest>.+)$") is { Success: true } m ? (int.Parse(m.Groups["n"].Value), m.Groups["rest"].Value) : null;

    /// <summary>From how many charge counters it is an artifact creature: what the reminder text says, else (no reminder
    /// text) the highest number, where its power and toughness are printed.</summary>
    private static int StationCreatureAt(string text, int highest) =>
        Regex.Match(text, @"It's an artifact creature at (\d+)\+") is { Success: true } m ? int.Parse(m.Groups[1].Value) : highest;

    /// <summary>Statics that change how much creatures station (and crew) for.</summary>
    private static Ability? StationStatic(string line)
    {
        if (Regex.IsMatch(line, @"^Each creature you control with toughness greater than its power stations permanents using its toughness rather than its power\.?$"))
            return new Ability(AbilityKind.Static, line, [new StationPowerEffect(true, 0, false)], true, []);
        if (Regex.Match(line, @"^Each creature you control (?<crew>crews Vehicles and )?stations permanents as though its power were (?<n>\d+) greater\.?$") is { Success: true } m)
            return new Ability(AbilityKind.Static, line, [new StationPowerEffect(false, int.Parse(m.Groups["n"].Value), m.Groups["crew"].Success)], true, []);
        return null;
    }
}
