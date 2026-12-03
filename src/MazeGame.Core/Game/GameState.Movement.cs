using System;
using System.Collections.Generic;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game;

/// <summary>
/// Walking: the buffer of one press, the step clock the renderers read for the
/// walk cycle, the straight-step momentum rule, and the sprint bar.
/// </summary>
public sealed partial class GameState
{
    /// <summary>Gets a value indicating whether a step's cooldown is still running.</summary>
    public bool IsPlayerStepping => _playerStepLeft > 0;

    /// <summary>
    /// Gets how long the player's last step took, in seconds; zero before the first step.
    /// </summary>
    /// <remarks>
    /// This is the cadence the input layer should repeat a held direction at. It is the step that
    /// actually happened, after sprint, momentum and any turn penalty, so holding walks exactly as
    /// fast as the floor allows instead of at a rate the input invents.
    /// </remarks>
    public double LastPlayerStepSeconds => _playerStepTotal;

    /// <summary>Gets the cell the player stepped from.</summary>
    /// <remarks>
    /// The rule-side position is <see cref="Player"/>, which changes at the start of a step, so
    /// the rules only ever see whole tiles and one press is still one tile. The window draws the
    /// explorer gliding from this cell to <see cref="Player"/> over the step, using
    /// <see cref="PlayerStepFraction"/>, so the walk reads as continuous motion. These two members
    /// also drive the walk cycle and the tests that measure the cadence.
    /// </remarks>
    public Cell PreviousPlayer => _playerFrom;

    /// <summary>Gets how far through its step the player is, from 0 to 1.</summary>
    /// <remarks>1 means "standing still on a cell". This is the step's clock, not a position: the
    /// window uses it to glide the drawn explorer between the two cells and to pick a walk
    /// frame, while the rules keep the player on <see cref="Player"/>.</remarks>
    public double PlayerStepFraction => StepFraction(_playerStepLeft, _playerStepTotal);

    /// <summary>Gets a value indicating whether the player is sprinting right now.</summary>
    /// <remarks>
    /// Sprinting needs a request from the input, stamina left, a timed game (an instant-step floor
    /// cannot sprint), and a live, un-aimed run.
    /// </remarks>
    public bool IsSprinting =>
        _sprintRequested &&
        !_sprintExhausted &&
        _sprintStaminaLeft > 0 &&
        _config.PlayerStepSeconds > 0 &&
        _config.SprintStaminaSeconds > 0 &&
        _status == GameStatus.InProgress;

    /// <summary>Gets the fraction of the stamina bar that is left, from 0 to 1.</summary>
    /// <remarks>One when sprinting is disabled for the floor, so a HUD can hide the bar.</remarks>
    public double SprintStaminaFraction =>
        _config.SprintStaminaSeconds <= 0
            ? 1.0
            : Math.Clamp(_sprintStaminaLeft / _config.SprintStaminaSeconds, 0, 1);

    /// <summary>
    /// Asks for sprinting to be on or off. The input calls this every frame while Shift is held.
    /// </summary>
    /// <param name="sprinting">Whether the player is holding sprint.</param>
    /// <remarks>
    /// This is a request, not a command: <see cref="IsSprinting"/> decides whether it is granted, so
    /// stamina, aiming and an instant-step floor cannot be bypassed by the input layer.
    /// </remarks>
    public void SetSprinting(bool sprinting) => _sprintRequested = sprinting;

    /// <summary>
    /// Gets a value indicating whether any hunter currently knows the player's exact cell.
    /// </summary>
    /// <remarks>
    /// A hunter only knows where the player is inside the aura; outside it, it runs to the cell
    /// it last saw them on and then searches. The property is the rule the route uses, exposed so
    /// a HUD or a test can read it without guessing from movement.
    /// </remarks>
    public bool IsPlayerSensed
    {
        get
        {
            foreach (var hunter in _hunters)
            {
                if (hunter.KnownPlayer is { } known && SameCell(known, _player))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Tries to move the player one cell in <paramref name="direction"/>.
    /// </summary>
    /// <param name="direction">The direction to step in.</param>
    /// <returns>
    /// <see langword="true"/> when the player moved (even if that ended the game);
    /// <see langword="false"/> when a wall blocked the step or the game is already over.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Walls are the only thing that can block the player: the outer boundary is walled by
    /// construction, so there is no way to walk out of the maze. The player is not slowed by
    /// their own barriers — barriers exist to delay the killer.
    /// </para>
    /// <para>
    /// A step onto the exit wins only when every key is collected; while locked the exit is
    /// an ordinary cell, which is what keeps a corridor from being blocked by it.
    /// Stepping onto the killer loses.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="direction"/> is not one of the four directions.
    /// </exception>
    public bool TryMove(Direction direction)
    {
        // While aiming, the directional keys move the cursor, not the player, and the game
        // clock is frozen, so a move here would be ambiguous. While the Echo is speaking the same
        // is true: the player is reading, not walking.
        if (_status != GameStatus.InProgress || _echoOpen)
        {
            return false;
        }

        // Facing is a rule because Blink and Shove read it: a press toward a wall must turn the
        // player even though the step itself is refused.
        _facing = direction;

        // Timed steps: while the last step is still cooling down, this press is remembered for the
        // end of it instead of being queued. One input only, so mashing cannot outrun the cadence,
        // and a hold reads as continuous walking.
        if (_playerStepLeft > 0)
        {
            _bufferedDirection = direction;
            return false;
        }

        return Step(direction);
    }

    /// <summary>
    /// Performs one step: the whole of the movement rule, unchanged, plus the cooldown that gates
    /// the next one.
    /// </summary>
    /// <param name="direction">The direction to step in.</param>
    /// <returns><see langword="true"/> when the player moved, even if that ended the game.</returns>
    private bool Step(Direction direction)
    {
        _facing = direction;

        // HasWall validates the position and the direction, and an outer wall always reports
        // true, so a step out of the maze is rejected here rather than indexing off the grid.
        if (_maze.HasWall(_player.Row, _player.Column, direction))
        {
            return false;
        }

        // A step gives the player away while the veil is still being drawn — you cannot walk
        // and hold still at once. Once it is complete the player is unseen, and walking is
        // exactly what the veil is for, so the veil survives the step and runs out its clock.
        CancelVeilChannel();

        var sprinting = IsSprinting;
        var (rowDelta, columnDelta) = direction.Delta();
        var destination = _maze.GetCell(_player.Row + rowDelta, _player.Column + columnDelta);

        // Walking into the killer is a mistake, not a free pass. During the post-catch window the
        // creature cannot be shoved through, so the step is simply refused rather than dealing
        // a second hit for the same mistake.
        var caughtBy = HunterAt(destination);
        if (caughtBy is not null && _invulnerableSeconds > 0)
        {
            return false;
        }

        _playerFrom = _player;
        _player = destination;
        ResetExitHoldIfMoved();

        // The step is accepted now, so the next one waits. A zero step time leaves the cooldown at
        // zero, which is exactly the instant movement the rule tests were written against.
        TrackMomentum(direction);
        _playerStepLeft = NextPlayerStepSeconds();
        _playerStepTotal = _playerStepLeft;

        // The killer was chasing the old destination; its cached route is now stale.
        InvalidateEnemyRoute();

        // What the player can see is anchored to their cell, so it moves with them.
        RecomputeVisibility();
        SyncSafeRoom();

        // Collecting is idempotent: stepping on an already collected key cell changes nothing,
        // which is also why the pickup event is raised from the removal rather than the cell.
        Raise(GameEvent.Step);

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

        // Walking onto the lantern picks it back up; it is the only way to end the effect early.
        if (_lantern is { } lantern && _player == lantern)
        {
            ClearLantern();
        }

        var caught = caughtBy is not null;

        if (caught)
        {
            TakeHit(caughtBy!);

            if (_status != GameStatus.InProgress)
            {
                return true;
            }
        }

        // A thread gate is a shortcut, so it fires after the catch: stepping onto a hunter is still
        // a catch, never a free ride away from one.
        TryUseThreadGate();

        if (_player == _exit && IsExitUnlocked)
        {
            // The long door is not a touch: the hold is wound by AdvanceTimers while the player
            // stands on the arch, so this returns without winning.
            if (_config.Rule == FloorRule.LongDoor)
            {
                return true;
            }

            _status = GameStatus.Won;
            Raise(GameEvent.FloorCleared);
            return true;
        }

        // A catch already cost a heart and reset the chase. The Listener must not also read this
        // as an ordinary step and give every hunter a free one for it.
        if (caught)
        {
            return true;
        }

        // The Listener turns the hunt into a turn-based exchange: every player step is the only
        // thing that winds the hunters forward. Sprinting is loud enough to be worth two.
        //
        // Walking inside the safe room is exempt. The room's promise is that nothing outside it
        // moves while the player is in it, and a turn-based hunt that ticks on room steps broke
        // exactly that promise while looking like the room was safe.
        if (HasCondition(DescentCondition.Listener) && !IsInSafeRoom)
        {
            CreditListenerStep(sprinting);
        }

        return true;
    }

    /// <summary>
    /// Spends a buffered direction once the last step's cooldown has run out.
    /// </summary>
    /// <remarks>
    /// The buffer is cleared whether or not the step is legal: a press aimed at a wall should not
    /// sit there and fire later when the player happens to face an opening.
    /// </remarks>
    private void ResolveBufferedStep()
    {
        if (_playerStepLeft > 0 || _bufferedDirection is not { } direction)
        {
            return;
        }

        _bufferedDirection = null;
        Step(direction);
    }

    /// <summary>
    /// Returns how long the next player step must wait: the floor's step time, shortened by sprint
    /// when it is granted.
    /// </summary>
    private double NextPlayerStepSeconds()
    {
        if (_config.PlayerStepSeconds <= 0)
        {
            return 0;
        }

        var step = _config.PlayerStepSeconds;

        if (_config.MomentumMaxBonus > 0 && _config.MomentumRampPerStep > 0)
        {
            var bonus = Math.Min(_config.MomentumMaxBonus, _straightSteps * _config.MomentumRampPerStep);
            step /= 1.0 + bonus;

            if (_turnPenaltyLeft > 0)
            {
                step *= 1.0 + _config.TurnPenaltyScale;
            }
        }

        return IsSprinting ? step / Math.Max(1.0, _config.SprintMultiplier) : step;
    }

    /// <summary>
    /// Updates the straight-line run counter and starts the turn penalty when the player turns.
    /// </summary>
    /// <param name="direction">The direction of the step that was just accepted.</param>
    /// <remarks>
    /// This is a rule about cadence only: the cell has already changed by the time it runs, and
    /// with momentum switched off (the default) it does nothing at all.
    /// </remarks>
    private void TrackMomentum(Direction direction)
    {
        if (_config.MomentumMaxBonus <= 0 || _config.MomentumRampPerStep <= 0)
        {
            return;
        }

        if (_lastStepDirection == direction)
        {
            _straightSteps++;
        }
        else
        {
            // The step that starts a new line is the turn, so it is the one that pays.
            _straightSteps = 0;

            if (_lastStepDirection is not null)
            {
                _turnPenaltyLeft = _config.TurnPenaltySeconds;
            }
        }

        _lastStepDirection = direction;
    }

    /// <summary>
    /// Maps a step's remaining time to how far through it the figure is, from 0 to 1.
    /// </summary>
    /// <param name="left">Seconds left in the step.</param>
    /// <param name="total">The step's full length.</param>
    /// <returns>1 when no step is running, so "standing still" needs no special case.</returns>
    private static double StepFraction(double left, double total) =>
        total <= 0 ? 1.0 : Math.Clamp(1.0 - (left / total), 0, 1);

    /// <summary>
    /// Ages the player's own clocks by <paramref name="deltaSeconds"/> and nothing else.
    /// </summary>
    /// <remarks>
    /// This is what still ticks inside a safe room, where the world is frozen but the player is
    /// not: the step cooldown has to run or they could not walk around, and the sprint bar may
    /// refill because standing still is exactly what recovery is.
    /// </remarks>
    private void AdvancePlayerClock(double deltaSeconds)
    {
        if (_turnPenaltyLeft > 0)
        {
            _turnPenaltyLeft = Math.Max(0, _turnPenaltyLeft - deltaSeconds);
        }

        if (_playerStepLeft > 0)
        {
            _playerStepLeft = Math.Max(0, _playerStepLeft - deltaSeconds);
        }

        UpdateSprint(deltaSeconds, stepping: false);
    }

    /// <summary>
    /// Drains or refills the stamina bar for <paramref name="deltaSeconds"/>, and re-enables
    /// sprinting once the bar is back above the recovery threshold.
    /// </summary>
    /// <param name="deltaSeconds">The frame's length.</param>
    /// <param name="stepping">Whether a player step was running at the start of the frame.</param>
    /// <remarks>
    /// <para>
    /// The bar only drains <b>while a step is running</b>. Holding Shift on the spot is a player
    /// getting ready, not a sprint, and charging for it would empty the bar before they set off.
    /// Reading the flag from the start of the frame keeps the last sliver of a step honest: the
    /// frame that finishes a step still pays for it.
    /// </para>
    /// <para>
    /// Running dry has to cost something, or sprint would be free: an empty bar needs a quarter
    /// refill before it can be spent again.
    /// </para>
    /// </remarks>
    private void UpdateSprint(double deltaSeconds, bool stepping)
    {
        var capacity = _config.SprintStaminaSeconds;

        if (capacity <= 0)
        {
            _sprintStaminaLeft = 0;
            _sprintExhausted = false;
            return;
        }

        if (IsSprinting && stepping)
        {
            _sprintStaminaLeft = Math.Max(0, _sprintStaminaLeft - deltaSeconds);

            if (_sprintStaminaLeft <= 0)
            {
                _sprintExhausted = true;
            }

            return;
        }

        if (IsSprinting)
        {
            // Standing still with Shift held: nothing spent, nothing regained.
            return;
        }

        var recoveryRate = capacity / Math.Max(0.0001, _config.SprintRecoverySeconds);
        _sprintStaminaLeft = Math.Min(capacity, _sprintStaminaLeft + (deltaSeconds * recoveryRate));

        if (_sprintExhausted && _sprintStaminaLeft >= capacity * SprintRecoveryThreshold)
        {
            _sprintExhausted = false;
        }
    }
}
