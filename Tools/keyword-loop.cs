// Works through the MTGJSON keywords the rules engine doesn't support, one fresh Claude session per keyword
// (so each keyword starts with a clear context):
//   dotnet run --no-cache Tools/keyword-loop.cs -- [-n MAX] [--min CARDS] [--unsupported-only] [--keyword "Name"]
//                                                  [--model MODEL] [--quiet] [--dry-run]
// Before each keyword it rebuilds the queue with Tools/unsupported_keywords.cs (UNSUPPORTED first, then PARTIAL, most
// cards first), so a keyword an earlier fix happened to cover drops out, and takes the top one not already done/skipped.
//   --min N             skip keywords on fewer than N paper cards (default 1)
//   --unsupported-only  leave PARTIAL keywords alone
//   --keyword NAME      work on that keyword first (it must still be in the queue), then carry on down the queue
//   --quiet             one line per tool call only (no tool-result previews)
//   --dry-run           build the queue and print the next keyword's prompt, without starting an agent (dirty tree ok)
//   --replay LOG.jsonl  print the steps of a finished run's transcript, the same way they're shown live, and exit
// Per keyword the agent supports what it can (or skips it) and writes .keyword-loop/result. Then the harness:
//   DONE -> re-runs the unit tests itself; on pass commits and adds the keyword to .keyword-loop/done.tsv
//   SKIP -> checks the tree is still clean, adds the keyword to .keyword-loop/skipped.tsv, carries on
//   FAIL / no result / tests fail -> stops, leaving the changes in place to look at
// After a DONE, the next queue rebuild reports the keyword's new status (supported / PARTIAL / UNSUPPORTED).
// A keyword in done.tsv or skipped.tsv is never picked again (delete its line to retry it).
// Needs a clean working tree (tracked files) to start, so each commit holds exactly one keyword.
// Full transcripts: .keyword-loop/logs/<n>.jsonl. Needs claude, git and dotnet on the PATH.
using System.Diagnostics;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
var root = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, ".."));
Directory.SetCurrentDirectory(root);

var max = int.MaxValue;
var min = 1;
string? model = null, first = null, replay = null;
bool dryRun = false, unsupportedOnly = false, quiet = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "-n": max = int.Parse(args[++i]); break;
        case "--min": min = int.Parse(args[++i]); break;
        case "--model": model = args[++i]; break;
        case "--keyword": first = args[++i]; break;
        case "--unsupported-only": unsupportedOnly = true; break;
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

const string state = ".keyword-loop";
Directory.CreateDirectory(Path.Combine(state, "logs"));
string done = Path.Combine(state, "done.tsv"), skipped = Path.Combine(state, "skipped.tsv");
string queue = Path.Combine(state, "queue.tsv"), resultFile = Path.Combine(state, "result");
foreach (var f in new[] { done, skipped }) if (!File.Exists(f)) File.WriteAllText(f, "");

bool Dirty() => Run("git", "status", "--porcelain", "--untracked-files=no").Out.Trim().Length > 0;
string Untracked() => Run("git", "ls-files", "--others", "--exclude-standard").Out;

if (!dryRun && Dirty())
{
    Console.Error.WriteLine("Working tree has uncommitted changes; commit or stash them first so each keyword gets its own commit.");
    return 1;
}
var untrackedBefore = Untracked();
var template = File.ReadAllText("Tools/keyword-loop-prompt.md");
var loopClock = Stopwatch.StartNew();
string? lastDone = null;

for (var count = 0; count < max; count++)
{
    var finished = File.ReadAllLines(done).Concat(File.ReadAllLines(skipped))
        .Select(l => l.Split('\t')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
    Console.WriteLine();
    Step("building the queue (Tools/unsupported_keywords.cs --all)");
    var sw = Stopwatch.StartNew();
    var q = Run("dotnet", "run", "--no-cache", "Tools/unsupported_keywords.cs", "--", "--all", "--min", min.ToString(), "--tsv", queue);
    if (q.Code != 0)
    {
        Console.Error.WriteLine(Tail(q.Out, 30));
        Console.Error.WriteLine("unsupported_keywords failed; stopping.");
        return 1;
    }
    // status, keyword, kind, cards, gap_cards, in_code, examples
    var all = File.ReadAllLines(queue).Skip(1).Select(l => l.Split('\t')).Where(r => r.Length == 7).ToList();
    var summary = q.Out.Split('\n').FirstOrDefault(l => l.StartsWith("keywords ")) ?? "";
    Step($"queue built in {sw.Elapsed.TotalSeconds:0}s: {summary.Trim()}");
    if (lastDone != null)
    {
        var now = all.FirstOrDefault(r => r[1].Equals(lastDone, StringComparison.OrdinalIgnoreCase));
        Step($"previous keyword \"{lastDone}\" is now: {(now == null ? "not listed" : $"{now[0]} ({now[4]} gap cards, in code: {now[5]})")}");
        lastDone = null;
    }
    var rows = all.Where(r => r[0] != "supported" && (!unsupportedOnly || r[0] == "UNSUPPORTED") && !finished.Contains(r[1])).ToList();
    Step($"{rows.Count} keywords left ({rows.Count(r => r[0] == "UNSUPPORTED")} unsupported, {rows.Count(r => r[0] == "PARTIAL")} partial); " +
         $"{finished.Count} done or skipped before");
    foreach (var r in rows.Take(5)) Console.WriteLine($"      next up: {r[0],-11} {r[1]} ({r[3]} cards)");

    var row = first != null ? rows.FirstOrDefault(r => r[1].Equals(first, StringComparison.OrdinalIgnoreCase)) : rows.FirstOrDefault();
    if (first != null && row == null)
    {
        Console.Error.WriteLine($"\"{first}\" isn't in the queue (supported already, under --min, or already done/skipped).");
        return 1;
    }
    first = null;
    if (row == null) { Console.WriteLine("Queue is empty."); break; }

    var (status, keyword, kind, cards, gapCards, inCode, examples) = (row[0], row[1], row[2], row[3], row[4], row[5], row[6]);
    var n = finished.Count + 1;
    Console.WriteLine();
    Console.WriteLine($"=== [{n}] {keyword} ({status}, {kind}, {cards} cards, {gapCards} with parser gaps, named in code: {inCode})");
    Console.WriteLine($"    examples: {examples}");

    var prompt = template.Replace("{{KEYWORD}}", keyword).Replace("{{STATUS}}", status).Replace("{{KIND}}", kind)
        .Replace("{{CARDS}}", cards).Replace("{{GAPCARDS}}", gapCards).Replace("{{INCODE}}", inCode).Replace("{{EXAMPLES}}", examples);
    if (dryRun) { Console.WriteLine(); Console.WriteLine(prompt); break; }
    File.Delete(resultFile);
    var log = Path.Combine(state, "logs", $"{n}.jsonl");
    Step($"starting agent (transcript: {log})");
    sw.Restart();
    RunAgent(prompt, log);
    Step($"agent finished after {sw.Elapsed:mm\\:ss}");

    var result = File.Exists(resultFile) ? (File.ReadLines(resultFile).FirstOrDefault() ?? "").Trim() : "";
    var verdict = result.Split(' ', 2)[0];
    var detail = result.Contains(' ') ? result.Split(' ', 2)[1] : "";
    Step($"result: {(result == "" ? "<none>" : result)}");
    var diff = Run("git", "diff", "--shortstat").Out.Trim();
    if (diff != "") Step($"changes: {diff}");

    switch (verdict)
    {
        case "DONE":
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
            Run("git", "add", "-A", "--", ".");
            var c = Run("git", "commit", "-q", "-m", $"Keyword: {keyword}", "-m", detail == "" ? "(no summary)" : detail,
                "-m", $"Was {status} ({kind}, {cards} cards, {gapCards} with gaps). Examples: {examples}");
            if (c.Code != 0)
            {
                Console.Error.WriteLine($"  commit failed; stopping.\n{c.Out}");
                return 1;
            }
            Step($"committed {Run("git", "rev-parse", "--short", "HEAD").Out.Trim()}");
            File.AppendAllText(done, $"{keyword}\t{status}\t{cards}\t{detail}\n");
            lastDone = keyword;
            break;
        case "SKIP":
            if (Dirty() || Untracked() != untrackedBefore)
            {
                Console.Error.WriteLine("  agent skipped but left changes behind; stopping.");
                return 1;
            }
            Step("tree is clean; recorded as skipped");
            File.AppendAllText(skipped, $"{keyword}\t{status}\t{cards}\t{detail}\n");
            break;
        default:
            Console.Error.WriteLine($"  stopping: {(result == "" ? "agent wrote no result" : result)} (transcript: {log})");
            return 1;
    }
}
Step($"loop finished after {loopClock.Elapsed:hh\\:mm\\:ss}");
return 0;

void Step(string s) => Console.WriteLine($"[{loopClock.Elapsed:hh\\:mm\\:ss}] -- {s}");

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
