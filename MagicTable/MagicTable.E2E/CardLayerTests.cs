using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>Cards on a battlefield stay under the combat information drawn on it: the lane labels ("Attack Bob")
/// and the ghosts of the cards in the other player's combat.</summary>
[Collection("app")]
public class CardLayerTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame(2);

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    private async Task<List<int>> Bears(int seat, int n)
    {
        var ids = (await app.Get($"api/V1/game/seat/{seat}/zone/Library")).EnumerateArray()
            .Where(c => c.GetProperty("name").GetString() == "Grizzly Bears").Take(n)
            .Select(c => c.GetProperty("cardId").GetInt32()).ToList();
        foreach (var id in ids) await app.Act(seat, new { kind = "move", cardId = id, to = "Battlefield" });
        return ids;
    }

    [Fact]
    public async Task Cards_StayUnderTheFrontLinesLabelsAndGhosts()
    {
        // Alice (seat 1, her turn) attacks Bob with two bears; Bob has bears sitting up on his front line.
        var alices = await Bears(1, 2);
        var bobs = await Bears(2, 4);
        for (var i = 0; i < alices.Count; i++)
            await app.Act(1, new { kind = "place", cardId = alices[i], x = 0.45 + i * 0.1, y = 0.16, attackTarget = 2 });
        for (var i = 0; i < bobs.Count; i++)
            await app.Act(2, new { kind = "place", cardId = bobs[i], x = 0.06 + i * 0.12, y = 0.1 });

        var tablet = await app.Open("/tablet/2", 1280, 800);
        _screens.Add(tablet);
        var page = tablet.Page;
        var field = page.Locator(".seat[data-seat='2'] .field");
        await Expect(field.Locator(".ghost")).ToHaveCountAsync(1); // the two bears, stacked
        await tablet.Shot("card-layer-tablet");

        // What is on top at the middle of the lane label and of each ghost.
        var covered = await page.EvaluateAsync<string[]>("""
            () => [...document.querySelectorAll(".seat[data-seat='2'] .field :is(.frontline-label, .ghost)")].filter(e => {
                const r = e.getBoundingClientRect();
                e.style.pointerEvents = 'auto'; // the label lets taps through; elementFromPoint would skip it
                const hit = document.elementFromPoint(r.left + Math.min(r.width / 2, 12), r.top + r.height / 2);
                e.style.pointerEvents = '';
                return !e.contains(hit);
            }).map(e => e.className)
            """);
        Assert.Empty(covered);
    }
}
