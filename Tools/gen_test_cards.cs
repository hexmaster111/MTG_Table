// Writes MagicTable/MagicTable.Tests/TestCards.cs: the cards listed in TestCards.txt (and the tokens they make),
// copied from AllPrintings, so the unit tests run without the card database.
//
// Run from the repo:  dotnet run Tools/gen_test_cards.cs
#:project ../MagicTable/MagicTable/MagicTable.csproj

using System.Text;
using MagicTable.API;
using MagicTable.Cards;
using MagicTable.Game;
var root = Directory.GetCurrentDirectory();
while (!Directory.Exists(Path.Combine(root, ".git"))) root = Path.GetDirectoryName(root) ?? throw new Exception("run this inside the repo");
var dir = Path.Combine(root, "MagicTable", "MagicTable.Tests");

var names = File.ReadAllLines(Path.Combine(dir, "TestCards.txt")).Select(l => l.Trim()).Where(l => l != "").Distinct().OrderBy(n => n).ToList();
string S(string? s) => s == null ? "null" : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";
var sb = new StringBuilder();
sb.AppendLine("// Generated from AllPrintings (MTGJson) by Tools/gen_test_cards.cs: the cards and tokens the tests use, so they run");
sb.AppendLine("// without the card database. Add a card: put its name in TestCards.txt and run the tool again.");
sb.AppendLine("using MagicTable.Cards;");
sb.AppendLine();
sb.AppendLine("namespace MagicTable.Tests;");
sb.AppendLine();
sb.AppendLine("internal static class TestCards");
sb.AppendLine("{");
sb.AppendLine("    public static readonly Dictionary<string, CardSummary> Cards = new()");
sb.AppendLine("    {");
var labels = new SortedSet<string>();
foreach (var n in names)
{
    var c = await CardCatalog.Find(n) ?? throw new Exception("not found: " + n);
    sb.AppendLine($"        [{S(c.Name)}] = Card({S(c.Name)}, {S(c.Layout)}, {S(c.ManaCost)}, {c.ManaValue}, {S(c.Type)}, {S(c.Colors)}, {S(c.Power)}, {S(c.Toughness)}, {S(c.Loyalty)},");
    sb.AppendLine($"            {S(c.Text)}),");
    var info = GameApi.InfoFrom(c);
    foreach (var e in info.Abilities.Concat(info.Other?.Abilities ?? []).SelectMany(a => a.Effects).SelectMany(GameApi.EachEffect))
        if (e is TokenEffect t) labels.Add(t.Label);
}
sb.AppendLine("    };");
sb.AppendLine();
sb.AppendLine("    /// <summary>Tokens by the label the parser gives them (\"1/1 Insect\").</summary>");
sb.AppendLine("    public static readonly Dictionary<string, TokenCard> Tokens = new()");
sb.AppendLine("    {");
foreach (var l in labels)
{
    if (await TokenCatalog.Match(l) is not { } t) { Console.Error.WriteLine("no token: " + l); continue; }
    sb.AppendLine($"        [{S(l)}] = new TokenCard({S(t.Name)}, {S(t.Type)}, {S(t.Power)}, {S(t.Toughness)}, {S(t.TokenUuid)}, {S(t.ArtUuid)}, null, null, false, {S(t.Text)}),");
}
sb.AppendLine("    };");
sb.AppendLine();
sb.AppendLine("    private static CardSummary Card(string name, string layout, string? cost, double mv, string type, string colors, string? power, string? toughness, string? loyalty, string? text) =>");
sb.AppendLine("        new(name, \"\", \"\", layout, cost, mv, type, text, colors, colors, null, power, toughness, loyalty, false, false, 1, []);");
sb.AppendLine("}");
File.WriteAllText(Path.Combine(dir, "TestCards.cs"), sb.ToString());
Console.WriteLine($"{names.Count} cards, {labels.Count} token labels");
