// Works through the cards in the saved decks that the rules engine can't fully run, one fresh Claude session per card
// (so each card starts with a clear context):
//   dotnet run --no-cache Tools/card-loop.cs -- [-n MAX_CARDS] [--model MODEL] [--card "Card Name"] [--dry-run]
// Before each card it rebuilds the queue with Tools/deckgaps.cs (cards in Storage/Decks with gaps, most-played first),
// so a card that an earlier fix happened to cover drops out, and takes the top card not already done or skipped.
// --card: work on that card first (it must still have gaps), then carry on down the queue.
// --dry-run: build the queue and print the next card's prompt, without starting an agent (works on a dirty tree).
// Per card the agent makes what it can of the card work (or skips it) and writes .card-loop/result. Then the harness:
//   DONE -> re-runs the unit tests itself; on pass commits the change and adds the card to .card-loop/done.tsv
//   SKIP -> checks the tree is still clean, adds the card to .card-loop/skipped.tsv, carries on
//   FAIL / no result / tests fail -> stops, leaving the changes in place to look at
// A card in done.tsv or skipped.tsv is never picked again (delete its line to retry it).
// Needs a clean working tree (tracked files) to start, so each commit holds exactly one card.
// Full transcripts: .card-loop/logs/<n>.jsonl. Needs claude, git and dotnet on the PATH; nothing else.
using System.Diagnostics;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
var root = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, ".."));
Directory.SetCurrentDirectory(root);

var max = int.MaxValue;
string? model = null, first = null;
var dryRun = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "-n": max = int.Parse(args[++i]); break;
        case "--model": model = args[++i]; break;
        case "--card": first = args[++i]; break;
        case "--dry-run": dryRun = true; break;
        default: Console.Error.WriteLine($"unknown arg: {args[i]}"); return 2;
    }
}

const string state = ".card-loop";
Directory.CreateDirectory(Path.Combine(state, "logs"));
string done = Path.Combine(state, "done.tsv"), skipped = Path.Combine(state, "skipped.tsv");
string queue = Path.Combine(state, "queue.tsv"), resultFile = Path.Combine(state, "result");
foreach (var f in new[] { done, skipped }) if (!File.Exists(f)) File.WriteAllText(f, "");

bool Dirty() => Run("git", "status", "--porcelain", "--untracked-files=no").Out.Trim().Length > 0;
string Untracked() => Run("git", "ls-files", "--others", "--exclude-standard").Out;

if (!dryRun && Dirty())
{
    Console.Error.WriteLine("Working tree has uncommitted changes; commit or stash them first so each card gets its own commit.");
    return 1;
}
var untrackedBefore = Untracked();
var template = File.ReadAllText("Tools/card-loop-prompt.md");

for (var count = 0; count < max; count++)
{
    var finished = File.ReadAllLines(done).Concat(File.ReadAllLines(skipped))
        .Select(l => l.Split('\t')[0]).ToHashSet(StringComparer.Ordinal);
    Console.WriteLine();
    Console.WriteLine("--- building the queue (Tools/deckgaps.cs)");
    var q = Run("dotnet", "run", "--no-cache", "Tools/deckgaps.cs", "--", "--tsv", queue);
    if (q.Code != 0)
    {
        Console.Error.WriteLine(Tail(q.Out, 30));
        Console.Error.WriteLine("deckgaps failed; stopping.");
        return 1;
    }
    var rows = File.ReadAllLines(queue).Select(l => l.Split('\t')).Where(r => r.Length == 3 && !finished.Contains(r[1])).ToList();
    Console.WriteLine($"    {rows.Count} cards left");
    var row = first != null ? rows.FirstOrDefault(r => r[1].Equals(first, StringComparison.OrdinalIgnoreCase)) : rows.FirstOrDefault();
    if (first != null && row == null)
    {
        Console.Error.WriteLine($"\"{first}\" isn't in the queue (no gaps, not in a saved deck, or already done/skipped).");
        return 1;
    }
    first = null;
    if (row == null) { Console.WriteLine("Queue is empty."); break; }

    var (decks, card, gapCell) = (row[0], row[1], row[2]);
    var gaps = gapCell.Split(" | ");
    var n = finished.Count + 1;
    Console.WriteLine($"=== [{n}] {card} (in {decks} decks, {gaps.Length} gaps)");
    foreach (var g in gaps) Console.WriteLine($"    {Clip(g, 160)}");

    var prompt = template.Replace("{{CARD}}", card).Replace("{{DECKS}}", decks)
        .Replace("{{GAPS}}", string.Join("\n", gaps.Select(g => $"- `{g}`")));
    if (dryRun) { Console.WriteLine(); Console.WriteLine(prompt); break; }
    File.Delete(resultFile);
    var log = Path.Combine(state, "logs", $"{n}.jsonl");
    RunAgent(prompt, log);

    var result = File.Exists(resultFile) ? (File.ReadLines(resultFile).FirstOrDefault() ?? "").Trim() : "";
    var verdict = result.Split(' ', 2)[0];
    var detail = result.Contains(' ') ? result.Split(' ', 2)[1] : "";
    Console.WriteLine($"  result: {(result == "" ? "<none>" : result)}");

    switch (verdict)
    {
        case "DONE":
            Console.WriteLine("  verifying: dotnet test");
            var t = Run("dotnet", "test", "MagicTable/MagicTable.Tests");
            File.WriteAllText(Path.Combine(state, "logs", $"{n}.test.log"), t.Out);
            if (t.Code != 0)
            {
                Console.Error.WriteLine($"  tests FAIL (see {state}/logs/{n}.test.log); stopping with changes in place.");
                return 1;
            }
            Run("git", "add", "-A", "--", ".");
            var c = Run("git", "commit", "-q", "-m", $"Card: {card}", "-m", detail == "" ? "(no summary)" : detail, "-m", $"Gaps: {string.Join("\n", gaps)}");
            if (c.Code != 0)
            {
                Console.Error.WriteLine($"  commit failed; stopping.\n{c.Out}");
                return 1;
            }
            Console.WriteLine($"  committed {Run("git", "rev-parse", "--short", "HEAD").Out.Trim()}");
            File.AppendAllText(done, $"{card}\t{decks}\t{detail}\n");
            break;
        case "SKIP":
            if (Dirty() || Untracked() != untrackedBefore)
            {
                Console.Error.WriteLine("  agent skipped but left changes behind; stopping.");
                return 1;
            }
            File.AppendAllText(skipped, $"{card}\t{decks}\t{detail}\n");
            break;
        default:
            Console.Error.WriteLine($"  stopping: {(result == "" ? "agent wrote no result" : result)} (transcript: {log})");
            return 1;
    }
}
return 0;

// Fresh session each time; streams events to the log and prints a one-line trace of each step.
void RunAgent(string prompt, string log)
{
    var psi = new ProcessStartInfo("claude") { RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, UseShellExecute = false };
    foreach (var a in new[] { "-p", prompt, "--permission-mode", "auto", "--output-format", "stream-json", "--verbose" }) psi.ArgumentList.Add(a);
    if (model != null) { psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(model); }
    using var p = Process.Start(psi)!;
    using var w = new StreamWriter(log) { AutoFlush = true };
    while (p.StandardOutput.ReadLine() is { } line)
    {
        w.WriteLine(line);
        try { foreach (var s in Trace(line)) Console.WriteLine(s); }
        catch (JsonException) { }
    }
    p.WaitForExit();
}

static IEnumerable<string> Trace(string line)
{
    using var doc = JsonDocument.Parse(line);
    var e = doc.RootElement;
    var type = Str(e, "type");
    if (type == "assistant" && e.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var content))
    {
        foreach (var part in content.EnumerateArray())
        {
            if (Str(part, "type") == "tool_use")
            {
                var input = part.GetProperty("input");
                var what = Str(input, "command") ?? Str(input, "file_path") ?? Str(input, "pattern") ?? "";
                yield return $"  > {Str(part, "name")} {Clip(what, 120)}";
            }
            else if (Str(part, "type") == "text") yield return $"  {Clip(Str(part, "text") ?? "", 200)}";
        }
    }
    else if (type == "result")
    {
        var turns = e.TryGetProperty("num_turns", out var nt) ? nt.ToString() : "?";
        var cost = e.TryGetProperty("total_cost_usd", out var tc) ? tc.ToString() : "0";
        yield return $"  [{Str(e, "subtype")}] turns={turns} cost=${cost}";
    }
}

static string? Str(JsonElement e, string name) =>
    e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

static string Clip(string s, int n)
{
    s = s.Replace("\r", "").Replace('\n', ' ');
    return s.Length <= n ? s : s[..n];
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
