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
}
