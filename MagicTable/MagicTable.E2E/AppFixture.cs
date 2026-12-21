using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace MagicTable.E2E;

/// <summary>Every browser test shares one app and one browser: the lobby and the game are static, so they run one
/// at a time (one collection).</summary>
[CollectionDefinition("app")]
public class AppCollection : ICollectionFixture<AppFixture>;

/// <summary>
/// The real app (Program.Main, real Storage and card database) on Kestrel at a free port, a headless Chromium to
/// look at it, and a small deck pasted in for the players (deleted again at the end). <see cref="NewGame"/> sets up a
/// fresh two-player game through the same API the pages use.
/// </summary>
public sealed class AppFixture : IAsyncLifetime
{
    /// <summary>Lands, so an opening hand has one to play, and a creature.</summary>
    private const string DeckText = "# E2E test deck\n50 Swamp\n10 Grizzly Bears";

    /// <summary>Screenshots of every test (bin/.../screenshots), for a look after a run; nothing compares them.</summary>
    public static readonly string ScreenshotDir = Path.Combine(AppContext.BaseDirectory, "screenshots");

    private WebApplicationFactory<MagicTable.Program> _factory = null!;
    private IPlaywright _playwright = null!;
    private string? _deckUuid;

    public string Url { get; private set; } = "";
    public HttpClient Http { get; private set; } = null!;
    public IBrowser Browser { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        // Downloads Chromium the first time (into ~/.cache/ms-playwright); a quick check after that.
        if (Microsoft.Playwright.Program.Main(["install", "chromium"]) is var exit and not 0)
            throw new InvalidOperationException($"playwright install chromium failed ({exit})");

        _factory = new WebApplicationFactory<MagicTable.Program>();
        _factory.UseKestrel(0);
        _factory.StartServer();
        Url = _factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        Http = new HttpClient { BaseAddress = new Uri(Url) };

        var deck = await Post("api/V1/decks/text", new { name = "E2E test deck", text = DeckText });
        _deckUuid = deck.GetProperty("deckUuid").GetString();

        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync();
        Directory.CreateDirectory(ScreenshotDir);
    }

    public async Task DisposeAsync()
    {
        try
        {
            await Http.PostAsync("api/V1/lobby/new-game", null);
            foreach (var seat in new[] { 1, 2, 3 }) await Http.PostAsync($"api/V1/seat/{seat}/leave", null);
            if (_deckUuid != null) await Http.DeleteAsync($"api/V1/decks/{_deckUuid}");
        }
        finally
        {
            await Browser.CloseAsync();
            _playwright.Dispose();
            Http.Dispose();
            await _factory.DisposeAsync();
        }
    }

    // ---- API ----

    public async Task<JsonElement> Post(string path, object? body = null)
    {
        var res = await Http.PostAsJsonAsync(path, body ?? new { });
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"POST {path}: {(int)res.StatusCode} {text}");
        return text == "" ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    public async Task<JsonElement> Get(string path) =>
        JsonDocument.Parse(await Http.GetStringAsync(path)).RootElement.Clone();

    public Task<JsonElement> Game() => Get("api/V1/game");

    public Task Act(int seat, object action) => Post($"api/V1/game/seat/{seat}/action", action);

    /// <summary>Wait (up to 5s) for the game to reach a state, e.g. after a click.</summary>
    public async Task<JsonElement> WaitForGame(Func<JsonElement, bool> until, string what)
    {
        var g = await Game();
        for (var i = 0; i < 50 && !until(g); i++)
        {
            await Task.Delay(100);
            g = await Game();
        }
        Assert.True(until(g), $"game never got to: {what} (turn {g.GetProperty("turn")}, phase {g.GetProperty("turnPhase")})");
        return g;
    }

    private static readonly string[] Names = ["Alice", "Bob", "Carol"];

    /// <summary>A new Standard game: Alice (seat 1) and Bob (seat 2), and Carol (seat 3) for three, Alice starting,
    /// all with an opening hand.</summary>
    public async Task NewGame(int players = 2)
    {
        var seats = Enumerable.Range(1, players).ToArray();
        await Post("api/V1/lobby/new-game");
        // A seat left over from a bigger game would be waited on.
        foreach (var seat in new[] { 1, 2, 3 }.Except(seats)) await Http.PostAsync($"api/V1/seat/{seat}/leave", null);
        await Post("api/V1/lobby/config", new { format = "Standard", startingLife = 20, gameMinutes = 0, seatCount = players });
        foreach (var (seat, name) in seats.Select(s => (s, Names[s - 1])))
        {
            await Post($"api/V1/seat/{seat}/join", new { name });
            await Post($"api/V1/seat/{seat}/deck", new { deckUuid = _deckUuid });
            await Post($"api/V1/seat/{seat}/ready", new { ready = true });
        }
        await Post("api/V1/lobby/start");
        // The table's "who starts?" spin takes a few seconds.
        for (var i = 0; i < 100 && (await Get("api/V1/lobby")).GetProperty("phase").GetString() != "WhoStarts"; i++)
            await Task.Delay(100);
        await Post("api/V1/lobby/who-starts", new { seatIndex = 1 });
        foreach (var seat in seats) await Act(seat, new { kind = "mulligan", count = 7 });
    }

    // ---- Pages ----

    public const int PhoneWidth = 390, PhoneHeight = 844;

    /// <summary>Open the table (<c>/table</c>) or a phone (<c>/seat/N</c>) once the game shows on it.
    /// <paramref name="layout"/>: the phone's layout, "classic" (one long page) or "guided" (tabs, next step, quick
    /// actions). A new phone starts guided; the tests that don't ask use classic, where every section is on one page.</summary>
    public async Task<Screen> Open(string path, int width = 1920, int height = 1080, bool phone = false, string layout = "classic")
    {
        var context = await Browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = width, Height = height },
            IsMobile = phone, HasTouch = phone, DeviceScaleFactor = phone ? 2 : 1,
        });
        await context.AddInitScriptAsync($"localStorage.getItem('phoneLayout') || localStorage.setItem('phoneLayout', '{layout}')");
        var page = await context.NewPageAsync();
        var screen = new Screen(page);
        page.PageError += (_, e) => screen.Errors.Add($"{path}: {e}");
        page.Console += (_, m) => { if (m.Type == "error") screen.Errors.Add($"{path}: {m.Text}"); };
        await page.GotoAsync(Url.TrimEnd('/') + path);
        await page.Locator(".phases").First.WaitForAsync();
        return screen;
    }
}

/// <summary>An open page and what went wrong on it (script errors, console errors).</summary>
public sealed record Screen(IPage Page)
{
    public List<string> Errors { get; } = [];

    public Task Shot(string name) =>
        Page.ScreenshotAsync(new() { Path = Path.Combine(AppFixture.ScreenshotDir, name + ".png") });
}
