## Usage Ideas

1) server runs, there is a table URL, and a many phone URLS
    1) server has config ui for gametime, starting health
        1) supports commander, standard
2) players scan there QRCode in the place they sit
    1) One Qr code per player, center QRCode for wifi network (special router seprate setup)
2) players connect
3) pick there deck
    1) upload there own (cod file)
    2) build one
    3) modify an existing deck
4) players pick there background
    1) upload
    2) pick a saved one
3) players pick there sleves
    1) upload
    2) pick a saved on
4) Wait for Start Game Button pressed on the table
5) When the start button is pressed play animation that highlights user being selected, cycleing between them, then
   landing on a player.
6) Table asks player, answer on there phone or table AskPlayerUp("Who Starts")
7) Player picks who starts
8) Game state is handled by players at this point

- there should be undo and redo for EVERYTHING
- list of every action taken to get to this point
  - include shuffle info (library hash or something included)

- For the actions that can be done, there will be a global search for actions
    - menus that are sorted by actions people do (ex: pick a random card)
    - menus save most recent action on the top of them
    - menu items can be coppied from the menu, and placed on the table so that it is easy for them to press (ex: untap
      all my cards)

- card actions (like +1 to every one of my zombies)
    - card actions are stored on the single cards menu.
    - behold
    - ect

- when playing a card
    - have a list of actions that show based on card info

- libray actions
    - shuffle
    - fetch

- the Ui should be layed out like it where a touchscreen TV, so the menus should all rotate

# Conventions

| Name             | What it is                                            |
|------------------|-------------------------------------------------------|
| CardUuid         | MTGJson cards.uuid                                    |
| BackFaceCardUuid | MTGJson cards.uuid of a double-faced card's back face |
| ArtUuid          | Scryfall scryfallId, the printing's image             |
| CardBackUuid     | Scryfall scryfallCardBackId, the card-back design     |
| TokenUuid        | MTGJson tokens.uuid (one face of one token printing); the token picker searches `/api/V1/tokens/search`, `/api/V1/game/seat/{SeatIndex}/tokens` lists the tokens that seat's cards make |
| SeatIndex        | 1-based seat at the table; phone page is `/seat/{SeatIndex}` |
| DeckUuid         | Uploaded deck, `Storage/Decks/{DeckUuid}.cod` + `.json` (DeckInfo) |
| PlayFieldArtUuid | Uploaded player background, `Storage/PlayFields/{PlayFieldArtUuid}.{ext}`, served at `/art/V1/playfield/{PlayFieldArtUuid}` |
| SleeveUuid       | Uploaded card sleeve, `Storage/Sleeves/{SleeveUuid}.{ext}`, served at `/art/V1/sleeve/{SleeveUuid}` |
| `/table`         | The TV page; `/` redirects here                        |
| `/api/V1/...`    | JSON endpoints; lobby changes push over SSE at `/api/V1/lobby/events` |
| `/art/V1/...`    | Image endpoints                                       |
| `/api/V1/qr/...` | QR PNGs: `seat/{SeatIndex}` (phone URL) and `wifi` (404 until a network is set) |
| Network info     | Wi-Fi phones join; set on the table, saved to `Storage/network.json` (`/api/V1/network`), falls back to appsettings `Wifi:Ssid`/`Wifi:Password` |
| LobbyPhase       | `Lobby` → `Choosing` (start animation) → `WhoStarts` → `Playing` |
| Screen mode      | Table page button "Screen: TV / Tablet" at the head; tablet shrinks the root font (everything is in rem) and uses `dvh`. Saved per device in `localStorage.tableScreen`; unset = tablet when the screen's long side is under 1600px |
| Tablet facing    | Tablet mode button at the head cycles: far seats rotated (default) → "Far seats: upright" (every seat faces the near side) → "Seats: face whose turn" (every seat faces the near side, or the far side on a far-row player's turn; `html.face-top`). Saved per device in `localStorage.tableUpright` (`""`, `1`, `follow`) |
| Tablet mosaic    | `/mosaic` (or table menu "Tablet mosaic"): several same-model tablets side by side as one table. Each runs `/table?mosaic` in an iframe the size of the whole grid and shifts it to its own tile, so the layout, `vh`/`vw` and touch coordinates just work; the root font is sized for one tablet (`--tile-vmin`). Grid, this tablet's cell and a bezel gap are saved in `localStorage.mosaic`, or set by link: `/mosaic?grid=3x2&tile=2,1&gap=20`. Game state is shared through the server; local UI (open seat menus, a card being dragged) stays on one tablet, and drags can't cross tablets |
| Player tablet    | `/tablet/{SeatIndex}`: a tablet lying in front of one player (the table page, `html.viewer`). Everything faces that player: the head is a strip along the top, nothing is upside down. Shows one player's area at a time, starting with its own; tabs under the head switch to another player's area or the whole table. Plays exactly like the table (any area can be touched). A "Follow turn" toggle after the tabs switches to the active player's area each time the turn passes (`localStorage.tabletFollow`) |
| Couch mode       | `/couch` (table menu "Couch mode"): a TV everyone watches from the couch while they play on their phones. The player tablet's upright layout (`html.viewer.couch`), sized up to read from across the room, without next turn / undo / redo / stats (the phones have them). The tabs are a scoreboard and it always follows the turn: the active player's area, the whole table from when they open the Attack sheet on their phone (or the turn reaches combat) until combat is over. Phones can also start the game once everyone is ready, and end it from their Stats sheet once it's over |
| Phone layout     | Guided (`html.guided`) or classic, per phone in `localStorage.phoneLayout`; switch with the ▤ button in the game bar or on the setup screen. A new phone starts guided, one that has played here before keeps classic. Guided: tabs (Play / Board / More, sections say where they go with `data-tab`), the most pressing Advisor hint as a big "Next" card, the hand held as a fan (1-4 cards in front, picked by the Hand heading and kept per phone in `localStorage.handFront`, 2 to start; the rest peeking from the edges; swipe to turn it, tap a card behind to bring it forward) with what can be played first, quick actions = the 3 actions this phone uses most (`localStorage.actionUsage`), an Undo toast after each of your actions. Same sections and actions as classic, only arranged differently |
| Hand on a tablet | `/seat/{SeatIndex}` on a tablet: a third layout, `html.hand-tablet` (`localStorage.phoneLayout` = `tablet`), offered by the ▤ button and the setup screen only when the window's short side is at least 600px, where a new device starts with it. The whole hand in view, large, with the battlefield under it and everything else in a column beside them (one column when held upright). Its own cards per row, 3-7 (`localStorage.tabletColumns`). Not `/tablet/{SeatIndex}`, which shows the table and never the hand |
| Hand sort        | "By type" by the Hand heading, in every phone layout: creatures first, lands last (`groupByType` in `game.js`), in the order drawn within a type; off = the order drawn. On to start with, kept per phone in `localStorage.handSort` (`type` / `order`). Guided still puts what can be played first |
| Card view        | Tap a card on the phone (`seat.js` cardViewHtml): the card on a stage lit by its blurred art, chips for its zone / P/T / tapped / sick, its moves as icon tiles grouped Play it / Move to / More, and the main one (Cast, Play land, Tap) big in the bottom bar. The card is big in front of the rest of its zone, fanned out behind it like a hand (tap one to bring it forward). Swipe sideways (or ‹ ›) to turn through them, down to close; tap it for full screen; it tilts under a finger. Tap / untap / transform / face down keep it open |
| Phone signals    | The phone tells the table what kind of thing it is busy with (`/browsing`: search, top, scry, attack, block, choose, card, tokens, pick), never which card; the seat gets a tag, the library glows only while it is looked through. A player responding to the top of the stack gets an orange "Responding" glow |
| Table rotation   | Seats are split across the two long edges; the top row is rotated 180° so it faces the far side |
| CardId           | A physical card or token in the current game (int, unique per game); `Game/GameState.cs` |
| Zone             | `Library` (index 0 = top), `Hand`, `Battlefield`, `Graveyard`, `Exile`, `Command` |
| GameAction       | Everything players do: `{kind, ...}` POSTed to `/api/V1/game/seat/{SeatIndex}/action` (`Game/GameActions.cs`). Game = `GameSetup` + replay of the action list, so undo/redo replays; randomness (shuffles, dice) is a seed stored on the action |
| Game events      | `/api/V1/game/events` (table) or `?seat={SeatIndex}` (that phone, which also gets its hand); `/api/V1/game/seat/{SeatIndex}/library` for searching; `/api/V1/game/seat/{SeatIndex}/zone/{Hand\|Library}` for another player picking a card from them (the phone posts a `look` action first, so it is logged). The phone's "Pick cards" menu is one `pick` action: N cards from each target's zone, `Chosen` (card ids), `Random` (server seed) or `Top` |
| Battlefield x/y  | Card center, 0..1 across the controller's field as that player sees it (y = 1 is their edge) |
| Field order      | Where a card goes when nobody dropped it somewhere (`GameState.FreeSpot`): the spot that keeps the cards biggest, whatever kind it is; then the cards trade spots to stay in order of kind along the rows (`GameState.FieldArea`: creatures, planeswalkers / battles / other types, artifacts, enchantments), moving as few as possible. Lands go in the mana bar. Cards can still be dragged anywhere, and stay there (`GameCard.PlacedByHand`) |
| Head of table    | Left short edge. Table-wide info and dialogs (config, status, Start, "who starts?", Wi-Fi) go here, rotated -90° so it faces into the table, toward the players |
| Mana bar         | Strip along a player's edge of their battlefield. Lands played without a drop spot are `Docked` there, stacked by name; tapping a stack taps one card. The tapped side adds up the mana made (`Produces` on each card, from its type line/text) |
| TurnPhase        | `Upkeep` (untap + upkeep) → `Draw` → `Main1` → `Combat` → `Main2` → `End` (end step + cleanup); `GameState.Phase`, sent as `turnPhase`. Only goes forward: a `phase` action (tap a later phase on the table head or the active player's phone), or by playing: the turn's draw → Draw, a land or sorcery-speed spell → Main1 (Main2 once in combat), an attacker → Combat. `nextTurn` runs the end step if it hasn't begun. Main phase, beginning-of-combat and end-step triggers fire as their phase begins |
| Front line       | Far edge of each battlefield (card center y ≤ `GameState.CombatLine`): the card is in combat (attacking on its controller's turn, blocking otherwise). Split into one lane per opponent, ordered as the player sees them sit; each lane shows that opponent's cards in combat. Dropping a card in a lane on your turn (or on that player's own front line) attacks them (`AttackTarget`). Next turn pulls cards back |
| Game stats       | `GamePlayer.Stats` (`Game/GameStats.cs`): counted as actions apply, so undo/redo replay them. `/api/V1/game/stats` gives everyone's numbers and the awards (`?last=true`: with no game going, the last one ended); the table and the phones open it by itself when one player is left, or from their Stats button. A phone's Stats button in the lobby shows the game that just ended |
| Pay preview      | `/api/V1/game/seat/{SeatIndex}/pay?cardId&x&kicks&half`: the sources the game would tap for a cast with that X / kicker / replicate count; the phone's mana picker starts from it |
| Boost            | Temporary +P/+T on a card; with `SourceCardId` it lasts while that card is on the battlefield, without one until end of turn |
| AttachedTo       | Card an aura/equipment hangs on; it is tucked under the host and moves with it. On a docked land (Wild Growth) it is docked too and shown on the host's mana bar stack |
| Split cards      | Find // Finality: `CardInfo.Other` is the second half (its own cost, type, rules); `cast` with `half: 1` casts it. Aftermath: the second half from the graveyard only, exiled after |
| Out of the game  | `lose` action: the "Out of the game" menu item and the "I'm out" answer to the dead prompt are a loss, which "If you would lose the game, instead ..." replaces (The Golden Throne: exiled, life becomes 1). "Concede" (`concede: true`) can't be replaced |
| Partly by hand   | An ability with some sentences the parser can't read still runs the rest; each unread one is a `ByHandEffect` that says it in the log ("by hand: ...") and on the phone. Not when an unread sentence changes the others ("instead", "if you do", "unless") or a read one refers back to it ("it", "that creature") |
| Trigger grammar  | `Parser.Composed`: after the whole-phrase triggers, a trigger is read as subject (this / equipped / enchanted creature, "a Zombie you control", you / an opponent) × event (enters, dies, attacks, blocks, becomes blocked / tapped, is turned face up, draws, discards, casts) |
| Static parts     | `Parser.StaticParts`: "+P/+T" on self / attached / "creatures you control", "for each ..." (`StaticCount`), "as long as ..." (`StaticCondition`), "can't attack / block" (`CantEffect`) |
| Damage triggers  | `Rules.Damaged`, from combat (`CombatPlan.Dealt`) and damage effects: "Whenever this creature is dealt damage" (Hornet Nest), "deals combat damage to a creature" (Stinkweed Imp), "enchanted creature deals damage" (Armadillo Cloak); X is how much |
| Cycling triggers | "When you cycle this card": queued when a cycling ability (from hand, discard itself) is used (`Rules.Cycled`) |
| Sacrifice unless | "sacrifice it unless you pay {1}" / "... return a land" / "... {W} was spent": resolving does the "unless", skipping sacrifices (`OnSkip`) |
| Regeneration     | `RegenerateEffect` gives a shield for this turn; destroy / lethal damage taps it and removes its damage instead (`Rules.Regenerated`). "It can't be regenerated" skips it |
| Counter creature spells | Permanents go straight onto the battlefield, so a counterspell can also pick the permanent cast last (`GameState.LastPermanentCast`): it goes to the graveyard, its enter triggers dropped |
| Pay or else      | Rhystic Study, Ghostly Prison: a pending for the other player with a `PayEffect`; skipping does what the card says otherwise |
| Graveyard abilities | Anger / Brawn keywords (`GrantKeywordEffect.FromGraveyard`), Genesis upkeep triggers (`Ability.FromGraveyard`) work only from the graveyard |
| Becomes tapped   | `TriggerEvent.BecomesTapped` (Emmara): `TableGame.Run` notes the untapped battlefield cards before each action and fires it for those tapped after, however they got tapped |
| Cast             | `cast` action (`CastAction`): taps the untapped mana sources that pay the card's `ManaCost` (lands first, creatures last, flexible sources kept; `Game/ManaPayment.cs`), adds commander tax, plays lands as the turn's land. Refused with the reason when it breaks the rules; "Play" is the override that puts any card out by hand |
| Hints            | `Hints` on a phone's snapshot (`Game/Advisor.cs`): what that player could do next (untap, draw, play a land, the cards they can cast now, waiting triggers, search abilities, pass the turn), shown as buttons above the hand |
| Rules engine     | `Game/Rules/`: each card's Oracle text is parsed once at game setup (`Parser.cs`) into `Ability`s (spell, activated, triggered, static) made of `Effect`s (`Effects.cs`). A sentence it can't read makes that ability "by hand": shown as a reminder, never run. Choices (targets, sacrifices, library picks, scry) are numbered slots answered from the phone. State-based deaths are only checked for cards an effect touched |
| Pending          | `GameState.Pending`: triggers and spell effects waiting for their controller (`ResolveAction`, `resolve`: do it with the choices, or skip / done by hand). Each player's "sacrifice of their choice" is its own pending entry. The same trigger waiting several times (Blood Artist as fifteen Squirrels die) is one hint on the phone with "Do all ×n" (`all: true`: every copy with the same choices) |
| Keywords         | `Rules.HasKeyword`: printed, gained until end of turn (`GainKeywordsEffect`), or given by another card (`GrantKeywordEffect`: "Rats you control have deathtouch", "Equipped creature has trample"). Combat damage uses it; `Rules.CantBlock` refuses blocks against "can't be blocked this turn", landwalk, flying, intimidate and skulk. Counters named for a keyword count (a menace counter). Exploit, enlist and training are waiting entries of their own (`Rules.Custom`), set off by the creature entering or attacking |
| Graveyards       | `Rules.GraveyardCastSource`: what lets a player cast a card from a graveyard (Gisa and Geralf once a turn, Liliana's "Zombie spells this turn", Havengul Lich's target, which lends the Lich its activated abilities: `GameCard.Borrowed`). The phone's cast hint lists them. Abilities used from the graveyard (`Ability.FromGraveyard`: Scourge of Nel Toth). Casting or using anything there sets `GamePlayer.GraveyardUseTurn` (Laboratory Drudge) |
| Delayed, types   | `GameState.Delayed`: "at the beginning of the next end step" (Grave Betrayal), moved to Pending by `NextTurnAction`. `GameCard.ExtraTypes` / `ExtraColors`: "a black Zombie in addition to its other colors and types", while on the battlefield. Choices can be a spell waiting to resolve (counterspells), a creature type or a color (`GameCard.ChosenColor`: Heraldic Banner) |
| Attack sheet     | Phone "⚔ Attack…": pick whom, tap creatures, Attack. "See {name}'s cards" shows the picked opponent's battlefield (and hand / library counts) above your creatures; tap one of theirs for its sheet, Back returns with the picks kept. On or off per phone (`localStorage.attackPeek`) |
| Block sheet      | Phone "🛡 Block…" (Actions, or the Combat panel while someone attacks you): tap an attacker, tap the creatures that block it, on to the next attacker, Block (one `batch` of `place` with `blocks`). A block that isn't allowed refuses the lot with the reason and keeps the picks. Tap a creature under "Blocking" to pull it back |
| Combat, phone    | From when the turn reaches combat (`turnPhase`, or an attacker on the front line) every phone layout shows the Combat panel with the player's own action (`combatQuick` in `seat.js`): Attack… for the active player, Block… for the others, unless all the attackers go at someone else. Guided also puts it first in the quick actions, whatever this phone uses most |
| Planeswalkers    | Enter with their printed loyalty; loyalty abilities on their controller's turn. Attacked instead of a player (`GameCard.AttackWalker`, with `AttackTarget` its controller): on the table drop an attacker on the planeswalker shown in that opponent's lane, on the phone pick it from the attack buttons. `Combat.Plan` puts unblocked and trample damage on its loyalty (`WalkerDamage`); an attacker whose planeswalker left deals none. Damage from effects (burn, "the player or planeswalker it's attacking") takes loyalty too. `Rules.WalkersOutOfLoyalty` (in `CheckDeaths`, after combat, after a loyalty counter is taken off by hand) puts one with 0 loyalty into the graveyard. Attacking one isn't attacking its controller (curses, "attacks you"); "attacks you or a planeswalker you control" and "deals combat damage to a player or planeswalker" count it (`TriggerSpec.OrPlaneswalker`) |
| Combat, control  | "Whenever you attack" (`TriggerEvent.YouAttack`, once with the first attacker; "with two or more creatures" is checked as it resolves: `IfAttackersEffect`), "attacks you", combat damage to a player and end of combat (from `CombatDamageAction`). Tokens put onto the battlefield tapped and attacking (`Rules.PutAttacking`). Control changes: `Rules.TakeControl` until end of turn or while a card stays (Kellogg), `GiveControlEffect` (Yes Man) |
| Mana pool, dice  | `GamePlayer.Pool`: mana added by effects (Black Market, Rose), spent first by the automatic payment, emptied when the turn ends. Convoke: untapped creatures pay after the other sources (`CardInfo` keyword; `GameCard.Convoked` for connive). Dice (`RollDiceEffect`) set off "Whenever you roll" (`Rules.Rolled`). Votes are a waiting entry per player (`VoteEffect`), counted when the last one is in |
| Modes, counters  | Modal triggers ("When you do, choose two —": `ModesEffect`, a `ChoiceKind.Mode` choice); "As this enters, choose NCR or Legion" (`GameCard.ChosenMode`, `Ability.RequiresMode`). Shield counters (`Rules.Shielded`), finality counters (exiled instead), `Ability.OnlyIf` ("Activate only as a sorcery / during your turn / if two or more creatures entered"). `GameCard.LastCounters` / `LastAttachments`: as it last was on the battlefield (Yes Man's quest counters, Skullclamp) |
| Costs, life      | `Rules.CostReduction` (Foundry Inspector, Cloud Key's chosen type, affinity for artifacts), `Rules.FreeCastBy` (Darksteel Monolith; `CastAction.PayCost` keeps it for later), `Rules.AnyColor` (Chromatic Orrery), `Rules.WardOfBones`. Life gained by effects and lifelink goes through `Rules.GainLife`: Tainted Remedy, "Whenever you gain life" (Vito). Imprint (`GameCard.Imprinted`: Chrome Mox's colors, Panoptic Mirror's copies), "Enchant player" (`GameCard.EnchantedSeat`), `PendingTrigger.Chooser` (Imp's Mischief: another player picks the spell's targets), combat damage per creature (`TriggerEvent.DealsCombatDamage`, `GameCard.DamagedBy` for Sengir Vampire), Ruxa's unblocked damage (`UnblockedDamageAction`: the table's combat box lets a blocked attacker hit its blockers instead), "deals damage to an opponent" from abilities too (`Rules.DealtDamage`: Hypnotic Specter), the draw step after the turn's first draw (`Rules.DrawStep`: Teferi's Puzzle Box) |
| Sagas, kicker    | A Saga gets a lore counter as it enters and at its controller's upkeep (`Rules.AddLore`); chapter abilities trigger; it is sacrificed once its last chapter is done. `CastAction.Kicks`: kicker / multikicker paid with the cost, kept on the card (`GameCard.Kicked`) for "if it was kicked" and Everflowing Chalice |
| Tokens           | `TokenAction` piles new tokens on others of the same name (`GameState.PlaceToken`, up to 8 a pile) and applies token doublers on the creator's battlefield (`TokenExtraEffect`: Chatterfang, Peregrin Took). Making a token fires `TriggerEvent.Created` (Mirkwood Bats) |
| Activate         | `activate` action (`ActivateAction`): an activated ability by index; pays its costs (tap, mana, life, loyalty, counters, sacrifice, discard, tapping others) then runs it. Fetch lands, cycling, equip, Food... |
| The stack        | `Rules.Stack`: cast instants and sorceries waiting in `GameState.Pending`, last cast on top. Only the top one resolves (`error.stack.notTop`; skipping any is allowed), and sorcery-speed spells wait for an empty stack. `GameSnapshot.Stack` shows it on the table and the phones; its caster may resolve the top one once nobody has said "wait, I want to respond" and either everyone passed or `TableGame.StackGrace` (5s) has gone by since it went on top. Players pass or respond on their phone or with their name's button on the table (`/api/V1/game/seat/{SeatIndex}/pass`, `respond: true`; not an action), and respond with an instant, which goes on top |
| Miracle          | `CardInfo.Miracle`: the first card a player draws in a turn (`GamePlayer.DrewTurn`), if it has miracle, makes an optional waiting entry that casts it for that cost (`CastAction.Miracle`, any timing; X picked in the entry) |
| Leaving the game | `LoseAction` takes everything the player owns off every battlefield (`GamePlayer.Departed`, rule 800.4a) and gives back what they controlled of others'; "back in" returns it |
| Commander dies   | It goes to the command zone as before, and its owner gets an optional waiting entry to put it back in the graveyard / exile instead (`CommanderStayEffect`) |
| Still blocked    | `GameCard.BlockedBy`: an attacker whose blockers all left the battlefield stays blocked (no damage, except trample) |
| Dice put away    | The latest roll stays out until any table or phone puts it away (`/api/V1/game/roll/close`, `RollView.Open`); a table opened meanwhile shows it too |
| Ascend, split second | Ascend: `Rules.AfterAction` gives `GamePlayer.CityBlessing` (kept for the rest of the game) once a player with an ascend permanent controls ten or more permanents; "as long as you have the city's blessing" is a `StaticCondition`. Split second (`Rules.SplitSecond`): while it's on the stack, casting is refused and only abilities that just add mana can be activated. Fear: only artifact or black creatures block |
| Static boosts    | Lords ("Other Zombies you control get +1/+1"; everyone's with "All Squirrels get"; per counter, Chitterspitter), "+1/+1 for each other Squirrel" (`SelfBoostEffect`) and aura/equipment bonuses are worked out live in the views (`Rules.StaticBoosts`), never stored. Damage is a boost that ends at end of turn |


# Tests

`MagicTable.Tests` (xUnit) plays card abilities out in real games, run with `dotnet test` from `MagicTable/`.
The tests don't need the card database: the cards they use are copied into `MagicTable.Tests/TestCards.cs`.
To test a new card, add its name to `MagicTable.Tests/TestCards.txt` and run `dotnet run Tools/gen_test_cards.cs`
from the repo root (that needs `AllPrintings.sqlite`). `TestGame` sets up a two-player game from card names.

`DeckCardTests` has a test for each card of the saved decks: everything printed on it is supported (`CardCoverage`; it
checks that every line is read and has rules, not that they play out right). `dotnet run --no-cache Tools/deckcards.cs`
adds the cards that are missing to `MagicTable.Tests/DeckCards.txt`, lists the ones with unsupported text in
`deck_card_gaps.tsv` (decks, card, gaps) and runs those tests. Run it again after adding a deck or fixing a card.
`dotnet run --no-cache Tools/deckcard-loop.cs` works through that list with Claude, one session and one commit per card
(`-n 5` for five cards, `--card "Name"` to pick one, `--dry-run` to only see the prompt, `--verbose` for every step).
It starts no more cards once the 5-hour or weekly usage limit is 80% used (`--max-usage 90` to change that).

`MagicTable.E2E` (xUnit + Playwright) runs the real app on a free port and drives the table and phone pages in
headless Chromium: tapping buttons, checking what the pages show and that layouts don't wrap, with no script
errors. It needs the card database, and downloads Chromium the first time (`~/.cache/ms-playwright`). It pastes a
throwaway "E2E test deck" into `Storage/Decks` and deletes it at the end. Screenshots of each test land in
`MagicTable.E2E/bin/Debug/net10.0/screenshots/` for a look; nothing compares them.

- `dotnet test` (from `MagicTable/`) runs both;
- `dotnet test MagicTable.Tests` only the quick ones;
- `dotnet test MagicTable.E2E` only the browser ones (~40s).
