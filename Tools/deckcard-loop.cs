// Works through deck_card_gaps.tsv (cards of the saved decks with text the game doesn't support, by the strict check in
// CardCoverage), one fresh Claude session per card (so each card starts with a clear context):
//   dotnet run --no-cache Tools/deckcard-loop.cs -- [-n MAX] [--card "Card Name"] [--model MODEL] [--quiet] [--dry-run]
// Before each card it rebuilds the list with Tools/deckcards.cs, so a card that an earlier fix happened to cover drops
// out (and gets its DeckCardTests case), and takes the top card not already done or skipped.
//   -n MAX              stop after this many cards
//   --card NAME         work on that card first (it must have gaps; may be one done or skipped before), then carry on down the list
//   --quiet             one line per tool call only (no tool-result previews)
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
bool dryRun = false, quiet = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "-n": max = int.Parse(args[++i]); break;
        case "--model": model = args[++i]; break;
        case "--card": first = args[++i]; break;
        case "--quiet": quiet = true; break;
        case "--dry-run": dryRun = true; break;
        case "--replay": replay = args[++i]; break;
        default: Console.Error.WriteLine($"unknown arg: {args[i]}"); return 2;
    }
}

if (replay != null)
{
    var replayStep = 0;
    foreach (var line in File.ReadLines(replay))
        try { foreach (var s in Trace(line, ref replayStep, quiet)) Console.WriteLine($"  {s}"); }
        catch (JsonException) { }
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

for (var count = 0; count < max; count++)
{
    Console.WriteLine();
    if (!dryRun)
    {
        if (!Rebuild(out _)) return 1;
        if (Dirty())
        {
            if (!Commit("Deck cards: update the list")) return 1;
            Step("the list was out of date: committed the update");
        }
    }
    var finished = File.ReadAllLines(done).Concat(File.ReadAllLines(skipped)).Select(l => l.Split('\t')[0]).ToHashSet(StringComparer.Ordinal);
    var all = ReadList();
    var rows = all.Where(r => !finished.Contains(r.Card)).ToList();
    Step($"{rows.Count} cards left to try; {all.Count - rows.Count} on the list were done in part or skipped before");
    foreach (var r in rows.Take(Math.Min(5, max - count))) Console.WriteLine($"      next up: {r.Card} ({r.Decks} decks): {Clip(string.Join(" | ", r.Gaps), 100)}");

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
    Console.WriteLine($"=== card {count + 1}{(max == int.MaxValue ? "" : $" of {max}")}: {card} (in {decks} decks, {gaps.Length} gaps), transcript {n}");
    foreach (var g in gaps) Console.WriteLine($"    {Clip(g, 160)}");

    var prompt = template.Replace("{{CARD}}", card).Replace("{{DECKS}}", decks)
        .Replace("{{GAPS}}", string.Join("\n", gaps.Select(g => $"- `{g}`")));
    if (dryRun) { Console.WriteLine(); Console.WriteLine(prompt); break; }
    File.Delete(resultFile);
    var log = Path.Combine(state, "logs", $"{n}.jsonl");
    Step($"starting agent (transcript: {log})");
    var sw = Stopwatch.StartNew();
    RunAgent(prompt, log);
    Step($"agent finished after {sw.Elapsed:hh\\:mm\\:ss}");

    var result = File.Exists(resultFile) ? (File.ReadLines(resultFile).FirstOrDefault() ?? "").Trim() : "";
    var verdict = result.Split(' ', 2)[0];
    var detail = result.Contains(' ') ? result.Split(' ', 2)[1].Replace('\t', ' ') : "";
    Step($"result: {(result == "" ? "<none>" : result)}");
    var diff = Run("git", "diff", "--shortstat").Out.Trim();
    if (diff != "") Step($"changes: {diff}");

    switch (verdict)
    {
        case "DONE":
            Step($"checking {card}: rebuilding the list, then tests and commit");
            if (!Rebuild(out var broken)) return 1;
            if (broken.Count > 0)
            {
                Console.Error.WriteLine($"  cards that were supported have gaps now; stopping with changes in place.\n{string.Join("\n", broken)}");
                return 1;
            }
            var after = ReadList();
            var left = after.FirstOrDefault(r => r.Card == card)?.Gaps ?? [];
            if (gaps.All(left.Contains))
            {
                Console.Error.WriteLine($"  agent said DONE but all of the card's gaps are still in {list}; stopping with changes in place.");
                return 1;
            }
            var covered = all.Select(r => r.Card).Except(after.Select(r => r.Card)).ToList();
            Step($"{card}: {(left.Length == 0 ? "fully supported" : $"{left.Length} gaps left")}; off the list: {(covered.Count == 0 ? "none" : string.Join(", ", covered))}");
            foreach (var g in left) Console.WriteLine($"      left: {Clip(g, 160)}");

            Step("verifying: dotnet test MagicTable/MagicTable.Tests");
            sw.Restart();
            var t = Run("dotnet", "test", "MagicTable/MagicTable.Tests");
            File.WriteAllText(Path.Combine(state, "logs", $"{n}.test.log"), t.Out);
            var testLine = t.Out.Split('\n').LastOrDefault(l => l.Contains("Passed!") || l.Contains("Failed!"))?.Trim() ?? "";
            Step($"tests {(t.Code == 0 ? "pass" : "FAIL")} in {sw.Elapsed.TotalSeconds:0}s {testLine}");
            if (t.Code != 0)
            {
                Console.Error.WriteLine($"  stopping with changes in place (see {state}/logs/{n}.test.log).");
                return 1;
            }
            List<string> message = [$"Deck card: {card}", detail == "" ? "(no summary)" : detail, $"Gaps before:\n{string.Join("\n", gaps)}"];
            if (left.Length > 0) message.Add($"Gaps left:\n{string.Join("\n", left)}");
            if (covered.Count > 0) message.Add($"Now fully supported: {string.Join(", ", covered)}");
            if (!Commit([.. message])) return 1;
            Step($"committed {Run("git", "rev-parse", "--short", "HEAD").Out.Trim()}");
            File.AppendAllText(done, $"{card}\t{decks}\t{(left.Length == 0 ? "full" : "partial")}\t{detail}\n");
            break;
        case "SKIP":
            if (Dirty())
            {
                Console.Error.WriteLine("  agent skipped but left changes behind; stopping.");
                return 1;
            }
            Step("tree is clean; recorded as skipped");
            File.AppendAllText(skipped, $"{card}\t{decks}\t{detail}\n");
            break;
        default:
            Console.Error.WriteLine($"  stopping: {(result == "" ? "agent wrote no result" : result)} (transcript: {log})");
            return 1;
    }
}
Step($"loop finished{(max == int.MaxValue ? "" : $" (-n {max})")} after {loopClock.Elapsed:hh\\:mm\\:ss}");
return 0;

void Step(string s) => Console.WriteLine($"[{loopClock.Elapsed:hh\\:mm\\:ss}] -- {s}");

List<Row> ReadList() => File.ReadAllLines(list).Select(l => l.Split('\t')).Where(r => r.Length == 3)
    .Select(r => new Row(r[0], r[1], r[2].Split(" | "))).ToList();

// Writes the list, DeckCards.txt and the card files anew. broken: cards that have a test and now have gaps.
bool Rebuild(out List<string> broken)
{
    Step("building the list (Tools/deckcards.cs)");
    var sw = Stopwatch.StartNew();
    var q = Run("dotnet", "run", "--no-cache", "Tools/deckcards.cs", "--", "--no-test");
    var lines = q.Out.Split('\n').Select(l => l.TrimEnd()).ToList();
    broken = lines.Where(l => l.Contains("HAD A TEST, NOW HAS GAPS")).ToList();
    // It also exits with 1 when a deck has a card the catalog doesn't know, with the list written all the same.
    if (!lines.Any(l => l.StartsWith("list -> ")))
    {
        Console.Error.WriteLine(Tail(q.Out, 30));
        Console.Error.WriteLine("deckcards failed; stopping.");
        return false;
    }
    Step($"list built in {sw.Elapsed.TotalSeconds:0}s: {lines.FirstOrDefault(l => l.StartsWith("decks "))}");
    foreach (var l in lines.Where(l => l.Contains("NOT IN THE CATALOG"))) Console.WriteLine($"    {l}");
    return true;
}

bool Commit(params string[] paragraphs)
{
    var add = Run("git", "add", "-A", "--", ".");
    var c = add.Code != 0 ? add : Run("git", ["commit", "-q", .. paragraphs.SelectMany(p => new[] { "-m", p })]);
    if (c.Code != 0) Console.Error.WriteLine($"  commit failed; stopping.\n{c.Out}");
    return c.Code == 0;
}

// Fresh session each time; streams events to the log and prints each step the agent takes as it happens.
void RunAgent(string prompt, string log)
{
    var psi = new ProcessStartInfo("claude") { RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, UseShellExecute = false };
    foreach (var a in new[] { "-p", prompt, "--permission-mode", "auto", "--output-format", "stream-json", "--verbose" }) psi.ArgumentList.Add(a);
    if (model != null) { psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(model); }
    using var p = Process.Start(psi)!;
    using var w = new StreamWriter(log) { AutoFlush = true };
    var clock = Stopwatch.StartNew();
    var step = 0;
    while (p.StandardOutput.ReadLine() is { } line)
    {
        w.WriteLine(line);
        try { foreach (var s in Trace(line, ref step, quiet)) Console.WriteLine($"  {clock.Elapsed:mm\\:ss} {s}"); }
        catch (JsonException) { }
    }
    p.WaitForExit();
}

static List<string> Trace(string line, ref int step, bool quiet)
{
    var output = new List<string>();
    using var doc = JsonDocument.Parse(line);
    var e = doc.RootElement;
    var type = Str(e, "type");
    if (type == "system" && Str(e, "subtype") == "init")
        output.Add($"session {Str(e, "session_id")} model={Str(e, "model")}");
    else if (type == "assistant" && e.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var content))
    {
        foreach (var part in content.EnumerateArray())
        {
            var pt = Str(part, "type");
            if (pt == "tool_use")
            {
                step++;
                var input = part.GetProperty("input");
                var what = Str(input, "command") ?? Str(input, "file_path") ?? Str(input, "pattern") ?? Str(input, "prompt") ?? "";
                var desc = Str(input, "description");
                output.Add($"#{step} > {Str(part, "name")}{(desc != null ? $" ({Clip(desc, 80)})" : "")}: {Clip(what, 160)}");
            }
            else if (pt == "text" && (Str(part, "text") ?? "").Trim() is { Length: > 0 } text)
                output.Add($"says: {Clip(text, 300)}");
        }
    }
    else if (type == "user" && !quiet && e.TryGetProperty("message", out var um) && um.TryGetProperty("content", out var uc)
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
            output.Add($"   {(isError ? "!! error" : "<-")} {preview}{(lines.Length > 1 ? $"  [{lines.Length} lines]" : "")}");
        }
    }
    else if (type == "result")
    {
        var turns = e.TryGetProperty("num_turns", out var nt) ? nt.ToString() : "?";
        var cost = e.TryGetProperty("total_cost_usd", out var tc) ? tc.ToString() : "0";
        output.Add($"[{Str(e, "subtype")}] turns={turns} tool calls={step} cost=${cost}");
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
