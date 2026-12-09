using MagicTable.Cards;
using MagicTable.Game;
using MagicTable.Lobby;

namespace MagicTable.API;

/// <summary>
/// The game in progress. Everything players do is POSTed as a <see cref="GameAction"/> ({"kind": "draw", ...}) for
/// the seat doing it; changes push over SSE at /api/V1/game/events (table) or ?seat={SeatIndex} (that seat's phone,
/// which also gets its hand).
/// </summary>
/// <param name="Kind">"search", "top", "scry", or null when the phone closed the view.</param>
public record BrowsingRequest(string? Kind, int Count = 0);

public static class GameApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/V1/game", (int? seat) => TableGame.Snapshot(seat));
        app.MapGet("/api/V1/game/events", (int? seat, CancellationToken ct) =>
            TypedResults.ServerSentEvents(TableGame.Watch(seat, ct)));
        app.MapGet("/api/V1/game/log", TableGame.Log);
        app.MapGet("/api/V1/game/seat/{seatIndex:int}/library", (int seatIndex) =>
            TableGame.Library(seatIndex) is { } cards ? Results.Ok(cards) : Results.NotFound());

        app.MapGet("/api/V1/game/seat/{seatIndex:int}/zone/{zone}", (int seatIndex, Zone zone) =>
            TableGame.HiddenZone(seatIndex, zone) is { } cards ? Results.Ok(cards) : Results.NotFound());

        app.MapPost("/api/V1/game/seat/{seatIndex:int}/action", async (int seatIndex, GameAction action) =>
        {
            if (action is TokenAction t)
            {
                // Which token is decided here, not by the client: picked by TokenUuid, else matched by name.
                var card = t.TokenUuid != null ? await TokenCatalog.Card(t.TokenUuid) : await TokenCatalog.Match(t.Name);
                if (t.TokenUuid != null && card == null) return Results.BadRequest(Strings.Get("error.unknownToken"));
                action = t with { Card = card };
            }
            return Reply(TableGame.Act(action with { Seat = seatIndex }));
        });

        // Token picker: search every token, and the ones this seat's cards make (any zone, library included).
        TokenCatalog.Warm();
        app.MapGet("/api/V1/tokens/search", (string? q, string? colors, int? offset, int? limit) =>
            TokenCatalog.Search(q, colors, offset ?? 0, limit ?? 60));
        app.MapGet("/api/V1/tokens/printings", (string? tokenUuid) => TokenCatalog.Printings(tokenUuid));
        app.MapGet("/api/V1/game/seat/{seatIndex:int}/tokens", async (int seatIndex) =>
            TableGame.CardNames(seatIndex) is { } names ? Results.Ok(await TokenCatalog.MadeBy(names)) : Results.NotFound());
        app.MapPost("/api/V1/game/undo", () => Reply(TableGame.Undo()));
        app.MapPost("/api/V1/game/redo", () => Reply(TableGame.Redo()));
        app.MapPost("/api/V1/game/seat/{seatIndex:int}/browsing", (int seatIndex, BrowsingRequest r) =>
        {
            try { return Reply(TableGame.SetBrowsing(seatIndex, r.Kind, r.Count)); }
            catch (GameRuleException ex) { return Results.BadRequest(ex.Message); }
        });
        app.MapPost("/api/V1/game/reveal/close", () => Reply(TableGame.CloseReveal()));
    }

    private static IResult Reply(string? error) => error == null ? Results.Ok() : Results.Conflict(error);

    /// <summary>Load every seated player's deck. Called when the lobby moves to Playing.</summary>
    public static async Task<(GameSetup? setup, string? error)> BuildSetup(LobbySnapshot lobby, int startingSeat,
        IWebHostEnvironment env)
    {
        var seats = new List<SeatSetup>();
        foreach (var s in lobby.Seats.Where(s => s.Joined))
        {
            if (s.DeckUuid == null) return (null, Strings.Get("error.noDeck", new { name = s.Name }));
            MtgCardId[]? cards;
            MtgCardId[] side;
            string error;
            try
            {
                (cards, side, error) = await Task.Run(() =>
                    CodFileImporter.ImportCodFileWithSideboard(DeckPickerApi.CodPath(env, s.DeckUuid)));
            }
            catch (Exception ex)
            {
                (cards, side, error) = (null, [], ex.Message);
            }
            if (cards == null) return (null, Strings.Get("error.loadDeck", new { name = s.Name, error }));

            seats.Add(new SeatSetup(s.SeatIndex, s.Name!, cards, await InfoOf(cards), side, await InfoOf(side)));
        }

        return (new GameSetup(lobby.Config.Format, lobby.Config.StartingLife, startingSeat, seats.ToArray(),
            Random.Shared.Next()), null);
    }

    private static async Task<CardInfo[]> InfoOf(MtgCardId[] cards)
    {
        var infos = new CardInfo[cards.Length];
        for (var i = 0; i < cards.Length; i++)
            infos[i] = await CardCatalog.Find(cards[i].Name) is { } c
                ? new CardInfo(c.Type, c.Power, c.Toughness, CardInfo.ManaOf(c.Type.Split(" // ")[0], c.Text?.Split("\n—\n")[0]))
                : CardInfo.Unknown;
        return infos;
    }
}
