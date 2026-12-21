using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>The table's game stats screen (Game/GameStats.cs, table.js renderStats): from the Stats button, and by
/// itself when one player is left.</summary>
[Collection("app")]
public class GameStatsTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame();

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    [Fact]
    public async Task StatsButton_ShowsEveryonesNumbers()
    {
        await app.Act(1, new { kind = "draw", count = 1 });
        var table = await app.Open("/table");
        _screens.Add(table);
        await table.Page.Locator("#stats-open").ClickAsync();
        await Expect(table.Page.Locator("#stats")).ToBeVisibleAsync();
        await Expect(table.Page.Locator("#stats-title")).ToHaveTextAsync("Game stats");
        await Expect(table.Page.Locator(".stats-grid thead th")).ToHaveCountAsync(3); // label column + Alice + Bob
        await Expect(table.Page.Locator(".award")).Not.ToHaveCountAsync(0); // Alice drew a card
        await table.Shot("stats-tv");
        await table.Page.Locator("#stats-close").ClickAsync();
        await Expect(table.Page.Locator("#stats")).ToBeHiddenAsync();
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1024, 768)]
    public async Task GameOver_OpensByItselfWithTheWinner(int width, int height)
    {
        var table = await app.Open("/table", width, height);
        _screens.Add(table);
        await app.Act(2, new { kind = "lose" });
        await Expect(table.Page.Locator("#stats")).ToBeVisibleAsync();
        await Expect(table.Page.Locator("#stats-title")).ToHaveTextAsync("Game over");
        await Expect(table.Page.Locator(".award.winner")).ToContainTextAsync("Alice");
        await table.Shot($"stats-over-{width}x{height}");
    }

    [Fact]
    public async Task Phone_StatsButton_ShowsEveryonesNumbers()
    {
        await app.Act(1, new { kind = "draw", count = 1 });
        var phone = await app.Open("/seat/1", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true);
        _screens.Add(phone);
        var page = phone.Page;
        await page.Locator("#stats-open").ClickAsync();
        var sheet = page.Locator("#stats-sheet");
        await Expect(sheet).ToBeVisibleAsync();
        await Expect(sheet.Locator("h2")).ToContainTextAsync("Game stats");
        await Expect(sheet.Locator(".stats-grid thead th")).ToHaveCountAsync(3);
        await Expect(sheet.Locator(".stats-grid thead th.mine")).ToContainTextAsync("Alice");
        await Expect(sheet.Locator("[data-new-game]")).ToHaveCountAsync(0); // not over yet
        // Nothing sticks out sideways but the numbers, which scroll in their own box.
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"));
        await phone.Shot("stats-phone");
        await sheet.Locator(".sheet-bar [data-close]").ClickAsync();
        await Expect(sheet).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Phone_GameOver_OpensStats_NewGameFromThere_AndLooksBackFromTheLobby()
    {
        var phone = await app.Open("/seat/1", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true);
        _screens.Add(phone);
        var page = phone.Page;
        page.Dialog += (_, d) => d.AcceptAsync();
        await app.Act(2, new { kind = "lose" });
        var sheet = page.Locator("#stats-sheet");
        await Expect(sheet).ToBeVisibleAsync();
        await Expect(sheet.Locator("h2")).ToContainTextAsync("Game over");
        await Expect(sheet.Locator(".award.winner")).ToContainTextAsync("Alice");
        await phone.Shot("stats-phone-over");

        // New Game from the phone: back to the lobby, everyone still sitting.
        await sheet.Locator("[data-new-game]").ClickAsync();
        await Expect(sheet).ToBeHiddenAsync();
        await Expect(page.Locator("#setup")).ToBeVisibleAsync();

        // The game that just ended is still there to look at.
        await page.Locator("#last-stats").ClickAsync();
        await Expect(sheet.Locator("h2")).ToContainTextAsync("Last game");
        await Expect(sheet.Locator(".award.winner")).ToContainTextAsync("Alice");
        await sheet.Locator(".sheet-bar [data-close]").ClickAsync();

        // Ready up from the phone and start without touching the table.
        await Expect(page.Locator("#start-game")).ToBeHiddenAsync();
        await app.Post("api/V1/seat/2/ready", new { ready = true });
        await page.Locator("#ready").ClickAsync();
        await Expect(page.Locator("#start-game")).ToBeVisibleAsync();
        await page.Locator("#start-game").ClickAsync();
        string? phase = null;
        for (var i = 0; i < 50 && (phase = (await app.Get("api/V1/lobby")).GetProperty("phase").GetString()) == "Lobby"; i++)
            await Task.Delay(100);
        Assert.NotEqual("Lobby", phase);
    }
}
