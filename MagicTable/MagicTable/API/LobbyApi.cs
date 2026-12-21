using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MagicTable.Game;
using MagicTable.Lobby;
using MagicTable.Storage;
using QRCoder;

namespace MagicTable.API;

public record JoinRequest(string? Name);
public record DeckRequest(string? DeckUuid);
public record ReadyRequest(bool Ready);
public record PlayFieldRequest(string? PlayFieldArtUuid);
public record SleeveRequest(string? SleeveUuid);
public record WhoStartsRequest(int SeatIndex);

/// <summary>Pages (/table, /seat/{SeatIndex}, /info, /mosaic, /tablet/{SeatIndex}, /couch) and the pre-game lobby endpoints.</summary>
public static class LobbyApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/", () => Results.Redirect("/table"));
        app.MapGet("/table", (IWebHostEnvironment env) => Page(env, "table.html"));
        app.MapGet("/seat/{seatIndex:int}", (int seatIndex, IWebHostEnvironment env) => Page(env, "seat.html"));
        app.MapGet("/info", (IWebHostEnvironment env) => Page(env, "info.html"));
        // Several tablets laid side by side as one table: each shows its own tile of it (wwwroot/mosaic.js).
        app.MapGet("/mosaic", (IWebHostEnvironment env) => Page(env, "mosaic.html"));
        // A tablet in front of one player: the table page, showing one player's area at a time (wwwroot/table.js).
        app.MapGet("/tablet/{seatIndex:int}", (int seatIndex, IWebHostEnvironment env) => Page(env, "table.html"));
        // A TV everyone watches from the couch, playing on their phones: the table page, upright, following the turn.
        app.MapGet("/couch", (IWebHostEnvironment env) => Page(env, "table.html"));

        app.MapGet("/api/V1/table-info", (HttpRequest req, IConfiguration cfg) => new
        {
            phoneBaseUrl = PhoneBaseUrl(req, cfg),
        });

        app.MapGet("/api/V1/qr/seat/{seatIndex:int}", (int seatIndex, HttpRequest req, IConfiguration cfg) =>
            QrPng($"{PhoneBaseUrl(req, cfg)}/seat/{seatIndex}"));

        app.MapGet("/api/V1/lobby", TableLobby.Snapshot);
        app.MapGet("/api/V1/lobby/events", (CancellationToken ct) => TypedResults.ServerSentEvents(TableLobby.Watch(ct)));
        app.MapPost("/api/V1/lobby/config", (LobbyConfig config) => Reply(TableLobby.Configure(config)));
        app.MapPost("/api/V1/lobby/start", () => Reply(TableLobby.Start()));
        app.MapPost("/api/V1/lobby/who-starts", WhoStarts);
        app.MapPost("/api/V1/lobby/new-game", () =>
        {
            var error = TableLobby.NewGame();
            if (error == null) TableGame.End();
            return Reply(error);
        });

        app.MapPost("/api/V1/seat/{seatIndex:int}/join", (int seatIndex, JoinRequest r) =>
            Reply(TableLobby.Join(seatIndex, r.Name)));
        app.MapPost("/api/V1/seat/{seatIndex:int}/leave", (int seatIndex) => Reply(TableLobby.Leave(seatIndex)));
        app.MapPost("/api/V1/seat/{seatIndex:int}/ready", (int seatIndex, ReadyRequest r) =>
            Reply(TableLobby.SetReady(seatIndex, r.Ready)));
        app.MapPost("/api/V1/seat/{seatIndex:int}/deck", (int seatIndex, DeckRequest r, IWebHostEnvironment env) =>
            DeckPickerApi.FindDeck(env, r.DeckUuid) is { } deck
                ? Reply(TableLobby.SetDeck(seatIndex, deck.DeckUuid, deck.Name))
                : Results.BadRequest(Strings.Get("error.unknownDeck")));
        app.MapPost("/api/V1/seat/{seatIndex:int}/playfield", (int seatIndex, PlayFieldRequest r, IWebHostEnvironment env) =>
            r.PlayFieldArtUuid == null || UploadedImages.Find(PlayFieldArtApi.Dir(env), r.PlayFieldArtUuid) != null
                ? Reply(TableLobby.SetPlayFieldArt(seatIndex, r.PlayFieldArtUuid))
                : Results.BadRequest(Strings.Get("error.unknownPlayfield")));
        app.MapPost("/api/V1/seat/{seatIndex:int}/sleeve", (int seatIndex, SleeveRequest r, IWebHostEnvironment env) =>
            r.SleeveUuid == null || UploadedImages.Find(CardSlevesApi.Dir(env), r.SleeveUuid) != null
                ? Reply(TableLobby.SetSleeve(seatIndex, r.SleeveUuid))
                : Results.BadRequest(Strings.Get("error.unknownSleeve")));
    }

    /// <summary>Load everyone's deck, then start playing.</summary>
    private static async Task<IResult> WhoStarts(WhoStartsRequest r, IWebHostEnvironment env)
    {
        var lobby = TableLobby.Snapshot();
        if (lobby.Phase != LobbyPhase.WhoStarts) return Results.Conflict(Strings.Get("error.notWaitingWhoStarts"));
        var error = TableLobby.BeginSetup(r.SeatIndex);
        if (error != null) return Results.Conflict(error);
        try
        {
            (var setup, error) = await GameApi.BuildSetup(lobby, r.SeatIndex, env);
            if (setup == null) return Results.Conflict(error);

            error = TableLobby.ChooseStartingSeat(r.SeatIndex);
            if (error != null) return Results.Conflict(error);
            TableGame.Begin(setup);
            return Reply(null);
        }
        finally
        {
            TableLobby.CancelSetup(); // no-op once the game began
        }
    }

    private static IResult Page(IWebHostEnvironment env, string file) =>
        Results.File(Path.Combine(env.WebRootPath, file), "text/html");

    public static IResult QrPng(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return Results.File(new PngByteQRCode(data).GetGraphic(10), "image/png");
    }

    private static IResult Reply(string? error) =>
        error == null ? Results.Ok(TableLobby.Snapshot()) : Results.Conflict(error);

    /// <summary>
    /// Base URL phones should use. The table is often opened on localhost, which a phone can't reach,
    /// so swap in this machine's LAN address. Override with "PhoneBaseUrl" in appsettings.
    /// </summary>
    private static string PhoneBaseUrl(HttpRequest req, IConfiguration cfg)
    {
        if (cfg["PhoneBaseUrl"] is { Length: > 0 } configured) return configured.TrimEnd('/');

        var host = req.Host.Host;
        if (host is "localhost" || IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip))
            host = LanAddress() ?? host;
        return $"{req.Scheme}://{host}{(req.Host.Port is { } port ? $":{port}" : "")}";
    }

    private static string? LanAddress()
    {
        var addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
            .ToList();
        // Prefer home-router ranges over docker/VPN bridges.
        return (addresses.FirstOrDefault(a => a.ToString().StartsWith("192.168."))
                ?? addresses.FirstOrDefault(a => a.ToString().StartsWith("10."))
                ?? addresses.FirstOrDefault())?.ToString();
    }
}
