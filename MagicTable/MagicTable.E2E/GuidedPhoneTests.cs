using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>The phone's guided layout (seat.js, html.guided): tabs, the next step as a big card, the hand as a
/// carousel, quick actions from what this phone uses most, an Undo toast; and the table showing what a phone is busy
/// with.</summary>
[Collection("app")]
public class GuidedPhoneTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame(2);

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    private async Task<IPage> Phone(int seat, string layout = "guided")
    {
        var phone = await app.Open($"/seat/{seat}", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true, layout: layout);
        _screens.Add(phone);
        return phone.Page;
    }

    private static async Task<int> FieldCount(AppFixture app, int seat) =>
        (await app.Game()).GetProperty("players").EnumerateArray()
            .First(p => p.GetProperty("seat").GetInt32() == seat).GetProperty("battlefield").GetArrayLength();

    [Fact]
    public async Task Guided_PlayTab_ShowsTheNextStep_AndTheHandAsACarousel()
    {
        var page = await Phone(1);
        await Expect(page.Locator("html.guided")).ToHaveCountAsync(1);

        // Alice's first turn: the next step is to play a land, its button in the big card.
        var next = page.Locator("#next-section");
        await Expect(next).ToBeVisibleAsync();
        await Expect(next.Locator("button.primary").First).ToBeVisibleAsync();

        // The hand is held as a fan, two cards in front, the playable land first and lit.
        await Expect(page.Locator("#hand.fan")).ToHaveCountAsync(1);
        await Expect(page.Locator("#hand > .card.front")).ToHaveCountAsync(2);
        await Expect(page.Locator("#hand > .card").First).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("castable"));
        // Its picker says how many are in front.
        await Expect(page.Locator("#hand-cols [data-hand-front='2']")).ToHaveClassAsync("on");

        // Quick actions and the tabs are in the dock; the battlefield and library are on their own tabs.
        await Expect(page.Locator("#quick-bar button")).ToHaveCountAsync(4);
        await Expect(page.Locator("#quick-bar button").Last).ToHaveAttributeAsync("data-quick", "more");
        await Expect(page.Locator("#bf-section")).ToBeHiddenAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(AppFixture.ScreenshotDir, "guided-play.png") });

        await page.Locator("[data-tab-go='board']").ClickAsync();
        await Expect(page.Locator("#bf-section")).ToBeVisibleAsync();
        await Expect(page.Locator("#hand-section")).ToBeHiddenAsync();

        await page.Locator("[data-quick='more']").ClickAsync();
        await Expect(page.Locator("#library-actions")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-tab-go='more']")).ToHaveClassAsync("on");
    }

    [Fact]
    public async Task Guided_NextStep_ShowsAToastThatUndoes()
    {
        var page = await Phone(1);
        Assert.Equal(0, await FieldCount(app, 1));

        // Play the land from the next step card.
        await page.Locator("#next-step [data-hint-cast]").First.ClickAsync();
        await app.WaitForGame(g => g.GetProperty("players")[0].GetProperty("battlefield").GetArrayLength() == 1, "land played");
        var toast = page.Locator("#toast");
        await Expect(toast).ToBeVisibleAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(AppFixture.ScreenshotDir, "guided-toast.png") });

        await toast.Locator("[data-toast-undo]").ClickAsync();
        await app.WaitForGame(g => g.GetProperty("players")[0].GetProperty("battlefield").GetArrayLength() == 0, "land undone");
        await Expect(toast).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Guided_QuickActions_FollowWhatThisPhoneUses()
    {
        var page = await Phone(1);
        await page.EvaluateAsync("() => localStorage.removeItem('actionUsage')");
        await Expect(page.Locator("#quick-bar [data-quick='shuffle']")).ToHaveCountAsync(0);

        await page.Locator("[data-tab-go='more']").ClickAsync();
        var shuffle = page.Locator("#library-actions [data-action='shuffle']");
        await shuffle.ClickAsync();
        await shuffle.ClickAsync();

        // Used twice: it now outranks the starting set and is in the quick bar.
        await Expect(page.Locator("#quick-bar [data-quick='shuffle']")).ToHaveCountAsync(1);
        Assert.Equal(2, await page.EvaluateAsync<int>("() => JSON.parse(localStorage.getItem('actionUsage')).shuffle"));
    }

    [Fact]
    public async Task LayoutToggle_SwitchesToClassic_AndBack()
    {
        var page = await Phone(1);
        await page.Locator("#layout-toggle").ClickAsync();
        await Expect(page.Locator("html.guided")).ToHaveCountAsync(0);
        await Expect(page.Locator("#guided-dock")).ToBeHiddenAsync();
        await Expect(page.Locator("#next-section")).ToBeHiddenAsync();
        await Expect(page.Locator("#bf-section")).ToBeVisibleAsync();
        await Expect(page.Locator("#hints-section")).ToBeVisibleAsync();
        Assert.Equal("classic", await page.EvaluateAsync<string>("() => localStorage.getItem('phoneLayout')"));

        await page.Locator("#layout-toggle").ClickAsync();
        await Expect(page.Locator("html.guided")).ToHaveCountAsync(1);
        await Expect(page.Locator("#next-section")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Table_ShowsWhatAPhoneIsBusyWith_NotWhichCard()
    {
        var table = await app.Open("/table");
        _screens.Add(table);
        var seat = table.Page.Locator(".seat[data-seat='1']");
        await Expect(seat).Not.ToHaveAttributeAsync("data-signal", new System.Text.RegularExpressions.Regex("."));

        var page = await Phone(1);
        await page.Locator("#hand > .card").First.ClickAsync();
        await Expect(seat).ToHaveAttributeAsync("data-signal", "Deciding on a card…");
        await Expect(seat).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("phone-busy"));
        // Not their library: that only glows while they look through it.
        await Expect(seat.Locator(".zone.browsing")).ToHaveCountAsync(0);
        await table.Shot("table-signal-card");

        await page.Locator("#sheet .sheet-close").ClickAsync();
        await Expect(seat).Not.ToHaveAttributeAsync("data-signal", new System.Text.RegularExpressions.Regex("."));
    }
}
