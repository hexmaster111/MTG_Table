using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>Couch mode (/couch, table.js couch): a TV watched from the couch while everyone plays on their phones.
/// Upright, the tabs a scoreboard, always following the turn: the active player's area, the whole table in combat.</summary>
[Collection("app")]
public class CouchModeTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame(3);

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    private static async Task<string[]> VisibleSeats(IPage page) => await page.EvaluateAsync<string[]>(
        "() => [...document.querySelectorAll('.seat')].filter(e => e.offsetParent).map(e => e.dataset.seat)");

    private static async Task ShowsSeats(IPage page, params string[] seats)
    {
        for (var i = 0; i < 50 && !(await VisibleSeats(page)).SequenceEqual(seats); i++) await Task.Delay(100);
        Assert.Equal(seats, await VisibleSeats(page));
    }

    [Fact]
    public async Task Couch_FollowsTheTurn_AndShowsTheWholeTableInCombat()
    {
        var couch = await app.Open("/couch");
        _screens.Add(couch);
        var page = couch.Page;
        await Expect(page.Locator("html.couch.viewer")).ToHaveCountAsync(1);
        // A scoreboard of tabs (three players and the whole table), no Follow toggle: it always follows.
        await Expect(page.Locator("#seat-tabs button")).ToHaveCountAsync(4);
        await Expect(page.Locator("#seat-tabs [data-follow]")).ToHaveCountAsync(0);
        // The buttons only a hand on the screen would use are left to the phones.
        foreach (var id in new[] { "#next-turn", "#undo", "#redo", "#stats-open" })
            await Expect(page.Locator(id)).ToBeHiddenAsync();
        await Expect(page.Locator("#turn")).ToBeVisibleAsync();
        Assert.Equal("none", await page.Locator("#head-inner").EvaluateAsync<string>("e => getComputedStyle(e).transform"));
        // Bigger than a tablet, to read from across the room.
        Assert.True(await page.EvaluateAsync<double>("() => parseFloat(getComputedStyle(document.documentElement).fontSize)") > 14);

        // Alice's turn: her area.
        await ShowsSeats(page, "1");
        await couch.Shot("couch-turn");

        // Her phone opens the Attack sheet: the whole table.
        var phone = await app.Open("/seat/1", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true);
        _screens.Add(phone);
        await phone.Page.Locator("#attack-open").ClickAsync();
        await ShowsSeats(page, "1", "2", "3");
        Assert.Equal("none", await page.Locator("#top").EvaluateAsync<string>("e => getComputedStyle(e).transform"));
        await couch.Shot("couch-combat");

        // Still the whole table through combat, after the sheet closes.
        await app.Act(1, new { kind = "phase", phase = "Combat" });
        await phone.Page.Locator("#sheet [data-close]").First.ClickAsync();
        await Task.Delay(300);
        Assert.Equal(3, (await VisibleSeats(page)).Length);

        // Combat over: back to Alice. Then the turn passes to Bob.
        await app.Act(1, new { kind = "phase", phase = "Main2" });
        await ShowsSeats(page, "1");
        await app.Act(1, new { kind = "nextTurn" });
        await ShowsSeats(page, "2");
    }

    [Fact]
    public async Task TableMenu_SwitchesToCouchMode_AndBack()
    {
        var table = await app.Open("/table");
        _screens.Add(table);
        var page = table.Page;
        await page.Locator("#menu-open").ClickAsync();
        await page.Locator("#couch").ClickAsync();
        await page.WaitForURLAsync("**/couch");
        await Expect(page.Locator("html.couch")).ToHaveCountAsync(1);
        await page.Locator("#menu-open").ClickAsync();
        await Expect(page.Locator("#couch")).ToHaveTextAsync("Back to the table");
        await Expect(page.Locator("#screen-mode")).ToBeHiddenAsync();
        await page.Locator("#couch").ClickAsync();
        await page.WaitForURLAsync("**/table");
        await Expect(page.Locator("html.couch")).ToHaveCountAsync(0);
    }
}
