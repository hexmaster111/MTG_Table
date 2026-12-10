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
| Table rotation   | Seats are split across the two long edges; the top row is rotated 180° so it faces the far side |
| CardId           | A physical card or token in the current game (int, unique per game); `Game/GameState.cs` |
| Zone             | `Library` (index 0 = top), `Hand`, `Battlefield`, `Graveyard`, `Exile`, `Command` |
| GameAction       | Everything players do: `{kind, ...}` POSTed to `/api/V1/game/seat/{SeatIndex}/action` (`Game/GameActions.cs`). Game = `GameSetup` + replay of the action list, so undo/redo replays; randomness (shuffles, dice) is a seed stored on the action |
| Game events      | `/api/V1/game/events` (table) or `?seat={SeatIndex}` (that phone, which also gets its hand); `/api/V1/game/seat/{SeatIndex}/library` for searching; `/api/V1/game/seat/{SeatIndex}/zone/{Hand\|Library}` for another player picking a card from them (the phone posts a `look` action first, so it is logged). The phone's "Pick cards" menu is one `pick` action: N cards from each target's zone, `Chosen` (card ids), `Random` (server seed) or `Top` |
| Battlefield x/y  | Card center, 0..1 across the controller's field as that player sees it (y = 1 is their edge) |
| Head of table    | Left short edge. Table-wide info and dialogs (config, status, Start, "who starts?", Wi-Fi) go here, rotated -90° so it faces into the table, toward the players |
| Mana bar         | Strip along a player's edge of their battlefield. Lands played without a drop spot are `Docked` there, stacked by name; tapping a stack taps one card. The tapped side adds up the mana made (`Produces` on each card, from its type line/text) |
| Front line       | Far edge of each battlefield (card center y ≤ `GameState.CombatLine`): the card is in combat (attacking on its controller's turn, blocking otherwise). Split into one lane per opponent, ordered as the player sees them sit; each lane shows that opponent's cards in combat. Dropping a card in a lane on your turn (or on that player's own front line) attacks them (`AttackTarget`). Next turn pulls cards back |
| Boost            | Temporary +P/+T on a card; with `SourceCardId` it lasts while that card is on the battlefield, without one until end of turn |
| AttachedTo       | Card an aura/equipment hangs on; it is tucked under the host and moves with it |
| Cast             | `cast` action (`CastAction`): taps the untapped mana sources that pay the card's `ManaCost` (lands first, creatures last, flexible sources kept; `Game/ManaPayment.cs`), adds commander tax, plays lands as the turn's land. Refused with the reason when it breaks the rules; "Play" is the override that puts any card out by hand |
| Hints            | `Hints` on a phone's snapshot (`Game/Advisor.cs`): what that player could do next (untap, draw, play a land, the cards they can cast now, waiting triggers, search abilities, pass the turn), shown as buttons above the hand |
| Rules engine     | `Game/Rules/`: each card's Oracle text is parsed once at game setup (`Parser.cs`) into `Ability`s (spell, activated, triggered, static) made of `Effect`s (`Effects.cs`). A sentence it can't read makes that ability "by hand": shown as a reminder, never run. Choices (targets, sacrifices, library picks, scry) are numbered slots answered from the phone. State-based deaths are only checked for cards an effect touched |
| Pending          | `GameState.Pending`: triggers and spell effects waiting for their controller (`ResolveAction`, `resolve`: do it with the choices, or skip / done by hand). Each player's "sacrifice of their choice" is its own pending entry. The same trigger waiting several times (Blood Artist as fifteen Squirrels die) is one hint on the phone with "Do all ×n" (`all: true`: every copy with the same choices) |
| Keywords         | `Rules.HasKeyword`: printed, gained until end of turn (`GainKeywordsEffect`), or given by another card (`GrantKeywordEffect`: "Rats you control have deathtouch", "Equipped creature has trample"). Combat damage uses it; `Rules.CantBlock` refuses blocks against "can't be blocked this turn", landwalk, flying, intimidate and skulk. Counters named for a keyword count (a menace counter). Exploit, enlist and training are waiting entries of their own (`Rules.Custom`), set off by the creature entering or attacking |
| Graveyards       | `Rules.GraveyardCastSource`: what lets a player cast a card from a graveyard (Gisa and Geralf once a turn, Liliana's "Zombie spells this turn", Havengul Lich's target, which lends the Lich its activated abilities: `GameCard.Borrowed`). The phone's cast hint lists them. Abilities used from the graveyard (`Ability.FromGraveyard`: Scourge of Nel Toth). Casting or using anything there sets `GamePlayer.GraveyardUseTurn` (Laboratory Drudge) |
| Delayed, types   | `GameState.Delayed`: "at the beginning of the next end step" (Grave Betrayal), moved to Pending by `NextTurnAction`. `GameCard.ExtraTypes` / `ExtraColors`: "a black Zombie in addition to its other colors and types", while on the battlefield. Choices can be a spell waiting to resolve (counterspells), a creature type or a color (`GameCard.ChosenColor`: Heraldic Banner) |
| Combat, control  | "Whenever you attack" (`TriggerEvent.YouAttack`, once with the first attacker; "with two or more creatures" is checked as it resolves: `IfAttackersEffect`), "attacks you", combat damage to a player and end of combat (from `CombatDamageAction`). Tokens put onto the battlefield tapped and attacking (`Rules.PutAttacking`). Control changes: `Rules.TakeControl` until end of turn or while a card stays (Kellogg), `GiveControlEffect` (Yes Man) |
| Mana pool, dice  | `GamePlayer.Pool`: mana added by effects (Black Market, Rose), spent first by the automatic payment, emptied when the turn ends. Convoke: untapped creatures pay after the other sources (`CardInfo` keyword; `GameCard.Convoked` for connive). Dice (`RollDiceEffect`) set off "Whenever you roll" (`Rules.Rolled`). Votes are a waiting entry per player (`VoteEffect`), counted when the last one is in |
| Modes, counters  | Modal triggers ("When you do, choose two —": `ModesEffect`, a `ChoiceKind.Mode` choice); "As this enters, choose NCR or Legion" (`GameCard.ChosenMode`, `Ability.RequiresMode`). Shield counters (`Rules.Shielded`), finality counters (exiled instead), `Ability.OnlyIf` ("Activate only as a sorcery / during your turn / if two or more creatures entered"). `GameCard.LastCounters` / `LastAttachments`: as it last was on the battlefield (Yes Man's quest counters, Skullclamp) |
| Costs, life      | `Rules.CostReduction` (Foundry Inspector, Cloud Key's chosen type, affinity for artifacts), `Rules.FreeCastBy` (Darksteel Monolith; `CastAction.PayCost` keeps it for later), `Rules.AnyColor` (Chromatic Orrery), `Rules.WardOfBones`. Life gained by effects and lifelink goes through `Rules.GainLife`: Tainted Remedy, "Whenever you gain life" (Vito). Imprint (`GameCard.Imprinted`: Chrome Mox's colors, Panoptic Mirror's copies), "Enchant player" (`GameCard.EnchantedSeat`), `PendingTrigger.Chooser` (Imp's Mischief: another player picks the spell's targets), combat damage per creature (`TriggerEvent.DealsCombatDamage`, `GameCard.DamagedBy` for Sengir Vampire), Ruxa's unblocked damage (`UnblockedDamageAction`: the table's combat box lets a blocked attacker hit its blockers instead), "deals damage to an opponent" from abilities too (`Rules.DealtDamage`: Hypnotic Specter), the draw step after the turn's first draw (`Rules.DrawStep`: Teferi's Puzzle Box) |
| Sagas, kicker    | A Saga gets a lore counter as it enters and at its controller's upkeep (`Rules.AddLore`); chapter abilities trigger; it is sacrificed once its last chapter is done. `CastAction.Kicks`: kicker / multikicker paid with the cost, kept on the card (`GameCard.Kicked`) for "if it was kicked" and Everflowing Chalice |
| Tokens           | `TokenAction` piles new tokens on others of the same name (`GameState.PlaceToken`, up to 8 a pile) and applies token doublers on the creator's battlefield (`TokenExtraEffect`: Chatterfang, Peregrin Took). Making a token fires `TriggerEvent.Created` (Mirkwood Bats) |
| Activate         | `activate` action (`ActivateAction`): an activated ability by index; pays its costs (tap, mana, life, loyalty, counters, sacrifice, discard, tapping others) then runs it. Fetch lands, cycling, equip, Food... |
| Static boosts    | Lords ("Other Zombies you control get +1/+1"; everyone's with "All Squirrels get"; per counter, Chitterspitter), "+1/+1 for each other Squirrel" (`SelfBoostEffect`) and aura/equipment bonuses are worked out live in the views (`Rules.StaticBoosts`), never stored. Damage is a boost that ends at end of turn |

