// Every card ability the rules engine can't run, card by card:
//   dotnet run --no-cache Tools/unsupported_abilities.cs -- [card names...] [--search "query"] [--decks a.cod b.cod]
//       [--no-byhand] [--limit N] [--tsv out.tsv]
// Which cards: the names given, a deck-builder search ("kw:prowess t:creature", same syntax as the site), the cards in
// .cod decks, or any mix of them; with none of those, the whole catalog (most played first).
//   ! Kind: text   the parser couldn't read the ability (it does nothing in a game)
//   ~ Kind: text   read, but part of it is left for the players to do by hand (shown unless --no-byhand)
// --limit N prints only the first N cards with gaps (the totals still count them all). --tsv writes one line per
// ability: "card<TAB>type<TAB>status<TAB>kind<TAB>text<TAB>byhand", for sorting and grepping.
// For which wordings are missing across many cards, see allgaps.cs; for keywords, unsupported_keywords.cs.
#:project ../MagicTable/MagicTable/MagicTable.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Xml.Linq;
using MagicTable.API;
using MagicTable.Cards;

MagicTable.Strings.Load(Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, "../MagicTable/MagicTable")));
List<string> names = [], decks = [], searches = [];
bool byHand = true;
int limit = int.MaxValue;
string? tsv = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--search": searches.Add(args[++i]); break;
        case "--decks": while (i + 1 < args.Length && !args[i + 1].StartsWith("--")) decks.Add(args[++i]); break;
        case "--no-byhand": byHand = false; break;
        case "--limit": limit = int.Parse(args[++i]); break;
        case "--tsv": tsv = args[++i]; break;
        default: names.Add(args[i]); break;
    }
}

// ---- Which cards ----
var cards = new List<CardSummary>();
var missing = new List<string>();
async Task AddNamed(IEnumerable<string> ns)
{
    foreach (var n in ns)
        if (await CardCatalog.Find(n) is { } c) cards.Add(c);
        else missing.Add(n);
}
await AddNamed(names);
await AddNamed(decks.SelectMany(f => XDocument.Load(f).Descendants("card").Select(c => (string)c.Attribute("name")!)));
foreach (var q in searches)
{
    // The search hands back at most 100 cards a call.
    for (var offset = 0; ; offset += 100)
    {
        var page = await CardCatalog.Search(q, null, null, offset, 100);
        if (page.Corrected != null && offset == 0) Console.Error.WriteLine($"search \"{q}\" ran as \"{page.Corrected}\"");
        cards.AddRange(page.Cards);
        if (page.Cards.Length == 0 || offset + page.Cards.Length >= page.Total) break;
    }
}
if (names.Count == 0 && decks.Count == 0 && searches.Count == 0) cards.AddRange(await CardCatalog.All());
var list = cards.DistinctBy(c => c.Name).ToArray();

// ---- Parse them (in parallel; the parser keeps no shared state), then print in order ----
var found = new (string Status, string Kind, string Text, string? ByHand)[list.Length][];
Parallel.For(0, list.Length, i =>
{
    var info = GameApi.InfoFrom(list[i]);
    found[i] = info.Abilities.Concat(info.Other?.Abilities ?? [])
        .Select(a => !a.Supported ? ("unsupported", a.Kind.ToString(), a.Text, (string?)null)
            : byHand && a.ByHand is { } bh ? ("byhand", a.Kind.ToString(), a.Text, string.Join(" / ", bh))
            : default)
        .Where(g => g.Item1 != null)
        .ToArray();
});

int gapCards = 0, unsupported = 0, handDone = 0;
var rows = new List<string>();
for (var i = 0; i < list.Length; i++)
{
    if (found[i].Length == 0) continue;
    gapCards++;
    unsupported += found[i].Count(g => g.Status == "unsupported");
    handDone += found[i].Count(g => g.Status == "byhand");
    foreach (var g in found[i])
        rows.Add(string.Join('\t', list[i].Name, list[i].Type, g.Status, g.Kind, Flat(g.Text), Flat(g.ByHand ?? "")));
    if (gapCards > limit) continue;
    Console.WriteLine($"### {list[i].Name} | {list[i].Type}");
    foreach (var g in found[i])
        Console.WriteLine(g.Status == "unsupported" ? $"  ! {g.Kind}: {g.Text}" : $"  ~ {g.Kind}: {g.Text}\n      byhand: {g.ByHand}");
}
if (gapCards > limit) Console.WriteLine($"... {gapCards - limit} more cards with gaps (--limit {limit})");

foreach (var n in missing) Console.WriteLine($"NOT FOUND: {n}");
Console.WriteLine($"cards {list.Length}, with gaps {gapCards} ({100.0 * gapCards / Math.Max(1, list.Length):F0}%), " +
                  $"unsupported abilities {unsupported}" + (byHand ? $", done by hand {handDone}" : ""));
if (tsv != null)
{
    File.WriteAllLines(tsv, ["card\ttype\tstatus\tkind\ttext\tbyhand", .. rows]);
    Console.WriteLine($"wrote {tsv} ({rows.Count} abilities)");
}

static string Flat(string s) => s.Replace('\t', ' ').Replace("\r", "").Replace('\n', ' ');
