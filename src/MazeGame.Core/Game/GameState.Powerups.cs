using System;
using System.Collections.Generic;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game;

/// <summary>
/// The five verbs — blink, veil, drag, lantern and shove — with the charges they spend
/// and the effects they leave running.
/// </summary>
public sealed partial class GameState
{
    /// <summary>Gets the powerup charges left on this floor.</summary>
    /// <remarks>
    /// The HUD reads this every frame. A charge is spent when the verb succeeds, not when it is
    /// requested, so a blink into rock or a shove at empty air costs nothing.
    /// </remarks>
    public PowerupCharges PowerupsRemaining => _powerupsRemaining;

    /// <summary>Gets the direction the player is facing, which the one-press verbs use.</summary>
    /// <remarks>
    /// Facing is updated by a direction press even when the step is blocked, so a player can turn
    /// to a wall and blink through it without first finding an open route.
    /// </remarks>
    public Direction Facing => _facing;

    /// <summary>Gets a value indicating whether the player is unseen.</summary>
    public bool IsVeiled => _veilSecondsLeft > 0;

    /// <summary>Gets a value indicating whether the player is standing still to complete a veil.</summary>
    public bool IsVeilCharging => _veilChannelLeft > 0;

    /// <summary>Gets how much of the veil is left, in seconds.</summary>
    public double VeilSecondsRemaining => _veilSecondsLeft;

    /// <summary>Gets a value indicating whether the hunt is currently slowed.</summary>
    public bool IsDragActive => _dragSecondsLeft > 0;

    /// <summary>Gets a value indicating whether the hunt is faster after a Drag ended.</summary>
    public bool IsDragPenalty => _dragPenaltyLeft > 0;

    /// <summary>Gets a value indicating whether a lantern is burning away from the player.</summary>
    public bool IsLanternActive => _lantern is not null;

    /// <summary>Gets the cell the thrown lantern is on, or null when it is in the player's hand.</summary>
    public Cell? LanternCell => _lantern;

    /// <summary>Gets how many seconds the thrown lantern has left.</summary>
    public double LanternSecondsRemaining => _lanternSecondsLeft;

    /// <summary>
    /// Gets where the player's light comes from: the thrown lantern while it burns, otherwise the
    /// player's own cell.
    /// </summary>
    public Cell LightOrigin => _lantern ?? _player;

    /// <summary>
    /// Blinks through the wall the player faces, leaving the breach open.
    /// </summary>
    /// <returns><see langword="true"/> when the player moved.</returns>
    /// <remarks>
    /// The breach is a real change to the maze: the wall is removed for the rest of the floor and
    /// the hunters can use it, which is what makes Blink a shortcut with a bill. It cannot leave
    /// the floor or enter rock, and it costs a charge only when it succeeds.
    /// </remarks>
    public bool TryBlink()
    {
        if (_status != GameStatus.InProgress ||
            _powerupsRemaining.Blink <= 0)
        {
            return false;
        }

        var (rowDelta, columnDelta) = _facing.Delta();
        var row = _player.Row + rowDelta;
        var column = _player.Column + columnDelta;

        if (!_maze.HasWall(_player.Row, _player.Column, _facing) ||
            row < 0 || row >= _maze.Rows || column < 0 || column >= _maze.Columns ||
            _maze.IsSolid(row, column))
        {
            return false;
        }

        var destination = _maze.GetCell(row, column);
        var caughtBy = HunterAt(destination);

        if (caughtBy is not null && _invulnerableSeconds > 0)
        {
            return false;
        }

        _powerupsRemaining = _powerupsRemaining.Adjust(PowerupKind.Blink, -1);
        _maze.RemoveWall(_player.Row, _player.Column, _facing);

        // Same rule as a step: a blink breaks the wind-up, never a finished veil. The breach is
        // loud, but the player is unseen while it happens.
        CancelVeilChannel();
        _playerFrom = _player;
        _player = destination;
        ResetExitHoldIfMoved();
        _playerStepLeft = NextPlayerStepSeconds();
        _playerStepTotal = _playerStepLeft;
        InvalidateEnemyRoute();
        RecomputeVisibility();
        SyncSafeRoom();
        Raise(GameEvent.Blink);

        CollectKeyAt(_player);
        ResolveCuriosityAt(_player);
        ResolveRelicAt(_player);
        TryThrowLockAt(_player);

        if (_config.MagneticKeys)
        {
            CollectAdjacentKeys();
        }

        TryOpenEcho();

        // The sleeper wakes on proximity, so the check belongs to the step, not to the hunt.
        WakeSleepers();

        if (_lantern is { } lantern && _player == lantern)
        {
            ClearLantern();
        }

        if (caughtBy is not null)
        {
            TakeHit(caughtBy);
            return true;
        }

        TryUseThreadGate();

        if (_player == _exit && IsExitUnlocked && _config.Rule != FloorRule.LongDoor)
        {
            _status = GameStatus.Won;
            Raise(GameEvent.FloorCleared);
        }

        return true;
    }

    /// <summary>
    /// Starts a veil: the player must stand still for half a second, then goes unseen for three.
    /// </summary>
    /// <returns><see langword="true"/> when the channel started.</returns>
    /// <remarks>
    /// The charge is spent when the veil completes, not when the channel starts, so a player who
    /// moves during the wind-up loses nothing but the moment. Moving during the veil breaks it.
    /// </remarks>
    public bool TryVeil()
    {
        if (_status != GameStatus.InProgress ||
            IsVeiled || IsVeilCharging || _powerupsRemaining.Veil <= 0)
        {
            return false;
        }

        _veilChannelLeft = VeilChannelSeconds;
        return true;
    }

    /// <summary>
    /// Slows the hunt to 40% for three seconds, then leaves it 10% faster for five.
    /// </summary>
    /// <returns><see langword="true"/> when the drag started.</returns>
    public bool TryDrag()
    {
        if (_status != GameStatus.InProgress ||
            IsDragActive || _powerupsRemaining.Drag <= 0)
        {
            return false;
        }

        _powerupsRemaining = _powerupsRemaining.Adjust(PowerupKind.Drag, -1);
        _dragSecondsLeft = _config.DragSeconds;
        _dragPenaltyLeft = 0;
        InvalidateEnemyRoute();
        Raise(GameEvent.Drag);
        return true;
    }

    /// <summary>
    /// Throws the lantern up to five cells ahead and lets the hunters follow it.
    /// </summary>
    /// <returns><see langword="true"/> when the lantern left the player's hand.</returns>
    /// <remarks>
    /// While it burns, <see cref="LightOrigin"/> is the lantern and the player's own cell is dark.
    /// Walking onto it, waiting it out, or a hunter reaching it ends the effect. The throw stops at
    /// the first wall and just short of a hunter, so a charge is never wasted on a lantern that is
    /// consumed immediately. A hunter standing next to the player blocks the throw entirely.
    /// </remarks>
    public bool TryThrowLantern()
    {
        if (_status != GameStatus.InProgress ||
            IsLanternActive || _powerupsRemaining.Lantern <= 0)
        {
            return false;
        }

        var (rowDelta, columnDelta) = _facing.Delta();
        var cell = _player;

        for (var distance = 0; distance < _config.LanternRange; distance++)
        {
            if (_maze.HasWall(cell.Row, cell.Column, _facing))
            {
                break;
            }

            var row = cell.Row + rowDelta;
            var column = cell.Column + columnDelta;

            if (row < 0 || row >= _maze.Rows || column < 0 || column >= _maze.Columns ||
                _maze.IsSolid(row, column))
            {
                break;
            }

            var next = _maze.GetCell(row, column);

            // A hunter in the way blocks the throw at the cell before it. Landing on the hunter
            // would consume the lantern instantly on a longer throw, which is not a tool the
            // player paid a charge for.
            if (HunterAt(next) is not null)
            {
                break;
            }

            cell = next;
        }

        if (cell == _player)
        {
            return false;
        }

        _powerupsRemaining = _powerupsRemaining.Adjust(PowerupKind.Lantern, -1);
        _lantern = cell;
        _lanternSecondsLeft = LanternSeconds;
        InvalidateEnemyRoute();
        RecomputeVisibility();
        Raise(GameEvent.LanternThrown);
        return true;
    }

    /// <summary>
    /// Shoves any adjacent hunter two cells back and stuns it.
    /// </summary>
    /// <returns><see langword="true"/> when a hunter was moved.</returns>
    /// <remarks>
    /// <para>
    /// The shove reads the player's four neighbours rather than only the cell they face. Requiring
    /// a turn first made the verb unusable in the moment it exists for: a hunter arrives from the
    /// side, and the player has to spend a step — often into the hunter — to face it.
    /// </para>
    /// <para>
    /// The hunter is pushed directly away from the player, whichever side it came from. The
    /// facing direction is preferred when two hunters are adjacent, so a deliberate shove still
    /// picks the one the player is looking at.
    /// </para>
    /// <para>
    /// The shove is loud: every other hunter is given its next step immediately. That is the price
    /// of the only melee answer in the kit, and it keeps a shove from being a free reset.
    /// </para>
    /// </remarks>
    public bool TryShove()
    {
        if (_status != GameStatus.InProgress ||
            _powerupsRemaining.Shove <= 0)
        {
            return false;
        }

        if (!TryFindAdjacentHunter(out var hunter, out var pushDirection))
        {
            return false;
        }

        var (rowDelta, columnDelta) = pushDirection.Delta();
        var target = hunter.Cell;

        _powerupsRemaining = _powerupsRemaining.Adjust(PowerupKind.Shove, -1);

        // Push until two cells are gained or the next cell is a wall, rock or another hunter.
        var landing = target;

        for (var pushed = 0; pushed < ShovePushCells; pushed++)
        {
            if (_maze.HasWall(landing.Row, landing.Column, pushDirection))
            {
                break;
            }

            var row = landing.Row + rowDelta;
            var column = landing.Column + columnDelta;

            if (row < 0 || row >= _maze.Rows || column < 0 || column >= _maze.Columns ||
                _maze.IsSolid(row, column))
            {
                break;
            }

            var next = _maze.GetCell(row, column);

            if (HunterAt(next) is { } occupant && occupant != hunter)
            {
                break;
            }

            landing = next;
        }

        hunter.From = hunter.Cell;
        hunter.Cell = landing;
        hunter.StepLeft = 0;
        hunter.StepTotal = 0;
        hunter.Elapsed = 0;
        hunter.StunSeconds = Math.Max(hunter.StunSeconds, ShoveStunSeconds);
        hunter.Route = null;
        hunter.NextStep = 0;

        foreach (var other in _hunters)
        {
            if (other != hunter && other.StunSeconds <= 0)
            {
                other.Elapsed = SecondsUntilNextStep(other);
            }
        }

        InvalidateEnemyRoute();
        RecomputeVisibility();
        Raise(GameEvent.Shoved);
        return true;
    }

    /// <summary>
    /// Finds a hunter standing next to the player and the direction that pushes it away.
    /// </summary>
    /// <param name="hunter">The hunter that will be shoved.</param>
    /// <param name="pushDirection">The direction from the player towards that hunter.</param>
    /// <returns><see langword="true"/> when a neighbouring hunter was found.</returns>
    /// <remarks>
    /// The faced direction wins a tie, so the verb still answers the player's intent when they did
    /// turn. The remaining directions are scanned in a fixed order so a shove is reproducible.
    /// </remarks>
    private bool TryFindAdjacentHunter(out Hunter hunter, out Direction pushDirection)
    {
        // The faced direction first: it is the only one the player expressed a preference for.
        if (TryHunterInDirection(_facing, out hunter))
        {
            pushDirection = _facing;
            return true;
        }

        foreach (var direction in NeighbourDirections)
        {
            if (direction == _facing || !TryHunterInDirection(direction, out hunter))
            {
                continue;
            }

            pushDirection = direction;
            return true;
        }

        hunter = null!;
        pushDirection = Direction.North;
        return false;
    }

    /// <summary>Returns whether a hunter stands one open step from the player.</summary>
    /// <param name="direction">The direction to look in.</param>
    /// <param name="hunter">The hunter there, when one was found.</param>
    /// <returns><see langword="true"/> when the cell holds a hunter.</returns>
    private bool TryHunterInDirection(Direction direction, out Hunter hunter)
    {
        hunter = null!;

        if (_maze.HasWall(_player.Row, _player.Column, direction))
        {
            return false;
        }

        var (rowDelta, columnDelta) = direction.Delta();
        var row = _player.Row + rowDelta;
        var column = _player.Column + columnDelta;

        if (row < 0 || row >= _maze.Rows || column < 0 || column >= _maze.Columns ||
            _maze.IsSolid(row, column))
        {
            return false;
        }

        if (HunterAt(_maze.GetCell(row, column)) is not { } found)
        {
            return false;
        }

        hunter = found;
        return true;
    }

    /// <summary>
    /// Ends a charged or active veil and puts the hunters back on the player's trail.
    /// </summary>
    /// <remarks>
    /// This is the noisy way for a veil to end — being caught — so it grants nothing: the veil
    /// drops and the hunters keep the cell they had, which is wherever they just caught you.
    /// </remarks>
    private void BreakVeil()
    {
        if (_veilChannelLeft <= 0 && _veilSecondsLeft <= 0)
        {
            return;
        }

        _veilChannelLeft = 0;
        _veilSecondsLeft = 0;

        InvalidateEnemyRoute();
        RecomputeVisibility();
    }

    /// <summary>Gives up a veil that is still being drawn, without spending its charge.</summary>
    /// <remarks>
    /// Walking during the wind-up is not a mistake the player should be charged for: the veil is
    /// a moment of standing still, and a moment that is interrupted simply does not happen.
    /// </remarks>
    private void CancelVeilChannel()
    {
        if (_veilChannelLeft > 0)
        {
            _veilChannelLeft = 0;
        }
    }

    /// <summary>Completes a veil once the channel has run out.</summary>
    private void CompleteVeil()
    {
        _veilChannelLeft = 0;

        if (_powerupsRemaining.Veil <= 0)
        {
            return;
        }

        _powerupsRemaining = _powerupsRemaining.Adjust(PowerupKind.Veil, -1);
        _veilSecondsLeft = _config.VeilDurationSeconds;

        // The hunters keep walking to the cell they last saw the player on; the veil is not a
        // teleport, it is a moment of being unobserved. Their memory is frozen where it is — it
        // is deliberately not refreshed to the cell the player is standing on, because that
        // would hand every hunter the one thing the veil is meant to take away.
        InvalidateEnemyRoute();
        RecomputeVisibility();
        Raise(GameEvent.Veiled);
    }

    /// <summary>Puts the lantern back in the player's hand and restores the light to them.</summary>
    private void ClearLantern()
    {
        if (_lantern is null)
        {
            return;
        }

        _lantern = null;
        _lanternSecondsLeft = 0;
        InvalidateEnemyRoute();
        RecomputeVisibility();
        Raise(GameEvent.LanternReturned);
    }
}
