using System.Runtime.CompilerServices;
using MagicTable.API;
using MagicTable.Cards;
using MagicTable.Lobby;

namespace MagicTable.Tests;

internal static class Setup
{
    /// <summary>The real Strings.jsonc (copied next to the tests), so messages read like the game's.</summary>
    [ModuleInitializer]
    internal static void LoadStrings() => Strings.Load(AppContext.BaseDirectory);
}

/// <summary>
/// A two-player game (seat 1 "A", seat 2 "B") built from card names in <see cref="TestCards"/>, without the card
/// database or the server. Actions go through <see cref="Do"/>, which runs them the way <c>TableGame.Run</c> does
/// (tapped / face-up triggers after each one). Every player also gets <see cref="BasicsEach"/> of each basic land in
/// their library, so there is mana to put out and cards to draw.
/// </summary>
internal sealed class TestGame
{
    public const int BasicsEach = 4;
    private static readonly string[] Basics = ["Plains", "Island", "Swamp", "Mountain", "Forest"];

    public readonly GameState G;
    public GamePlayer A => G.Player(1);
    public GamePlayer B => G.Player(2);
    /// <summary>A third player, when one was given (multiplayer rules: goad).</summary>
    public GamePlayer C => G.Player(3);

    /// <param name="a">Player A's cards (besides the basics), all in the library to start.</param>
    /// <param name="b">Player B's cards.</param>
    /// <param name="c">Player C's cards: a third player only when given.</param>
    public TestGame(string[] a, string[]? b = null, string[]? c = null)
    {
        G = GameState.Create(new GameSetup(GameFormat.Standard, 20, 1,
            c == null ? [Seat(1, "A", a), Seat(2, "B", b ?? [])] : [Seat(1, "A", a), Seat(2, "B", b ?? []), Seat(3, "C", c)], 1));
        G.Turn = 3;
        G.ActiveSeat = 1;
        A.LastTurnStart = 3;
        B.LastTurnStart = 2;
    }

    private static SeatSetup Seat(int seat, string name, string[] cards)
    {
        var all = cards.Concat(Basics.SelectMany(l => Enumerable.Repeat(l, BasicsEach))).ToArray();
        return new SeatSetup(seat, name, all.Select(n => new MtgCardId(n, "", "", null)).ToArray(), all.Select(Info).ToArray(), [], []);
    }

    /// <summary>The card as the game sees it, made the way <see cref="GameApi.InfoOf"/> makes it (tokens from <see cref="TestCards.Tokens"/>).</summary>
    public static CardInfo Info(string name)
    {
        if (!TestCards.Cards.TryGetValue(name, out var c))
            throw new ArgumentException($"{name} isn't in TestCards: add it to TestCards.txt and run Tools/gen_test_cards.cs");
        var info = GameApi.InfoFrom(c);
        foreach (var e in info.Abilities.Concat(info.Other?.Abilities ?? []).Concat(info.Fused is { } fused ? [fused] : []).SelectMany(a => a.Effects).SelectMany(GameApi.EachEffect))
            if (e is TokenEffect t) t.Card = TestCards.Tokens.GetValueOrDefault(t.Label);
        return info;
    }

    /// <summary>The ability of a card read from its text, by how its text starts.</summary>
    public static Ability AbilityOf(string card, string textStart) =>
        Info(card).Abilities.Concat(Info(card).Other?.Abilities ?? []).FirstOrDefault(a => a.Text.StartsWith(textStart))
        ?? throw new ArgumentException($"{card} has no ability starting \"{textStart}\"");

    // ---- Finding cards ----

    /// <summary>The <paramref name="nth"/> card of that name the player owns, wherever it is.</summary>
    public GameCard Card(GamePlayer p, string name, int nth = 0) =>
        Enum.GetValues<Zone>().SelectMany(p.Cards).Where(c => c.Id.Name == name).Skip(nth).FirstOrDefault()
        ?? throw new ArgumentException($"{p.Name} has no {name} #{nth}");

    /// <summary>A card of that name in the player's library or hand (not yet used).</summary>
    public GameCard Unused(GamePlayer p, string name) =>
        p.Library.Concat(p.Hand).FirstOrDefault(c => c.Id.Name == name) ?? throw new ArgumentException($"{p.Name} has no unused {name}");

    public Zone ZoneOf(GameCard c) => G.TryFind(c.CardId)!.Value.Zone;
    public GamePlayer ControllerOf(GameCard c) => G.TryFind(c.CardId)!.Value.Player;
    public int Power(GameCard c) => Rules.Power(G, ControllerOf(c), c) ?? throw new InvalidOperationException("no power");
    public int Toughness(GameCard c) => Rules.Toughness(G, ControllerOf(c), c, true) ?? throw new InvalidOperationException("no toughness");
    public int Tokens(GamePlayer p) => p.Battlefield.Count(c => c.IsToken);

    // ---- Doing things ----

    /// <summary>Run an action as <paramref name="seat"/>, as the server does; returns the log key/text with its notes.</summary>
    public string Do(int seat, GameAction action)
    {
        G.Triggered.Clear();
        G.Notes.Clear();
        var before = Rules.Snapshot(G);
        var text = (action with { Seat = seat }).Apply(G);
        Rules.AfterAction(G, before);
        return G.Notes.Count > 0 ? text + " | " + string.Join("; ", G.Notes) : text;
    }

    /// <summary>Put a card onto its owner's battlefield (from wherever it is), ready to use: not summoning sick.</summary>
    public GameCard Play(GamePlayer p, string name) => Play(p, Unused(p, name));

    public GameCard Play(GamePlayer p, GameCard c)
    {
        Do(p.Seat, new MoveAction(c.CardId, Zone.Battlefield, p.Seat));
        c.EnteredTurn = 0;
        return c;
    }

    /// <summary>Put lands from the library onto the battlefield, untapped.</summary>
    public void Lands(GamePlayer p, params string[] names)
    {
        foreach (var n in names) Play(p, p.Library.First(c => c.Id.Name == n));
    }

    /// <summary>Plenty of mana: every basic in the library onto the battlefield.</summary>
    public void AllLands(GamePlayer p)
    {
        foreach (var l in p.Library.Where(c => Basics.Contains(c.Id.Name)).ToList()) Play(p, l);
    }

    public GameCard ToHand(GamePlayer p, string name) => MoveTo(p, Unused(p, name), Zone.Hand);
    public GameCard ToGraveyard(GamePlayer p, string name) => MoveTo(p, Unused(p, name), Zone.Graveyard);

    public GameCard MoveTo(GamePlayer p, GameCard c, Zone zone)
    {
        Do(p.Seat, new MoveAction(c.CardId, zone));
        return c;
    }

    /// <summary>Cast an instant or sorcery the quick way (no mana paid): it waits to resolve.</summary>
    public GameCard CastSpell(GamePlayer p, string name)
    {
        var c = Unused(p, name);
        Do(p.Seat, new MoveAction(c.CardId, Zone.Graveyard));
        Rules.SpellCast(G, p.Seat, c, 0);
        return c;
    }

    /// <summary>Cast from the hand for real, paying with the player's untapped lands (and on their turn).</summary>
    public string Cast(GamePlayer p, string name, int half = 0)
    {
        var c = Unused(p, name);
        if (ZoneOf(c) != Zone.Hand) MoveTo(p, c, Zone.Hand);
        var active = G.ActiveSeat;
        G.ActiveSeat = p.Seat;
        try { return Do(p.Seat, new CastAction(c.CardId, Half: half)); }
        finally { G.ActiveSeat = active; }
    }

    public string Activate(GameCard c, string textStart, params int[][] choices)
    {
        var i = Array.FindIndex(Rules.Abilities(c), a => a.Text.StartsWith(textStart));
        if (i < 0) throw new ArgumentException($"{c.Id.Name} has no ability starting \"{textStart}\"");
        return Do(ControllerOf(c).Seat, new ActivateAction(c.CardId, i, choices));
    }

    /// <summary>Turn the game to <paramref name="seat"/> (a new turn number), untapping everything.</summary>
    public void TurnOf(int seat)
    {
        G.Turn++;
        G.ActiveSeat = seat;
        G.Player(seat).LastTurnStart = G.Turn;
        UntapAll();
    }

    public void UntapAll()
    {
        foreach (var c in G.Players.SelectMany(p => p.Battlefield)) c.Tapped = false;
    }

    public void Attack(GameCard attacker, GamePlayer target) =>
        Do(ControllerOf(attacker).Seat, new PlaceAction(attacker.CardId, 0.3, 0.05, AttackTarget: target.Seat));

    public void Block(GameCard blocker, GameCard attacker) =>
        Do(ControllerOf(blocker).Seat, new PlaceAction(blocker.CardId, 0.3, 0.05, Blocks: attacker.CardId));

    public string CombatDamage() => Do(G.ActiveSeat, new CombatDamageAction());

    // ---- Pending abilities (triggers, spells) ----

    /// <summary>The one ability waiting from that card.</summary>
    public PendingTrigger PendingFrom(GameCard source) => G.Pending.Single(t => t.SourceCardId == source.CardId);
    public PendingTrigger? MaybePendingFrom(GameCard source) => G.Pending.LastOrDefault(t => t.SourceCardId == source.CardId);
    public PendingTrigger PendingFor(GamePlayer p) => G.Pending.Last(t => t.Seat == p.Seat);

    public string Resolve(PendingTrigger t, params int[][] choices) => Do(t.Chooser ?? t.Seat, new ResolveAction(t.Id, choices, Seed: 7));
    public string Resolve(GameCard source, params int[][] choices) => Resolve(PendingFrom(source), choices);
    public string Skip(PendingTrigger t) => Do(t.Chooser ?? t.Seat, new ResolveAction(t.Id, null, Skip: true, Seed: 7));

    /// <summary>A player as a choice answer.</summary>
    public static int[] PlayerChoice(GamePlayer p) => [-p.Seat];
    public static int[] Pick(params GameCard[] cards) => cards.Select(c => c.CardId).ToArray();
}
