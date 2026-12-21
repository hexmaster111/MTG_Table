using MagicTable.Lobby;

namespace MagicTable.Tests;

/// <summary>The table's saved games and records (Game/TableRecords.cs). TableRecords is shared, so these run one at a
/// time on a file of their own.</summary>
public class TableRecordsTests : IDisposable
{
    private static readonly GameSetup NoDecks = new(GameFormat.Standard, 20, 1, [], 1);
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"records-{Guid.NewGuid()}.json");

    public TableRecordsTests() => TableRecords.Use(_file);

    public void Dispose()
    {
        TableRecords.Use(null);
        File.Delete(_file);
    }

    private static TestGame Drew(int a, int b)
    {
        var t = new TestGame([], []);
        t.A.Stats.CardsDrawn = a;
        t.B.Stats.CardsDrawn = b;
        return t;
    }

    [Fact]
    public void SavedGames_SetTheRecords_AndAreReadBackFromTheFile()
    {
        var t = Drew(5, 2);
        t.Do(2, new LoseAction());
        TableRecords.Save(TableRecords.From("g1", DateTimeOffset.UtcNow, NoDecks, t.G));

        TableRecords.Use(_file); // as when the server starts again
        var view = TableRecords.View("g1");
        Assert.Equal(1, view.Games);
        var drawn = view.Records.Single(r => r.Key == "cardsDrawn");
        Assert.Equal((5, "A", true), (drawn.Value, drawn.Name, drawn.ThisGame));
        Assert.DoesNotContain(view.Records, r => r.Key == "lifeGained"); // nobody has any: no record
        Assert.Equal(new PlayerTally("A", 1, 1), view.Players[0]);
        Assert.Equal(new PlayerTally("B", 1, 0), view.Players[1]);
    }

    [Fact]
    public void Breaks_OnlyWhenAnEarlierGameIsBeaten()
    {
        var t = Drew(3, 0);
        Assert.Empty(TableRecords.Breaks("now", t.G)); // nothing saved: nothing to beat
        TableRecords.Save(TableRecords.From("old", DateTimeOffset.UtcNow.AddDays(-1), NoDecks, Drew(4, 1).G));

        Assert.Empty(TableRecords.Breaks("now", t.G));
        t.A.Stats.CardsDrawn = 4;
        Assert.Empty(TableRecords.Breaks("now", t.G)); // a tie doesn't take it
        t.B.Stats.CardsDrawn = 6;
        var b = Assert.Single(TableRecords.Breaks("now", t.G));
        Assert.Equal(("cardsDrawn", 6, 4, "A"), (b.Key, b.Value, b.Previous, b.PreviousName));
        Assert.Equal([t.B.Seat], b.Seats);

        TableRecords.Save(TableRecords.From("now", DateTimeOffset.UtcNow, NoDecks, t.G));
        Assert.Single(TableRecords.Breaks("now", t.G)); // still against the earlier games, not itself
        TableRecords.Forget("now");
        Assert.Equal(1, TableRecords.View(null).Games);
    }
}
