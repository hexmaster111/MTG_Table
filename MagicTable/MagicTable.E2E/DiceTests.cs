using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>Dice thrown onto the table (wwwroot/dice.js): a roll flies in from the spot where that player sits on
/// their edge and settles showing the logged result, turned to face them; the dice tray rolls many at once.</summary>
[Collection("app")]
public class DiceTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame();

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    private const string DiceBoxes =
        "() => [...document.querySelectorAll('.die-throw')].map(e => { const r = e.getBoundingClientRect(); return [(r.left + r.right) / 2 / innerWidth, (r.top + r.bottom) / 2 / innerHeight, parseFloat(getComputedStyle(e.querySelector('.die-body')).rotate)]; })";

    [Fact]
    public async Task Roll_IsThrownFromWhereThePlayerSits_AndSettlesOnTheResult()
    {
        var table = await app.Open("/table");
        _screens.Add(table);
        var page = table.Page;
        await Expect(page.Locator(".die-throw")).ToHaveCountAsync(0); // nothing rolled yet

        // Alice sits in the far row: her d20 comes in from the top and comes to rest upside down, facing her.
        await app.Act(1, new { kind = "roll", sides = 20 });
        var die = page.Locator(".die-throw.d20");
        await Expect(die).ToHaveCountAsync(1);
        await page.WaitForTimeoutAsync(300);
        await table.Shot("dice-d20-flying");
        await Expect(page.Locator(".die-throw.settled")).ToHaveCountAsync(1, new() { Timeout = 3000 });
        await page.WaitForTimeoutAsync(400);
        await table.Shot("dice-d20-settled");
        var rolled = (await app.Game()).GetProperty("roll");
        Assert.Equal(rolled.GetProperty("results")[0].GetInt32().ToString(), await die.Locator(".die-face").InnerTextAsync());
        var at = (await page.EvaluateAsync<double[][]>(DiceBoxes))[0];
        Assert.InRange(at[1], 0.2, 0.5); // on her side of the middle
        Assert.InRange(at[2], 150, 210); // facing her

        // Bob sits at the left end of the near edge: he touches his seat there, and his five dice come from there.
        var field = await page.Locator(".seat[data-seat='2'] .field").BoundingBoxAsync();
        foreach (var dy in new[] { 0.3f, 0.5f, 0.7f })
            await page.Mouse.ClickAsync(field!.X + field.Width * 0.12f, field.Y + field.Height * dy);
        await app.Act(2, new { kind = "roll", sides = 6, count = 5 });
        await Expect(page.Locator(".die-throw.d6")).ToHaveCountAsync(5);
        await Expect(page.Locator(".die-throw.d20")).ToHaveCountAsync(0); // the new roll sweeps the old one away
        await Expect(page.Locator(".dice-box")).ToHaveCountAsync(1);
        await Expect(page.Locator(".die-throw.settled")).ToHaveCountAsync(5, new() { Timeout = 4000 });
        await page.WaitForTimeoutAsync(400);
        await table.Shot("dice-5d6-settled");
        var results = (await app.Game()).GetProperty("roll").GetProperty("results").EnumerateArray().Select(r => r.GetInt32()).ToArray();
        await Expect(page.Locator(".dice-total")).ToHaveTextAsync($"Total {results.Sum()}");
        foreach (var d in await page.EvaluateAsync<double[][]>(DiceBoxes))
        {
            Assert.InRange(d[0], 0, 0.45); // his end of the table
            Assert.InRange(d[1], 0.5, 0.8); // his side of the middle
            Assert.InRange(Math.Abs(d[2]), 0, 30); // facing him
        }

        // The stats under the dice: even/odd, high/low; tapping a chip lights up the dice it counts (and keeps the box).
        var evens = results.Count(r => r % 2 == 0);
        var stats = page.Locator(".dice-stats");
        await Expect(stats.Locator(".dice-chip", new() { HasText = "Even" })).ToHaveTextAsync($"Even {evens}");
        await Expect(stats.Locator(".dice-chip", new() { HasText = "Odd" })).ToHaveTextAsync($"Odd {5 - evens}");
        await Expect(stats.Locator(".dice-chip", new() { HasText = "High" })).ToHaveTextAsync($"High {results.Max()}");
        var chip = page.Locator(evens > 0 ? "[data-dice-filter=even]" : "[data-dice-filter=odd]");
        await chip.ClickAsync();
        await Expect(page.Locator(".die-throw.picked")).ToHaveCountAsync(evens > 0 ? evens : 5);
        await Expect(page.Locator(".die-throw.dim")).ToHaveCountAsync(evens > 0 ? 5 - evens : 0);
        await table.Shot("dice-5d6-stats");
        await chip.ClickAsync();
        await Expect(page.Locator(".die-throw.picked, .die-throw.dim")).ToHaveCountAsync(0);

        // The dice stay in their box until someone taps it.
        await page.WaitForTimeoutAsync(1500);
        await Expect(page.Locator(".dice-box")).ToHaveCountAsync(1);
        await Expect(page.Locator(".die-throw")).ToHaveCountAsync(5);
        await page.Locator(".dice-box").ClickAsync(new() { Position = new() { X = 8, Y = 8 } }); // its rim
        await Expect(page.Locator(".dice-box, .die-throw, .dice-total")).ToHaveCountAsync(0, new() { Timeout = 2000 });

        // A reload doesn't throw the last roll again.
        await page.ReloadAsync();
        await page.Locator(".phases").First.WaitForAsync();
        await page.WaitForTimeoutAsync(500);
        await Expect(page.Locator(".die-throw")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task TableTray_RollsManyDice()
    {
        var table = await app.Open("/table");
        _screens.Add(table);
        var page = table.Page;
        await page.ClickAsync(".seat[data-seat='2'] [data-open=player]");
        var tray = page.Locator(".seat[data-seat='2'] .dice-tray");
        await tray.Locator("[data-dice-sides='12']").ClickAsync();
        await tray.Locator("[data-dice-step='1']").ClickAsync();
        await tray.Locator("[data-dice-step='1']").ClickAsync();
        await Expect(tray.Locator("[data-dice-roll]")).ToHaveTextAsync("Roll 3d12");
        await tray.Locator("[data-dice-roll]").ClickAsync();
        await Expect(page.Locator(".die-throw.d12")).ToHaveCountAsync(3);
        var g = await app.WaitForGame(g => g.GetProperty("roll").ValueKind != System.Text.Json.JsonValueKind.Null, "Bob rolled");
        Assert.Equal(12, g.GetProperty("roll").GetProperty("sides").GetInt32());
        Assert.Equal(3, g.GetProperty("roll").GetProperty("results").GetArrayLength());
        await page.WaitForTimeoutAsync(1800);
        await table.Shot("dice-table-tray");
    }

    [Fact]
    public async Task PhoneTray_FlicksTheDiceOffTheScreen()
    {
        var phone = await app.Open("/seat/2", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true);
        _screens.Add(phone);
        var page = phone.Page;
        var tray = page.Locator("#dice-tray .dice-tray");
        await tray.ScrollIntoViewIfNeededAsync();
        await tray.Locator("[data-dice-sides='2']").ClickAsync();
        await tray.Locator("[data-dice-step='1']").ClickAsync();
        await Expect(tray.Locator("[data-dice-roll]")).ToHaveTextAsync("Flip 2 coins");
        await page.Locator("#dice-tray [data-dice-roll]").ClickAsync();
        await Expect(page.Locator(".die-throw.coin")).ToHaveCountAsync(2);
        await page.WaitForTimeoutAsync(200);
        await phone.Shot("dice-phone-fling");
        await Expect(page.Locator(".die-throw")).ToHaveCountAsync(0, new() { Timeout = 2000 });
        var g = await app.WaitForGame(g => g.GetProperty("roll").ValueKind != System.Text.Json.JsonValueKind.Null, "Bob flipped");
        Assert.Equal(2, g.GetProperty("roll").GetProperty("results").GetArrayLength());
    }
}
