using System.Text.RegularExpressions;
using MagicTable.API;

namespace MagicTable.Game;

/// <summary>Echo: "At the beginning of your upkeep, if this came under your control since the beginning of your last
/// upkeep, sacrifice it unless you pay its echo cost." Resolving it pays; skipping it, or leaving it until the turn is
/// over, is <see cref="EchoDeclineEffect"/>. <see cref="Rules.AskEcho"/> puts the question.</summary>
/// <param name="Cost">The cost as printed ("{2}{R}", "Discard a card"); "" when it is the player's life total
/// (<see cref="LifeTotal"/>), until it's asked for.</param>
/// <param name="Pay">What paying it does when it isn't mana, with <paramref name="Pick"/> as its choice.</param>
public record EchoEffect(string Cost, Effect[]? Pay = null, ChoiceSpec? Pick = null) : Effect, IHeldQuestion
{
    /// <summary>Volcano Hellion: "echo {X}, where X is your life total".</summary>
    public bool LifeTotal { get; init; }
    /// <summary>Thick-Skinned Goblin: {0} will do. A cost that isn't mana can still be paid, by picking cards for it.</summary>
    public bool Free { get; init; }
    /// <summary>The permanent as it was when this triggered (<see cref="GameCard.Stamp"/>).</summary>
    public int Stamp { get; init; }

    public override void Apply(EffectContext x)
    {
        // Gone in the meantime (or back as something new): nothing left to keep.
        if (Rules.EchoStill(x, Stamp) is not { } card) return;
        if (Pick is { } pick)
        {
            var n = x.Slot(0).Length;
            if (n < pick.Min && !(Free && n == 0)) throw new GameRuleException(Strings.Get("error.rules.nothingTo", new { what = pick.Prompt }));
            if (n > 0) x.Run(Pay ?? []);
        }
        else if (!Free) new PayEffect(Mana(x.Me)).Apply(x);
        Rules.EchoPaid(x.G, x.Seat, card);
    }

    public string Mana(GamePlayer p) => LifeTotal ? $"{{{Math.Max(0, p.Life)}}}" : Cost;
}

/// <summary>An echo cost that wasn't paid: the permanent is sacrificed, if it is still there and theirs.</summary>
public record EchoDeclineEffect(int Stamp) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (Rules.EchoStill(x, Stamp) is not { } card) return;
        x.G.Notes.Add(Strings.Get("log.rules.echoUnpaid", new { card = card.Id.Name }));
        Rules.Sacrifice(x.G, x.Seat, card);
    }
}

/// <summary>Static, Thick-Skinned Goblin: "You may pay {0} rather than pay the echo cost for permanents you control."</summary>
public record FreeEchoEffect : Effect;

public static partial class Rules
{
    /// <summary>The permanent an echo is about, while <paramref name="x"/>'s player still controls it.</summary>
    public static GameCard? EchoStill(EffectContext x, int stamp) =>
        x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f && f.Player.Seat == x.Seat && f.Card.Stamp == stamp ? f.Card : null;

    /// <summary>The upkeep of <paramref name="card"/>'s controller began: ask for its echo cost, if it came under their
    /// control since their last upkeep did.</summary>
    private static void AskEcho(GameState g, int seat, GameCard card, EchoEffect echo)
    {
        var p = g.Player(seat);
        if (card.EnteredTurn < p.PreviousTurnStart) return;
        var free = p.Battlefield.SelectMany(s => Abilities(s).Where(a => a.Kind == AbilityKind.Static).SelectMany(a => a.Effects)).Any(e => e is FreeEchoEffect);
        var cost = echo.Pick != null ? free ? Strings.Get("rules.echoOrFree", new { free = "{0}", cost = echo.Cost }) : echo.Cost : free ? "{0}" : echo.Mana(p);
        ChoiceSpec[] picks = echo.Pick is { } pick ? [free ? pick with { Min = 0 } : pick] : [];
        Custom(g, seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.echo", new { cost, card = card.Id.Name }),
            [echo with { Stamp = card.Stamp, Free = free }], true, picks, Optional: true) { OnSkip = [new EchoDeclineEffect(card.Stamp)] });
    }

    /// <summary><paramref name="card"/>'s echo cost was paid (Shah of Naar Isle).</summary>
    public static void EchoPaid(GameState g, int seat, GameCard card) => FireOwn(g, seat, card, TriggerEvent.EchoPaid);
}

public static partial class Parser
{
    /// <summary>"Echo {2}{R}", "Echo—Discard a card.", "Echo—Sacrifice two lands.", "This creature has echo {X}, where X is
    /// your life total."; null for anything else, other costs included.</summary>
    private static Ability? Echo(string line, string self)
    {
        line = line.Trim();
        Ability Do(EchoEffect e) => new(AbilityKind.Triggered, line, [e], true, e.Pick is { } p ? [p] : [],
            Trigger: new TriggerSpec(TriggerEvent.Upkeep, true, Whose: Whose.You), Optional: true);
        if (Regex.IsMatch(line, $@"^{self} has echo \{{X\}}, where X is your life total\.?$", I)) return Do(new EchoEffect("") { LifeTotal = true });
        var m = Regex.Match(line, @"^Echo(?: (?<mana>(?:\{(?:\d+|[WUBRGC](?:/[WUBRGP])?)\})+)|—(?<cost>[^.]+)\.?)$", I);
        if (!m.Success) return null;
        if (m.Groups["mana"].Success) return Do(new EchoEffect(m.Groups["mana"].Value));
        var cost = m.Groups["cost"].Value;
        if (Regex.IsMatch(cost, @"^Discard a card$", I))
            return Do(new EchoEffect(cost, [new DiscardChosenEffect(0)], new ChoiceSpec(ChoiceKind.Card, "a card to discard", CardFilter.Any, Zone.Hand, Whose.You, 1, 1)));
        if (Regex.Match(cost, @"^Sacrifice (?<n>\w+) (?<f>[\w ]+)$", I) is { Success: true } s && Number(s.Groups["n"].Value) is { } n and > 0
            && CardFilter.Parse(s.Groups["f"].Value) is { Loose: false } filter)
            return Do(new EchoEffect(cost, [new SacrificeEffect(new CardRef(0))],
                new ChoiceSpec(ChoiceKind.Card, $"{s.Groups["n"].Value} {s.Groups["f"].Value} to sacrifice", filter, Zone.Battlefield, Whose.You, n, n)));
        return null;
    }
}
