using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>"By type" by the Hand heading on the phone (seat.js, sortedHand).</summary>
[Collection("app")]
public class HandSortTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame(2);

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    private static Task<int[]> Shown(IPage page) => page.EvaluateAsync<int[]>(
        "() => [...document.querySelectorAll('#hand > .card')].map(e => +e.dataset.card)");

    [Theory]
    [InlineData("classic")]
    [InlineData("guided")]
    public async Task Hand_SortsByType_AndBackToTheOrderDrawn(string layout)
    {
        // Draw until a creature comes after a land, so that sorting has something to move.
        var (drawn, sorted) = await Hand();
        for (var i = 0; i < 52 && drawn.SequenceEqual(sorted); i++)
        {
            await app.Act(1, new { kind = "draw", count = 1 });
            (drawn, sorted) = await Hand();
        }
        Assert.NotEqual(drawn, sorted);

        var phone = await app.Open("/seat/1", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true, layout: layout);
        _screens.Add(phone);
        var page = phone.Page;
        var button = page.Locator("#hand-sort");
        await Expect(button).ToHaveAttributeAsync("aria-pressed", "true");
        await phone.Shot($"hand-sort-{layout}");
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"));

        if (layout == "guided")
        {
            // What can be played stays in front, whatever the type.
            var lit = await page.EvaluateAsync<bool[]>(
                "() => [...document.querySelectorAll('#hand > .card')].map(e => e.classList.contains('castable'))");
            Assert.Contains(true, lit);
            Assert.Equal(lit.OrderByDescending(l => l), lit);
            return;
        }

        Assert.Equal(sorted, await Shown(page));
        await button.ClickAsync();
        await Expect(button).ToHaveAttributeAsync("aria-pressed", "false");
        Assert.Equal(drawn, await Shown(page));

        // Remembered on this phone.
        await page.ReloadAsync();
        await page.Locator("#hand > .card").First.WaitForAsync();
        Assert.Equal(drawn, await Shown(page));
    }

    /// <summary>Alice's hand (Swamps and Grizzly Bears) as drawn, and with the creatures first.</summary>
    private async Task<(int[] Drawn, int[] Sorted)> Hand()
    {
        var cards = (await app.Get("api/V1/game/seat/1/zone/Hand")).EnumerateArray()
            .Select(c => (Id: c.GetProperty("cardId").GetInt32(), Land: c.GetProperty("type").GetString()!.Contains("Land"))).ToArray();
        return (cards.Select(c => c.Id).ToArray(), cards.OrderBy(c => c.Land).Select(c => c.Id).ToArray());
    }
}
