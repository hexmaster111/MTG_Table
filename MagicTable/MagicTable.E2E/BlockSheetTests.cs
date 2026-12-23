using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>The phone's Block sheet: pick an attacker, tap creatures to block it, one Block sends them all.</summary>
[Collection("app")]
public class BlockSheetTests(AppFixture app) : IAsyncLifetime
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
    public async Task BlockSheet_BlocksSeveralAttackersAtOnce_AndPullsBack()
    {
        var active = (await app.Game()).GetProperty("activeSeat").GetInt32();
        var defender = 3 - active;
        var attackers = await Bears(active, 2);
        var blockers = await Bears(defender, 3);

        var phone = await app.Open($"/seat/{defender}", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true);
        _screens.Add(phone);
        var page = phone.Page;
        var sheet = page.Locator("#sheet");

        // Nobody attacks yet: it says so.
        await page.Locator("#block-open").ClickAsync();
        await Expect(sheet).ToContainTextAsync("Nobody is attacking you");
        await Expect(sheet.Locator("[data-block-go]")).ToBeDisabledAsync();

        // Attackers show up on the open sheet.
        foreach (var id in attackers)
            await app.Act(active, new { kind = "place", cardId = id, x = 0.5, y = 0.16, attackTarget = defender });
        await Expect(sheet.Locator("[data-block-target]")).ToHaveCountAsync(2);

        // Two on the first attacker, one on the second.
        await sheet.Locator($"[data-block-target='{attackers[0]}']").ClickAsync();
        await sheet.Locator($"[data-block-pick='{blockers[0]}']").ClickAsync();
        await sheet.Locator($"[data-block-pick='{blockers[1]}']").ClickAsync();
        await sheet.Locator($"[data-block-target='{attackers[1]}']").ClickAsync();
        await sheet.Locator($"[data-block-pick='{blockers[2]}']").ClickAsync();
        await Expect(sheet.Locator("[data-block-go]")).ToHaveTextAsync("Block with 3 (Grizzly Bears #1 ×2, Grizzly Bears #2 ×1)");
        await phone.Shot("block-sheet");
        await sheet.Locator("[data-block-go]").ClickAsync();

        await Expect(sheet.Locator("[data-block-back]")).ToHaveCountAsync(3);
        Assert.Equal([attackers[0], attackers[0], attackers[1]], await Blocking(defender, blockers));

        // Pull one back: it can be picked again, and isn't blocking.
        await sheet.Locator($"[data-block-back='{blockers[2]}']").ClickAsync();
        await Expect(sheet.Locator($"[data-block-pick='{blockers[2]}']")).ToHaveCountAsync(1);
        Assert.Equal([attackers[0], attackers[0], null], await Blocking(defender, blockers));

        // The Combat panel opens the sheet too.
        await sheet.Locator(".sheet-close").ClickAsync();
        await page.Locator("#combat-section [data-quick='block']").ClickAsync();
        await Expect(sheet.Locator("[data-block-target]")).ToHaveCountAsync(2);
    }

    /// <summary>The attacker each of these cards blocks (null: none).</summary>
    private async Task<int?[]> Blocking(int seat, List<int> cards)
    {
        var field = (await app.Game()).GetProperty("players").EnumerateArray()
            .Single(p => p.GetProperty("seat").GetInt32() == seat).GetProperty("battlefield").EnumerateArray().ToList();
        return cards.Select(id => field.Single(c => c.GetProperty("cardId").GetInt32() == id))
            .Select(c => c.TryGetProperty("blocking", out var b) && b.ValueKind == System.Text.Json.JsonValueKind.Number ? b.GetInt32() : (int?)null)
            .ToArray();
    }
}
