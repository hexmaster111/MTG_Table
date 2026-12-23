using System.Text.RegularExpressions;
using MagicTable.API;

namespace MagicTable.Game;

/// <summary>The upkeep of vanishing and fading: a <see cref="Kind"/> counter comes off the permanent.
/// <see cref="OrSacrifice"/> (fading): if there is none to remove, it's sacrificed. With vanishing it goes when the last
/// one is removed, by whatever removes it (<see cref="TriggerEvent.LastCounterRemoved"/>).</summary>
public record CountdownEffect(string Kind, bool OrSacrifice = false) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f) return;
        var left = f.Card.Counters.GetValueOrDefault(Kind) - 1;
        if (left >= 0)
        {
            new CounterAction(f.Card.CardId, Kind, -1) { Seat = x.Seat }.Apply(x.G);
            x.G.Notes.Add(Strings.Get("log.rules.countdown", new { card = f.Card.Id.Name, kind = Kind, n = left }));
        }
        else if (OrSacrifice && f.Player.Seat == x.Seat)
        {
            x.G.Notes.Add(Strings.Get("log.rules.faded", new { card = f.Card.Id.Name, kind = Kind }));
            Rules.Sacrifice(x.G, x.Seat, f.Card);
        }
    }
}

public static partial class Rules
{
    /// <summary>Counters of <paramref name="kind"/> came off <paramref name="card"/>, which had <paramref name="before"/>:
    /// sets off "When the last time counter is removed from this" if none are left.</summary>
    public static void CountersRemoved(GameState g, GameCard card, string kind, int before)
    {
        if (before <= 0 || card.Counters.GetValueOrDefault(kind) > 0 || g.TryFind(card.CardId) is not { Zone: Zone.Battlefield } f) return;
        var abilities = Abilities(card);
        for (var i = 0; i < abilities.Length; i++)
            if (abilities[i].Trigger is { Event: TriggerEvent.LastCounterRemoved } t && t.CounterKind == kind && ModeOk(card, abilities[i]))
                Queue(g, f.Player.Seat, card, i, null, 0, eventSeat: f.Player.Seat);
    }
}

public static partial class Parser
{
    /// <summary>"Vanishing 3": enters with three time counters; one is removed each upkeep (if it has any); when the last is
    /// removed, it's sacrificed. "Vanishing" alone: without the counters it enters with. "Fading 3": the same with fade
    /// counters, but sacrificed when there is none to remove. Null if <paramref name="line"/> is neither.</summary>
    private static Ability[]? Vanishing(string line)
    {
        var m = Regex.Match(line.Trim(), @"^(?:(?<fading>Fading) (?<n>\d+)|Vanishing(?: (?<n>\d+))?)$", I);
        if (!m.Success) return null;
        var fading = m.Groups["fading"].Success;
        var kind = fading ? "fade" : "time";
        var upkeep = new TriggerSpec(TriggerEvent.Upkeep, true, Whose: Whose.You);
        var abilities = new List<Ability>();
        if (m.Groups["n"].Success)
            abilities.Add(new Ability(AbilityKind.Static, line, [new EntersWithCountersEffect(int.Parse(m.Groups["n"].Value), kind)], true, []));
        if (fading) abilities.Add(new Ability(AbilityKind.Triggered, line, [new CountdownEffect(kind, OrSacrifice: true)], true, [], Trigger: upkeep));
        else
        {
            // "if this permanent has a time counter on it" (rule 702.63a): no trigger without one.
            abilities.Add(new Ability(AbilityKind.Triggered, line, [new IfStateEffect(new StateCond("selfCounters", 1, Counter: kind), [new CountdownEffect(kind)])], true, [], Trigger: upkeep));
            abilities.Add(new Ability(AbilityKind.Triggered, line, [new SacrificeSelfEffect()], true, [],
                Trigger: new TriggerSpec(TriggerEvent.LastCounterRemoved, true) { CounterKind = kind }));
        }
        return [.. abilities];
    }
}
