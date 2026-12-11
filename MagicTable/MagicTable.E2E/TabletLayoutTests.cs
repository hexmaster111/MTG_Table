using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>The table in tablet mode (app.css html.tablet): the head along the left edge and the seats' bars fit the
/// screen, nothing spills off it.</summary>
[Collection("app")]
public class TabletLayoutTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame();

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    [Theory]
    [InlineData(1280, 800)]
    [InlineData(1024, 768)]
    public async Task Tablet_EverySeatBarIsOnScreen(int width, int height)
    {
        var table = await app.Open("/table", width, height);
        _screens.Add(table);
        await Expect(table.Page.Locator("html.tablet")).ToHaveCountAsync(1);
        await table.Shot($"tablet-{width}x{height}");
        // The head strip's buttons all inside the strip (it hides what spills over), none on top of another.
        var head = await table.Page.EvaluateAsync<double[][]>(
            "() => [document.querySelector('#head-inner'), ...document.querySelectorAll('#head-inner button:not([hidden]), #phases .phase')]" +
            ".filter(e => e.offsetParent).map(e => { const r = e.getBoundingClientRect(); return [r.left, r.top, r.right, r.bottom]; })");
        var strip = head[0];
        for (var i = 1; i < head.Length; i++)
        {
            var b = head[i];
            Assert.True(b[0] >= strip[0] - 1 && b[1] >= strip[1] - 1 && b[2] <= strip[2] + 1 && b[3] <= strip[3] + 1, $"head button cut off: {string.Join(",", b)} strip {string.Join(",", strip)}");
            for (var j = 1; j < i; j++)
                Assert.False(head[j][0] < b[2] - 1 && b[0] < head[j][2] - 1 && head[j][1] < b[3] - 1 && b[1] < head[j][3] - 1, $"head buttons overlap: {i} and {j}");
        }
        // Every seat's top bar inside the viewport.
        var boxes = await table.Page.EvaluateAsync<double[][]>(
            "() => [...document.querySelectorAll('.seat')].map(e => { const r = e.getBoundingClientRect(); return [r.left, r.top, r.right, r.bottom]; })");
        Assert.NotEmpty(boxes);
        foreach (var b in boxes)
        {
            Assert.True(b[0] >= -1 && b[1] >= -1 && b[2] <= width + 1 && b[3] <= height + 1, $"seat off screen: {string.Join(",", b)}");
        }
    }
}
