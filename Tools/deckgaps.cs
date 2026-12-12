// Lists the cards in the saved decks that the rules engine can't fully run, most-played first:
//   dotnet run --no-cache Tools/deckgaps.cs -- [--tsv out.tsv] [deck.cod or folder...]
// With no decks given, reads every .cod in MagicTable/MagicTable/Storage/Decks (the decks the app has saved).
// --tsv: one line per card, "decks<TAB>card<TAB>gaps", where decks is how many saved decks use it and gaps lists each
// ability it can't run (" | " between them): "! text" for an ability the parser can't read at all, "~ text" for a
// part it leaves to be done by hand. This is the work queue for Tools/card-loop.cs.
#:project ../MagicTable/MagicTable/MagicTable.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Xml.Linq;
using MagicTable.API;
using MagicTable.Cards;

var root = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, ".."));
MagicTable.Strings.Load(Path.Combine(root, "MagicTable/MagicTable"));
string? tsv = null;
List<string> inputs = [];
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--tsv") tsv = args[++i];
    else inputs.Add(args[i]);
}
if (inputs.Count == 0) inputs.Add(Path.Combine(root, "MagicTable/MagicTable/Storage/Decks"));
var files = inputs.SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p, "*.cod") : [p]).Order().ToList();

// How many decks use each card (a card counts once per deck, whatever the zone or copies).
var uses = new Dictionary<string, int>();
foreach (var f in files)
    foreach (var n in XDocument.Load(f).Descendants("card").Select(c => (string)c.Attribute("name")!).Distinct())
        uses[n] = uses.GetValueOrDefault(n) + 1;

string Cell(string v) => v.Replace("\t", " ").Replace("\r", "").Replace("\n", " / ");
var rows = new List<(int Decks, string Card, List<string> Gaps)>();
var missing = new List<string>();
foreach (var (n, k) in uses)
{
    var c = await CardCatalog.Find(n);
    if (c == null) { missing.Add(n); continue; }
    var info = GameApi.InfoFrom(c);
    var gaps = new List<string>();
    foreach (var a in info.Abilities.Concat(info.Other?.Abilities ?? []))
    {
        if (!a.Supported) gaps.Add("! " + Cell(a.Text));
        else if (a.ByHand is { Length: > 0 } bh) gaps.AddRange(bh.Select(b => "~ " + Cell(b)));
    }
    if (gaps.Count > 0) rows.Add((k, c.Name, gaps.Distinct().ToList()));
}
rows = rows.OrderByDescending(r => r.Decks).ThenBy(r => r.Gaps.Count).ThenBy(r => r.Card, StringComparer.Ordinal).ToList();

Console.WriteLine($"decks {files.Count}, cards {uses.Count}, with gaps {rows.Count} " +
    $"({100.0 * rows.Count / Math.Max(1, uses.Count):F0}%), gaps {rows.Sum(r => r.Gaps.Count)}");
foreach (var n in missing.Order()) Console.WriteLine($"  NOT FOUND: {n}");
if (tsv != null)
{
    File.WriteAllLines(tsv, rows.Select(r => $"{r.Decks}\t{r.Card}\t{string.Join(" | ", r.Gaps)}"));
    Console.WriteLine($"queue -> {tsv}");
}
else
    foreach (var r in rows.Take(40)) Console.WriteLine($"{r.Decks,4}  {r.Card}\n        {string.Join("\n        ", r.Gaps)}");
