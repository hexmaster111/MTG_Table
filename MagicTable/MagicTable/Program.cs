using MagicTable.Game;
using MagicTable.API;

namespace MagicTable;

// UUID naming convention used throughout the project:
//   CardUuid         - MTGJson cards.uuid (identifies a card/face in AllPrintings)
//   BackFaceCardUuid - MTGJson cards.uuid of a double-faced card's back face
//   ArtUuid          - Scryfall scryfallId (identifies a printing's image; served at /art/V1/{ArtUuid}[/back])
//   CardBackUuid     - Scryfall scryfallCardBackId (the card-back design; served at /art/V1/back/{CardBackUuid})
//   See readme.md "Conventions" for the full list (SeatIndex, DeckUuid, PlayFieldArtUuid, SleeveUuid, ...).
public readonly record struct MtgCardId(
    string Name, // MTGJson name
    string CardUuid, // MTGJson cards.uuid
    string ArtUuid, // Scryfall scryfallId
    string? CardBackUuid, // Scryfall scryfallCardBackId; null for double-faced cards
    string? BackFaceCardUuid = null, // MTGJson cards.uuid of the back face for double-faced cards; its art is ArtUuid's back face
    string Layout = "normal" // MTGJson layout, e.g. "split", "aftermath", "transform"
)
{
    public bool IsDoubleFaced => BackFaceCardUuid != null;

    // Split-style cards have several halves printed sideways on one face (Fire // Ice, Rooms, Commit // Memory).
    // CardUuid is the first half; the others are in MTGJson's otherFaceIds.
    public bool IsSplit => Layout is "split" or "aftermath";
}


public partial class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Add services to the container.
        // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
        builder.Services.AddOpenApi();
        // Game actions are {"kind": "draw", ...}; let "kind" come anywhere in the object.
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.AllowOutOfOrderMetadataProperties = true);

        var app = builder.Build();
        Strings.Load(app.Environment.ContentRootPath);
        TableRecords.Use(Path.Combine(app.Environment.ContentRootPath, "Storage", "records.json"));

        // Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
        }

        // app.UseHttpsRedirection();

        // Pages, scripts and API answers change as the app is worked on; make browsers (phones especially) check
        // for a newer copy every time instead of mixing old and new scripts. Card art sets its own caching.
        app.Use((ctx, next) =>
        {
            if (!ctx.Request.Path.StartsWithSegments("/art")) ctx.Response.Headers.CacheControl = "no-cache";
            return next();
        });
        app.UseStaticFiles();

        // Every piece of text the pages show (Strings.jsonc).
        app.MapGet("/api/V1/strings", () => Strings.All);

        LobbyApi.Map(app);
        NetworkApi.Map(app);
        CardArtApi.Map(app);
        DeckPickerApi.Map(app);
        DeckBuilderApi.Map(app);
        PlayFieldArtApi.Map(app);
        CardSlevesApi.Map(app);
        GameApi.Map(app);

        app.Run();
    }
}
