You are working through the cards in the saved decks that the rules engine can't fully run, one card at a time, in a fresh session with no memory of earlier cards. Your card:

- Card: **{{CARD}}** (in {{DECKS}} saved decks)
- What the engine can't run yet (`!` = an ability the parser can't read at all, `~` = a part it leaves to be done by hand):
{{GAPS}}

Work efficiently: every turn re-reads the whole conversation, so batch several greps/seds into one Bash call, read only the line ranges you need, and pipe noisy commands through `tail`/`grep`. Don't re-read files you've just edited. You start in the repo root, and all paths below are relative to it; the code is under `MagicTable/MagicTable/` and tests under `MagicTable/MagicTable.Tests/`.

## Codebase map (already known; don't re-discover it)

Rules code is in `MagicTable/MagicTable/Game/Rules/` (~8.5k lines; never read whole files):
- `Parser.cs`: entry points `Activated(...)`, `Triggered(...)` (splits "when, effect"; trigger conditions are matched further down in it and in `Parser.More.cs`), `Static(...)`, and `Effects(text, self, first, before, eventCard)`, which splits text into sentences. Per sentence it tries `WholeText`, then `Chunk` (multi-sentence patterns, in `Parser.More.cs`), then special cases in the sentence loop that change the previous effect (`effects[^1] = ...`), then `Sentence` → `Clause(s, st)` (one regex per wording; falls back to `ClauseMore` in `Parser.More.cs`). Anything left over becomes a `ByHand` effect (shown as `"effect": "byHand"` in the JSON). "If you do," / "Then" prefixes are stripped before matching. `State st` tracks the slots most recently chosen (`LastCard`, `LastPlayer`, `ChosenType`) and `EventCard` (whether "it" means the card that set off the trigger).
- `Effects.cs` / `Effects.More.cs`: `public record XxxEffect(...) : Effect` with `Apply(EffectContext x)`. Every new effect needs a `[JsonDerivedType(typeof(XxxEffect), "xxx")]` line in the attribute list near the top of `Effects.cs`. `EffectContext` (top of `Effects.cs`) has `G`, `Seat`, `Source`, `Answers`, `Slot(i)`, `Cards(CardRef)`, `EventCardId`, `EventSeat`, `Me`, `Move(card, zone, ...)`, `Stopped`, `Created`, etc.
- `Model.cs`: `CardFilter.Parse(phrase)` (check `.Loose`: true means part of the phrase wasn't understood), `ChoiceSpec(ChoiceKind, prompt, filter, zone, Whose, min, max)`, `Trigger`, `Ability`.
- `Engine.cs` (static class `Rules`): `SpellCast`, `Cast`, `Fire(g, TriggerEvent, ...)`, `Options(g, seat, spec, source)` (the legal picks for each `ChoiceKind`), `Resolve`, `IsWhose`.
- The stack is `g.Pending` (a list of `PendingTrigger`). A cast instant or sorcery goes to the graveyard and waits in `g.Pending` with `Of.Kind == AbilityKind.Spell`. Its targets are picked when it resolves, not when it is cast. `ChoiceKind.Spell` choices use `Zone.Graveyard`.
- Player-visible text and log lines go in `MagicTable/MagicTable/Strings.jsonc` (`"log.rules.xxx": "..."`), used as `Strings.Get("log.rules.xxx", new { card = ... })`. Don't hard-code strings.
- C#: `var ids = cond ? [a] : [];` doesn't compile. Give the type, e.g. `int[] ids = ...`.

Card text: `sqlite3 AllPrintings.sqlite "select distinct name, text from cards where name = '...'"`. To see all wordings of a sentence across the catalog, use `... where text like '%...%'`, piped through `grep -o` and `sort | uniq -c | sort -rn`.
How the parser reads a card now: `dotnet run --no-cache Tools/dump_deck.cs` takes a .cod deck; for one card, the generated rules file `MagicTable/MagicTable/CardRules/generated/<kebab-name>.json` exists for about 2.5k precon cards (yours may not have one). `grep -l "<phrase>" MagicTable/MagicTable/CardRules/generated/*` lists other cards that share a wording.
Other cards in the saved decks with the same gap: `grep -F "<phrase>" .card-loop/queue.tsv` (one line per card: decks, card, gaps).

Tests (`MagicTable/MagicTable.Tests/`, xUnit):
- `TestGame t = new(["cards for A"], ["cards for B"])`. Players are `t.A` and `t.B`; `t.G` is the GameState.
- `t.CastSpell(p, name)` casts quickly (no mana) and leaves the spell waiting. `t.Cast(p, name)` casts for real, paying with lands, so call `t.AllLands(p)` first. `t.Play(p, name)` puts a card onto the battlefield, ready to use.
- `t.Activate(card, "textStart", choices...)`: activated abilities resolve immediately, with no pending entry.
- `t.Resolve(cardOrPending, choices...)`, `t.PendingFrom(card)`, `TestGame.Pick(cards...)`, `TestGame.PlayerChoice(p)`, `t.Card(p, name)`, `t.ZoneOf(c)`, `Rules.Abilities(c)`, and `.Of.Supported` / `ability.Supported` (false if anything is left to be done by hand).
- Test files by topic: `SpellTests`, `TriggerTests`, `ActivatedTests`, `StaticAbilityTests`, `CombatTests`, `RemovalTests`, `OneOffSpellTests`, `PreconGapTests`, `ParserTests`. Copy the style of a nearby test.
- Test cards are listed in `TestCards.txt`. To add one, append its name there and run `dotnet run --no-cache Tools/gen_test_cards.cs 2>&1 | tail -1`, which regenerates `TestCards.cs`. A "Could not find Strings.jsonc" warning from it is harmless.

## Your job

1. Look up the card's full text, and for each gap find the nearest similar wording the parser already handles. Check how common each wording is across the catalog and the saved decks.
2. Decide, per gap:
   - **Implement** if the behavior can be supported properly: parse the wording and make the engine do it, following the existing patterns. Fix the *wording*, not the card: no card-name special cases, and cover the common variants of the wording that other cards use.
   - **Leave it** if it isn't worth engine work or can't be done well in one sitting. For example: it's reminder text that changes nothing, or it needs a large subsystem that doesn't exist yet (layers, face-down cards, piles chosen by an opponent, ...).
   - If you implement some gaps and leave others, that's a DONE. If you leave all of them, that's a SKIP: make no code changes, and revert any you made.
3. If implementing:
   - Add focused tests for the new behavior, using this card where it fits.
   - While iterating, run only the fast tests: `cd MagicTable && dotnet test MagicTable.Tests --filter "FullyQualifiedName!~CardRulesSnapshotTests" 2>&1 | grep -E "error|Failed|Passed!" | head -30`. Add `--filter <TestName>` plus `grep -A15 "Error Message"` to debug one test.
   - Snapshots, once the unit tests pass: `cd MagicTable && UPDATE_CARD_RULES=1 dotnet test MagicTable.Tests --filter CardRulesSnapshotTests 2>&1 | tail -1`, then `git diff --stat MagicTable/CardRules/generated`. Read the diffs, checking only the `effects`/`choices`/`supported` parts that matter. Every changed card must be read *more* correctly than before; fix any regressions and repeat. Don't run `Tools/cardrules.cs`, and never hand-edit `CardRules/generated/`.
   - The harness runs the full test suite itself afterwards, so you don't need to.

## Rules

- Always pass `--no-cache` to `dotnet run <file>.cs`; otherwise it runs a stale build.
- Do not commit. Do not touch `.card-loop/` (other than writing the result) or the saved decks in `Storage/Decks/`: the harness handles them.
- Keep the change to this one card's gaps. Don't refactor unrelated code.

## When finished

Write exactly one line to `.card-loop/result`, then end with a one-line reply; nobody reads a longer one.

- `DONE <one-sentence summary of what now works on this card, and which of its gaps still don't>`: implemented at least one gap, and the tests pass.
- `SKIP <one-sentence reason>`: no code changes left behind.
- `FAIL <one-sentence reason>`: you tried but couldn't get it working with the tests passing. Leave your changes in place for a human to look at.
