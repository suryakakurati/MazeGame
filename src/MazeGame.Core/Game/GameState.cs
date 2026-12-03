using System;
using System.Collections.Generic;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game;

/// <summary>
/// The whole game as one object: where everything is, what the player may do, and how the
/// killer chases.
/// </summary>
/// <remarks>
/// <para>
/// This is the only type the UI needs. It owns the maze, the player, the killer, the exit,
/// the uncollected keys and the placed barriers, and it decides every rule. It never draws
/// anything and never reads the clock: time arrives through <see cref="Tick"/>.
/// </para>
/// <para>
/// A catch costs a heart rather than ending the run: the killer is thrown to a distant dead
/// end, the player gets a short window of invulnerability, and every key on the floor is kept.
/// Only the last heart ends the run.
/// </para>
/// <para>
/// <b>Nothing here can soft-lock the game.</b> Three invariants are enforced by design and
/// covered by tests:
/// </para>
/// <list type="bullet">
///   <item><description>The exit can be walked over while locked, so it can never trap the
///   player in a corridor. It simply does nothing until every key is collected.</description></item>
///   <item><description>Keys, the exit and the killer are placed on distinct cells after the
///   maze exists, and the maze is connected, so everything is reachable.</description></item>
///   <item><description>The killer starts on a dead end. Since a perfect maze is a tree, a
///   killer in a corridor would cut off everything behind it; a dead end is a leaf, so it
///   never does.</description></item>
/// </list>
/// <para>
/// All randomness comes from the injected <see cref="IRandom"/>, so a seed reproduces the
/// same game exactly.
/// </para>
/// </remarks>
public sealed partial class GameState
{
    /// <summary>How long the player must stand still to complete a veil.</summary>
    private const double VeilChannelSeconds = 0.6;

    /// <summary>How long a thrown lantern burns before it returns.</summary>
    /// <remarks>
    /// Eight seconds rather than five: the throw is the kit's only way to move the light ahead of
    /// the player, and a window shorter than a sprint across a room made it a flicker rather than
    /// a tool. The lantern is still consumed by walking onto it, reaching it, or the clock.
    /// </remarks>
    private const double LanternSeconds = 8.0;

    /// <summary>How often Regrowth seals a dead end.</summary>
    private const double RegrowthIntervalSeconds = 18.0;

    /// <summary>How often Fracture moves a wall.</summary>
    private const double FractureIntervalSeconds = 22.0;

    /// <summary>How long the lit half of an Eclipse lasts.</summary>
    private const double EclipseLitSeconds = 10.0;

    /// <summary>How long the dark half of an Eclipse lasts.</summary>
    private const double EclipseDarkSeconds = 6.0;

    /// <summary>How long a shove stuns the hunter it moves.</summary>
    private const double ShoveStunSeconds = 2.0;

    /// <summary>How many cells a shove pushes a hunter.</summary>
    private const int ShovePushCells = 2;

    /// <summary>How long a thread gate refuses to take the player again, in seconds.</summary>
    private const double ThreadGateCooldownSeconds = 2.0;

    /// <summary>How long the arch must be held under the long-door rule.</summary>
    private const double LongDoorHoldSeconds = 5.0;

    /// <summary>How close the player must come before a sleeper wakes.</summary>
    private const int SleeperWakeDistance = 3;

    /// <summary>How much standing still costs one step of vision under the burning lantern.</summary>
    private const double LanternLossIntervalSeconds = 40.0;
    // The four directions, stored once so the visibility search does not allocate a fresh
    // array for every cell it visits.

    private static readonly Direction[] NeighbourDirections =
        [Direction.North, Direction.East, Direction.South, Direction.West];

    /// <summary>
    /// How far a hunter can know the player's exact cell, in steps.
    /// </summary>
    /// <remarks>
    /// The same six steps the shipped aura uses, so what the player can see of the hunter is what
    /// the hunter can see of the player. Beyond it a hunter returns to where it last saw the
    /// player and then wanders; it does not run a perfect shortest path to someone it cannot
    /// sense through solid rock. Cards that widen the aura widen this with it.
    /// </remarks>
    private const int HunterPerceptionSteps = 6;

    /// <summary>
    /// How close the player must come before a secret room's entrance is lit for them.
    /// </summary>
    /// <remarks>
    /// A room is a single doorway in a 3x3 block of rock, which on a dark floor was effectively
    /// invisible until stepped through. Three steps is close enough that a player exploring the
    /// corridor can see the seam, and far enough that it is still a find rather than a map marker.
    /// </remarks>
    private const int SafeRoomClueDistance = 3;

    /// <summary>
    /// How far the Echo's own light spills around it. Its pool is drawn a ring further out than
    /// the torch, so the dead end can be seen from the corridor before the detour is committed to.
    /// </summary>
    private const int EchoGlowRadius = 2;

    /// <summary>
    /// How full the stamina bar must be before sprinting is available again after running dry.
    /// Without this, an empty bar would let the player sprint one step at a time.
    /// </summary>
    private const double SprintRecoveryThreshold = 0.25;

    /// <summary>
    /// How many undrained events are kept. A frontend drains them every frame, so this only
    /// matters when nothing is listening (tests, the console view): the queue then holds the most
    /// recent moments instead of growing with the length of the run.
    /// </summary>
    private const int MaxQueuedEvents = 32;

    /// <summary>Seconds of dry floor before the tide comes in.</summary>
    private const double TideDrySeconds = 12.0;

    /// <summary>Seconds the floor spends flooded.</summary>
    private const double TideFloodSeconds = 8.0;

    /// <summary>Seconds of warning before the flood, counted from the end of the dry span.</summary>
    private const double TideSwellSeconds = 2.0;

    /// <summary>Steps of sight the flooded floor takes from the torch.</summary>
    private const int TideVisionCost = 1;

    /// <summary>How much faster the hunters move while the water is in.</summary>
    private const double TideHunterScale = 1.35;

    /// <summary>How many locks the Gilded Cage needs thrown.</summary>
    private const int LockCount = 3;

    private readonly GameConfig _config;

    private readonly Grid _maze;

    private readonly SecretRoom? _safeRoom;

    // Whether the player was inside the safe room on the last look, so entering and leaving are
    // raised exactly once each rather than every frame spent inside.

    private bool _wasInSafeRoom;

    private readonly IPathfinder _pathfinder;

    private readonly IRandom _random;

    private readonly HashSet<Cell> _keys;

    // The floor's one optional find, off the critical path. It is not a key and not a room: it
    // pays only if the player chooses to leave the route and touch it.

    private readonly Cell? _curiosity;

    private readonly CuriosityKind _curiosityKind;

    private bool _curiositySpent;

    // The floor's altar: a relic a run keeps, off the route like the curiosity. Null when the
    // campaign found nothing left to stock it with.

    private readonly Cell? _relic;

    private readonly RelicKind? _relicKind;

    private bool _relicTaken;

    // Blooms the curiosity paid. They are score, not keys: they never open the arch, so the branch
    // is worth taking for the garden rather than for progress.

    private int _bonusBlooms;

    // Sight a shrine gave for the rest of the floor, in steps.

    private int _visionBonus;

    // The Gilded Cage's locks: three cells that must each be stepped on before the arch opens.

    private readonly List<Cell> _locks = [];

    private readonly HashSet<Cell> _locksThrown = [];

    // The Drowned Halls' tide, in seconds since the cycle began.

    private double _tideElapsed;

    // The Echo: the floor's story, on one cell in a dead end. Null when the floor has none, which
    // is every hand-built test floor unless it asks for one.

    private readonly Cell? _echo;

    private readonly IReadOnlyList<string> _echoLines;

    private bool _echoOpen;

    private bool _echoRead;

    private readonly HashSet<Cell> _visible = [];

    private readonly HashSet<Cell> _enemyGlow = [];

    private Cell _exit;

    private readonly Queue<GameEvent> _events = new();

    private Cell _player;

    // The new kit. Charges are per floor; the state is the rule, the HUD only reads it.

    private PowerupCharges _powerupsRemaining;

    private Direction _facing = Direction.South;

    private double _veilChannelLeft;

    private double _veilSecondsLeft;

    private double _dragSecondsLeft;

    private double _dragPenaltyLeft;

    private Cell? _lantern;

    private double _lanternSecondsLeft;

    // Descent conditions. Each timer is zero unless its condition is in force.

    private double _regrowthSecondsLeft;

    private double _fractureSecondsLeft;

    private double _eclipseSecondsLeft;

    private bool _eclipseDark;

    private double _packElapsed;

    private int _hearts;

    private readonly int _maxHearts;

    private double _invulnerableSeconds;

    // The Cartographer's map, in seconds left. Zero means the torch is the only light.

    private double _mapRevealSecondsLeft;

    // The bloom glow a card grants after a catch, in seconds left. Zero on every floor without
    // the card and after the glow has faded.

    private double _bloomGlowSecondsLeft;

    // Floor-rule state. Every one of these is inert unless the floor's rule reads it, which is
    // what keeps the rule tests' feel identical on a floor without one.

    private Cell? _threadGateA;

    private Cell? _threadGateB;

    private double _threadGateCooldown;

    private double _exitHoldSeconds;

    private int _lanternLoss;

    private double _lanternLossElapsed;

    // Card-granted reprieves. Both are consumed once per floor, so a new floor is a new chance.

    private bool _freeCatchUsed;

    private bool _reviveUsed;

    private GameStatus _status = GameStatus.InProgress;

    // Timed steps. The player's cell changes the instant a step is accepted; this cooldown only
    // decides when the next step may start, and the renderer slides the figure across.

    private Cell _playerFrom;

    private double _playerStepLeft;

    private double _playerStepTotal;

    private Direction? _bufferedDirection;

    // Sprint: a stamina bar, not a card. Exhausting it requires a partial refill before it can be
    // used again, so the bar reads as a resource rather than a flickering toggle.

    private bool _sprintRequested;

    private bool _sprintExhausted;

    private double _sprintStaminaLeft;

    // Momentum: a run rule a card switches on. Straight steps earn speed up to the cap, and the
    // first step after a turn is slower for a moment afterwards. With the defaults (all zero) none
    // of this runs and no timing changes, which is what keeps the rule tests' feel identical.

    private Direction? _lastStepDirection;

    private int _straightSteps;

    private double _turnPenaltyLeft;

    // The hunters. Most floors have one and the deep floors have two or three; the rule is the
    // same for each, so everything below loops rather than special-casing a second monster.

    private readonly List<Hunter> _hunters = [];

    // Reused by Enemies, so a renderer reading the hunters every frame allocates nothing.

    private readonly HunterView[] _enemyViews;

    /// <summary>
    /// Builds a game over <paramref name="maze"/>, placing the player, the killer, the exit
    /// and the keys on distinct cells.
    /// </summary>
    /// <param name="config">The tuning values for this game.</param>
    /// <param name="maze">
    /// An already generated maze whose size matches <paramref name="config"/>. It is passed
    /// in rather than generated here so tests can use small hand-built mazes.
    /// </param>
    /// <param name="pathfinder">Used by the killer to find its route to the player.</param>
    /// <param name="random">
    /// Source of randomness for placement. Pass the same instance that generated the maze
    /// to make the whole game reproducible from one seed.
    /// </param>
    /// <param name="safeRoom">
    /// The floor's secret room, or <see langword="null"/> when the roll missed. Optional so a
    /// hand-built test floor needs no room; when present, its nine cells are reserved — nothing
    /// that must be found or chased is placed inside it.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when any argument is null.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when the maze size does not match the config, when the config is invalid, or
    /// when the maze cannot hold the player, killer, exit and keys.
    /// </exception>
    public GameState(
        GameConfig config,
        Grid maze,
        IPathfinder pathfinder,
        IRandom random,
        SecretRoom? safeRoom = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(maze);
        ArgumentNullException.ThrowIfNull(pathfinder);
        ArgumentNullException.ThrowIfNull(random);

        config.Validate();

        if (maze.Rows != config.Rows || maze.Columns != config.Columns)
        {
            throw new ArgumentException(
                $"The maze is {maze.Rows}x{maze.Columns} but the config describes {config.Rows}x{config.Columns}.",
                nameof(maze));
        }

        _config = config;
        _maze = maze;
        _safeRoom = safeRoom;
        _pathfinder = pathfinder;
        _random = random;
        _powerupsRemaining = config.MutedPowerup is { } muted
            ? config.Powerups.With(muted, 0)
            : config.Powerups;
        _regrowthSecondsLeft = RegrowthIntervalSeconds;
        _fractureSecondsLeft = FractureIntervalSeconds;
        _eclipseSecondsLeft = EclipseLitSeconds;
        _hearts = config.StartingHearts;
        _maxHearts = config.MaxHearts;
        _sprintStaminaLeft = config.SprintStaminaSeconds;

        // Shuffle every floor cell once, then take the first unused ones. Because the list holds
        // each cell exactly once, the player, killer, exit and keys are guaranteed to be on
        // different cells without any retry loop. Solid rock is not a cell anything can stand on:
        // on a shaped floor the maze's rectangle is bigger than the cave inside it.
        // A safe room is a place to rest, not a place to hide the arch or a bloom in: its nine
        // cells are kept out of the shuffle, so nothing the player must find can end up inside
        // and no hunter can start there.
        var roomCells = new HashSet<(int Row, int Column)>();

        if (safeRoom is not null)
        {
            foreach (var cell in safeRoom.Cells)
            {
                roomCells.Add((cell.Row, cell.Column));
            }
        }

        var cells = new List<Cell>(maze.OpenCellCount);
        for (var row = 0; row < maze.Rows; row++)
        {
            for (var column = 0; column < maze.Columns; column++)
            {
                if (!maze.IsSolid(row, column) && !roomCells.Contains((row, column)))
                {
                    cells.Add(maze.GetCell(row, column));
                }
            }
        }

        var requiredCells = 2 + config.HunterCount + config.KeyCount;

        if (cells.Count < requiredCells)
        {
            throw new ArgumentException(
                $"The floor has {cells.Count} walkable cells, but the player, {config.HunterCount} " +
                $"hunter(s), the exit and {config.KeyCount} key(s) need {requiredCells} different ones.",
                nameof(maze));
        }

        random.Shuffle(cells);

        _player = cells[0];

        var hunterCells = ChooseHunterStarts(maze, _player, pathfinder, config.HunterCount, roomCells);
        _enemyViews = new HunterView[config.HunterCount];

        foreach (var cell in hunterCells)
        {
            _hunters.Add(new Hunter(cell));
        }

        var available = new List<Cell>(cells.Count - hunterCells.Count);
        foreach (var cell in cells)
        {
            if (cell != _player && !hunterCells.Contains(cell))
            {
                available.Add(cell);
            }
        }

        // Config.Validate guarantees at least 3 + KeyCount cells, so the exit plus every key
        // fits in this list. The slicing below therefore cannot run out.
        _exit = available[0];
        _keys = new HashSet<Cell>(available.GetRange(1, config.KeyCount));

        // The floor's rule, if it has one, is set up from the cells nothing else took.
        if (config.Rule == FloorRule.ThreadGates)
        {
            PlaceThreadGates(cells, hunterCells, roomCells);
        }
        else if (config.Rule == FloorRule.Sleeper && _hunters.Count > 0)
        {
            _hunters[^1].Dormant = true;
        }

        // The Echo is placed last, from what the exit, the blooms and the hunters did not take,
        // and only if it can be put off the shortest route: an interaction on the critical path is
        // a cutscene the player has to sit through.
        if (config.EchoEnabled)
        {
            _echo = ChooseEchoCell(
                maze,
                available,
                config.KeyCount,
                _player,
                _exit,
                _threadGateA,
                _threadGateB);
            _echoLines = StoryCatalog.Echo(config.FloorNumber);
        }
        else
        {
            _echoLines = Array.Empty<string>();
        }

        // The Gilded Cage's locks come after the Echo, so the story's cell always wins the tie: a
        // lock can move a step, an Echo cannot.
        if (config.Rule == FloorRule.ThreeLocks)
        {
            PlaceLocks(available, config.KeyCount, roomCells);
        }

        // The curiosity is placed last, from what everything else did not take. It must be off the
        // shortest route, because a find on the critical path is not a find.
        _curiosityKind = CuriosityCatalog.Pick(config.Seed ?? config.FloorNumber, config.FloorNumber);
        _curiosity = ChooseCuriosityCell(
            maze,
            available,
            config.KeyCount,
            _player,
            _echo,
            _threadGateA,
            _threadGateB,
            _locks);

        // The altar is placed after the curiosity, from the same pool, and never on the curiosity's
        // cell: two finds on one tile would be one find. Both are detours, so both are scored the
        // same way and a floor that has room for one usually has room for the other.
        if (config.Relic is { } relic)
        {
            var taken = new List<Cell>(_locks);
            if (_curiosity is { } find)
            {
                taken.Add(find);
            }

            // A floor with no detour to spare has no altar: the kind lives with the cell, so the
            // HUD never announces a relic the player could not walk to.
            _relic = ChooseCuriosityCell(
                maze,
                available,
                config.KeyCount,
                _player,
                _echo,
                _threadGateA,
                _threadGateB,
                taken);
            _relicKind = _relic is null ? null : relic;
        }

        // Nothing is mid-step at the start, so every figure is drawn exactly on its cell.
        _playerFrom = _player;

        RecomputeVisibility();
    }

    /// <summary>
    /// Gets the settings this game was built with.
    /// </summary>
    public GameConfig Config => _config;

    /// <summary>
    /// Gets the maze being played. Read it for walls; do not expect it to change.
    /// </summary>
    public Grid Maze => _maze;

    /// <summary>
    /// Gets the cell the player currently occupies.
    /// </summary>
    public Cell Player => _player;

    /// <summary>
    /// Gets the cell that wins the game once every key is collected.
    /// </summary>
    public Cell Exit => _exit;

    /// <summary>
    /// Gets the keys the player has not collected yet. The set is read-only; collect a key
    /// by walking onto its cell.
    /// </summary>
    public IReadOnlySet<Cell> Keys => _keys;

    /// <summary>
    /// Gets how many keys are still to be collected.
    /// </summary>
    public int KeysRemaining => _keys.Count;

    /// <summary>
    /// Gets how many keys the player has collected so far.
    /// </summary>
    public int KeysCollected => _config.KeyCount - _keys.Count;

    /// <summary>
    /// Gets a value indicating whether the exit can be used. It opens once every key is
    /// collected, and it can still be walked over while locked.
    /// </summary>
    public bool IsExitUnlocked => _keys.Count == 0 && LocksRemaining == 0;

    /// <summary>
    /// Gets the current outcome of the game.
    /// </summary>
    public GameStatus Status => _status;

    /// <summary>
    /// Gets how many hearts the player has left on this floor.
    /// </summary>
    /// <remarks>
    /// A catch spends one heart and resets the chase; reaching zero ends the run. Hearts are
    /// never regenerated by the floor itself, only by cards, rooms and an Echo; there is no
    /// ceiling, so a run can hold more than the floor's design expected.
    /// </remarks>
    public int Hearts => _hearts;

    /// <summary>
    /// Gets how many heart slots this floor's HUD draws. Not a rule: hearts may exceed it, and a
    /// heal is never clipped by it (<see cref="Hearts"/> is the count that matters).
    /// </summary>
    public int MaxHearts => _maxHearts;

    /// <summary>
    /// Gets a value indicating whether the whole floor's map is revealed right now.
    /// </summary>
    /// <remarks>
    /// The Cartographer's gift: every floor cell is visible while this holds, so a renderer can
    /// draw the map the player just bought without the torch.
    /// </remarks>
    public bool IsMapRevealed => _mapRevealSecondsLeft > 0;

    /// <summary>
    /// Reveals the whole floor's map for <paramref name="seconds"/>.
    /// </summary>
    /// <param name="seconds">How long the map stays lit. Must be finite and non-negative.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="seconds"/> is negative, NaN or infinite.
    /// </exception>
    public void RevealMapFor(double seconds)
    {
        if (!(seconds >= 0) || double.IsInfinity(seconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(seconds),
                seconds,
                "A reveal must last a finite, non-negative number of seconds.");
        }

        _mapRevealSecondsLeft = Math.Max(_mapRevealSecondsLeft, seconds);
        RecomputeVisibility();
    }

    /// <summary>
    /// Takes every event raised since the last drain, oldest first, and empties the queue.
    /// </summary>
    /// <returns>
    /// The events, or an empty list when nothing happened. The returned list is a snapshot: the
    /// game keeps playing with a fresh queue from the moment this returns.
    /// </returns>
    /// <remarks>
    /// Draining is how a frontend turns rules into sound without inspecting the state twice. A
    /// caller that never drains is harmless — the queue keeps only the most recent moments, so a
    /// long headless run cannot grow without bound.
    /// </remarks>
    public IReadOnlyList<GameEvent> DrainEvents()
    {
        if (_events.Count == 0)
        {
            return Array.Empty<GameEvent>();
        }

        var drained = _events.ToArray();
        _events.Clear();
        return drained;
    }

    /// <summary>
    /// Appends <paramref name="gameEvent"/> to the queue the UI drains.
    /// </summary>
    /// <param name="gameEvent">The moment that just happened.</param>
    private void Raise(GameEvent gameEvent)
    {
        // A frontend that does not listen (the console view, a long test) must not accumulate a
        // queue the size of the run. The oldest moment is the one worth dropping.
        if (_events.Count >= MaxQueuedEvents)
        {
            _events.Dequeue();
        }

        _events.Enqueue(gameEvent);
    }
}
