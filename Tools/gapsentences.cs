// One line per sentence the rules engine can't do, across decks: dotnet run Tools/gapsentences.cs -- <deck.cod>...
// Columns: kind, reason (effect = a sentence not read; whole = the line itself), card, text.
#:project ../MagicTable/MagicTable/MagicTable.csproj
using System.Xml.Linq;
using MagicTable.API;
using MagicTable.Cards;
using MagicTable.Game;
var names = args.SelectMany(f => XDocument.Load(f).Descendants("card").Select(c => (string)c.Attribute("name")!)).Distinct().Order();
foreach (var n in names)
{
    var c = await CardCatalog.Find(n);
    if (c == null) continue;
    foreach (var a in GameApi.InfoFrom(c).Abilities)
    {
        var bh = a.Effects.OfType<ByHandEffect>().Select(e => e.Text).ToArray();
        if (a.Supported && bh.Length == 0) continue;
        if (bh.Length > 0) foreach (var s in bh) Console.WriteLine($"{a.Kind}\teffect\t{c.Name}\t{s}");
        else Console.WriteLine($"{a.Kind}\twhole\t{c.Name}\t{a.Text}");
    }
}
