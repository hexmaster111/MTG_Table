using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>The head of the table in the lobby (settings, Start, the Wi-Fi QR, the menu): everything fits inside the
/// strip, which hides whatever spills over, on a TV and on tablets.</summary>
[Collection("app")]
public class LobbyHeadTests(AppFixture app)
{
    [Theory]
    [InlineData(1920, 1080, "tv")]
    [InlineData(1280, 800, "tablet")]
    [InlineData(1024, 768, "tablet")]
    public async Task Lobby_HeadFitsInTheStrip(int width, int height, string screen)
    {
        await app.Post("api/V1/lobby/new-game");
        var context = await app.Browser.NewContextAsync(new() { ViewportSize = new() { Width = width, Height = height } });
        try
        {
            await context.AddInitScriptAsync($"localStorage.setItem('tableScreen', '{screen}')");
            var page = await context.NewPageAsync();
            var errors = new List<string>();
            page.PageError += (_, e) => errors.Add(e);
            page.Console += (_, m) => { if (m.Type == "error") errors.Add(m.Text); };
            await page.GotoAsync(app.Url.TrimEnd('/') + "/table");
            await Expect(page.Locator("#config")).ToBeVisibleAsync();
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle); // the Wi-Fi panel fills in after the page loads
            await page.ScreenshotAsync(new() { Path = Path.Combine(AppFixture.ScreenshotDir, $"lobby-head-{screen}-{width}x{height}.png") });

            var boxes = await page.EvaluateAsync<double[][]>(
                "() => [document.querySelector('#head-inner'), ...document.querySelectorAll('#config, #status, #start, #wifi, #wifi .qr, #wifi button, #menu-open')]" +
                ".filter(e => e.offsetParent && !e.hidden).map(e => { const r = e.getBoundingClientRect(); return [r.left, r.top, r.right, r.bottom]; })");
            var strip = boxes[0];
            Assert.True(boxes.Length > 4, "lobby head items missing");
            foreach (var b in boxes.Skip(1))
                Assert.True(b[0] >= strip[0] - 1 && b[1] >= strip[1] - 1 && b[2] <= strip[2] + 1 && b[3] <= strip[3] + 1,
                    $"cut off by the head strip: {string.Join(",", b)} strip {string.Join(",", strip)}");
            Assert.Empty(errors);
        }
        finally { await context.CloseAsync(); }
    }
}
