using System.Runtime.CompilerServices;
using System.Text.Json;

namespace MagicTable.Game;

/// <param name="Name">Null for a face-down card the viewer may not see.</param>
/// <param name="ArtUuid">Null for face-down cards (hidden) and for tokens made with <see cref="TokenAction"/>.</param>
public record CardView(
    int CardId,
    int Owner,
    string? Name,
    string? ArtUuid,
    string? CardBackUuid,
    bool DoubleFaced,
    string? Type,
    bool Token,
    bool Tapped,
    bool FaceDown,
    bool Transformed,
    double X,
    double Y,
    int Z,
    IReadOnlyDictionary<string, int> Counters,
    bool Commander,
    int CommanderTax, // extra generic mana to cast this commander again, {2} per earlier cast
    string? Power, // printed, of the face that is up; null if none (or hidden)
    string? Toughness,
    BoostView[] Boosts,
    string Produces, // mana it taps for: WUBRGC letters, "*" any color, "" none
    bool Docked, // in the mana bar
    int? AttachedTo,
    bool InCombat, // on the front line
    int? AttackTarget,
    string? ManaCost, // front face's, "{2}{G}"; null for lands, tokens and hidden cards
    string ManaUnits, // exact mana one tap makes when more than one ("CC" Sol Ring); "" otherwise
    AbilityView[]? Abilities, // activated abilities, for its controller's phone (battlefield) or owner (hand)
    bool Sick, // a creature with summoning sickness (can't attack or tap yet)
    int? Blocking, // a blocker: the attacking card it is stacked on
    int? MaxX, // a card with {X} its owner could cast: the biggest X their untapped mana pays for
    string? Suspend, // "{0}" for "Suspend 3—{0}": its suspend cost (hidden cards: null)
    string? Kicker = null, // "{4}": its kicker cost (hidden cards: null)
    bool Multikicker = false,
    int? MaxKicks = null, // its owner, in hand / command zone: how many kicks the untapped mana pays for besides the cost
    string? FreeBy = null); // its owner, in hand: the Darksteel Monolith that would let it be cast for {0} now

/// <summary>One mana a player's permanent makes, for the phone's mana bar. <paramref name="Unit"/>: W U B R G C,
/// "*" any color, "multi" one of several. <paramref name="Sick"/>: a creature that can't tap yet.</summary>
public record ManaView(int CardId, string Name, string Unit, bool Tapped, bool Sick, string Colors = "");

/// <summary>Cards just cast (or exiled to be played), shown small to everyone. See <see cref="PlayedCards"/>.</summary>
public record PlayedView(int Seat, CardView[] Cards, int Seq, string Kind);

public record CommanderCandidate(CardView Card, Zone Zone);

/// <summary>What combat damage would do now (Combat.Plan): who attacks whom, who blocks, the damage each creature
/// takes, which die, damage to and life gained by each player.</summary>
public record CombatView(CombatAttack[] Attacks, IReadOnlyDictionary<int, int> Damage, int[] Dies,
    IReadOnlyDictionary<int, int> PlayerDamage, IReadOnlyDictionary<int, int> LifeGain, string[] Problems);

/// <summary>A choice a player makes for someone else's card ("each player sacrifices a creature"), asked on the
/// table too, in that player's area.</summary>
public record PromptView(int Seat, int PendingId, string Card, string Text, ChoiceView[] Choices);

/// <summary>Cards a phone asked the table to point out for a moment (a mana source tapped on the mana bar).</summary>
public record HighlightView(int Seat, int[] CardIds, int Seq);

/// <param name="Source">Name of the card giving it, or null for "until end of turn".</param>
/// <param name="Static">From a lord ("Other Zombies you control get +1/+1"): lasts while it is there, can't be removed by hand.</param>
/// <param name="Damage">Damage marked this turn.</param>
public record BoostView(int Power, int Toughness, int? SourceCardId, string? Source, bool Static = false, bool Damage = false);

/// <param name="Hand">Only sent to the seat's own phone; everyone else gets HandCount. Same for Sideboard.</param>
public record PlayerView(
    int Seat,
    string Name,
    int Life,
    IReadOnlyDictionary<string, int> Counters,
    int LibraryCount,
    int HandCount,
    CardView[] Battlefield,
    CardView[] Graveyard,
    CardView[] Exile,
    CardView[] Command,
    CardView[]? Hand,
    int SideboardCount,
    CardView[]? Sideboard,
    IReadOnlyDictionary<int, int> CommanderDamage, // commander CardId -> damage this player has taken from it
    string? LibraryStamp); // own phone only: changes whenever the library does (order included), so it knows to refetch

/// <summary>A card that has been in a command zone; commanders are public wherever they are.</summary>
public record CommanderView(int CardId, int Owner, string Name, string? ArtUuid, int Tax);

public record LogEntry(int Index, int Seat, string Text, DateTimeOffset At);

public record GameSnapshot(
    int Version,
    int Turn,
    int ActiveSeat,
    PlayerView[] Players,
    LogEntry[] Log,
    bool CanUndo,
    bool CanRedo,
    RevealView? Reveal,
    CommanderView[] Commanders,
    IReadOnlyDictionary<int, string> Browsing, // SeatIndex -> what they are doing on their phone, e.g. "Searching their library"
    Hint[]? Hints, // phone only: what that player could do next (Advisor)
    PlayedView? Played,
    ManaView[]? Mana, // phone only: every mana that player's permanents make, tapped or not
    HighlightView? Highlight,
    PromptView[]? Prompts, // table only: see PromptView
    CombatView? Combat);

/// <summary>A card shown to everyone; the table shows it until someone closes it or another card is shown.</summary>
public record RevealView(int Seat, CardView Card);

/// <summary>
/// The game being played at the table. State = setup + replay of <see cref="_done"/>; undo moves the last action to
/// <see cref="_undone"/> and replays, so every action (shuffles included) can be undone and redone exactly.
/// Methods return an error message, or null on success.
/// </summary>
public static class TableGame
{
    private const int LogSent = 12; // the phones show the last few; the whole log is at /api/V1/game/log
    private static readonly TimeSpan MergeWindow = TimeSpan.FromSeconds(4);

    private sealed record Done(GameAction Action, DateTimeOffset At);

    private static readonly Lock Gate = new();
    private static GameSetup? _setup;
    private static GameState? _state;
    private static readonly List<Done> _done = [];
    private static readonly Stack<Done> _undone = new();
    private static readonly List<LogEntry> _log = [];
    private static int _version;
    private static int _closedReveal; // RevealedCard.Seq the table has closed
    private static HighlightView? _highlight; // see Highlight
    private static int _highlightSeq;
    private static readonly Dictionary<int, string> _browsing = []; // see SetBrowsing
    private static DateTimeOffset _startedAt;
    private static TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static void Begin(GameSetup setup)
    {
        lock (Gate)
        {
            _setup = setup;
            _closedReveal = 0;
            _browsing.Clear();
            _highlight = null;
            _startedAt = DateTimeOffset.UtcNow;
            _done.Clear();
            _undone.Clear();
            Rebuild();
            Changed();
        }
    }

    public static void End()
    {
        lock (Gate)
        {
            _setup = null;
            _state = null;
            _done.Clear();
            _undone.Clear();
            _log.Clear();
            _browsing.Clear();
            _highlight = null;
            Changed();
        }
    }

    // ---- Actions / undo / redo ----

    public static string? Act(GameAction action)
    {
        lock (Gate)
        {
            if (_state == null) return Strings.Get("error.noGame");
            var now = DateTimeOffset.UtcNow;

            // Quick repeats (tapping +1 life five times, nudging a card) become one log entry / one undo step.
            if (_undone.Count == 0 && _done.Count > 0 && _done[^1] is var last && last.Action.Seat == action.Seat &&
                now - last.At < MergeWindow && last.Action.Merge(action) is { } merged)
            {
                var err = Replace(merged, now);
                if (err != null) return err;
                return Changed();
            }

            action = action.Prepare();
            try
            {
                var text = Run(action, _state);
                _done.Add(new Done(action, now));
                _undone.Clear();
                _log.Add(new LogEntry(_log.Count, action.Seat, text, now));
            }
            catch (GameRuleException ex)
            {
                Rebuild(); // the action may have changed some of the state before failing
                return ex.Message;
            }

            return Changed();
        }
    }

    private static string? Replace(GameAction merged, DateTimeOffset now)
    {
        var old = _done[^1];
        _done[^1] = new Done(merged, now);
        try
        {
            Rebuild();
            return null;
        }
        catch (GameRuleException ex)
        {
            _done[^1] = old;
            Rebuild();
            return ex.Message;
        }
    }

    public static string? Undo()
    {
        lock (Gate)
        {
            if (_state == null) return Strings.Get("error.noGame");
            if (_done.Count == 0) return Strings.Get("error.nothingToUndo");
            _undone.Push(_done[^1]);
            _done.RemoveAt(_done.Count - 1);
            Rebuild();
            return Changed();
        }
    }

    public static string? Redo()
    {
        lock (Gate)
        {
            if (_state == null) return Strings.Get("error.noGame");
            if (_undone.Count == 0) return Strings.Get("error.nothingToRedo");
            _done.Add(_undone.Pop());
            try
            {
                Rebuild();
            }
            catch (GameRuleException ex)
            {
                _undone.Push(_done[^1]);
                _done.RemoveAt(_done.Count - 1);
                Rebuild();
                return ex.Message;
            }
            return Changed();
        }
    }

    /// <summary>
    /// A phone opened (or closed, kind = null) a private view of its library, so the table can show it.
    /// Not an action: not logged, not undone. Cleared when that phone disconnects.
    /// </summary>
    /// <param name="kind">"search", "top" (look at the top <paramref name="count"/>) or "scry".</param>
    public static string? SetBrowsing(int seat, string? kind, int count)
    {
        lock (Gate)
        {
            if (_state == null) return Strings.Get("error.noGame");
            if (_state.Players.All(p => p.Seat != seat)) return Strings.Get("error.nobodyInSeat", new { seat });
            string? text = kind switch
            {
                null => null,
                "search" => Strings.Get("browsing.search"),
                "top" => Strings.Get("browsing.top", new { n = Math.Clamp(count, 1, 100) }),
                "scry" => Strings.Get("browsing.scry", new { n = Math.Clamp(count, 1, 100) }),
                _ => throw new GameRuleException(Strings.Get("error.unknownKind")),
            };
            if (_browsing.GetValueOrDefault(seat) == text) return null;
            if (text == null) _browsing.Remove(seat);
            else _browsing[seat] = text;
            return Changed();
        }
    }

    /// <summary>Point out some of a seat's cards on the table for a moment (the table makes them glow). Not an action.</summary>
    public static string? Highlight(int seat, int[] cardIds)
    {
        lock (Gate)
        {
            if (_state == null) return Strings.Get("error.noGame");
            if (_state.Players.All(p => p.Seat != seat)) return Strings.Get("error.nobodyInSeat", new { seat });
            _highlight = new HighlightView(seat, cardIds.Take(50).ToArray(), ++_highlightSeq);
            return Changed();
        }
    }

    /// <summary>Stop showing the revealed card. Not an action: the reveal itself stays in the log.</summary>
    public static string? CloseReveal()
    {
        lock (Gate)
        {
            if (_state?.Revealed is not { } r || r.Seq <= _closedReveal) return Strings.Get("error.noReveal");
            _closedReveal = r.Seq;
            return Changed();
        }
    }

    /// <summary>Setup, then every done action in order. Throws if an action no longer applies.</summary>
    private static void Rebuild()
    {
        _state = GameState.Create(_setup!);
        _log.Clear();
        _log.Add(new LogEntry(0, _setup!.StartingSeat,
            Strings.Get("log.gameStarted", new
            {
                player = _state.Name(_setup.StartingSeat),
                libraries = string.Join(Strings.Get("list.comma"),
                    _state.Players.Select(p => Strings.Get("log.gameStarted.library", new { player = p.Name, hash = p.LibraryHash() }))),
            }), _startedAt));
        foreach (var d in _done)
            _log.Add(new LogEntry(_log.Count, d.Action.Seat, Run(d.Action, _state), d.At));
    }

    // Must be called while holding Gate.
    private static string? Changed()
    {
        _version++;
        var old = _changed;
        _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        old.SetResult();
        return null;
    }

    // ---- Views ----

    /// <param name="viewerSeat">The phone asking (sees its own hand and face-down cards), or null for the table.</param>
    public static GameSnapshot? Snapshot(int? viewerSeat)
    {
        lock (Gate) return SnapshotLocked(viewerSeat);
    }

    public static LogEntry[] Log()
    {
        lock (Gate) return _log.ToArray();
    }

    /// <summary>The seat's library, top card first. Only for that seat's phone (searching, looking at the top N).</summary>
    public static CardView[]? Library(int seat)
    {
        lock (Gate)
            return _state is { } g ? g.Players.FirstOrDefault(p => p.Seat == seat)?.Library.Select(c => View(g, c, seat)).ToArray() : null;
    }

    /// <summary>Cards that could be this seat's commander (legendary creatures, "can be your commander"), from its
    /// sideboard and library: for the table's "Find your commander", which everyone can see, so nothing else.</summary>
    public static CommanderCandidate[]? CommanderCandidates(int seat)
    {
        lock (Gate)
        {
            if (_state is not { } g || g.Players.FirstOrDefault(p => p.Seat == seat) is not { } p) return null;
            static bool Could(GameCard c) => c.Info.FrontType.Contains("Legendary") && c.Info.FrontType.Contains("Creature")
                                             || c.Info.Abilities.Any(a => a.Text.Contains("can be your commander"));
            return p.Sideboard.Where(Could).Select(c => new CommanderCandidate(View(g, c, seat), Zone.Sideboard))
                .Concat(p.Library.Where(Could).Select(c => new CommanderCandidate(View(g, c, seat), Zone.Library)))
                .DistinctBy(x => x.Card.Name).ToArray();
        }
    }

    /// <summary>
    /// A seat's hand or library (top first), for another player picking a card from it. The picker's phone posts a
    /// <see cref="LookAction"/> first, so the log shows who looked.
    /// </summary>
    public static CardView[]? HiddenZone(int seat, Zone zone)
    {
        lock (Gate)
        {
            if (_state is not { } g || zone is not (Zone.Hand or Zone.Library)) return null;
            return g.Players.FirstOrDefault(p => p.Seat == seat)?.Cards(zone).Select(c => View(g, c, seat)).ToArray();
        }
    }

    /// <summary>Names of every card the seat owns, wherever it is (tokens left out). For suggesting the tokens a deck makes.</summary>
    public static string[]? CardNames(int seat)
    {
        lock (Gate)
        {
            if (_state == null || _state.Players.All(p => p.Seat != seat)) return null;
            return _state.Players.SelectMany(p => Enum.GetValues<Zone>().SelectMany(p.Cards))
                .Where(c => c.Owner == seat && !c.IsToken).Select(c => c.Id.Name).Distinct().ToArray();
        }
    }

    private static GameSnapshot? SnapshotLocked(int? viewer)
    {
        if (_state is not { } g) return null;
        var log = _log.Skip(Math.Max(0, _log.Count - LogSent)).ToArray();
        return new GameSnapshot(_version, g.Turn, g.ActiveSeat,
            g.Players.Select(p => new PlayerView(p.Seat, p.Name, p.Life, new Dictionary<string, int>(p.Counters),
                p.Library.Count, p.Hand.Count,
                p.Battlefield.OrderBy(c => c.Z).Select(c => View(g, c, viewer, p.Seat)).ToArray(),
                p.Graveyard.Select(c => View(g, c, viewer)).ToArray(),
                p.Exile.Select(c => View(g, c, viewer)).ToArray(),
                p.Command.Select(c => View(g, c, viewer)).ToArray(),
                viewer == p.Seat ? p.Hand.Select(c => View(g, c, viewer)).ToArray() : null,
                p.Sideboard.Count,
                viewer == p.Seat ? p.Sideboard.Select(c => View(g, c, viewer)).ToArray() : null,
                new Dictionary<int, int>(p.CommanderDamage),
                viewer == p.Seat ? p.LibraryHash() + p.Library.Count : null)).ToArray(),
            log,
            _done.Count > 0,
            _undone.Count > 0,
            g.Revealed is { } r && r.Seq > _closedReveal ? new RevealView(r.Seat, View(g, r.Card, viewer)) : null,
            g.Commanders().Select(c => new CommanderView(c.CardId, c.Owner, c.Id.Name,
                c.Id.ArtUuid == "" ? null : c.Id.ArtUuid, c.TimesCast * CommanderTaxAction.PerCast)).ToArray(),
            new Dictionary<int, string>(_browsing),
            viewer is { } seat ? Advisor.For(g, seat) : null,
            g.Played is { } pl ? new PlayedView(pl.Seat, pl.Cards.Select(c => View(g, c, viewer)).ToArray(), pl.Seq, pl.Kind) : null,
            viewer is { } ms && g.Players.FirstOrDefault(p => p.Seat == ms) is { } mp ? ManaOf(g, mp) : null,
            _highlight,
            viewer == null ? Prompts(g) : null,
            Combat.Plan(g) is { } cp ? new CombatView(cp.Attacks, cp.Damage, cp.Dies.ToArray(), cp.PlayerDamage, cp.LifeGain, cp.Problems) : null);
    }

    private static PromptView[] Prompts(GameState g) => g.Pending.Where(t => t.Custom != null).Select(t =>
    {
        var source = g.TryFind(t.SourceCardId)?.Card
            ?? new GameCard { CardId = t.SourceCardId, Owner = t.Seat, Id = new MtgCardId(t.Name, "", "", null), Info = t.Info };
        return new PromptView(t.Chooser ?? t.Seat, t.Id, t.Name, t.Of.Text, Rules.Views(g, t.Seat, t.Of, source));
    }).ToArray();

    private static ManaView[] ManaOf(GameState g, GamePlayer p)
    {
        var extras = ManaPayment.Extras(g);
        var landTypes = ManaPayment.AllLandTypes(g);
        return p.Battlefield.Where(c => !c.FaceDown && ManaPayment.Produces(c, landTypes) != "")
            .SelectMany(c =>
            {
                var makes = ManaPayment.Produces(c, landTypes);
                var own = ManaPayment.FixedUnits(c) is { } fixedUnits ? fixedUnits.Select(u => u.ToString())
                    : [makes.Length == 1 || makes == "*" ? makes : "multi"];
                var sick = Rules.Sick(g, p, c) && !c.Info.ManaWithoutTap;
                return own.Concat(extras.GetValueOrDefault(c.CardId, "").Select(u => u.ToString()))
                    .Select(u => new ManaView(c.CardId, c.Id.Name, u, c.Tapped, sick, u == "multi" ? makes : ""));
            })
            // Mana in the pool (Black Market, Rose): spent first.
            .Concat(p.Pool.Select((u, i) => new ManaView(ManaPayment.PoolId - i, Strings.Get("mana.pool"), u.ToString(), false, false)))
            .OrderBy(m => m.Tapped).ThenBy(m => "WUBRGC*m".IndexOf(m.Unit[0])).ThenBy(m => m.CardId)
            .ToArray();
    }

    /// <param name="controller">Battlefield cards: whose battlefield they are on (their controller may peek face-down cards).</param>
    private static CardView View(GameState g, GameCard c, int? viewer, int? controller = null)
    {
        var hidden = c.FaceDown && viewer != (controller ?? c.Owner);
        var back = c.Transformed && c.Id.IsDoubleFaced;
        string? Name(int id) =>
            g.Players.SelectMany(p => p.Battlefield).FirstOrDefault(x => x.CardId == id) is { } s
                ? s.FaceDown ? Strings.Get("card.aFaceDown") : s.Id.Name
                : null;
        return new CardView(c.CardId, c.Owner,
            hidden ? null : c.Id.Name,
            hidden || c.Id.ArtUuid == "" ? null : c.Id.ArtUuid,
            c.Id.CardBackUuid,
            !hidden && c.Id.IsDoubleFaced,
            hidden ? null : c.Type,
            c.IsToken, c.Tapped, c.FaceDown, c.Transformed, c.X, c.Y, c.Z,
            new Dictionary<string, int>(c.Counters),
            c.IsCommander, c.TimesCast * CommanderTaxAction.PerCast,
            c.FaceDown ? (controller != null ? "2" : null) : CardInfo.Face(c.Info.Power, back),
            c.FaceDown ? (controller != null ? "2" : null) : CardInfo.Face(c.Info.Toughness, back),
            c.Boosts.Select(b => new BoostView(b.Power, b.Toughness, b.SourceCardId,
                    b.SourceCardId is { } id ? Name(id) : null, Damage: b.Damage))
                .Concat(controller is { } ctl && g.Players.FirstOrDefault(p => p.Seat == ctl) is { } cp
                    ? Rules.StaticBoosts(g, cp, c).Select(s => new BoostView(s.P, s.T, s.Source.CardId, Shown(s.Source), Static: true))
                    : [])
                .ToArray(),
            hidden ? "" : ManaPayment.Produces(c, ManaPayment.AllLandTypes(g)),
            c.Docked, c.AttachedTo, controller != null && c.InCombat, c.AttackTarget,
            hidden ? null : c.Info.ManaCost,
            hidden ? "" : ManaUnitsShown(g, c),
            AbilitiesOf(g, c, viewer, controller),
            controller is { } sc && g.Players.FirstOrDefault(p => p.Seat == sc) is { } sp && Rules.Sick(g, sp, c),
            c.Blocking,
            controller == null && viewer == c.Owner ? MaxX(g, c) : null,
            hidden ? null : c.Info.Suspend?.Cost,
            hidden ? null : c.Info.Kicker?.Cost,
            c.Info.Kicker?.Multi ?? false,
            controller == null && viewer == c.Owner ? MaxKicks(g, c) : null,
            controller == null && viewer == c.Owner && g.TryFind(c.CardId) is { Zone: Zone.Hand } h ? Rules.FreeCastBy(g, h.Player, c, Zone.Hand)?.Id.Name : null);
    }

    private static int? MaxKicks(GameState g, GameCard c)
    {
        if (c.Info.Kicker is not { } k || g.Players.FirstOrDefault(p => p.Seat == c.Owner) is not { } p) return null;
        var baseCost = ManaPayment.Parse(c.Info.ManaCost ?? "", 0);
        var kick = ManaPayment.Parse(k.Cost, 0);
        var each = Math.Max(1, kick.Generic + kick.Pips.Length);
        var left = ManaPayment.Amount(ManaPayment.Sources(g, p, c)) - baseCost.Generic - baseCost.Pips.Length;
        var n = Math.Max(0, left / each);
        return k.Multi ? Math.Min(n, 20) : Math.Min(n, 1);
    }

    // Exact units when a tap makes more than one mana: Sol Ring "CC", a Forest with Wild Growth "GG".
    private static string ManaUnitsShown(GameState g, GameCard c)
    {
        var extra = ManaPayment.Extras(g).GetValueOrDefault(c.CardId, "");
        var units = ManaPayment.FixedUnits(c);
        if (extra == "") return units ?? "";
        // A land that makes one of several colors, plus Wild Growth: "GC,G" (one block per unit, the first a choice).
        var makes = ManaPayment.Produces(c, ManaPayment.AllLandTypes(g));
        if (units == null && makes.Length > 1 && makes != "*") return string.Join(",", [makes, ..extra.Select(u => u.ToString())]);
        return (units ?? makes) + extra;
    }

    private static int? MaxX(GameState g, GameCard c)
    {
        if (c.Info.ManaCost is not { } mc || !mc.Contains("{X}") || g.Players.FirstOrDefault(p => p.Seat == c.Owner) is not { } p) return null;
        var cost = ManaPayment.Parse(mc, 0);
        var tax = c.IsCommander ? c.TimesCast * CommanderTaxAction.PerCast : 0;
        var available = ManaPayment.Amount(ManaPayment.Sources(g, p, c));
        return Math.Max(0, (available - cost.Generic - cost.Pips.Length - tax) / Math.Max(1, cost.XCount));
    }

    private static string Shown(GameCard c) => c.FaceDown ? Strings.Get("card.aFaceDown") : c.Id.Name;

    /// <summary>Activated abilities the viewer could use: on their battlefield, or (cycling) in their hand.</summary>
    private static AbilityView[]? AbilitiesOf(GameState g, GameCard c, int? viewer, int? controller)
    {
        if (viewer is not { } seat) return null;
        var onField = controller == seat;
        var me = g.Players.FirstOrDefault(p => p.Seat == seat);
        var inHand = controller == null && me?.Hand.Contains(c) == true;
        var inGraveyard = controller == null && me?.Graveyard.Contains(c) == true; // Scourge of Nel Toth
        if (!onField && !inHand && !inGraveyard) return null;
        var abilities = Rules.Abilities(c);
        var list = new List<AbilityView>();
        for (var i = 0; i < abilities.Length; i++)
        {
            var ab = abilities[i];
            if (ab.Kind != AbilityKind.Activated || !(ab.FromGraveyard ? inGraveyard : ab.FromHand ? inHand : onField)) continue;
            var blocked = ab.Supported ? Rules.Blocked(g, seat, c, i) : null;
            list.Add(new AbilityView(i, Rules.Short(ab.Text), ab.Supported, ab.FromHand, blocked,
                ab.Supported && blocked == null ? Rules.Views(g, seat, ab, c) : []));
        }
        return list.Count == 0 ? null : list.ToArray();
    }

    /// <summary>Apply an action and return its log line, with what it set off (triggers, creatures dying).</summary>
    private static string Run(GameAction action, GameState g)
    {
        g.Triggered.Clear();
        g.Notes.Clear();
        // The cards just cast stay up until the active player does something else (resolving them, tapping mana and
        // casting another card don't count) or the turn ends. Cards exiled to play this turn stay up all turn.
        if (action.Seat == g.ActiveSeat && g.Played?.Kind is "cast" or "suspended" or "hand" && action is not (ResolveAction or TapAction or CastAction)) g.Played = null;
        var text = action.Apply(g);
        if (g.Notes.Count > 0)
        {
            // "Zombie entered tapped ×13", not 13 times.
            var notes = g.Notes.GroupBy(n => n).Select(n => n.Count() == 1 ? n.Key : Strings.Get("log.cast.times", new { name = n.Key, n = n.Count() }));
            text += Strings.Get("log.rules.notes", new { notes = string.Join(Strings.Get("list.comma"), notes) });
        }
        if (g.Triggered.Count > 0) text += Strings.Get("log.rules.triggers", new { cards = string.Join(Strings.Get("list.comma"), g.Triggered) });
        return text;
    }

    /// <summary>Current snapshot (JSON, "null" when no game), then a new one every time anything changes.</summary>
    public static async IAsyncEnumerable<string> Watch(int? viewerSeat, [EnumeratorCancellation] CancellationToken ct)
    {
        try
        {
            await foreach (var json in WatchLoop(viewerSeat, ct)) yield return json;
        }
        finally
        {
            // The phone went away (closed, locked, reloaded): it isn't looking at its library any more.
            if (viewerSeat is { } seat)
                lock (Gate)
                    if (_browsing.Remove(seat)) Changed();
        }
    }

    private static async IAsyncEnumerable<string> WatchLoop(int? viewerSeat, [EnumeratorCancellation] CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            GameSnapshot? snap;
            Task changed;
            lock (Gate)
            {
                snap = SnapshotLocked(viewerSeat);
                changed = _changed.Task;
            }

            yield return JsonSerializer.Serialize(snap, JsonSerializerOptions.Web);

            var cancelled = false;
            try { await changed.WaitAsync(ct); }
            catch (OperationCanceledException) { cancelled = true; }
            if (cancelled) yield break;
        }
    }
}
