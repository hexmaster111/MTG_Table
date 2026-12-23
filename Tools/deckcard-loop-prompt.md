You are working through the cards in the saved decks that the game doesn't fully support, one card at a time, in a fresh session with no memory of earlier cards. Your card:

- Card: **{{CARD}}** (in {{DECKS}} saved decks)
- Its gaps (`!` = not done at all, `~` = done only partly: a part is left to be done by hand, or it makes mana but not as printed):
{{GAPS}}

The gaps come from `CardCoverage` (`MagicTable/MagicTable/Game/Rules/CardCoverage.cs`, ~130 lines, read it first), which is stricter than `Ability.Supported`: every printed line has to be accounted for, by a supported ability or by a rule in that file. The parser accepts some text without doing anything with it (keyword lines like "Echo {2}{R}", costs and conditions of mana abilities, casting costs, back faces), and that is what most gaps are. So a gap goes away in one of two ways:
- the line becomes a supported ability (nothing to change in `CardCoverage`), or
- the engine does what the line says some other way (a keyword it checks, a field on `CardInfo`, a mana cost), and you add the line's form to `CardCoverage`: `Keywords`, `ExactMana` or `Explained`. **Only do that once the engine really does it, with a test that plays it out.** Never loosen `CardCoverage` just to make a gap disappear, and keep a new rule there as narrow as what the engine handles.

Work efficiently: every turn re-reads the whole conversation, so batch several greps/seds into one Bash call, read only the line ranges you need, and pipe noisy commands through `tail`/`grep`. Don't re-read files you've just edited. You start in the repo root, and all paths below are relative to it; the code is under `MagicTable/MagicTable/` and tests under `MagicTable/MagicTable.Tests/`.

## Codebase map (already known; don't re-discover it)

Rules code is in `MagicTable/MagicTable/Game/Rules/` (~8.5k lines; never read whole files):
- `Parser.cs`: entry points `Activated(...)`, `Triggered(...)` (splits "when, effect"; trigger conditions are matched further down in it and in `Parser.More.cs`), `Static(...)`, and `Effects(text, self, first, before, eventCard)`, which splits text into sentences. Per sentence it tries `WholeText`, then `Chunk` (multi-sentence patterns, in `Parser.More.cs`), then special cases in the sentence loop that change the previous effect (`effects[^1] = ...`), then `Sentence` → `Clause(s, st)` (one regex per wording; falls back to `ClauseMore` in `Parser.More.cs`). Anything left over becomes a `ByHand` effect (shown as `"effect": "byHand"` in the JSON). "If you do," / "Then" prefixes are stripped before matching. `State st` tracks the slots most recently chosen (`LastCard`, `LastPlayer`, `ChosenType`) and `EventCard` (whether "it" means the card that set off the trigger).
- `Effects.cs` / `Effects.More.cs`: `public record XxxEffect(...) : Effect` with `Apply(EffectContext x)`. Every new effect needs a `[JsonDerivedType(typeof(XxxEffect), "xxx")]` line in the attribute list near the top of `Effects.cs`. `EffectContext` (top of `Effects.cs`) has `G`, `Seat`, `Source`, `Answers`, `Slot(i)`, `Cards(CardRef)`, `EventCardId`, `EventSeat`, `Me`, `Move(card, zone, ...)`, `Stopped`, `Created`, etc.
- `Model.cs`: `CardFilter.Parse(phrase)` (check `.Loose`: true means part of the phrase wasn't understood), `ChoiceSpec(ChoiceKind, prompt, filter, zone, Whose, min, max)`, `Trigger`, `Ability`.
- `Engine.cs` (static class `Rules`): `SpellCast`, `Cast`, `Fire(g, TriggerEvent, ...)`, `Options(g, seat, spec, source)` (the legal picks for each `ChoiceKind`), `Resolve`, `IsWhose`.
- Mana: `CardInfo.ManaOf(type, text)` (`Game/CardInfo.cs`) reads what a card makes into `CardInfo.Produces` (WUBRG order plus C, `*` = any color), ignoring the ability's cost, condition and amount beyond a few special cases. `Game/ManaPayment.cs` (~275 lines) pays costs from those sources (`Produces(card, ...)`, `Source`, `Unit`, `Pay(cost, sources, life)`), and `GamePlayer.Pool` holds floating mana. `AddManaEffect` is mana made by an ability that resolves.
- Keywords with a subsystem of their own have their own file next to these (`FaceDown.cs` for morph/manifest, `CumulativeUpkeep.cs`, `Foretell.cs`, `Infect.cs`, ...): good models for a new one.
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

1. Look up the card's full text, and for each gap find the nearest similar wording or keyword the engine already handles. `deck_card_gaps.tsv` (decks, card, gaps) lists all the cards of the saved decks that have gaps: grep it for others with the same keyword or wording, and check how common the wording is across the catalog.
2. **Implement it.** The goal of this loop is cards that work, not a triage list. Make the engine do what the text says, for all of the card's gaps if you can. Fix the *wording*, not the card: no card-name special cases, and cover the variants the other cards on the list use (all the Signets, every Squad cost), so they drop off the list with this one.
   - **Big changes are expected and allowed.** If the text needs a subsystem that doesn't exist yet (a new cost or payment, copying permanents, type-changing effects, piles, replacement effects, ...), build it. You may add new files and types, extend `GameState`, `Engine.cs`, the parser, the game actions, `Strings.jsonc`, and the table/seat UI (`MagicTable/MagicTable/Game/`, `MagicTable/MagicTable/wwwroot/`) as needed. Refactor existing code when that's the clean way to fit it in.
   - Prefer a real, general implementation over a minimal hack, since later cards will build on it.
   - If you implement some of the gaps and leave others, that's a DONE.
   - **Skip only** when there is truly nothing to build: the text has no effect at the table. If the engine already does what it says and only `CardCoverage` doesn't know, teach `CardCoverage` (with a test that shows it works) and that's a DONE. Not being able to finish in a small change is *not* a reason to skip. Make no code changes when you skip, and revert any you made.
3. If implementing:
   - Add focused tests that play the new behavior out, using this card where it fits. `DeckCardTests` only checks that every line is read, so it is no proof that the rules work. If you changed `CardCoverage`, add a case to `DeckCardTests` for a similar text that must still be a gap.
   - Some existing `DeckCardTests` cases use real wordings (Echo, shadow, "{T}, Sacrifice a creature: Add {B}{B}.", party costs) as examples of gaps. If you support one of those, change that case to a wording that is still unsupported.
   - While iterating, run only the fast tests: `cd MagicTable && dotnet test MagicTable.Tests --filter "FullyQualifiedName!~CardRulesSnapshotTests" 2>&1 | grep -E "error|Failed|Passed!" | head -30`. Add `--filter <TestName>` plus `grep -A15 "Error Message"` to debug one test.
   - Snapshots, once the unit tests pass: `cd MagicTable && UPDATE_CARD_RULES=1 dotnet test MagicTable.Tests --filter CardRulesSnapshotTests 2>&1 | tail -1`, then `git diff --stat MagicTable/CardRules/generated`. Read the diffs, checking only the `effects`/`choices`/`supported` parts that matter. Every changed card must be read *more* correctly than before; fix any regressions and repeat. Don't run `Tools/cardrules.cs`, and never hand-edit `CardRules/generated/`.
   - Last, from the repo root, check that the gaps are gone: `dotnet run --no-cache Tools/deckcards.cs -- --dry-run 2>&1 | grep -F -A6 -e "{{CARD}}" -e "HAD A TEST" -e "with gaps" -e "error"`. Just the "with gaps" summary line means the card is fully supported and no other card got worse. The harness checks this too, and stops if none of the card's gaps are gone.
   - The harness runs the full test suite itself afterwards, so you don't need to.

## Rules

- Always pass `--no-cache` to `dotnet run <file>.cs`; otherwise it runs a stale build.
- Do not commit. Do not touch `.deckcard-loop/` (other than writing the result), `deck_card_gaps.tsv`, `MagicTable/MagicTable.Tests/DeckCards.txt` or the saved decks in `Storage/Decks/`: the harness handles them. (So run `Tools/deckcards.cs` only with `--dry-run`.)
- The change is for this card's gaps and the wordings they share with other cards. Don't spend time on unrelated cleanups.
- Don't break existing behavior: every existing test must still pass, and snapshot diffs must only improve cards.

## When finished

Write exactly one line to `.deckcard-loop/result`, then end with a one-line reply; nobody reads a longer one.

- `DONE <one-sentence summary of what now works, any subsystem you added, and which of the card's gaps are left>`: at least one gap is gone, and the tests pass.
- `SKIP <one-sentence reason>`: only for the case above (nothing to build); no code changes left behind.
- `FAIL <one-sentence reason>`: only after a real attempt: you built it but couldn't get it working with the tests passing. Leave your changes in place for a human to look at.
