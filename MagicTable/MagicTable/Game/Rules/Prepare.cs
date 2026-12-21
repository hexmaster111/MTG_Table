namespace MagicTable.Game;

// Prepare cards (Secrets of Strixhaven): a creature with a second, smaller spell on it (CardInfo.PrepareSpell,
// CardInfo.Other). While it is prepared (GameCard.Prepared) its controller may cast a copy of that spell, paying its cost
// at its usual timing; doing so unprepares it. The copy is a card of its own that is never in any zone: it waits on the
// stack like any other spell and is gone once it has resolved or been countered.

public static class Preparing
{
    /// <summary>"Only creatures with prepare spells can become prepared."</summary>
    public static bool CanBe(GameCard c) => !c.FaceDown && !c.Transformed && c.Info is { PrepareSpell: not null, Other: not null };

    /// <summary>It becomes prepared / unprepared (said in the notes). Nothing for one that can't be, or already is.</summary>
    public static void Set(GameState g, GameCard c, bool prepared)
    {
        if (c.Prepared == prepared || prepared && !CanBe(c)) return;
        c.Prepared = prepared;
        g.Notes.Add(Strings.Get(prepared ? "log.rules.prepared" : "log.rules.unprepared", new { card = c.Id.Name }));
    }

    /// <summary>The copy of <paramref name="card"/>'s prepare spell <paramref name="seat"/> would cast and what casting it
    /// takes, or throws why it can't be cast now.</summary>
    public static (GameCard Copy, CastAction.Plan Plan) Check(GameState g, int seat, GamePlayer from, Zone zone, GameCard card,
        int x = 0, int kicks = 0, bool payCost = false, int[]? only = null)
    {
        if (zone != Zone.Battlefield || !CanBe(card) || !card.Prepared)
            throw new GameRuleException(Strings.Get("error.cast.notPrepared", new { card = card.Id.Name, spell = card.Info.PrepareSpell }));
        if (from.Seat != seat) throw new GameRuleException(Strings.Get("error.cast.notYours", new { card = card.Id.Name }));
        var copy = new GameCard
        {
            CardId = g.NextCardId, Owner = seat, Id = card.Id with { Name = card.Info.PrepareSpell! }, Info = card.Info.Other!,
            IsToken = true, PreparedCopy = true,
        };
        // The copy is cast from exile.
        return (copy, CastAction.Check(g, seat, from, Zone.Exile, copy, x, kicks: kicks, payCost: payCost, only: only));
    }

    /// <summary>Cast the copy: pays for it, unprepares the creature, and the spell waits to resolve.</summary>
    public static string Cast(GameState g, CastAction a)
    {
        var (from, zone, card) = g.Find(a.CardId);
        var (copy, plan) = Check(g, a.Seat, from, zone, card, a.X, a.Kicks, a.PayCost, a.Sources);
        g.NextCardId++;
        if (a.Seat == g.ActiveSeat && !Rules.HasFlash(g, copy)) Rules.MainPhase(g);
        copy.CastX = a.X;
        copy.CastFromExileTurn = g.Turn;
        (copy.CastTurn, copy.CastSeat) = (g.Turn, a.Seat);
        ManaPayment.TapFor(g, a.Seat, plan.Payment);
        Set(g, card, false);
        // It's in no zone: what looks at the spell cast ("that spell's mana value") finds it here.
        g.GoneTokens[copy.CardId] = copy;
        g.Played = new PlayedCards(a.Seat, [copy.Clone()], ++g.RevealCount, "cast");
        g.LastPermanentCast = null;
        Rules.SpellCast(g, a.Seat, copy, a.X);
        Rules.Cast(g, copy, from);
        return CastAction.Said(from, copy, plan, a.X);
    }
}

/// <summary>Mark a creature prepared or not by hand (for what the game can't do itself).</summary>
public record PrepareAction(int CardId) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        if (!Preparing.CanBe(card)) throw new GameRuleException(Strings.Get("error.cantBePrepared", new { card = Shown(card) }));
        card.Prepared = !card.Prepared;
        return Strings.Get(card.Prepared ? "log.madePrepared" : "log.madeUnprepared", new { player = g.Name(Seat), card = card.Id.Name });
    }
}

/// <summary>Static: "This creature enters prepared."</summary>
public record EntersPreparedEffect : Effect;

/// <summary>"This creature becomes prepared", "Target creature becomes unprepared" (<see cref="Un"/>).</summary>
public record PrepareEffect(CardRef Who, bool Un = false) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).ToList())
            if (x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield }) Preparing.Set(x.G, c, !Un);
    }
}

/// <summary>Yavimaya Bloomsage: "Then if that creature has power 7 or greater, ..."; Amalia Benavides Aguirre: "if its
/// power is exactly 20" (<see cref="Exactly"/>).</summary>
public record IfPowerEffect(CardRef Who, int Min, Effect[] Then) : Effect
{
    public bool Exactly { get; init; }

    public override void Apply(EffectContext x)
    {
        if (!x.Cards(Who).Any(c => x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield } f && Rules.Power(x.G, f.Player, c) is { } power && (Exactly ? power == Min : power >= Min)))
        {
            x.G.Notes.Add(Strings.Get(Exactly ? "log.rules.notSo.powerExactly" : "log.rules.notSo.power", new { n = Min }));
            return;
        }
        foreach (var e in Then)
        {
            e.Apply(x);
            if (x.Stopped) return;
        }
    }
}

/// <summary>Stensian Sanguinist: "Whenever that creature deals combat damage to a player this combat, ...": the creature
/// has the trigger until end of turn; what it does is this ability's source's (<see cref="ForSourceEffect"/>).</summary>
public record WatchCombatDamageEffect(CardRef Who, string Text, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x) =>
        new GainAbilityEffect(Who, new Ability(AbilityKind.Triggered, Text, [new ForSourceEffect(x.Source.CardId, Then)], true, [],
            Trigger: new TriggerSpec(TriggerEvent.DealsCombatDamage, true))).Apply(x);
}

/// <summary>Effects done as another card's, under its controller ("this creature" is that card). Made in play, not read
/// from a card.</summary>
public record ForSourceEffect(int CardId, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(CardId) is not { Zone: Zone.Battlefield } f) return;
        var inner = new EffectContext { G = x.G, Seat = f.Player.Seat, Source = f.Card, Answers = [], Seed = x.Seed, X = x.X,
            EventCardId = x.EventCardId, EventSeat = x.EventSeat, TriggerTurn = x.TriggerTurn };
        foreach (var e in Then) e.Apply(inner);
        x.Touched.UnionWith(inner.Touched);
    }
}
