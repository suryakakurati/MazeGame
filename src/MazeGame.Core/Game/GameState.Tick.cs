using System;
using System.Collections.Generic;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game;

/// <summary>
/// One frame: the tick that spends a buffered step, ages every timer, and gives the
/// hunt its next move — the only place time enters the rules.
/// </summary>
public sealed partial class GameState
{
    /// <summary>
    /// Advances the game clock by <paramref name="deltaSeconds"/> and lets the killer move
    /// when a step is due.
    /// </summary>
    /// <param name="deltaSeconds">
    /// Seconds since the previous call. Must be finite and non-negative.
    /// </param>
    /// <remarks>
    /// <para>
    /// At most one killer step happens per call, and at most one step's worth of time is
    /// banked. A long frame (a dragged window, a suspended laptop) therefore cannot teleport
    /// the killer across the maze.
    /// </para>
    /// <para>
    /// Entering a normal cell takes <see cref="GameConfig.EnemyStepSeconds"/>, and a frame is
    /// banked at most one step at a time. The floor is frozen while the Echo is open.
    /// After the game is over this method does nothing.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="deltaSeconds"/> is negative, NaN or infinite.
    /// </exception>
    public void Tick(double deltaSeconds)
    {
        if (!(deltaSeconds >= 0) || double.IsInfinity(deltaSeconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(deltaSeconds),
                deltaSeconds,
                "Elapsed time must be a finite, non-negative number of seconds.");
        }

        if (_status != GameStatus.InProgress || _echoOpen)
        {
            return;
        }

        if (IsInSafeRoom)
        {
            // The room pauses the world, not the player. Only their own clock runs, so walking
            // around inside works and a buffered press still resolves.
            AdvancePlayerClock(deltaSeconds);
        }
        else
        {
            // Conditions age in wall-clock time, so a long frame still counts fully against them.
            AdvanceTimers(deltaSeconds);
        }

        // A press that arrived during the last step is spent here, before the killer acts. It can
        // never chain: the buffered step starts its own cooldown, so one input is one step.
        ResolveBufferedStep();

        // That step may have won the floor or lost the last heart; either way the killer has no
        // business taking another step in the same frame.
        if (_status != GameStatus.InProgress)
        {
            return;
        }

        // The safe room's whole promise: nothing outside it moves while the player is inside. The
        // check is repeated because the step above may just have carried them in.
        if (IsInSafeRoom)
        {
            return;
        }

        AdvanceConditions(deltaSeconds);

        if (_status != GameStatus.InProgress)
        {
            return;
        }

        // Pack replaces the individual clocks with one: every hunter that is not stunned steps on
        // the same beat, so the group commits instead of arriving in a trickle.
        if (HasCondition(DescentCondition.Pack))
        {
            _packElapsed += deltaSeconds * HunterTimeScale;
            var interval = _config.EnemyStepSeconds;

            if (_packElapsed >= interval)
            {
                _packElapsed -= interval;

                foreach (var hunter in _hunters)
                {
                    if (hunter.Dormant || hunter.StunSeconds > 0)
                    {
                        hunter.Elapsed = 0;
                        continue;
                    }

                    AdvanceEnemy(hunter, interval);

                    if (_status != GameStatus.InProgress)
                    {
                        return;
                    }
                }
            }

            return;
        }

        // The Listener has no clock of its own: the player's steps are the only thing that winds
        // the hunt, so this loop is skipped entirely when that condition is in force.
        if (HasCondition(DescentCondition.Listener))
        {
            return;
        }

        // Every hunter keeps its own clock, so two of them with different step times interleave
        // instead of moving in lockstep. A stunned one neither moves nor banks progress towards
        // its next step: the stun has to be a real window, not a step that lands the instant the
        // player stops running.
        foreach (var hunter in _hunters)
        {
            if (hunter.Dormant || hunter.StunSeconds > 0)
            {
                hunter.Elapsed = 0;
                continue;
            }

            var interval = SecondsUntilNextStep(hunter);

            hunter.Elapsed = Math.Min(hunter.Elapsed + (deltaSeconds * HunterTimeScale), interval);
            if (hunter.Elapsed < interval)
            {
                continue;
            }

            hunter.Elapsed -= interval;
            AdvanceEnemy(hunter, interval);

            // A catch or a cleared floor stops the rest of the loop: the remaining hunters have no
            // business taking a step in the same frame.
            if (_status != GameStatus.InProgress)
            {
                return;
            }
        }
    }

    private void AdvanceTimers(double deltaSeconds)
    {
        AdvanceTide(deltaSeconds);

        if (_mapRevealSecondsLeft > 0)
        {
            _mapRevealSecondsLeft = Math.Max(0, _mapRevealSecondsLeft - deltaSeconds);

            if (_mapRevealSecondsLeft <= 0)
            {
                RecomputeVisibility();
            }
        }

        if (_bloomGlowSecondsLeft > 0)
        {
            _bloomGlowSecondsLeft = Math.Max(0, _bloomGlowSecondsLeft - deltaSeconds);

            if (_bloomGlowSecondsLeft <= 0)
            {
                RecomputeVisibility();
            }
        }

        if (_threadGateCooldown > 0)
        {
            _threadGateCooldown = Math.Max(0, _threadGateCooldown - deltaSeconds);
        }

        // The long door is a rule of standing still, so it is wound by the world clock. Winning
        // here ends the floor just as stepping onto the arch does on every other floor.
        if (_config.Rule == FloorRule.LongDoor)
        {
            AdvanceLongDoor(deltaSeconds);

            if (_status != GameStatus.InProgress)
            {
                return;
            }
        }

        if (_config.Rule == FloorRule.BurningLantern)
        {
            AdvanceLanternLoss(deltaSeconds);
        }

        if (_invulnerableSeconds > 0)
        {
            _invulnerableSeconds = Math.Max(0, _invulnerableSeconds - deltaSeconds);
        }

        foreach (var hunter in _hunters)
        {
            if (hunter.StunSeconds > 0)
            {
                hunter.StunSeconds = Math.Max(0, hunter.StunSeconds - deltaSeconds);
            }
        }

        if (_turnPenaltyLeft > 0)
        {
            _turnPenaltyLeft = Math.Max(0, _turnPenaltyLeft - deltaSeconds);
        }

        // The two slides finish in wall-clock time even when the game is otherwise paused for a
        // stun; they are presentation, not a rule window.
        var stepping = _playerStepLeft > 0;

        if (stepping)
        {
            _playerStepLeft = Math.Max(0, _playerStepLeft - deltaSeconds);
        }

        foreach (var hunter in _hunters)
        {
            if (hunter.StepLeft > 0)
            {
                hunter.StepLeft = Math.Max(0, hunter.StepLeft - deltaSeconds);
            }
        }

        if (_veilChannelLeft > 0)
        {
            _veilChannelLeft = Math.Max(0, _veilChannelLeft - deltaSeconds);

            if (_veilChannelLeft <= 0)
            {
                CompleteVeil();
            }
        }

        if (_veilSecondsLeft > 0)
        {
            _veilSecondsLeft = Math.Max(0, _veilSecondsLeft - deltaSeconds);

            if (_veilSecondsLeft <= 0)
            {
                // The veil runs out rather than breaking: the hunters resume watching from
                // wherever their frozen memory left them, and find the player only when they
                // actually see them again.
                _veilSecondsLeft = 0;
                RecomputeVisibility();
            }
        }

        if (_dragSecondsLeft > 0)
        {
            _dragSecondsLeft = Math.Max(0, _dragSecondsLeft - deltaSeconds);

            if (_dragSecondsLeft <= 0)
            {
                _dragPenaltyLeft = _config.DragPenaltySeconds;
                InvalidateEnemyRoute();
            }
        }
        else if (_dragPenaltyLeft > 0)
        {
            _dragPenaltyLeft = Math.Max(0, _dragPenaltyLeft - deltaSeconds);
        }

        if (_lantern is not null)
        {
            _lanternSecondsLeft = Math.Max(0, _lanternSecondsLeft - deltaSeconds);

            if (_lanternSecondsLeft <= 0)
            {
                ClearLantern();
            }
        }

        UpdateSprint(deltaSeconds, stepping);
    }
}
