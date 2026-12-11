// Prints how the rules parser reads every card in a .cod deck: dotnet run Tools/dump_deck.cs -- <deck.cod>
#:project ../MagicTable/MagicTable/MagicTable.csproj
using System.Xml.Linq;
using MagicTable.API;
using MagicTable.Cards;
var names = XDocument.Load(args[0]).Descendants("card").Select(c => (string)c.Attribute("name")!).Distinct();
foreach (var n in names)
{
    var c = await CardCatalog.Find(n);
    if (c == null) { Console.WriteLine($"### {n}: NOT FOUND"); continue; }
    var info = GameApi.InfoFrom(c);
    Console.WriteLine($"### {c.Name} | {c.Type} | produces '{info.Produces}' units '{info.ManaUnits}' | kw [{string.Join(",", info.Keywords)}]");
    Console.WriteLine("  TEXT: " + c.Text?.Replace("\n", "\n        "));
    foreach (var a in info.Abilities)
    {
        Console.WriteLine($"  - {a.Kind} supported={a.Supported} byhand={(a.ByHand == null ? "" : string.Join(" / ", a.ByHand))} :: {a.Text}");
        foreach (var e in a.Effects) Console.WriteLine($"      {e.GetType().Name} {e}");
    }
}
