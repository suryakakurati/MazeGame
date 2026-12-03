using System;
using System.Collections.Generic;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game;

/// <summary>
/// The rules that bend a whole floor or a whole run: the descent conditions and the
/// late floors' own timers — the tide, the gilded locks, the thread gates, the
/// long door, the burning lantern, Regrowth and Fracture.
/// </summary>
public sealed partial class GameState
{
    /// <summary>Gets the floor's exclusive rule, or <see langword="null"/> for none.</summary>
    public FloorRule? Rule => _config.Rule;

    /// <summary>Gets the first thread gate's cell, or <see langword="null"/> when the floor has none.</summary>
    public Cell? ThreadGateA => _threadGateA;

    /// <summary>Gets the second thread gate's cell, or <see langword="null"/> when the floor has none.</summary>
    public Cell? ThreadGateB => _threadGateB;

    /// <summary>
    /// Gets how much of the arch's hold is left to run, from 0 to 1; zero when the long-door rule is
    /// not in force or the player is not standing on the arch.
    /// </summary>
    public double ExitHoldFraction =>
        _config.Rule != FloorRule.LongDoor
            ? 0.0
            : Math.Clamp(_exitHoldSeconds / LongDoorHoldSeconds, 0, 1);

    /// <summary>Gets how many steps of vision the burning lantern has taken, zero when the rule is off.</summary>
    public int LanternLoss => _lanternLoss;

    /// <summary>Gets the descent conditions in force on this floor.</summary>
    public IReadOnlyList<DescentCondition> Conditions => _config.Conditions;

    /// <summary>Gets a value indicating whether the dark half of an Eclipse is running.</summary>
    public bool IsEclipseDark => _eclipseDark;

    /// <summary>Tests whether <paramref name="condition"/> is in force on this floor.</summary>
    /// <param name="condition">The condition to test.</param>
    /// <returns><see langword="true"/> when it is in the floor's config.</returns>
    public bool HasCondition(DescentCondition condition) => _config.Conditions.Contains(condition);

    /// <summary>Gets the locks on this floor, empty on every floor but the Gilded Cage.</summary>
    public IReadOnlyList<Cell> Locks => _locks;

    /// <summary>Gets a value indicating whether the lock on <paramref name="cell"/> has been thrown.</summary>
    /// <param name="cell">The cell to ask about.</param>
    /// <returns><see langword="true"/> when the lock is open.</returns>
    public bool IsLockThrown(Cell cell) => _locksThrown.Contains(cell);

    /// <summary>Gets how many locks still bar the arch.</summary>
    public int LocksRemaining => _locks.Count - _locksThrown.Count;

    /// <summary>Gets how far along its cycle the tide is, which is <see cref="TidePhase.Dry"/> off the Drowned Halls.</summary>
    public TidePhase Tide
    {
        get
        {
            if (_config.Rule != FloorRule.Tide)
            {
                return TidePhase.Dry;
            }

            var cycle = TideDrySeconds + TideFloodSeconds;
            var position = _tideElapsed % cycle;

            if (position < TideDrySeconds - TideSwellSeconds)
            {
                return TidePhase.Dry;
            }

            return position < TideDrySeconds ? TidePhase.Swell : TidePhase.Flood;
        }
    }

    /// <summary>Gets a value indicating whether the water is in right now.</summary>
    public bool IsTideIn => Tide == TidePhase.Flood;

    /// <summary>Gets the seconds until the tide next changes.</summary>
    public double TideSecondsLeft
    {
        get
        {
            if (_config.Rule != FloorRule.Tide)
            {
                return 0.0;
            }

            var cycle = TideDrySeconds + TideFloodSeconds;
            var position = _tideElapsed % cycle;

            return position < TideDrySeconds ? TideDrySeconds - position : cycle - position;
        }
    }

    /// <summary>
    /// Moves the player to the other thread gate when they step onto one, if the cooldown has run
    /// out.
    /// </summary>
    /// <remarks>
    /// The gate is one-way in the moment, not one-way in the floor: stepping onto either end takes
    /// you to the other, and the two-second cooldown is what stops holding a direction from
    /// ping-ponging between them.
    /// </remarks>
    private void TryUseThreadGate()
    {
        if (_config.Rule != FloorRule.ThreadGates || _threadGateCooldown > 0)
        {
            return;
        }

        if (_threadGateA is not { } first || _threadGateB is not { } second)
        {
            return;
        }

        Cell target;

        if (SameCell(_player, first))
        {
            target = second;
        }
        else if (SameCell(_player, second))
        {
            target = first;
        }
        else
        {
            return;
        }

        _playerFrom = _player;
        _player = target;
        ResetExitHoldIfMoved();
        _threadGateCooldown = ThreadGateCooldownSeconds;
        InvalidateEnemyRoute();
        RecomputeVisibility();
        SyncSafeRoom();
        Raise(GameEvent.Teleported);

        CollectKeyAt(_player);
        ResolveCuriosityAt(_player);
        ResolveRelicAt(_player);
        TryThrowLockAt(_player);

        if (_config.MagneticKeys)
        {
            CollectAdjacentKeys();
        }

        TryOpenEcho();
    }

    /// <summary>Wakes any sleeper the player has just come within reach of.</summary>
    private void WakeSleepers()
    {
        if (_config.Rule != FloorRule.Sleeper)
        {
            return;
        }

        var near = DistancesFrom(_maze, _player, SleeperWakeDistance);
        var woke = false;

        foreach (var hunter in _hunters)
        {
            if (!hunter.Dormant || !near.ContainsKey(hunter.Cell))
            {
                continue;
            }

            hunter.Dormant = false;
            woke = true;
        }

        if (woke)
        {
            InvalidateEnemyRoute();
        }
    }

    /// <summary>Wakes every sleeper on the floor, on a bloom pickup or a catch.</summary>
    private void WakeAllSleepers()
    {
        if (_config.Rule != FloorRule.Sleeper)
        {
            return;
        }

        var woke = false;

        foreach (var hunter in _hunters)
        {
            if (!hunter.Dormant)
            {
                continue;
            }

            hunter.Dormant = false;
            woke = true;
        }

        if (woke)
        {
            InvalidateEnemyRoute();
        }
    }

    /// <summary>Winds the long door's hold while the player stands on an unlocked arch.</summary>
    private void AdvanceLongDoor(double deltaSeconds)
    {
        if (!SameCell(_player, _exit) || !IsExitUnlocked)
        {
            _exitHoldSeconds = 0;
            return;
        }

        _exitHoldSeconds += deltaSeconds;

        if (_exitHoldSeconds < LongDoorHoldSeconds)
        {
            return;
        }

        _exitHoldSeconds = LongDoorHoldSeconds;
        _status = GameStatus.Won;
        Raise(GameEvent.FloorCleared);
    }

    /// <summary>Takes a step of vision away every forty seconds, down to a floor of one.</summary>
    private void AdvanceLanternLoss(double deltaSeconds)
    {
        var most = Math.Max(0, _config.VisionRadius - 1);

        if (_lanternLoss >= most)
        {
            return;
        }

        _lanternLossElapsed += deltaSeconds;
        var changed = false;

        while (_lanternLossElapsed >= LanternLossIntervalSeconds && _lanternLoss < most)
        {
            _lanternLossElapsed -= LanternLossIntervalSeconds;
            _lanternLoss++;
            changed = true;
        }

        if (changed)
        {
            RecomputeVisibility();
        }
    }

    /// <summary>Breaks the long door's hold when the player is no longer standing on the arch.</summary>
    /// <remarks>
    /// Wound by the move itself rather than by the next frame: a hold that survived the step away
    /// would let a player accumulate it in someone else's corridor.
    /// </remarks>
    private void ResetExitHoldIfMoved()
    {
        if (!SameCell(_player, _exit))
        {
            _exitHoldSeconds = 0;
        }
    }

    /// <summary>Winds the tide's clock and rebuilds the light when the water turns.</summary>
    /// <param name="deltaSeconds">Seconds since the last frame.</param>
    /// <remarks>
    /// The tide is only read when the floor's rule is in force, and the flood is only a change of
    /// sight and pace: no cell becomes impassable, so the floor never puts a player in the water
    /// or a hunter in a wall. The rebuild happens once per turn of the tide, not per frame.
    /// </remarks>
    private void AdvanceTide(double deltaSeconds)
    {
        if (_config.Rule != FloorRule.Tide)
        {
            return;
        }

        var before = Tide;
        _tideElapsed += deltaSeconds;

        if (Tide == before)
        {
            return;
        }

        RecomputeVisibility();
        Raise(GameEvent.TideTurned);
    }

    /// <summary>Runs the timed part of every descent condition in force.</summary>
    /// <param name="deltaSeconds">The frame's length.</param>
    /// <remarks>
    /// Regrowth and Fracture mutate the maze, so both invalidate the hunters' cached routes and
    /// rebuild visibility. Eclipse toggles the torch and repaints what the player knows.
    /// </remarks>
    private void AdvanceConditions(double deltaSeconds)
    {
        if (HasCondition(DescentCondition.Regrowth))
        {
            _regrowthSecondsLeft -= deltaSeconds;

            if (_regrowthSecondsLeft <= 0)
            {
                SealDeadEnd();
                _regrowthSecondsLeft = RegrowthIntervalSeconds;
            }
        }

        if (HasCondition(DescentCondition.Fracture))
        {
            _fractureSecondsLeft -= deltaSeconds;

            if (_fractureSecondsLeft <= 0)
            {
                FractureMaze();
                _fractureSecondsLeft = FractureIntervalSeconds;
            }
        }

        if (HasCondition(DescentCondition.Eclipse))
        {
            _eclipseSecondsLeft -= deltaSeconds;

            if (_eclipseSecondsLeft <= 0)
            {
                _eclipseDark = !_eclipseDark;
                _eclipseSecondsLeft = _eclipseDark ? EclipseDarkSeconds : EclipseLitSeconds;
                RecomputeVisibility();
                Raise(_eclipseDark ? GameEvent.EclipseFell : GameEvent.EclipseLifted);
            }
        }
    }

    /// <summary>
    /// Seals the mouth of one dead end, never one holding the player, a key, the exit, a hunter
    /// or the lantern.
    /// </summary>
    /// <remarks>
    /// A dead end has one passage, so closing it cannot disconnect anything the player needs; it
    /// just makes the maze surrender a hiding place. If every dead end is occupied there is
    /// nothing to do, and the next interval tries again.
    /// </remarks>
    private void SealDeadEnd()
    {
        var candidates = new List<(Cell Cell, Direction Direction)>();

        for (var row = 0; row < _maze.Rows; row++)
        {
            for (var column = 0; column < _maze.Columns; column++)
            {
                if (_maze.IsSolid(row, column))
                {
                    continue;
                }

                var open = _maze.OpenDirections(row, column);
                if (open.Count != 1)
                {
                    continue;
                }

                var cell = _maze.GetCell(row, column);

                if (cell == _player ||
                    _keys.Contains(cell) ||
                    cell == _exit ||
                    HunterAt(cell) is not null ||
                    IsLandmarkCell(cell) ||
                    (_lantern is { } lantern && cell == lantern))
                {
                    continue;
                }

                candidates.Add((cell, open[0]));
            }
        }

        if (candidates.Count == 0)
        {
            return;
        }

        var (deadEnd, passage) = candidates[_random.NextInt(candidates.Count)];
        _maze.AddWall(deadEnd.Row, deadEnd.Column, passage);
        Raise(GameEvent.WallSealed);
        InvalidateEnemyRoute();
        RecomputeVisibility();
    }

    /// <summary>
    /// Returns whether <paramref name="cell"/> holds something a floor rule must not delete or
    /// cut off: an unread Echo, the safe room (or its door) and a thread gate.
    /// </summary>
    /// <remarks>
    /// Regrowth and Fracture are allowed to reshape empty corridors, but the Echo is the floor's
    /// story and one of its heals, the room is a whole interaction, and a gate is the floor's rule.
    /// Losing any of them to a timer is a bug the player cannot see the cause of. An Echo that has
    /// already been heard is a memorial, not a pickup, so it is no longer protected.
    /// </remarks>
    private bool IsLandmarkCell(Cell cell) =>
        (_echo is { } echo && !_echoRead && cell == echo) ||
        (_safeRoom is { } room && (room.Contains(cell) || cell == room.Door)) ||
        (_threadGateA is { } first && cell == first) ||
        (_threadGateB is { } second && cell == second);

    /// <summary>
    /// Opens one wall and closes another, skipping any close that would disconnect the exit, a
    /// key, a hunter, an unread Echo, the safe room's door or a thread gate from the player.
    /// </summary>
    /// <remarks>
    /// The opening is always safe: removing a wall can only add routes. The close is tried on
    /// passages between two cells that both have another way out, then checked against the
    /// things the floor still needs; a candidate that fails is put back and the next is tried.
    /// </remarks>
    private void FractureMaze()
    {
        (Cell Cell, Direction Direction)? opened = OpenRandomWall();
        CloseRandomPassage(opened);
        InvalidateEnemyRoute();
        RecomputeVisibility();
    }

    /// <summary>Removes one interior wall at random and raises the event for it.</summary>
    /// <returns>The wall that was opened, for the close step to avoid undoing it.</returns>
    private (Cell Cell, Direction Direction)? OpenRandomWall()
    {
        var walls = new List<(Cell Cell, Direction Direction)>();

        for (var row = 0; row < _maze.Rows; row++)
        {
            for (var column = 0; column < _maze.Columns; column++)
            {
                if (_maze.IsSolid(row, column))
                {
                    continue;
                }

                foreach (var direction in new[] { Direction.East, Direction.South })
                {
                    var (rowDelta, columnDelta) = direction.Delta();
                    var neighbourRow = row + rowDelta;
                    var neighbourColumn = column + columnDelta;

                    if (neighbourRow < 0 || neighbourRow >= _maze.Rows ||
                        neighbourColumn < 0 || neighbourColumn >= _maze.Columns ||
                        _maze.IsSolid(neighbourRow, neighbourColumn) ||
                        !_maze.HasWall(row, column, direction))
                    {
                        continue;
                    }

                    walls.Add((_maze.GetCell(row, column), direction));
                }
            }
        }

        if (walls.Count == 0)
        {
            return null;
        }

        var chosen = walls[_random.NextInt(walls.Count)];
        _maze.RemoveWall(chosen.Cell.Row, chosen.Cell.Column, chosen.Direction);
        Raise(GameEvent.WallOpened);
        return chosen;
    }

    /// <summary>
    /// Closes one passage that keeps every key, the exit and every hunter reachable.
    /// </summary>
    /// <param name="opened">The wall just opened, excluded so Fracture cannot simply undo itself.</param>
    private void CloseRandomPassage((Cell Cell, Direction Direction)? opened)
    {
        var passages = new List<(Cell Cell, Direction Direction)>();

        for (var row = 0; row < _maze.Rows; row++)
        {
            for (var column = 0; column < _maze.Columns; column++)
            {
                if (_maze.IsSolid(row, column) || _maze.OpenDirections(row, column).Count < 2)
                {
                    continue;
                }

                foreach (var direction in new[] { Direction.East, Direction.South })
                {
                    var (rowDelta, columnDelta) = direction.Delta();
                    var neighbourRow = row + rowDelta;
                    var neighbourColumn = column + columnDelta;

                    if (neighbourRow < 0 || neighbourRow >= _maze.Rows ||
                        neighbourColumn < 0 || neighbourColumn >= _maze.Columns ||
                        _maze.IsSolid(neighbourRow, neighbourColumn) ||
                        _maze.HasWall(row, column, direction) ||
                        _maze.OpenDirections(neighbourRow, neighbourColumn).Count < 2)
                    {
                        continue;
                    }

                    var candidate = (_maze.GetCell(row, column), direction);

                    if (opened is { } open &&
                        open.Cell == candidate.Item1 && open.Direction == candidate.Item2)
                    {
                        continue;
                    }

                    passages.Add(candidate);
                }
            }
        }

        if (passages.Count == 0)
        {
            return;
        }

        _random.Shuffle(passages);

        foreach (var (cell, direction) in passages)
        {
            _maze.AddWall(cell.Row, cell.Column, direction);

            if (ConnectivityPreserved())
            {
                Raise(GameEvent.WallClosed);
                return;
            }

            _maze.RemoveWall(cell.Row, cell.Column, direction);
        }
    }

    /// <summary>
    /// Returns whether the player can still reach the exit, every key and every hunter.
    /// </summary>
    /// <remarks>
    /// Empty branches are allowed to be cut off: Regrowth deliberately seals dead ends, and a
    /// closed corridor that holds nothing the floor needs is a legitimate new shape.
    /// </remarks>
    private bool ConnectivityPreserved()
    {
        var reachable = DistancesFrom(_maze, _player, _maze.CellCount);

        if (!reachable.ContainsKey(_exit))
        {
            return false;
        }

        foreach (var key in _keys)
        {
            if (!reachable.ContainsKey(key))
            {
                return false;
            }
        }

        foreach (var hunter in _hunters)
        {
            if (!reachable.ContainsKey(hunter.Cell))
            {
                return false;
            }
        }

        // A close may cut off an empty branch, but not one that holds the floor's story, its one
        // safe room or its gate. Those are the landmarks a player walks back for.
        if (_echo is { } echo && !_echoRead && !reachable.ContainsKey(echo))
        {
            return false;
        }

        // The door itself can survive while the room behind it is cut off, so the check is on a
        // room cell: all nine are open to each other, and the centre is the clearest witness.
        if (_safeRoom is { } room && !reachable.ContainsKey(room.Center))
        {
            return false;
        }

        if ((_threadGateA is { } gateA && !reachable.ContainsKey(gateA)) ||
            (_threadGateB is { } gateB && !reachable.ContainsKey(gateB)))
        {
            return false;
        }

        return true;
    }

    /// <summary>Moves the exit to a far cell, away from the player and the things still on the floor.</summary>
    /// <remarks>
    /// Drift is announced by the sound layer and by the arch itself changing cells. The new cell
    /// is the furthest reachable one that holds nothing, so it is always findable.
    /// </remarks>
    private void RelocateExit()
    {
        var distances = DistancesFrom(_maze, _player, _maze.CellCount);
        Cell? best = null;
        var bestDistance = -1;

        foreach (var (cell, distance) in distances)
        {
            if (cell == _player ||
                _keys.Contains(cell) ||
                cell == _exit ||
                HunterAt(cell) is not null ||
                IsLandmarkCell(cell) ||
                (_lantern is { } lantern && cell == lantern))
            {
                continue;
            }

            if (distance > bestDistance ||
                (distance == bestDistance && best is { } current && Precedes(cell, current)))
            {
                best = cell;
                bestDistance = distance;
            }
        }

        if (best is not { } newExit || newExit == _exit)
        {
            return;
        }

        _exit = newExit;
        Raise(GameEvent.ExitMoved);
    }

    /// <summary>
    /// Winds the hunters forward by one step after a player step under The Listener.
    /// </summary>
    /// <param name="sprinting">Whether the step was a sprint, which is worth a second step.</param>
    private void CreditListenerStep(bool sprinting)
    {
        foreach (var hunter in _hunters)
        {
            if (hunter.StunSeconds > 0)
            {
                continue;
            }

            var interval = SecondsUntilNextStep(hunter);
            AdvanceEnemy(hunter, interval);

            if (_status != GameStatus.InProgress)
            {
                return;
            }

            if (sprinting)
            {
                AdvanceEnemy(hunter, interval);

                if (_status != GameStatus.InProgress)
                {
                    return;
                }
            }
        }
    }
}
