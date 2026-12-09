namespace MagicTable.API;

public static class CardArtApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/art/V1/{frontArtUuid:guid}", GetFrontArt);
        app.MapGet("/art/V1/{backArtUuid:guid}/back", GetBackFaceArt);
        app.MapGet("/art/V1/back/{cardBackUuid:guid}", GetCardBackArt);
        // Smaller jpgs (Scryfall "normal", 488x680) for browsing lots of cards in the deck builder.
        app.MapGet("/art/V1/thumb/{artUuid:guid}", (Guid artUuid, HttpContext ctx, IWebHostEnvironment env) =>
            GetThumb(artUuid, backFace: false, ctx, env));
        app.MapGet("/art/V1/thumb/{artUuid:guid}/back", (Guid artUuid, HttpContext ctx, IWebHostEnvironment env) =>
            GetThumb(artUuid, backFace: true, ctx, env));
    }

    private static async Task<IResult> GetThumb(Guid artUuid, bool backFace, HttpContext ctx, IWebHostEnvironment env)
    {
        var artFile = Path.Combine(env.ContentRootPath, "Storage", "Art", backFace ? "ThumbBackFaces" : "Thumbs", artUuid + ".jpg");
        if (!File.Exists(artFile))
        {
            var valid = backFace ? Dal.IsDoubleFacedArtUuid(artUuid.ToString()) : Dal.IsArtUuidValid(artUuid.ToString());
            if (!valid) return Results.NotFound();
            try
            {
                await ArtDownloader.DownloadCardImageAsync(artUuid.ToString(), "normal", artFile, backFace);
            }
            catch (HttpRequestException ex)
            {
                return Results.Problem(Strings.Get("error.downloadArt", new { error = ex.Message }), statusCode: StatusCodes.Status502BadGateway);
            }
        }

        // A printing's image never changes.
        ctx.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return Results.File(artFile, "image/jpeg");
    }

    private static async Task<IResult> GetFrontArt(Guid frontArtUuid, HttpRequest request, IWebHostEnvironment env)
    {
        var artFile = Path.Combine(env.ContentRootPath, "Storage", "Art", "Fronts", frontArtUuid + ".png");
        if (File.Exists(artFile)) return Results.File(artFile, "image/png");

        if (Dal.IsArtUuidValid(frontArtUuid.ToString()))
            await ArtDownloader.DownloadCardImageAsync(frontArtUuid.ToString(), "png", artFile);
        else return Results.BadRequest(Strings.Get("error.badArtId"));

        return Results.File(artFile, "image/png");
    }

    private static async Task<IResult> GetBackFaceArt(Guid backArtUuid, IWebHostEnvironment env)
    {
        var artFile = Path.Combine(env.ContentRootPath, "Storage", "Art", "BackFaces", backArtUuid + ".png");
        if (File.Exists(artFile)) return Results.File(artFile, "image/png");

        if (Dal.IsDoubleFacedArtUuid(backArtUuid.ToString()))
            await ArtDownloader.DownloadCardImageAsync(backArtUuid.ToString(), "png", artFile, backFace: true);
        else return Results.BadRequest(Strings.Get("error.badBackFaceId"));

        return Results.File(artFile, "image/png");
    }

    private static async Task<IResult> GetCardBackArt(Guid cardBackUuid, IWebHostEnvironment env)
    {
        var artFile = Path.Combine(env.ContentRootPath, "Storage", "Art", "Backs", cardBackUuid + ".png");

        if (File.Exists(artFile)) return Results.File(artFile, "image/png");

        if (Dal.IsCardBackUuidValid(cardBackUuid.ToString()))
            await ArtDownloader.DownloadCardBackAsync(cardBackUuid.ToString(), artFile);
        else return Results.BadRequest(Strings.Get("error.badCardBackId"));

        return Results.File(artFile, "image/png");
    }
}