// Lists every card ability the rules engine can't run, across decks: dotnet run Tools/unsupported.cs -- <deck.cod>...
#:project ../MagicTable/MagicTable/MagicTable.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Xml.Linq;
using MagicTable.API;
using MagicTable.Cards;
MagicTable.Strings.Load(Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, "../MagicTable/MagicTable")));
var uses = new Dictionary<string, int>();
foreach (var f in args)
    foreach (var n in XDocument.Load(f).Descendants("card").Select(c => (string)c.Attribute("name")!).Distinct())
        uses[n] = uses.GetValueOrDefault(n) + 1;
int cards = 0, bad = 0, abil = 0;
foreach (var (n, k) in uses.OrderByDescending(u => u.Value).ThenBy(u => u.Key))
{
    var c = await CardCatalog.Find(n);
    if (c == null) { Console.WriteLine($"### {n} x{k}: NOT FOUND"); continue; }
    cards++;
    var info = GameApi.InfoFrom(c);
    var lines = new List<string>();
    foreach (var a in info.Abilities)
    {
        if (!a.Supported) lines.Add($"  ! {a.Kind}: {a.Text}");
        else if (a.ByHand is { } bh) lines.Add($"  ~ {a.Kind}: {a.Text}\n      byhand: {string.Join(" / ", bh)}");
    }
    if (lines.Count == 0) continue;
    bad++; abil += lines.Count;
    Console.WriteLine($"### {c.Name} x{k} | {c.Type}");
    lines.ForEach(Console.WriteLine);
}
Console.WriteLine($"cards {cards}, with gaps {bad}, abilities {abil}");
