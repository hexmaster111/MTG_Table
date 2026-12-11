using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MagicTable.Lobby;

[JsonConverter(typeof(JsonStringEnumConverter<GameFormat>))]
public enum GameFormat { Commander, Standard }

[JsonConverter(typeof(JsonStringEnumConverter<LobbyPhase>))]
public enum LobbyPhase { Lobby, Choosing, WhoStarts, Playing }

public record LobbyConfig(GameFormat Format, int StartingLife, int GameMinutes, int SeatCount)
{
    public static readonly LobbyConfig Default = new(GameFormat.Commander, 40, 0, 4);
}

public record SeatSnapshot(
    int SeatIndex,
    string? Name,
    string? DeckUuid,
    string? DeckName,
    string? PlayFieldArtUuid,
    string? SleeveUuid,
    bool Joined,
    bool Ready);

public record LobbySnapshot(
    int Version,
    LobbyConfig Config,
    LobbyPhase Phase,
    SeatSnapshot[] Seats,
    int? ChosenSeat, // seat the start animation landed on; they answer "Who starts?"
    int? StartingSeat,
    DateTimeOffset? EndsAt,
    string ServerId, // changes each time the server starts; pages reload when it does
    int LibraryVersion, // bumped when saved decks/playfields/sleeves change; pages reload their lists
    bool SettingUp); // who starts was answered; decks are loading before Playing

/// <summary>
/// In-memory pre-game state for the one physical table: config, who is sitting where, and the
/// start-game flow (Lobby -> Choosing -> WhoStarts -> Playing). Methods return an error message, or null on success.
/// </summary>
public static class TableLobby
{
    public static readonly TimeSpan ChoosingDuration = TimeSpan.FromSeconds(4);
    public const int MaxSeats = 8;
    public static readonly string ServerId = Guid.NewGuid().ToString("N")[..8];

    private sealed class Seat(int seatIndex)
    {
        public readonly int SeatIndex = seatIndex;
        public string? Name, DeckUuid, DeckName, PlayFieldArtUuid, SleeveUuid;
        public bool Joined => Name != null;
        /// <summary>The player tapped Ready on their phone (cleared when they change deck or leave).</summary>
        public bool SaidReady;
        public bool Ready => Joined && DeckUuid != null && SaidReady;
    }

    private static readonly Lock Gate = new();
    private static LobbyConfig _config = LobbyConfig.Default;
    private static List<Seat> _seats = MakeSeats(LobbyConfig.Default.SeatCount, []);
    private static LobbyPhase _phase = LobbyPhase.Lobby;
    private static int? _chosenSeat, _startingSeat;
    private static bool _settingUp;
    private static DateTimeOffset? _endsAt;
    private static int _version, _libraryVersion;
    private static TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static List<Seat> MakeSeats(int count, List<Seat> existing) =>
        Enumerable.Range(1, count).Select(i => existing.FirstOrDefault(s => s.SeatIndex == i) ?? new Seat(i)).ToList();

    public static LobbySnapshot Snapshot()
    {
        lock (Gate) return SnapshotLocked();
    }

    private static LobbySnapshot SnapshotLocked() => new(
        _version, _config, _phase,
        _seats.Select(s => new SeatSnapshot(s.SeatIndex, s.Name, s.DeckUuid, s.DeckName, s.PlayFieldArtUuid,
            s.SleeveUuid, s.Joined, s.Ready)).ToArray(),
        _chosenSeat, _startingSeat, _endsAt, ServerId, _libraryVersion, _settingUp);

    /// <summary>Current snapshot, then a new one (as JSON) every time anything changes.</summary>
    public static async IAsyncEnumerable<string> Watch([EnumeratorCancellation] CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            LobbySnapshot snap;
            Task changed;
            lock (Gate)
            {
                snap = SnapshotLocked();
                changed = _changed.Task;
            }

            yield return JsonSerializer.Serialize(snap, JsonSerializerOptions.Web);

            var cancelled = false;
            try { await changed.WaitAsync(ct); }
            catch (OperationCanceledException) { cancelled = true; }
            if (cancelled) yield break;
        }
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

    private static string? Edit(Func<string?> act)
    {
        lock (Gate)
        {
            var err = act();
            return err ?? Changed();
        }
    }

    private static Seat? FindSeat(int seatIndex) => _seats.FirstOrDefault(s => s.SeatIndex == seatIndex);

    private static string? EditSeat(int seatIndex, bool lobbyOnly, Func<Seat, string?> act) => Edit(() =>
    {
        if (FindSeat(seatIndex) is not { } seat) return Strings.Get("error.noSeat", new { seat = seatIndex });
        if (lobbyOnly && _phase != LobbyPhase.Lobby) return Strings.Get("error.alreadyStarted");
        return act(seat);
    });

    public static string? Configure(LobbyConfig config) => Edit(() =>
    {
        if (_phase != LobbyPhase.Lobby) return Strings.Get("error.alreadyStarted");
        if (config.SeatCount is < 1 or > MaxSeats) return Strings.Get("error.seatCount", new { max = MaxSeats });
        if (config.StartingLife is < 1 or > 999) return Strings.Get("error.startingLife");
        if (config.GameMinutes is < 0 or > 24 * 60) return Strings.Get("error.gameTime");
        _config = config;
        _seats = MakeSeats(config.SeatCount, _seats);
        return null;
    });

    public static string? Join(int seatIndex, string? name) => EditSeat(seatIndex, lobbyOnly: true, seat =>
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 24) return Strings.Get("error.nameLength");
        seat.Name = name;
        return null;
    });

    public static string? Leave(int seatIndex) => EditSeat(seatIndex, lobbyOnly: true, seat =>
    {
        seat.Name = seat.DeckUuid = seat.DeckName = seat.PlayFieldArtUuid = seat.SleeveUuid = null;
        seat.SaidReady = false;
        return null;
    });

    public static string? SetDeck(int seatIndex, string deckUuid, string deckName) =>
        EditSeat(seatIndex, lobbyOnly: true, seat =>
        {
            if (!seat.Joined) return Strings.Get("error.sitDownFirst");
            if (seat.DeckUuid != deckUuid) seat.SaidReady = false; // a different deck: confirm again
            (seat.DeckUuid, seat.DeckName) = (deckUuid, deckName);
            return null;
        });

    /// <summary>The Ready button on the phone (needs a deck first).</summary>
    public static string? SetReady(int seatIndex, bool ready) =>
        EditSeat(seatIndex, lobbyOnly: true, seat =>
        {
            if (!seat.Joined) return Strings.Get("error.sitDownFirst");
            if (ready && seat.DeckUuid == null) return Strings.Get("error.noDeck", new { name = seat.Name });
            seat.SaidReady = ready;
            return null;
        });

    /// <summary>A deck was edited in the deck builder: keep the name shown for seats using it current.</summary>
    public static void DeckSaved(string deckUuid, string deckName) => Edit(() =>
    {
        foreach (var s in _seats.Where(s => s.DeckUuid == deckUuid)) s.DeckName = deckName;
        _libraryVersion++;
        return null;
    });

    /// <summary>A deck, playfield or sleeve was uploaded or deleted.</summary>
    public static void LibraryChanged() => Edit(() =>
    {
        _libraryVersion++;
        return null;
    });

    /// <summary>Name of whoever is using this DeckUuid / PlayFieldArtUuid / SleeveUuid, or null if nobody is.</summary>
    public static string? UsedBy(string uuid)
    {
        lock (Gate)
        {
            var seat = _seats.FirstOrDefault(s => new[] { s.DeckUuid, s.PlayFieldArtUuid, s.SleeveUuid }
                .Any(u => string.Equals(u, uuid, StringComparison.OrdinalIgnoreCase)));
            return seat == null ? null : seat.Name ?? Strings.Get("seat.default", new { seat = seat.SeatIndex });
        }
    }

    public static string? SetPlayFieldArt(int seatIndex, string? playFieldArtUuid) =>
        EditSeat(seatIndex, lobbyOnly: false, seat =>
        {
            if (!seat.Joined) return Strings.Get("error.sitDownFirst");
            seat.PlayFieldArtUuid = playFieldArtUuid;
            return null;
        });

    public static string? SetSleeve(int seatIndex, string? sleeveUuid) =>
        EditSeat(seatIndex, lobbyOnly: false, seat =>
        {
            if (!seat.Joined) return Strings.Get("error.sitDownFirst");
            seat.SleeveUuid = sleeveUuid;
            return null;
        });

    /// <summary>Start button: randomly pick the seat that decides who starts, and give the table time to animate it.</summary>
    public static string? Start() => Edit(() =>
    {
        if (_phase != LobbyPhase.Lobby) return Strings.Get("error.alreadyStarted");
        var joined = _seats.Where(s => s.Joined).ToList();
        if (joined.Count == 0) return Strings.Get("error.nobodySitting");
        if (joined.FirstOrDefault(s => s.DeckUuid == null) is { } noDeck) return Strings.Get("error.noDeck", new { name = noDeck.Name });
        if (joined.FirstOrDefault(s => !s.Ready) is { } notReady) return Strings.Get("error.notReady", new { name = notReady.Name });

        _chosenSeat = joined[Random.Shared.Next(joined.Count)].SeatIndex;
        _phase = LobbyPhase.Choosing;
        var choosingVersion = _version + 1; // the version Changed() is about to produce

        _ = Task.Delay(ChoosingDuration).ContinueWith(_ => Edit(() =>
            _phase == LobbyPhase.Choosing && _version == choosingVersion
                ? SetPhase(LobbyPhase.WhoStarts)
                : "stale"));
        return null;
    });

    private static string? SetPhase(LobbyPhase phase)
    {
        _phase = phase;
        return null;
    }

    /// <summary>Who starts was answered: tell every screen the game is being set up while the decks load.</summary>
    public static string? BeginSetup(int startingSeat) => Edit(() =>
    {
        if (_phase != LobbyPhase.WhoStarts || _settingUp) return Strings.Get("error.notWaitingWhoStarts");
        if (FindSeat(startingSeat) is not { Joined: true }) return Strings.Get("error.nobodyInSeatSitting", new { seat = startingSeat });
        _settingUp = true;
        return null;
    });

    /// <summary>Loading the decks failed: back to asking who starts.</summary>
    public static void CancelSetup() => Edit(() =>
    {
        if (!_settingUp) return "stale";
        _settingUp = false;
        return null;
    });

    public static string? ChooseStartingSeat(int startingSeat) => Edit(() =>
    {
        if (_phase != LobbyPhase.WhoStarts) return Strings.Get("error.notWaitingWhoStarts");
        if (FindSeat(startingSeat) is not { Joined: true }) return Strings.Get("error.nobodyInSeatSitting", new { seat = startingSeat });

        _settingUp = false;
        _startingSeat = startingSeat;
        _endsAt = _config.GameMinutes > 0 ? DateTimeOffset.UtcNow.AddMinutes(_config.GameMinutes) : null;
        _phase = LobbyPhase.Playing;
        return null;
    });

    /// <summary>Back to the lobby, keeping config and who is sitting where.</summary>
    public static string? NewGame() => Edit(() =>
    {
        _phase = LobbyPhase.Lobby;
        _chosenSeat = _startingSeat = null;
        _settingUp = false;
        foreach (var s in _seats) s.SaidReady = false; // everyone says Ready again for the next game
        _endsAt = null;
        return null;
    });
}
