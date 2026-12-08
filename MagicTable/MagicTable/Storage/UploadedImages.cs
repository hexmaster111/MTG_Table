using MagicTable.Lobby;

namespace MagicTable.Storage;

/// <summary>User-uploaded images kept as Storage/{folder}/{uuid}{ext}.</summary>
public static class UploadedImages
{
    private const long MaxBytes = 20 * 1024 * 1024;

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".webp"] = "image/webp",
    };

    public static string Dir(IWebHostEnvironment env, string folder) =>
        Path.Combine(env.ContentRootPath, "Storage", folder);

    public static async Task<(string? uuid, string? error)> Save(IFormFile file, string dir)
    {
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!ContentTypes.ContainsKey(ext)) return (null, "Upload a png, jpg or webp image");
        if (file.Length is 0 or > MaxBytes) return (null, "Image must be under 20 MB");

        var uuid = Guid.NewGuid().ToString();
        Directory.CreateDirectory(dir);
        await using var stream = File.Create(Path.Combine(dir, uuid + ext));
        await file.CopyToAsync(stream);
        return (uuid, null);
    }

    public static string[] List(string dir) =>
        !Directory.Exists(dir)
            ? []
            : Directory.GetFiles(dir)
                .Where(f => ContentTypes.ContainsKey(Path.GetExtension(f)))
                .OrderBy(File.GetCreationTimeUtc)
                .Select(f => Path.GetFileNameWithoutExtension(f))
                .ToArray();

    public static string? Find(string dir, string? uuid)
    {
        if (!Guid.TryParse(uuid, out var g) || !Directory.Exists(dir)) return null;
        return Directory.GetFiles(dir, g + ".*").FirstOrDefault(f => ContentTypes.ContainsKey(Path.GetExtension(f)));
    }

    /// <summary>Delete an uploaded image unless a seat is using it.</summary>
    public static IResult Delete(string dir, Guid uuid)
    {
        if (Find(dir, uuid.ToString()) is not { } path) return Results.NotFound("Already deleted");
        if (TableLobby.UsedBy(uuid.ToString()) is { } who) return Results.Conflict($"{who} is using it");
        File.Delete(path);
        TableLobby.LibraryChanged();
        return Results.Ok();
    }

    public static IResult Serve(string dir, Guid uuid) =>
        Find(dir, uuid.ToString()) is { } path
            ? Results.File(path, ContentTypes[Path.GetExtension(path)])
            : Results.NotFound();
}
