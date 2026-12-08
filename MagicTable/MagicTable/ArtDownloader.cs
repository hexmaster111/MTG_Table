using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;

namespace MagicTable;

public class ArtDownloader
{
    private static readonly HttpClient Client = new HttpClient();
    private static readonly Logger Log = new("ArtDownloader");

    private static readonly TimeSpan MinRequestInterval = TimeSpan.FromMilliseconds(250); // Scryfall asks for <10 req/s; stay well under it.
    private static readonly SemaphoreSlim RateGate = new(1, 1);
    private static DateTime _nextRequestAllowedUtc = DateTime.MinValue;

    private const int MaxRetries = 3;
    
    private static readonly ConcurrentDictionary<string, Lazy<Task>> InFlight = new();

    static ArtDownloader()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("MyMTGDownloader/1.0");
        Client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
    }

    public static Task DownloadCardImageAsync(string artUuid, string version, string outputPath, bool backFace = false) =>
        DownloadAsync($"https://api.scryfall.com/cards/{artUuid}?format=image&version={version}" + (backFace ? "&face=back" : ""), outputPath,
            () => $"{Dal.GetNameOfArtUuid(artUuid) ?? artUuid}{(backFace ? " (back face)" : "")} [{version}]");

    // Card backs live on a separate CDN, keyed by scryfallCardBackId: backs.scryfall.io/{version}/{c0}/{c1}/{id}.{ext}
    public static Task DownloadCardBackAsync(string cardBackUuid, string outputPath) =>
        DownloadAsync($"https://backs.scryfall.io/png/{cardBackUuid[0]}/{cardBackUuid[1]}/{cardBackUuid}.png", outputPath,
            () => $"card back {cardBackUuid}");

    /// <param name="describe">What is being downloaded, for the log; only called when it really is downloaded (not cached).</param>
    private static async Task DownloadAsync(string url, string outputPath, Func<string> describe)
    {
        var download = InFlight.GetOrAdd(outputPath,
            _ => new Lazy<Task>(() => DownloadCoreAsync(url, outputPath, describe)));
        try
        {
            await download.Value;
        }
        finally
        {
            InFlight.TryRemove(new KeyValuePair<string, Lazy<Task>>(outputPath, download));
        }
    }

    private static async Task DownloadCoreAsync(string url, string outputPath, Func<string> describe)
    {
        if (File.Exists(outputPath)) return; // cached: served without a word

        var what = describe();
        var total = Stopwatch.StartNew();
        Log.Write(LogLevel.Information, $"Downloading {what} from {url} ({InFlight.Count} in flight)");
        try
        {
            await DownloadAttemptsAsync(url, outputPath, what, total);
        }
        catch (Exception ex)
        {
            Log.Write(LogLevel.Error, $"Failed to download {what} from {url} after {total.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}");
            throw;
        }
    }

    private static async Task DownloadAttemptsAsync(string url, string outputPath, string what, Stopwatch total)
    {
        for (int attempt = 0; ; attempt++)
        {
            var queued = Stopwatch.StartNew();
            await WaitForRateLimitAsync();
            if (queued.ElapsedMilliseconds > 1000)
                Log.Write(LogLevel.Information, $"Waited {queued.ElapsedMilliseconds} ms for the rate limit before {what}");

            var request = Stopwatch.StartNew();
            using HttpResponseMessage response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);

            // 429 = rate limited; 403 = Scryfall/Cloudflare temporarily blocking us for request volume.
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden && attempt < MaxRetries)
            {
                var retryAfter = response.Headers.RetryAfter;
                var delay = retryAfter?.Delta
                            ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : (TimeSpan?)null)
                            ?? TimeSpan.FromSeconds(5 << attempt); // 5s, 10s, 20s
                if (delay < TimeSpan.Zero) delay = TimeSpan.FromSeconds(1);
                Log.Write(LogLevel.Warning, $"{(int)response.StatusCode} from Scryfall for {url}, backing off {delay.TotalSeconds}s");
                await PushBackRateLimitAsync(delay);
                continue;
            }

            if (!response.IsSuccessStatusCode)
                Log.Write(LogLevel.Warning, $"{(int)response.StatusCode} {response.ReasonPhrase} from {response.RequestMessage?.RequestUri?.Host} for {what} (attempt {attempt + 1})");
            response.EnsureSuccessStatusCode();

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

            // Write to a temp file then move, so a partial download is never served.
            var tempPath = outputPath + ".tmp";
            await using (var contentStream = await response.Content.ReadAsStreamAsync())
            await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
            {
                await contentStream.CopyToAsync(fileStream);
            }

            File.Move(tempPath, outputPath, overwrite: true);
            var bytes = new FileInfo(outputPath).Length;
            Log.Write(LogLevel.Information, $"Downloaded {what}: {bytes / 1024.0:0.#} KiB, {response.Content.Headers.ContentType?.MediaType ?? "?"}"
                + $" in {request.ElapsedMilliseconds} ms ({total.ElapsedMilliseconds} ms total{(attempt > 0 ? $", {attempt + 1} attempts" : "")}) -> {outputPath}");
            return;
        }
    }

    private static async Task WaitForRateLimitAsync()
    {
        await RateGate.WaitAsync();
        try
        {
            var wait = _nextRequestAllowedUtc - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            _nextRequestAllowedUtc = DateTime.UtcNow + MinRequestInterval;
        }
        finally
        {
            RateGate.Release();
        }
    }

    private static async Task PushBackRateLimitAsync(TimeSpan delay)
    {
        await RateGate.WaitAsync();
        try
        {
            var until = DateTime.UtcNow + delay;
            if (until > _nextRequestAllowedUtc) _nextRequestAllowedUtc = until;
        }
        finally
        {
            RateGate.Release();
        }
    }
}
