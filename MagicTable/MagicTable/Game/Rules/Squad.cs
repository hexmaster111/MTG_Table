using System.Text.RegularExpressions;

namespace MagicTable.Game;

// Squad (Warhammer 40,000, Fallout): "As an additional cost to cast this spell, you may pay {2} any number of times. When
// this creature enters, create that many tokens that are copies of it."
// It is paid like a multikicker (KickerInfo.Squad, CastAction.Kicks), but the spell isn't "kicked". The trigger that makes
// the tokens waits with the creature's other enter triggers; the tokens weren't cast, so they don't make more.
public static class Squads
{
    /// <summary>It entered with its squad cost paid <paramref name="times"/> times: the tokens wait like its other enter triggers.</summary>
    public static void Entered(GameState g, int seat, GameCard card, int times)
    {
        if (times <= 0 || !g.Player(seat).Battlefield.Contains(card)) return;
        Rules.Custom(g, seat, card, new Ability(AbilityKind.Triggered, Strings.Plural("rules.squad", times), [new SquadEffect(times)], true, []));
    }

    /// <summary>The part of the squad cost that is still to be picked ("Discard a card") before the tokens can be made, or null.</summary>
    public static PendingTrigger? Unpaid(GameState g, PendingTrigger squad) =>
        squad.Custom?.Effects is [SquadEffect]
            ? g.Pending.FirstOrDefault(t => t.SourceCardId == squad.SourceCardId && t.Custom?.OnSkip is [ForgoSquadEffect]) : null;
}

/// <summary>Squad's trigger: <paramref name="N"/> tokens that are copies of the creature, also when it's gone by now (as it
/// last was).</summary>
public record SquadEffect(int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        var made = Rules.TokensMade(x.G, x.Seat, N);
        for (var i = 0; i < made; i++)
        {
            var before = x.Me.Battlefield.Count;
            if (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield })
                new CopyAction(x.Source.CardId) { Seat = x.Seat, ToSeat = x.Seat }.Apply(x.G);
            else
            {
                var token = new GameCard { CardId = x.G.NextCardId++, Owner = x.Seat, IsToken = true, Id = x.Source.Id, Info = x.Source.Unflipped };
                x.G.AutoPlace(x.Me, token);
                x.Me.Battlefield.Add(token);
                x.G.BringToFront(token);
                Rules.Entered(x.G, token, x.Me);
                Rules.Created(x.G, token, x.Me);
                TokenAction.Extras(x.G, x.Me, 1);
            }
            x.Created.AddRange(x.Me.Battlefield.Skip(before).Take(1));
        }
        x.G.Notes.Add(Strings.Plural("log.rules.squadMade", made, new { card = x.Source.Id.Name }));
    }
}

/// <summary>The squad's other cost was skipped instead of paid: no tokens.</summary>
public record ForgoSquadEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        x.G.Pending.RemoveAll(t => t.SourceCardId == x.Source.CardId && t.Custom?.Effects is [SquadEffect]);
        x.G.Notes.Add(Strings.Get("log.rules.squadForgone", new { card = x.Source.Id.Name }));
    }
}

public static partial class Parser
{
    /// <summary>"Squad {2}", "Squad—{1}, Discard a card", "Squad—Exile four cards from your graveyard"; null if it isn't a
    /// squad line or its cost isn't understood.</summary>
    private static KickerInfo? SquadOf(string line)
    {
        const string mana = @"(?:\{(?!X)[^}]+\})+";
        if (Regex.Match(line, $"^Squad (?<cost>{mana})$") is { Success: true } m) return new(m.Groups["cost"].Value, true) { Squad = true };
        if (Regex.Match(line, $@"^Squad—(?:(?<mana>{mana}), )?(?<extra>[^{{}},]+?)\.?$") is not { Success: true } x) return null;
        var extra = x.Groups["extra"].Value;
        var info = Regex.Match(extra, @"^Exile (?<n>a|one|two|three|four|five|six) cards? from your graveyard$") is { Success: true } ex && Number(ex.Groups["n"].Value) is { } n
            ? new KickerInfo("", true)
                { Extra = extra, ExtraPick = new ChoiceSpec(ChoiceKind.Card, "exile " + extra["Exile ".Length..], CardFilter.Any, Zone.Graveyard, Whose.You, n, n) }
            : KickerExtra(extra);
        return info == null ? null : info with { Cost = x.Groups["mana"].Value, Multi = true, Squad = true };
    }
}
