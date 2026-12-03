using System;
using System.Collections.Generic;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game;

/// <summary>
/// The hunters: where they start, what they can sense, the route they walk when they
/// know where you are and the one they walk when they do not, and the clocks those
/// routes run on.
/// </summary>
public sealed partial class GameState
{
    /// <summary>
    /// Gets the cell the first hunter currently occupies.
    /// </summary>
    /// <remarks>
    /// Kept as the single-hunter spelling of <see cref="Enemies"/>: every screen still draws the
    /// first hunter, and a one-hunter floor reads exactly as it did before there were more.
    /// </remarks>
    public Cell Enemy => _hunters[0].Cell;

    /// <summary>
    /// Gets every hunter on the floor, in the order they were placed.
    /// </summary>
    /// <remarks>
    /// The list is a snapshot of the current frame: each entry has the hunter's cell, the cell it
    /// stepped from and how far through that step it is, so a renderer can slide every one of them
    /// without touching the rule. The array behind it is reused, so reading this every frame costs
    /// no allocation.
    /// </remarks>
    public IReadOnlyList<HunterView> Enemies
    {
        get
        {
            for (var index = 0; index < _hunters.Count; index++)
            {
                var hunter = _hunters[index];

                _enemyViews[index] = new HunterView(
                    hunter.Cell,
                    hunter.From,
                    StepFraction(hunter.StepLeft, hunter.StepTotal),
                    hunter.StunSeconds > 0,
                    hunter.Dormant);
            }

            return _enemyViews;
        }
    }

    /// <summary>Gets how many hunters are on the floor.</summary>
    public int HunterCount => _hunters.Count;

    /// <summary>Gets the cell the first hunter stepped from, for the renderer's slide.</summary>
    public Cell PreviousEnemy => _hunters[0].From;

    /// <summary>Gets how far through its step the first hunter's figure is, from 0 to 1.</summary>
    public double EnemyStepFraction => StepFraction(_hunters[0].StepLeft, _hunters[0].StepTotal);

    /// <summary>Gets the current multiplier on how fast the hunters' clocks run.</summary>
    /// <remarks>
    /// Drag slows the clock to 40%; its hangover speeds it up by 10%. Both are one number so the
    /// individual-hunter and Pack clocks cannot disagree about what time it is.
    /// </remarks>
    private double HunterTimeScale =>
        (_dragSecondsLeft > 0 ? 0.4 : _dragPenaltyLeft > 0 ? 1.1 : 1.0) *
        (IsTideIn ? TideHunterScale : 1.0);

    /// <summary>
    /// Returns how long <paramref name="hunter"/> needs before its next step: one normal step,
    /// times the cost of the cell it is about to enter.
    /// </summary>
    /// <param name="hunter">The hunter whose next step is being timed.</param>
    /// <remarks>
    /// A cell costs one normal step, except for a safe room's floor, which a hunter prices out of
    /// reach on purpose.
    /// </remarks>
    private double SecondsUntilNextStep(Hunter hunter)
    {
        var route = EnemyRouteToTarget(hunter);
        var hunted = HasCondition(DescentCondition.Hunted) && hunter == _hunters[0];

        if (route.Count <= hunter.NextStep)
        {
            return hunted ? _config.EnemyStepSeconds * 0.8 : _config.EnemyStepSeconds;
        }

        var next = route[hunter.NextStep];
        var interval = _config.EnemyStepSeconds * CostOfEntering(next);

        // Hunted is one relentless pursuer, not a faster pack: only the first hunter gets the
        // 20% edge, so the other hunters stay readable and dodgeable.
        return hunted ? interval * 0.8 : interval;
    }

    /// <summary>
    /// Moves one hunter a cell along its route, ending the game if that brings it onto the
    /// player's cell, or tears apart a sealed barrier that stands in the way.
    /// </summary>
    /// <param name="hunter">The hunter that is stepping.</param>
    /// <param name="interval">
    /// How long the step that just completed took. Recorded so the renderer can slide the hunter
    /// over the same time, whatever cell it walked into.
    /// </param>
    /// <remarks>
    /// Tearing the seal is a step of its own: the barrier shatters, nothing moves, and the next
    /// route is computed over plain floor. That is what makes a sealed barrier read as an
    /// obstacle the killer deals with, rather than something it walks through after a pause.
    /// </remarks>
    private void AdvanceEnemy(Hunter hunter, double interval)
    {
        var route = EnemyRouteToTarget(hunter);

        // A single-cell route means the hunter is already on its destination, which either has
        // already ended the game or is the wisp it just consumed; nothing left to do.
        if (route.Count <= 1 || hunter.NextStep >= route.Count)
        {
            return;
        }

        var next = route[hunter.NextStep];

        // The creature cannot share the player's cell during the post-catch window, so it waits
        // outside and strikes when the window closes. Letting it step on would either overlap the
        // two or silently extend the invulnerability, both of which misrepresent the rule.
        if (next == _player && _invulnerableSeconds > 0)
        {
            return;
        }

        hunter.From = hunter.Cell;
        hunter.Cell = next;
        hunter.StepLeft = interval;
        hunter.StepTotal = interval;
        hunter.NextStep++;
        Raise(GameEvent.KillerStep);

        // The hunters carry their own light, so what the player can see changes as they move
        // even when the player stands still.
        RecomputeVisibility();

        // The rest of the cached route is still the best way to a player who has not moved,
        // so it is reused rather than recomputed every step.
        if (hunter.Cell == _player)
        {
            TakeHit(hunter);
            return;
        }

        // The lantern is what the hunters were walking toward, so reaching it puts the light
        // out: the throw buys time, but it is not a safe place to leave the only light.
        if (_lantern is { } lantern && hunter.Cell == lantern)
        {
            ClearLantern();
        }

    }

    /// <summary>
    /// Returns the killer's route to whichever target it currently wants, recomputing it only
    /// when it was invalidated.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A hunter only knows the player's exact cell inside the aura. Outside it, it walks to the
    /// last cell it saw the player on and then wanders a step at a time. Before this, every hunter
    /// ran a perfect shortest path from any distance, which made the aura an ornament: the player
    /// could see nothing, and the hunt still came straight to them through the rock.
    /// </para>
    /// <para>
    /// The target is chosen by the same Dijkstra search that does the walking: the killer runs
    /// to the player, and to the wisp as well when one is glowing, and follows whichever route
    /// is genuinely cheaper by the current costs. That is why a wisp thrown into a side branch
    /// <i>works</i> — it is not a scripted "distracted" state, it is the shortest path simply
    /// pointing somewhere else.
    /// </para>
    /// <para>
    /// Ties go to the player, so a wisp can never make the killer dither between two equal
    /// options.
    /// </para>
    /// </remarks>
    private IReadOnlyList<Cell> EnemyRouteToTarget(Hunter hunter)
    {
        RefreshHunterSenses(hunter);

        // A route with steps left is still valid; an exhausted one is rebuilt, which is how a
        // wandering hunter keeps moving instead of stopping at the end of its last step.
        if (hunter.Route is not null && hunter.NextStep < hunter.Route.Count)
        {
            return hunter.Route;
        }

        // Nothing to chase: no lantern, and the player is outside the aura and not remembered.
        if (_lantern is null && hunter.KnownPlayer is null)
        {
            hunter.Route = WanderRoute(hunter);
            hunter.NextStep = 1;
            return hunter.Route;
        }

        // While the lantern burns, it is the target: the hunters see the light, not the player.
        // A veil freezes the target at the cell they last saw, so the player can step away while
        // the hunt searches the room they left.
        var destination = _lantern ?? hunter.KnownPlayer ?? _player;

        var toPlayer = _pathfinder.FindPath(_maze, hunter.Cell, destination, cell => CostOfEnteringFor(hunter, cell));
        hunter.Route = toPlayer;

        hunter.NextStep = 1;
        return hunter.Route;
    }

    /// <summary>
    /// Updates what <paramref name="hunter"/> knows about the player's cell.
    /// </summary>
    /// <param name="hunter">The hunter whose senses are being read.</param>
    /// <remarks>
    /// <para>
    /// The hunter sees the player within <see cref="HunterPerceptionSteps"/>, or within the floor's
    /// own aura when a card has widened it. A veil is the exception: it is exactly the window in
    /// which the player is not observed, so it freezes the remembered cell instead of refreshing
    /// it.
    /// </para>
    /// <para>
    /// When a hunter reaches the cell it last saw the player on and the player is not there, the
    /// memory is cleared and it falls back to wandering.
    /// </para>
    /// </remarks>
    private void RefreshHunterSenses(Hunter hunter)
    {
        // A veil freezes the memory instead of refreshing it. The clear below still runs, so a
        // hunter that arrives at the cell it last saw the player on starts searching again
        // rather than standing on a stale spot for the whole veil.
        if (!IsVeiled)
        {
            var radius = Math.Max(HunterPerceptionSteps, _config.EnemyAuraDistance);
            var inAura = DistancesFrom(_maze, hunter.Cell, radius).ContainsKey(_player);

            if (inAura)
            {
                if (hunter.KnownPlayer is not { } known || !SameCell(known, _player))
                {
                    hunter.KnownPlayer = _player;
                    hunter.Route = null;
                    hunter.NextStep = 0;
                }

                return;
            }
        }

        if (hunter.KnownPlayer is { } remembered && SameCell(hunter.Cell, remembered))
        {
            hunter.KnownPlayer = null;
            hunter.Route = null;
            hunter.NextStep = 0;
        }
    }

    /// <summary>
    /// Chooses one random open step for a hunter that has lost the player.
    /// </summary>
    /// <param name="hunter">The hunter searching.</param>
    /// <returns>A two-cell route from its cell to the chosen neighbour, or its cell alone.</returns>
    /// <remarks>
    /// A wander is one step at a time rather than a patrol path: it keeps the floor moving without
    /// handing an out-of-sight hunter a map of the player's route. The step is drawn from the
    /// injected <see cref="IRandom"/>, so a seeded run searches the same way twice.
    /// </remarks>
    private IReadOnlyList<Cell> WanderRoute(Hunter hunter)
    {
        var open = new List<Cell>(NeighbourDirections.Length);
        var forward = new List<Cell>(NeighbourDirections.Length);

        foreach (var direction in NeighbourDirections)
        {
            if (_maze.HasWall(hunter.Cell.Row, hunter.Cell.Column, direction))
            {
                continue;
            }

            var (rowDelta, columnDelta) = direction.Delta();
            var row = hunter.Cell.Row + rowDelta;
            var column = hunter.Cell.Column + columnDelta;

            if (row < 0 || row >= _maze.Rows || column < 0 || column >= _maze.Columns ||
                _maze.IsSolid(row, column))
            {
                continue;
            }

            var cell = _maze.GetCell(row, column);

            // A wandering hunter must not wander into the safe room either: the room is a
            // sanctuary, and a searcher that happens to drift through it breaks that.
            if (HunterAt(cell) is not null ||
                (_safeRoom is { } room && room.Contains(cell)))
            {
                continue;
            }

            open.Add(cell);

            // Do not immediately walk back the way it came unless that is the only way out: an
            // unbiased random walk sits at a junction forever, which reads as a broken hunter.
            if (!SameCell(cell, hunter.From))
            {
                forward.Add(cell);
            }
        }

        // A dead end has no forward option, so turning around is the step that is left.
        var options = forward.Count > 0 ? forward : open;

        if (options.Count == 0)
        {
            return [hunter.Cell];
        }

        return [hunter.Cell, options[_random.NextInt(options.Count)]];
    }

    /// <summary>How many normal steps a hunter will pay to avoid standing on another one.</summary>
    private const int HunterStackCost = 4;

    /// <summary>
    /// How many normal steps a hunter will walk rather than set foot in the safe room.
    /// </summary>
    /// <remarks>
    /// The room is a dead end behind one door, so no route to the player ever needs to cross it:
    /// a large finite price keeps it out of every chase without making the cell genuinely
    /// impassable (which would risk a route the pathfinder cannot build at all).
    /// </remarks>
    private const int SafeRoomEnterCost = 500;

    /// <summary>
    /// The cost for <paramref name="hunter"/> to enter <paramref name="cell"/>: the normal price,
    /// plus a surcharge for a cell another hunter is standing on.
    /// </summary>
    /// <param name="hunter">The hunter that is routing.</param>
    /// <param name="cell">The cell it would enter.</param>
    /// <returns>The price in normal steps.</returns>
    /// <remarks>
    /// The surcharge is finite on purpose. Two hunters may share a cell when the maze leaves them
    /// no alternative, but they should look for a way around first: a stack of two monsters reads
    /// as one, and the player cannot tell there are two of them in the corridor.
    /// </remarks>
    private int CostOfEnteringFor(Hunter hunter, Cell cell) =>
        CostOfEntering(cell) + (HunterAt(cell) is { } occupant && occupant != hunter ? HunterStackCost : 0);

    /// <summary>
    /// The killer's cost to enter a cell: prohibitive for a sealed barrier, expensive for a
    /// spent one, normal otherwise. The value is always finite, which is what guarantees a
    /// route always exists and keeps the maze free of soft-locks.
    /// </summary>
    /// <remarks>
    /// The sealed price is finite on purpose. A truly impassable cell would let the player wall
    /// the killer in, so a sealed barrier is instead priced so high that any real detour wins —
    /// and when there is no detour, the killer pays it by tearing the barrier apart.
    /// </remarks>
    private int CostOfEntering(Cell cell)
    {
        if (_safeRoom is { } room && room.Contains(cell))
        {
            return SafeRoomEnterCost;
        }

        return 1;
    }

    /// <summary>
    /// Returns the hunter standing on <paramref name="cell"/>, or <see langword="null"/> when
    /// the cell is empty.
    /// </summary>
    /// <param name="cell">The cell to inspect.</param>
    /// <returns>The hunter on that cell, or null.</returns>
    private Hunter? HunterAt(Cell cell)
    {
        foreach (var hunter in _hunters)
        {
            if (hunter.Cell == cell)
            {
                return hunter;
            }
        }

        return null;
    }

    /// <summary>
    /// Marks every cached hunter route as out of date; the next step recomputes them.
    /// </summary>
    private void InvalidateEnemyRoute()
    {
        foreach (var hunter in _hunters)
        {
            hunter.Route = null;
            hunter.NextStep = 0;
        }
    }

    /// <summary>
    /// One hunter's private state: where it is, where it stepped from, how long that step is
    /// taking, and the route it is following. Kept as a mutable class rather than a record so the
    /// rules can update it in place, and private so the only way to read it is <see cref="Enemies"/>.
    /// </summary>
    private sealed class Hunter
    {
        /// <summary>Creates a hunter standing on <paramref name="cell"/>, going nowhere yet.</summary>
        /// <param name="cell">The cell it starts on.</param>
        public Hunter(Cell cell)
        {
            Cell = cell;
            From = cell;
        }

        /// <summary>Gets or sets the cell it is on.</summary>
        public Cell Cell { get; set; }

        /// <summary>Gets or sets the cell it stepped from, for the renderer's slide.</summary>
        public Cell From { get; set; }

        /// <summary>Gets or sets the seconds left in its current step.</summary>
        public double StepLeft { get; set; }

        /// <summary>Gets or sets how long that step was, so the slide can be a fraction.</summary>
        public double StepTotal { get; set; }

        /// <summary>Gets or sets how far it has banked towards its next step.</summary>
        public double Elapsed { get; set; }

        /// <summary>Gets or sets the seconds of stun left, during which it neither moves nor banks.</summary>
        public double StunSeconds { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether this hunter is asleep: it neither moves, banks a
        /// step nor carries light until something wakes it.
        /// </summary>
        public bool Dormant { get; set; }

        /// <summary>Gets or sets the cached route to its chosen target.</summary>
        public IReadOnlyList<Cell>? Route { get; set; }

        /// <summary>Gets or sets the index of the next cell on that route.</summary>
        public int NextStep { get; set; }

        /// <summary>
        /// Gets or sets the cell this hunter last saw the player on, used while a veil is up.
        /// Null means it is not searching a remembered cell.
        /// </summary>
        public Cell? KnownPlayer { get; set; }
    }
}
