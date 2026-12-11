#!/usr/bin/env bash
# Works through gaps.tsv top-down, one fresh Claude session per line (so each item starts with a clear context):
#   Tools/gap-loop.sh [-n MAX_ITEMS] [--model MODEL]
# Per item: the agent implements (or skips) the top shape and writes .gap-loop/result. Then the harness:
#   DONE -> re-runs the unit tests itself; on pass commits the change and moves the line to .gap-loop/done.tsv
#   SKIP -> checks the tree is still clean, moves the line to .gap-loop/skipped.tsv, carries on
#   FAIL / no result / tests fail -> stops, leaving the changes in place to look at
# Needs a clean working tree (tracked files) to start, so each commit holds exactly one item.
# Full transcripts: .gap-loop/logs/<n>.jsonl
set -euo pipefail
cd "$(dirname "$0")/.."

max=1000000
model_args=()
while [[ $# -gt 0 ]]; do
  case "$1" in
    -n) max="$2"; shift 2 ;;
    --model) model_args=(--model "$2"); shift 2 ;;
    *) echo "unknown arg: $1" >&2; exit 2 ;;
  esac
done

state=.gap-loop
mkdir -p "$state/logs"

dirty() { [[ -n "$(git status --porcelain --untracked-files=no -- . ':!gaps.tsv')" ]]; }
untracked() { git ls-files --others --exclude-standard -- . ':!gaps.tsv'; }

if dirty; then
  echo "Working tree has uncommitted changes; commit or stash them first so each item gets its own commit." >&2
  exit 1
fi
untracked_before=$(untracked)

template=$(cat Tools/gap-loop-prompt.md)
done_count=0
while (( done_count < max )); do
  line=$(head -n 1 gaps.tsv)
  [[ -z "$line" ]] && { echo "gaps.tsv is empty."; break; }
  IFS=$'\t' read -r count shape examples <<< "$line"
  touch "$state/done.tsv" "$state/skipped.tsv"
  n=$(( $(cat "$state/done.tsv" "$state/skipped.tsv" | wc -l) + 1 ))
  echo
  echo "=== [$n] ($count cards) $shape"

  prompt=${template//'{{COUNT}}'/$count}
  prompt=${prompt//'{{SHAPE}}'/$shape}
  prompt=${prompt//'{{EXAMPLES}}'/$examples}
  rm -f "$state/result"
  log="$state/logs/$n.jsonl"

  # Fresh session each time; stream events to the log and print a one-line trace of each step.
  claude -p "$prompt" "${model_args[@]}" --permission-mode auto --output-format stream-json --verbose \
    | tee "$log" \
    | jq -r --unbuffered '
        if .type == "assistant" then
          .message.content[]? |
            if .type == "tool_use" then "  > \(.name) \(.input.command // .input.file_path // .input.pattern // "" | tostring | .[0:120])"
            elif .type == "text" then "  \(.text | gsub("\n"; " ") | .[0:200])"
            else empty end
        elif .type == "result" then "  [\(.subtype)] turns=\(.num_turns) cost=$\(.total_cost_usd // 0)"
        else empty end' || true

  result=$(head -n 1 "$state/result" 2>/dev/null || true)
  verdict=${result%% *}
  echo "  result: ${result:-<none>}"

  case "$verdict" in
    DONE)
      echo "  verifying: dotnet test"
      if ! dotnet test MagicTable/MagicTable.Tests > "$state/logs/$n.test.log" 2>&1; then
        echo "  tests FAIL (see $state/logs/$n.test.log); stopping with changes in place." >&2
        exit 1
      fi
      git add -A -- . ':!gaps.tsv'
      git commit -q -m "Gap: $shape" -m "${result#DONE }" -m "Cards: $count ($examples)"
      echo "  committed $(git rev-parse --short HEAD)"
      printf '%s\t%s\n' "$line" "${result#DONE }" >> "$state/done.tsv"
      ;;
    SKIP)
      if dirty || [[ "$(untracked)" != "$untracked_before" ]]; then
        echo "  agent skipped but left changes behind; stopping." >&2
        exit 1
      fi
      printf '%s\t%s\n' "$line" "${result#SKIP }" >> "$state/skipped.tsv"
      ;;
    *)
      echo "  stopping: ${result:-agent wrote no result} (transcript: $log)" >&2
      exit 1
      ;;
  esac
  sed -i '1d' gaps.tsv
  done_count=$((done_count + 1))
done
