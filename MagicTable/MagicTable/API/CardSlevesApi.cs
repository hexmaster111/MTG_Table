using MagicTable.Lobby;
using MagicTable.Storage;

namespace MagicTable.API;

/// <summary>Card sleeves (shown instead of the card back), stored at Storage/Sleeves/{SleeveUuid}{ext}.</summary>
public static class CardSlevesApi
{
    public static string Dir(IWebHostEnvironment env) => UploadedImages.Dir(env, "Sleeves");

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/V1/sleeves", (IWebHostEnvironment env) => UploadedImages.List(Dir(env)));
        app.MapPost("/api/V1/sleeves", async (IFormFile file, IWebHostEnvironment env) =>
        {
            var (uuid, error) = await UploadedImages.Save(file, Dir(env));
            if (error == null) TableLobby.LibraryChanged();
            return error == null ? Results.Ok(new { sleeveUuid = uuid }) : Results.BadRequest(error);
        }).DisableAntiforgery();
        app.MapDelete("/api/V1/sleeves/{sleeveUuid:guid}",
            (Guid sleeveUuid, IWebHostEnvironment env) => UploadedImages.Delete(Dir(env), sleeveUuid));
        app.MapGet("/art/V1/sleeve/{sleeveUuid:guid}",
            (Guid sleeveUuid, IWebHostEnvironment env) => UploadedImages.Serve(Dir(env), sleeveUuid));
    }
}
