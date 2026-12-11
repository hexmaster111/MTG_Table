using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using MagicTable.API;

namespace MagicTable.Tests;

/// <summary>
/// The parser still reads every card in CardRules/generated/ (written by Tools/cardrules.cs) the way it did when the
/// file was written. A failure lists the cards a parser change reads differently: if the new reading is right, run the
/// tests with UPDATE_CARD_RULES=1 to rewrite those files, and review them with `git diff`.
/// </summary>
public class CardRulesSnapshotTests
{
    private static string Dir(string which, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "../MagicTable/CardRules", which));

    private static IEnumerable<(string Path, string Json)> Files(string which = "generated") =>
        Directory.Exists(Dir(which)) ? Directory.GetFiles(Dir(which), "*.json").Order().Select(f => (f, File.ReadAllText(f))) : [];

    [Fact]
    public void Parser_reads_every_saved_card_as_before()
    {
        var update = Environment.GetEnvironmentVariable("UPDATE_CARD_RULES") == "1";
        List<string> changed = [];
        string? firstDiff = null;
        foreach (var (path, json) in Files())
        {
            var saved = CardRulesFile.FromJson(json);
            var now = CardRulesFile.From(saved.Card.ToSummary()).ToJson();
            if (now == json) continue;
            changed.Add(saved.Card.Name);
            firstDiff ??= $"{saved.Card.Name}:\n{FirstDifference(json, now)}";
            if (update) File.WriteAllText(path, now);
        }
        if (update) return;
        Assert.True(changed.Count == 0,
            $"The parser reads {changed.Count} saved card(s) differently: {string.Join(", ", changed.Take(40))}" +
            $"{(changed.Count > 40 ? ", ..." : "")}\n\nFirst difference, {firstDiff}\n\n" +
            "If the new readings are right: UPDATE_CARD_RULES=1 dotnet test, then review `git diff` of CardRules/generated.");
    }

    /// <summary>The generated files load back into the same rules: so a copy of one is a good start for a manual card.</summary>
    [Fact]
    public void Saved_rules_load_back_unchanged()
    {
        List<string> bad = [];
        foreach (var (path, json) in Files())
            if (CardRulesFile.FromJson(json).ToJson() != json) bad.Add(Path.GetFileName(path));
        Assert.True(bad.Count == 0, $"Don't round-trip through JSON: {string.Join(", ", bad.Take(40))}");
    }

    /// <summary>Every hand-written card file loads, is named for its card, and is what the game uses for that card
    /// (the copy the app ships with, not only the one in the source tree).</summary>
    [Fact]
    public void Manual_cards_replace_what_the_parser_reads()
    {
        var files = Files("manual").ToList();
        Assert.Equal(files.Select(f => CardRulesFile.FromJson(f.Json).Card.Name).Order(), CardRulesFile.ManualCards.Order());
        foreach (var (path, json) in files)
        {
            var manual = CardRulesFile.FromJson(json);
            Assert.Equal(CardRulesFile.FileName(manual.Card.Name), Path.GetFileName(path));
            var used = new CardRulesFile(manual.Card, GameApi.InfoFrom(manual.Card.ToSummary())).ToJson();
            Assert.Equal(manual.ToJson(), used);
        }
    }

    /// <summary>Every effect has a JSON name, or a card using it couldn't be saved (or sent to the table).</summary>
    [Fact]
    public void Every_effect_type_is_registered_for_json()
    {
        var registered = typeof(Effect).GetCustomAttributes(typeof(JsonDerivedTypeAttribute), false)
            .Cast<JsonDerivedTypeAttribute>().Select(a => a.DerivedType).ToHashSet();
        var missing = typeof(Effect).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Effect)) && !t.IsAbstract && !registered.Contains(t)).Select(t => t.Name).Order().ToList();
        Assert.True(missing.Count == 0, $"Add [JsonDerivedType] on Effect for: {string.Join(", ", missing)}");
    }

    /// <summary>Also round-trips the test cards, so the JSON is checked even before any card file is generated.</summary>
    [Fact]
    public void Test_cards_round_trip_through_json()
    {
        List<string> bad = [];
        foreach (var c in TestCards.Cards.Values)
        {
            var json = CardRulesFile.From(c).ToJson();
            if (CardRulesFile.FromJson(json).ToJson() != json) bad.Add(c.Name);
        }
        Assert.True(bad.Count == 0, $"Don't round-trip through JSON: {string.Join(", ", bad)}");
    }

    private static string FirstDifference(string was, string now)
    {
        var a = was.Split('\n');
        var b = now.Split('\n');
        var i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        string Around(string[] lines) => string.Join("\n", lines.Skip(Math.Max(0, i - 3)).Take(6));
        return $"--- was (line {i + 1})\n{Around(a)}\n--- now\n{Around(b)}";
    }
}
