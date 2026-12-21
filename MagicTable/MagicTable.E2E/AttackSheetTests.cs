using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>The phone's Attack sheet can show the picked opponent's cards before attacking them.</summary>
[Collection("app")]
public class AttackSheetTests(AppFixture app) : IAsyncLifetime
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
    public async Task AttackSheet_ShowsTheOpponentsCards()
    {
        await Bears(1, 1);
        var bobs = await Bears(2, 2);

        var phone = await app.Open("/seat/1", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true);
        _screens.Add(phone);
        var page = phone.Page;
        await page.EvaluateAsync("() => localStorage.removeItem('attackPeek')");
        await page.Locator("#attack-open").ClickAsync();
        var sheet = page.Locator("#sheet");
        var peek = sheet.Locator("[data-attack-peek]");
        await Expect(peek).ToContainTextAsync("cards");
        await Expect(sheet.Locator(".attack-peek")).ToHaveCountAsync(0);

        await peek.ClickAsync();
        var cards = sheet.Locator(".attack-peek [data-bf-card]");
        await Expect(cards).ToHaveCountAsync(bobs.Count);
        await phone.Shot("attack-sheet-peek");

        // Open one of Bob's bears, then Back: the Attack sheet, still showing Bob's cards.
        await cards.First.ClickAsync();
        await Expect(sheet.Locator(".sheet-card")).ToHaveCountAsync(1);
        await sheet.Locator(".sheet-close").ClickAsync();
        await Expect(sheet.Locator(".attack-peek [data-bf-card]")).ToHaveCountAsync(bobs.Count);

        await sheet.Locator("[data-attack-peek]").ClickAsync();
        await Expect(sheet.Locator(".attack-peek")).ToHaveCountAsync(0);
    }
}
