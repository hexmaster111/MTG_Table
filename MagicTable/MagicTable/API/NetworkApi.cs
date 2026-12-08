using System.Text.Json;

namespace MagicTable.API;

public record NetworkInfo(string? Ssid, string? Password);

/// <summary>
/// The Wi-Fi network phones join, shown on the table as a QR code. Set from the table and saved to
/// Storage/network.json; falls back to appsettings Wifi:Ssid / Wifi:Password.
/// </summary>
public static class NetworkApi
{
    private static readonly Lock Gate = new();

    private static string FilePath(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "Storage", "network.json");

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/V1/network", Get);
        app.MapPost("/api/V1/network", (NetworkInfo info, IWebHostEnvironment env) =>
        {
            var ssid = info.Ssid?.Trim();
            if (ssid is { Length: > 32 }) return Results.BadRequest("Network name must be 32 characters or less");
            if (info.Password is { Length: > 63 }) return Results.BadRequest("Password must be 63 characters or less");

            var saved = new NetworkInfo(string.IsNullOrEmpty(ssid) ? null : ssid,
                string.IsNullOrEmpty(info.Password) ? null : info.Password);
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath(env))!);
                File.WriteAllText(FilePath(env), JsonSerializer.Serialize(saved, JsonSerializerOptions.Web));
            }
            return Results.Ok(saved);
        });
        app.MapGet("/api/V1/qr/wifi", (IWebHostEnvironment env, IConfiguration cfg) =>
            Get(env, cfg) is { Ssid: { } ssid, Password: var password }
                ? LobbyApi.QrPng($"WIFI:T:{(password == null ? "nopass" : "WPA")};S:{WifiEscape(ssid)};P:{WifiEscape(password ?? "")};;")
                : Results.NotFound());
    }

    public static NetworkInfo Get(IWebHostEnvironment env, IConfiguration cfg)
    {
        lock (Gate)
        {
            if (File.Exists(FilePath(env)))
                return JsonSerializer.Deserialize<NetworkInfo>(File.ReadAllText(FilePath(env)), JsonSerializerOptions.Web)!;
        }
        return new NetworkInfo(NullIfEmpty(cfg["Wifi:Ssid"]), NullIfEmpty(cfg["Wifi:Password"]));
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    // Wi-Fi QR payloads backslash-escape \ ; , : "
    private static string WifiEscape(string s) =>
        string.Concat(s.Select(c => c is '\\' or ';' or ',' or ':' or '"' ? $"\\{c}" : c.ToString()));
}
