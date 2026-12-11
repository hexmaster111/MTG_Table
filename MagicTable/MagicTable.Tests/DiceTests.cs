namespace MagicTable.Tests;

/// <summary>Rolling dice and flipping coins (RollAction): how many at once, and what the table is told to throw.</summary>
public class DiceTests
{
    [Fact]
    public void Roll_SeveralDice_LogsEachAndTheTotal_AndTellsTheTable()
    {
        var t = new TestGame([]);
        var log = t.Do(1, new RollAction(6, 1234, 4));
        var roll = t.G.LastRoll!;
        Assert.Equal((1, 6, 4, 1), (roll.Seat, roll.Sides, roll.Results.Length, roll.Seq));
        Assert.All(roll.Results, r => Assert.InRange(r, 1, 6));
        Assert.Contains($"4d6: {string.Join(", ", roll.Results)} (total {roll.Results.Sum()})", log);

        t.Do(2, new RollAction(2, 99, 3));
        Assert.Equal((2, 2, 2), (t.G.LastRoll!.Seat, t.G.LastRoll.Sides, t.G.LastRoll.Seq));
    }

    [Fact]
    public void Roll_OneDie_ComesOutAsBefore()
    {
        // Saved games replay their rolls: the first die of a seed is the same however many are rolled.
        var one = new TestGame([]);
        one.Do(1, new RollAction(20, 777));
        var many = new TestGame([]);
        many.Do(1, new RollAction(20, 777, 5));
        Assert.Equal(new Random(777).Next(20) + 1, one.G.LastRoll!.Results.Single());
        Assert.Equal(one.G.LastRoll.Results[0], many.G.LastRoll!.Results[0]);
    }

    [Fact]
    public void Roll_TooManyOrNone_IsRefused()
    {
        var t = new TestGame([]);
        Assert.Throws<GameRuleException>(() => t.Do(1, new RollAction(6, 1, 0)));
        Assert.Throws<GameRuleException>(() => t.Do(1, new RollAction(6, 1, RollAction.MaxCount + 1)));
    }
}
