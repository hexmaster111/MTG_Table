// Writes the parser's reading of every card in some decks to MagicTable/CardRules/generated/<card>.json, for the
// regression test (CardRulesSnapshotTests): dotnet run --no-cache Tools/cardrules.cs -- <deck.cod>...
// Cards already there are rewritten too (with the parser as it is now, and the catalog's current text).
// After a parser change, `git diff` on that folder shows every card it reads differently.
#:project ../MagicTable/MagicTable/MagicTable.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Xml.Linq;
using MagicTable.Cards;
using MagicTable.Game;

var project = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, "../MagicTable/MagicTable"));
MagicTable.Strings.Load(project); // the parser puts some of its text (prompts, "Encore {X}: ...") into the rules
Console.WriteLine("Strings Loaded");
var dir = Path.Combine(project, "CardRules/generated");
Directory.CreateDirectory(dir);
Console.WriteLine("Getting Names");
var names = args.SelectMany(f => XDocument.Load(f).Descendants("card").Select(c => (string)c.Attribute("name")!))
    .Concat(Directory.GetFiles(dir, "*.json").Select(f => CardRulesFile.FromJson(File.ReadAllText(f)).Card.Name))
    .Distinct().ToList();
int written = 0, changed = 0, missing = 0;
var width = 0; // length of the progress line now on screen, so the next write can blank it out
void Progress(string s) { Console.Write("\r" + s.PadRight(width)); width = s.Length; }
for (var i = 0; i < names.Count; i++)
{
    var n = names[i];
    Progress($"[{i + 1}/{names.Count}] {n}");
    if (await CardCatalog.Find(n) is not { } c) { Progress($"not found: {n}"); Console.WriteLine(); width = 0; missing++; continue; }
    var path = Path.Combine(dir, CardRulesFile.FileName(c.Name));
    var json = CardRulesFile.From(c).ToJson();
    if (File.Exists(path) && File.ReadAllText(path) == json) continue;
    if (File.Exists(path)) changed++;
    File.WriteAllText(path, json);
    written++;
}
Progress("");
Console.Write("\r");
Console.WriteLine($"cards {names.Count}, written {written} ({changed} changed), not found {missing} -> {dir}");
