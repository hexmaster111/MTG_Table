// Works through deck_card_gaps.tsv (cards of the saved decks with text the game doesn't support, by the strict check in
// CardCoverage), one fresh Claude session per card (so each card starts with a clear context):
//   dotnet run --no-cache Tools/deckcard-loop.cs -- [-n MAX] [--card "Card Name"] [--model MODEL] [--max-usage PCT] [--verbose] [--dry-run]
// Before each card it rebuilds the list with Tools/deckcards.cs, so a card that an earlier fix happened to cover drops
// out (and gets its DeckCardTests case), and takes the top card not already done or skipped.
//   -n MAX              stop after this many cards
//   --card NAME         work on that card first (it must have gaps; may be one done or skipped before), then carry on down the list
//   --max-usage PCT     start no more cards once the 5-hour or weekly usage limit is PCT percent used (default 80; 100 = never
//                       stop for it). A card already being worked on is finished, so leave room for one (about 5% of the 5 hours)
//   --verbose           every tool call with a preview of its result, not only what the agent says, errors and test results
//   --dry-run           print the next card's prompt from the list as it is now, without starting an agent (dirty tree ok)
//   --replay LOG.jsonl  print the steps of a finished run's transcript, the same way they're shown live, and exit
// Per card the agent supports what it can (or skips it) and writes .deckcard-loop/result. Then the harness:
//   DONE -> runs Tools/deckcards.cs again: at least one of the card's gaps has to be gone, and no card that had a test may
//           have gaps now. Then runs the unit tests itself, commits (with the updated list and DeckCards.txt) and adds the
//           card to .deckcard-loop/done.tsv, as "full" or "partial"
//   SKIP -> checks the tree is still clean, adds the card to .deckcard-loop/skipped.tsv, carries on
//   FAIL / no result / a check fails -> stops, leaving the changes in place to look at
// A card in done.tsv or skipped.tsv is never picked again (delete its line, or name it with --card, to retry it).
// Needs a clean working tree to start, untracked files too: each commit takes in everything, so it holds exactly one card.
// (If the list was out of date, bringing it up to date is a commit of its own.)
// Full transcripts: .deckcard-loop/logs/<n>.jsonl. Needs claude, git and dotnet on the PATH, and AllPrintings.sqlite.
using System.Diagnostics;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
var root = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, ".."));
Directory.SetCurrentDirectory(root);

var max = int.MaxValue;
string? model = null, first = null, replay = null;
bool dryRun = false, verbose = false;
var maxUsage = 90.0;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "-n": max = int.Parse(args[++i]); break;
        case "--model": model = args[++i]; break;
        case "--card": first = args[++i]; break;
        case "--verbose": verbose = true; break;
        case "--max-usage": maxUsage = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--dry-run": dryRun = true; break;
        case "--replay": replay = args[++i]; break;
        default: Console.Error.WriteLine($"unknown arg: {args[i]}"); return 2;
    }
}

// How full each usage limit is, from the agent's own event stream (so it includes whatever else uses the account).
var usage = new Dictionary<string, Limit>();
var live = !Console.IsOutputRedirected;
var status = "";

if (replay != null)
{
    var replayStep = 0;
    foreach (var line in File.ReadLines(replay)) Show(line, ref replayStep, "");
    Print($"usage at the end: {UsageText(false)}");
    return 0;
}

const string state = ".deckcard-loop", list = "deck_card_gaps.tsv";
Directory.CreateDirectory(Path.Combine(state, "logs"));
string done = Path.Combine(state, "done.tsv"), skipped = Path.Combine(state, "skipped.tsv"), resultFile = Path.Combine(state, "result");
foreach (var f in new[] { done, skipped }) if (!File.Exists(f)) File.WriteAllText(f, "");

// Untracked files count: "git add -A" would put them in the first card's commit.
bool Dirty() => Run("git", "status", "--porcelain").Out.Trim().Length > 0;

if (!dryRun && Dirty())
{
    Console.Error.WriteLine("Working tree has uncommitted changes or untracked files; commit or stash them first so each card gets its own commit.");
    return 1;
}
var template = File.ReadAllText("Tools/deckcard-loop-prompt.md");
var loopClock = Stopwatch.StartNew();
int full = 0, partial = 0, skips = 0;

for (var count = 0; count < max; count++)
{
    if (!dryRun)
    {
        if (!Rebuild(out _)) return 1;
        if (Dirty())
        {
            if (!Commit("Deck cards: update the list")) return 1;
            Print("the list was out of date: committed the update");
        }
    }
    var finished = File.ReadAllLines(done).Concat(File.ReadAllLines(skipped)).Select(l => l.Split('\t')[0]).ToHashSet(StringComparer.Ordinal);
    var all = ReadList();
    var rows = all.Where(r => !finished.Contains(r.Card)).ToList();
    var row = first != null ? all.FirstOrDefault(r => r.Card.Equals(first, StringComparison.OrdinalIgnoreCase)) : rows.FirstOrDefault();
    if (first != null && row == null)
    {
        Console.Error.WriteLine($"\"{first}\" isn't in {list} (no gaps, or not in a saved deck).");
        return 1;
    }
    first = null;
    if (row == null) { Console.WriteLine("Nothing left to do."); break; }

    var (decks, card, gaps) = row;
    // Not the count of finished cards: a retried card must not overwrite an earlier transcript.
    var n = Directory.GetFiles(Path.Combine(state, "logs"), "*.jsonl")
        .Select(f => int.TryParse(Path.GetFileNameWithoutExtension(f), out var k) ? k : 0).DefaultIfEmpty(0).Max() + 1;
    Console.WriteLine();
    Print($"=== Card {count + 1}{(max == int.MaxValue ? "" : $" of {max}")}: {card} ===", ConsoleColor.Cyan);
    Print($"in {decks} decks; {rows.Count} cards left to try; transcript {n}");
    foreach (var g in gaps) Print($"gap {Clip(g, 160)}");
    Console.WriteLine();

    var prompt = template.Replace("{{CARD}}", card).Replace("{{DECKS}}", decks)
        .Replace("{{GAPS}}", string.Join("\n", gaps.Select(g => $"- `{g}`")));
    if (dryRun) { Console.WriteLine(); Console.WriteLine(prompt); break; }
    File.Delete(resultFile);
    var log = Path.Combine(state, "logs", $"{n}.jsonl");
    var sw = Stopwatch.StartNew();
    var ranAgent = RunAgent(prompt, log);
    if (!ranAgent)
    {
        Print($"Stopped before {card}: {OverLimit()}.", ConsoleColor.Yellow);
        if (Dirty()) Print("The agent had already changed files; look at git status before the next run.", ConsoleColor.Red);
        break;
    }
    Console.WriteLine();

    var result = File.Exists(resultFile) ? (File.ReadLines(resultFile).FirstOrDefault() ?? "").Trim() : "";
    var verdict = result.Split(' ', 2)[0];
    var detail = result.Contains(' ') ? result.Split(' ', 2)[1].Replace('\t', ' ') : "";
    if (result != "") Print(result, verdict == "DONE" ? ConsoleColor.Green : ConsoleColor.Yellow);
    var diff = Run("git", "diff", "--shortstat").Out.Trim();
    if (diff != "") Print($"changes: {diff}");

    switch (verdict)
    {
        case "DONE":
            if (!Rebuild(out var broken)) return 1;
            if (broken.Count > 0)
            {
                Console.Error.WriteLine($"cards that were supported have gaps now; stopping with changes in place.\n{string.Join("\n", broken)}");
                return 1;
            }
            var after = ReadList();
            var left = after.FirstOrDefault(r => r.Card == card)?.Gaps ?? [];
            if (gaps.All(left.Contains))
            {
                Console.Error.WriteLine($"agent said DONE but all of the card's gaps are still in {list}; stopping with changes in place.");
                return 1;
            }
            var covered = all.Select(r => r.Card).Except(after.Select(r => r.Card)).ToList();
            Print($"{card}: {(left.Length == 0 ? "fully supported" : $"{left.Length} gaps left")}; off the list: {(covered.Count == 0 ? "none" : string.Join(", ", covered))}");
            foreach (var g in left) Print($"left {Clip(g, 160)}");

            Status("running all the tests...");
            sw.Restart();
            var t = Run("dotnet", "test", "MagicTable/MagicTable.Tests");
            File.WriteAllText(Path.Combine(state, "logs", $"{n}.test.log"), t.Out);
            var testLine = t.Out.Split('\n').LastOrDefault(l => l.Contains("Passed!") || l.Contains("Failed!"))?.Trim() ?? "";
            Print($"tests {(t.Code == 0 ? "pass" : "FAIL")} in {sw.Elapsed.TotalSeconds:0}s {testLine}", t.Code == 0 ? null : ConsoleColor.Red);
            if (t.Code != 0)
            {
                Console.Error.WriteLine($"stopping with changes in place (see {state}/logs/{n}.test.log).");
                return 1;
            }
            List<string> message = [$"Deck card: {card}", detail == "" ? "(no summary)" : detail, $"Gaps before:\n{string.Join("\n", gaps)}"];
            if (left.Length > 0) message.Add($"Gaps left:\n{string.Join("\n", left)}");
            if (covered.Count > 0) message.Add($"Now fully supported: {string.Join(", ", covered)}");
            if (!Commit([.. message])) return 1;
            Print($"committed {Run("git", "rev-parse", "--short", "HEAD").Out.Trim()}");
            File.AppendAllText(done, $"{card}\t{decks}\t{(left.Length == 0 ? "full" : "partial")}\t{detail}\n");
            if (left.Length == 0) full++; else partial++;
            break;
        case "SKIP":
            if (Dirty())
            {
                Console.Error.WriteLine("agent skipped but left changes behind; stopping.");
                return 1;
            }
            File.AppendAllText(skipped, $"{card}\t{decks}\t{detail}\n");
            skips++;
            break;
        default:
            Console.Error.WriteLine($"stopping: {(result == "" ? "agent wrote no result" : result)} (transcript: {log})");
            return 1;
    }
    Print($"usage: {UsageText()}");
    Console.WriteLine();
    if (count + 1 < max && OverLimit() is { } over)
    {
        Print($"Stopping here: {over}.", ConsoleColor.Yellow);
        break;
    }
}
if (!dryRun) Print($"Finished in {Time(loopClock.Elapsed)}: {full} cards fully supported, {partial} in part, {skips} skipped.");
return 0;

// A line of output, above the status line if there is one.
void Print(string s, ConsoleColor? color = null)
{
    Status("");
    if (color is { } c) Console.ForegroundColor = c;
    Console.WriteLine(s);
    if (color != null) Console.ResetColor();
}

// The one line at the bottom that is written over as things go on. Not shown when the output goes to a file.
void Status(string s)
{
    if (!live || s == status) return;
    s = Clip(s, Math.Max(20, Console.WindowWidth - 2));
    Console.Write($"\r{s.PadRight(status.Length)}{(s == "" ? "\r" : "")}");
    status = s;
}

void Show(string line, ref int step, string time)
{
    try
    {
        ReadUsage(line);
        foreach (var (text, color) in Trace(line, ref step, verbose)) Print($"  {time}{text}", color);
    }
    catch (JsonException) { }
}

void ReadUsage(string line)
{
    if (!line.Contains("\"rate_limit_event\"")) return;
    using var doc = JsonDocument.Parse(line);
    if (Str(doc.RootElement, "type") != "rate_limit_event" || !doc.RootElement.TryGetProperty("rate_limit_info", out var info)
        || !info.TryGetProperty("unifiedWindows", out var windows) || windows.ValueKind != JsonValueKind.Object) return;
    foreach (var w in windows.EnumerateObject())
        if (w.Value.TryGetProperty("utilization", out var u) && u.ValueKind == JsonValueKind.Number
            && w.Value.TryGetProperty("resetsAt", out var at) && at.ValueKind == JsonValueKind.Number)
            usage[w.Name] = new Limit(Math.Round(u.GetDouble() * 100, 1), DateTimeOffset.FromUnixTimeSeconds(at.GetInt64()).ToLocalTime());
}

// A limit that has been reset since it was read says nothing any more.
IEnumerable<KeyValuePair<string, Limit>> Limits(bool current = true) => usage.Where(l => !current || l.Value.Resets > DateTimeOffset.Now);

string UsageText(bool current = true) =>
    Limits(current).Any() ? string.Join(", ", Limits(current).Select(l => $"{LimitName(l.Key)} {l.Value.Percent:0.#}%")) : "unknown";

// Why no more cards should be started, or null.
string? OverLimit() => maxUsage >= 100 ? null : Limits().Where(l => l.Value.Percent >= maxUsage).OrderByDescending(l => l.Value.Resets)
    .Select(l => $"the {LimitName(l.Key)} limit is {l.Value.Percent:0.#}% used (stops at {maxUsage:0.#}%); it resets {l.Value.Resets:ddd h:mm tt}")
    .FirstOrDefault();

List<Row> ReadList() => File.ReadAllLines(list).Select(l => l.Split('\t')).Where(r => r.Length == 3)
    .Select(r => new Row(r[0], r[1], r[2].Split(" | "))).ToList();

// Writes the list, DeckCards.txt and the card files anew. broken: cards that have a test and now have gaps.
bool Rebuild(out List<string> broken)
{
    Status("building the list of cards...");
    var q = Run("dotnet", "run", "--no-cache", "Tools/deckcards.cs", "--", "--no-test");
    var lines = q.Out.Split('\n').Select(l => l.TrimEnd()).ToList();
    broken = lines.Where(l => l.Contains("HAD A TEST, NOW HAS GAPS")).ToList();
    // It also exits with 1 when a deck has a card the catalog doesn't know, with the list written all the same.
    if (!lines.Any(l => l.StartsWith("list -> ")))
    {
        Status("");
        Console.Error.WriteLine(Tail(q.Out, 30));
        Console.Error.WriteLine("deckcards failed; stopping.");
        return false;
    }
    Status("");
    foreach (var l in lines.Where(l => l.Contains("NOT IN THE CATALOG"))) Print(l, ConsoleColor.Yellow);
    return true;
}

bool Commit(params string[] paragraphs)
{
    var add = Run("git", "add", "-A", "--", ".");
    var c = add.Code != 0 ? add : Run("git", ["commit", "-q", .. paragraphs.SelectMany(p => new[] { "-m", p })]);
    if (c.Code != 0) Console.Error.WriteLine($"commit failed; stopping.\n{c.Out}");
    return c.Code == 0;
}

// Fresh session each time; streams events to the log and shows what the agent does as it happens.
// False if it was stopped right away because a usage limit is over --max-usage: the first reading comes within seconds.
bool RunAgent(string prompt, string log)
{
    var psi = new ProcessStartInfo("claude") { RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, UseShellExecute = false };
    foreach (var a in new[] { "-p", prompt, "--permission-mode", "auto", "--output-format", "stream-json", "--verbose" }) psi.ArgumentList.Add(a);
    if (model != null) { psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(model); }
    using var p = Process.Start(psi)!;
    using var w = new StreamWriter(log) { AutoFlush = true };
    var clock = Stopwatch.StartNew();
    var step = 0;
    var checkedUsage = false;
    while (p.StandardOutput.ReadLine() is { } line)
    {
        w.WriteLine(line);
        Show(line, ref step, $"{Time(clock.Elapsed)}  ");
        if (!checkedUsage && usage.Count > 0 && line.Contains("\"rate_limit_event\""))
        {
            checkedUsage = true;
            if (OverLimit() != null)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit();
                Status("");
                return false;
            }
        }
        Status($"  {Time(clock.Elapsed)}  working, {step} steps, usage: {UsageText()}");
    }
    p.WaitForExit();
    Status("");
    if (!checkedUsage && maxUsage < 100) Print("no usage reading from this agent, so --max-usage can't be checked", ConsoleColor.Yellow);
    return true;
}

static string LimitName(string key) => key switch { "five_hour" => "5-hour", "seven_day" => "weekly", _ => key.Replace('_', ' ') };

static string Time(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{t:mm\\:ss}";

static List<(string Text, ConsoleColor? Color)> Trace(string line, ref int step, bool verbose)
{
    var output = new List<(string Text, ConsoleColor? Color)>();
    using var doc = JsonDocument.Parse(line);
    var e = doc.RootElement;
    var type = Str(e, "type");
    if (type == "system" && Str(e, "subtype") == "init")
    {
        if (verbose) output.Add(($"session {Str(e, "session_id")} model={Str(e, "model")}", null));
    }
    else if (type == "assistant" && e.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var content))
    {
        foreach (var part in content.EnumerateArray())
        {
            var pt = Str(part, "type");
            if (pt == "tool_use")
            {
                step++;
                if (!verbose) continue;
                var input = part.GetProperty("input");
                var what = Str(input, "command") ?? Str(input, "file_path") ?? Str(input, "pattern") ?? Str(input, "prompt") ?? "";
                var desc = Str(input, "description");
                output.Add(($"#{step} > {Str(part, "name")}{(desc != null ? $" ({Clip(desc, 80)})" : "")}: {Clip(what, 160)}", ConsoleColor.DarkGray));
            }
            else if (pt == "text" && (Str(part, "text") ?? "").Trim() is { Length: > 0 } text)
                output.Add((Clip(text, 300), null));
        }
    }
    else if (type == "user" && e.TryGetProperty("message", out var um) && um.TryGetProperty("content", out var uc)
             && uc.ValueKind == JsonValueKind.Array)
    {
        foreach (var part in uc.EnumerateArray())
        {
            if (Str(part, "type") != "tool_result") continue;
            var isError = part.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
            var text = part.TryGetProperty("content", out var rc)
                ? rc.ValueKind == JsonValueKind.String ? rc.GetString() ?? ""
                : string.Join(" ", rc.EnumerateArray().Select(x => Str(x, "text") ?? ""))
                : "";
            var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var preview = lines.Length == 0 ? "(no output)" : Clip(lines[^1], 140);
            var tests = lines.LastOrDefault(l => l.StartsWith("Passed!") || l.StartsWith("Failed!"));
            if (verbose) output.Add(($"   {(isError ? "!! error" : "<-")} {preview}{(lines.Length > 1 ? $"  [{lines.Length} lines]" : "")}", isError ? ConsoleColor.Red : ConsoleColor.DarkGray));
            else if (tests != null) output.Add(($"tests: {Clip(tests, 100)}", tests[0] == 'F' ? ConsoleColor.Red : ConsoleColor.Green));
            else if (isError) output.Add(($"error: {preview}", ConsoleColor.Red));
        }
    }
    else if (type == "result")
    {
        var turns = e.TryGetProperty("num_turns", out var nt) ? nt.ToString() : "?";
        var cost = e.TryGetProperty("total_cost_usd", out var tc) && tc.ValueKind == JsonValueKind.Number ? tc.GetDouble() : 0;
        output.Add((FormattableString.Invariant($"agent finished: {Str(e, "subtype")}, {turns} turns, {step} steps, ${cost:0.00}"), null));
    }
    return output;
}

static string? Str(JsonElement e, string name) =>
    e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

static string Clip(string s, int n)
{
    s = s.Replace("\r", "").Replace('\n', ' ');
    return s.Length <= n ? s : s[..n] + "…";
}

static string Tail(string s, int lines) => string.Join("\n", s.Split('\n').TakeLast(lines));

// Runs a command to completion in the repo root, stdout and stderr together.
static (int Code, string Out) Run(string file, params string[] args)
{
    var psi = new ProcessStartInfo(file)
    {
        RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
    };
    foreach (var a in args) psi.ArgumentList.Add(a);
    using var p = Process.Start(psi)!;
    var sb = new StringBuilder();
    var gate = new object();
    p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (gate) sb.AppendLine(e.Data); };
    p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (gate) sb.AppendLine(e.Data); };
    p.BeginOutputReadLine();
    p.BeginErrorReadLine();
    p.WaitForExit();
    return (p.ExitCode, sb.ToString());
}

record Row(string Decks, string Card, string[] Gaps);
record Limit(double Percent, DateTimeOffset Resets);
