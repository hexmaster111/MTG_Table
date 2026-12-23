namespace MagicTable.Game;

/// <summary>A suggestion for what a player could do next. <paramref name="CardIds"/>: the cards it is about (lands
/// to play, cards that can be cast: in their hand or command zone; abilities: on their battlefield).</summary>
/// <param name="Kind">"trigger" (waiting to be resolved: <see cref="PendingId"/>), "mulligan", "untap", "draw", "land", "cast",
/// "ability" (an activated ability that searches, e.g. a fetch land: <see cref="Ability"/>) or "pass"; the phone
/// turns each into buttons.</param>
/// <param name="Choices">What resolving / activating it needs picked.</param>
/// <param name="Supported">False: the game can't do it; a reminder to do it by hand.</param>
/// <param name="Card">Name of the card it is about.</param>
/// <param name="Count">Triggers: how many of the same are waiting (one hint for them all, with "Do all").</param>
public record Hint(string Kind, string Text, int[] CardIds, int? PendingId = null, int? Ability = null,
    ChoiceView[]? Choices = null, bool Supported = true, bool Optional = false, string? Card = null, int Count = 1)
{
    /// <summary>Parts the game can't do, to do by hand once it has done the rest.</summary>
    public string[]? ByHand { get; init; }
    /// <summary>A spell under another on the stack: why it can't resolve yet (its Do it waits).</summary>
    public string? Blocked { get; init; }
    /// <summary>Triggers whose question "Do it" / "Skip" don't answer: the words for the two buttons (null: those).</summary>
    public string? DoText { get; init; }
    public string? SkipText { get; init; }
}

/// <summary>
/// Works out what a player could do next from the state of the game: untap and draw at the start of their turn, play
/// a land, the cards they have the mana and the timing to cast, and passing the turn when nothing is left. Only
/// suggestions: players still do whatever they like.
/// </summary>
public static class Advisor
{
    /// <summary>The start of the turn not done yet: "untap" (something is tapped) and "draw" (no card drawn yet), in
    /// that order; the active player only. Also shown at their seat on the table.</summary>
    public static string[] Reminders(GameState g, GamePlayer p)
    {
        if (p.Lost || g.ActiveSeat != p.Seat) return [];
        List<string> r = [];
        if (p.Draws == 0 && p.LandsPlayed == 0 && !p.UntappedAll && p.Battlefield.Any(c => c.Tapped)) r.Add("untap");
        // The player who goes first skips their first draw; Wild Wasteland skips it every turn.
        if (p.Draws == 0 && g.Turn > 1 && p.Library.Count > 0 && !Rules.SkipsDraw(p)) r.Add("draw");
        return r.ToArray();
    }

    public static Hint[] For(GameState g, int seat)
    {
        if (g.Players.FirstOrDefault(p => p.Seat == seat) is not { } p || p.Lost) return [];
        var hints = new List<Hint>();

        // Triggers and spells waiting on this player, oldest first.
        var shown = new HashSet<PendingTrigger>();
        foreach (var t in g.Pending.Where(t => (t.Chooser ?? t.Seat) == seat))
        {
            if (shown.Contains(t)) continue;
            var same = Rules.SameAs(g, t).ToList();
            shown.UnionWith(same);
            var ab = t.Of;
            var source = g.TryFind(t.SourceCardId)?.Card
                ?? new GameCard { CardId = t.SourceCardId, Owner = seat, Id = new MtgCardId(t.Name, "", "", null), Info = t.Info };
            // Graft: "Graft 1" alone doesn't say what it would do; name the creature that entered.
            var text = ab.Effects is [IfStateEffect { Then: [GraftMoveEffect] }] && t.EventCardId is { } ge && g.TryFind(ge) is { } gf
                ? Strings.Get("hint.graft", new { source = t.Name, card = gf.Card.FaceDown ? Strings.Get("card.aFaceDown") : gf.Card.Id.Name, player = gf.Player.Name })
                : Rules.Short(ab.Text) + t.Activated?.Targets;
            hints.Add(new Hint("trigger", text, [t.SourceCardId], t.Id, t.Ability,
                ab.Supported ? Rules.Views(g, t.Seat, ab, source) : [], ab.Supported, ab.Optional, t.Name, same.Count)
            {
                ByHand = ab.ByHand,
                Blocked = Rules.Above(g, t) is { } top
                    ? Strings.Get("error.stack.notTop", new { card = t.Name, top = top.Name })
                    : (Buybacks.Unpaid(g, t) ?? Flashbacks.Unpaid(g, t) ?? Squads.Unpaid(g, t)) is { } unpaid ? Strings.Get("error.rules.buybackFirst", new { card = t.Name, cost = unpaid.Of.Text }) : null,
                // A commander that went to the command zone: "Graveyard" / "Exile" or "Command zone", not "Do it" / "Skip".
                DoText = ab.Effects is [CommanderStayEffect cs] ? Strings.Get($"rules.commanderStayDo.{cs.To}")
                    : ab.Effects is [CumulativePayEffect] ? Strings.Get("rules.cumulativeDo")
                    : ab.Effects is [RecoverEffect] ? Strings.Get("rules.recoverDo")
                    : ab.Effects is [EchoEffect] ? Strings.Get("rules.echoDo")
                    : Rules.IsUntapQuestion(t) ? Strings.Get("rules.mayUntapDo") : null,
                SkipText = ab.Effects is [CommanderStayEffect] ? Strings.Get("rules.commanderStaySkip")
                    : ab.Effects is [CumulativePayEffect] ? Strings.Get("rules.cumulativeSkip")
                    : Rules.IsUntapQuestion(t) ? Strings.Get("rules.mayUntapSkip")
                    : ab.Effects is [RecoverEffect] ? Strings.Get("rules.recoverSkip")
                    : ab.Effects is [EchoEffect] ? Strings.Get("rules.echoSkip") : null,
            });
        }

        // Opening hand drawn, nothing played yet: a mulligan is still on.
        if (g.Turn == 1 && p.Hand.Count > 0 && p.LandsPlayed == 0 && p.Battlefield.Count == 0 && p.Graveyard.Count == 0)
            hints.Add(new Hint("mulligan", Strings.Get("hint.mulligan"), []));

        var yourTurn = g.ActiveSeat == seat;
        var reminders = Reminders(g, p);
        foreach (var r in reminders) hints.Add(new Hint(r, Strings.Get($"hint.{r}"), []));
        var skipsDraw = Rules.SkipsDraw(p);

        // Realmwalker: the top card of the library, when it may be cast from there.
        (Zone, GameCard c)[] fromTop = Rules.CastableTop(p) is { } topCard ? [(Zone.Library, topCard)] : [];

        // One of each name: four Forests in hand are one "Play a land" button.
        var candidates = p.Hand.Select(c => (Zone.Hand, c)).Concat(p.Command.Select(c => (Zone.Command, c)))
            .Concat(p.Exile.Where(c => c.PlayableTurn == g.Turn && (c.PlayableSeat == 0 || c.PlayableSeat == p.Seat)).Select(c => (Zone.Exile, c))) // Wild Wasteland
            .Concat(p.Exile.Where(c => c.Foretold).Select(c => (Zone.Exile, c)))
            // Stolen Strategy: other players' exiled cards this player may cast.
            .Concat(g.Players.Where(o => o != p).SelectMany(o => o.Exile).Where(c => c.PlayableTurn == g.Turn && c.PlayableSeat == p.Seat).Select(c => (Zone.Exile, c)))
            // Flashback; Gisa and Geralf, Liliana, Havengul Lich (any graveyard).
            .Concat(g.Players.SelectMany(q => q.Graveyard)
                .Where(c => !c.Info.FrontType.Contains("Land") && ((c.Info.Flashback != null || c.Info.Aftermath || c.Info.Escape != null) && p.Graveyard.Contains(c) || Rules.GraveyardCastSource(g, seat, c, false) != null))
                .Select(c => (Zone.Graveyard, c)))
            .Concat(fromTop)
            .DistinctBy(x => (x.c.Id.Name, x.Item1 is Zone.Graveyard or Zone.Exile or Zone.Library ? x.Item1 : Zone.Hand));
        List<int> lands = [], castable = [];
        foreach (var (zone, card) in candidates)
        {
            // Split cards: either half will do (aftermath's second half from the graveyard only).
            int[] halves = !card.Info.HasHalves ? [0]
                : zone == Zone.Graveyard && card.Info.Aftermath && card.Info.Flashback == null && Rules.GraveyardCastSource(g, seat, card, false) == null ? [1]
                : [0, 1];
            foreach (var half in halves)
            {
                try
                {
                    var plan = CastAction.AsHalf(card, zone, half, () => zone == Zone.Library && Rules.TopCastSource(p, card) == null
                        ? null : CastAction.Check(g, seat, p, zone, card, 0));
                    if (plan == null) continue;
                    (plan.Land ? lands : castable).Add(card.CardId);
                    break;
                }
                catch (GameRuleException) { }
            }
        }
        List<int> foretellable = [];
        foreach (var c in p.Hand.Where(c => Foretelling.Of(p, c) != null).DistinctBy(c => c.Id.Name))
        {
            try
            {
                Foretelling.Check(g, seat, c);
                foretellable.Add(c.CardId);
            }
            catch (GameRuleException) { }
        }
        List<int> evokable = [];
        foreach (var (zone, card) in p.Hand.Select(c => (Zone.Hand, c)).Concat(p.Command.Select(c => (Zone.Command, c))).Concat(fromTop).Where(x => x.c.Info.Evoke != null).DistinctBy(x => (x.c.Id.Name, x.Item1 == Zone.Library)))
        {
            try
            {
                CastAction.Check(g, seat, p, zone, card, 0, evoke: true);
                evokable.Add(card.CardId);
            }
            catch (GameRuleException) { }
        }
        List<int> morphs = [];
        foreach (var (zone, card) in p.Hand.Select(c => (Zone.Hand, c)).Concat(p.Command.Select(c => (Zone.Command, c))).Concat(fromTop).Where(x => x.c.Info.Morph != null).DistinctBy(x => (x.c.Id.Name, x.Item1 == Zone.Library)))
        {
            try
            {
                FaceDownCards.AsFaceDown(g, card, () => CastAction.Check(g, seat, p, zone, card, 0));
                morphs.Add(card.CardId);
            }
            catch (GameRuleException) { }
        }
        // Prepared creatures: a copy of their prepare spell.
        foreach (var c in p.Battlefield.Where(c => c.Prepared).DistinctBy(c => c.Id.Name))
        {
            try
            {
                Preparing.Check(g, seat, p, Zone.Battlefield, c);
                castable.Add(c.CardId);
            }
            catch (GameRuleException) { }
        }
        // Face-down cards that can be turned face up: only what their controller could pay for now.
        foreach (var c in p.Battlefield)
        foreach (var (i, cost) in FaceDownCards.CostsOf(c).Index())
        {
            try
            {
                FaceDownCards.Check(g, seat, c, option: i);
                hints.Add(new Hint("faceUp", Strings.Get("hint.faceUp", new { card = c.Id.Name, cost = cost.Mana }), [c.CardId], Card: c.Id.Name));
                break; // one hint a card: its button does the first that can be paid
            }
            catch (GameRuleException) { }
        }
        if (lands.Count > 0) hints.Add(new Hint("land", Strings.Get("hint.land"), lands.ToArray()));
        if (castable.Count > 0) hints.Add(new Hint("cast", Strings.Get("hint.cast"), castable.ToArray()));
        if (evokable.Count > 0) hints.Add(new Hint("evoke", Strings.Get("hint.evoke"), evokable.ToArray()));
        if (morphs.Count > 0) hints.Add(new Hint("morph", Strings.Get("hint.morph", new { cost = FaceDownCards.CastCost }), morphs.ToArray()));
        if (foretellable.Count > 0) hints.Add(new Hint("foretell", Strings.Get("hint.foretell", new { cost = Foretelling.Cost(g, p) }), foretellable.ToArray()));

        // Fetch lands and the like (searching abilities that have something to find), and tap abilities ("{T}: ..."):
        // whatever can be used now. Mana abilities aren't among them (the mana pool does those).
        var searches = 0;
        foreach (var c in p.Battlefield.DistinctBy(c => (c.Id.Name, c.Tapped)))
        {
            var abilities = Rules.Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
            {
                var ab = abilities[i];
                if (ab is not { Kind: AbilityKind.Activated, Supported: true, FromHand: false, FromGraveyard: false }) continue;
                if (ab.TapsForMana) continue;
                if (!ab.Searches && ab.Cost is not ({ Tap: true } or { TapHost: true })) continue;
                if (Rules.Blocked(g, seat, c, i) != null) continue;
                var views = Rules.Views(g, seat, ab, c);
                if (ab.Searches && views.Where(v => v.Kind == nameof(ChoiceKind.Library)).All(v => v.Options.Length == 0)) continue;
                // Nothing to target.
                if (views.Any(v => v.Kind is nameof(ChoiceKind.Card) or nameof(ChoiceKind.Player) or nameof(ChoiceKind.AnyTarget) or nameof(ChoiceKind.Spell) or nameof(ChoiceKind.Ability)
                    && v.Options.Length < v.Min)) continue;
                hints.Add(new Hint("ability", Rules.Short(ab.Text), [c.CardId], Ability: i, Choices: views, Card: c.Id.Name) { ByHand = ab.ByHand });
                if (ab.Searches) searches++;
            }
        }

        // Goaded creatures attack each combat if able.
        if (yourTurn && g.Phase <= TurnPhase.Combat && Rules.GoadedIdle(g) is { Count: > 0 } goaded)
            hints.Add(new Hint("goad", Strings.Get("hint.goaded", new { cards = string.Join(Strings.Get("list.comma"), goaded.Select(c => c.Id.Name).Distinct()) }),
                goaded.Select(c => c.CardId).ToArray()));

        // Combat on the front lines: deal the damage (the table shows what dies).
        var combat = false;
        if (yourTurn && Combat.Plan(g) is { } fight)
        {
            combat = true;
            string Name(int id) => g.TryFind(id)?.Card.Id.Name ?? "?";
            var parts = fight.PlayerDamage.Select(d => Strings.Get("log.combat.took", new { player = g.Name(d.Key), n = d.Value })).ToList();
            parts.AddRange(fight.PlayerPoison.Select(d => Strings.Get("log.combat.poisoned", new { player = g.Name(d.Key), n = d.Value })));
            if (fight.Dies.Count > 0) parts.Add(Strings.Get("log.combat.died", new { cards = string.Join(Strings.Get("list.comma"), fight.Dies.Select(Name)) }));
            // A block that isn't allowed (menace): said instead, with no button.
            hints.Add(fight.Problems.Length > 0
                ? new Hint("combatProblem", string.Join(" ", fight.Problems), fight.Attacks.Select(a => a.Attacker).ToArray())
                : new Hint("combat", Strings.Get("hint.combat", new { what = parts.Count > 0 ? string.Join(Strings.Get("list.comma"), parts) : Strings.Get("log.combat.nothing") }),
                    fight.Attacks.Select(a => a.Attacker).ToArray()));
        }

        // In the end step, passing the turn is always on (instants may still be castable, but the turn is over).
        if (yourTurn && g.Phase == TurnPhase.End)
            hints.Add(new Hint("pass", Strings.Get(castable.Count > 0 || searches > 0 ? "hint.passEnd" : "hint.pass"), []));
        // Waiting triggers don't hold it back: whatever is left is dropped when the turn passes.
        else if (yourTurn && lands.Count == 0 && castable.Count == 0 && searches == 0 && !combat &&
            (p.Draws > 0 || g.Turn == 1 || p.Library.Count == 0 || skipsDraw))
            hints.Add(new Hint("pass", Strings.Get("hint.pass"), []));
        return hints.ToArray();
    }
}
