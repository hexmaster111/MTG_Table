<#
.SYNOPSIS
  Works through MagicTable/MagicTable/todo.md one unchecked item at a time,
  running a fresh headless Claude Code session for each "- [ ]" line.

.DESCRIPTION
  For each unchecked item:
    1. Runs `claude -p` with the item text and instructions to implement it,
       build, run tests, and tick it off ("- [x]") in todo.md.
    2. If the item is still "- [ ]" afterwards, the script marks it "- [!]"
       (needs a human) so the loop never repeats the same item.
    3. Optionally commits after each item (-Commit).
  Output of each run is saved under .todo-loop-logs\.

.EXAMPLE
  .\todo-loop.ps1 -DryRun            # list what would be done
  .\todo-loop.ps1 -MaxItems 1        # do just the next item
  .\todo-loop.ps1 -Commit            # do all items, one commit each
  .\todo-loop.ps1 -SkipPermissions   # fully unattended (no permission checks)
#>
param(
    [string]$TodoFile = "MagicTable/MagicTable/todo.md",
    [int]$MaxItems = 0,                 # 0 = no limit
    [switch]$Commit,
    [switch]$DryRun,
    [switch]$SkipPermissions,
    [string]$Model = "",
    [string]$AllowedTools = "Read,Edit,Write,Glob,Grep,Bash(dotnet *),Bash(git status*),Bash(git diff*),Bash(git log*)"
)

$ErrorActionPreference = "Stop"
$repo = $PSScriptRoot
Set-Location $repo
$todoPath = Join-Path $repo $TodoFile
$logDir = Join-Path $repo ".todo-loop-logs"
New-Item -ItemType Directory -Force $logDir | Out-Null

if (-not (Get-Command claude -ErrorAction SilentlyContinue)) { throw "claude CLI not found on PATH" }
if (-not (Test-Path $todoPath)) { throw "Todo file not found: $todoPath" }

$unchecked = '^(\s*)- \[ \]\s*(.*\S)\s*$'

function Get-NextItem {
    $lines = Get-Content -LiteralPath $todoPath -Encoding UTF8
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match $unchecked) {
            return [pscustomobject]@{ Line = $lines[$i]; Text = $Matches[2]; Number = $i + 1 }
        }
    }
    return $null
}

function Set-ItemBlocked([string]$line) {
    $lines = Get-Content -LiteralPath $todoPath -Encoding UTF8
    $idx = [Array]::IndexOf($lines, $line)
    if ($idx -ge 0) {
        $lines[$idx] = $line -replace '- \[ \]', '- [!]'
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [IO.File]::WriteAllLines($todoPath, $lines, $utf8NoBom)
    }
}

if ($DryRun) {
    Get-Content -LiteralPath $todoPath -Encoding UTF8 | Where-Object { $_ -match $unchecked } |
        ForEach-Object { "TODO: $($Matches[2])" }
    return
}

$done = 0
while ($true) {
    if ($MaxItems -gt 0 -and $done -ge $MaxItems) { break }
    $item = Get-NextItem
    if (-not $item) { Write-Host "No unchecked items left." -ForegroundColor Green; break }

    $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $log = Join-Path $logDir "$stamp-line$($item.Number).log"
    Write-Host "`n=== [$($done + 1)] line $($item.Number): $($item.Text)" -ForegroundColor Cyan

    $prompt = @"
You are working through the playtesting todo list in $TodoFile, one item per session.
Your item (line $($item.Number)) is exactly:

$($item.Line)

Do this:
1. Read the relevant code (MagicTable/MagicTable is the app, MagicTable/MagicTable.Tests the tests; see readme.md there) and implement the item.
2. Build and run the tests: dotnet test MagicTable/MagicTable.Tests. Fix anything you broke. Add a test where practical.
3. When it works, change that line in $TodoFile from "- [ ]" to "- [x]". Change no other todo line.
4. If the item is unclear, incomplete, or needs a decision from the user, do NOT guess: change it to "- [!]" and add an indented line below it starting with "  - note:" saying what you need.
Do not commit. Finish with a 2-3 line summary of what you changed.
"@

    $cliArgs = @("-p", $prompt, "--output-format", "text")
    if ($SkipPermissions) { $cliArgs += "--dangerously-skip-permissions" }
    else { $cliArgs += @("--permission-mode", "acceptEdits", "--allowedTools", $AllowedTools) }
    if ($Model) { $cliArgs += @("--model", $Model) }

    & claude @cliArgs 2>&1 | Tee-Object -FilePath $log
    $exit = $LASTEXITCODE

    $after = Get-Content -LiteralPath $todoPath -Encoding UTF8
    if ($after -contains $item.Line) {
        Write-Host "Item still unchecked (exit $exit) - marking [!] so the loop moves on. Log: $log" -ForegroundColor Yellow
        Set-ItemBlocked $item.Line
    } else {
        Write-Host "Item handled. Log: $log" -ForegroundColor Green
    }

    if ($Commit) {
        git add -A -- . ":!.todo-loop-logs" | Out-Null
        $msg = "todo: $($item.Text)"
        if ($msg.Length -gt 72) { $msg = $msg.Substring(0, 69) + "..." }
        git commit -q -m $msg -m "auto"
    }
    $done++
}
Write-Host "`nProcessed $done item(s). Logs in $logDir"
