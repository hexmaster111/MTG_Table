using System.Text.Json;
using MagicTable.Cards;
using MagicTable.Lobby;

namespace MagicTable.API;

public record DeckInfo(string DeckUuid, string Name, int CardCount);
public record PasteDeckRequest(string? Name, string? Text);

/// <summary>Saved decks: Storage/Decks/{DeckUuid}.cod (uploaded .dec lists are converted) plus a {DeckUuid}.json DeckInfo sidecar.</summary>
public static class DeckPickerApi
{
    private static string Dir(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "Storage", "Decks");
    public static string CodPath(IWebHostEnvironment env, string deckUuid) => Path.Combine(Dir(env), deckUuid + ".cod");
    public static string InfoPath(IWebHostEnvironment env, string deckUuid) => Path.Combine(Dir(env), deckUuid + ".json");

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/V1/decks", ListDecks);
        app.MapPost("/api/V1/decks", UploadDeck).DisableAntiforgery();
        app.MapPost("/api/V1/decks/text", PasteDeck);
        app.MapDelete("/api/V1/decks/{deckUuid:guid}", DeleteDeck);
    }

    public static DeckInfo[] ListDecks(IWebHostEnvironment env) =>
        !Directory.Exists(Dir(env))
            ? []
            : Directory.GetFiles(Dir(env), "*.json")
                .Select(f => JsonSerializer.Deserialize<DeckInfo>(File.ReadAllText(f), JsonSerializerOptions.Web)!)
                .OrderBy(d => d.Name)
                .ToArray();

    public static DeckInfo? FindDeck(IWebHostEnvironment env, string? deckUuid)
    {
        if (!Guid.TryParse(deckUuid, out var g)) return null;
        var path = InfoPath(env, g.ToString());
        return File.Exists(path) ? JsonSerializer.Deserialize<DeckInfo>(File.ReadAllText(path), JsonSerializerOptions.Web) : null;
    }

    /// <summary>Delete a saved deck unless a seat has it picked (or is playing it).</summary>
    private static IResult DeleteDeck(Guid deckUuid, IWebHostEnvironment env)
    {
        var id = deckUuid.ToString();
        if (!File.Exists(InfoPath(env, id))) return Results.NotFound(Strings.Get("error.alreadyDeleted"));
        if (TableLobby.UsedBy(id) is { } who) return Results.Conflict(Strings.Get("error.deckInUse", new { name = who }));
        File.Delete(InfoPath(env, id)); // first, so a half-deleted deck no longer lists
        File.Delete(CodPath(env, id));
        TableLobby.LibraryChanged();
        return Results.Ok();
    }

    /// <summary>A deck list pasted from another app (see <see cref="DecFile"/> for the formats read).</summary>
    private static async Task<IResult> PasteDeck(PasteDeckRequest r, IWebHostEnvironment env)
    {
        if (string.IsNullOrWhiteSpace(r.Text)) return Results.BadRequest(Strings.Get("error.pasteFirst"));
        if (r.Text.Length > 200_000) return Results.BadRequest(Strings.Get("error.pasteTooLong"));
        var name = r.Name?.Trim() is { Length: > 0 } n ? n : null;
        if (name?.Length > DeckBuilderApi.MaxNameLength)
            return Results.BadRequest(Strings.Get("error.deckName", new { max = DeckBuilderApi.MaxNameLength }));
        return await ImportText(env, r.Text, name, Strings.Get("deck.pastedName"));
    }

    private static async Task<IResult> UploadDeck(IFormFile file, IWebHostEnvironment env)
    {
        var isCod = file.FileName.EndsWith(".cod", StringComparison.OrdinalIgnoreCase);
        var isText = file.FileName.EndsWith(".dec", StringComparison.OrdinalIgnoreCase) ||
                     file.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
                     file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
        if (!isCod && !isText)
            return Results.BadRequest(Strings.Get("error.deckFileType"));

        var fileName = Path.GetFileNameWithoutExtension(file.FileName);
        if (isText)
        {
            using var reader = new StreamReader(file.OpenReadStream());
            return await ImportText(env, await reader.ReadToEndAsync(), null, fileName);
        }

        var deckUuid = Guid.NewGuid().ToString();
        Directory.CreateDirectory(Dir(env));
        var codPath = CodPath(env, deckUuid);
        try
        {
            await using (var stream = File.Create(codPath)) await file.CopyToAsync(stream);
            return await Finish(env, deckUuid, fileName);
        }
        catch (Exception ex)
        {
            File.Delete(codPath);
            return Results.BadRequest(Strings.Get("error.importDeck", new { error = ex.Message }));
        }
    }

    /// <summary>Text deck lists are stored as .cod like every other deck, so games and the deck builder need no other format.</summary>
    /// <param name="name">Overrides the name in the list.</param>
    /// <param name="fallbackName">Used when neither gives one.</param>
    private static async Task<IResult> ImportText(IWebHostEnvironment env, string text, string? name, string fallbackName)
    {
        var deckUuid = Guid.NewGuid().ToString();
        var codPath = CodPath(env, deckUuid);
        try
        {
            await CardCatalog.Find(""); // load the catalog, so the lookups below finish synchronously
            var (listName, main, side) = DecFile.Parse(text, n => FindCard(n).GetAwaiter().GetResult() != null);
            if (main.Length == 0) return Results.BadRequest(Strings.Get("error.noCardsInList"));

            // Use the catalog's spelling; name every unknown card at once rather than failing on the first.
            var unknown = new List<string>();
            async Task<CodCard[]> Canonical(CodCard[] cards)
            {
                var res = new List<CodCard>();
                foreach (var c in cards)
                {
                    if (await FindCard(c.Name) is { } card) res.Add(c with { Name = card.Name });
                    else unknown.Add(c.Name);
                }
                return res.ToArray();
            }
            main = await Canonical(main);
            side = await Canonical(side);
            if (unknown.Count > 0)
                return Results.BadRequest(Strings.Plural("error.unknownCards", unknown.Distinct().Count(),
                    new { names = string.Join(Strings.Get("list.comma"), unknown.Distinct()) }));
            if (main.Sum(c => c.Count) > DeckBuilderApi.MaxCards)
                return Results.BadRequest(Strings.Get("error.deckLimit", new { max = DeckBuilderApi.MaxCards }));

            var deckName = name ?? listName ?? fallbackName;
            if (deckName.Length > DeckBuilderApi.MaxNameLength) deckName = deckName[..DeckBuilderApi.MaxNameLength].Trim();

            Directory.CreateDirectory(Dir(env));
            CodFile.Write(codPath, deckName, main, side);
            return await Finish(env, deckUuid, deckName);
        }
        catch (Exception ex)
        {
            File.Delete(codPath); // no-op when it was never written
            return Results.BadRequest(Strings.Get("error.importDeck", new { error = ex.Message }));
        }
    }

    /// <summary>"Fire/Ice" and "Fire // Ice" both find the split card.</summary>
    private static async Task<CardSummary?> FindCard(string name) =>
        await CardCatalog.Find(name) ??
        (name.Contains('/') && !name.Contains("//")
            ? await CardCatalog.Find(string.Join(" // ", name.Split('/').Select(p => p.Trim())))
            : null);

    /// <summary>Checks the game can load the written .cod, then lists it.</summary>
    private static async Task<IResult> Finish(IWebHostEnvironment env, string deckUuid, string deckName)
    {
        // The sideboard is loaded too, so a card the game can't find shows up now rather than at game start.
        var (cards, _, error) = await Task.Run(() => CodFileImporter.ImportCodFileWithSideboard(CodPath(env, deckUuid)));
        if (cards == null) throw new Exception(error);

        var info = new DeckInfo(deckUuid, deckName, cards.Length);
        await File.WriteAllTextAsync(InfoPath(env, deckUuid), JsonSerializer.Serialize(info, JsonSerializerOptions.Web));
        TableLobby.LibraryChanged();
        return Results.Ok(info);
    }
}
