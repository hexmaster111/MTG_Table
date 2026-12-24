using System.Text.Json.Serialization;

namespace MagicTable.Game;

/// <summary>
/// Everything a player can do to the game is one of these. The game is its <see cref="GameSetup"/> plus the list of
/// actions taken, so undo/redo is "replay one fewer/more action". Anything random (shuffles, dice) is decided in
/// <see cref="Prepare"/> and stored on the action, so a replay gives the same result.
/// </summary>
/// <remarks>Seat is the player the action was done by (or on behalf of, when done on the table).</remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(DrawAction), "draw")]
[JsonDerivedType(typeof(MoveAction), "move")]
[JsonDerivedType(typeof(PlaceAction), "place")]
[JsonDerivedType(typeof(TapAction), "tap")]
[JsonDerivedType(typeof(UntapAllAction), "untapAll")]
[JsonDerivedType(typeof(TransformAction), "transform")]
[JsonDerivedType(typeof(FaceDownAction), "faceDown")]
[JsonDerivedType(typeof(PrepareAction), "prepare")]
[JsonDerivedType(typeof(TurnFaceUpAction), "turnFaceUp")]
[JsonDerivedType(typeof(ForetellAction), "foretell")]
[JsonDerivedType(typeof(CounterAction), "counter")]
[JsonDerivedType(typeof(LifeAction), "life")]
[JsonDerivedType(typeof(PlayerCounterAction), "playerCounter")]
[JsonDerivedType(typeof(ShuffleAction), "shuffle")]
[JsonDerivedType(typeof(MillAction), "mill")]
[JsonDerivedType(typeof(MulliganAction), "mulligan")]
[JsonDerivedType(typeof(NextTurnAction), "nextTurn")]
[JsonDerivedType(typeof(PhaseAction), "phase")]
[JsonDerivedType(typeof(CopyAction), "copy")]
[JsonDerivedType(typeof(TokenAction), "token")]
[JsonDerivedType(typeof(RollAction), "roll")]
[JsonDerivedType(typeof(RevealAction), "reveal")]
[JsonDerivedType(typeof(LookAction), "look")]
[JsonDerivedType(typeof(PickAction), "pick")]
[JsonDerivedType(typeof(CommanderDamageAction), "commanderDamage")]
[JsonDerivedType(typeof(CommanderTaxAction), "commanderTax")]
[JsonDerivedType(typeof(ScryAction), "scry")]
[JsonDerivedType(typeof(BatchAction), "batch")]
[JsonDerivedType(typeof(AttachAction), "attach")]
[JsonDerivedType(typeof(BoostAction), "boost")]
[JsonDerivedType(typeof(RemoveBoostAction), "removeBoost")]
[JsonDerivedType(typeof(CastAction), "cast")]
[JsonDerivedType(typeof(ActivateAction), "activate")]
[JsonDerivedType(typeof(ResolveAction), "resolve")]
[JsonDerivedType(typeof(CombatDamageAction), "combatDamage")]
[JsonDerivedType(typeof(UnblockedDamageAction), "unblockedDamage")]
[JsonDerivedType(typeof(LoseAction), "lose")]
[JsonDerivedType(typeof(DiscardHandAction), "discardHand")]
public abstract record GameAction
{
    public int Seat { get; init; }

    /// <summary>Fill in anything decided by the server (random seeds) before the action is first applied.</summary>
    public virtual GameAction Prepare() => this;

    /// <summary>Change the state and return the log line. Throws <see cref="GameRuleException"/> if it can't be done.</summary>
    public abstract string Apply(GameState g);

    /// <summary>Fold <paramref name="next"/> into this action (repeated +1 life taps become one "+5"), or null.</summary>
    public virtual GameAction? Merge(GameAction next) => null;

    /// <summary>A zone's name inside a sentence ("graveyard", "command zone").</summary>
    public static string ZoneName(Zone z) => Strings.Get($"zone.{z}");

    /// <summary>The card's name, or "a face-down card".</summary>
    protected static string Shown(GameCard c) => c.FaceDown || c.Foretold ? Strings.Get("card.aFaceDown") : c.Id.Name;

    /// <summary>"their" for the player doing the action, else "Bob's".</summary>
    protected string Whose(GamePlayer p) => p.Seat == Seat ? Strings.Get("whose.their") : Strings.Get("whose.player", new { name = p.Name });

    protected static string FromZone(Zone z) => z switch
    {
        Zone.Battlefield or Zone.Exile or Zone.Command => Strings.Get($"from.{z}"),
        _ => Strings.Get("from.own", new { zone = ZoneName(z) }),
    };

    protected static bool IsPublic(Zone z) => z is not (Zone.Library or Zone.Hand or Zone.Sideboard);

    protected static int Number(int n, int max = 100) =>
        n is >= 1 and <= 100 ? Math.Min(n, max) : throw new GameRuleException(Strings.Get("error.pickNumber"));
}

public record DrawAction(int Count = 1) : GameAction
{
    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        var n = Number(Count);
        if (p.Library.Count == 0) throw new GameRuleException(Strings.Get("error.libraryEmpty"));
        n = Math.Min(n, p.Library.Count);
        var first = p.Draws == 0;
        p.Draws += n;
        var x = new EffectContext { G = g, Seat = Seat, Source = p.Library[0], Answers = [] };
        Rules.Draw(x, new Draws(Seat, n));
        // Dredge: nothing is drawn before that is answered.
        var log = Strings.Get(x.Held != null ? "log.mayDredge" : "log.drew", new { player = p.Name, cards = Strings.Plural("log.cards", n) });
        // The turn's first draw is the draw step's: "At the beginning of each player's draw step" (Teferi's Puzzle Box).
        if (first && Seat == g.ActiveSeat)
        {
            Rules.ToPhase(g, TurnPhase.Draw);
            if (x.Held != null) x.Held.Add(new DrawStepEffect(g.Turn));
            else Rules.DrawStep(g, Seat);
        }
        return log;
    }
}

/// <param name="ToSeat">Battlefield: whose battlefield (control). Hand: whose hand (taking another player's card into
/// your own). Other zones always belong to the card's owner.</param>
/// <param name="Bottom">Library only: bottom instead of top.</param>
/// <param name="X">Battlefield only: drop position; omit to let the game pick a spot (lands go to the mana bar).</param>
/// <param name="Tapped">Battlefield only: enters tapped.</param>
/// <param name="Docked">Battlefield only: into the controller's mana bar.</param>
/// <param name="KeepCommander">Commander games: a commander put into a graveyard or exile goes on to the command zone
/// (after "dies" / "leaves" triggers see it go); true leaves it there.</param>
public record MoveAction(int CardId, Zone To, int? ToSeat = null, bool Bottom = false, double? X = null, double? Y = null,
    bool FaceDown = false, bool Tapped = false, bool Docked = false, bool KeepCommander = false) : GameAction
{
    /// <summary>Put there by a card's effect ("put a land card from your hand onto the battlefield"): not the turn's land play.</summary>
    public bool ByEffect { get; init; }
    /// <summary>A spell being cast, waiting in the graveyard to resolve: not really put into a graveyard yet.</summary>
    public bool Casting { get; init; }
    /// <summary>A countered permanent spell: it is on the battlefield already, but goes to the graveyard from the stack.</summary>
    public bool Countered { get; init; }

    public override string Apply(GameState g)
    {
        var text = Move(g);
        if (KeepCommander || To is not (Zone.Graveyard or Zone.Exile) || g.Setup.Format != Lobby.GameFormat.Commander) return text;
        if (g.TryFind(CardId) is not { Zone: Zone.Graveyard or Zone.Exile, Card: { IsCommander: true, IsToken: false } c } here) return text;
        // Its owner puts it back in the command zone (rule 903.9a), as soon as it got there.
        here.Player.Cards(here.Zone).Remove(c);
        g.Player(c.Owner).Command.Add(c);
        c.Suspended = false;
        g.Notes.Add(Strings.Get("log.rules.toCommandZone", new { card = c.Id.Name }));
        // The owner may leave it where it went instead (rule 903.9a: "may"): asked on their phone; not answering keeps
        // it in the command zone.
        Rules.Custom(g, c.Owner, c, new Ability(AbilityKind.Triggered,
            Strings.Get(here.Zone == Zone.Graveyard ? "rules.commanderStayGraveyard" : "rules.commanderStayExile", new { card = c.Id.Name }),
            [new CommanderStayEffect(here.Zone)], true, [], Optional: true));
        return text;
    }

    private string Move(GameState g)
    {
        var (from, fromZone, card) = g.Find(CardId);
        // Cosmic Intervention: "If a permanent you control would be put into a graveyard from the battlefield this turn, exile
        // it instead" (and it may come back); Flaying Tendrils: "If a creature would die this turn, exile it instead".
        if (fromZone == Zone.Battlefield && To == Zone.Graveyard && !Countered && ExileInstead.For(g, from, card) is { } instead)
        {
            g.Notes.Add(Strings.Get("log.rules.exiledInstead", new { card = card.Id.Name }));
            var exiled = (this with { To = Zone.Exile }).Move(g);
            // A token is gone for good.
            if (instead.Return && !card.IsToken) instead.ReturnLater(g, card);
            return exiled;
        }
        // Whip of Erebos, unearth-likes: "If it would leave the battlefield, exile it instead of putting it anywhere else."
        if (fromZone == Zone.Battlefield && To != Zone.Battlefield && card.ExileIfLeaves)
        {
            card.ExileIfLeaves = false;
            if (To != Zone.Exile)
            {
                g.Notes.Add(Strings.Get("log.rules.exiledInstead", new { card = card.Id.Name }));
                return (this with { To = Zone.Exile }).Move(g);
            }
        }
        // A finality counter: "If it would die, exile it instead."
        if (fromZone == Zone.Battlefield && To == Zone.Graveyard && card.Counters.GetValueOrDefault("finality") > 0)
        {
            g.Notes.Add(Strings.Get("log.rules.finality", new { card = card.Id.Name }));
            return (this with { To = Zone.Exile }).Move(g);
        }
        // Ravenous Slime: "If a creature an opponent controls would die, instead exile it and put a number of +1/+1
        // counters equal to that creature's power on this creature."
        if (fromZone == Zone.Battlefield && To == Zone.Graveyard && Rules.IsCreature(card)
            && g.Players.Where(o => o.Seat != from.Seat).SelectMany(o => o.Battlefield.Select(s => (o, s)))
                .FirstOrDefault(os => !os.s.FaceDown && Rules.Abilities(os.s).Any(a => a.Kind == AbilityKind.Static && a.Effects.Any(e => e is DevourDeadEffect))) is ({ } slimeOwner, { } slime))
        {
            var power = Math.Max(0, Rules.Power(g, from, card) ?? 0);
            g.Notes.Add(Strings.Get("log.rules.devoured", new { card = card.Id.Name, source = slime.Id.Name }));
            var exiled = (this with { To = Zone.Exile }).Move(g);
            if (power > 0 && g.TryFind(slime.CardId) is { Zone: Zone.Battlefield })
            {
                var made = Rules.CountersMade(g, slimeOwner, power, "+1/+1", slimeOwner.Seat);
                new CounterAction(slime.CardId, "+1/+1", made) { Seat = slimeOwner.Seat }.Apply(g);
                Rules.CountersPut(g, slime, slimeOwner, made);
            }
            return exiled;
        }
        // Dauthi Voidwalker: "If a card would be put into an opponent's graveyard from anywhere, instead exile it with a void
        // counter on it." Not a spell being cast (it waits in the graveyard to resolve).
        if (To == Zone.Graveyard && fromZone != Zone.Graveyard && !card.IsToken && !Casting
            && g.Players.Where(o => o.Seat != card.Owner && !o.Lost).SelectMany(o => o.Battlefield)
                .FirstOrDefault(s => !s.FaceDown && Rules.Abilities(s).Any(a => a.Kind == AbilityKind.Static && a.Effects.Any(e => e is VoidExileEffect))) is { } dauthi)
        {
            g.Notes.Add(Strings.Get("log.rules.voidExiled", new { card = card.Id.Name, source = dauthi.Id.Name }));
            var exiled = (this with { To = Zone.Exile }).Move(g);
            if (g.TryFind(card.CardId) is { Zone: Zone.Exile }) card.Counters["void"] = card.Counters.GetValueOrDefault("void") + 1;
            return exiled;
        }
        // Gisa, Glorious Resurrector: "If a creature an opponent controls would die, exile it instead" (exiled with Gisa).
        if (fromZone == Zone.Battlefield && To == Zone.Graveyard && Rules.IsCreature(card)
            && g.Players.Where(o => o.Seat != from.Seat).SelectMany(o => o.Battlefield)
                .FirstOrDefault(s => !s.FaceDown && Rules.Abilities(s).Any(a => a.Kind == AbilityKind.Static && a.Effects.Any(e => e is ExileDyingEffect))) is { } gisa)
        {
            g.Notes.Add(Strings.Get("log.rules.exiledWith", new { card = card.Id.Name, source = gisa.Id.Name }));
            var exiled = (this with { To = Zone.Exile }).Move(g);
            if (!card.IsToken) gisa.Imprinted.Add(card.CardId);
            return exiled;
        }
        var wasHidden = !IsPublic(fromZone) || fromZone == Zone.Battlefield && card.FaceDown || card.Foretold;
        if (fromZone != To) card.UncounterableCast = false;
        var actor = g.Name(Seat);
        // From a hand to its owner's graveyard: a discard, however it was done.
        if (fromZone == Zone.Hand && To == Zone.Graveyard) Rules.Discarded(g, from.Seat);

        var left = fromZone == Zone.Battlefield && To != Zone.Battlefield;
        var wasCreature = left && Rules.IsCreature(card);
        var leftFaceDown = left && card.FaceDown;
        var leftTypes = left ? card.AllCreatureTypes : null;
        var leftStatic = left ? card.StaticTypes : null;
        var leftCopy = left && card.Printed != null ? new PrintedCard(card.Id, card.Real) : null;
        // Rules that follow it leaving: auras on it go to the graveyard; leaving Animate Dead sacrifices its creature.
        var fallOff = left ? Rules.AurasOn(g, card) : [];
        int? sacrificeHost = left && card.AttachedTo is { } hostId && Rules.SacrificesHost(card) ? hostId : null;
        if (left)
        {
            card.LastPower = Rules.Power(g, from, card) ?? 0;
            card.LastToughness = Rules.Toughness(g, from, card, false) ?? 0;
            card.LastController = from.Seat;
            card.LastCounters = new(card.Counters);
            card.LastChosenMode = card.ChosenMode;
            card.LastReturns = Rules.ReturnsWhenDying(g, card);
            card.LastAttachments = g.AttachedTo(from, card).Select(a => a.CardId).ToArray();
        }
        if (To == Zone.Graveyard && fromZone != Zone.Graveyard && !card.IsToken && (card.Printed?.Info ?? card.Real).FrontType.Contains("Creature"))
            g.Player(card.Owner).CreatureToGraveyardTurn = g.Turn;
        if (left)
        {
            g.LeftBattlefield(card);
            // Conclave Tribunal: what it exiled "until this leaves the battlefield" comes back.
            foreach (var id in card.UntilLeaves)
                if (g.TryFind(id) is { Zone: Zone.Exile } back)
                {
                    new MoveAction(id, Zone.Battlefield, back.Card.Owner) { Seat = Seat }.Apply(g);
                    g.Notes.Add(Strings.Get("log.rules.returned", new { card = back.Card.Id.Name }));
                }
            card.UntilLeaves.Clear();
            if (card.IsToken)
            {
                from.Battlefield.Remove(card);
                g.GoneTokens[card.CardId] = card;
                if (To == Zone.Graveyard && wasCreature) Rules.Died(g, card, from);
                else Rules.Left(g, card, from);
                if (To == Zone.Graveyard) Rules.Graveyarded(g, card, from);
                card.ResetBattlefieldState();
                Rules.AfterLeaving(g, Seat, card, fallOff, sacrificeHost);
                Rules.ControlEnds(g, card.CardId);
                return Strings.Get("log.removedToken", new { player = actor, card = card.Id.Name });
            }
            card.ResetBattlefieldState();
        }

        var to = To switch
        {
            Zone.Battlefield => g.Player(ToSeat ?? (fromZone == Zone.Battlefield ? from.Seat : card.Owner)),
            Zone.Hand => g.Player(ToSeat ?? card.Owner),
            _ => g.Player(card.Owner),
        };
        from.Cards(fromZone).Remove(card);
        if (fromZone == Zone.Exile)
        {
            card.Suspended = false;
            if (To != Zone.Exile) card.Counters.Clear(); // time, scream, void counters
            card.ForetoldTurn = 0;
            card.ForetoldLess = null;
        }
        var dest = to.Cards(To);
        if (To == Zone.Graveyard) (card.GraveyardStamp, card.GraveyardFromField) = (g.NextStamp++, left);

        if (To == Zone.Command && !card.IsToken) card.IsCommander = true;
        if (To == Zone.Library && !Bottom) dest.Insert(0, card);
        else dest.Add(card);

        if (To == Zone.Battlefield)
        {
            if (fromZone == Zone.Battlefield && to != from) card.EnteredTurn = g.Turn; // new controller: summoning sick
            if ((fromZone == Zone.Hand && !ByEffect || fromZone == Zone.Library && g.Casting == card.CardId || fromZone == Zone.Exile && card.PlayableTurn == g.Turn) && card.Info.FrontType.Contains("Land"))
            {
                to.LandsPlayed++;
                to.Stats.LandsPlayed++;
                if (to.Seat == g.ActiveSeat) Rules.MainPhase(g);
            }
            else if (fromZone is Zone.Hand or Zone.Command && g.Casting != card.CardId) to.Stats.PutOntoBattlefield++;
            if (fromZone != Zone.Battlefield)
            {
                card.FaceDown = FaceDown;
                card.Tapped = Tapped;
            }
            card.AttachedTo = card.AttackTarget = null;
            if (Docked) card.Docked = true;
            else if (X is { } x && Y is { } y)
            {
                card.Docked = false;
                (card.X, card.Y) = (Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
                card.PlacedByHand = true;
            }
            else g.AutoPlace(to, card);
            g.BringToFront(card);
            if (fromZone != Zone.Battlefield) Rules.Entered(g, card, to);
        }
        // Exiled again later, it is another card: what let it be played is over.
        if (fromZone == Zone.Exile && To != Zone.Exile)
            (card.PlayableTurn, card.PlayableNextTurnOf, card.PlayableSeat, card.PlayableAnyColor, card.PlayableFree) = (0, 0, 0, false, false);
        if (left)
        {
            // What looks at it leaving sees it as it was: face down.
            var printed = new PrintedCard(card.Id, card.Info);
            if (leftCopy != null) (card.Id, card.Info) = (leftCopy.Id, leftCopy.Info); // as the copy it was (Clone)
            card.LeftFaceDown = leftFaceDown;
            card.AllCreatureTypes = leftTypes; // and with the creature types it had
            card.StaticTypes = card.LeftTypes = leftStatic!;
            if (To == Zone.Graveyard && wasCreature)
            {
                card.DiedAsCreature = !Rules.IsCreature(card);
                Rules.Died(g, card, from);
                card.DiedAsCreature = false;
            }
            else Rules.Left(g, card, from);
            if (To == Zone.Graveyard) Rules.Graveyarded(g, card, from);
            card.LeftFaceDown = false;
            if (leftCopy != null) (card.Id, card.Info) = (printed.Id, printed.Info);
            card.AllCreatureTypes = null;
            card.LeftTypes = null;
            Rules.RefreshTypes(g);
            Rules.AfterLeaving(g, Seat, card, fallOff, sacrificeHost);
            Rules.ControlEnds(g, card.CardId);
        }
        // Vigor: "When Vigor is put into a graveyard from anywhere" (from the battlefield: Graveyarded above).
        else if (To == Zone.Graveyard && fromZone != Zone.Graveyard) Rules.GraveyardedFromAnywhere(g, card);
        // Kellogg changing hands: what he took goes back.
        else if (fromZone == Zone.Battlefield && To == Zone.Battlefield && to != from) Rules.ControlEnds(g, card.CardId, to.Seat == from.Seat ? null : from.Seat);

        var isHidden = !IsPublic(To) || To == Zone.Battlefield && card.FaceDown;
        var what = wasHidden && isHidden ? Strings.Get("card.aCard") : card.Id.Name;
        // Another player's zone is named: "from Bob's hand", "into Bob's graveyard".
        var into = To switch
        {
            Zone.Library => Strings.Get(Bottom ? "into.libraryBottom" : "into.libraryTop", new { whose = Whose(to) }),
            Zone.Battlefield => to.Seat == Seat ? Strings.Get("into.battlefield") : Strings.Get("into.otherBattlefield", new { name = to.Name }),
            Zone.Exile => Strings.Get("into.exile"),
            Zone.Command => Strings.Get("into.command"),
            _ => Strings.Get("into.zone", new { whose = Whose(to), zone = ZoneName(To) }),
        };
        var fromText = from.Seat != Seat && fromZone is not (Zone.Battlefield or Zone.Exile or Zone.Command)
            ? Strings.Get("from.other", new { name = from.Name, zone = ZoneName(fromZone) })
            : FromZone(fromZone);
        var own = from.Seat == Seat;

        if (fromZone == Zone.Battlefield && To == Zone.Battlefield)
            return to == from ? Strings.Get("log.moved", new { player = actor, card = what })
                : Strings.Get("log.gaveControl", new { player = actor, name = to.Name, card = what });
        if (own && fromZone == Zone.Hand && To == Zone.Battlefield && to.Seat == Seat)
            return card.FaceDown ? Strings.Get(card.Tapped ? "log.playedFaceDownTapped" : "log.playedFaceDown", new { player = actor })
                : Strings.Get(card.Tapped ? "log.playedTapped" : "log.played", new { player = actor, card = what });
        if (own && fromZone == Zone.Hand && To == Zone.Graveyard) return Strings.Get("log.discarded", new { player = actor, card = what });
        return Strings.Get("log.put", new { player = actor, card = what, from = fromText, into });
    }
}

/// <summary>
/// Drag a card to a new spot on the same battlefield, or into its mana bar (<paramref name="Docked"/>). Cards attached
/// to it come along; a card moved on its own comes off whatever it was attached to. Onto the front line (the far edge)
/// it is in combat; <paramref name="AttackTarget"/> is the player it attacks, when dropped on their front line.
/// </summary>
/// <param name="Blocks">An attacking card it was dropped on (stacked on): it blocks that one.</param>
/// <param name="Home">Off the front line, back where it was before it went there (when known; else X / Y).</param>
/// <param name="Auto">Out of the mana bar to a free spot on the field, next to its own kind (GameState.FreeSpot); X / Y unused.</param>
/// <param name="AttackWalker">A planeswalker another player controls: it attacks that instead of the player (on the front line).</param>
public record PlaceAction(int CardId, double X, double Y, bool Docked = false, int? AttackTarget = null, int? Blocks = null, bool Home = false, bool Auto = false,
    int? AttackWalker = null) : GameAction
{
    public override string Apply(GameState g)
    {
        var (controller, zone, card) = g.Find(CardId);
        if (zone != Zone.Battlefield) throw new GameRuleException(Strings.Get("error.notOnBattlefield"));
        if (Auto && !Docked)
        {
            var (x, y) = g.FreeSpot(controller, card, null);
            var log = (this with { Auto = false, X = x, Y = y }).Apply(g);
            card.PlacedByHand = false;
            return log;
        }
        if (Home && card.InCombat && (card.HomeDocked || card.HomeX != null))
        {
            var byHand = card.PlacedByHand;
            var log = (this with { Home = false, Docked = card.HomeDocked, X = card.HomeX ?? X, Y = card.HomeY ?? Y }).Apply(g);
            card.PlacedByHand = byHand;
            return log;
        }
        var what = Shown(card);
        var actor = g.Name(Seat);
        var wasInCombat = card.InCombat;
        var wasDocked = card.Docked;
        var wasBlocking = card.Blocking;
        var wasTarget = card.AttackTarget;
        card.AttachedTo = null;

        if (Docked)
        {
            card.Docked = true;
            card.AttackTarget = null;
            foreach (var a in g.AttachedTo(controller, card)) a.Docked = true; // its auras come along
            g.BringToFront(card);
            return Strings.Get(wasDocked ? "log.moved" : "log.toManaBar", new { player = actor, card = what });
        }

        var (fromX, fromY) = (card.X, card.Y);
        card.Docked = false;
        (card.X, card.Y) = (Math.Clamp(X, 0, 1), Math.Clamp(Y, 0, 1));
        // Onto the front line: remember where it came from, to go back there when the turn ends. Moved about off
        // the front line by hand: that is its place now.
        if (card.InCombat && !wasInCombat) (card.HomeX, card.HomeY, card.HomeDocked) = (fromX, fromY, wasDocked);
        else if (!card.InCombat) (card.HomeX, card.HomeY, card.HomeDocked, card.PlacedByHand) = (null, null, false, true);
        var i = 0;
        foreach (var a in g.AttachedTo(controller, card).OrderBy(c => c.Z).Reverse().ToList()) g.TuckUnder(a, card, i++);
        if (AttackTarget is { } t && t != controller.Seat) g.Player(t);
        if (!card.InCombat) card.AttackTarget = null;
        else if (AttackWalker is { } wid)
        {
            if (g.TryFind(wid) is not { Zone: Zone.Battlefield } wf || !Rules.IsPlaneswalker(wf.Card) || wf.Player.Seat == controller.Seat)
                throw new GameRuleException(Strings.Get("error.combat.notWalker"));
            card.AttackTarget = wf.Player.Seat;
            card.AttackWalker = wid;
        }
        // A player picked (a lane, a button): it attacks them, not their planeswalker.
        else if (AttackTarget is { } at) (card.AttackTarget, card.AttackWalker) = (at, null);
        // Blocking: only a card of someone whose turn it isn't, stacked on one of the active player's attackers.
        if (!card.InCombat || controller.Seat == g.ActiveSeat) card.Blocking = null;
        else if (Blocks is { } b && g.TryFind(b) is { Zone: Zone.Battlefield } att && att.Player.Seat == g.ActiveSeat && att.Card.InCombat)
        {
            if (Rules.CantBlock(g, att.Card, card, controller) is { } why) throw new GameRuleException(why);
            var newBlock = wasBlocking != b;
            card.Blocking = b;
            if (att.Card.BlockedTurn != g.Turn) att.Card.BlockedBy.Clear();
            att.Card.BlockedTurn = g.Turn;
            att.Card.BlockedBy.Add(card.CardId);
            if (newBlock) Rules.Blocking(g, card, controller, att.Card, att.Player);
            card.AttackTarget = null;
            g.BringToFront(card);
            return Strings.Get("log.blocks", new { card = what, attacker = Shown(att.Card) });
        }
        g.BringToFront(card);
        if (card.InCombat && !wasInCombat && controller.Seat == g.ActiveSeat)
        {
            if (Rules.Sick(g, controller, card)) g.Notes.Add(Strings.Get("log.rules.sickAttack", new { card = card.Id.Name }));
            if (Rules.Cants(g, card).Any(e => e.Attack)) g.Notes.Add(Strings.Get("log.rules.cantAttack", new { card = card.Id.Name }));
            // Attacking taps it (the pages send that after this): face up by the time "whenever this attacks" is looked for.
            if (!card.Tapped && !Rules.HasKeyword(g, card, "vigilance") && Rules.Unmask(g, card)) what = Shown(card);
            Rules.ToPhase(g, TurnPhase.Combat);
            Rules.AttackTax(g, card, controller);
            controller.AttackersThisTurn++;
            controller.Stats.Attackers++;
            // Attacking a planeswalker isn't attacking its controller (the curses: "Whenever enchanted player is attacked").
            var firstAt = card.AttackWalker == null && Rules.AttackedSeat(g, card, controller) is { } at && controller.AttackedSeats.Add(at);
            Rules.Attacked(g, card, controller);
            if (firstAt) Rules.PlayerAttacked(g, controller, Rules.AttackedSeat(g, card, controller)!.Value);
        }
        // A player picked for a creature already attacking.
        else if (card.InCombat && wasInCombat && controller.Seat == g.ActiveSeat && card.Blocking == null && card.AttackWalker == null && card.AttackTarget is { } nt
                 && nt != wasTarget && nt != controller.Seat && controller.AttackedSeats.Add(nt))
            Rules.PlayerAttacked(g, controller, nt);
        // The Vows: "can't attack you".
        if (card.InCombat && controller.Seat == g.ActiveSeat && card.Blocking == null && (!wasInCombat || wasTarget != card.AttackTarget)
            && card.AttackTarget is { } vt && Rules.CantAttackSeats(g, card).Contains(vt))
            g.Notes.Add(Strings.Get("log.rules.cantAttackPlayer", new { card = card.Id.Name, player = g.Name(vt) }));
        // Goaded: it attacks someone other than who goaded it, if it can.
        if (card.InCombat && controller.Seat == g.ActiveSeat && card.Blocking == null && (!wasInCombat || wasTarget != card.AttackTarget)
            && Rules.GoadedTargetProblem(g, card, controller.Seat, card.AttackTarget) is { } goadNote)
            g.Notes.Add(goadNote);

        if (card.InCombat)
        {
            if (controller.Seat == g.ActiveSeat && Rules.AttackedWalker(g, card) is { } aw)
                return Strings.Get("log.attacksWalker", new { card = what, walker = aw.Id.Name, player = g.Name(card.AttackTarget!.Value) });
            if (card.AttackTarget is { } target && target != controller.Seat)
                return Strings.Get("log.attacks", new { card = what, target = g.Name(target) });
            return Strings.Get(controller.Seat == g.ActiveSeat ? "log.attacking" : "log.blocking", new { card = what });
        }
        if (wasInCombat) return Strings.Get("log.leftCombat", new { card = what });
        return Strings.Get(wasDocked ? "log.fromManaBar" : "log.moved", new { player = actor, card = what });
    }

    public override GameAction? Merge(GameAction next) => next is PlaceAction p && p.CardId == CardId ? p : null;
}

/// <param name="Tapped">Null toggles.</param>
/// <param name="Mana">Tapped for mana of this color (W U B R G C), picked from the several it makes: shown on the mana bar.</param>
public record TapAction(int CardId, bool? Tapped = null, string? Mana = null) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        var tapping = Tapped ?? !card.Tapped;
        // Tapping a creature for mana (from the mana bar, or naming the mana) needs it to have been there since the turn
        // began, like any {T} ability; a plain tap by hand is still allowed.
        if (tapping && !card.Tapped && (Mana != null || card.Docked) && card.Info.Produces != "" && g.TryFind(CardId) is { } tf0 && Rules.Sick(g, tf0.Player, card))
            throw new GameRuleException(Strings.Get("error.rules.sick", new { card = card.Id.Name }));
        // Tapping a mana source by hand (a land, the mana bar, or naming the mana): first-turn mana (GameStats).
        if (tapping && !card.Tapped && card.Info.Produces != "" && (Mana != null || card.Docked || card.IsLand) && g.TryFind(CardId) is { } mf)
            GameStats.ManaMade(g, mf.Player, ManaPayment.MadeBy(g, card));
        card.Tapped = tapping;
        card.TappedFor = card.Tapped && Mana is { Length: 1 } m && "WUBRGC".Contains(m) ? m : null;
        // Shivan Reef: "{T}: Add {U} or {R}. This land deals 1 damage to you." (Hashep Oasis: pay 1 life).
        var pain = card.TappedFor is { } tf && ManaPayment.LifeColors(card).Contains(tf) && g.TryFind(CardId) is { } pf ? pf.Player : null;
        if (pain != null) pain.Life--;
        return pain != null
            ? Strings.Get("log.tappedFor", new { player = g.Name(Seat), card = Shown(card), mana = $"{{{card.TappedFor}}}" })
              + Strings.Get("log.rules.notes", new { notes = Strings.Get("log.rules.painLand", new { card = Shown(card), player = pain.Name }) })
            : card.TappedFor is { } color
            ? Strings.Get("log.tappedFor", new { player = g.Name(Seat), card = Shown(card), mana = $"{{{color}}}" })
            : Strings.Get(card.Tapped ? "log.tapped" : "log.untapped", new { player = g.Name(Seat), card = Shown(card) });
    }
}

public record UntapAllAction : GameAction
{
    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        var tapped = p.Battlefield.Where(c => c.Tapped).ToList();
        if (tapped.Count == 0) throw new GameRuleException(Strings.Get("error.nothingTapped"));
        // "You may choose not to untap": asked about, and tapped until the answer is yes.
        var asked = tapped.Where(c => Rules.AsksToUntap(g, p, c)).ToList();
        foreach (var c in asked) Rules.AskToUntap(g, p, c);
        foreach (var c in tapped.Except(asked)) c.Tapped = false;
        p.UntappedAll = true;
        var n = tapped.Count - asked.Count;
        if (n == 0) return Strings.Get("log.untapAsked", new { player = p.Name });
        return Strings.Get("log.untappedAll", new { player = p.Name, permanents = Strings.Plural("log.permanents", n) });
    }
}

/// <summary>Turn a double-faced card over.</summary>
public record TransformAction(int CardId) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        if (!card.Id.IsDoubleFaced) throw new GameRuleException(Strings.Get("error.noBackFace", new { card = card.Id.Name }));
        card.Transformed = !card.Transformed;
        return Strings.Get("log.transformed", new { player = g.Name(Seat), card = card.Id.Name });
    }
}

public record FaceDownAction(int CardId) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        card.FaceDown = !card.FaceDown;
        card.Manifested = false;
        return Strings.Get(card.FaceDown ? "log.turnedFaceDown" : "log.turnedFaceUp", new { player = g.Name(Seat), card = card.Id.Name });
    }
}

/// <param name="Counter">"+1/+1", "-1/-1", "loyalty", "charge", ... (+1/+1 and -1/-1 cancel out).</param>
public record CounterAction(int CardId, string Counter, int Delta) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        var name = Counter.Trim();
        if (name.Length is 0 or > 20) throw new GameRuleException(Strings.Get("error.counterName20"));
        if (Delta == 0) throw new GameRuleException(Strings.Get("error.nothingToChange"));

        var had = card.Counters.GetValueOrDefault(name);
        card.Counters[name] = had + Delta;
        Rules.CancelCounters(card);
        foreach (var k in card.Counters.Where(kv => kv.Value <= 0 && kv.Key != "loyalty").Select(kv => kv.Key).ToList())
            card.Counters.Remove(k);
        Rules.CountersRemoved(g, card, name, had);
        // A planeswalker with no loyalty left goes to the graveyard.
        if (name == "loyalty") Rules.WalkersOutOfLoyalty(g);

        return Strings.Get(Delta > 0 ? "log.counterAdded" : "log.counterRemoved", new
        {
            player = g.Name(Seat), card = Shown(card),
            counters = Strings.Plural("log.counters", Math.Abs(Delta), new { counter = name }),
        });
    }

    public override GameAction? Merge(GameAction next) =>
        next is CounterAction c && c.CardId == CardId && c.Counter == Counter && c.Delta + Delta != 0
            ? this with { Delta = Delta + c.Delta }
            : null;
}

/// <param name="Target">Whose life; defaults to Seat.</param>
public record LifeAction(int Delta, int? Target = null) : GameAction
{
    public override string Apply(GameState g)
    {
        var p = g.Player(Target ?? Seat);
        if (Delta == 0) throw new GameRuleException(Strings.Get("error.nothingToChange"));
        p.Life += Delta;
        return Strings.Get(Delta > 0 ? "log.lifeGained" : "log.lifeLost", new { player = p.Name, amount = Math.Abs(Delta), life = p.Life });
    }

    public override GameAction? Merge(GameAction next) =>
        next is LifeAction l && l.Target == Target && l.Delta + Delta != 0 ? this with { Delta = Delta + l.Delta } : null;
}

/// <param name="Counter">"poison", "energy", "experience", or "Commander: {name}" for commander damage.</param>
public record PlayerCounterAction(string Counter, int Delta, int? Target = null) : GameAction
{
    public override string Apply(GameState g)
    {
        var p = g.Player(Target ?? Seat);
        var name = Counter.Trim();
        if (name.Length is 0 or > 40) throw new GameRuleException(Strings.Get("error.counterName40"));
        if (Delta == 0) throw new GameRuleException(Strings.Get("error.nothingToChange"));
        var value = Math.Max(0, p.Counters.GetValueOrDefault(name) + Delta);
        if (value == 0) p.Counters.Remove(name);
        else p.Counters[name] = value;
        return Strings.Get("log.playerCounter", new { player = p.Name, counter = name, delta = BoostAction.Signed(Delta), value });
    }

    public override GameAction? Merge(GameAction next) =>
        next is PlayerCounterAction c && c.Counter == Counter && c.Target == Target && c.Delta + Delta != 0
            ? this with { Delta = Delta + c.Delta }
            : null;
}

public record ShuffleAction(int Seed = 0) : GameAction
{
    public override GameAction Prepare() => this with { Seed = Random.Shared.Next() };

    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        GameState.Shuffle(p.Library, Seed);
        return Strings.Get("log.shuffled", new { player = p.Name, hash = p.LibraryHash() });
    }
}

public record MillAction(int Count = 1) : GameAction
{
    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        if (p.Library.Count == 0) throw new GameRuleException(Strings.Get("error.millEmpty"));
        var n = Math.Min(Number(Count), p.Library.Count);
        var milled = p.Library.Take(n).ToList();
        p.Library.RemoveRange(0, n);
        p.Graveyard.AddRange(milled);
        return Strings.Get("log.milled", new { player = p.Name, cards = string.Join(Strings.Get("list.comma"), milled.Select(c => c.Id.Name)) });
    }
}

/// <summary>Shuffle the hand into the library and draw a new one. Also how the opening hand is drawn.</summary>
public record MulliganAction(int Count = 7, int Seed = 0) : GameAction
{
    public override GameAction Prepare() => this with { Seed = Random.Shared.Next() };

    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        var n = Number(Count, max: 20);
        var hadHand = p.Hand.Count > 0;
        p.Library.AddRange(p.Hand);
        p.Hand.Clear();
        GameState.Shuffle(p.Library, Seed);
        var hash = p.LibraryHash();
        n = Math.Min(n, p.Library.Count);
        p.Hand.AddRange(p.Library.Take(n));
        p.Library.RemoveRange(0, n);
        if (hadHand) p.Stats.Mulligans++;
        return hadHand
            ? Strings.Get("log.mulligan", new { player = p.Name, hash, cards = Strings.Plural("log.cards", n) })
            : Strings.Get("log.openingHand", new { player = p.Name, hash, n });
    }
}

public record NextTurnAction : GameAction
{
    public override string Apply(GameState g)
    {
        // The rest of the turn (its end step, if it hasn't begun yet).
        Rules.ToPhase(g, TurnPhase.End);
        // What the player whose turn ends left waiting: they had their turn to do it (or did it by hand). What their
        // end step brought stays, to be done after.
        var endStep = g.Pending.Where(t => !g.WaitingBeforeEndStep.Contains(t.Id)).Select(t => t.Id).ToHashSet();
        Rules.DeclineQuestions(g, g.ActiveSeat, t => !endStep.Contains(t.Id));
        var left = g.Pending.RemoveAll(t => t.Seat == g.ActiveSeat && g.WaitingBeforeEndStep.Contains(t.Id));
        if (left > 0) g.Notes.Add(Strings.Plural("log.rules.dropped", left));
        g.Played = null;
        // End of turn: "until end of turn" boosts wear off, and whatever was in combat steps back off the front line.
        foreach (var p in g.Players) (p.LandsPlayed, p.Draws, p.UntappedAll, p.AttackersThisTurn, p.CreatureSpellsThisTurn, p.OtherSpellsThisTurn, p.ExtraLands) = (0, 0, false, 0, 0, 0, 0);
        foreach (var p in g.Players)
        {
            if (p.Pool != "") g.Notes.Add(Strings.Get("log.rules.poolEmptied", new { player = p.Name, n = p.Pool.Length }));
            p.Pool = "";
            p.AttackedSeats.Clear();
        }
        // The Nipton Lottery: control "until end of turn" ends.
        foreach (var c in g.Players.SelectMany(p => p.Battlefield).Where(c => c.ControlUntilTurn != 0).ToList()) Rules.ReturnControl(g, c);
        g.GoneTokens.Clear();
        foreach (var p in g.Players)
        foreach (var c in p.Battlefield.ToList())
        {
            c.Boosts.RemoveAll(b => b.SourceCardId == null);
            c.TempKeywords.Clear();
            c.ColorLayers = [.. c.ColorLayers.Where(l => !l.EndOfTurn)];
            c.AllCreatureTypes = null;
            c.BasePt = null;
            c.TempAbilities = [];
            if (c.TrueInfo is { } real && c.BecameBy == null) (c.Info, c.TrueInfo) = (real, null);
            c.Borrowed = null;
            c.Crewed = false;
            if (!c.AnimatedForever) c.Animated = null;
            c.AttackTarget = c.Blocking = null;
            var (homeX, homeY, homeDocked) = (c.HomeX, c.HomeY, c.HomeDocked);
            (c.HomeX, c.HomeY, c.HomeDocked) = (null, null, false);
            if (!c.InCombat) continue;
            // Back where it was before it went to the front line (its mana bar, for a mana creature from there).
            if (homeDocked) c.Docked = true;
            else if (homeX is { } hx && homeY is { } hy && hy > GameState.CombatLine) (c.X, c.Y) = (hx, hy);
            else c.Y = GameState.CombatLine + 0.14;
            var n = 0;
            foreach (var a in g.AttachedTo(p, c).OrderBy(a => a.Z).Reverse().ToList()) g.TuckUnder(a, c, n++);
        }
        Rules.EndCopies(g, l => l.EndOfTurn);
        // The next player still in the game (everyone out: the next one anyway).
        var seats = g.Players.Select(p => p.Seat).ToList();
        var i = seats.IndexOf(g.ActiveSeat);
        var next = Enumerable.Range(1, seats.Count).Select(k => seats[(i + k) % seats.Count]).FirstOrDefault(s => !g.Player(s).Lost);
        g.ActiveSeat = next != 0 ? next : seats[(i + 1) % seats.Count];
        g.Turn++;
        g.Phase = TurnPhase.Upkeep;
        g.WaitingBeforeEndStep = [];
        var starting = g.Player(g.ActiveSeat);
        (starting.PreviousTurnStart, starting.LastTurnStart) = (starting.LastTurnStart, g.Turn);
        // Goad lasts until the goading player's next turn.
        foreach (var c in g.Players.SelectMany(p => p.Battlefield))
        {
            c.GoadedBy.Remove(g.ActiveSeat);
            if (c.UnblockableUntil == g.ActiveSeat) c.UnblockableUntil = 0;
        }
        // Shapesharer: a copy "until your next turn"; that of a player who is out ends when their turn would have come.
        var begun = Enumerable.Range(1, seats.Count).Select(k => seats[(i + k) % seats.Count]).TakeWhile(s => s != g.ActiveSeat).Append(g.ActiveSeat).ToHashSet();
        Rules.EndCopies(g, l => begun.Contains(l.Seat));
        // Bruse Tarl: "you may cast it until the end of your next turn": this turn too, the last one if it is theirs.
        foreach (var c in g.Players.SelectMany(p => p.Exile).Where(c => c.PlayableNextTurnOf != 0))
        {
            c.PlayableTurn = g.Turn;
            if (c.PlayableNextTurnOf == g.ActiveSeat) c.PlayableNextTurnOf = 0;
        }
        g.Player(g.ActiveSeat).Stats.Turns++;
        // "At the beginning of the next turn's upkeep" (Arcane Denial), whoever's turn it is.
        Rules.FireDelayed(g, upkeep: true);
        Rules.TurnEvent(g, TriggerEvent.Upkeep, g.ActiveSeat);
        foreach (var saga in g.Player(g.ActiveSeat).Battlefield.Where(c => c.Type.Contains("Saga") && !c.FaceDown).ToList())
            Rules.AddLore(g, saga, g.Player(g.ActiveSeat));
        Rules.SuspendUpkeep(g, g.ActiveSeat);
        // Nothing to draw: the draw step happens now (otherwise with the turn's draw, see DrawAction).
        if (g.Player(g.ActiveSeat).Library.Count == 0) Rules.DrawStep(g, g.ActiveSeat);
        return Strings.Get("log.turn", new { turn = g.Turn, player = g.Name(g.ActiveSeat) });
    }
}

/// <summary>Move the active player's turn on to <paramref name="Phase"/> (later in the turn only; undo goes back), or
/// to the next phase when it is null. Past the end step is <see cref="NextTurnAction"/>.</summary>
public record PhaseAction(TurnPhase? Phase = null) : GameAction
{
    public override string Apply(GameState g)
    {
        if (Seat != g.ActiveSeat) throw new GameRuleException(Strings.Get("error.phase.notYourTurn"));
        var to = Phase ?? (g.Phase < TurnPhase.End ? g.Phase + 1 : throw new GameRuleException(Strings.Get("error.phase.last")));
        if (!Enum.IsDefined(to)) throw new GameRuleException(Strings.Get("error.phase.unknown"));
        if (to <= g.Phase)
            throw new GameRuleException(Strings.Get("error.phase.back", new { phase = Name(g.Phase), to = Name(to) }));
        Rules.ToPhase(g, to);
        return Strings.Get("log.phase", new { player = g.Name(Seat), phase = Name(to) });
    }

    public static string Name(TurnPhase p) => Strings.Get($"phase.{p}");
}

/// <summary>Make a token copy of a card on the battlefield, next to it.</summary>
public record CopyAction(int CardId) : GameAction
{
    /// <summary>"Create a token that's a copy of target creature": the copy is this player's, not the original's controller's.</summary>
    public int? ToSeat { get; init; }

    public override string Apply(GameState g)
    {
        var (owner, zone, card) = g.Find(CardId);
        var controller = ToSeat is { } ts ? g.Player(ts) : owner;
        if (zone != Zone.Battlefield) throw new GameRuleException(Strings.Get("error.copyOnlyBattlefield"));
        var copy = card.Clone();
        copy.CardId = g.NextCardId++;
        copy.IsToken = true;
        copy.Printed = null;
        copy.CopyLayers.Clear(); // what it is now, for good
        copy.IsCommander = false;
        copy.TimesCast = 0;
        copy.Tapped = copy.Prepared = copy.Masked = false;
        copy.Counters.Clear();
        copy.Boosts.Clear();
        copy.AllCreatureTypes = null;
        copy.TypesSetAt = 0;
        copy.Stamp = g.NextStamp++;
        copy.BasePt = null;
        copy.AttachedTo = copy.AttackTarget = null;
        if (!copy.Docked) (copy.X, copy.Y) = g.FreeSpot(controller, copy, card);
        controller.Battlefield.Add(copy);
        g.BringToFront(copy);
        Rules.Entered(g, copy, controller);
        Rules.Created(g, copy, controller);
        TokenAction.Extras(g, controller, 1);
        return Strings.Get("log.tokenCopy", new { player = g.Name(Seat), card = Shown(card) });
    }
}

/// <summary>
/// Create tokens. With <paramref name="TokenUuid"/> (picked in the token picker) it is that MTGJson token, with its
/// art; with just a <paramref name="Name"/> it is the token of that name if there is one ("2/2 Zombie", "Treasure"),
/// else a blank card with the name on it.
/// </summary>
/// <remarks><see cref="Card"/> is looked up by the server when the action comes in (GameApi) and stored on the
/// action, so replays don't need the catalog.</remarks>
public record TokenAction(string Name = "", int Count = 1, string? TokenUuid = null) : GameAction
{
    public Cards.TokenCard? Card { get; init; }
    /// <summary>Made tapped ("create two tapped 1/1 green Squirrel creature tokens").</summary>
    public bool Tapped { get; init; }
    /// <summary>Made attached to this card (Royal Role). A Role replaces the creator's other Roles on it.</summary>
    public int? AttachTo { get; init; }
    /// <summary>The extra tokens of Chatterfang / Peregrin Took themselves: not added to again.</summary>
    public bool NoExtras { get; init; }

    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        var name = Card?.Label ?? Name.Trim();
        if (name.Length is 0 or > 40) throw new GameRuleException(Strings.Get("error.tokenName"));
        var n = Number(Count);
        var (power, toughness) = Card is { } tc ? (tc.Power, tc.Toughness) : CardInfo.StatsFromName(name);
        var type = Card?.Type ?? "Token";
        var info = new CardInfo(type, power, toughness, CardInfo.ManaOf(type, Card?.Text)).WithRules(Card?.Name ?? name, Card?.Text);
        for (var i = 0; i < n; i++)
        {
            var token = new GameCard
            {
                CardId = g.NextCardId++, Owner = Seat, IsToken = true,
                Info = info,
                Id = Card is { } c
                    ? new MtgCardId(c.Name, c.TokenUuid, c.ArtUuid, c.CardBackUuid, c.BackFaceTokenUuid,
                        c.BackFaceTokenUuid != null ? "double_faced_token" : "token")
                    : new MtgCardId(name, "", "", null),
                Transformed = Card?.Back ?? false, // the back face of a double-faced token: that side up
            };
            if (AttachTo is { } hostId && g.TryFind(hostId) is { Zone: Zone.Battlefield } host)
            {
                if (token.Type.Contains("Role"))
                    foreach (var old in p.Battlefield.Where(o => o.AttachedTo == hostId && o.Type.Contains("Role")).ToList())
                        new MoveAction(old.CardId, Zone.Graveyard) { Seat = Seat }.Apply(g);
                token.AttachedTo = hostId;
                g.TuckUnder(token, host.Card, g.Players.SelectMany(x => x.Battlefield).Count(o => o.AttachedTo == hostId));
            }
            else g.PlaceToken(p, token);
            p.Battlefield.Add(token);
            g.BringToFront(token);
            Rules.Entered(g, token, p);
            token.Tapped |= Tapped; // after: made tapped on purpose, not "entered tapped" in the log
            Rules.Created(g, token, p);
        }
        if (!NoExtras) Extras(g, p, n);
        return Strings.Plural("log.tokens", n, new { player = p.Name, name });
    }

    /// <summary>Chatterfang, Peregrin Took: more tokens with these. The one-more ones first (Food), then the that-many
    /// ones (Squirrels) counting them too: the order that makes the most.</summary>
    public static void Extras(GameState g, GamePlayer p, int made)
    {
        var extras = p.Battlefield.SelectMany(s => Rules.Abilities(s).Where(a => a.Kind == AbilityKind.Static)
                .SelectMany(a => a.Effects).OfType<TokenExtraEffect>().Select(e => (Source: s, Effect: e)))
            .OrderBy(x => x.Effect.ThatMany).ToList();
        foreach (var (source, e) in extras)
        {
            var k = e.ThatMany ? made : 1;
            for (var left = k; left > 0; left -= 100)
                new TokenAction(e.Label, Math.Min(left, 100)) { Seat = p.Seat, Card = e.Card, NoExtras = true }.Apply(g);
            made += k;
            g.Notes.Add(Strings.Get("log.rules.tokenExtra", new { n = k, name = e.Card?.Label ?? e.Label, card = source.Id.Name }));
        }
    }
}

/// <param name="Sides">2 is a coin flip.</param>
/// <param name="Count">How many dice (or coins) at once; the first comes out as it did when one was all there was.</param>
public record RollAction(int Sides = 6, int Seed = 0, int Count = 1) : GameAction
{
    public const int MaxCount = 30;

    public override GameAction Prepare() => this with { Seed = Random.Shared.Next() };

    public override string Apply(GameState g)
    {
        if (Sides is < 2 or > 1000) throw new GameRuleException(Strings.Get("error.diceSides"));
        if (Count is < 1 or > MaxCount) throw new GameRuleException(Strings.Get("error.diceCount", new { max = MaxCount }));
        var rng = new Random(Seed);
        var results = Enumerable.Range(0, Count).Select(_ => rng.Next(Sides) + 1).ToArray();
        g.LastRoll = new DiceRoll(Seat, Sides, results, ++g.RollCount);
        if (Sides > 2) g.Player(Seat).Stats.TopRolls += results.Count(r => r == Sides);
        string Coin(int r) => Strings.Get(r == 1 ? "log.heads" : "log.tails");
        var comma = Strings.Get("list.comma");
        if (Count == 1)
            return Sides == 2
                ? Strings.Get("log.coin", new { player = g.Name(Seat), result = Coin(results[0]) })
                : Strings.Get("log.roll", new { player = g.Name(Seat), sides = Sides, result = results[0] });
        return Sides == 2
            ? Strings.Get("log.coins", new { player = g.Name(Seat), count = Count, results = string.Join(comma, results.Select(Coin)), heads = results.Count(r => r == 1) })
            : Strings.Get("log.rolls", new { player = g.Name(Seat), count = Count, sides = Sides, results = string.Join(comma, results), total = results.Sum() });
    }
}

/// <summary>Show a card to everyone: it is displayed large in the center of the table. Works from any zone, hand included.</summary>
public record RevealAction(int CardId) : GameAction
{
    public override string Apply(GameState g)
    {
        var (_, zone, card) = g.Find(CardId);
        var shown = card.Clone();
        shown.FaceDown = false;
        g.Revealed = new RevealedCard(Seat, shown, ++g.RevealCount);
        return Strings.Get("log.revealed", new { player = g.Name(Seat), card = card.Id.Name, from = FromZone(zone) });
    }
}

/// <summary>
/// Looked at another player's hand or library (picking a card from it, on the phone). Changes nothing; it is an
/// action so it shows in the log for everyone. Looking again at the same zone right away is one log line.
/// </summary>
public record LookAction(int Target, Zone Zone) : GameAction
{
    public override string Apply(GameState g)
    {
        if (Zone is not (Zone.Hand or Zone.Library)) throw new GameRuleException(Strings.Get("error.lookHidden"));
        var target = g.Player(Target);
        if (Target == Seat) throw new GameRuleException(Strings.Get("error.ownZone"));
        return Strings.Get("log.looked", new { player = g.Name(Seat), name = target.Name, zone = ZoneName(Zone) });
    }

    public override GameAction? Merge(GameAction next) => next == this ? this : null;
}

[JsonConverter(typeof(JsonStringEnumConverter<PickMode>))]
public enum PickMode { Chosen, Random, Top }

/// <summary>
/// The phone's "pick N cards from players' zone" menu, as one action and one log line: up to
/// <paramref name="Count"/> cards from each of <paramref name="Targets"/>' <paramref name="From"/> zone, put
/// <paramref name="To"/> (a hand or battlefield: <paramref name="ToSeat"/>'s; other zones: each card's owner's).
/// Random: picked here, from <paramref name="Seed"/>, so nobody sees the hidden ones and replays pick the same.
/// Top: the top cards of each library. Chosen: exactly <paramref name="CardIds"/>, picked by looking (the phone
/// posts a <see cref="LookAction"/> before showing another player's hand or library).
/// </summary>
public record PickAction(int[] Targets, Zone From, Zone To, int Count = 1, PickMode Mode = PickMode.Chosen,
    int[]? CardIds = null, int? ToSeat = null, bool Bottom = false, int Seed = 0) : GameAction
{
    public override GameAction Prepare() => Mode == PickMode.Random ? this with { Seed = Random.Shared.Next() } : this;

    public override string Apply(GameState g)
    {
        if (Targets is not { Length: > 0 }) throw new GameRuleException(Strings.Get("error.pickPlayer"));
        if (From == Zone.Sideboard || To == Zone.Sideboard) throw new GameRuleException(Strings.Get("error.notSideboard"));
        if (Mode == PickMode.Top && From != Zone.Library) throw new GameRuleException(Strings.Get("error.onlyLibraryTop"));
        var n = Number(Count);

        var picked = new List<(GamePlayer From, GameCard Card)>();
        foreach (var p in Targets.Distinct().Select(g.Player))
        {
            var zone = p.Cards(From);
            List<GameCard> cards;
            if (Mode == PickMode.Random)
            {
                cards = zone.ToList();
                GameState.Shuffle(cards, Seed ^ (p.Seat * 7919));
                cards = cards.Take(n).ToList();
            }
            else cards = Mode == PickMode.Top ? zone.Take(n).ToList() : zone.Where(c => CardIds?.Contains(c.CardId) == true).ToList();
            picked.AddRange(cards.Select(c => (p, c)));
        }
        if (Mode == PickMode.Chosen && picked.Count != (CardIds?.Distinct().Count() ?? 0))
            throw new GameRuleException(Strings.Get("error.cardsGone"));
        if (picked.Count == 0) throw new GameRuleException(Strings.Get("error.noCardsToPick"));

        // Names before moving (moving turns face-down cards up). Hidden there and hidden where they go: not named.
        var named = picked.All(x => (IsPublic(From) && !(From == Zone.Battlefield && x.Card.FaceDown) && !x.Card.Foretold) || IsPublic(To));
        var names = picked.Select(x => x.Card.Id.Name).ToList();
        var owners = picked.Select(x => x.Card.Owner).Distinct().ToList();
        foreach (var (_, card) in picked)
            new MoveAction(card.CardId, To, ToSeat, Bottom) { Seat = Seat }.Apply(g);

        var ownerWhose = owners.Count == 1 ? Whose(g.Player(owners[0])) : Strings.Get("whose.owners");
        var sources = string.Join(Strings.Get("list.and"), picked.Select(x => x.From).Distinct()
            .Select(p => Strings.Get("log.pick.source", new { whose = Whose(p), zone = ZoneName(From) })));
        var comma = Strings.Get("list.comma");
        var what = !named ? Strings.Plural("log.cards", picked.Count)
            : names.Count <= 8 ? string.Join(comma, names)
            : Strings.Get("log.pick.andMore", new { names = string.Join(comma, names.Take(8)), count = names.Count - 8 });
        var into = To switch
        {
            Zone.Hand => Strings.Get("into.zone", new { whose = ToSeat is { } h ? Whose(g.Player(h)) : ownerWhose, zone = ZoneName(To) }),
            Zone.Battlefield => ToSeat is { } b && b != Seat ? Strings.Get("into.otherBattlefield", new { name = g.Name(b) }) : Strings.Get("into.battlefield"),
            Zone.Library => Strings.Get(Bottom ? "into.libraryBottom" : "into.libraryTop", new { whose = ownerWhose }),
            Zone.Exile => Strings.Get("into.exile"),
            Zone.Command => Strings.Get("into.command"),
            _ => Strings.Get("into.zone", new { whose = ownerWhose, zone = ZoneName(To) }),
        };
        var how = Strings.Get(Mode switch
        {
            PickMode.Random => "log.pick.random",
            PickMode.Top => "log.pick.top",
            _ => "log.pick.chosen",
        }, new { what, sources });
        return Strings.Get("log.pick", new
        {
            player = g.Name(Seat), how, into,
            them = Strings.Get(picked.Count == 1 ? "log.pick.it" : "log.pick.them"),
        });
    }
}

/// <summary>
/// Target took Delta damage from a commander (negative to correct a mistake). It is tracked per commander, and as
/// it is real damage it comes off their life too. 21 from one commander loses the game.
/// </summary>
public record CommanderDamageAction(int CommanderCardId, int Delta, int? Target = null) : GameAction
{
    public const int Lethal = 21;

    public override string Apply(GameState g)
    {
        var p = g.Player(Target ?? Seat);
        var (_, _, commander) = g.Find(CommanderCardId);
        if (!commander.IsCommander) throw new GameRuleException(Strings.Get("error.notCommander", new { card = commander.Id.Name }));
        if (Delta == 0) throw new GameRuleException(Strings.Get("error.nothingToChange"));

        var before = p.CommanderDamage.GetValueOrDefault(CommanderCardId);
        var total = Math.Max(0, before + Delta);
        var change = total - before;
        if (change == 0) throw new GameRuleException(Strings.Get("error.noDamageToTakeBack", new { player = p.Name, card = commander.Id.Name }));
        if (total == 0) p.CommanderDamage.Remove(CommanderCardId);
        else p.CommanderDamage[CommanderCardId] = total;
        p.Life -= change;
        if (commander.Owner != p.Seat) g.Player(commander.Owner).Stats.CommanderDamage += change; // taking some back takes it back

        var what = Strings.Get(change > 0 ? "log.cmdDamage.took" : "log.cmdDamage.takenBack",
            new { player = p.Name, amount = Math.Abs(change), card = commander.Id.Name });
        return Strings.Get("log.cmdDamage", new
        {
            what, total, life = p.Life,
            lethal = total >= Lethal && before < Lethal ? Strings.Get("log.cmdDamage.lethal", new { player = p.Name }) : "",
        });
    }

    public override GameAction? Merge(GameAction next) =>
        next is CommanderDamageAction c && c.CommanderCardId == CommanderCardId && c.Target == Target && c.Delta + Delta != 0
            ? this with { Delta = Delta + c.Delta }
            : null;
}

/// <summary>
/// Count a cast of a commander from the command zone (negative to take one back). Each cast so far makes the next
/// cost {2} more: the commander tax. Counted by hand, as a commander can leave the command zone without being cast.
/// </summary>
public record CommanderTaxAction(int CardId, int Delta) : GameAction
{
    public const int PerCast = 2;

    public override string Apply(GameState g)
    {
        var (_, _, card) = g.Find(CardId);
        if (!card.IsCommander) throw new GameRuleException(Strings.Get("error.notCommander", new { card = card.Id.Name }));
        if (Delta == 0) throw new GameRuleException(Strings.Get("error.nothingToChange"));
        var before = card.TimesCast;
        card.TimesCast = Math.Clamp(before + Delta, 0, 99);
        if (card.TimesCast == before) throw new GameRuleException(Strings.Get("error.noTaxToTakeBack", new { card = card.Id.Name }));
        return Strings.Get("log.cmdTax", new
        {
            player = g.Name(Seat), card = card.Id.Name,
            change = BoostAction.Signed((card.TimesCast - before) * PerCast), tax = card.TimesCast * PerCast,
        });
    }

    public override GameAction? Merge(GameAction next) =>
        next is CommanderTaxAction c && c.CardId == CardId && c.Delta + Delta != 0 ? this with { Delta = Delta + c.Delta } : null;
}

/// <summary>
/// Scry N: the top N cards of the library, rearranged. <paramref name="Top"/> goes back on top (first = next draw),
/// <paramref name="Bottom"/> goes under the library (last = very bottom). Together they must be exactly the top N.
/// Done on the player's phone; the log doesn't say which cards went where.
/// </summary>
public record ScryAction(int[]? Top = null, int[]? Bottom = null) : GameAction
{
    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        int[] top = Top ?? [], bottom = Bottom ?? [];
        var n = Number(top.Length + bottom.Length);
        if (n > p.Library.Count) throw new GameRuleException(Strings.Get("error.notEnoughLibrary"));

        var looked = p.Library.Take(n).ToDictionary(c => c.CardId);
        var given = top.Concat(bottom).ToList();
        if (given.Distinct().Count() != n || !given.All(looked.ContainsKey))
            throw new GameRuleException(Strings.Get("error.scryChanged"));

        p.Library.RemoveRange(0, n);
        p.Library.InsertRange(0, top.Select(id => looked[id]));
        p.Library.AddRange(bottom.Select(id => looked[id]));
        return Strings.Get("log.scried", new { player = p.Name, n, top = top.Length, bottom = bottom.Length });
    }
}

/// <summary>
/// Several actions done at once (cards picked with the table's rectangle selection): one undo step and one log line.
/// All or nothing: if any of them can't be done, none are. Every inner action is done by the batch's Seat.
/// </summary>
/// <param name="Label">What was done, for the log when there are many ("tapped", "moved to the graveyard").</param>
public record BatchAction(GameAction[] Actions, string Label = "") : GameAction
{
    private const int MaxActions = 200;

    public override GameAction Prepare()
    {
        Check();
        return this with { Actions = Actions.Select(a => (a with { Seat = Seat }).Prepare()).ToArray() };
    }

    public override string Apply(GameState g)
    {
        Check();
        var actor = g.Name(Seat);
        var lines = Actions.Select(a => (a with { Seat = Seat }).Apply(g)).ToList();
        if (lines.Count == 1) return lines[0];
        // Each line starts with the actor's name; say it once.
        var parts = lines.Select(l => l.StartsWith(actor + " ") ? l[(actor.Length + 1)..] : l).ToList();
        var text = string.Join(Strings.Get("log.batch.separator"), parts);
        return text.Length <= 300 || Label == ""
            ? Strings.Get("log.batch", new { player = actor, actions = text })
            : Strings.Get("log.batch.summary", new { player = actor, label = Label.Trim(), count = lines.Count });
    }

    private void Check()
    {
        if (Actions is not { Length: > 0 }) throw new GameRuleException(Strings.Get("error.nothingSelected"));
        if (Actions.Length > MaxActions) throw new GameRuleException(Strings.Get("error.tooManyCards"));
        // Tokens are looked up by the API before they reach the game; batches of batches aren't needed.
        if (Actions.Any(a => a is BatchAction or TokenAction)) throw new GameRuleException(Strings.Get("error.notBatchable"));
    }

    /// <summary>Nudging the same group again (dragging it twice in a row) stays one undo step.</summary>
    public override GameAction? Merge(GameAction next) =>
        next is BatchAction b && Actions.All(a => a is PlaceAction) && b.Actions.All(a => a is PlaceAction) &&
        Actions.Select(a => ((PlaceAction)a).CardId).Order().SequenceEqual(b.Actions.Select(a => ((PlaceAction)a).CardId).Order())
            ? b
            : null;
}

/// <summary>Attach a card (aura, equipment, ...) to another card on the battlefield, or take it off (null).</summary>
public record AttachAction(int CardId, int? TargetCardId) : GameAction
{
    public override string Apply(GameState g)
    {
        var (controller, zone, card) = g.Find(CardId);
        if (zone != Zone.Battlefield) throw new GameRuleException(Strings.Get("error.notOnBattlefield"));
        var what = Shown(card);

        if (TargetCardId is not { } targetId)
        {
            if (card.AttachedTo is not { } hostId) throw new GameRuleException(Strings.Get("error.notAttached", new { card = what }));
            var host = g.Players.SelectMany(p => p.Battlefield).FirstOrDefault(c => c.CardId == hostId);
            card.AttachedTo = null;
            (card.X, card.Y) = g.FreeSpot(controller, card, host != null && controller.Battlefield.Contains(host) ? host : null);
            g.BringToFront(card);
            return Strings.Get("log.unattached", new { player = g.Name(Seat), card = what });
        }

        var (hostController, hostZone, target) = g.Find(targetId);
        if (hostZone != Zone.Battlefield) throw new GameRuleException(Strings.Get("error.attachOnBattlefield"));
        if (target == card) throw new GameRuleException(Strings.Get("error.attachSelf"));
        for (var c = target; c.AttachedTo is { } up; c = g.Find(up).Card)
            if (up == card.CardId) throw new GameRuleException(Strings.Get("error.attachLoop", new { target = target.Id.Name, card = what }));

        card.AttachedTo = target.CardId;
        card.AttackTarget = null;
        if (hostController == controller)
        {
            var i = 0;
            foreach (var a in g.AttachedTo(controller, target).OrderBy(c => c.Z).Reverse().ToList()) g.TuckUnder(a, target, i++);
        }
        g.BringToFront(target);
        return Strings.Get("log.attached", new { player = g.Name(Seat), card = what, target = Shown(target) });
    }
}

/// <summary>
/// A temporary +P/+T (either can be negative). With <paramref name="SourceCardId"/> it lasts while that card is on
/// the battlefield ("other Zombies you control get +1/+1"); without, until the end of the turn.
/// </summary>
public record BoostAction(int CardId, int Power, int Toughness, int? SourceCardId = null) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        if (Power == 0 && Toughness == 0) throw new GameRuleException(Strings.Get("error.nothingToChange"));
        if (Math.Abs(Power) > 99 || Math.Abs(Toughness) > 99) throw new GameRuleException(Strings.Get("error.boostTooBig"));
        var until = Strings.Get("log.boost.eot");
        if (SourceCardId is { } src)
        {
            var source = g.FindOnBattlefield(src);
            until = source == card ? Strings.Get("log.boost.self") : Strings.Get("log.boost.while", new { card = Shown(source) });
        }
        card.Boosts.Add(new Boost(Power, Toughness, SourceCardId));
        return Strings.Get("log.boost", new
        {
            card = card.FaceDown ? Strings.Get("card.aFaceDownStart") : card.Id.Name,
            pt = $"{Signed(Power)}/{Signed(Toughness)}", until,
        });
    }

    public static string Signed(int n) => n >= 0 ? $"+{n}" : n.ToString();
}

/// <summary>End a boost early (by its index in the card's list).</summary>
public record RemoveBoostAction(int CardId, int Index) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        if (Index < 0 || Index >= card.Boosts.Count) throw new GameRuleException(Strings.Get("error.boostGone"));
        var b = card.Boosts[Index];
        card.Boosts.RemoveAt(Index);
        return Strings.Get("log.boostEnded", new
        {
            player = g.Name(Seat), card = Shown(card),
            pt = $"{BoostAction.Signed(b.Power)}/{BoostAction.Signed(b.Toughness)}",
        });
    }
}

/// <summary>
/// Cast a card the way the rules allow, tapping mana for it: the untapped lands (then other mana sources) that pay
/// its cost are tapped, and it goes onto the battlefield, or for an instant or sorcery is shown to everyone and goes
/// to the graveyard. A land is played instead (one a turn). Commanders cast from the command zone pay the tax and
/// count the cast. Refused, with the reason, when it can't be done (no mana, not your turn...); "Play" still puts any
/// card out by hand.
/// </summary>
/// <param name="X">The value of {X} in the cost, and of "pay X life" (<see cref="SpellLife"/>).</param>
/// <param name="Suspend">Suspend it instead of casting it (cards with no mana cost, like Mox Tantalite, always are).</param>
/// <param name="Kicks">Times its kicker or buyback cost is paid too (0 or 1; multikicker, replicate and squad any).</param>
/// <param name="PayCost">Pay its mana cost even when Darksteel Monolith could make it free (keeping that for later).</param>
/// <param name="Half">Split card (Find // Finality): 1 casts the second half instead of the first, 2 both
/// together (fuse, <see cref="Fusing"/>). A prepared creature
/// on the battlefield: 1 casts a copy of its prepare spell (<see cref="Preparing"/>).</param>
/// <param name="Sources">The mana sources (card ids; mana pool entries too) the player picked to pay with; null: the
/// game picks (<see cref="ManaPayment"/>).</param>
/// <param name="Evoke">Cast it for its evoke cost (<see cref="Evoking"/>).</param>
/// <param name="FaceDown">Cast it face down for {3} (morph, <see cref="FaceDownCards"/>).</param>
public record CastAction(int CardId, int X = 0, bool Suspend = false, int Kicks = 0, bool PayCost = false, int Half = 0, int[]? Sources = null, bool Evoke = false, bool FaceDown = false) : GameAction
{
    /// <summary>Cast for its miracle cost as it was drawn (<see cref="MiracleCastEffect"/>): at any time.</summary>
    public bool Miracle { get; init; }

    /// <summary>With <see cref="FaceDown"/>: cast by Illusionary Mask's ability as it resolves (<see cref="CastMaskedEffect"/>):
    /// without paying anything, morph or not. Never from a player's own request.</summary>
    [JsonIgnore]
    public bool Masked { get; init; }

    /// <summary>Run <paramref name="body"/> with <paramref name="card"/> as the half being cast (its info swapped in
    /// for the time, so cost, type, flash and the spell's effects are that half's), or throws why that half can't be
    /// cast from <paramref name="zone"/>.</summary>
    public static T AsHalf<T>(GameCard card, Zone zone, int half, Func<T> body)
    {
        var full = card.Real;
        if (half != 0)
        {
            // A prepare spell isn't a half of its card: see Preparing.
            if (full.PrepareSpell is { } spell) throw new GameRuleException(Strings.Get("error.cast.notPrepared", new { card = card.Id.Name, spell }));
            if (half == Fusing.Both)
            {
                if (Fusing.AsFused(full) is not { } fused) throw new GameRuleException(Strings.Get("error.cast.noFuse", new { card = card.Id.Name }));
                if (zone != Zone.Hand) throw new GameRuleException(Strings.Get("error.cast.fuseFromHand", new { card = card.Id.Name }));
                card.Info = fused;
            }
            else if (half != 1 || full.Other is not { } other) throw new GameRuleException(Strings.Get("error.cast.noHalf", new { card = card.Id.Name }));
            else if (full.Aftermath && zone != Zone.Graveyard)
                throw new GameRuleException(Strings.Get("error.cast.aftermath", new { card = card.Id.Name, half = HalfName(card, 1) }));
            else card.Info = other;
        }
        try { return body(); }
        finally { card.Info = full; }
    }

    /// <summary>"Find" or "Finality" of "Find // Finality".</summary>
    public static string HalfName(GameCard card, int half) => card.Id.Name.Split(" // ") is var parts && half < parts.Length ? parts[half] : card.Id.Name;

    /// <summary>What casting it takes. <see cref="Land"/>: it is a land, played rather than cast. <see cref="Suspended"/>:
    /// it is suspended (exiled with time counters) instead.</summary>
    public sealed record Plan(ManaPayment.Payment Payment, int Tax, bool Land, bool Suspended = false)
    {
        /// <summary>Darksteel Monolith that let it be cast for {0}.</summary>
        public int? FreeBy { get; init; }
    }

    /// <summary>Is casting <paramref name="card"/> from its owner's graveyard using its own escape (rather than flashback
    /// or another card's permission)?</summary>
    public static bool Escapes(GameState g, int seat, GamePlayer from, Zone zone, GameCard card) =>
        zone == Zone.Graveyard && card.Info.Escape != null && card.Info.Flashback == null && from.Seat == seat
        && Rules.GraveyardCastSource(g, seat, card, false) == null;

    /// <summary>Is casting <paramref name="card"/> from the hand suspending it?</summary>
    public static bool Suspends(GameCard card, Zone zone, bool asked) =>
        zone == Zone.Hand && card.Info.Suspend != null && (asked || card.Info.ManaCost == null);

    /// <summary>How <paramref name="seat"/> can cast <paramref name="card"/>, or throws why they can't. A card that is
    /// <see cref="GameCard.FaceDown"/> (<see cref="FaceDownCards.AsFaceDown"/>) is cast that way, for {3}.</summary>
    public static Plan Check(GameState g, int seat, GamePlayer from, Zone zone, GameCard card, int x, bool suspend = false, int kicks = 0, bool payCost = false, int[]? only = null, bool miracle = false, bool evoke = false)
    {
        var p = g.Player(seat);
        var name = card.Id.Name;
        if (zone == Zone.Battlefield) throw new GameRuleException(Strings.Get("error.cast.onBattlefield", new { card = name }));
        if (zone is Zone.Hand or Zone.Library or Zone.Sideboard && from.Seat != seat)
            throw new GameRuleException(Strings.Get("error.cast.notYours", new { card = name }));
        if (x is < 0 or > 99) throw new GameRuleException(Strings.Get("error.cast.x"));
        var yourTurn = g.ActiveSeat == seat;

        if (card.FaceDown) FaceDownCards.CheckCast(g, seat, zone, card);
        // A foretold card: only its owner, on a later turn than it was foretold, for its foretell cost.
        if (zone == Zone.Exile && card.Foretold) Foretelling.CheckCast(g, seat, card);
        if (Rules.WardOfBones(g, p, card) is { } warded) throw new GameRuleException(warded);
        if (card.Info.FrontType.Contains("Land") && !card.Info.IsSpell)
        {
            if (!yourTurn) throw new GameRuleException(Strings.Get("error.cast.landNotYourTurn"));
            if (g.Phase == TurnPhase.End) throw new GameRuleException(Strings.Get("error.cast.landEndStep"));
            if (p.LandsPlayed > p.ExtraLands + Rules.StaticsOf<ExtraLandEffect>(p).Count()) throw new GameRuleException(Strings.Get("error.cast.landPlayed"));
            return new Plan(new ManaPayment.Payment([], 0), 0, true);
        }
        if (Rules.SplitSecond(g) is { } splitSecond)
            throw new GameRuleException(Strings.Get("error.cast.splitSecond", new { card = name, top = splitSecond.Name }));
        var flash = Rules.HasFlash(g, card) || miracle && zone == Zone.Hand && card.Info.Miracle != null;
        if (!yourTurn && !flash) throw new GameRuleException(Strings.Get("error.cast.notYourTurn", new { card = name }));
        if (g.Phase == TurnPhase.End && !flash) throw new GameRuleException(Strings.Get("error.cast.endStep", new { card = name }));
        // Sorcery speed: only with nothing on the stack (instants and flash respond to it).
        if (!flash && Rules.StackTop(g) is { } waiting) throw new GameRuleException(Strings.Get("error.cast.stackNotEmpty", new { card = name, top = waiting.Name }));
        // Wake the Dead: "Cast this spell only during combat on an opponent's turn."
        if (card.Info.CastTiming is { } timing && !timing.Met(g, seat))
            throw new GameRuleException(Strings.Get("error.cast.timing", new { card = name, line = timing.Line }));
        if (!evoke && Suspends(card, zone, suspend))
        {
            var sc = card.Info.Suspend!;
            var pay = ManaPayment.Pay(ManaPayment.Parse(sc.Cost), ManaPayment.Only(ManaPayment.Sources(g, p, card), only), p.Life)
                ?? throw new GameRuleException(Strings.Get("error.cast.cantAfford", new
                    { card = name, cost = sc.Cost, mana = ManaPayment.Amount(ManaPayment.Sources(g, p, card)) }));
            return new Plan(pay, 0, false, true);
        }
        var flashback = zone == Zone.Graveyard && card.Info.Flashback != null;
        var flashbackExtra = flashback ? card.Info.FlashbackExtra : null;
        if (flashbackExtra != null) Flashbacks.Check(g, p, card, flashbackExtra);
        var escape = Escapes(g, seat, from, zone, card);
        if (escape && from.Graveyard.Count(c => c != card) < card.Info.Escape!.Exile)
            throw new GameRuleException(Strings.Get("error.cast.escapeCards", new { card = name, n = card.Info.Escape.Exile }));
        var evoked = evoke ? Evoking.Check(g, p, zone, card) : null;
        var manaCost = card.FaceDown ? FaceDownCards.CastCost : evoked != null ? evoked.Mana : miracle && zone == Zone.Hand && card.Info.Miracle is { } mc ? mc : flashback ? card.Info.Flashback : escape ? card.Info.Escape!.Cost
            : zone == Zone.Exile && card.Foretold ? Foretelling.CastCost(card) : card.Info.ManaCost;
        if (manaCost == null) throw new GameRuleException(Strings.Get("error.cast.noCost", new { card = name }));

        var kicker = Rules.KickerOf(g, seat, card);
        if (kicks < 0 || kicks > 0 && kicker is not { } || kicks > 1 && kicker is { Multi: false } || kicks > 20)
            throw new GameRuleException(Strings.Get("error.cast.kicker", new { card = name }));
        if (kicks > 0) manaCost += string.Concat(Enumerable.Repeat(kicker!.Cost, kicks));
        // Chocobo Kick: "Kicker—Return a land you control to its owner's hand": there must be one to return.
        if (kicks > 0 && Rules.KickerExtraProblem(g, p, card, kicker!, kicks) is { } extraProblem) throw new GameRuleException(extraProblem);
        // Toxic Deluge: "As an additional cost to cast this spell, pay X life."
        var otherLife = (evoked?.Life ?? 0) + (flashbackExtra?.Life ?? 0);
        var lifeCost = SpellLife.Check(p, card, x, otherLife + (kicker?.ExtraLife ?? 0) * kicks);
        var tax = zone == Zone.Command && card.IsCommander ? card.TimesCast * CommanderTaxAction.PerCast : 0;
        // Morophon: less colored mana.
        var cost = Rules.ReduceColored(p, card, ManaPayment.Parse(manaCost, x).Plus(tax));
        // Stolen Strategy: "you may spend mana as though it were mana of any color to cast those spells".
        if (zone == Zone.Exile && card.PlayableAnyColor && card.PlayableTurn == g.Turn) cost = cost with { Generic = cost.Generic + cost.Pips.Length, Pips = [] };
        // Dauthi Voidwalker: "You may play it this turn without paying its mana cost".
        if (zone == Zone.Exile && card.PlayableFree && card.PlayableTurn == g.Turn && card.PlayableSeat == seat && kicks == 0 && !evoke && !card.FaceDown) cost = ManaPayment.Parse("", x);
        cost = Rules.AnyColor(g, p, cost);
        // Foundry Inspector, Cloud Key, affinity: less generic mana.
        if (Rules.CostReduction(g, p, card) is var less and > 0) cost = cost with { Generic = Math.Max(0, cost.Generic - less) };
        // Darksteel Monolith: a colorless spell from the hand for {0}, once each turn.
        if (!payCost && !evoke && !card.FaceDown && tax == 0 && kicks == 0 && Rules.FreeCastBy(g, p, card, zone) is { } monolith)
            return new Plan(new ManaPayment.Payment([], 0), 0, false) { FreeBy = monolith.CardId };
        var sources = ManaPayment.Sources(g, p, card, card);
        if (card.Info.Keywords.Contains("convoke")) sources = ManaPayment.WithConvoke(g, p, sources);
        var payment = ManaPayment.Pay(cost, ManaPayment.Only(sources, only), p.Life - otherLife - lifeCost)
            ?? throw new GameRuleException(only != null ? Strings.Get("error.cast.pickedCantPay", new { card = name }) : Strings.Get("error.cast.cantAfford", new
            {
                card = name,
                cost = manaCost + (cost.XCount > 0 ? Strings.Get("cast.withX", new { x }) : "")
                       + (tax > 0 ? Strings.Get("cast.plusTax", new { tax }) : ""),
                mana = ManaPayment.Amount(ManaPayment.Sources(g, p, card, card)),
            }));
        return new Plan(payment, tax, false);
    }

    public override string Apply(GameState g)
    {
        var (_, zone, card) = g.Find(CardId);
        if (Half == 1 && card.Info.PrepareSpell != null) return Preparing.Cast(g, this);
        if (FaceDown) return FaceDownCards.AsFaceDown(g, card, () => ApplyHalf(g));
        return AsHalf(card, zone, Half, () => ApplyHalf(g));
    }

    private string ApplyHalf(GameState g)
    {
        var (from, zone, card) = g.Find(CardId);
        var plan = Masked ? new Plan(new ManaPayment.Payment([], 0), 0, false) : Check(g, Seat, from, zone, card, X, Suspend, Kicks, PayCost, Sources, Miracle, Evoke);
        var escaped = Escapes(g, Seat, from, zone, card);
        var p = g.Player(Seat);
        if (Seat == g.ActiveSeat && !Rules.HasFlash(g, card) && !Miracle) Rules.MainPhase(g);
        var name = card.Id.Name;
        // Replicate (Hatchery Sliver): a copy for each time it was paid, not kicked.
        var replicate = Kicks > 0 && Rules.KickerOf(g, Seat, card) is { Replicate: true };
        var buyback = Kicks > 0 && Rules.KickerOf(g, Seat, card) is { Buyback: true };
        var squad = Rules.KickerOf(g, Seat, card) is { Squad: true } ? Kicks : 0;
        card.Kicked = replicate || buyback || squad > 0 ? 0 : Kicks;
        if (zone == Zone.Graveyard)
        {
            p.GraveyardUseTurn = g.Turn;
            if (card.Info.Flashback == null && Rules.GraveyardCastSource(g, Seat, card, true) is { } allowedBy)
                g.Notes.Add(Strings.Get("log.rules.castFromGraveyard", new { source = allowedBy }));
        }
        if (zone == Zone.Library && Rules.TopCastSource(p, card) is { } topBy)
            g.Notes.Add(Strings.Get("log.rules.castFromTop", new { source = topBy }));
        if (Kicks > 0) g.Notes.Add(Strings.Get(replicate ? "log.rules.replicated" : buyback ? "log.rules.buyback" : squad > 0 ? "log.rules.squad" : Kicks == 1 ? "log.rules.kicked" : "log.rules.kickedTimes", new { n = Kicks }));
        if (Half == 1) g.Notes.Add(Strings.Get("log.rules.castHalf", new { half = HalfName(card, 1) }));
        if (Half == Fusing.Both) g.Notes.Add(Strings.Get("log.rules.fused"));

        card.CastX = X;
        card.CastAs = card.Info.IsSpell || plan.Land ? null : new PermanentSpell(card.Id, card.Real, X, card.Kicked, FaceDown, Evoke, squad);
        card.CastFromHandTurn = zone == Zone.Hand ? g.Turn : 0;
        (card.CastTurn, card.CastSeat) = (g.Turn, Seat);
        card.CastFromGraveyardTurn = zone == Zone.Graveyard ? g.Turn : 0;
        card.CastFromExileTurn = zone == Zone.Exile ? g.Turn : 0;
        card.CastForetoldTurn = zone == Zone.Exile && card.Foretold ? g.Turn : 0;
        if (card.CastForetoldTurn > 0) g.Notes.Add(Strings.Get("log.rules.castForetold"));
        if (plan.FreeBy is { } fb && g.TryFind(fb) is { } mono)
        {
            mono.Card.FreeCastTurn = g.Turn;
            g.Notes.Add(Strings.Get("log.rules.freeCast", new { card = mono.Card.Id.Name }));
        }
        card.Convoked = card.Info.Keywords.Contains("convoke") ? plan.Payment.Tapped.Where(c => c.CardId > 0 && Rules.IsCreature(c) && !c.Info.Produces.Any()).Select(c => c.CardId).ToArray() : [];
        ManaPayment.TapFor(g, Seat, plan.Payment);
        if (!plan.Suspended && !Masked) SpellLife.Pay(g, Seat, card, X);
        if (Evoke)
        {
            g.Notes.Add(Strings.Get("log.rules.evoked", new { cost = card.Info.Evoke!.Text }));
            Evoking.PayExtra(g, Seat, card, card.Info.Evoke);
        }
        if (zone == Zone.Graveyard && card.Info is { Flashback: not null, FlashbackExtra: { } flashbackExtra }) Flashbacks.Pay(g, Seat, card, flashbackExtra);
        if (Kicks > 0 && !replicate && Rules.KickerOf(g, Seat, card) is { Extra: not null } xk) Rules.PayKickerExtra(g, p, card, xk, Kicks);
        // Escape (Desdemona): exiling other cards from the graveyard is part of the cost.
        // Escape (Woe Strider): its own escape cost, the same way.
        if (escaped)
        {
            var n = card.Info.Escape!.Exile;
            card.EscapedTurn = g.Turn;
            g.Notes.Add(Strings.Get("log.rules.escaped", new { card = name, n }));
            var pick = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.escapeWhat", new { n }), CardFilter.Any, Zone.Graveyard, MagicTable.Game.Whose.You, n, n)
                { OnlyIds = p.Graveyard.Where(c => c != card).Select(c => c.CardId).ToArray() };
            Rules.Custom(g, Seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.escapeCost", new { n }), [new ExileFromGraveyardEffect(0)], true, [pick]));
        }
        else if (zone == Zone.Graveyard && card.EscapeExile > 0 && card.GraveyardCastTurn == g.Turn)
        {
            var n = card.EscapeExile;
            card.EscapeExile = 0;
            var pick = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.escapeWhat", new { n }), CardFilter.Any, Zone.Graveyard, MagicTable.Game.Whose.You, n, n);
            Rules.Custom(g, Seat, card, new Ability(AbilityKind.Triggered, Strings.Get("rules.escapeCost", new { n }), [new ExileFromGraveyardEffect(0)], true, [pick]));
        }
        if (plan.Suspended)
        {
            new MoveAction(CardId, Zone.Exile) { Seat = Seat }.Apply(g);
            card.Counters["time"] = card.Info.Suspend!.Time;
            card.Suspended = true;
            g.Played = new PlayedCards(Seat, [card.Clone()], ++g.RevealCount, "suspended");
            return Strings.Get("log.suspended", new { player = p.Name, card = name, n = card.Info.Suspend.Time });
        }
        if (zone == Zone.Command && card.IsCommander) card.TimesCast++;

        if (card.Info.IsSpell)
        {
            var shown = card.Clone();
            // Flashback: exiled instead of going back to the graveyard.
            // Aftermath: its second half is exiled too.
            var exiled = zone == Zone.Graveyard && (card.Info.Flashback != null || Half == 1)
                // Paradigm: "Then exile this sorcery."
                || card.Info.Keywords.Contains("paradigm");
            new MoveAction(CardId, exiled ? Zone.Exile : Zone.Graveyard) { Seat = Seat, Casting = true }.Apply(g);
            g.Played = new PlayedCards(Seat, [shown], ++g.RevealCount, "cast");
            g.LastPermanentCast = null;
            Rules.SpellCast(g, Seat, card, X, buyback);
            if (replicate) for (var k = 0; k < Kicks; k++) Rules.SpellCast(g, Seat, card, X);
            Rules.Cast(g, card, p);
            Rules.ManaSpentOn(g, card, p, plan.Payment);
        }
        else
        {
            g.Casting = CardId;
            try { new MoveAction(CardId, Zone.Battlefield, ToSeat: Seat, FaceDown: FaceDown) { Seat = Seat }.Apply(g); }
            finally { g.Casting = null; }
            if (Evoke) Evoking.Entered(g, Seat, card);
            Squads.Entered(g, Seat, card, squad);
            if (!plan.Land)
            {
                g.Played = new PlayedCards(Seat, [card.Clone()], ++g.RevealCount, "cast");
                g.LastPermanentCast = CardId;
                Rules.Cast(g, card, p);
                Rules.ManaSpentOn(g, card, p, plan.Payment);
                // Replicate: the copies of a permanent spell are tokens.
                if (replicate)
                    for (var k = 0; k < Kicks && g.TryFind(CardId) is { Zone: Zone.Battlefield }; k++)
                        new CopyAction(CardId) { Seat = Seat }.Apply(g);
            }
        }

        if (plan.Land) return Strings.Get("log.played", new { player = p.Name, card = name });

        return Said(p, card, plan, X);
    }

    /// <summary>The log line for a spell cast: with what X, and what paid for it.</summary>
    public static string Said(GamePlayer p, GameCard card, Plan plan, int castX)
    {
        var tapped = plan.Payment.Tapped.GroupBy(c => c.Id.Name)
            .Select(grp => grp.Count() == 1 ? grp.Key : Strings.Get("log.cast.times", new { name = grp.Key, n = grp.Count() }));
        var paid = string.Join(Strings.Get("list.comma"), tapped);
        return Strings.Get("log.cast", new
        {
            player = p.Name, card = Shown(card),
            x = card.Info.ManaCost?.Contains("{X}") == true || card.Info.LifeCost is { X: true } || card.CastForetoldTurn > 0 && card.Info.Foretell?.Contains("{X}") == true ? Strings.Get("cast.withX", new { x = castX }) : "",
            paid = paid == "" ? "" : Strings.Get("log.cast.tapping", new { sources = paid }),
            life = plan.Payment.Life > 0 ? Strings.Get("log.cast.life", new { life = plan.Payment.Life }) : "",
            tax = plan.Tax > 0 ? Strings.Get("cast.plusTax", new { tax = plan.Tax }) : "",
        });
    }
}

/// <summary>
/// Use a card's activated ability (Rules/Engine.cs): pays the cost (tap, mana, life, loyalty, sacrifice, discard) and
/// does what it says, with the choices made on the phone (<paramref name="Choices"/>: per choice, card ids or
/// -SeatIndex for players). Fetch lands, Food, equip, planeswalkers, cycling (<paramref name="Ability"/> indexes
/// <see cref="CardInfo.Abilities"/>).
/// </summary>
/// <param name="Sources">The mana sources picked to pay its mana cost (Mr. House: Treasures); null: the game picks.</param>
/// <param name="X">The value of {X} in its mana cost (Steel Hellkite).</param>
public record ActivateAction(int CardId, int Ability, int[][]? Choices = null, int Seed = 0, int[]? Sources = null, int X = 0) : GameAction
{
    public override GameAction Prepare() => this with { Seed = Random.Shared.Next() };

    public override string Apply(GameState g) => Rules.Activate(g, Seat, CardId, Ability, Choices, Seed, Sources, X);
}

/// <summary>Discard the whole hand (each card a discard, for "whenever you discard" cards).</summary>
public record DiscardHandAction : GameAction
{
    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        if (p.Hand.Count == 0) throw new GameRuleException(Strings.Get("error.handEmpty"));
        var cards = p.Hand.ToList();
        foreach (var c in cards) new MoveAction(c.CardId, Zone.Graveyard) { Seat = Seat }.Apply(g);
        return Strings.Get("log.discardedHand", new { player = p.Name, cards = string.Join(Strings.Get("list.comma"), cards.Select(c => c.Id.Name)) });
    }
}

/// <summary>A player is out of the game (lost or conceded), or back in (<paramref name="Lost"/> false: a mistake).
/// Out: skipped when the turn passes, not attacked; their turn ends if it was theirs. Their cards stay where they are.
/// A loss (not <paramref name="Concede"/>) is replaced by "If you would lose the game, instead ..." (The Golden Throne).</summary>
public record LoseAction(int? Target = null, bool Lost = true, bool Concede = false) : GameAction
{
    /// <summary>Rule 800.4a: everything the player owns leaves the game (their permanents go from every battlefield),
    /// and what they controlled of other players' goes back to its owner. Other players' auras and equipment on their
    /// permanents fall off.</summary>
    private static void Leave(GameState g, GamePlayer p)
    {
        p.Departed.Clear();
        foreach (var q in g.Players)
            foreach (var c in q.Battlefield.Where(c => c.Owner == p.Seat).ToList())
            {
                q.Battlefield.Remove(c);
                p.Departed.Add((q.Seat, c));
            }
        var gone = p.Departed.Select(d => d.Card.CardId).ToHashSet();
        foreach (var q in g.Players)
            foreach (var c in q.Battlefield)
            {
                if (c.AttachedTo is { } host && gone.Contains(host)) c.AttachedTo = null;
                if (c.Blocking is { } b && gone.Contains(b)) c.Blocking = null;
                if (c.AttackWalker is { } w && gone.Contains(w)) c.AttackWalker = null;
            }
        foreach (var c in p.Battlefield.ToList())
            if (c.Owner != p.Seat && g.Players.FirstOrDefault(o => o.Seat == c.Owner) is { Lost: false } owner)
            {
                p.Battlefield.Remove(c);
                owner.Battlefield.Add(c);
                c.AttackTarget = null;
                c.Blocking = null;
            }
    }

    /// <summary>Back in the game (it was a mistake): their permanents come back where they were.</summary>
    private static void Return(GameState g, GamePlayer p)
    {
        foreach (var (seat, c) in p.Departed)
            (g.Players.FirstOrDefault(q => q.Seat == seat && !q.Lost) ?? p).Battlefield.Add(c);
        p.Departed.Clear();
    }

    public override string Apply(GameState g)
    {
        var p = g.Player(Target ?? Seat);
        if (p.Lost == Lost) throw new GameRuleException(Strings.Get(Lost ? "error.lose.alreadyOut" : "error.lose.notOut", new { player = p.Name }));
        if (Lost && !Concede && p.Battlefield.FirstOrDefault(c => !c.FaceDown && Rules.Abilities(c).Any(a => a.Kind == AbilityKind.Static
                && a.Effects.Any(e => e is LoseInsteadEffect))) is { } saver)
        {
            var life = Rules.Abilities(saver).SelectMany(a => a.Effects).OfType<LoseInsteadEffect>().First().Life;
            new MoveAction(saver.CardId, Zone.Exile) { Seat = p.Seat }.Apply(g);
            p.Life = life > 0 ? life : g.Setup.StartingLife;
            return Strings.Get("log.loseInstead", new { player = p.Name, card = saver.Id.Name, life = p.Life });
        }
        p.Lost = Lost;
        if (Lost)
        {
            // Nobody attacks a player who isn't there; what they had waiting goes away.
            foreach (var c in g.Players.SelectMany(q => q.Battlefield).Where(c => c.AttackTarget == p.Seat)) c.AttackTarget = null;
            Rules.DeclineQuestions(g, p.Seat, _ => true);
            Rules.RedirectorLeft(g, p.Seat);
            g.Pending.RemoveAll(t => (t.Chooser ?? t.Seat) == p.Seat);
            Leave(g, p);
        }
        else Return(g, p);
        var log = Strings.Get(!Lost ? "log.backIn" : Concede ? "log.conceded" : "log.lost", new { player = p.Name });
        var left = g.Players.Where(q => !q.Lost).ToList();
        if (Lost && left.Count == 1) log += Strings.Get("log.wins", new { player = left[0].Name });
        // Their turn: on to the next player still in.
        if (Lost && g.ActiveSeat == p.Seat && left.Count > 0) log += " " + new NextTurnAction { Seat = Seat }.Apply(g);
        return log;
    }
}

/// <summary>Resolve (or <paramref name="Skip"/>) a waiting trigger or cast spell (<see cref="GameState.Pending"/>).</summary>
/// <param name="All">Every copy of the same trigger waiting (Blood Artist ×15), with the same choices.</param>
public record ResolveAction(int PendingId, int[][]? Choices = null, bool Skip = false, int Seed = 0, bool All = false) : GameAction
{
    public override GameAction Prepare() => this with { Seed = Random.Shared.Next() };

    public override string Apply(GameState g) => All
        ? Rules.ResolveAll(g, Seat, PendingId, Choices, Skip, Seed)
        : Rules.Resolve(g, Seat, PendingId, Choices, Skip, Seed);
}
