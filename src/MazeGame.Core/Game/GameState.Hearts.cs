using System;
using System.Collections.Generic;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game;

/// <summary>
/// Hearts: what a catch costs, where the killer is thrown afterwards, the grace window
/// that follows it, and the one catch that ends the run.
/// </summary>
public sealed partial class GameState
{
    /// <summary>
    /// Spends one heart on the run's behalf, refusing to take the last one.
    /// </summary>
    /// <returns><see langword="true"/> when a heart was spent.</returns>
    /// <remarks>
    /// Internal because only <see cref="Campaign"/> prices anything in hearts: a safe room may never
    /// be the thing that kills the player, so the last heart is not a currency.
    /// </remarks>
    internal bool TrySpendHeart() => TrySpendHearts(1);

    /// <summary>
    /// Spends <paramref name="count"/> hearts on the run's behalf, refusing to take the last one.
    /// </summary>
    /// <param name="count">How many hearts the choice costs. Must be at least one.</param>
    /// <returns><see langword="true"/> when every heart was spent.</returns>
    /// <remarks>
    /// The whole price is refused when the run cannot cover it: a reroll that spent two of three
    /// hearts and then failed would be a charge for nothing.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="count"/> is
    /// zero or negative.</exception>
    internal bool TrySpendHearts(int count)
    {
        if (count < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "A price is at least one heart.");
        }

        if (_hearts - count < 1)
        {
            return false;
        }

        _hearts -= count;
        return true;
    }

    /// <summary>
    /// Adds <paramref name="count"/> hearts. There is no ceiling: a run keeps every heart it
    /// earns, so a long descent can be carrying ten by the Vault.
    /// </summary>
    /// <param name="count">How many hearts to add. Zero and negatives change nothing.</param>
    /// <returns>Always zero, because nothing is ever refused. Kept so callers that recorded the
    /// refused total keep compiling and keep reading correctly.</returns>
    internal int AddHearts(int count)
    {
        if (count <= 0)
        {
            return 0;
        }

        _hearts += count;
        return 0;
    }

    /// <summary>
    /// Gets a value indicating whether the player is still inside the post-catch grace window.
    /// </summary>
    /// <remarks>
    /// While this is true another catch cannot happen, and the killer waits at the player's cell
    /// instead of moving onto it. It exists so one mistake costs exactly one heart.
    /// </remarks>
    public bool IsInvulnerable => _invulnerableSeconds > 0;

    /// <summary>
    /// Gets how many seconds of post-catch invulnerability remain, or 0 when there is none.
    /// </summary>
    public double InvulnerabilitySecondsRemaining => _invulnerableSeconds;

    /// <summary>
    /// Gets a value indicating whether every hunter is still stunned by the last catch.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A stunned hunter neither moves nor builds up its next step, so the stun is a genuine
    /// window in which the player can put distance between the two of them. A catch stuns all of
    /// them for that reason: a reprieve that leaves one hunter walking is not a reprieve.
    /// </para>
    /// <para>
    /// With more than one hunter the quiet reads as false the moment any of them recovers, which
    /// is exactly what the music should say.
    /// </para>
    /// </remarks>
    public bool IsEnemyStunned
    {
        get
        {
            foreach (var hunter in _hunters)
            {
                if (hunter.StunSeconds <= 0)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Gets how many seconds of the longest post-catch stun remain, or 0 when every hunter is
    /// awake.
    /// </summary>
    public double EnemyStunSecondsRemaining
    {
        get
        {
            var longest = 0.0;

            foreach (var hunter in _hunters)
            {
                longest = Math.Max(longest, hunter.StunSeconds);
            }

            return longest;
        }
    }

    /// <summary>
    /// Spends one heart on a catch and resets the chase, or ends the run when that was the last
    /// heart.
    /// </summary>
    /// <param name="culprit">The hunter that reached the player.</param>
    /// <remarks>
    /// The player keeps their cell and everything they have collected; only the culprit is thrown.
    /// That is what makes a mistake cost tempo instead of progress, which is the whole point of
    /// hearts in a 20-floor run. The invulnerability guard belongs here as well as at the two
    /// call sites, so a future third way to be caught cannot deal two hearts at once. Every hunter
    /// is stunned, not just the one that fed: a reprieve that leaves a second monster walking is
    /// not a reprieve, and the deep floors would otherwise be unwinnable after one mistake.
    /// </remarks>
    private void TakeHit(Hunter culprit)
    {
        ArgumentNullException.ThrowIfNull(culprit);

        if (_invulnerableSeconds > 0)
        {
            return;
        }

        // A catch wakes every sleeper on the floor, and it breaks the arch's hold: the long door
        // has to be a continuous stand, not five seconds accumulated across mistakes.
        WakeAllSleepers();
        _exitHoldSeconds = 0;

        // Featherfall spends a whole miss: no heart, but the hunter is still thrown back and the
        // grace window still starts, so the catch is survived rather than ignored.
        if (_config.FirstCatchFree && !_freeCatchUsed)
        {
            _freeCatchUsed = true;
            Raise(GameEvent.Graced);
        }
        else
        {
            _hearts -= _config.CatchCost;

            // Damage wakes the flowers: a card makes every bloom within its reach glow for a
            // moment, so a mistake still tells the player where the nearest one is.
            StartBloomGlow();

            // Bloom turns the fatal catch into a heart, once per floor. The chase still resets
            // below, so it is a fresh attempt rather than a reprieve in place.
            if (_hearts <= 0 && _config.ReviveOnce && !_reviveUsed)
            {
                _reviveUsed = true;
                _hearts = 1;
                Raise(GameEvent.Revived);
            }
            else if (_hearts <= 0)
            {
                _hearts = 0;
                _status = GameStatus.Caught;
                Raise(GameEvent.HeartLostLast);
                Raise(GameEvent.RunLost);
                return;
            }
            else
            {
                Raise(GameEvent.HeartLost);
            }
        }

        // Being caught is the opposite of being unseen. Clear the veil before the throw so the
        // reprieve cannot be spent while the player is already invisible.
        BreakVeil();

        // The search skips the other hunters: a throw has to be a throw, not a stack of two
        // monsters on one cell.
        var landing = ChooseRespawnCell(culprit);
        culprit.From = landing;
        culprit.Cell = landing;
        culprit.StepLeft = 0;
        culprit.StepTotal = 0;

        _invulnerableSeconds = _config.InvulnerabilitySeconds;

        foreach (var hunter in _hunters)
        {
            hunter.StunSeconds = Math.Max(hunter.StunSeconds, _config.RespawnStunSeconds);
            hunter.Elapsed = 0;
        }

        InvalidateEnemyRoute();
        RecomputeVisibility();
    }

    /// <summary>
    /// Picks the cell the killer is thrown to after a catch: the furthest reachable cell, with
    /// dead ends and non-objective cells preferred.
    /// </summary>
    /// <remarks>
    /// Reachability is measured through the maze, so "far" means far to walk rather than far on
    /// screen. Avoiding keys, the exit, the wisp and existing barriers keeps a respawn from
    /// parking the killer on something the player still needs; the second pass drops that
    /// preference so an extremely small or cluttered floor still produces a legal cell.
    /// </remarks>
    private Cell ChooseRespawnCell(Hunter culprit)
    {
        var reachable = DistancesFrom(_maze, _player, _maze.CellCount);

        var landing = FindFurthest(reachable, avoidObjectives: true, culprit)
            ?? FindFurthest(reachable, avoidObjectives: false, culprit);

        if (landing is not null)
        {
            return landing.Value;
        }

        // A disconnected hand-built floor can leave every reachable cell occupied. Any ordinary
        // floor cell is better than the player's own: a hunter parked there has a one-cell route
        // and would never strike again, silently ending the chase for the rest of the floor.
        for (var row = 0; row < _maze.Rows; row++)
        {
            for (var column = 0; column < _maze.Columns; column++)
            {
                if (_maze.IsSolid(row, column))
                {
                    continue;
                }

                var cell = _maze.GetCell(row, column);

                if (cell != _player && !IsLandmarkCell(cell) && HunterAt(cell) is null)
                {
                    return cell;
                }
            }
        }

        return culprit.Cell;
    }

    /// <summary>
    /// Returns the best respawn candidate among <paramref name="distances"/>, ranking by walking
    /// distance, then dead end, then row-major order for reproducibility.
    /// </summary>
    /// <param name="distances">Reachable cells mapped to their walking distance from the player.</param>
    /// <param name="avoidObjectives">
    /// When true, keys, the exit, the wisp and barriers are skipped.
    /// </param>
    /// <param name="culprit">The hunter being thrown; every other hunter's cell is skipped.</param>
    private Cell? FindFurthest(Dictionary<Cell, int> distances, bool avoidObjectives, Hunter culprit)
    {
        Cell? best = null;
        var bestDistance = -1;
        var bestIsDeadEnd = false;

        foreach (var (cell, distance) in distances)
        {
            if (cell == _player ||
                IsLandmarkCell(cell) ||
                (avoidObjectives && IsObjectiveCell(cell)) ||
                (HunterAt(cell) is { } occupant && occupant != culprit))
            {
                continue;
            }

            var isDeadEnd = cell.WallCount == 3;
            var better =
                best is null ||
                distance > bestDistance ||
                (distance == bestDistance && isDeadEnd && !bestIsDeadEnd) ||
                (distance == bestDistance && isDeadEnd == bestIsDeadEnd && Precedes(cell, best.Value));

            if (!better)
            {
                continue;
            }

            best = cell;
            bestDistance = distance;
            bestIsDeadEnd = isDeadEnd;
        }

        return best;
    }

    /// <summary>
    /// Returns whether <paramref name="cell"/> is something the player still needs or has
    /// deliberately placed, and so a poor place to drop the killer.
    /// </summary>
    private bool IsObjectiveCell(Cell cell) =>
        _keys.Contains(cell) || cell == _exit || IsLandmarkCell(cell);

    /// <summary>Row-major ordering, used only to break respawn ties reproducibly.</summary>
    private static bool Precedes(Cell left, Cell right) =>
        left.Row < right.Row || (left.Row == right.Row && left.Column < right.Column);
}
