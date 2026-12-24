using System.Text.RegularExpressions;
using MagicTable.API;

namespace MagicTable.Game;

// A card that waits in exile with counters on it (All Hallow's Eve): "Exile this with two scream counters on it"
// (ExileSelfEffect), then an upkeep trigger that works from exile (Ability.FromExile). Suspend's time counters are
// Rules.SuspendUpkeep's.

/// <summary>A <see cref="Kind"/> counter comes off the source, in exile; when that was the last one, <see cref="Then"/>.</summary>
public record ExileCountdownEffect(string Kind, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Exile } f || f.Card.Counters.GetValueOrDefault(Kind) is not (> 0 and var had)) return;
        if (had > 1) f.Card.Counters[Kind] = had - 1;
        else f.Card.Counters.Remove(Kind);
        x.G.Notes.Add(Strings.Get("log.rules.countdown", new { card = f.Card.Id.Name, kind = Kind, n = had - 1 }));
        if (had == 1) x.Run(Then);
    }
}

/// <summary>"put it into your graveyard", of the source in exile.</summary>
public record ExiledSelfToGraveyardEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Exile } f) x.Move(f.Card, Zone.Graveyard);
    }
}

public static partial class Parser
{
    /// <summary>"if this card is exiled with a scream counter on it, remove a scream counter from it. If there are no more
    /// scream counters on it, put it into your graveyard and ...": <paramref name="effect"/> of an upkeep trigger. Null if it
    /// is anything else, or what happens at the end isn't understood.</summary>
    private static Ability? ExileCountdown(string line, string effect, TriggerSpec trigger, string self)
    {
        if (trigger is not { Event: TriggerEvent.Upkeep, Whose: Whose.You }) return null;
        var m = Regex.Match(effect, @"^if this card is exiled with an? (?<k>[\w-]+) counter on it, remove an? \k<k> counter from it\. If there are no more \k<k> counters on it, put it into your graveyard and (?<then>[^.]+\.?)$", I);
        if (!m.Success) return null;
        var (then, choices, ok, optional, x) = Effects(m.Groups["then"].Value, self, 0, []);
        // What is picked would be asked for at every upkeep, not only the last.
        if (!ok || optional || choices.Length > 0 || then.Any(e => e is ByHandEffect)) return null;
        var kind = m.Groups["k"].Value.ToLowerInvariant();
        return new Ability(AbilityKind.Triggered, line,
            [new IfStateEffect(new StateCond("exiledCounters", 1, Counter: kind), [new ExileCountdownEffect(kind, [new ExiledSelfToGraveyardEffect(), .. then])])],
            true, [], Trigger: trigger, XFrom: x) { FromExile = true };
    }
}
