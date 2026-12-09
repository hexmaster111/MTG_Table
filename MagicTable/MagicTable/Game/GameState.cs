using System.Security.Cryptography;
using System.Text.Json.Serialization;
using MagicTable.Lobby;

namespace MagicTable.Game;

[JsonConverter(typeof(JsonStringEnumConverter<Zone>))]
public enum Zone { Library, Hand, Battlefield, Graveyard, Exile, Command, Sideboard }

/// <summary>Thrown by an action that doesn't fit the current state (card not found, empty library...). Nothing is recorded.</summary>
public class GameRuleException(string message) : Exception(message);

/// <summary>A temporary +P/+T on a card. With a source it lasts while that card is on the battlefield; without one,
/// until the end of the turn.</summary>
public record Boost(int Power, int Toughness, int? SourceCardId);

/// <summary>A physical card (or token) in this game. CardId is unique within one game.</summary>
public sealed class GameCard
{
    public required int CardId;
    public required int Owner; // SeatIndex
    public required MtgCardId Id;
    public required CardInfo Info;
    public string Type => Info.Type; // MTGJson type line, "" for tokens without one
    public bool IsToken;
    public bool IsCommander; // set the first time it goes to the command zone; stays set wherever it goes
    public int TimesCast; // commanders: casts from the command zone so far; each adds {2} to the next (commander tax)

    // Only meaningful on the battlefield; reset when the card leaves it.
    public bool Tapped, FaceDown, Transformed;
    public double X, Y; // center, 0..1 across the controller's battlefield, as that player sees it (y = 1 is their edge)
    public int Z;
    public SortedDictionary<string, int> Counters = new();
    public List<Boost> Boosts = [];

    /// <summary>In the controller's mana bar (lands, mana rocks) instead of placed on the field; X/Y unused.</summary>
    public bool Docked;

    /// <summary>The card this one is attached to (aura, equipment), drawn tucked under it and moving with it.</summary>
    public int? AttachedTo;

    /// <summary>The player this card is attacking, when it is in combat (on the front line) and one was picked.</summary>
    public int? AttackTarget;

    /// <summary>On the front line: the edge of the battlefield away from its controller. Attacking on its controller's
    /// turn, blocking on anyone else's. Every battlefield shows what is on the other front lines.</summary>
    public bool InCombat => !Docked && AttachedTo == null && Y <= GameState.CombatLine;

    public bool IsLand => Type.Contains("Land") && !Type.Contains("Creature");

    public GameCard Clone()
    {
        var c = (GameCard)MemberwiseClone();
        c.Counters = new(Counters);
        c.Boosts = [..Boosts];
        return c;
    }

    public void ResetBattlefieldState()
    {
        Tapped = FaceDown = Transformed = Docked = false;
        AttachedTo = AttackTarget = null;
        Counters.Clear();
        Boosts.Clear();
    }
}

public sealed class GamePlayer
{
    public required int Seat;
    public required string Name;
    public int Life;
    public SortedDictionary<string, int> Counters = new(); // poison, energy, ...
    public SortedDictionary<int, int> CommanderDamage = new(); // commander CardId -> damage taken from it

    // Library[0] is the top card.
    public List<GameCard> Library = [], Hand = [], Battlefield = [], Graveyard = [], Exile = [], Command = [];

    /// <summary>Cards from the deck file's sideboard. Private to the owner, like the library.</summary>
    public List<GameCard> Sideboard = [];

    public List<GameCard> Cards(Zone zone) => zone switch
    {
        Zone.Library => Library,
        Zone.Hand => Hand,
        Zone.Battlefield => Battlefield,
        Zone.Graveyard => Graveyard,
        Zone.Exile => Exile,
        Zone.Command => Command,
        Zone.Sideboard => Sideboard,
        _ => throw new ArgumentOutOfRangeException(nameof(zone)),
    };

    /// <summary>Short fingerprint of the library order, logged with shuffles so a shuffle can be checked later.</summary>
    public string LibraryHash()
    {
        var bytes = Library.SelectMany(c => BitConverter.GetBytes(c.CardId)).ToArray();
        return Convert.ToHexString(SHA256.HashData(bytes))[..8].ToLowerInvariant();
    }
}

public record SeatSetup(int Seat, string Name, MtgCardId[] Cards, CardInfo[] Infos, MtgCardId[] Sideboard, CardInfo[] SideboardInfos);

/// <summary>Everything needed to rebuild the starting position. Replaying the action log on top of it gives the current state.</summary>
public record GameSetup(GameFormat Format, int StartingLife, int StartingSeat, SeatSetup[] Seats, int Seed);

/// <param name="Seq">Counts reveals, so the table can tell a new reveal from one it already closed.</param>
public record RevealedCard(int Seat, GameCard Card, int Seq);

public sealed class GameState
{
    public int Turn = 1;
    public int ActiveSeat;
    public List<GamePlayer> Players = [];
    public int NextCardId = 1, NextZ = 1;

    /// <summary>The card most recently shown to everyone (center of the table), as it looked when shown.</summary>
    public RevealedCard? Revealed;
    public int RevealCount;
    public required GameSetup Setup;

    public static GameState Create(GameSetup setup)
    {
        var g = new GameState { Setup = setup, ActiveSeat = setup.StartingSeat };
        foreach (var s in setup.Seats.OrderBy(s => s.Seat))
        {
            var p = new GamePlayer { Seat = s.Seat, Name = s.Name, Life = setup.StartingLife };
            for (var i = 0; i < s.Cards.Length; i++)
                p.Library.Add(new GameCard { CardId = g.NextCardId++, Owner = s.Seat, Id = s.Cards[i], Info = s.Infos[i] });
            Shuffle(p.Library, setup.Seed + s.Seat);
            for (var i = 0; i < s.Sideboard.Length; i++)
                p.Sideboard.Add(new GameCard { CardId = g.NextCardId++, Owner = s.Seat, Id = s.Sideboard[i], Info = s.SideboardInfos[i] });
            g.Players.Add(p);
        }
        return g;
    }

    public static void Shuffle(List<GameCard> cards, int seed)
    {
        var rng = new Random(seed);
        for (var i = cards.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
    }

    public GamePlayer Player(int seat) =>
        Players.FirstOrDefault(p => p.Seat == seat) ?? throw new GameRuleException(Strings.Get("error.nobodyInSeat", new { seat }));

    public string Name(int seat) => Players.FirstOrDefault(p => p.Seat == seat)?.Name ?? Strings.Get("seat.default", new { seat });

    public (GamePlayer Player, Zone Zone, GameCard Card) Find(int cardId)
    {
        foreach (var p in Players)
        foreach (var zone in Enum.GetValues<Zone>())
            if (p.Cards(zone).FirstOrDefault(c => c.CardId == cardId) is { } card)
                return (p, zone, card);
        throw new GameRuleException(Strings.Get("error.cardGone"));
    }

    public GameCard FindOnBattlefield(int cardId)
    {
        var (_, zone, card) = Find(cardId);
        return zone == Zone.Battlefield ? card : throw new GameRuleException(Strings.Get("error.notOnBattlefield"));
    }

    /// <summary>Card centers with y at or above this are on the front line (in combat). A card is 30% of the field
    /// tall, so that is a card touching the far edge.</summary>
    public const double CombatLine = 0.18;

    // Roughly how far apart two card centers must be not to cover each other (card is ~0.3 tall, ~0.09-0.12 wide).
    private const double SpreadX = 0.1, SpreadY = 0.22;

    /// <summary>Somewhere sensible for a card arriving on the battlefield without a drop position: lands (and other
    /// mana sources the player docks) go in the mana bar; everything else to the first free spot in rows in front of
    /// the player, so new cards never land on top of each other.</summary>
    public void AutoPlace(GamePlayer controller, GameCard card)
    {
        if (card.IsLand)
        {
            card.Docked = true;
            return;
        }
        card.Docked = false;
        (card.X, card.Y) = FreeSpot(controller, card, null);
    }

    /// <summary>A free spot, trying beside <paramref name="near"/> first (token copies), else the usual rows.</summary>
    public (double X, double Y) FreeSpot(GamePlayer controller, GameCard card, GameCard? near)
    {
        var others = controller.Battlefield.Where(c => c != card && !c.Docked && c.AttachedTo == null).ToList();
        bool Free(double x, double y) => others.All(c => Math.Abs(c.X - x) >= SpreadX - 1e-6 || Math.Abs(c.Y - y) >= SpreadY - 1e-6);

        if (near != null)
            foreach (var dx in new[] { SpreadX, -SpreadX, 2 * SpreadX, -2 * SpreadX })
                if (near.X + dx is >= 0.05 and <= 0.95 && Free(near.X + dx, near.Y))
                    return (near.X + dx, near.Y);

        double[] rows = [0.42, 0.66, 0.88, 0.3];
        foreach (var y in rows)
            for (var i = 0; i < 9; i++)
                if (0.07 + i * SpreadX is var x && Free(x, y))
                    return (x, y);

        // Full: cascade from the top-left so each new card still shows a sliver.
        var n = others.Count;
        return (0.07 + n % 20 * 0.04, 0.42 + n / 20 % 5 * 0.08);
    }

    /// <summary>A card left the battlefield: boosts it was giving end, and cards attached to it fall off.</summary>
    public void LeftBattlefield(GameCard gone)
    {
        foreach (var c in Players.SelectMany(p => p.Battlefield))
        {
            c.Boosts.RemoveAll(b => b.SourceCardId == gone.CardId);
            if (c.AttachedTo == gone.CardId) c.AttachedTo = null;
        }
    }

    /// <summary>Cards attached to <paramref name="host"/> on the same battlefield.</summary>
    public IEnumerable<GameCard> AttachedTo(GamePlayer controller, GameCard host) =>
        controller.Battlefield.Where(c => c.AttachedTo == host.CardId);

    /// <summary>Tuck <paramref name="card"/> just under its host, peeking out above it.</summary>
    public void TuckUnder(GameCard card, GameCard host, int index)
    {
        (card.X, card.Y) = (Math.Clamp(host.X + 0.012 * (index + 1), 0, 1), Math.Clamp(host.Y - 0.07 * (index + 1), 0, 1));
        card.Docked = false;
    }

    public IEnumerable<GameCard> Commanders() => Players
        .SelectMany(p => Enum.GetValues<Zone>().SelectMany(p.Cards))
        .Where(c => c.IsCommander)
        .OrderBy(c => c.Owner).ThenBy(c => c.CardId);

    /// <summary>Draw the card over everything else; cards attached to it come along, just under it.</summary>
    public void BringToFront(GameCard card)
    {
        foreach (var a in Players.SelectMany(p => p.Battlefield).Where(c => c.AttachedTo == card.CardId).OrderBy(c => c.Y))
            a.Z = NextZ++;
        card.Z = NextZ++;
    }
}
