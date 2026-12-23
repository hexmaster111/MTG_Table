// Makes sure every card in the saved decks has a unit test that all of its abilities are supported, and lists the cards
// that can't have one yet:
//   dotnet run --no-cache Tools/deckcards.cs -- [--dry-run] [--no-test] [deck.cod or folder...]
// With no decks given, reads every .cod in MagicTable/MagicTable/Storage/Decks (the decks the app has saved).
//   Fully supported -> the card is added to MagicTable.Tests/DeckCards.txt, one DeckCardTests case per line (and gets its
//                      CardRules/generated file, where the test finds its text, if it has none).
//   Has gaps        -> it goes on the list, deck_card_gaps.tsv (written anew each time, most-played cards first):
//                      "decks<TAB>card<TAB>gaps", gaps separated by " | ": "! text" isn't done at all, "~ text" only partly.
//                      The same format as Tools/deckgaps.cs, but stricter: see CardCoverage for what counts.
// A card stays in DeckCards.txt once it's there: if it gets a gap later, its test fails and it is on the list too.
// Then runs those tests (not with --no-test). --dry-run: only say what would change, write nothing and run no tests.
// Exit code: 0 all is well (cards on the list are fine), 1 a test failed or a card isn't in the catalog, 2 bad arguments.
#:project ../MagicTable/MagicTable/MagicTable.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Diagnostics;
using System.Xml.Linq;
using MagicTable.Cards;
using MagicTable.Game;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var root = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, ".."));
bool dryRun = false, runTests = true;
List<string> inputs = [];
foreach (var a in args)
{
    if (a == "--dry-run") dryRun = true;
    else if (a == "--no-test") runTests = false;
    else if (a.StartsWith("--")) { Console.Error.WriteLine($"unknown arg: {a}"); return 2; }
    else inputs.Add(Path.GetFullPath(a));
}
Directory.SetCurrentDirectory(root); // the card database is found from here
var app = Path.Combine(root, "MagicTable/MagicTable");
var tests = Path.Combine(root, "MagicTable/MagicTable.Tests");
MagicTable.Strings.Load(app);

if (inputs.Count == 0) inputs.Add(Path.Combine(app, "Storage/Decks"));
var decks = inputs.SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p, "*.cod") : [p]).Order().ToList();
if (decks.Count == 0) { Console.Error.WriteLine("no decks found"); return 2; }

// How many decks use each card (a card counts once per deck, whatever the zone or copies).
var uses = decks.SelectMany(f => XDocument.Load(f).Descendants("card").Select(c => (string)c.Attribute("name")!).Distinct())
    .GroupBy(n => n).ToDictionary(g => g.Key, g => g.Count());

var generated = Path.Combine(app, "CardRules/generated");
var listed = Path.Combine(tests, "DeckCards.txt");
var before = File.Exists(listed) ? File.ReadAllLines(listed).Where(l => l.Trim() != "").ToHashSet() : [];
var covered = new HashSet<string>(before);
var gapRows = new List<(int Decks, string Card, string[] Gaps)>();
List<string> missing = [], files = [];
foreach (var (name, count) in uses)
{
    if (await CardCatalog.Find(name) is not { } c) { missing.Add(name); continue; }
    var gaps = CardCoverage.Gaps(c);
    if (gaps.Length > 0) gapRows.Add((count, c.Name, gaps));
    else covered.Add(c.Name);
    if (!covered.Contains(c.Name)) continue;
    // Its file is where the test finds the card's text: write it if there is none, or the catalog's text changed.
    var path = Path.Combine(generated, CardRulesFile.FileName(c.Name));
    if (File.Exists(path) && CardRulesFile.FromJson(File.ReadAllText(path)).Card == CardRulesFile.Source.From(c)) continue;
    files.Add(c.Name);
    if (!dryRun) File.WriteAllText(path, CardRulesFile.From(c).ToJson());
}

// "8+ | Flying" has the separator in it.
string Cell(string v) => v.Replace(" | ", " / ").Replace("\t", " ").Replace("\r", "").Replace("\n", " / ");
var rows = gapRows.OrderByDescending(r => r.Decks).ThenBy(r => r.Gaps.Length).ThenBy(r => r.Card, StringComparer.Ordinal).ToList();
var list = Path.Combine(root, "deck_card_gaps.tsv");
if (!dryRun)
{
    File.WriteAllLines(listed, covered.Order(StringComparer.Ordinal));
    File.WriteAllLines(list, rows.Select(r => $"{r.Decks}\t{r.Card}\t{string.Join(" | ", r.Gaps.Select(Cell))}"));
}

var added = covered.Except(before).Order(StringComparer.Ordinal).ToList();
Console.WriteLine($"decks {decks.Count}, cards {uses.Count}: fully supported {uses.Count - rows.Count - missing.Count}, " +
                  $"with gaps {rows.Count} ({rows.Sum(r => r.Gaps.Length)} gaps)");
Console.WriteLine($"tests {(dryRun ? "to add" : "added")} {added.Count} (of {covered.Count}), card files {(dryRun ? "to write" : "written")} {files.Count}");
foreach (var r in rows.Where(r => before.Contains(r.Card))) Console.WriteLine($"  HAD A TEST, NOW HAS GAPS: {r.Card}: {string.Join(" | ", r.Gaps)}");
foreach (var n in missing.Order()) Console.WriteLine($"  NOT IN THE CATALOG: {n}");
if (dryRun)
{
    foreach (var r in rows) Console.WriteLine($"{r.Decks,4}  {r.Card}\n        {string.Join("\n        ", r.Gaps)}");
    return missing.Count > 0 ? 1 : 0;
}
Console.WriteLine($"list -> {list}");

if (runTests)
{
    Console.WriteLine("running DeckCardTests");
    using var p = Process.Start(new ProcessStartInfo("dotnet") { ArgumentList = { "test", tests, "--filter", "FullyQualifiedName~DeckCardTests", "-v", "q", "--nologo" }, UseShellExecute = false })!;
    p.WaitForExit();
    if (p.ExitCode != 0) return 1;
}
return missing.Count > 0 ? 1 : 0;
