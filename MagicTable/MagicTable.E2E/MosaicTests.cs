using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>Tablet mosaic (/mosaic, wwwroot/mosaic.js): each tablet runs the whole table at the size of the grid and
/// shows only its own tile, so tablets side by side draw one table.</summary>
[Collection("app")]
public class MosaicTests(AppFixture app) : IAsyncLifetime
{
    private const int W = 1024, H = 768;
    private readonly List<IBrowserContext> _contexts = [];
    private readonly List<string> _errors = [];

    public Task InitializeAsync() => app.NewGame();

    public async Task DisposeAsync()
    {
        foreach (var c in _contexts) await c.CloseAsync();
        Assert.Empty(_errors);
    }

    private async Task<IPage> OpenTile(string query)
    {
        var context = await app.Browser.NewContextAsync(new() { ViewportSize = new() { Width = W, Height = H } });
        _contexts.Add(context);
        var page = await context.NewPageAsync();
        page.PageError += (_, e) => _errors.Add($"mosaic{query}: {e}");
        page.Console += (_, m) => { if (m.Type == "error") _errors.Add($"mosaic{query}: {m.Text}"); };
        await page.GotoAsync(app.Url.TrimEnd('/') + "/mosaic" + query);
        await page.FrameLocator("#mosaic-table").Locator(".phases").First.WaitForAsync();
        return page;
    }

    [Fact]
    public async Task TwoTablets_EachShowItsHalfOfOneTable()
    {
        var left = await OpenTile("?grid=2x1&tile=0,0&gap=0");
        var right = await OpenTile("?grid=2x1&tile=1,0&gap=0");

        foreach (var (page, x) in new[] { (left, 0), (right, -W) })
        {
            var box = await page.EvaluateAsync<double[]>(
                "() => { const r = document.querySelector('#mosaic-table').getBoundingClientRect(); return [r.left, r.top, r.width, r.height]; }");
            Assert.Equal([x, 0, 2 * W, H], box);
            await Expect(page.Locator("#mosaic-setup")).ToBeHiddenAsync();
            // The table inside is in tablet sizing, scaled for one tablet's screen rather than the whole grid.
            var frame = page.FrameLocator("#mosaic-table");
            await Expect(frame.Locator("html.tablet.mosaic")).ToHaveCountAsync(1);
            var font = await frame.Locator("html").EvaluateAsync<string>("e => getComputedStyle(e).fontSize");
            Assert.Equal($"{Math.Min(W, H) * 1.45 / 100:0.###}px", font);
        }
        await left.ScreenshotAsync(new() { Path = Path.Combine(AppFixture.ScreenshotDir, "mosaic-left.png") });
        await right.ScreenshotAsync(new() { Path = Path.Combine(AppFixture.ScreenshotDir, "mosaic-right.png") });

        // The head of the table is on the left tablet only; the table's menu offers the mosaic setup there.
        var leftTable = left.FrameLocator("#mosaic-table");
        await leftTable.Locator("#menu-open").ClickAsync();
        await Expect(leftTable.Locator("#screen-mode")).ToBeHiddenAsync();
        await leftTable.Locator("#mosaic").ClickAsync();
        await Expect(left.Locator("#mosaic-setup")).ToBeVisibleAsync();
        await left.Locator("#mosaic-done").ClickAsync();
        await Expect(left.Locator("#mosaic-setup")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Setup_PicksTheTileAndAddsTheGap()
    {
        var page = await OpenTile("?grid=2x2&tile=0,0&gap=0");
        await page.Locator("#mosaic-open").ClickAsync();
        await Expect(page.Locator("#mosaic-cells button")).ToHaveCountAsync(4);
        await page.Locator("#mosaic-cells button").Nth(3).ClickAsync(); // across 2, down 2
        await page.Locator("[data-grid=gap][data-by='5']").ClickAsync();
        await page.Locator("[data-grid=gap][data-by='5']").ClickAsync();
        await page.Locator("#mosaic-done").ClickAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(AppFixture.ScreenshotDir, "mosaic-2x2-bottom-right.png") });

        var box = await page.EvaluateAsync<double[]>(
            "() => { const r = document.querySelector('#mosaic-table').getBoundingClientRect(); return [r.left, r.top, r.width, r.height]; }");
        Assert.Equal([-(W + 10), -(H + 10), 2 * W + 10, 2 * H + 10], box);
        // Remembered on this tablet.
        var saved = await page.EvaluateAsync<string>("() => localStorage.getItem('mosaic')");
        Assert.Contains("\"col\":1", saved);
        Assert.Contains("\"row\":1", saved);
        Assert.Contains("\"gap\":10", saved);
    }
}
