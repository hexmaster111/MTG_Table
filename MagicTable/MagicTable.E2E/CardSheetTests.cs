using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>The phone's card sheet (seat.js renderSheet, type 'card'): the card big, what it is, and what can be done
/// with it.</summary>
[Collection("app")]
public class CardSheetTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame(2);

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    private async Task<Screen> Phone(int seat, string layout)
    {
        var phone = await app.Open($"/seat/{seat}", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true, layout: layout);
        _screens.Add(phone);
        return phone;
    }

    [Theory]
    [InlineData("guided")]
    [InlineData("classic")]
    public async Task CardSheet_FromHand_ShowsTheCardAndItsMoves(string layout)
    {
        var phone = await Phone(1, layout);
        var page = phone.Page;
        await page.Locator("#hand .card").First.ClickAsync();
        var sheet = page.Locator("#sheet[data-type='card']");
        await Expect(sheet).ToBeVisibleAsync();
        await Expect(sheet.Locator("[data-action]").First).ToBeVisibleAsync();
        await page.WaitForTimeoutAsync(400);
        await phone.Shot($"card-sheet-hand-{layout}");

        // The main move is big in the bar at the bottom.
        await Expect(sheet.Locator(".cv-bar .cv-primary")).ToBeVisibleAsync();

        // The arrow goes to the next card in the hand, the dots follow.
        var first = await sheet.Locator(".cv-dots i.on").EvaluateAsync<int>("e => [...e.parentNode.children].indexOf(e)");
        await sheet.Locator(".cv-arrow[data-cv-step='1']").ClickAsync();
        await Expect(sheet.Locator(".cv-dots i").Nth(first + 1)).ToHaveClassAsync("on");

        // The hand is fanned out behind it: tap the next card to bring it forward.
        await sheet.Locator(".cv-side[data-cv-step='1']").ClickAsync();
        await Expect(sheet.Locator(".cv-dots i").Nth(first + 2)).ToHaveClassAsync("on");

        // Swipe the hand to the right: back one card. Half way it is drawn turning.
        // (Pointer events on the card: Playwright's mouse doesn't reach the page in a mobile context.)
        await page.EvaluateAsync(@"() => {
            const card = document.querySelector('#sheet .cv-card'), r = card.getBoundingClientRect();
            const x = r.x + r.width / 2, y = r.y + r.height / 2;
            window.__swipe = (type, cx) => card.dispatchEvent(new PointerEvent(type, { bubbles: true, pointerId: 7, pointerType: 'touch', clientX: cx, clientY: y, isPrimary: true }));
            window.__x = x;
            __swipe('pointerdown', x);
            for (let i = 1; i <= 8; i++) __swipe('pointermove', x + 15 * i);
        }");
        await phone.Shot($"card-sheet-swipe-{layout}");
        await page.EvaluateAsync("() => __swipe('pointerup', __x + 120)");
        await Expect(sheet.Locator(".cv-dots i").Nth(first + 1)).ToHaveClassAsync("on");
        await page.WaitForTimeoutAsync(400);

        await phone.Shot($"card-sheet-hand2-{layout}");

        // Tap the card: full screen; tap again: back.
        await sheet.Locator(".cv-card").ClickAsync();
        await Expect(page.Locator("#sheet.cv-zoomed")).ToHaveCountAsync(1);
        await page.WaitForTimeoutAsync(300);
        await phone.Shot($"card-sheet-zoom-{layout}");
        await sheet.Locator(".cv-card").ClickAsync();
        await Expect(page.Locator("#sheet.cv-zoomed")).ToHaveCountAsync(0);

        await sheet.Locator(".cv-bar [data-close]").ClickAsync();
        await Expect(sheet).ToBeHiddenAsync();
    }

    [Fact]
    public async Task GuidedHand_IsAFan_ThatSwipesAndBringsCardsForward()
    {
        var phone = await Phone(1, "guided");
        var page = phone.Page;
        var hand = page.Locator("#hand");
        await Expect(hand.Locator(".card.front")).ToHaveCountAsync(2);
        var firstFront = await hand.Locator(".card.front").First.GetAttributeAsync("data-card");
        await page.WaitForTimeoutAsync(300);
        await phone.Shot("guided-hand-fan");

        // Swipe left a card's width: the hand turns, the next two are in front.
        // (Pointer events on the card: Playwright's mouse doesn't reach the page in a mobile context.)
        await page.EvaluateAsync(@"() => {
            const card = document.querySelector('#hand > .card.front'), r = card.getBoundingClientRect();
            const y = r.y + r.height / 2, x = r.x + r.width / 2;
            const ev = (type, cx) => card.dispatchEvent(new PointerEvent(type, { bubbles: true, pointerId: 9, pointerType: 'touch', clientX: cx, clientY: y, isPrimary: true }));
            ev('pointerdown', x);
            for (let i = 1; i <= 10; i++) ev('pointermove', x - r.width * 1.04 * i / 10);
            window.__end = () => ev('pointerup', x - r.width * 1.04);
        }");
        await phone.Shot("guided-hand-swipe");
        await page.WaitForTimeoutAsync(200); // slow enough not to be a flick
        await page.EvaluateAsync("() => __end()");
        await Expect(hand.Locator(".card.front").First).Not.ToHaveAttributeAsync("data-card", firstFront!);
        await Expect(hand.Locator(".card.front")).ToHaveCountAsync(2);

        // Tap a card behind (the first, now off to the left): it comes forward rather than opening.
        await hand.Locator($".card[data-card='{firstFront}']").DispatchEventAsync("click");
        await Expect(hand.Locator(".card.front").First).ToHaveAttributeAsync("data-card", firstFront!);
        await Expect(page.Locator("#sheet")).ToBeHiddenAsync();

        // The picker by the heading: one, three or four cards in front (remembered on this phone).
        foreach (var n in new[] { 1, 3, 4 })
        {
            await page.Locator($"#hand-cols [data-hand-front='{n}']").ClickAsync();
            await Expect(hand.Locator(".card.front")).ToHaveCountAsync(n);
            await page.WaitForTimeoutAsync(400);
            await phone.Shot($"guided-hand-fan-{n}");
        }
        Assert.Equal("4", await page.EvaluateAsync<string>("() => localStorage.getItem('handFront')"));
        await page.Locator("#hand-cols [data-hand-front='2']").ClickAsync();

        // A card in front opens the card view.
        await hand.Locator(".card.front").Last.ClickAsync();
        await Expect(page.Locator("#sheet[data-type='card']")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("guided")]
    [InlineData("classic")]
    public async Task CardSheet_OnTheBattlefield_ShowsCombatCountersAndMoves(string layout)
    {
        // A Grizzly Bears out with a +1/+1 counter on it, straight from the library.
        var id = (await app.Get("api/V1/game/seat/1/zone/Library")).EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "Grizzly Bears").GetProperty("cardId").GetInt32();
        await app.Act(1, new { kind = "move", cardId = id, to = "Battlefield" });
        await app.Act(1, new { kind = "counter", cardId = id, counter = "+1/+1", delta = 1 });

        var phone = await Phone(1, layout);
        var page = phone.Page;
        if (layout == "guided") await page.Locator("[data-tab-go='board']").ClickAsync();
        await page.Locator($"[data-bf-card='{id}']").First.ClickAsync();
        var sheet = page.Locator("#sheet[data-type='card']");
        await Expect(sheet).ToBeVisibleAsync();
        await page.WaitForTimeoutAsync(400);
        await phone.Shot($"card-sheet-field-{layout}");
        await sheet.EvaluateAsync("e => e.scrollTo(0, e.scrollHeight)");
        await phone.Shot($"card-sheet-field-{layout}-end");

        // Tap it from the bar: the card turns on its side and the sheet stays open.
        await sheet.Locator(".cv-bar [data-action='tap']").ClickAsync();
        await app.WaitForGame(g => g.GetProperty("players")[0].GetProperty("battlefield").EnumerateArray()
            .Any(c => c.GetProperty("cardId").GetInt32() == id && c.GetProperty("tapped").GetBoolean()), "bear tapped");
        await Expect(sheet.Locator(".cv-stage.tapped")).ToBeVisibleAsync();
        await Expect(sheet.Locator(".cv-bar [data-action='tap']")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("Untap"));
        await sheet.EvaluateAsync("e => e.scrollTo(0, 0)");
        await page.WaitForTimeoutAsync(500);
        await phone.Shot($"card-sheet-field-{layout}-tapped");
    }
}
