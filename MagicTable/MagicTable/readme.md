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

