# MagicTable Tech Stack

## Core Framework
- **Language**: C# (.NET)
- **Target Framework**: .NET 10 (inferred from `net10.0` in E2E project)
- **Build Tool**: MSBuild (standard .NET)
- **Tests**: xUnit

## Database
- **SQLite**: `AllPrintings.sqlite` - primary database for game data
- Used for: Card data, deck definitions, game state, player settings

## API & Networking
- **REST API**: JSON endpoints at `/api/V1/...`
- **SSE**: Server-Sent Events at `/api/V1/lobby/events` for lobby state pushes
- **API Version**: v1 (`/api/V1/`)
- **Base**: `/table` (TV page)

## Card Data Source
- **Scryfall**: Card database via their API
- Uses Scryfall card IDs:
  - `CardUuid`: MTGJson cards.uuid
  - `ArtUuid`: Scryfall scryfallId
  - `CardBackUuid`: Scryfall scryfallCardBackId
  - `TokenUuid`: MTGJson tokens.uuid

## Game Engine
- **Location**: `MagicTable/MagicTable/Game/Rules/` (~8.5k lines)
- **Key Components**:
  - `Parser.cs` - parses Oracle text into Abilities
  - `GameActions.cs` - handles player actions
  - `GameState.cs` - game state management
  - `ManaPayment.cs` - mana tracking
  - `GameCard.cs` - card handling
  - `GameStats.cs` - player stats
  - `Rules/` - rules engine (Oracle text parsing, effects, triggers)

## UI/Tech Stack
- **Framework**: .NET 6 WebAPI (inferred)
- **Desktop Frontend**: Blazor? (implied by browser-based testing)
- **E2E Testing**: Playwright with headless Chromium
- **Screenshots**: Captured to `MagicTable.E2E/bin/Debug/net10.0/screenshots/`
- **Responsive Design**:
  - Tablet detection based on viewport width (<1600px)
  - Screen mode: TV/Tablet
  - Rotation handling for table layout

## Testing
1. **Unit Tests** (`MagicTable.Tests`):
   - xUnit tests
   - Tests play card abilities in real games
   - Uses mocked cards in `TestCards.cs`
   - Runs: `dotnet test`
   
2. **E2E Tests** (`MagicTable.E2E`):
   - xUnit + Playwright
   - Runs real browser app on free port
   - Tests table and phone pages
   - Runs: `dotnet test MagicTable.E2E`
   - Requires: Card database, Playwright (downloads Chromium first time)

## Platform
- **OS**: Windows (Win32)
- **Build**: Desktop app for players using phones + table display

## Key Conventions
- `SeatIndex`: 1-based seat position
- `LobbyPhase`: `Lobby` → `Choosing` → `WhoStarts` → `Playing`
- `Zone`: `Library`, `Hand`, `Battlefield`, `Graveyard`, `Exile`, `Command`
- `GameAction`: `{kind, ...}` POSTed to `/api/V1/game/seat/{SeatIndex}/action`
- `TurnPhase`: `Upkeep` → `Draw` → `Main1` → `Combat` → `Main2` → `End`
- `CardId`: Physical card in game (int, unique per game)
- `DeckUuid`: Uploaded deck from `Storage/Decks/{DeckUuid}.cod` + `.json`
