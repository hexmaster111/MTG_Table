using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>When the turn reaches combat, the phones offer Attack… to the active player and Block… to the others.</summary>
[Collection("app")]
public class CombatQuickTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame(3);

    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    private async Task<IPage> Phone(int seat, string layout)
    {
        var phone = await app.Open($"/seat/{seat}", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true, layout: layout);
        _screens.Add(phone);
        return phone.Page;
    }

    [Theory]
    [InlineData("guided")]
    [InlineData("classic")]
    public async Task Combat_OffersAttackToTheAttacker_AndBlockToTheDefenders(string layout)
    {
        var bear = (await app.Get("api/V1/game/seat/1/zone/Library")).EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "Grizzly Bears").GetProperty("cardId").GetInt32();
        await app.Act(1, new { kind = "move", cardId = bear, to = "Battlefield" });
        var alice = await Phone(1, layout);
        var bob = await Phone(2, layout);
        var carol = await Phone(3, layout);
        await Expect(alice.Locator("#combat-section")).ToBeHiddenAsync();
        await Expect(bob.Locator("#combat-section")).ToBeHiddenAsync();

        // Into combat, nobody attacking yet.
        await app.Act(1, new { kind = "phase", phase = "Combat" });
        await Offers(alice, "attack", layout);
        await Offers(bob, "block", layout);
        await Offers(carol, "block", layout);
        await _screens[0].Shot($"combat-quick-attack-{layout}");
        await _screens[1].Shot($"combat-quick-block-{layout}");

        // Attacking Bob: he can block, Carol has nothing to do.
        await app.Act(1, new { kind = "place", cardId = bear, x = 0.5, y = 0.16, attackTarget = 2 });
        await Expect(alice.Locator("#combat-section [data-hint='combat']")).ToBeVisibleAsync();
        await Offers(alice, "attack", layout);
        await Offers(bob, "block", layout);
        await Expect(carol.Locator("#combat-section [data-quick]")).ToHaveCountAsync(0);
        await Expect(carol.Locator("#quick-bar [data-quick='block']")).ToHaveCountAsync(0);

        // The buttons open the sheets.
        await alice.Locator("#combat-section [data-quick='attack']").ClickAsync();
        await Expect(alice.Locator("#sheet [data-attack-go]")).ToBeVisibleAsync();
        await bob.Locator(layout == "guided" ? "#quick-bar [data-quick='block']" : "#combat-section [data-quick='block']").ClickAsync();
        await Expect(bob.Locator("#sheet [data-block-target]")).ToHaveCountAsync(1);

        // Combat over: gone again.
        await app.Act(1, new { kind = "place", cardId = bear, x = 0.5, y = 0.42, home = true });
        await app.Act(1, new { kind = "phase", phase = "Main2" });
        await Expect(alice.Locator("#combat-section")).ToBeHiddenAsync();
        await Expect(bob.Locator("#combat-section")).ToBeHiddenAsync();
    }

    /// <summary>In the Combat panel, and (guided) first in the quick actions, without the other one.</summary>
    private static async Task Offers(IPage page, string quick, string layout)
    {
        var panel = page.Locator("#combat-section [data-quick]");
        await Expect(panel).ToHaveCountAsync(1);
        await Expect(panel).ToBeVisibleAsync();
        await Expect(panel).ToHaveAttributeAsync("data-quick", quick);
        if (layout != "guided") return;
        await Expect(page.Locator("#quick-bar button").First).ToHaveAttributeAsync("data-quick", quick);
        await Expect(page.Locator("#quick-bar button")).ToHaveCountAsync(4);
        var other = quick == "attack" ? "block" : "attack";
        await Expect(page.Locator($"#quick-bar [data-quick='{other}']")).ToHaveCountAsync(0);
    }
}
