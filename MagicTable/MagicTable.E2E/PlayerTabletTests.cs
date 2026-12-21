using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>Player tablet (/tablet/{SeatIndex}, table.js tabletSeat): a tablet in front of one player shows that
/// player's area, the right way up; tabs switch to another player's area or the whole table.</summary>
[Collection("app")]
public class PlayerTabletTests(AppFixture app) : IAsyncLifetime
{
    private const int W = 1280, H = 800;
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame(3);

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    private async Task<string[]> VisibleSeats(IPage page) => await page.EvaluateAsync<string[]>(
        "() => [...document.querySelectorAll('.seat')].filter(e => e.offsetParent).map(e => e.dataset.seat)");

    [Fact]
    public async Task Tablet_ShowsItsOwnSeat_AndTabsSwitchToOthers()
    {
        var tablet = await app.Open("/tablet/2", W, H);
        _screens.Add(tablet);
        var page = tablet.Page;
        await Expect(page.Locator("html.tablet.viewer.focus")).ToHaveCountAsync(1);

        // Its own seat (Bob) fills the screen, upright and on screen.
        Assert.Equal(["2"], await VisibleSeats(page));
        var box = await page.Locator(".seat[data-seat='2']").BoundingBoxAsync();
        Assert.NotNull(box);
        Assert.True(box.X >= 0 && box.Y >= 0 && box.X + box.Width <= W + 1 && box.Y + box.Height <= H + 1, "seat off screen");
        Assert.True(box.Width > W * 0.9, $"seat should fill the width, is {box.Width}");
        Assert.Equal("none", await page.Locator("#bottom").EvaluateAsync<string>("e => getComputedStyle(e).transform"));
        // The head is a strip along the top, not turned sideways.
        Assert.Equal("none", await page.Locator("#head-inner").EvaluateAsync<string>("e => getComputedStyle(e).transform"));
        await Expect(page.Locator("#seat-tabs button")).ToHaveCountAsync(5); // three players, the whole table and follow the turn
        await Expect(page.Locator("#seat-tabs button.on")).ToContainTextAsync("Bob");
        // The tabs share the head's row (one row of header, not two): side by side, overlapping vertically.
        var head = await page.Locator("#head").BoundingBoxAsync();
        var tabs = await page.Locator("#seat-tabs").BoundingBoxAsync();
        Assert.NotNull(head);
        Assert.NotNull(tabs);
        Assert.True(tabs.X >= head.X + head.Width - 1, $"tabs should be right of the head: tabs x {tabs.X}, head right {head.X + head.Width}");
        Assert.True(tabs.Y < head.Y + head.Height && head.Y < tabs.Y + tabs.Height, "tabs should be on the head's row");
        Assert.True(box.Y >= head.Y + head.Height - 1, "seat should be under the header");
        await tablet.Shot("player-tablet-own");

        // Look at Alice's area: the game still works there (it's her turn).
        await page.Locator("#seat-tabs button", new() { HasText = "Alice" }).ClickAsync();
        Assert.Equal(["1"], await VisibleSeats(page));
        await Expect(page.Locator(".seat[data-seat='1'] .zones")).ToBeVisibleAsync();
        await tablet.Shot("player-tablet-other");

        // The whole table: every seat, none upside down.
        await page.Locator("#seat-tabs button[data-view='0']").ClickAsync();
        Assert.Equal(3, (await VisibleSeats(page)).Length);
        Assert.Equal("none", await page.Locator("#top").EvaluateAsync<string>("e => getComputedStyle(e).transform"));
        await tablet.Shot("player-tablet-whole");

        // And back to its own.
        await page.Locator("#seat-tabs button", new() { HasText = "Bob" }).ClickAsync();
        Assert.Equal(["2"], await VisibleSeats(page));
    }

    [Fact]
    public async Task FollowingTablet_ShowsTheWholeTable_WhenTheActivePlayerOpensAttack()
    {
        var tablet = await app.Open("/tablet/2", W, H);
        _screens.Add(tablet);
        var page = tablet.Page;
        // Follow the turn: it shows Alice, whose turn it is.
        if (await page.Locator("#seat-tabs button[data-follow].on").CountAsync() == 0)
            await page.Locator("#seat-tabs button[data-follow]").ClickAsync();
        await Expect(page.Locator("#seat-tabs button.on", new() { HasText = "Alice" })).ToHaveCountAsync(1);
        Assert.Equal(["1"], await VisibleSeats(page));

        // Alice opens the Attack sheet on her phone: the tablet shows the whole table.
        var phone = await app.Open("/seat/1", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true);
        _screens.Add(phone);
        await phone.Page.Locator("#attack-open").ClickAsync();
        await Expect(page.Locator("#seat-tabs button[data-view='0'].on")).ToHaveCountAsync(1);
        Assert.Equal(3, (await VisibleSeats(page)).Length);

        // Another tab can still be picked while the sheet stays open.
        await page.Locator("#seat-tabs button", new() { HasText = "Alice" }).ClickAsync();
        Assert.Equal(["1"], await VisibleSeats(page));
        await page.Locator("#seat-tabs button[data-follow]").ClickAsync(); // leave follow off for other tests
    }

    [Fact]
    public async Task Tablet_ShowsOnlyItsOwnCopy_OfBoxesThatFaceBothWays()
    {
        var tablet = await app.Open("/tablet/2", W, H);
        _screens.Add(tablet);
        var page = tablet.Page;
        var card = (await app.Get("api/V1/game/seat/1/zone/Library")).EnumerateArray().First().GetProperty("cardId").GetInt32();
        await app.Act(1, new { kind = "reveal", cardId = card });

        // The shown card: one copy, facing this player (the table shows a second one upside down for the far side).
        var shown = page.Locator("#reveal figure");
        await Expect(shown).ToHaveCountAsync(2);
        await Expect(page.Locator("#reveal figure.near")).ToBeVisibleAsync();
        await Expect(page.Locator("#reveal figure.far")).ToBeHiddenAsync();
        Assert.Equal("none", await page.Locator("#reveal figure.near").EvaluateAsync<string>("e => getComputedStyle(e).transform"));
        await tablet.Shot("player-tablet-reveal");

        // The other boxes drawn twice (played cards, stack, combat) hide their far copy the same way.
        var farShown = await page.EvaluateAsync<string[]>("""
            () => ['played', 'played-zoom', 'stack', 'combat'].filter(id => {
                const box = document.getElementById(id), far = document.createElement('figure');
                far.className = 'far';
                box.hidden = false;
                box.append(far);
                const shown = getComputedStyle(far).display !== 'none';
                far.remove();
                box.hidden = true;
                return shown;
            })
            """);
        Assert.Empty(farShown);
    }

    [Fact]
    public async Task Table_HasNoTabs()
    {
        var table = await app.Open("/table");
        _screens.Add(table);
        await Expect(table.Page.Locator("#seat-tabs")).ToBeHiddenAsync();
        Assert.Equal(3, (await VisibleSeats(table.Page)).Length);
    }
}
