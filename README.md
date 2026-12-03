# Lost Blooms

A horror roguelike maze game written in C# on .NET 8. You wake in a bioluminescent cave,
gather the blooms that light the way, and open the arch to the next floor before the thing
hunting you catches up. A run is twenty floors deep; it is never the same twenty twice.

**COP3503H Group 5**

This is a course project, so the graded data structures and algorithms are implemented from
scratch in this repository: **Disjoint Set (Union-Find)** for maze generation, and **Dijkstra's
algorithm on a hand-written binary min-heap** for the hunt. No graph or pathfinding library is
used anywhere.

## Quick start

You need the .NET 8 SDK. Everything else is a package restore.

```bash
dotnet build                                      # must stay warning-free
dotnet test                                       # 859 unit tests
dotnet run --project src/MazeGame.UI              # play in a window
dotnet run --project src/MazeGame.UI -- --console # play in the terminal
```

The sprite compiler is a separate build-time tool:

```bash
dotnet run --project tools/AssetForge             # recompile the committed pixel-art atlases
dotnet run --project tools/AssetForge -- --check  # validate the art, write nothing
```

`--check` is the gate used in review: it compiles every theme twice and compares the bytes
(so the art is deterministic), compares the result against the committed atlases (so the art
matches the code that claims to draw it), and rejects a theme whose palette or structure is too
close to its neighbour. The game never runs this tool — it loads the committed PNGs.

## Controls

| Key | Action |
| --- | --- |
| W A S D / arrows | Walk. A tap is one tile; hold to keep walking |
| Shift (hold) | Sprint, while the stamina bar lasts |
| Space | Blink through the wall you face; the breach stays open |
| V | Veil: stand still half a second to go unseen |
| T | Drag: slow the hunt for three seconds |
| L | Lantern: throw your light up to five cells ahead |
| F | Shove: push an adjacent hunter two cells away |
| E | Open a safe room's card |
| Esc | Pause in a floor, or back out of any card |
| Enter / Space | Confirm the highlighted entry |
| R | Reroll the draft (costs hearts), or descend again after a run |

## How to play

1. A floor hides three blooms and one arch. Pick up every bloom; the arch unlocks on the last.
2. Reach the arch to clear the floor. A floor-cleared card follows, then a **draft of three
   cards**: take one, or skip it for a heart. Cards change the rest of the run.
3. Hearts are the only life. A catch costs one, throws the hunter to a far dead end and stuns
   it. Hearts carry between floors, and running out ends the run.
4. Every floor refills five one-key powerups. A charge is spent only when the verb succeeds.
5. Floors 8 and 14 stop at a **gate**: choose one of two descent conditions that bend the rest
   of the run. Floor 20's arch ends it.
6. Off the shortest route a floor may hide an **altar** (a permanent relic), a **safe room**
   (pause the hunt, trade hearts for cards) and an **Echo** (three lines of the gardener's
   voice, and a heart back).

The window is the real game: a 16 px-per-cell canvas at an integer scale, fog of war, a lantern
lightmap, weather that belongs to the floor, and a HUD carrying the floor's own emblem. The
`--console` version draws the same floor in ASCII and follows the same visibility rules, so it
is a fair way to play rather than a map cheat.

## Repository layout

```
MazeGame.sln
Directory.Build.props      shared compiler settings (net8.0, nullable, warnings-as-errors)
.editorconfig              style and naming rules

src/MazeGame.Core/         every game rule; no window, no input, no framework
  Abstractions/              IRandom, IMazeGenerator, IPathfinder — the injection points
  Maze/                      DisjointSet, Grid/Cell, MazeGenerator, DeadEndBraider,
                             BraidedMazeGenerator, shape masks, secret-room carving
  Pathfinding/               MinHeap<T> and DijkstraPathfinder
  Game/                      the floor engine
    GameState*.cs              one floor's rules, split by area: movement, the hunt,
                               powerups, conditions, hearts, vision, floor contents
    GameConfig, GameEvent      the tunables and the event queue the UI reacts to
    GameFactory, StepRepeat    building a floor; turning a held key into one step
    Runs/                      the run across floors: Campaign, draft, gate, rooms,
                               relics, story pages, per-run floor faces, save snapshot
    Content/                   the authored data: cards, relics, floors, floor rules,
                               curiosities — adding content is a record, not a code path
    Tutorial/                  the guided tutorial and its practice floor

src/MazeGame.UI/           everything that draws or listens
  Program.cs                 composition root: the one place that picks implementations
  Frontends/                 RaylibFrontend (window, screen flow) + ConsoleFrontend (fallback)
  Input/                     GameCommand / GameCommands: the only key-to-rule mapping
  Rendering/                 IRenderer, RaylibRenderer (chrome, HUD, title), ConsoleRenderer,
                             FloorStyle / FloorChrome
  Rendering/Pixels/          the world: PixelRenderer, PixelCards (every screen), PixelFont,
                             PixelLayout/PixelView, TileAtlas, TileMask, AtlasManifest
  Audio/                     Synth (DSP), SfxBank, MusicCatalog, ScoreRenderer, AudioEngine,
                             AudioDirector — all synthesised, no audio files
  Persistence/               SaveStore and GardenProfile
  Content/Generated/         the committed atlases (*-tiles.png, font.png, manifest.txt)

tools/AssetForge/          the sprite compiler: themes, drawing routines, PNG encoder,
                           manifest writer, and the --check pass

tests/MazeGame.Tests/      xUnit, one test class per Core class, folders mirroring Core
  Maze/ Pathfinding/ Abstractions/    the graded data structures
  Game/ Game/Runs/ Game/Content/     the rules, the run, the authored data
  Assets/ Rendering/ Audio/          the compiler, the atlases, the mixer

docs/                      process history: decisions, progress, roadmap, onboarding
references/                team reference art used for the palette (not loaded by the game)
```

## How the code works

### The maze is a graph (Union-Find)

The maze is a grid of cells; every cell starts in its own set. Candidate walls between
neighbouring cells are shuffled from a seeded random source. For each candidate the generator
asks the Disjoint Set whether the two cells already share a set: if they do, removing that wall
would create a cycle, so the wall stays; if not, the wall is removed and the sets are merged.
After every candidate is considered the maze is **perfect** — fully connected, acyclic, exactly
`cellCount - 1` passages, one route between any two cells. `Find` uses path compression,
`Union` uses union by size, which keeps both effectively constant time.

Two decorators then shape that perfect maze without touching the graded generator:
`DeadEndBraider` opens one extra wall at 55% of the dead ends (removing a wall can never create
one, so this only ever removes traps), and `BraidedMazeGenerator` removes eight more interior
walls. The result is still fully connected, but no longer a tree — which is what stops a chase
from ending in a corner.

```csharp
var generator = new MazeGenerator(new SeededRandom(seed: 42));
Grid maze = generator.Generate(new MazeOptions(Rows: 15, Columns: 15, Seed: 42));
bool wallAbove = maze.HasWall(row: 0, column: 0, direction: Direction.North);
int passages = maze.CountPassages(); // == maze.CellCount - 1 for a perfect maze
```

### The hunt (Dijkstra on a binary min-heap)

A hunter walks the shortest route to the player. Every passable cell costs 1, neighbours are
relaxed only through cell walls, so a route can never cut through rock. Dijkstra runs on
`MinHeap<T>`, a complete binary tree in a flat list: children of index `i` are `2i + 1` and
`2i + 2`, insertion appends and sifts up, extraction moves the last leaf to the root and sifts
down, both `O(log n)`. With `V` cells and `E` edges the route costs `O((V + E) log V)`, which is
why it can be recomputed whenever the player moves.

The pathfinder knows nothing about what is *in* a cell; it takes the cost of entering as a
function. The game passes `1`, so the same class serves the enemy, the reachability check behind
the placement rules, and the tests.

```csharp
var pathfinder = new DijkstraPathfinder();
IReadOnlyList<Cell> route = pathfinder.FindPath(grid, playerCell, exitCell, _ => 1);
// route[0] == playerCell, route[^1] == exitCell, and no step crosses a wall
```

### One frame, end to end

1. `Program` builds the config and a `GameFactory`, then hands the game to a frontend. This is the
   only place that names concrete implementations.
2. `RaylibFrontend` reads the keyboard and turns it into one `GameCommand`
   (`GameCommands.Apply`). Walking goes through Core's `StepRepeat`, so a tap is one tile and a
   hold repeats — the rule lives in Core, where it can be tested without a window.
3. The frontend measures elapsed time and calls `GameState.Tick(delta)`. The game clock never
   comes from the frame rate; time is always passed in, which is why the rules are testable.
4. `GameState` decides what happened (a step, a catch, a floor cleared) and queues `GameEvent`s.
   The frontend drains them into `AudioDirector`, and asks the audio layer to follow the floor.
5. `PixelRenderer.Draw(state)` paints the world into a 16 px-per-cell render texture and blits it
   at an integer scale; `RaylibRenderer.DrawOverlay` paints the HUD around it. Every renderer
   asks `GameState.IsVisible` what it may show — the fog is a rule, not a drawing choice.
6. On a cleared floor, `Campaign.TryAdvanceFloor` builds the next floor with the hearts left and
   the run's cards applied over that floor's config.

### The five verbs

Each powerup has its own charges, refilled every floor, and is spent only when it succeeds.

- **Blink** removes the wall you face and steps through it. The breach is real, so the hunters
  can use it too.
- **Veil** channels while you stand still, then hides you; hunters keep walking to where they
  last saw you, so *moving* during it is the escape.
- **Drag** slows the hunt to 40% for three seconds, then leaves it slightly faster.
- **Lantern** throws your light down a corridor; while it burns, the hunters follow the light
  and your own cell goes dark.
- **Shove** pushes any adjacent hunter two cells away and stuns it.

### Why it is built this way

- **Rules in Core, presentation in UI.** Core never calls `System.Random` or `DateTime.Now`;
  randomness and time are injected. That is what lets 859 tests run a whole campaign with no
  window and no clock.
- **Content is data, not branches.** A card, a relic, a floor and a descent condition are
  records in a catalog. A new one is a record in `Content/`, not an `if` in the rules.
- **Big classes are split by area.** `GameState`, `Campaign`, `PixelRenderer`, `PixelCards` and
  `RaylibFrontend` are `partial` across small files named for what they do, so a reader can open
  "the hunt" or "the draft" on its own.

Adding it up: 20 floors, 39 cards, 37 relics, 5 powerups, 20 synthesised floor pieces, and 2,264
pixel-art tiles across 20 themes, all drawn by code and committed as PNGs.

## A suggested walkthrough

If you are being shown this repository, this order makes the story clear:

1. `src/MazeGame.Core/Maze/DisjointSet.cs` and `MazeGenerator.cs` — the graded generator.
2. `src/MazeGame.Core/Pathfinding/MinHeap.cs` and `DijkstraPathfinder.cs` — the graded search.
3. `src/MazeGame.Core/Game/GameState.cs` — the floor engine, then its `partial` files by area.
4. `src/MazeGame.Core/Game/Runs/Campaign.cs` and `Campaign.Draft.cs` — a run and its choices.
5. `src/MazeGame.UI/Program.cs` then `Frontends/RaylibFrontend.cs` — how it is wired and played.
6. `src/MazeGame.UI/Rendering/Pixels/PixelRenderer.cs` — how a floor is drawn.
7. `tools/AssetForge/SpriteCompiler.cs` — how the art is compiled, and why it is reproducible.

## Testing and quality gates

- `dotnet build` is warning-free by policy: warnings are errors solution-wide, and Microsoft's
  recommended analyzers are on (`.editorconfig`, `Directory.Build.props`).
- `dotnet test` runs **859 cases** (742 `[Fact]` and 35 `[Theory]` with 117 `[InlineData]` rows).
  The suite covers the graded structures, every rule, the save format, the sprite compiler, the
  atlas contract and the mixer. No test opens a window or an audio device.
- `AssetForge --check` proves the committed art is deterministic and matches its source.
- Maze invariants are asserted rather than assumed: over many seeds, every cell is reachable,
  passages equal `cellCount - 1`, and the boundary is never opened.

## Requirements and dependencies

.NET 8 (any 8.0.x), and macOS, Linux or Windows. A display for the window (`--console` needs only
a terminal); a sound card for the audio, and without one the game is silent rather than broken.

| Package | Project | Why |
| --- | --- | --- |
| Raylib-cs 8.1.0 | MazeGame.UI | Window, input, textures, timing. Ships native binaries for each platform, so restore is the only setup step. |
| xunit 2.5.3, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk 17.8.0 | MazeGame.Tests | The test host and framework. |
| coverlet.collector 6.0.0 | MazeGame.Tests | Optional coverage collection. |

`MazeGame.Core` has no package references at all, and `tools/AssetForge` has none either — the
PNG encoder, the DSP and the pixel art are written in the repository.

## More documentation

- [`ARCHITECTURE.md`](ARCHITECTURE.md) — class responsibilities, the dependency diagram, the
  invariants each layer must keep.
- [`CONTRIBUTING.md`](CONTRIBUTING.md) — conventions, how to add a card or a floor.
- [`docs/`](docs/) — decision records, progress notes and the roadmap.
