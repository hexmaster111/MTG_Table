// How much of the whole card catalog the rules engine can't run, grouped into sentence shapes:
//   dotnet run --no-cache Tools/allgaps.cs -- [top N] [--tsv out.tsv] [--dump out.tsv] [--decks deck.cod...]
// Each unsupported sentence (a whole ability the parser can't read, or one it leaves to be done by hand) is split off
// and normalized: the card's own name -> SELF, numbers -> N, {mana} -> {M}, P/T, colors, card types, basic land
// types and creature types -> placeholders. Sentences that come out the same are one "shape". Shapes overstate the
// behaviors missing (one mechanic has many wordings), but the ones on many cards are the ones worth engine work.
// --decks: only the cards in those decks. --tsv: every shape, "count<TAB>shape<TAB>example cards", for sorting.
// --dump: every unsupported sentence, "card<TAB>shape<TAB>sentence<TAB>whole ability text", one per line, so
// "which cards have this gap, and in what wording" is a grep instead of a catalog parse.
// Sentences that only depend on a neighbor (see `dependent`) aren't counted when the neighbor is what fails.
#:project ../MagicTable/MagicTable/MagicTable.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MagicTable.API;
using MagicTable.Cards;
using MagicTable.Game;

MagicTable.Strings.Load(Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, "../MagicTable/MagicTable")));
var top = 40;
string? tsv = null, dump = null;
List<string> decks = [];
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--tsv") tsv = args[++i];
    else if (args[i] == "--dump") dump = args[++i];
    else if (args[i] == "--decks") { while (i + 1 < args.Length && !args[i + 1].StartsWith("--")) decks.Add(args[++i]); }
    else top = int.Parse(args[i]);
}

CardSummary[] cards;
if (decks.Count == 0) cards = await CardCatalog.All();
else
{
    var names = decks.SelectMany(f => XDocument.Load(f).Descendants("card").Select(c => (string)c.Attribute("name")!)).Distinct();
    cards = (await Task.WhenAll(names.Select(CardCatalog.Find))).OfType<CardSummary>().ToArray();
}

var number = new Regex(@"\b(zero|one|two|three|four|five|six|seven|eight|nine|ten|\d+|X)\b", RegexOptions.IgnoreCase);
var color = new Regex(@"\b(white|blue|black|red|green|colorless|multicolored)\b", RegexOptions.IgnoreCase);
var basic = new Regex(@"\b(Plains|Island|Swamp|Mountain|Forest)\b");
var cardType = new Regex(@"\b(creature|artifact|enchantment|land|planeswalker|instant|sorcery|battle|permanent|nonland permanent|noncreature permanent)s?\b", RegexOptions.IgnoreCase);
var self = new Regex(@"\bthis (creature|artifact|enchantment|land|spell|card|planeswalker|token|Aura|Equipment|Vehicle|permanent|Saga|battle|Siege|class|room)\b");
var subtype = new Regex(@"\b[A-Z][a-z]+(?: [A-Z][a-z]+)*\b(?= (?:creature|token|card|spell)s?\b)");

string Shape(string sentence, string cardName)
{
    var front = cardName.Split(" // ")[0];
    var first = front.Split(',', ' ')[0];
    var s = sentence.Replace(front, "SELF");
    if (first.Length > 3) s = Regex.Replace(s, $@"\b{Regex.Escape(first)}\b", "SELF"); // "Trostani" for "Trostani Discordant"
    s = self.Replace(s, "SELF");
    s = Regex.Replace(s, @"\{[^}]+\}", "{M}");
    s = Regex.Replace(s, @"[+-]?\b\d+/[+-]?\d+\b|[+-][X\d]+/[+-][X\d]+", "P/T");
    s = number.Replace(s, "N");
    s = color.Replace(s, "COLOR");
    s = basic.Replace(s, "BASIC");
    s = cardType.Replace(s, "TYPE");
    s = subtype.Replace(s, "SUBTYPE");
    return s.Trim();
}

// Sentences the parser handles as part of the wording around them (a restriction on the ability, or the end of a
// look-at-the-top chunk). When the ability fails for another reason they'd be counted too, and float to the top of
// the list as shapes that are already done, so they're dropped unless they're all that's left.
var dependent = new Regex(@"^(?:• )?(?:Activate only [^.]*|This ability triggers only once each turn|Put the rest on the bottom of your library in a random order|You may choose new targets for the cop(?:y|ies))\.$", RegexOptions.IgnoreCase);

int gapCards = 0, sentences = 0;
var shapes = new Dictionary<string, List<string>>();
var showProgress = !Console.IsErrorRedirected;
var progressClock = System.Diagnostics.Stopwatch.StartNew();
void Progress(int done)
{
    if (!showProgress || (done < cards.Length && progressClock.ElapsedMilliseconds < 100)) return;
    progressClock.Restart();
    const int width = 40;
    var frac = cards.Length == 0 ? 1.0 : (double)done / cards.Length;
    var filled = (int)(frac * width);
    Console.Error.Write($"\r[{new string('#', filled)}{new string('-', width - filled)}] {done}/{cards.Length} ({frac * 100,3:F0}%)");
    if (done == cards.Length) Console.Error.Write("\r" + new string(' ', width + 30) + "\r");
}
// Parse every card in parallel (the parser keeps no shared mutable state), each into its list of (shape, card) pairs;
// then merge in catalog order, so the output is the same as a one-at-a-time run.
var processed = 0;
var progressLock = new object();
var perCard = new List<(string Shape, string Sentence, string Ability)>?[cards.Length];
Parallel.For(0, cards.Length, i =>
{
    var c = cards[i];
    var info = GameApi.InfoFrom(c);
    var gaps = new List<(string Shape, string Sentence, string Ability)>();
    foreach (var a in info.Abilities.Concat(info.Other?.Abilities ?? []))
    {
        var byHand = a.Effects.OfType<ByHandEffect>().Select(e => e.Text).ToList();
        if (a.Supported && byHand.Count == 0) continue;
        var parts = (byHand.Count > 0 ? byHand : [a.Text])
            .SelectMany(g => Regex.Split(g, @"(?<=\.)\s+(?=[A-Z•])")).Select(s => s.Trim()).ToList();
        // Sentences the parser reads only alongside their neighbors: not a gap of their own when a neighbor fails.
        var own = parts.Where(s => !dependent.IsMatch(s)).ToList();
        foreach (var s in own.Count > 0 ? own : parts)
            gaps.Add((Shape(s, c.Name), s, a.Text));
    }
    if (gaps.Count > 0) perCard[i] = gaps;
    var done = Interlocked.Increment(ref processed);
    if (Monitor.TryEnter(progressLock)) try { Progress(done); } finally { Monitor.Exit(progressLock); }
});

for (var i = 0; i < cards.Length; i++)
{
    if (perCard[i] is not { } keys) continue;
    gapCards++;
    foreach (var (key, _, _) in keys)
    {
        sentences++;
        if (!shapes.TryGetValue(key, out var list)) shapes[key] = list = [];
        list.Add(cards[i].Name);
    }
}

Progress(cards.Length);

var sorted = shapes.OrderByDescending(p => p.Value.Count).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
Console.WriteLine($"cards {cards.Length}, with gaps {gapCards} ({100.0 * gapCards / Math.Max(1, cards.Length):F0}%), " +
    $"unsupported sentences {sentences}, shapes {shapes.Count}");
foreach (var k in new[] { 2, 3, 5, 10, 20, 50 })
{
    var on = sorted.Where(p => p.Value.Count >= k).ToList();
    Console.WriteLine($"  shapes on >= {k,2} cards: {on.Count,6}, covering {on.Sum(p => p.Value.Count),6} sentences " +
        $"({100.0 * on.Sum(p => p.Value.Count) / Math.Max(1, sentences):F0}%)");
}
Console.WriteLine($"\ntop {top}:");
foreach (var (s, names) in sorted.Take(top)) Console.WriteLine($"{names.Count,5}  {s}   [{string.Join(", ", names.Distinct().Take(3))}]");
if (dump != null)
{
    string Cell(string v) => v.Replace("\t", " ").Replace("\n", " / ");
    File.WriteAllLines(dump, cards.Select((c, i) => (c, i)).Where(p => perCard[p.i] != null)
        .SelectMany(p => perCard[p.i]!.Select(g => $"{Cell(p.c.Name)}\t{Cell(g.Shape)}\t{Cell(g.Sentence)}\t{Cell(g.Ability)}")));
    Console.WriteLine($"every unsupported sentence -> {dump}");
}
if (tsv != null)
{
    File.WriteAllLines(tsv, sorted.Select(p => $"{p.Value.Count}\t{p.Key}\t{string.Join("; ", p.Value.Distinct().Take(5))}"));
    Console.WriteLine($"\nall {shapes.Count} shapes -> {tsv}");
}
