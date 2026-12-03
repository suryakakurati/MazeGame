using System;
using System.Collections.Generic;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game;

/// <summary>
/// Building a floor: where the cast, the locks, the curiosity, the Echo and the
/// thread gates are put on a maze that already exists.
/// </summary>
public sealed partial class GameState
{
    /// <summary>
    /// Chooses where the hunters start: the furthest dead ends from the player, one per hunter.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The dead-end rule matters for playability, not just atmosphere. A perfect maze is a
    /// tree, so a killer standing in a corridor sits on the only route between the player
    /// and everything behind it — and since the player cannot walk through the killers, those
    /// cells would be permanently unreachable. A dead-end cell has exactly one opening, so
    /// removing it from a tree leaves the rest connected: every key and the exit stay
    /// reachable without ever stepping on a hunter.
    /// </para>
    /// <para>
    /// Distance is measured through the maze (a breadth-first walk), not as the crow flies, so
    /// the hunters start genuinely far away. Ties go to dead ends, then to row-major order, so
    /// the same seed always places them on the same cells. Later hunters are measured from the
    /// player as well, so two of them are never stacked in the same corner.
    /// </para>
    /// </remarks>
    private static List<Cell> ChooseHunterStarts(
        Grid maze,
        Cell player,
        IPathfinder pathfinder,
        int count,
        HashSet<(int Row, int Column)>? excluded = null)
    {
        var starts = new List<Cell>(count);
        var distances = DistancesFrom(maze, player, maze.CellCount);

        for (var index = 0; index < count; index++)
        {
            Cell? best = null;
            var bestDistance = -1;
            var bestIsDeadEnd = false;

            for (var row = 0; row < maze.Rows; row++)
            {
                for (var column = 0; column < maze.Columns; column++)
                {
                    var cell = maze.GetCell(row, column);

                    if (cell == player || starts.Contains(cell) ||
                        !distances.TryGetValue(cell, out var distance) ||
                        (excluded is not null && excluded.Contains((cell.Row, cell.Column))))
                    {
                        continue;
                    }

                    // Three walls means exactly one opening: a dead end, and so a leaf. The first
                    // hunter must take one, or it can wall the player off; a second may take any
                    // far cell once the good leaves are gone.
                    var isDeadEnd = cell.WallCount == 3;
                    var better = best is null || distance > bestDistance ||
                        (distance == bestDistance && isDeadEnd && !bestIsDeadEnd);

                    if (!better)
                    {
                        continue;
                    }

                    best = cell;
                    bestDistance = distance;
                    bestIsDeadEnd = isDeadEnd;
                }
            }

            // A maze with no dead ends (for example a closed loop, which the generator never
            // makes but a hand-built test maze can) has no safe leaf to use. Fall back to the
            // furthest unused cell instead, so two hunters can never be placed on one cell — a
            // corridor of bare cells is exactly where that would happen.
            if (best is null)
            {
                foreach (var (cell, _) in distances)
                {
                    if (cell == player || starts.Contains(cell) ||
                        (excluded is not null && excluded.Contains((cell.Row, cell.Column))))
                    {
                        continue;
                    }

                    if (best is null || distances[cell] > distances[best.Value])
                    {
                        best = cell;
                    }
                }
            }

            // A hand-built floor can be disconnected, in which case the walk above never reaches the
            // cells behind the break and there is no "furthest" cell to pick. Any floor cell that is
            // not already taken keeps the constructor total; the original rule (the mirrored cell)
            // stays as the last resort for a maze with exactly as many cells as figures.
            if (best is null)
            {
                best = FindUnusedCell(maze, player, starts, excluded);
            }

            starts.Add(best ?? maze.GetCell(
                Math.Clamp(maze.Rows - 1 - player.Row, 0, maze.Rows - 1),
                Math.Clamp(maze.Columns - 1 - player.Column, 0, maze.Columns - 1)));
        }

        return starts;
    }

    /// <summary>
    /// Returns the first floor cell that is neither the player nor an already placed hunter.
    /// </summary>
    /// <param name="maze">The floor to search.</param>
    /// <param name="player">The cell to skip.</param>
    /// <param name="starts">The cells the earlier hunters took.</param>
    /// <param name="excluded">Cells nothing may be placed on, such as a safe room's.</param>
    /// <returns>An unused cell, or null when every cell is taken.</returns>
    private static Cell? FindUnusedCell(
        Grid maze,
        Cell player,
        List<Cell> starts,
        HashSet<(int Row, int Column)>? excluded)
    {
        for (var row = 0; row < maze.Rows; row++)
        {
            for (var column = 0; column < maze.Columns; column++)
            {
                if (maze.IsSolid(row, column) ||
                    (excluded is not null && excluded.Contains((row, column))))
                {
                    continue;
                }

                var cell = maze.GetCell(row, column);

                if (cell != player && !starts.Contains(cell))
                {
                    return cell;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Chooses the two thread gates: the furthest-apart pair of cells that is not the player, a
    /// hunter, the arch, a bloom or a safe room's floor.
    /// </summary>
    /// <param name="cells">Every placeable cell, already shuffled.</param>
    /// <param name="hunterCells">Where the hunters started.</param>
    /// <param name="roomCells">The safe room's cells, which a gate may not use.</param>
    /// <remarks>
    /// A double sweep finds near-antipodes in two breadth-first walks rather than one per pair, and
    /// keeps the pair deterministic from the floor's own random stream. Distance is measured
    /// through the maze, so a gate really is a shortcut rather than two cells that only look far
    /// apart.
    /// </remarks>
    private void PlaceThreadGates(
        List<Cell> cells,
        List<Cell> hunterCells,
        HashSet<(int Row, int Column)> roomCells)
    {
        var used = new HashSet<(int Row, int Column)>
        {
            (_player.Row, _player.Column),
            (_exit.Row, _exit.Column),
        };

        foreach (var key in _keys)
        {
            used.Add((key.Row, key.Column));
        }

        foreach (var hunterCell in hunterCells)
        {
            used.Add((hunterCell.Row, hunterCell.Column));
        }

        // The room's door is ordinary floor, but a gate on the only way out of a safe room would
        // teleport the player the moment they stepped back into the maze.
        if (_safeRoom is { } room)
        {
            used.Add((room.Door.Row, room.Door.Column));
        }

        var candidates = new List<Cell>(cells.Count);

        foreach (var cell in cells)
        {
            if (used.Contains((cell.Row, cell.Column)) || roomCells.Contains((cell.Row, cell.Column)))
            {
                continue;
            }

            candidates.Add(cell);
        }

        if (candidates.Count < 2)
        {
            return;
        }

        var start = candidates[_random.NextInt(candidates.Count)];
        var first = FurthestIn(candidates, start);
        var second = FurthestIn(candidates, first);

        if (SameCell(first, second))
        {
            return;
        }

        _threadGateA = first;
        _threadGateB = second;
    }

    /// <summary>Returns the candidate furthest from <paramref name="origin"/> through the maze.</summary>
    private Cell FurthestIn(List<Cell> candidates, Cell origin)
    {
        var distances = DistancesFrom(_maze, origin, _maze.CellCount);
        var best = origin;
        var bestDistance = -1;

        foreach (var cell in candidates)
        {
            if (!distances.TryGetValue(cell, out var distance) || distance <= bestDistance)
            {
                continue;
            }

            best = cell;
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>Compares two cells by position, so a wall that changed cannot make one unequal.</summary>
    private static bool SameCell(Cell first, Cell second) =>
        first.Row == second.Row && first.Column == second.Column;

    /// <summary>
    /// Chooses the cell the Echo stands on: the furthest dead end that is not on the shortest route
    /// between the player and the arch.
    /// </summary>
    /// <param name="maze">The floor's maze.</param>
    /// <param name="available">
    /// Every walkable cell that is not the player's, a hunter's, the arch's or a bloom's.
    /// </param>
    /// <param name="keyCount">How many of the front of <paramref name="available"/> are blooms.</param>
    /// <param name="player">Where the player starts.</param>
    /// <param name="exit">Where the arch is.</param>
    /// <param name="gateA">The first thread gate's cell, or null on a floor without gates.</param>
    /// <param name="gateB">The second thread gate's cell, or null on a floor without gates.</param>
    /// <returns>The Echo's cell, or <see langword="null"/> when the floor has no room for one.</returns>
    /// <remarks>
    /// <para>
    /// The rule is "off the critical path": a cell whose detour is at least two steps, so walking
    /// onto it is always a choice. Dead ends are preferred because that is what makes the light
    /// worth following, and among those the furthest from the start wins, so the Echo is never a
    /// decoration next to the opening.
    /// </para>
    /// <para>
    /// Distances are measured through the maze with a breadth-first walk, exactly like the
    /// hunters' starts, so a blob or an oval floor gets a genuinely remote cell rather than one
    /// that only looks remote. Ties go to the first cell in the shuffled order, which keeps a
    /// seeded run reproducible.
    /// </para>
    /// </remarks>
    private static Cell? ChooseEchoCell(
        Grid maze,
        List<Cell> available,
        int keyCount,
        Cell player,
        Cell exit,
        Cell? gateA = null,
        Cell? gateB = null)
    {
        const int DeadEndBonus = 1000;

        var fromPlayer = DistancesFrom(maze, player, int.MaxValue / 2);

        if (!fromPlayer.TryGetValue(exit, out var shortest))
        {
            return null;
        }

        var toExit = DistancesFrom(maze, exit, int.MaxValue / 2);
        Cell? best = null;
        var bestScore = -1;

        // The arch is available[0] and the blooms follow it, so the Echo is picked from the rest.
        for (var index = 1 + keyCount; index < available.Count; index++)
        {
            var cell = available[index];

            // A gate and an Echo on one cell would fight over what stepping onto it means: the
            // reader would be carried across the floor mid-page. The Echo is placed last, so it
            // is the one that gives way.
            if ((gateA is { } first && SameCell(cell, first)) ||
                (gateB is { } second && SameCell(cell, second)))
            {
                continue;
            }

            if (!fromPlayer.TryGetValue(cell, out var fromStart) ||
                !toExit.TryGetValue(cell, out var toArch))
            {
                continue;
            }

            var detour = fromStart + toArch - shortest;

            if (detour < 2)
            {
                continue;
            }

            var score = (detour * 4) + (CountOpenings(maze, cell) == 1 ? DeadEndBonus : 0) + fromStart;

            if (score > bestScore)
            {
                bestScore = score;
                best = cell;
            }
        }

        return best;
    }

    /// <summary>Counts the passages leaving <paramref name="cell"/>.</summary>
    private static int CountOpenings(Grid maze, Cell cell)
    {
        var openings = 0;

        foreach (var direction in NeighbourDirections)
        {
            if (!maze.HasWall(cell.Row, cell.Column, direction))
            {
                openings++;
            }
        }

        return openings;
    }

    /// <summary>
    /// Places the Gilded Cage's locks, spread across the walkable floor.
    /// </summary>
    /// <param name="available">The cells the exit, the blooms and the hunters did not take.</param>
    /// <param name="keyCount">How many blooms the floor holds.</param>
    /// <param name="roomCells">The safe room's cells, which nothing that must be found may use.</param>
    /// <remarks>
    /// The locks are taken at even intervals through the floor's cells sorted by distance from the
    /// player: near, middle and far. That is the whole puzzle — the three keys to the arch are not
    /// carried, they are three walks in three directions, and the floor has to be read before the
    /// first one is chosen.
    /// </remarks>
    private void PlaceLocks(
        List<Cell> available,
        int keyCount,
        HashSet<(int Row, int Column)> roomCells)
    {
        var fromPlayer = DistancesFrom(_maze, _player, int.MaxValue / 2);
        var candidates = new List<Cell>();

        for (var index = 1 + keyCount; index < available.Count; index++)
        {
            var cell = available[index];

            if (roomCells.Contains((cell.Row, cell.Column)) ||
                (_echo is { } echo && SameCell(cell, echo)) ||
                (_threadGateA is { } first && SameCell(cell, first)) ||
                (_threadGateB is { } second && SameCell(cell, second)))
            {
                continue;
            }

            candidates.Add(cell);
        }

        candidates.Sort((left, right) =>
        {
            var byDistance = fromPlayer.GetValueOrDefault(left).CompareTo(fromPlayer.GetValueOrDefault(right));

            return byDistance != 0
                ? byDistance
                : left.Row != right.Row ? left.Row.CompareTo(right.Row) : left.Column.CompareTo(right.Column);
        });

        for (var index = 0; index < LockCount && candidates.Count > 0; index++)
        {
            // Evenly spaced so the three walks are genuinely different lengths: the first lock is
            // the closest candidate, the last the furthest.
            var position = Math.Min(candidates.Count - 1, (index * candidates.Count) / LockCount);
            _locks.Add(candidates[position]);
            candidates.RemoveAt(position);
        }
    }

    /// <summary>
    /// Chooses the curiosity's cell: a detour off the shortest route to the arch.
    /// </summary>
    /// <param name="maze">The floor.</param>
    /// <param name="available">The cells everything else did not take.</param>
    /// <param name="keyCount">How many blooms the floor holds.</param>
    /// <param name="player">Where the player starts.</param>
    /// <param name="echo">The Echo's cell, or null.</param>
    /// <param name="gateA">The first thread gate, or null.</param>
    /// <param name="gateB">The second thread gate, or null.</param>
    /// <param name="locks">The Gilded Cage's locks, empty on every other floor.</param>
    /// <returns>The cell, or <see langword="null"/> when the floor has no room for a detour.</returns>
    /// <remarks>
    /// It prefers a dead end and a long detour, but only needs one step off the route: a curiosity
    /// is meant to be found by a player who looks around, not by a player who maps the floor.
    /// </remarks>
    private static Cell? ChooseCuriosityCell(
        Grid maze,
        List<Cell> available,
        int keyCount,
        Cell player,
        Cell? echo,
        Cell? gateA,
        Cell? gateB,
        IReadOnlyList<Cell> locks)
    {
        const int DeadEndBonus = 400;

        var fromPlayer = DistancesFrom(maze, player, int.MaxValue / 2);
        var toExit = DistancesFrom(maze, available[0], int.MaxValue / 2);

        if (!fromPlayer.TryGetValue(available[0], out var shortest))
        {
            return null;
        }

        Cell? best = null;
        var bestScore = -1;

        for (var index = 1 + keyCount; index < available.Count; index++)
        {
            var cell = available[index];

            if ((echo is { } heard && SameCell(cell, heard)) ||
                (gateA is { } first && SameCell(cell, first)) ||
                (gateB is { } second && SameCell(cell, second)) ||
                Contains(locks, cell) ||
                !fromPlayer.TryGetValue(cell, out var fromStart) ||
                !toExit.TryGetValue(cell, out var toArch))
            {
                continue;
            }

            var detour = fromStart + toArch - shortest;

            if (detour < 1)
            {
                continue;
            }

            var score = (detour * 4) + (CountOpenings(maze, cell) == 1 ? DeadEndBonus : 0) + fromStart;

            if (score > bestScore)
            {
                bestScore = score;
                best = cell;
            }
        }

        return best;
    }

    /// <summary>Tests whether <paramref name="cells"/> already holds a cell at the same position.</summary>
    private static bool Contains(IReadOnlyList<Cell> cells, Cell cell)
    {
        for (var index = 0; index < cells.Count; index++)
        {
            if (SameCell(cells[index], cell))
            {
                return true;
            }
        }

        return false;
    }
}
