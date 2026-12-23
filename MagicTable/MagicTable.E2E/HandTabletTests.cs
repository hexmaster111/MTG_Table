using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>The hand page (/seat/N) on a tablet (seat.js, html.hand-tablet): the whole hand in a wide column, the rest
/// beside it; not offered on a phone.</summary>
[Collection("app")]
public class HandTabletTests(AppFixture app) : IAsyncLifetime
{
    private const int W = 1180, H = 820;
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame(2);

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    private async Task<Screen> Open(int width, int height, string layout)
    {
        var screen = await app.Open("/seat/1", width, height, phone: true, layout: layout);
        _screens.Add(screen);
        return screen;
    }

    private static async Task<LocatorBoundingBoxResult> Box(IPage page, string selector) =>
        await page.Locator(selector).BoundingBoxAsync() ?? throw new InvalidOperationException($"{selector} not shown");

    [Fact]
    public async Task Tablet_ShowsTheWholeHand_WithTheRestBesideIt()
    {
        var tablet = await Open(W, H, "tablet");
        var page = tablet.Page;
        await Expect(page.Locator("html.hand-tablet")).ToHaveCountAsync(1);
        await Expect(page.Locator("#hand > .card")).ToHaveCountAsync(7);
        await tablet.Shot("hand-tablet-landscape");

        // Every card of the opening hand is on screen without scrolling, none on top of another.
        var last = await page.Locator("#hand > .card").Last.BoundingBoxAsync();
        Assert.NotNull(last);
        Assert.True(last.Y + last.Height <= H, $"the hand should fit the screen, ends at {last.Y + last.Height}");

        // The suggestions and the library are to the right of the hand, the battlefield under it.
        var hand = await Box(page, "#hand-section");
        Assert.True((await Box(page, "#hints-section")).X >= hand.X + hand.Width);
        Assert.True((await Box(page, "#library-actions")).X >= hand.X + hand.Width);
        Assert.True((await Box(page, "#bf-section")).Y >= hand.Y + hand.Height);

        // A tap opens the card, as on a phone.
        await page.Locator("#hand > .card").First.ClickAsync();
        await Expect(page.Locator("#sheet[data-type='card']")).ToBeVisibleAsync();
        await tablet.Shot("hand-tablet-card");
        await page.Locator("#sheet .sheet-close").First.ClickAsync();

        // Its own cards per row.
        await page.Locator("#hand-cols [data-cols='7']").ClickAsync();
        Assert.Equal("7", await page.EvaluateAsync<string>("() => localStorage.getItem('tabletColumns')"));
        Assert.Null(await page.EvaluateAsync<string?>("() => localStorage.getItem('cardColumns')"));

        // Held upright: one column, nothing wider than the screen.
        await page.SetViewportSizeAsync(H, W);
        await Expect(page.Locator("html.hand-tablet")).ToHaveCountAsync(1);
        Assert.True((await Box(page, "#hand-section")).Width > H * 0.9);
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"));
        await tablet.Shot("hand-tablet-portrait");
    }

    [Fact]
    public async Task LayoutButton_OffersTheTabletLayout_OnlyOnATablet()
    {
        var page = (await Open(W, H, "classic")).Page;
        await page.Locator("#layout-toggle").ClickAsync();
        await Expect(page.Locator("html.hand-tablet")).ToHaveCountAsync(1);
        await page.Locator("#layout-toggle").ClickAsync();
        await Expect(page.Locator("html.guided:not(.hand-tablet)")).ToHaveCountAsync(1);

        // Saved as tablet, but on a phone's screen: guided.
        var phone = (await Open(AppFixture.PhoneWidth, AppFixture.PhoneHeight, "tablet")).Page;
        await Expect(phone.Locator("html.guided:not(.hand-tablet)")).ToHaveCountAsync(1);
    }
}
