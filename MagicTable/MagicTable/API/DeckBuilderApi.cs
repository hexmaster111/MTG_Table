using System.Text.Json;
using MagicTable.Cards;
using MagicTable.Lobby;

namespace MagicTable.API;

public record DeckCardRequest(string? Name, int Count, string? ArtUuid);
public record SaveDeckRequest(string? Name, DeckCardRequest[]? Cards);

/// <param name="Card">Null when the deck names a card the catalog doesn't know.</param>
public record DeckCard(string Name, int Count, string? ArtUuid, CardSummary? Card);
public record DeckContents(string DeckUuid, string Name, DeckCard[] Cards);

/// <summary>Card search for the deck builder, and reading/writing a saved deck's main zone.</summary>
public static class DeckBuilderApi
{
    public const int MaxCopies = 250, MaxCards = 1000, MaxNameLength = 60;

    public static void Map(WebApplication app)
    {
        CardCatalog.Warm();

        app.MapGet("/api/V1/cards/search", (string? q, string? colors, string? types, int? offset, int? limit) =>
            CardCatalog.Search(q, colors, types, offset ?? 0, limit ?? 40));
        app.MapGet("/api/V1/cards/printings", (string? name) => CardCatalog.Printings(name));

        app.MapGet("/api/V1/decks/{deckUuid:guid}", GetDeck);
        app.MapPost("/api/V1/decks/new", (SaveDeckRequest r, IWebHostEnvironment env) => SaveDeck(env, null, r));
        app.MapPut("/api/V1/decks/{deckUuid:guid}", (Guid deckUuid, SaveDeckRequest r, IWebHostEnvironment env) =>
            SaveDeck(env, deckUuid, r));
    }

    private static async Task<IResult> GetDeck(Guid deckUuid, IWebHostEnvironment env)
    {
        if (DeckPickerApi.FindDeck(env, deckUuid.ToString()) is not { } info) return Results.NotFound(Strings.Get("error.unknownDeck"));

        var (_, main) = CodFile.Read(DeckPickerApi.CodPath(env, info.DeckUuid));
        var cards = new List<DeckCard>();
        foreach (var c in main)
        {
            var card = await CardCatalog.Find(c.Name);
            cards.Add(new DeckCard(card?.Name ?? c.Name, c.Count, await ArtFor(card, c.ArtUuid) ?? c.ArtUuid, card));
        }

        return Results.Ok(new DeckContents(info.DeckUuid, info.Name, cards.ToArray()));
    }

    /// <summary><paramref name="artUuid"/> if it is a printing of <paramref name="card"/>, else the card's default art.</summary>
    private static async Task<string?> ArtFor(CardSummary? card, string? artUuid)
    {
        if (card == null) return null;
        if (artUuid != null && (await CardCatalog.Printings(card.Name)).Any(p => p.ArtUuid == artUuid)) return artUuid;
        return card.ArtUuid;
    }

    private static async Task<IResult> SaveDeck(IWebHostEnvironment env, Guid? deckUuid, SaveDeckRequest r)
    {
        var name = r.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
            return Results.BadRequest(Strings.Get("error.deckName", new { max = MaxNameLength }));

        var main = new List<CodCard>();
        foreach (var c in r.Cards ?? [])
        {
            if (await CardCatalog.Find(c.Name) is not { } card) return Results.BadRequest(Strings.Get("error.unknownCardNamed", new { name = c.Name }));
            if (c.Count is < 1 or > MaxCopies) return Results.BadRequest(Strings.Get("error.copies", new { card = card.Name, max = MaxCopies }));
            main.Add(new CodCard(card.Name, c.Count, await ArtFor(card, c.ArtUuid)));
        }

        if (main.Count == 0) return Results.BadRequest(Strings.Get("error.addCards"));
        if (main.Sum(c => c.Count) > MaxCards) return Results.BadRequest(Strings.Get("error.deckLimit", new { max = MaxCards }));

        if (deckUuid != null && DeckPickerApi.FindDeck(env, deckUuid.ToString()) == null)
            return Results.NotFound(Strings.Get("error.unknownDeck"));

        var id = (deckUuid ?? Guid.NewGuid()).ToString();
        var codPath = DeckPickerApi.CodPath(env, id);
        Directory.CreateDirectory(Path.GetDirectoryName(codPath)!);

        // Write next to the real file and only replace it once the game can load the result.
        var tempPath = codPath + ".saving";
        try
        {
            if (File.Exists(codPath)) File.Copy(codPath, tempPath, overwrite: true);
            CodFile.Write(tempPath, name, main);

            var (cards, error) = await Task.Run(() => CodFileImporter.ImportCodFile(tempPath));
            if (cards == null) throw new Exception(error);

            File.Move(tempPath, codPath, overwrite: true);
            var info = new DeckInfo(id, name, cards.Length);
            await File.WriteAllTextAsync(DeckPickerApi.InfoPath(env, id), JsonSerializer.Serialize(info, JsonSerializerOptions.Web));
            TableLobby.DeckSaved(info.DeckUuid, info.Name);
            return Results.Ok(info);
        }
        catch (Exception ex)
        {
            return Results.BadRequest(Strings.Get("error.saveDeck", new { error = ex.Message }));
        }
        finally
        {
            File.Delete(tempPath);
        }
    }
}
