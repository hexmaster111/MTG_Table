using System.Text.Json;
using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>Moving cards on the table (wwwroot/table.js) with several players at it: each finger's drag is its own,
/// a card dropped just past the player's own seat stays theirs, and handing a card to a neighbour is asked first.</summary>
[Collection("app")]
public class TableGestureTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame(3);

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    /// <summary>The table on a tablet with touch, three seats: Alice and Bob side by side in the far row, Carol near.</summary>
    private async Task<Screen> Tablet()
    {
        var context = await app.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 1280, Height = 800 }, HasTouch = true });
        var page = await context.NewPageAsync();
        var screen = new Screen(page);
        _screens.Add(screen);
        page.PageError += (_, e) => screen.Errors.Add($"/table: {e}");
        page.Console += (_, m) => { if (m.Type == "error") screen.Errors.Add($"/table: {m.Text}"); };
        await page.GotoAsync(app.Url.TrimEnd('/') + "/table");
        await page.Locator(".phases").First.WaitForAsync();
        return screen;
    }

    /// <summary>A Grizzly Bears from the seat's library onto its battlefield.</summary>
    private async Task<int> Bears(int seat)
    {
        var library = await app.Get($"api/V1/game/seat/{seat}/zone/Library");
        var id = library.EnumerateArray().First(c => c.GetProperty("name").GetString() == "Grizzly Bears").GetProperty("cardId").GetInt32();
        await app.Act(seat, new { kind = "move", cardId = id, to = "Battlefield" });
        return id;
    }

    private async Task<JsonElement> OnField(int cardId)
    {
        var g = await app.Game();
        foreach (var p in g.GetProperty("players").EnumerateArray())
        foreach (var c in p.GetProperty("battlefield").EnumerateArray())
            if (c.GetProperty("cardId").GetInt32() == cardId)
                return c;
        throw new InvalidOperationException($"card {cardId} not on the battlefield");
    }

    private async Task<int> ControllerOf(int cardId)
    {
        var g = await app.Game();
        return g.GetProperty("players").EnumerateArray()
            .First(p => p.GetProperty("battlefield").EnumerateArray().Any(c => c.GetProperty("cardId").GetInt32() == cardId))
            .GetProperty("seat").GetInt32();
    }

    private static async Task<(float X, float Y)> Centre(ILocator l)
    {
        var b = (await l.BoundingBoxAsync())!;
        return (b.X + b.Width / 2, b.Y + b.Height / 2);
    }

    private static ILocator Card(IPage page, int seat, int id) => page.Locator($".seat[data-seat='{seat}'] .field > .card[data-card='{id}']");

    /// <summary>CDP Input.dispatchTouchEvent: touchStart / touchMove list every finger down, touchEnd the ones lifted.</summary>
    private static Task Touch(ICDPSession cdp, string type, params (float X, float Y, int Id)[] points) =>
        cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object>
        {
            ["type"] = type,
            ["touchPoints"] = points.Select(p => new Dictionary<string, object> { ["x"] = p.X, ["y"] = p.Y, ["id"] = p.Id }).ToArray(),
        });

    [Fact]
    public async Task SecondFingerOnADraggedCard_DoesNotTakeTheDragOver()
    {
        var bears = await Bears(3);
        var screen = await Tablet();
        var page = screen.Page;
        var cdp = await page.Context.NewCDPSessionAsync(page);
        var card = Card(page, 3, bears);
        await Expect(card).ToBeVisibleAsync();
        var field = (await page.Locator(".seat[data-seat='3'] .field").BoundingBoxAsync())!;
        var (sx, sy) = await Centre(card);
        // First finger picks the card up and drags it a bit.
        var (mx, my) = (field.X + field.Width * 0.3f, field.Y + field.Height * 0.6f);
        await Touch(cdp, "touchStart", (sx, sy, 1));
        for (var i = 1; i <= 5; i++) await Touch(cdp, "touchMove", (sx + (mx - sx) * i / 5, sy + (my - sy) * i / 5, 1));
        // Another finger lands on the same card and lifts again, while the first keeps going.
        await Touch(cdp, "touchStart", (mx, my, 1), (mx + 4, my + 4, 2));
        await Touch(cdp, "touchEnd", (mx + 4, my + 4, 2));
        var (ex, ey) = (field.X + field.Width * 0.7f, field.Y + field.Height * 0.65f);
        for (var i = 1; i <= 5; i++) await Touch(cdp, "touchMove", (mx + (ex - mx) * i / 5, my + (ey - my) * i / 5, 1));
        await Touch(cdp, "touchEnd");

        await app.WaitForGame(g => g.GetProperty("players").EnumerateArray().SelectMany(p => p.GetProperty("battlefield").EnumerateArray())
            .Any(c => c.GetProperty("cardId").GetInt32() == bears && c.GetProperty("x").GetDouble() > 0.6), "the card dropped where the first finger let go");
        var c = await OnField(bears);
        Assert.InRange(c.GetProperty("x").GetDouble(), 0.65, 0.75);
        Assert.InRange(c.GetProperty("y").GetDouble(), 0.6, 0.7);
        await Expect(page.Locator(".seat.drag-src")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task TwoPlayersDragAtOnce_BothCardsLand()
    {
        var alices = await Bears(1);
        var carols = await Bears(3);
        var screen = await Tablet();
        var page = screen.Page;
        var cdp = await page.Context.NewCDPSessionAsync(page);
        await Expect(Card(page, 1, alices)).ToBeVisibleAsync();
        var a = await Centre(Card(page, 1, alices));
        var c = await Centre(Card(page, 3, carols));
        var aTo = await Centre(page.Locator(".seat[data-seat='1'] .field"));
        var cTo = await Centre(page.Locator(".seat[data-seat='3'] .field"));
        await Touch(cdp, "touchStart", (a.X, a.Y, 1), (c.X, c.Y, 2));
        for (var i = 1; i <= 8; i++)
            await Touch(cdp, "touchMove", (a.X + (aTo.X - a.X) * i / 8, a.Y + (aTo.Y - a.Y) * i / 8, 1), (c.X + (cTo.X - c.X) * i / 8, c.Y + (cTo.Y - c.Y) * i / 8, 2));
        await Touch(cdp, "touchEnd");

        foreach (var id in new[] { alices, carols })
            await app.WaitForGame(g => g.GetProperty("players").EnumerateArray().SelectMany(p => p.GetProperty("battlefield").EnumerateArray())
                .Any(x => x.GetProperty("cardId").GetInt32() == id && Math.Abs(x.GetProperty("x").GetDouble() - 0.5) < 0.05), $"card {id} in the middle of its field");
        Assert.Equal(1, await ControllerOf(alices));
        Assert.Equal(3, await ControllerOf(carols));
    }

    [Fact]
    public async Task DroppedOnANeighboursField_AsksBeforeGivingControl()
    {
        var bears = await Bears(1);
        var screen = await Tablet();
        var page = screen.Page;
        var card = Card(page, 1, bears);
        await Expect(card).ToBeVisibleAsync();
        var from = await Centre(card);
        var bob = (await page.Locator(".seat[data-seat='2'] .field").BoundingBoxAsync())!;
        await page.Mouse.MoveAsync(from.X, from.Y);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(bob.X + bob.Width / 2, bob.Y + bob.Height * 0.4f, new() { Steps = 10 });
        await Expect(page.Locator(".seat[data-seat='2'] .field.give-hover")).ToHaveCountAsync(1);
        await page.Mouse.UpAsync();

        var give = page.Locator(".seat[data-seat='1'] .overlay [data-give]");
        await Expect(give).ToBeVisibleAsync();
        await screen.Shot("table-give-confirm");
        Assert.Equal(1, await ControllerOf(bears));
        await give.ClickAsync();
        await app.WaitForGame(g => g.GetProperty("players").EnumerateArray().First(p => p.GetProperty("seat").GetInt32() == 2)
            .GetProperty("battlefield").EnumerateArray().Any(c => c.GetProperty("cardId").GetInt32() == bears), "Bob controls the bears");
    }

    [Fact]
    public async Task DroppedJustPastTheOwnSeat_StaysOnTheOwnField()
    {
        var bears = await Bears(1);
        var screen = await Tablet();
        var page = screen.Page;
        var card = Card(page, 1, bears);
        await Expect(card).ToBeVisibleAsync();
        var from = await Centre(card);
        var alice = (await page.Locator(".seat[data-seat='1']").BoundingBoxAsync())!;
        var bob = (await page.Locator(".seat[data-seat='2']").BoundingBoxAsync())!;
        // In the gap between Alice's and Bob's seats.
        var gapX = alice.X + alice.Width < bob.X ? (alice.X + alice.Width + bob.X) / 2 : (bob.X + bob.Width + alice.X) / 2;
        await page.Mouse.MoveAsync(from.X, from.Y);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(gapX, alice.Y + alice.Height * 0.4f, new() { Steps = 10 });
        await page.Mouse.UpAsync();

        await app.WaitForGame(g => g.GetProperty("players").EnumerateArray().SelectMany(p => p.GetProperty("battlefield").EnumerateArray())
            .Any(c => c.GetProperty("cardId").GetInt32() == bears && c.GetProperty("x").GetDouble() is < 0.01 or > 0.99), "the card at the edge of Alice's field");
        Assert.Equal(1, await ControllerOf(bears));
        await Expect(page.Locator(".seat[data-seat='1'] .overlay")).ToBeHiddenAsync();
    }
}
