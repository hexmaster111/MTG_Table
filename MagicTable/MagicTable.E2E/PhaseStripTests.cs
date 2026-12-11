using static Microsoft.Playwright.Assertions;

namespace MagicTable.E2E;

/// <summary>The turn's phase row (game.js phaseStrip) on the table head and the phones: what it shows, tapping it,
/// and the phase following what the players do.</summary>
[Collection("app")]
public class PhaseStripTests(AppFixture app) : IAsyncLifetime
{
    private readonly List<Screen> _screens = [];

    public Task InitializeAsync() => app.NewGame();

    /// <summary>No script errors on any page a test opened.</summary>
    public async Task DisposeAsync()
    {
        foreach (var s in _screens) await s.Page.Context.CloseAsync();
        Assert.Empty(_screens.SelectMany(s => s.Errors));
    }

    private async Task<Screen> Table(int width = 1920, int height = 1080) => Keep(await app.Open("/table", width, height));
    private async Task<Screen> Phone(int seat) => Keep(await app.Open($"/seat/{seat}", AppFixture.PhoneWidth, AppFixture.PhoneHeight, phone: true));

    private Screen Keep(Screen s)
    {
        _screens.Add(s);
        return s;
    }

    private static ILocator Now(Screen s) => s.Page.Locator(".phases .phase.now");
    private static ILocator Buttons(Screen s) => s.Page.Locator(".phases button.phase");
    private static ILocator Phase(Screen s, string phase) => s.Page.Locator($".phases [data-phase=\"{phase}\"]");

    [Fact]
    public async Task StartsAtUpkeep_AndOnlyTheActivePlayerCanMoveIt()
    {
        var table = await Table();
        var alice = await Phone(1);
        var bob = await Phone(2);

        foreach (var s in new[] { table, alice, bob }) await Expect(Now(s)).ToHaveTextAsync("Upkeep");
        await Expect(Buttons(table)).ToHaveCountAsync(5); // the table moves it for whoever's turn it is
        await Expect(Buttons(alice)).ToHaveCountAsync(5);
        await Expect(Buttons(bob)).ToHaveCountAsync(0);

        await table.Shot("upkeep-table");
        await alice.Shot("upkeep-phone-active");
        await bob.Shot("upkeep-phone-waiting");
    }

    [Fact]
    public async Task TappingAPhaseOnTheTable_MovesTheTurnThere_EverywhereAtOnce()
    {
        var table = await Table();
        var alice = await Phone(1);

        await Phase(table, "Combat").ClickAsync();
        var g = await app.WaitForGame(g => g.GetProperty("turnPhase").GetString() == "Combat", "Combat");
        Assert.Equal("Alice: Combat", g.GetProperty("log").EnumerateArray().Last().GetProperty("text").GetString());

        await Expect(Now(table)).ToHaveTextAsync("Combat");
        await Expect(table.Page.Locator(".phases .phase.past")).ToHaveCountAsync(3); // Upkeep, Draw, Main 1
        await Expect(Now(alice)).ToHaveTextAsync("Combat");
        await Expect(Buttons(alice)).ToHaveCountAsync(2); // Main 2, End

        await table.Shot("combat-table");
        await alice.Shot("combat-phone");
    }

    [Fact]
    public async Task PhoneTap_ThenNextTurn_HandsThePhasesToTheNextPlayer()
    {
        var table = await Table();
        var alice = await Phone(1);
        var bob = await Phone(2);

        await Phase(alice, "Main2").ClickAsync();
        await app.WaitForGame(g => g.GetProperty("turnPhase").GetString() == "Main2", "Main 2");
        await Expect(Now(alice)).ToHaveTextAsync("Main 2");

        await table.Page.Locator("#next-turn").ClickAsync();
        await app.WaitForGame(g => g.GetProperty("activeSeat").GetInt32() == 2 && g.GetProperty("turnPhase").GetString() == "Upkeep",
            "Bob's upkeep");
        await Expect(Now(table)).ToHaveTextAsync("Upkeep");
        await Expect(Buttons(alice)).ToHaveCountAsync(0);
        await Expect(Buttons(bob)).ToHaveCountAsync(5);

        await bob.Shot("next-turn-phone");
    }

    [Fact]
    public async Task PlayingALand_MovesToMain1_AndTheEndStepOffersNoLand()
    {
        var alice = await Phone(1);
        var land = alice.Page.Locator("[data-hint-cast]");

        await land.First.ClickAsync();
        await app.WaitForGame(g => g.GetProperty("turnPhase").GetString() == "Main1", "Main 1");
        await Expect(Now(alice)).ToHaveTextAsync("Main 1");

        await alice.Page.Locator("#g-undo").ClickAsync();
        await app.WaitForGame(g => g.GetProperty("turnPhase").GetString() == "Upkeep", "back to Upkeep");
        await Expect(land).Not.ToHaveCountAsync(0);

        await Phase(alice, "End").ClickAsync();
        await app.WaitForGame(g => g.GetProperty("turnPhase").GetString() == "End", "End");
        await Expect(Now(alice)).ToHaveTextAsync("End");
        await Expect(land).ToHaveCountAsync(0);

        await alice.Shot("end-step-phone");
    }

    // ---- Layout ----

    /// <summary>Each element's [top, bottom] in its own (unrotated) layout: offsets, so the head's rotation doesn't matter.</summary>
    private static Task<int[][]> Spans(Screen s, string selector) =>
        s.Page.EvalOnSelectorAllAsync<int[][]>(selector, "els => els.map(e => [e.offsetTop, e.offsetTop + e.offsetHeight])");

    /// <summary>One row: every element overlaps every other vertically (items of different heights are centered, so
    /// their tops differ; one wrapped to a new row starts below the others' bottoms).</summary>
    private static void AssertOneRow(int[][] spans, string what)
    {
        Assert.NotEmpty(spans);
        Assert.True(spans.Max(r => r[0]) < spans.Min(r => r[1]),
            $"{what} wrapped: rows {string.Join(", ", spans.Select(r => $"{r[0]}-{r[1]}"))}");
    }

    /// <summary>The table head (turn + phases, Next turn, Undo, Redo) stays one row on a TV and on a tablet: nothing
    /// wraps into a second column of the rotated head.</summary>
    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1280, 800)]
    public async Task TableHead_IsOneRow(int width, int height)
    {
        var table = await Table(width, height);
        await Expect(Now(table)).ToHaveTextAsync("Upkeep");
        AssertOneRow(await Spans(table, "#game-head .game-buttons > *"), "table head");
        AssertOneRow(await Spans(table, "#phases .phase"), "table phases");

        await table.Shot($"table-head-{width}x{height}");
    }

    /// <summary>On a phone the phases are one row under the life / undo bar.</summary>
    [Fact]
    public async Task PhoneBar_PhasesAreOneRow()
    {
        var alice = await Phone(1);
        var spans = await Spans(alice, "#my-phases .phase");
        Assert.Equal(6, spans.Length);
        AssertOneRow(spans, "phone phases");
        var row = await alice.Page.Locator("#my-phases").BoundingBoxAsync();
        Assert.True(row!.Width <= AppFixture.PhoneWidth, $"phase row is {row.Width}px wide");
    }
}
