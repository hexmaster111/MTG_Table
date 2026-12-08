using MagicTable.Lobby;
using MagicTable.Storage;

namespace MagicTable.API;

/// <summary>Player backgrounds (playmats), stored at Storage/PlayFields/{PlayFieldArtUuid}{ext}.</summary>
public static class PlayFieldArtApi
{
    public static string Dir(IWebHostEnvironment env) => UploadedImages.Dir(env, "PlayFields");

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/V1/playfields", (IWebHostEnvironment env) => UploadedImages.List(Dir(env)));
        app.MapPost("/api/V1/playfields", async (IFormFile file, IWebHostEnvironment env) =>
        {
            var (uuid, error) = await UploadedImages.Save(file, Dir(env));
            if (error == null) TableLobby.LibraryChanged();
            return error == null ? Results.Ok(new { playFieldArtUuid = uuid }) : Results.BadRequest(error);
        }).DisableAntiforgery();
        app.MapDelete("/api/V1/playfields/{playFieldArtUuid:guid}",
            (Guid playFieldArtUuid, IWebHostEnvironment env) => UploadedImages.Delete(Dir(env), playFieldArtUuid));
        app.MapGet("/art/V1/playfield/{playFieldArtUuid:guid}",
            (Guid playFieldArtUuid, IWebHostEnvironment env) => UploadedImages.Serve(Dir(env), playFieldArtUuid));
    }
}
