// Every MTGJSON keyword (keyword abilities, keyword actions, ability words) the rules engine doesn't support:
//   dotnet run --no-cache Tools/unsupported_keywords.cs -- [--all] [--min N] [--tsv out.tsv]
// Two signals, because the parser takes keyword lines ("Rampage 2", "Banding") without complaint:
//   * code:  the keyword's name is in a string literal somewhere in the engine's C# (comments don't count), i.e. some
//            code looks for it. Multi-word keywords also count if their first word is a literal on its own ("double").
//   * gaps:  of the paper cards with the keyword, how many have an ability the parser couldn't read that mentions it
//            (for an ability word, the "Landfall — ..." line it starts).
// A keyword is UNSUPPORTED when no code names it; PARTIAL when code names it but some of its cards still have gaps.
// Ability words ("Landfall — ...") are stripped by the parser, so only the gaps count: UNSUPPORTED when every card's
// line fails, PARTIAL when some do. --all lists the supported ones too; --min N skips keywords on fewer than N cards.
#:project ../MagicTable/MagicTable/MagicTable.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
using System.Text.RegularExpressions;
using MagicTable;
using MagicTable.API;
using MagicTable.Cards;
using Microsoft.Data.Sqlite;

var root = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, "../MagicTable/MagicTable"));
Strings.Load(root);
bool all = false;
int min = 1;
string? tsv = null;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--all") all = true;
    else if (args[i] == "--min") min = int.Parse(args[++i]);
    else if (args[i] == "--tsv") tsv = args[++i];
}

// ---- Keyword -> cards, from AllPrintings (same paper/English/no-token filter as the catalog) ----
var byKeyword = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
using (var connection = new SqliteConnection((string)typeof(Dal).GetField("ConnectionString",
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText =
        """
        SELECT DISTINCT c.name, c.keywords FROM cards c
        WHERE c.keywords IS NOT NULL AND c.language = 'English' AND c.availability LIKE '%paper%' AND c.isOnlineOnly IS NOT 1
          AND c.layout NOT IN ('token', 'double_faced_token', 'emblem', 'art_series', 'scheme', 'planar', 'vanguard')
        """;
    using var r = command.ExecuteReader();
    while (r.Read())
        foreach (var k in r.GetString(1).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!byKeyword.TryGetValue(k, out var set)) byKeyword[k] = set = new SortedSet<string>(StringComparer.Ordinal);
            set.Add(r.GetString(0));
        }
}

// ---- String literals in the engine's C# (comments stripped) ----
// One pass that matches a literal or a comment, whichever starts first, so "//" inside a string isn't a comment and a
// quote inside a comment isn't a string.
var token = new Regex("(?<lit>\"\"\"[\\s\\S]*?\"\"\"|@\"(?:[^\"]|\"\")*\"|\\$?\"(?:[^\"\\\\\\n]|\\\\.)*\"|'(?:[^'\\\\\\n]|\\\\.)')|/\\*[\\s\\S]*?\\*/|//[^\\n]*");
var literals = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
    .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]"))
    .SelectMany(f => token.Matches(File.ReadAllText(f)).Where(m => m.Groups["lit"].Success).Select(m => m.Value))
    .ToList();
var engineText = string.Join("\n", literals).ToLowerInvariant();
var wholeLiterals = new HashSet<string>(literals.Select(l => l.Trim('"', '@', '$').ToLowerInvariant()));

bool InCode(string kw)
{
    var k = kw.ToLowerInvariant();
    // "Typecycling", "Landcycling", "Basic landcycling": the parser reads every "<kind>cycling {cost}" line.
    if (k.EndsWith("cycling")) k = "cycling";
    if (Regex.IsMatch(engineText, $@"(?<![\w-]){Regex.Escape(k)}(?![\w-])")) return true;
    // "double strike" is kept as "double", "first strike" as "first".
    return k.Contains(' ') && wholeLiterals.Contains(k.Split(' ')[0]);
}

// ---- Parse every card that has a keyword ----
var names = byKeyword.Values.SelectMany(s => s).Distinct().ToArray();
var parsed = new Dictionary<string, (string Text, string[] Gaps)>();
var cards = (await Task.WhenAll(names.Select(CardCatalog.Find))).OfType<CardSummary>().DistinctBy(c => c.Name).ToArray();
var results = new (string Text, string[] Gaps)[cards.Length];
Parallel.For(0, cards.Length, i =>
{
    var info = GameApi.InfoFrom(cards[i]);
    var gaps = info.Abilities.Concat(info.Other?.Abilities ?? [])
        .Where(a => !a.Supported || a.ByHand != null)
        .Select(a => a.Text + (a.ByHand is { } bh ? " " + string.Join(" ", bh) : ""))
        .ToArray();
    results[i] = (cards[i].Text ?? "", gaps);
});
for (var i = 0; i < cards.Length; i++) parsed[cards[i].Name] = results[i];

// ---- Classify ----
// The parser strips "Landfall — " off a line, so the ability's text starts like the rest of the line.
static bool SameStart(string a, string b) { var n = Math.Min(30, Math.Min(a.Length, b.Length)); return n > 0 && string.CompareOrdinal(a, 0, b, 0, n) == 0; }
var rows = new List<(string Kw, string Kind, int Cards, int Gaps, bool Code, string Status, string Examples)>();
foreach (var (kw, set) in byKeyword)
{
    var esc = Regex.Escape(kw);
    var withText = set.Where(parsed.ContainsKey).Select(n => (Name: n, P: parsed[n])).ToList();
    // An ability word labels a line: "Landfall — Whenever ...".
    var abilityWordLines = withText.Count(c => Regex.IsMatch(c.P.Text, $@"(?m)^{esc} —"));
    var isAbilityWord = abilityWordLines * 2 > withText.Count;
    var gapCards = withText.Where(c =>
    {
        if (isAbilityWord)
            return Regex.Matches(c.P.Text, $@"(?m)^{esc} — (?<rest>.+)$").Any(m => c.P.Gaps.Any(g => SameStart(g, m.Groups["rest"].Value)));
        return c.P.Gaps.Any(g => Regex.IsMatch(g, $@"(?<![\w-]){esc}(?![\w-])", RegexOptions.IgnoreCase));
    }).Select(c => c.Name).ToList();
    var code = InCode(kw);
    var status = isAbilityWord ? (gapCards.Count == 0 ? "supported" : gapCards.Count == withText.Count ? "UNSUPPORTED" : "PARTIAL")
        : !code ? "UNSUPPORTED" : gapCards.Count > 0 ? "PARTIAL" : "supported";
    var examples = string.Join("; ", (gapCards.Count > 0 ? gapCards : set.ToList()).Take(4));
    rows.Add((kw, isAbilityWord ? "ability word" : "keyword", set.Count, gapCards.Count, code, status, examples));
}

var shown = rows.Where(r => r.Cards >= min && (all || r.Status != "supported"))
    .OrderBy(r => r.Status switch { "UNSUPPORTED" => 0, "PARTIAL" => 1, _ => 2 })
    .ThenByDescending(r => r.Cards).ThenBy(r => r.Kw, StringComparer.OrdinalIgnoreCase).ToList();

Console.WriteLine($"keywords {rows.Count}: unsupported {rows.Count(r => r.Status == "UNSUPPORTED")}, " +
                  $"partial {rows.Count(r => r.Status == "PARTIAL")}, supported {rows.Count(r => r.Status == "supported")}");
Console.WriteLine($"{"status",-12} {"keyword",-28} {"kind",-12} {"cards",6} {"gaps",6}  examples");
foreach (var r in shown)
    Console.WriteLine($"{r.Status,-12} {r.Kw,-28} {r.Kind,-12} {r.Cards,6} {r.Gaps,6}  {r.Examples}");

if (tsv != null)
{
    File.WriteAllLines(tsv, ["status\tkeyword\tkind\tcards\tgap_cards\tin_code\texamples",
        .. shown.Select(r => $"{r.Status}\t{r.Kw}\t{r.Kind}\t{r.Cards}\t{r.Gaps}\t{r.Code}\t{r.Examples}")]);
    Console.WriteLine($"wrote {tsv}");
}
