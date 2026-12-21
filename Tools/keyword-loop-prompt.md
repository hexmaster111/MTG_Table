You are working through the MTGJSON keywords the rules engine doesn't support, one keyword at a time, in a fresh session with no memory of earlier keywords. Your keyword:

- Keyword: **{{KEYWORD}}** ({{KIND}}), status **{{STATUS}}**
- On {{CARDS}} paper cards; {{GAPCARDS}} of them have an ability mentioning it that the parser can't read or leaves to be done by hand
- Named in a string literal in the engine's C#: {{INCODE}}
- Example cards (ones with gaps first): {{EXAMPLES}}

What the status means (from `Tools/unsupported_keywords.cs`): the parser accepts a bare keyword line ("Fear", "Rampage 2") without complaint, so a keyword can look fine on a card and still do nothing.
- A **keyword** (ability or action) is UNSUPPORTED when no engine code names it, PARTIAL when code names it but some of its cards still have gaps. Supporting one means the engine actually applies it: e.g. an evasion keyword is checked when blocking, a triggered keyword fires, a keyword action ("Explore", "Manifest") is parsed in effect text and does something.
- An **ability word** ("Landfall — ...") has no rules meaning; the parser strips it. It is UNSUPPORTED/PARTIAL because the lines it labels don't parse, so the work is the trigger/effect wording those lines share.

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

Tests (`MagicTable/MagicTable.Tests/`, xUnit):
- `TestGame t = new(["cards for A"], ["cards for B"])`. Players are `t.A` and `t.B`; `t.G` is the GameState.
- `t.CastSpell(p, name)` casts quickly (no mana) and leaves the spell waiting. `t.Cast(p, name)` casts for real, paying with lands, so call `t.AllLands(p)` first. `t.Play(p, name)` puts a card onto the battlefield, ready to use.
- `t.Activate(card, "textStart", choices...)`: activated abilities resolve immediately, with no pending entry.
- `t.Resolve(cardOrPending, choices...)`, `t.PendingFrom(card)`, `TestGame.Pick(cards...)`, `TestGame.PlayerChoice(p)`, `t.Card(p, name)`, `t.ZoneOf(c)`, `Rules.Abilities(c)`, and `.Of.Supported` / `ability.Supported` (false if anything is left to be done by hand).
- Test files by topic: `SpellTests`, `TriggerTests`, `ActivatedTests`, `StaticAbilityTests`, `CombatTests`, `RemovalTests`, `OneOffSpellTests`, `PreconGapTests`, `ParserTests`. Copy the style of a nearby test.
- Test cards are listed in `TestCards.txt`. To add one, append its name there and run `dotnet run --no-cache Tools/gen_test_cards.cs 2>&1 | tail -1`, which regenerates `TestCards.cs`. A "Could not find Strings.jsonc" warning from it is harmless.

## Your job

1. Read the official reminder text / comprehensive rules meaning of the keyword (the reminder text is usually on some card: `sqlite3 AllPrintings.sqlite "select text from cards where text like '%{{KEYWORD}} (%' limit 5"`). Look at the example cards, how they're read now, and how many cards use each wording (`... where keywords like '%{{KEYWORD}}%'`). Find the nearest similar keyword or wording the engine already handles (`grep -rn '"<similar keyword>"' MagicTable/MagicTable/Game`).
2. **Implement it.** The goal of this loop is working keywords, not a triage list. Make the engine actually apply the keyword, following the existing patterns where they fit, and parse the wordings its cards use (by count, not one card). No card-name special cases. Implementing the common form and leaving rare variants is fine.
   - **Big changes are expected and allowed.** If the keyword needs a subsystem that doesn't exist yet (face-down cards, day/night, dungeons, the command zone, counters of a new kind, a new zone, a new turn step, cost changes, replacement effects, ...), build it. You may add new files and types, extend `GameState`, `Engine.cs`, the parser, the game actions, `Strings.jsonc`, and the table/seat UI (`MagicTable/MagicTable/Game/`, `MagicTable/MagicTable/wwwroot/`) as needed. Refactor existing code when that's the clean way to fit it in. Do whatever it takes to make the keyword work properly, and take as long as that takes.
   - Prefer a real, general implementation over a minimal hack, since later keywords will build on it (e.g. face-down support for Manifest should also serve Disguise, Morph and Cloak).
   - **Skip only** when there is truly nothing to build: the keyword already works and is a measurement artifact (e.g. handled without its name in a string literal), it is pure reminder/flavor text with no rules effect at the table, or it only exists outside the game (deckbuilding-only rules such as Partner's commander pairing, with nothing to do in play). Not being able to finish in a small change is *not* a reason to skip. Make no code changes when you skip, and revert any you made.
3. If implementing:
   - Add focused tests for the new behavior, using an example card where it fits.
   - While iterating, run only the fast tests: `cd MagicTable && dotnet test MagicTable.Tests --filter "FullyQualifiedName!~CardRulesSnapshotTests" 2>&1 | grep -E "error|Failed|Passed!" | head -30`. Add `--filter <TestName>` plus `grep -A15 "Error Message"` to debug one test.
   - Snapshots, once the unit tests pass: `cd MagicTable && UPDATE_CARD_RULES=1 dotnet test MagicTable.Tests --filter CardRulesSnapshotTests 2>&1 | tail -1`, then `git diff --stat MagicTable/CardRules/generated`. Read the diffs, checking only the `effects`/`choices`/`supported` parts that matter. Every changed card must be read *more* correctly than before; fix any regressions and repeat. Don't run `Tools/cardrules.cs`, and never hand-edit `CardRules/generated/`.
   - Optionally confirm the new status: `dotnet run --no-cache Tools/unsupported_keywords.cs -- --all 2>&1 | grep -iE "^\S+ +{{KEYWORD}} "` (takes a while; the harness also re-checks it).
   - The harness runs the full test suite itself afterwards, so you don't need to.

## Rules

- Always pass `--no-cache` to `dotnet run <file>.cs`; otherwise it runs a stale build.
- Do not commit. Do not touch `.keyword-loop/` (other than writing the result) or the saved decks in `Storage/Decks/`: the harness handles them.
- The change is for this one keyword (plus whatever subsystem it needs). Don't spend time on unrelated cleanups, but do restructure code the keyword touches if it needs it.
- Don't break existing behavior: every existing test must still pass, and snapshot diffs must only improve cards.

## When finished

Write exactly one line to `.keyword-loop/result`, then end with a one-line reply; nobody reads a longer one.

- `DONE <one-sentence summary of what now works for this keyword, any subsystem you added, and which variants still don't>`: implemented, and the tests pass.
- `SKIP <one-sentence reason>`: only for the cases above (nothing to build); no code changes left behind.
- `FAIL <one-sentence reason>`: only after a real attempt: you built it but couldn't get it working with the tests passing. Leave your changes in place for a human to look at.
