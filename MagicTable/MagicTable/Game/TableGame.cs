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
    int? AttackTarget);

/// <param name="Source">Name of the card giving it, or null for "until end of turn".</param>
public record BoostView(int Power, int Toughness, int? SourceCardId, string? Source);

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
    IReadOnlyDictionary<int, string> Browsing); // SeatIndex -> what they are doing on their phone, e.g. "Searching their library"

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
                var text = action.Apply(_state);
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
            _log.Add(new LogEntry(_log.Count, d.Action.Seat, d.Action.Apply(_state), d.At));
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
            new Dictionary<int, string>(_browsing));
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
                b.SourceCardId is { } id ? Name(id) : null)).ToArray(),
            hidden ? "" : c.Info.Produces,
            c.Docked, c.AttachedTo, controller != null && c.InCombat, c.AttackTarget);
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
