using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;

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
    int? MaxX, // a card with {X} its owner could cast: the biggest X their untapped mana (or life: PayLife) pays for
    string? Suspend, // "{0}" for "Suspend 3—{0}": its suspend cost (hidden cards: null)
    string? Kicker = null, // "{4}": its kicker cost (hidden cards: null)
    bool Multikicker = false,
    int? MaxKicks = null, // its owner, in hand / command zone: how many kicks the untapped mana pays for besides the cost
    string? FreeBy = null, // its owner, in hand: the Darksteel Monolith that would let it be cast for {0} now
    bool Split = false, // split card (Find // Finality): either half can be cast ("half": 1 is the second)
    string? SplitCost = null, // the second half's mana cost
    bool Aftermath = false, // the second half is cast from the graveyard only
    string? Chosen = null, // what was chosen for it: "artifact" (Cloud Key), "green" (Heraldic Banner), a player, imprinted cards
    string? CastBlocked = null, // its owner, in hand / command zone: why casting it is refused right now (null: it can be cast)
    string? SplitBlocked = null, // split cards: the same for the second half
    int[]? PayWith = null, // its owner, castable: the mana sources the game would tap for it (ManaView.CardId), to start from
    string? TappedFor = null, // tapped by hand for this color (W U B R G C) of several
    bool Replicate = false, // its kicker is replicate (Hatchery Sliver): a copy for each time it is paid
    string[]? Keywords = null, // battlefield: every keyword it has now ("flying", "first", "deathtouch"), granted ones too
    int? AttackWalker = null, // in combat: the planeswalker it attacks (of AttackTarget), while that is still on the battlefield
    string? KickerExtra = null, // its kicker's cost that isn't mana ("Return a land you control to its owner's hand"; hidden cards: null)
    bool Buyback = false, // the kicker is a buyback cost: paid, the card goes to its owner's hand as it resolves
    bool Gift = false, // the kicker is a gift ("Gift a card": KickerExtra), asked as a promise
    PreparedView? Prepare = null, // battlefield: its prepare spell, castable (a copy) while it is prepared
    FaceUpView[]? FaceUp = null, // battlefield, face down, for its controller: the ways to turn it face up by paying for it
    bool Foretold = false, // exile: foretold (face down); its owner sees its foretell cost as ManaCost
    ForetellView? Foretell = null, // its owner, in hand: foretelling it
    EvokeView? Evoke = null, // its owner, in hand / command zone: casting it for its evoke cost
    FaceUpView? Morph = null, // its owner, in hand / command zone: casting it face down
    FlashbackView? Flashback = null, // graveyard: what casting it from there costs
    string? TapsFor = null, // mana it makes for only tapping it, when some of Produces costs mana (Twilight Mire "C"; null: all of it)
    // Its kicker is squad: a token copy as it enters for each time it is paid.
    bool Squad = false,
    // Casting it costs life too: "X" (picked as it is cast, up to MaxX) or how much.
    string? PayLife = null,
    // Battlefield: a flip card (it can be flipped by hand), and whether it is flipped (its art upside down).
    bool FlipCard = false,
    bool Flipped = false,
    FuseView? Fuse = null); // its owner, in hand: casting both halves of it together ("half": 2)

/// <summary>Casting a card for its evoke cost (Game/Rules/Evoke.cs): the cost as written, the mana in it ("" if none), why it
/// can't be done now (null: it can), and the mana the game would tap.</summary>
public record EvokeView(string Cost, string Mana, string? Blocked = null, int[]? PayWith = null);

/// <summary>Casting both halves of a split card with fuse (Game/Rules/Fuse.cs): what that costs, why it can't be done now
/// (null: it can), and the mana the game would tap.</summary>
public record FuseView(string Cost, string? Blocked = null, int[]? PayWith = null);

/// <summary>A flashback cost: as written ("{1}{U}, Pay 3 life"), and the mana in it ("" if none).</summary>
public record FlashbackView(string Cost, string Mana);

/// <summary>Foretelling a card from the hand (Game/Rules/Foretell.cs): what that costs, why it can't be done now (null: it
/// can), and the mana the game would tap.</summary>
public record ForetellView(string Cost, string? Blocked = null, int[]? PayWith = null);

/// <summary>Turning a face-down permanent face up, or casting a card with morph face down (Game/Rules/FaceDown.cs): what it
/// costs, why it can't be done now (null: it can), and the mana the game would tap.</summary>
public record FaceUpView(string Cost, string? Blocked = null, int[]? PayWith = null);

/// <summary>A creature's prepare spell (Game/Rules/Preparing). For its controller's phone, while prepared:
/// <paramref name="Blocked"/> says why the copy can't be cast now (null: it can), <paramref name="PayWith"/> the mana the
/// game would tap, <paramref name="MaxX"/> the biggest X.</summary>
public record PreparedView(string Name, string? Cost, bool Prepared, string? Blocked = null, int[]? PayWith = null, int? MaxX = null);

/// <summary>One mana a player's permanent makes, for the phone's mana bar. <paramref name="Unit"/>: W U B R G C,
/// "*" any color, "multi" one of several. <paramref name="Sick"/>: a creature that can't tap yet.</summary>
public record ManaView(int CardId, string Name, string Unit, bool Tapped, bool Sick, string Colors = "");

/// <summary>Cards just cast (or exiled to be played), shown small to everyone. See <see cref="PlayedCards"/>.</summary>
public record PlayedView(int Seat, CardView[] Cards, int Seq, string Kind);

public record CommanderCandidate(CardView Card, Zone Zone);

/// <summary>What combat damage would do now (Combat.Plan): who attacks whom, who blocks, the damage each creature
/// takes, which die, damage to and life gained by each player, loyalty each planeswalker loses.</summary>
public record CombatView(CombatAttack[] Attacks, IReadOnlyDictionary<int, int> Damage, int[] Dies,
    IReadOnlyDictionary<int, int> PlayerDamage, IReadOnlyDictionary<int, int> LifeGain, string[] Problems,
    IReadOnlyDictionary<int, int> WalkerDamage, IReadOnlyDictionary<int, int> PlayerPoison);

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
    string? LibraryStamp, // own phone only: changes whenever the library does (order included), so it knows to refetch
    bool Lost, // out of the game (LoseAction)
    CardView? TopCard = null, // own phone only, when a card lets them look at the top of their library any time (Vivien)
    string[]? Reminders = null, // the active player's start of turn not done yet: "untap", "draw" (Advisor.Reminders)
    double Zoom = 1, // the camera over their battlefield (GamePlayer.Zoom): the table draws its cards this much bigger or smaller
    bool SafeAtZeroLife = false); // Phyrexian Unlife: having no life isn't losing

/// <summary>A card that has been in a command zone; commanders are public wherever they are.</summary>
public record CommanderView(int CardId, int Owner, string Name, string? ArtUuid, int Tax);

public record LogEntry(int Index, int Seat, string Text, DateTimeOffset At);

public record GameSnapshot(
    int Version,
    int Turn,
    int ActiveSeat,
    TurnPhase TurnPhase, // where the active player is in their turn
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
    CombatView? Combat,
    RollView? Roll, // the latest roll, thrown onto the table when its Seq is new
    StackView[]? Stack = null, // spells cast and waiting to resolve, top (cast last) first; null when none
    RecordBreak[]? Records = null, // table only: the table records this game has beaten so far (TableRecords.Breaks)
    int[]? AttackSheet = null, // seats whose phone has the Attack sheet open (TableGame.SetBrowsing "attack")
    IReadOnlyDictionary<int, string>? BrowsingKind = null); // SeatIndex -> the kind behind Browsing ("search", "card", ...)

/// <summary>A spell or activated ability (<paramref name="Ability"/>) on the stack. <paramref name="Passed"/>: the other players (not its caster) who said they let it
/// resolve; <paramref name="Responding"/>: those who said "wait, I want to respond" (it can't resolve until they let it
/// or their response goes on top); <paramref name="Waiting"/>: those who said neither. Only the top one can resolve.</summary>
/// <param name="WaitMs">The top one: how long until its caster may resolve it without the waiting players passing
/// (<see cref="TableGame.StackGrace"/> after it went on top), 0 once that's over.</param>
/// <param name="CanResolve">The top one, nobody responding, and everyone passed or the grace time is over.</param>
public record StackView(int PendingId, int Seat, string Name, CardView? Card, string Text, bool Top, int[] Passed, int[] Waiting,
    int[] Responding, int WaitMs, bool CanResolve, bool Ability = false);

/// <summary>The latest dice roll or coin flip (Sides 2), for the table's dice animation.</summary>
/// <param name="Open">Still out on the table (nobody has put it away): a table opened now shows it too.</param>
public record RollView(int Seat, int Sides, int[] Results, int Seq, bool Open = true);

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
    private static readonly Dictionary<int, int> _undos = []; // seat -> times it pressed undo (PlayerStats.Undos)
    private static readonly List<LogEntry> _log = [];
    private static int _version;
    private static int _closedReveal; // RevealedCard.Seq the table has closed
    private static int _closedRoll; // DiceRoll.Seq put away (tapping the dice box on any table)
    private static HighlightView? _highlight; // see Highlight
    private static int _highlightSeq;
    private static readonly Dictionary<int, string> _browsing = []; // see SetBrowsing
    private static readonly SortedSet<int> _attackSheet = []; // seats with the phone's Attack sheet open (see SetBrowsing)
    private static readonly Dictionary<int, string> _browsingKind = []; // the kind behind each _browsing text
    private static readonly Dictionary<int, HashSet<int>> _passes = []; // PendingId of a spell on the stack -> seats that passed (see Pass)
    private static readonly Dictionary<int, HashSet<int>> _responding = []; // PendingId -> seats that want to respond (see Pass)
    private static int? _stackTop; // the top of the stack when passes were last looked at
    private static DateTimeOffset _stackTopSince; // when _stackTop went on top

    /// <summary>Everyone plays at one table: a spell on top resolves once nobody has said "I want to respond" for this
    /// long, without waiting for each player to pass.</summary>
    public static readonly TimeSpan StackGrace = TimeSpan.FromSeconds(5);
    private static DateTimeOffset _startedAt;
    private static string _gameId = ""; // what TableRecords saves this game as
    private static (GameStatsView Stats, string GameId)? _last; // the last game ended (End), for phones looking back at it
    private static TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static void Begin(GameSetup setup)
    {
        lock (Gate)
        {
            _setup = setup;
            _closedReveal = 0;
            _closedRoll = 0;
            _passes.Clear();
            _responding.Clear();
            _stackTop = null;
            _browsing.Clear();
            _browsingKind.Clear();
            _attackSheet.Clear();
            _highlight = null;
            _startedAt = DateTimeOffset.UtcNow;
            _gameId = Guid.NewGuid().ToString();
            _done.Clear();
            _undone.Clear();
            _undos.Clear();
            Rebuild();
            Changed();
        }
    }

    public static void End()
    {
        lock (Gate)
        {
            if (_state != null && _done.Count > 0)
            {
                Record(true);
                _last = (GameStats.For(_state), _gameId);
            }
            _setup = null;
            _state = null;
            _done.Clear();
            _undone.Clear();
            _log.Clear();
            _browsing.Clear();
            _browsingKind.Clear();
            _attackSheet.Clear();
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
                var text = Run(action, _state, now);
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

    /// <param name="seat">The phone that pressed it; null from the table, where it counts for whoever did the action
    /// being undone.</param>
    public static string? Undo(int? seat = null)
    {
        lock (Gate)
        {
            if (_state == null) return Strings.Get("error.noGame");
            if (_done.Count == 0) return Strings.Get("error.nothingToUndo");
            var who = seat ?? _done[^1].Action.Seat;
            _undos[who] = _undos.GetValueOrDefault(who) + 1; // redo doesn't take it back: they still thought twice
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
    /// <param name="kind">"search", "top" (look at the top <paramref name="count"/>) or "scry"; "attack": the phone
    /// opened its Attack sheet (a player tablet following the turn then shows the whole table); "block" (its Block sheet), "choose" (targets or
    /// options), "card" (a card from their hand open), "tokens" or "pick": what kind of thing the phone is busy with,
    /// shown on the table without saying which card.</param>
    public static string? SetBrowsing(int seat, string? kind, int count)
    {
        lock (Gate)
        {
            if (_state == null) return Strings.Get("error.noGame");
            if (_state.Players.All(p => p.Seat != seat)) return Strings.Get("error.nobodyInSeat", new { seat });
            var attack = kind == "attack";
            string? text = kind switch
            {
                null => null,
                "search" => Strings.Get("browsing.search"),
                "top" => Strings.Get("browsing.top", new { n = Math.Clamp(count, 1, 100) }),
                "scry" => Strings.Get("browsing.scry", new { n = Math.Clamp(count, 1, 100) }),
                // What kind of thing the phone is busy with, never which card.
                "attack" or "block" or "choose" or "card" or "tokens" or "pick" => Strings.Get($"browsing.{kind}"),
                _ => throw new GameRuleException(Strings.Get("error.unknownKind")),
            };
            if (_browsing.GetValueOrDefault(seat) == text && _attackSheet.Contains(seat) == attack) return null;
            if (attack) _attackSheet.Add(seat);
            else _attackSheet.Remove(seat);
            if (text == null)
            {
                _browsing.Remove(seat);
                _browsingKind.Remove(seat);
            }
            else
            {
                _browsing[seat] = text;
                _browsingKind[seat] = kind!;
            }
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

    /// <summary>A player lets the spell on top of the stack resolve (<paramref name="passed"/>), says "wait, I want to
    /// respond" (<paramref name="respond"/>: its caster can't resolve it until they let it), or neither. Sent by their
    /// phone or by the table (everyone plays at one table). Not an action: it only tells the caster whom they are
    /// waiting on. A spell cast in response is a new top, which everyone passes on afresh.</summary>
    public static string? Pass(int seat, int pendingId, bool passed, bool respond = false)
    {
        lock (Gate)
        {
            if (_state == null) return Strings.Get("error.noGame");
            if (_state.Players.All(p => p.Seat != seat)) return Strings.Get("error.nobodyInSeat", new { seat });
            if (Rules.StackTop(_state) is not { } top || top.Id != pendingId) return Strings.Get("error.stack.passNotTop");
            if (top.Seat == seat) return Strings.Get("error.stack.passOwn");
            var passes = _passes.TryGetValue(pendingId, out var p1) ? p1 : _passes[pendingId] = [];
            var responding = _responding.TryGetValue(pendingId, out var p2) ? p2 : _responding[pendingId] = [];
            var changed = respond ? passes.Remove(seat) | responding.Add(seat)
                : passed ? responding.Remove(seat) | passes.Add(seat)
                : passes.Remove(seat) | responding.Remove(seat);
            return changed ? Changed() : null;
        }
    }

    private static StackView[]? StackOf(GameState g, int? viewer)
    {
        var stack = Rules.Stack(g).ToList();
        foreach (var id in _passes.Keys.Where(id => stack.All(t => t.Id != id)).ToList()) _passes.Remove(id);
        foreach (var id in _responding.Keys.Where(id => stack.All(t => t.Id != id)).ToList()) _responding.Remove(id);
        // On top again after what was cast in response resolved: everyone passes on it afresh, and its grace time starts over.
        if (stack.FirstOrDefault()?.Id != _stackTop)
        {
            _stackTop = stack.FirstOrDefault()?.Id;
            _stackTopSince = DateTimeOffset.UtcNow;
            if (_stackTop is { } nt)
            {
                _passes.Remove(nt);
                _responding.Remove(nt);
            }
        }
        if (stack.Count == 0) return null;
        var waitMs = (int)Math.Max(0, (StackGrace - (DateTimeOffset.UtcNow - _stackTopSince)).TotalMilliseconds);
        return stack.Select((t, i) =>
        {
            var passed = _passes.GetValueOrDefault(t.Id) ?? [];
            var responding = _responding.GetValueOrDefault(t.Id) ?? [];
            var others = g.Players.Where(p => !p.Lost && p.Seat != t.Seat).Select(p => p.Seat).ToArray();
            var waiting = others.Where(s => !passed.Contains(s) && !responding.Contains(s)).ToArray();
            var resp = others.Where(responding.Contains).ToArray();
            var top = i == 0;
            return new StackView(t.Id, t.Seat, t.Name, g.TryFind(t.SourceCardId) is { } f ? View(g, f.Card, viewer) : null, Rules.Short(t.Of.Text) + t.Activated?.Targets, top,
                others.Where(passed.Contains).ToArray(), waiting, resp, top && waiting.Length > 0 ? waitMs : 0,
                top && resp.Length == 0 && (waiting.Length == 0 || waitMs == 0), t.Activated != null);
        }).ToArray();
    }

    /// <summary>Put the dice / coin of the latest roll away, on every table and phone showing it. Not an action.</summary>
    public static string? CloseRoll()
    {
        lock (Gate)
        {
            if (_state?.LastRoll is not { } r || r.Seq <= _closedRoll) return null;
            _closedRoll = r.Seq;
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
        _state.TurnStartedAt = _startedAt;
        foreach (var d in _done)
            _log.Add(new LogEntry(_log.Count, d.Action.Seat, Run(d.Action, _state, d.At), d.At));
        foreach (var p in _state.Players) p.Stats.Undos = _undos.GetValueOrDefault(p.Seat);
    }

    /// <summary>Save the game to the table's records once it is over (and as it changes after that); take it back out
    /// if the end was undone. <paramref name="ending"/>: ended from the menu, saved over or not. Holding Gate.</summary>
    private static void Record(bool ending = false)
    {
        if (_state is not { } g || _setup == null) return;
        var over = g.Players.Count > 1 && g.Players.Count(p => !p.Lost) <= 1;
        try
        {
            if (over || ending) TableRecords.Save(TableRecords.From(_gameId, _startedAt, _setup, g));
            else if (TableRecords.Has(_gameId)) TableRecords.Forget(_gameId);
        }
        catch (IOException ex)
        {
            Console.WriteLine($"TableGame: could not save the records: {ex.Message}");
        }
    }

    // Must be called while holding Gate.
    private static string? Changed()
    {
        Record();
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

    /// <summary>The mana sources the game would tap to cast a card with this X and kicker / replicate count (the
    /// card's own <c>payWith</c> is for X = 0 and no kicks), or why it can't be paid. Null: no such card for that seat.</summary>
    public static PayPreview? PayFor(int seat, int cardId, int x, int kicks, int half, bool payCost, bool evoke = false)
    {
        lock (Gate)
        {
            if (_state is not { } g || g.TryFind(cardId) is not { } f || f.Player.Seat != seat) return null;
            try
            {
                var plan = half == 1 && f.Card.Info.PrepareSpell != null
                    ? Preparing.Check(g, seat, f.Player, f.Zone, f.Card, x, kicks, payCost).Plan
                    : CastAction.AsHalf(f.Card, f.Zone, half, () => CastAction.Check(g, seat, f.Player, f.Zone, f.Card, x, false, kicks, payCost, evoke: evoke));
                return new PayPreview(plan.Payment.Tapped.Select(t => t.CardId).ToArray(), null);
            }
            catch (GameRuleException ex) { return new PayPreview(null, ex.Message); }
        }
    }

    /// <summary>Everyone's stats and the awards, for the end-of-game screen (any time; <c>over</c> once one player is left).
    /// With no game going, the last one ended (<paramref name="last"/>: the phones look back at it after New Game).</summary>
    public static GameStatsView? Stats(bool last = false)
    {
        lock (Gate)
        {
            if (_state is { } g) return GameStats.For(g) with { Records = TableRecords.View(_gameId) };
            return last && _last is { } l ? l.Stats with { Records = TableRecords.View(l.GameId) } : null;
        }
    }

    /// <summary>Cards that could be this seat's commander (legendary creatures, Vehicles and Spacecraft with power and toughness, "can be your commander"), from its
    /// sideboard and library: for the table's "Find your commander", which everyone can see, so nothing else.</summary>
    public static CommanderCandidate[]? CommanderCandidates(int seat)
    {
        lock (Gate)
        {
            if (_state is not { } g || g.Players.FirstOrDefault(p => p.Seat == seat) is not { } p) return null;
            static bool Could(GameCard c) => c.Info.FrontType.Contains("Legendary") && (c.Info.FrontType.Contains("Creature")
                                                 || c.Info.Power != null && Regex.IsMatch(c.Info.FrontType, @"\b(?:Spacecraft|Vehicle)\b"))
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
        return new GameSnapshot(_version, g.Turn, g.ActiveSeat, g.Phase,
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
                viewer == p.Seat ? p.LibraryHash() + p.Library.Count : null,
                p.Lost,
                viewer == p.Seat && p.Library.Count > 0 && Rules.SeesTop(p) ? View(g, p.Library[0], viewer) : null,
                Advisor.Reminders(g, p), p.Zoom, Rules.StaticsOf<NoLossAtZeroLifeEffect>(p).Any())).ToArray(),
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
            Combat.Plan(g) is { } cp ? new CombatView(cp.Attacks, cp.Damage, cp.Dies.ToArray(), cp.PlayerDamage, cp.LifeGain, cp.Problems, cp.WalkerDamage, cp.PlayerPoison) : null,
            g.LastRoll is { } lr ? new RollView(lr.Seat, lr.Sides, lr.Results, lr.Seq, lr.Seq > _closedRoll) : null,
            StackOf(g, viewer),
            viewer == null ? TableRecords.Breaks(_gameId, g) : null,
            _attackSheet.Count > 0 ? _attackSheet.ToArray() : null,
            new Dictionary<int, string>(_browsingKind));
    }

    // Not when it picks from a hidden zone (Jester's Cap searching a library, discarding from a hand): everyone sees
    // the table, so those are only asked on the phone.
    private static PromptView[] Prompts(GameState g) => g.Pending
        .Where(t => t.Custom != null && !t.Of.Choices.Any(c => c.Zone is Zone.Library or Zone.Hand && c.Kind is ChoiceKind.Card or ChoiceKind.Library)
            && !t.Of.Effects.Any(e => e is MiracleCastEffect)) // a card in a hand: its owner's phone
        .Select(t =>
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
                    // Golgari Signet: one more than it costs.
                    : Enumerable.Repeat(makes.Length == 1 || makes == "*" ? makes : "multi", ManaPayment.PaidNet(g, p, c) ?? 1);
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
    public static CardView View(GameState g, GameCard c, int? viewer, int? controller = null)
    {
        var hidden = (c.FaceDown || c.Foretold) && viewer != (controller ?? c.Owner);
        var cast = CastCheckFor(g, c, viewer, controller);
        var back = c.Transformed && c.Id.IsDoubleFaced;
        // Face down: who may look at it sees what it is.
        var info = c.FaceDown ? c.Real : c.Info;
        // A Spacecraft on the battlefield has power and toughness only once it's a creature.
        var unstationed = controller != null && c.Info.StationCreature > 0 && !Rules.IsCreature(c);
        string? Name(int id) =>
            g.Players.SelectMany(p => p.Battlefield).FirstOrDefault(x => x.CardId == id) is { } s
                ? s.FaceDown ? Strings.Get("card.aFaceDown") : s.Id.Name
                : null;
        return new CardView(c.CardId, c.Owner,
            hidden ? null : c.Id.Name,
            hidden || c.Id.ArtUuid == "" ? null : c.Id.ArtUuid,
            c.Id.CardBackUuid,
            !hidden && c.Id.IsDoubleFaced,
            hidden ? null : c.FaceDown && controller == null ? info.Type : c.Type,
            c.IsToken, c.Tapped, c.FaceDown || c.Foretold, c.Transformed, c.X, c.Y, c.Z,
            new Dictionary<string, int>(c.Counters),
            c.IsCommander, c.TimesCast * CommanderTaxAction.PerCast,
            c.BasePt is { } bp ? bp.P.ToString() : c.FaceDown ? (controller != null ? "2" : null) : unstationed ? null : CardInfo.Face(c.Info.Power, back),
            c.BasePt is { } bt ? bt.T.ToString() : c.FaceDown ? (controller != null ? "2" : null) : unstationed ? null : CardInfo.Face(c.Info.Toughness, back),
            c.Boosts.Select(b => new BoostView(b.Power, b.Toughness, b.SourceCardId,
                    b.SourceCardId is { } id ? Name(id) : null, Damage: b.Damage))
                .Concat(controller is { } ctl && g.Players.FirstOrDefault(p => p.Seat == ctl) is { } cp
                    ? Rules.StaticBoosts(g, cp, c).Select(s => new BoostView(s.P, s.T, s.Source.CardId, Shown(s.Source), Static: true))
                    : [])
                .ToArray(),
            hidden ? "" : ManaPayment.Produces(c, ManaPayment.AllLandTypes(g)),
            c.Docked, c.AttachedTo, controller != null && c.InCombat, c.AttackTarget,
            hidden ? null : Foretelling.CastCost(c) ?? info.ManaCost,
            hidden ? "" : ManaUnitsShown(g, c),
            AbilitiesOf(g, c, viewer, controller),
            controller is { } sc && g.Players.FirstOrDefault(p => p.Seat == sc) is { } sp && Rules.Sick(g, sp, c),
            c.Blocking,
            controller == null && viewer == c.Owner ? MaxX(g, c) : null,
            hidden ? null : c.Info.Suspend?.Cost,
            hidden ? null : KickerShown(g, c, controller)?.Cost,
            KickerShown(g, c, controller)?.Multi ?? false,
            controller == null && viewer == c.Owner ? MaxKicks(g, c) : null,
            controller == null && viewer == c.Owner && g.TryFind(c.CardId) is { Zone: Zone.Hand } h ? Rules.FreeCastBy(g, h.Player, c, Zone.Hand)?.Id.Name : null,
            !hidden && c.Info.HasHalves,
            hidden || !c.Info.HasHalves ? null : Foretelling.CastCost(c, c.Info.Other!) ?? c.Info.Other!.ManaCost,
            !hidden && c.Info.Aftermath,
            hidden ? null : ChosenText(g, c),
            cast?.Blocked, cast?.SplitBlocked, cast?.PayWith,
            c.Tapped && !hidden ? c.TappedFor : null,
            !hidden && KickerShown(g, c, controller) is { Replicate: true },
            controller != null && !hidden ? [.. Rules.KeywordsOf(g, c), .. Rules.Goaders(g, c).Count > 0 ? ["goaded"] : Array.Empty<string>(), .. c.Prepared ? ["prepared"] : Array.Empty<string>(),
                .. (c.StaticTypes.Every && Rules.IsCreature(c) ? true : c.AllCreatureTypes) is { } all ? [all ? "allTypes" : "noTypes"] : Array.Empty<string>()] : null,
            controller != null && c.InCombat ? Rules.AttackedWalker(g, c)?.CardId : null,
            hidden ? null : KickerShown(g, c, controller)?.Extra,
            !hidden && KickerShown(g, c, controller) is { Buyback: true },
            !hidden && KickerShown(g, c, controller) is { Gift: not null },
            controller is { } pc && !hidden ? PreparedOf(g, c, viewer, pc) : null,
            controller is { } fc && !hidden ? FaceUpOf(g, c, fc) : null,
            c.Foretold, controller == null && viewer == c.Owner ? ForetellOf(g, c) : null,
            controller == null && viewer == c.Owner ? EvokeOf(g, c) : null,
            controller == null && viewer == c.Owner ? MorphOf(g, c) : null,
            controller == null && !hidden && c.Info.Flashback is { } fb && g.TryFind(c.CardId) is { Zone: Zone.Graveyard } ? new FlashbackView(c.Info.FlashbackExtra?.Text ?? fb, fb) : null,
            hidden || c.Info.FreeMana == null ? null : ManaPayment.Produces(c, ManaPayment.AllLandTypes(g), free: true),
            !hidden && KickerShown(g, c, controller) is { Squad: true },
            hidden || c.Info.LifeCost is not { } life ? null : life.X ? "X" : life.Life.ToString(),
            controller != null && !c.FaceDown && c.Unflipped.Flip != null, !c.FaceDown && c.Flipped,
            controller == null && viewer == c.Owner ? FuseOf(g, c) : null);
    }

    /// <summary>Casting both halves of a card in its owner's hand; null when it has no fuse (or is somewhere else).</summary>
    private static FuseView? FuseOf(GameState g, GameCard c)
    {
        if (c.IsToken || Fusing.AsFused(c.Info) is not { ManaCost: { } cost } || g.TryFind(c.CardId) is not { Zone: Zone.Hand } f) return null;
        try
        {
            var plan = CastAction.AsHalf(c, f.Zone, Fusing.Both, () => CastAction.Check(g, f.Player.Seat, f.Player, f.Zone, c, 0));
            return new FuseView(cost, PayWith: plan.Payment.Tapped.Select(t => t.CardId).ToArray());
        }
        catch (GameRuleException ex) { return new FuseView(cost, ex.Message); }
    }

    /// <summary>Casting a card in its owner's hand or command zone for its evoke cost; null when it has none (or is somewhere else).</summary>
    private static EvokeView? EvokeOf(GameState g, GameCard c)
    {
        if (c.Info.Evoke is not { } evoke || c.IsToken || g.TryFind(c.CardId) is not { } f || !(f.Zone is Zone.Hand or Zone.Command || Rules.CastableTop(f.Player) == c)) return null;
        var view = new EvokeView(evoke.Text, evoke.Mana);
        try { return view with { PayWith = CastAction.Check(g, f.Player.Seat, f.Player, f.Zone, c, 0, evoke: true).Payment.Tapped.Select(t => t.CardId).ToArray() }; }
        catch (GameRuleException ex) { return view with { Blocked = ex.Message }; }
    }

    /// <summary>Casting a card in its owner's hand or command zone face down; null when it has no morph (or is somewhere else).</summary>
    private static FaceUpView? MorphOf(GameState g, GameCard c)
    {
        if (c.Info.Morph == null || c.IsToken || g.TryFind(c.CardId) is not { } f || !(f.Zone is Zone.Hand or Zone.Command || Rules.CastableTop(f.Player) == c)) return null;
        var view = new FaceUpView(FaceDownCards.CastCost);
        try { return view with { PayWith = FaceDownCards.AsFaceDown(g, f.Card, () => CastAction.Check(g, f.Player.Seat, f.Player, f.Zone, f.Card, 0)).Payment.Tapped.Select(t => t.CardId).ToArray() }; }
        catch (GameRuleException ex) { return view with { Blocked = ex.Message }; }
    }

    /// <summary>Foretelling a card in its owner's hand; null when it has no foretell (or is somewhere else).</summary>
    private static ForetellView? ForetellOf(GameState g, GameCard c)
    {
        if (g.TryFind(c.CardId) is not { Zone: Zone.Hand } f || Foretelling.Of(f.Player, c) == null) return null;
        var view = new ForetellView(Foretelling.Cost(g, f.Player));
        try { return view with { PayWith = Foretelling.Check(g, f.Player.Seat, c).Tapped.Select(t => t.CardId).ToArray() }; }
        catch (GameRuleException ex) { return view with { Blocked = ex.Message }; }
    }

    /// <summary>In the order of <see cref="FaceDownCards.CostsOf"/>; null when there is none.</summary>
    private static FaceUpView[]? FaceUpOf(GameState g, GameCard c, int controller)
    {
        var views = FaceDownCards.CostsOf(c).Select((cost, i) =>
        {
            try { return new FaceUpView(cost.Mana, PayWith: FaceDownCards.Check(g, controller, c, option: i).Tapped.Select(t => t.CardId).ToArray()); }
            catch (GameRuleException ex) { return new FaceUpView(cost.Mana, ex.Message); }
        }).ToArray();
        return views.Length > 0 ? views : null;
    }

    private static PreparedView? PreparedOf(GameState g, GameCard c, int? viewer, int controller)
    {
        if (!Preparing.CanBe(c)) return null;
        var view = new PreparedView(c.Info.PrepareSpell!, c.Info.Other!.ManaCost, c.Prepared);
        if (!c.Prepared || viewer != controller || g.Players.FirstOrDefault(p => p.Seat == controller) is not { } p) return view;
        try
        {
            var (copy, plan) = Preparing.Check(g, controller, p, Zone.Battlefield, c);
            return view with { PayWith = plan.Payment.Tapped.Select(t => t.CardId).ToArray(), MaxX = MaxX(g, copy) };
        }
        catch (GameRuleException ex) { return view with { Blocked = ex.Message }; }
    }

    /// <summary>Its kicker, or (not on the battlefield) the replicate Hatchery Sliver gives it.</summary>
    private static KickerInfo? KickerShown(GameState g, GameCard c, int? controller) =>
        controller == null ? Rules.KickerOf(g, c.Owner, c) : c.Info.Kicker;

    /// <summary>What was chosen for a card as it entered (or imprinted on it), said in a few words.</summary>
    private static string? ChosenText(GameState g, GameCard c)
    {
        var parts = new List<string>();
        if (c.ChosenMode is { } mode) parts.Add(mode);
        if (c.Level > 1) parts.Add(Strings.Get("rules.level", new { n = c.Level }));
        if (c.ChosenColor is { Length: > 0 } colors) parts.Add(string.Join("/", colors.Where(ch => "WUBRG".Contains(ch)).Select(ch => Strings.Get($"color.{ch}"))));
        if (c.ColorsSet is not null) parts.Add(c.Colors == "" ? Strings.Get("color.none") : string.Join("/", c.Colors.Distinct().Select(ch => Strings.Get($"color.{ch}"))));
        if (c.EnchantedSeat is { } seat) parts.Add(g.Name(seat));
        foreach (var id in c.Imprinted)
            if (g.TryFind(id) is { } f) parts.Add(f.Card.Id.Name);
        parts.RemoveAll(p => p == "");
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    public sealed record PayPreview(int[]? PayWith, string? Error);

    private sealed record CastCheck(string? Blocked, string? SplitBlocked, int[]? PayWith);

    /// <summary>For the owner's phone: can a card in their hand / command zone (or on top of their library) be cast now, and with what mana.</summary>
    private static CastCheck? CastCheckFor(GameState g, GameCard c, int? viewer, int? controller)
    {
        if (controller != null || viewer != c.Owner || g.TryFind(c.CardId) is not { } f || c.IsToken || !(f.Zone is Zone.Hand or Zone.Command || c.Foretold || Rules.CastableTop(f.Player) == c)) return null;
        var p = f.Player;
        string? Try(int half, out int[]? payWith)
        {
            int[]? ids = null;
            try
            {
                var plan = CastAction.AsHalf(c, f.Zone, half, () => f.Zone == Zone.Library && Rules.TopCastSource(p, c) == null
                    ? throw new GameRuleException(Strings.Get("error.cast.notFromTop", new { card = c.Id.Name }))
                    : CastAction.Check(g, p.Seat, p, f.Zone, c, 0));
                ids = plan.Payment.Tapped.Select(t => t.CardId).ToArray();
                return null;
            }
            catch (GameRuleException ex) { return ex.Message; }
            finally { payWith = ids; }
        }
        var blocked = Try(0, out var pay);
        string? split = null;
        if (c.Info.HasHalves)
        {
            split = Try(1, out var pay2);
            pay ??= pay2;
        }
        return new CastCheck(blocked, split, pay);
    }

    private static int? MaxKicks(GameState g, GameCard c)
    {
        if (Rules.KickerOf(g, c.Owner, c) is not { } k || g.Players.FirstOrDefault(p => p.Seat == c.Owner) is not { } p) return null;
        var baseCost = Foretelling.CastCost(c) ?? c.Info.ManaCost ?? "";
        // How many times the part that isn't mana can be paid.
        var most = k.Multi ? 20 : 1;
        if (k.Extra != null) while (most > 0 && Rules.KickerExtraProblem(g, p, c, k, most) != null) most--;
        if (most == 0) return 0;
        var kick = ManaPayment.Parse(k.Cost, 0);
        if (kick.Generic + kick.Pips.Length == 0) return most; // Chocobo Kick: no mana to pay for it
        var available = ManaPayment.Amount(ManaPayment.Sources(g, p, c, c));
        var n = 0;
        while (n < most && Rules.ReducedTotal(g, p, c, ManaPayment.Parse(baseCost + string.Concat(Enumerable.Repeat(k.Cost, n + 1)))) <= available) n++;
        return n;
    }

    // Exact units when a tap makes more than one mana: Sol Ring "CC", a Forest with Wild Growth "GG".
    private static string ManaUnitsShown(GameState g, GameCard c)
    {
        var extra = ManaPayment.Extras(g).GetValueOrDefault(c.CardId, "");
        var units = ManaPayment.FixedUnits(c);
        var makes = ManaPayment.Produces(c, ManaPayment.AllLandTypes(g));
        // Knotvine Mystic ("{1}, {T}: Add {R}{G}{W}."), Cabal Coffers: what it makes more than it costs, a block each.
        if (units == null && g.TryFind(c.CardId) is { Zone: Zone.Battlefield } f && ManaPayment.PaidNet(g, f.Player, c) is > 1 and var net)
            return makes.Length > 1 ? string.Join(",", Enumerable.Repeat(makes, net).Concat(extra.Select(u => u.ToString()))) : new string(makes[0], net) + extra;
        if (extra == "") return units ?? "";
        // A land that makes one of several colors, plus Wild Growth: "GC,G" (one block per unit, the first a choice).
        if (units == null && makes.Length > 1 && makes != "*") return string.Join(",", [makes, ..extra.Select(u => u.ToString())]);
        return (units ?? makes) + extra;
    }

    private static int? MaxX(GameState g, GameCard c)
    {
        if ((Foretelling.CastCost(c) ?? c.Info.ManaCost) is not { } mc || !(mc.Contains("{X}") || c.Info.LifeCost is { X: true }) || g.Players.FirstOrDefault(p => p.Seat == c.Owner) is not { } p) return null;
        // "Pay X life": as much as they have.
        var most = c.Info.LifeCost is { X: true } ? Math.Clamp(p.Life, 0, 99) : 99;
        if (!mc.Contains("{X}")) return most;
        var tax = c.IsCommander ? c.TimesCast * CommanderTaxAction.PerCast : 0;
        var available = ManaPayment.Amount(ManaPayment.Sources(g, p, c, c));
        var x = 0;
        while (x < most && Rules.ReducedTotal(g, p, c, ManaPayment.Parse(mc, x + 1).Plus(tax)) <= available) x++;
        return x;
    }

    private static string Shown(GameCard c) => c.FaceDown || c.Foretold ? Strings.Get("card.aFaceDown") : c.Id.Name;

    /// <summary>Activated abilities the viewer could use: on their battlefield, or (cycling) in their hand.</summary>
    private static AbilityView[]? AbilitiesOf(GameState g, GameCard c, int? viewer, int? controller)
    {
        // The table: battlefield cards' abilities, for their controller to use from the card menu there.
        if ((viewer ?? controller) is not { } seat) return null;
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
            var mana = ab.Cost?.Mana is { Length: > 0 } m ? m : null;
            list.Add(new AbilityView(i, Rules.Short(ab.Text), ab.Supported, ab.FromHand, blocked,
                ab.Supported && blocked == null ? Rules.Views(g, seat, ab, c) : [], ab.ByHand,
                mana, mana != null && blocked == null ? Rules.PayPlan(g, seat, c, i) : null));
        }
        return list.Count == 0 ? null : list.ToArray();
    }

    /// <summary>Apply an action and return its log line, with what it set off (triggers, creatures dying).</summary>
    /// <param name="at">When it was done: a turn ending is timed (<see cref="PlayerStats.LongestTurn"/>).</param>
    private static string Run(GameAction action, GameState g, DateTimeOffset at)
    {
        g.Triggered.Clear();
        g.Notes.Clear();
        // The cards just cast stay up until the active player does something else (resolving them, tapping mana and
        // casting another card don't count) or the turn ends. Cards exiled to play this turn stay up all turn.
        if (action.Seat == g.ActiveSeat && g.Played?.Kind is "cast" or "suspended" or "hand" && action is not (ResolveAction or TapAction or CastAction)) g.Played = null;
        var before = Rules.Snapshot(g);
        var (turn, active) = (g.Turn, g.ActiveSeat);
        var text = action.Apply(g);
        if (g.Turn != turn)
        {
            // The turn ended: time it.
            if (g.TurnStartedAt is { } began && g.Player(active).Stats is var stats)
                stats.LongestTurn = Math.Max(stats.LongestTurn, (int)(at - began).TotalMinutes);
            g.TurnStartedAt = at;
        }
        GameStats.Acted(g, action, turn, active);
        Rules.AfterAction(g, before);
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
                    if (_browsing.Remove(seat) | _browsingKind.Remove(seat) | _attackSheet.Remove(seat)) Changed();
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
