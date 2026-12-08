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
[JsonDerivedType(typeof(CounterAction), "counter")]
[JsonDerivedType(typeof(LifeAction), "life")]
[JsonDerivedType(typeof(PlayerCounterAction), "playerCounter")]
[JsonDerivedType(typeof(ShuffleAction), "shuffle")]
[JsonDerivedType(typeof(MillAction), "mill")]
[JsonDerivedType(typeof(MulliganAction), "mulligan")]
[JsonDerivedType(typeof(NextTurnAction), "nextTurn")]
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
public abstract record GameAction
{
    public int Seat { get; init; }

    /// <summary>Fill in anything decided by the server (random seeds) before the action is first applied.</summary>
    public virtual GameAction Prepare() => this;

    /// <summary>Change the state and return the log line. Throws <see cref="GameRuleException"/> if it can't be done.</summary>
    public abstract string Apply(GameState g);

    /// <summary>Fold <paramref name="next"/> into this action (repeated +1 life taps become one "+5"), or null.</summary>
    public virtual GameAction? Merge(GameAction next) => null;

    protected static string Plural(int n, string what) => n == 1 ? $"a {what}" : $"{n} {what}s";

    protected static string FromZone(Zone z) => z switch
    {
        Zone.Battlefield => "from the battlefield",
        Zone.Exile => "from exile",
        Zone.Command => "from the command zone",
        _ => $"from their {z.ToString().ToLowerInvariant()}",
    };

    protected static bool IsPublic(Zone z) => z is not (Zone.Library or Zone.Hand or Zone.Sideboard);

    protected static int Number(int n, int max = 100) =>
        n is >= 1 and <= 100 ? Math.Min(n, max) : throw new GameRuleException("Pick a number from 1 to 100");
}

public record DrawAction(int Count = 1) : GameAction
{
    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        var n = Number(Count);
        if (p.Library.Count == 0) throw new GameRuleException("Your library is empty");
        n = Math.Min(n, p.Library.Count);
        p.Hand.AddRange(p.Library.Take(n));
        p.Library.RemoveRange(0, n);
        return $"{p.Name} drew {Plural(n, "card")}";
    }
}

/// <param name="ToSeat">Battlefield: whose battlefield (control). Hand: whose hand (taking another player's card into
/// your own). Other zones always belong to the card's owner.</param>
/// <param name="Bottom">Library only: bottom instead of top.</param>
/// <param name="X">Battlefield only: drop position; omit to let the game pick a spot (lands go to the mana bar).</param>
/// <param name="Tapped">Battlefield only: enters tapped.</param>
/// <param name="Docked">Battlefield only: into the controller's mana bar.</param>
public record MoveAction(int CardId, Zone To, int? ToSeat = null, bool Bottom = false, double? X = null, double? Y = null,
    bool FaceDown = false, bool Tapped = false, bool Docked = false) : GameAction
{
    public override string Apply(GameState g)
    {
        var (from, fromZone, card) = g.Find(CardId);
        var wasHidden = !IsPublic(fromZone) || fromZone == Zone.Battlefield && card.FaceDown;
        var actor = g.Name(Seat);

        if (fromZone == Zone.Battlefield && To != Zone.Battlefield)
        {
            g.LeftBattlefield(card);
            card.ResetBattlefieldState();
            if (card.IsToken)
            {
                from.Battlefield.Remove(card);
                return $"{actor} removed {card.Id.Name} (token)";
            }
        }

        var to = To switch
        {
            Zone.Battlefield => g.Player(ToSeat ?? (fromZone == Zone.Battlefield ? from.Seat : card.Owner)),
            Zone.Hand => g.Player(ToSeat ?? card.Owner),
            _ => g.Player(card.Owner),
        };
        from.Cards(fromZone).Remove(card);
        var dest = to.Cards(To);

        if (To == Zone.Command && !card.IsToken) card.IsCommander = true;
        if (To == Zone.Library && !Bottom) dest.Insert(0, card);
        else dest.Add(card);

        if (To == Zone.Battlefield)
        {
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
            }
            else g.AutoPlace(to, card);
            g.BringToFront(card);
        }

        var isHidden = !IsPublic(To) || To == Zone.Battlefield && card.FaceDown;
        var what = wasHidden && isHidden ? "a card" : card.Id.Name;
        // Another player's zone is named: "from Bob's hand", "into Bob's graveyard".
        string Whose(GamePlayer p) => p.Seat == Seat ? "their" : $"{p.Name}'s";
        var into = To switch
        {
            Zone.Library => Bottom ? $"on the bottom of {Whose(to)} library" : $"on top of {Whose(to)} library",
            Zone.Battlefield => to.Seat == Seat ? "onto the battlefield" : $"onto {to.Name}'s battlefield",
            Zone.Exile => "into exile",
            Zone.Command => "into the command zone",
            _ => $"into {Whose(to)} {To.ToString().ToLowerInvariant()}",
        };
        var fromText = from.Seat != Seat && fromZone is not (Zone.Battlefield or Zone.Exile or Zone.Command)
            ? $"from {from.Name}'s {fromZone.ToString().ToLowerInvariant()}"
            : FromZone(fromZone);
        var own = from.Seat == Seat;

        if (fromZone == Zone.Battlefield && To == Zone.Battlefield)
            return to == from ? $"{actor} moved {what}" : $"{actor} gave {to.Name} control of {what}";
        if (own && fromZone == Zone.Hand && To == Zone.Battlefield && to.Seat == Seat)
            return card.FaceDown ? $"{actor} played a card face down{(card.Tapped ? " (tapped)" : "")}"
                : $"{actor} played {what}{(card.Tapped ? " tapped" : "")}";
        if (own && fromZone == Zone.Hand && To == Zone.Graveyard) return $"{actor} discarded {what}";
        return $"{actor} put {what} {fromText} {into}";
    }
}

/// <summary>
/// Drag a card to a new spot on the same battlefield, or into its mana bar (<paramref name="Docked"/>). Cards attached
/// to it come along; a card moved on its own comes off whatever it was attached to. Onto the front line (the far edge)
/// it is in combat; <paramref name="AttackTarget"/> is the player it attacks, when dropped on their front line.
/// </summary>
public record PlaceAction(int CardId, double X, double Y, bool Docked = false, int? AttackTarget = null) : GameAction
{
    public override string Apply(GameState g)
    {
        var (controller, zone, card) = g.Find(CardId);
        if (zone != Zone.Battlefield) throw new GameRuleException("That card is not on the battlefield");
        var what = card.FaceDown ? "a face-down card" : card.Id.Name;
        var wasInCombat = card.InCombat;
        var wasDocked = card.Docked;
        card.AttachedTo = null;

        if (Docked)
        {
            card.Docked = true;
            card.AttackTarget = null;
            g.BringToFront(card);
            return wasDocked ? $"{g.Name(Seat)} moved {what}" : $"{g.Name(Seat)} put {what} in their mana bar";
        }

        card.Docked = false;
        (card.X, card.Y) = (Math.Clamp(X, 0, 1), Math.Clamp(Y, 0, 1));
        var i = 0;
        foreach (var a in g.AttachedTo(controller, card).OrderBy(c => c.Z).Reverse().ToList()) g.TuckUnder(a, card, i++);
        if (AttackTarget is { } t && t != controller.Seat) g.Player(t);
        card.AttackTarget = card.InCombat ? AttackTarget ?? card.AttackTarget : null;
        g.BringToFront(card);

        if (card.InCombat)
        {
            if (card.AttackTarget is { } target && target != controller.Seat) return $"{what} attacks {g.Name(target)}";
            return controller.Seat == g.ActiveSeat ? $"{what} is attacking" : $"{what} is blocking";
        }
        if (wasInCombat) return $"{what} left combat";
        return wasDocked ? $"{g.Name(Seat)} took {what} out of their mana bar" : $"{g.Name(Seat)} moved {what}";
    }

    public override GameAction? Merge(GameAction next) => next is PlaceAction p && p.CardId == CardId ? p : null;
}

/// <param name="Tapped">Null toggles.</param>
public record TapAction(int CardId, bool? Tapped = null) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        card.Tapped = Tapped ?? !card.Tapped;
        return $"{g.Name(Seat)} {(card.Tapped ? "tapped" : "untapped")} {(card.FaceDown ? "a face-down card" : card.Id.Name)}";
    }
}

public record UntapAllAction : GameAction
{
    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        var n = p.Battlefield.Count(c => c.Tapped);
        if (n == 0) throw new GameRuleException("Nothing is tapped");
        foreach (var c in p.Battlefield) c.Tapped = false;
        return $"{p.Name} untapped {Plural(n, "permanent")}";
    }
}

/// <summary>Turn a double-faced card over.</summary>
public record TransformAction(int CardId) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        if (!card.Id.IsDoubleFaced) throw new GameRuleException($"{card.Id.Name} has no back face");
        card.Transformed = !card.Transformed;
        return $"{g.Name(Seat)} transformed {card.Id.Name}";
    }
}

public record FaceDownAction(int CardId) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        card.FaceDown = !card.FaceDown;
        return card.FaceDown ? $"{g.Name(Seat)} turned {card.Id.Name} face down" : $"{g.Name(Seat)} turned {card.Id.Name} face up";
    }
}

/// <param name="Counter">"+1/+1", "-1/-1", "loyalty", "charge", ... (+1/+1 and -1/-1 cancel out).</param>
public record CounterAction(int CardId, string Counter, int Delta) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        var name = Counter.Trim();
        if (name.Length is 0 or > 20) throw new GameRuleException("Counter names are 1-20 characters");
        if (Delta == 0) throw new GameRuleException("Nothing to change");

        card.Counters[name] = card.Counters.GetValueOrDefault(name) + Delta;
        var opposite = name switch { "+1/+1" => "-1/-1", "-1/-1" => "+1/+1", _ => null };
        if (opposite != null && card.Counters.GetValueOrDefault(opposite) > 0 && card.Counters[name] > 0)
        {
            var cancel = Math.Min(card.Counters[name], card.Counters[opposite]);
            card.Counters[name] -= cancel;
            card.Counters[opposite] -= cancel;
        }
        foreach (var k in card.Counters.Where(kv => kv.Value <= 0 && kv.Key != "loyalty").Select(kv => kv.Key).ToList())
            card.Counters.Remove(k);

        var what = card.FaceDown ? "a face-down card" : card.Id.Name;
        return Delta > 0
            ? $"{g.Name(Seat)} put {Plural(Delta, name + " counter")} on {what}"
            : $"{g.Name(Seat)} removed {Plural(-Delta, name + " counter")} from {what}";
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
        if (Delta == 0) throw new GameRuleException("Nothing to change");
        p.Life += Delta;
        return $"{p.Name} {(Delta > 0 ? "gained" : "lost")} {Math.Abs(Delta)} life ({p.Life})";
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
        if (name.Length is 0 or > 40) throw new GameRuleException("Counter names are 1-40 characters");
        if (Delta == 0) throw new GameRuleException("Nothing to change");
        var value = Math.Max(0, p.Counters.GetValueOrDefault(name) + Delta);
        if (value == 0) p.Counters.Remove(name);
        else p.Counters[name] = value;
        return $"{p.Name}: {name} {(Delta > 0 ? "+" : "")}{Delta} ({value})";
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
        return $"{p.Name} shuffled their library (#{p.LibraryHash()})";
    }
}

public record MillAction(int Count = 1) : GameAction
{
    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        if (p.Library.Count == 0) throw new GameRuleException("The library is empty");
        var n = Math.Min(Number(Count), p.Library.Count);
        var milled = p.Library.Take(n).ToList();
        p.Library.RemoveRange(0, n);
        p.Graveyard.AddRange(milled);
        return $"{p.Name} milled {string.Join(", ", milled.Select(c => c.Id.Name))}";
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
        return hadHand
            ? $"{p.Name} mulliganed: shuffled (#{hash}) and drew {Plural(n, "card")}"
            : $"{p.Name} shuffled (#{hash}) and drew an opening hand of {n}";
    }
}

public record NextTurnAction : GameAction
{
    public override string Apply(GameState g)
    {
        // End of turn: "until end of turn" boosts wear off, and whatever was in combat steps back off the front line.
        foreach (var p in g.Players)
        foreach (var c in p.Battlefield.ToList())
        {
            c.Boosts.RemoveAll(b => b.SourceCardId == null);
            c.AttackTarget = null;
            if (!c.InCombat) continue;
            c.Y = GameState.CombatLine + 0.14;
            var n = 0;
            foreach (var a in g.AttachedTo(p, c).OrderBy(a => a.Z).Reverse().ToList()) g.TuckUnder(a, c, n++);
        }
        var seats = g.Players.Select(p => p.Seat).ToList();
        var i = seats.IndexOf(g.ActiveSeat);
        g.ActiveSeat = seats[(i + 1) % seats.Count];
        g.Turn++;
        return $"Turn {g.Turn}: {g.Name(g.ActiveSeat)}";
    }
}

/// <summary>Make a token copy of a card on the battlefield, next to it.</summary>
public record CopyAction(int CardId) : GameAction
{
    public override string Apply(GameState g)
    {
        var (controller, zone, card) = g.Find(CardId);
        if (zone != Zone.Battlefield) throw new GameRuleException("Only cards on the battlefield can be copied");
        var copy = card.Clone();
        copy.CardId = g.NextCardId++;
        copy.IsToken = true;
        copy.IsCommander = false;
        copy.TimesCast = 0;
        copy.Tapped = false;
        copy.Counters.Clear();
        copy.Boosts.Clear();
        copy.AttachedTo = copy.AttackTarget = null;
        if (!copy.Docked) (copy.X, copy.Y) = g.FreeSpot(controller, copy, card);
        controller.Battlefield.Add(copy);
        g.BringToFront(copy);
        return $"{g.Name(Seat)} made a token copy of {(card.FaceDown ? "a face-down card" : card.Id.Name)}";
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

    public override string Apply(GameState g)
    {
        var p = g.Player(Seat);
        var name = Card?.Label ?? Name.Trim();
        if (name.Length is 0 or > 40) throw new GameRuleException("Token names are 1-40 characters");
        var n = Number(Count, max: 30);
        var (power, toughness) = Card is { } tc ? (tc.Power, tc.Toughness) : CardInfo.StatsFromName(name);
        var type = Card?.Type ?? "Token";
        var info = new CardInfo(type, power, toughness, CardInfo.ManaOf(type, Card?.Text));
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
            p.Battlefield.Add(token);
            g.AutoPlace(p, token);
            g.BringToFront(token);
        }
        return $"{p.Name} created {(n == 1 ? "a" : n.ToString())} {name} token{(n == 1 ? "" : "s")}";
    }
}

/// <param name="Sides">2 is a coin flip.</param>
public record RollAction(int Sides = 6, int Seed = 0) : GameAction
{
    public override GameAction Prepare() => this with { Seed = Random.Shared.Next() };

    public override string Apply(GameState g)
    {
        if (Sides is < 2 or > 1000) throw new GameRuleException("Dice have 2-1000 sides");
        var result = new Random(Seed).Next(Sides) + 1;
        return Sides == 2
            ? $"{g.Name(Seat)} flipped a coin: {(result == 1 ? "heads" : "tails")}"
            : $"{g.Name(Seat)} rolled a d{Sides}: {result}";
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
        return $"{g.Name(Seat)} revealed {card.Id.Name} {FromZone(zone)}";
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
        if (Zone is not (Zone.Hand or Zone.Library)) throw new GameRuleException("Only a hand or library is hidden");
        var target = g.Player(Target);
        if (Target == Seat) throw new GameRuleException("That's your own");
        return $"{g.Name(Seat)} looked at {target.Name}'s {Zone.ToString().ToLowerInvariant()}";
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
        if (Targets is not { Length: > 0 }) throw new GameRuleException("Pick at least one player");
        if (From == Zone.Sideboard || To == Zone.Sideboard) throw new GameRuleException("Not the sideboard");
        if (Mode == PickMode.Top && From != Zone.Library) throw new GameRuleException("Only a library has a top");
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
            throw new GameRuleException("Some of those cards are no longer there");
        if (picked.Count == 0) throw new GameRuleException("There were no cards to pick");

        // Names before moving (moving turns face-down cards up). Hidden there and hidden where they go: not named.
        var named = picked.All(x => (IsPublic(From) && !(From == Zone.Battlefield && x.Card.FaceDown)) || IsPublic(To));
        var names = picked.Select(x => x.Card.Id.Name).ToList();
        var owners = picked.Select(x => x.Card.Owner).Distinct().ToList();
        foreach (var (_, card) in picked)
            new MoveAction(card.CardId, To, ToSeat, Bottom) { Seat = Seat }.Apply(g);

        string Whose(GamePlayer p) => p.Seat == Seat ? "their" : $"{p.Name}'s";
        var ownerWhose = owners.Count == 1 ? Whose(g.Player(owners[0])) : "their owners'";
        var zoneWord = From switch { Zone.Command => "command zone", _ => From.ToString().ToLowerInvariant() };
        var sources = string.Join(" and ", picked.Select(x => x.From).Distinct().Select(p => $"{Whose(p)} {zoneWord}"));
        var what = !named ? Plural(picked.Count, "card")
            : names.Count <= 8 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(8))} and {names.Count - 8} more";
        var into = To switch
        {
            Zone.Hand => $"into {(ToSeat is { } h ? Whose(g.Player(h)) : ownerWhose)} hand",
            Zone.Battlefield => ToSeat is { } b && b != Seat ? $"onto {g.Name(b)}'s battlefield" : "onto the battlefield",
            Zone.Library => Bottom ? $"on the bottom of {ownerWhose} library" : $"on top of {ownerWhose} library",
            Zone.Exile => "into exile",
            Zone.Command => "into the command zone",
            _ => $"into {ownerWhose} {To.ToString().ToLowerInvariant()}",
        };
        var how = Mode switch
        {
            PickMode.Random => $"{what} at random from {sources}",
            PickMode.Top => $"{what} from the top of {sources}",
            _ => $"{what} from {sources}",
        };
        return $"{g.Name(Seat)} took {how} and put {(picked.Count == 1 ? "it" : "them")} {into}";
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
        if (!commander.IsCommander) throw new GameRuleException($"{commander.Id.Name} is not a commander");
        if (Delta == 0) throw new GameRuleException("Nothing to change");

        var before = p.CommanderDamage.GetValueOrDefault(CommanderCardId);
        var total = Math.Max(0, before + Delta);
        var change = total - before;
        if (change == 0) throw new GameRuleException($"{p.Name} has no damage from {commander.Id.Name} to take back");
        if (total == 0) p.CommanderDamage.Remove(CommanderCardId);
        else p.CommanderDamage[CommanderCardId] = total;
        p.Life -= change;

        var what = change > 0
            ? $"{p.Name} took {change} commander damage from {commander.Id.Name}"
            : $"{p.Name}: {-change} commander damage from {commander.Id.Name} taken back";
        return $"{what} ({total} total, life {p.Life}){(total >= Lethal && before < Lethal ? $" - lethal, {p.Name} loses" : "")}";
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
        if (!card.IsCommander) throw new GameRuleException($"{card.Id.Name} is not a commander");
        if (Delta == 0) throw new GameRuleException("Nothing to change");
        var before = card.TimesCast;
        card.TimesCast = Math.Clamp(before + Delta, 0, 99);
        if (card.TimesCast == before) throw new GameRuleException($"{card.Id.Name} has no commander tax to take back");
        return $"{g.Name(Seat)}: {card.Id.Name} commander tax {(card.TimesCast > before ? "+" : "")}{(card.TimesCast - before) * PerCast} " +
               $"(now {{{card.TimesCast * PerCast}}} extra)";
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
        if (n > p.Library.Count) throw new GameRuleException("There aren't that many cards in your library");

        var looked = p.Library.Take(n).ToDictionary(c => c.CardId);
        var given = top.Concat(bottom).ToList();
        if (given.Distinct().Count() != n || !given.All(looked.ContainsKey))
            throw new GameRuleException("The top of your library changed; scry again");

        p.Library.RemoveRange(0, n);
        p.Library.InsertRange(0, top.Select(id => looked[id]));
        p.Library.AddRange(bottom.Select(id => looked[id]));
        return $"{p.Name} scried {n}: {top.Length} on top, {bottom.Length} on the bottom";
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
        var text = string.Join("; ", parts);
        return text.Length <= 300 || Label == ""
            ? $"{actor} {text}"
            : $"{actor} {Label.Trim()}: {lines.Count} cards";
    }

    private void Check()
    {
        if (Actions is not { Length: > 0 }) throw new GameRuleException("Nothing selected");
        if (Actions.Length > MaxActions) throw new GameRuleException("Too many cards at once");
        // Tokens are looked up by the API before they reach the game; batches of batches aren't needed.
        if (Actions.Any(a => a is BatchAction or TokenAction)) throw new GameRuleException("That can't be done to several cards at once");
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
        if (zone != Zone.Battlefield) throw new GameRuleException("That card is not on the battlefield");
        var what = card.FaceDown ? "a face-down card" : card.Id.Name;

        if (TargetCardId is not { } targetId)
        {
            if (card.AttachedTo is not { } hostId) throw new GameRuleException($"{what} isn't attached to anything");
            var host = g.Players.SelectMany(p => p.Battlefield).FirstOrDefault(c => c.CardId == hostId);
            card.AttachedTo = null;
            (card.X, card.Y) = g.FreeSpot(controller, card, host != null && controller.Battlefield.Contains(host) ? host : null);
            g.BringToFront(card);
            return $"{g.Name(Seat)} unattached {what}";
        }

        var (hostController, hostZone, target) = g.Find(targetId);
        if (hostZone != Zone.Battlefield) throw new GameRuleException("Attach it to a card on the battlefield");
        if (target == card) throw new GameRuleException("A card can't be attached to itself");
        for (var c = target; c.AttachedTo is { } up; c = g.Find(up).Card)
            if (up == card.CardId) throw new GameRuleException($"{target.Id.Name} is already attached to {what}");

        card.AttachedTo = target.CardId;
        card.AttackTarget = null;
        if (hostController == controller)
        {
            var i = 0;
            foreach (var a in g.AttachedTo(controller, target).OrderBy(c => c.Z).Reverse().ToList()) g.TuckUnder(a, target, i++);
        }
        g.BringToFront(target);
        return $"{g.Name(Seat)} attached {what} to {(target.FaceDown ? "a face-down card" : target.Id.Name)}";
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
        if (Power == 0 && Toughness == 0) throw new GameRuleException("Nothing to change");
        if (Math.Abs(Power) > 99 || Math.Abs(Toughness) > 99) throw new GameRuleException("That's a bit much");
        string until = "until end of turn";
        if (SourceCardId is { } src)
        {
            var source = g.FindOnBattlefield(src);
            until = source == card ? "(from itself)" : $"while {(source.FaceDown ? "a face-down card" : source.Id.Name)} is on the battlefield";
        }
        card.Boosts.Add(new Boost(Power, Toughness, SourceCardId));
        return $"{(card.FaceDown ? "A face-down card" : card.Id.Name)} gets {Signed(Power)}/{Signed(Toughness)} {until}";
    }

    public static string Signed(int n) => n >= 0 ? $"+{n}" : n.ToString();
}

/// <summary>End a boost early (by its index in the card's list).</summary>
public record RemoveBoostAction(int CardId, int Index) : GameAction
{
    public override string Apply(GameState g)
    {
        var card = g.FindOnBattlefield(CardId);
        if (Index < 0 || Index >= card.Boosts.Count) throw new GameRuleException("That boost is already gone");
        var b = card.Boosts[Index];
        card.Boosts.RemoveAt(Index);
        return $"{g.Name(Seat)} ended {BoostAction.Signed(b.Power)}/{BoostAction.Signed(b.Toughness)} on {(card.FaceDown ? "a face-down card" : card.Id.Name)}";
    }
}
