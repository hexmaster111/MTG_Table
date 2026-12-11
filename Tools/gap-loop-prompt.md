You are working through the rules engine's gap list one item at a time, in a fresh session with no memory of earlier items. Your item is the top line of `gaps.tsv`:

- Cards affected: {{COUNT}}
- Sentence shape: `{{SHAPE}}`
- Example cards: {{EXAMPLES}}

The shape is a normalized sentence the card parser can't run (or leaves to be done by hand): SELF = the card's own name, N = a number, {M} = mana, TYPE/COLOR/etc. are placeholders. `Tools/allgaps.cs` explains the normalization.

## Your job

1. Look up the example cards' full text (`CardCatalog`, or `sqlite3 AllPrintings.sqlite`) and find where the parser and the engine handle the nearest similar wording (`MagicTable/MagicTable/Game/Rules/`, `Cards/`).
2. Decide:
   - **Implement** if the behavior can be supported properly: parse the wording and make the engine do it, following the existing patterns. Cover all the example cards' variants of this shape, not just one card.
   - **Skip** if it isn't worth engine work or can't be done well in one sitting: e.g. it's reminder text that changes nothing, it needs a large subsystem that doesn't exist yet, or it's already handled and the shape is a measurement artifact. Make no code changes when you skip (revert any you made).
3. If implementing:
   - Add focused tests in `MagicTable/MagicTable.Tests` for the new behavior (look at existing tests for the style).
   - Run `dotnet test MagicTable/MagicTable.Tests` until it passes.
   - Regenerate parser snapshots: `dotnet run --no-cache Tools/cardrules.cs -- ~/Downloads/*.cod ~/Downloads/Precons/*.cod`, then `git diff --stat MagicTable/MagicTable/CardRules/generated` and read the diffs. Every changed card must be read *more* correctly than before; fix regressions. Then `UPDATE_CARD_RULES=1 dotnet test MagicTable/MagicTable.Tests` must pass and plain `dotnet test MagicTable/MagicTable.Tests` must pass.
   - Never hand-edit files in `CardRules/generated/`.

## Rules

- Always pass `--no-cache` to `dotnet run <file>.cs`; otherwise it runs a stale build.
- Do not commit, do not touch `gaps.tsv` or `.gap-loop/`: the harness does that.
- Keep the change to this one item. Don't refactor unrelated code.

## When finished

Write exactly one line to `.gap-loop/result`:

- `DONE <one-sentence summary of what now works>` — implemented and all tests pass, or
- `SKIP <one-sentence reason>` — no code changes left behind, or
- `FAIL <one-sentence reason>` — you tried but couldn't get it working with tests passing; leave your changes in place for a human to look at.
