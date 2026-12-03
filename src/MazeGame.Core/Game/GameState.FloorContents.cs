using System;
using System.Collections.Generic;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game;

/// <summary>
/// The floor's contents: its blooms, its arch, the altar and the relic on it, the
/// curiosity, the Echo, and the safe room behind a door in the rock.
/// </summary>
public sealed partial class GameState
{
    /// <summary>
    /// Gets this floor's secret room, or <see langword="null"/> when the floor rolled none.
    /// </summary>
    public SecretRoom? SafeRoom => _safeRoom;

    /// <summary>
    /// Gets the nine cells of the safe room, or nothing when the floor has none.
    /// </summary>
    public IReadOnlyList<Cell> SafeRoomCells => _safeRoom?.Cells ?? Array.Empty<Cell>();

    /// <summary>
    /// Gets a value indicating whether the player is standing inside the safe room.
    /// </summary>
    /// <remarks>
    /// While this is true the world is paused: hunters, seals, wisps, traps and descent conditions
    /// all hold still, and only the player's own step clock keeps running so they can walk around.
    /// The door cell outside the room is ordinary floor and does not pause anything.
    /// </remarks>
    public bool IsInSafeRoom => _safeRoom is not null && _safeRoom.Contains(_player);

    /// <summary>
    /// Gets a value indicating whether the safe room's entrance is lit for the player right now.
    /// </summary>
    /// <remarks>
    /// The entrance is revealed within <see cref="SafeRoomClueDistance"/> steps, even on a floor
    /// with no torch, so a door in the rock is a find rather than a guess. A renderer uses this to
    /// draw the threshold; the rule itself only decides that the door is visible.
    /// </remarks>
    public bool IsSafeRoomDoorInSight =>
        _safeRoom is { } room && _visible.Contains(room.Door);

    /// <summary>
    /// Gets the cell the floor's Echo stands on, or <see langword="null"/> when the floor has
    /// none.
    /// </summary>
    /// <remarks>
    /// The Echo stays on its cell after it has been heard: it is a fossil in the roots, and the
    /// walk back past it is part of the floor. <see cref="IsEchoRead"/> says whether it still has
    /// anything to say.
    /// </remarks>
    public Cell? EchoCell => _echo;

    /// <summary>Gets a value indicating whether the Echo has already been heard.</summary>
    public bool IsEchoRead => _echoRead;

    /// <summary>Gets a value indicating whether the Echo's card is open and the hunt is paused.</summary>
    public bool IsEchoOpen => _echoOpen;

    /// <summary>
    /// Gets the lines the Echo speaks on this floor: two of the gardener's voice and the line that
    /// teaches the floor's rule. Empty on a floor with no Echo.
    /// </summary>
    public IReadOnlyList<string> EchoLines => _echoLines;

    /// <summary>
    /// Closes the Echo's card and gives the floor back to the hunt.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when a card was open; <see langword="false"/> when nothing was being
    /// read.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The Echo is spent here, not when it was opened: a player who quits mid-page and comes back
    /// loses nothing, because there is nothing to come back to. Nothing else on the floor can be
    /// heard twice.
    /// </para>
    /// <para>
    /// Hearing it restores one heart, which is what makes the detour worth taking: the gardener's
    /// voice is warm, and the run is otherwise a slow subtraction. The heart is granted on this
    /// press rather than on the step that opened the card, so the card can say what it will do
    /// before it does it and a player who walks away gains nothing.
    /// </para>
    /// </remarks>
    public bool CloseEcho()
    {
        if (!_echoOpen)
        {
            return false;
        }

        _echoOpen = false;
        _echoRead = true;
        _hearts++;
        RecomputeVisibility();
        Raise(GameEvent.EchoClosed);
        return true;
    }

    /// <summary>Gets the cell of the floor's curiosity, or <see langword="null"/> when it has none.</summary>
    /// <remarks>
    /// The cell is reported even after the find has been spent, so a renderer can keep showing
    /// what the player found; <see cref="IsCuriositySpent"/> says whether it still pays.
    /// </remarks>
    public Cell? CuriosityCell => _curiosity;

    /// <summary>Gets the kind of curiosity this floor holds.</summary>
    public CuriosityKind Curiosity => _curiosityKind;

    /// <summary>Gets a value indicating whether the curiosity has already been taken.</summary>
    public bool IsCuriositySpent => _curiositySpent;

    /// <summary>
    /// Gets the cell of the floor's altar, or <see langword="null"/> when the floor has none.
    /// </summary>
    /// <remarks>
    /// The relic is stocked by the campaign, never rolled by the floor: a test floor with no
    /// <see cref="GameConfig.Relic"/> has no altar at all. The cell is reported after the relic is
    /// taken as well, so a renderer can show the emptied plinth.
    /// </remarks>
    public Cell? RelicCell => _relic;

    /// <summary>Gets the relic waiting on this floor's altar, or null when there is none.</summary>
    public RelicKind? Relic => _relicKind;

    /// <summary>Gets a value indicating whether the relic has already been taken.</summary>
    public bool IsRelicTaken => _relicTaken;

    /// <summary>Gets the blooms the curiosity paid, which count for the garden and never for the arch.</summary>
    public int BonusBlooms => _bonusBlooms;

    /// <summary>Gets the steps of extra sight a shrine has granted on this floor.</summary>
    public int VisionBonus => _visionBonus;

    /// <summary>
    /// Gets a value indicating whether the blooms are still glowing from the last catch.
    /// </summary>
    /// <remarks>
    /// The glow is granted by a card and lasts <see cref="GameConfig.BloomGlowSeconds"/>; while it
    /// holds, every bloom on the floor is visible on its own tile (plus
    /// <see cref="GameConfig.BloomGlowReach"/> minus one steps around it), so the renderer only has
    /// to brighten flowers the rules have already revealed.
    /// </remarks>
    public bool IsBloomGlowActive => _bloomGlowSecondsLeft > 0;

    /// <summary>Gets how long the blooms will keep glowing, in seconds.</summary>
    public double BloomGlowSecondsRemaining => _bloomGlowSecondsLeft;

    /// <summary>
    /// Opens the Echo if the player has just stepped onto it and it has not been heard yet.
    /// </summary>
    /// <remarks>
    /// The Echo is walked onto, not aimed at: the powerup kit taught that anything requiring the
    /// player to place an object and hope goes unused, and an interaction behind a keypress is one
    /// half the players never find. Opening it freezes the whole floor, hunters included, because
    /// a paragraph read over a closing hunter is a death the player did not choose.
    /// </remarks>
    private void TryOpenEcho()
    {
        if (_echoRead || _echo is not { } echo || !SameCell(_player, echo))
        {
            return;
        }

        _echoOpen = true;

        // The card freezes the whole floor, including the step clock. The player is standing on
        // the cell rather than mid-stride hidden behind a card, so the step is finished here
        // instead of being left half-wound to surprise them when they let go.
        _playerStepLeft = 0;
        _bufferedDirection = null;

        RecomputeVisibility();
        Raise(GameEvent.EchoFound);
    }

    /// <summary>Collects the key on <paramref name="cell"/>, if there is one.</summary>
    /// <param name="cell">The cell just entered.</param>
    /// <remarks>
    /// The pickup is the one place that pays a card's per-key bonuses, so a magnetic key and a key
    /// under the player's feet behave identically: blink credit, then Drift's exit move.
    /// </remarks>
    private void CollectKeyAt(Cell cell)
    {
        if (!_keys.Remove(cell))
        {
            return;
        }

        Raise(GameEvent.KeyPicked);

        // The burning lantern: the objective is also the light, so every bloom restores the torch.
        if (_config.Rule == FloorRule.BurningLantern)
        {
            _lanternLoss = 0;
            _lanternLossElapsed = 0;
            RecomputeVisibility();
        }

        // A bloom taken is loud: the whole floor's sleeper hears it.
        WakeAllSleepers();

        if (_config.BlinkRefundPerKey > 0)
        {
            _powerupsRemaining = _powerupsRemaining.Adjust(PowerupKind.Blink, _config.BlinkRefundPerKey);
        }

        // Drift moves the last leg of the floor as the hunt tightens. It happens after the pickup
        // so the key that opened the arch is the one that moves it.
        if (HasCondition(DescentCondition.Drift))
        {
            RelocateExit();
        }
    }

    /// <summary>
    /// Resolves the floor's curiosity if the player has just stepped onto it and can pay.
    /// </summary>
    /// <param name="cell">The cell the player just entered.</param>
    /// <remarks>
    /// A bell and a shrine are free, so touching them always spends them. A reliquary costs a
    /// heart, so a player down to their last one can walk over it as often as they like: it stays
    /// sealed rather than becoming a losing move the floor makes for them.
    /// </remarks>
    private void ResolveCuriosityAt(Cell cell)
    {
        if (_curiosity is not { } site || _curiositySpent || !SameCell(cell, site))
        {
            return;
        }

        switch (_curiosityKind)
        {
            case CuriosityKind.Bell:
                _curiositySpent = true;
                _hearts++;
                WakeAllSleepers();
                InvalidateEnemyRoute();
                break;

            case CuriosityKind.Reliquary:
                if (_hearts <= 1)
                {
                    return;
                }

                _curiositySpent = true;
                _hearts--;
                _bonusBlooms += 2;
                _powerupsRemaining = _powerupsRemaining.Adjust(
                    CuriosityCatalog.BonusPowerup(_config.Seed ?? _config.FloorNumber, _config.FloorNumber),
                    1);
                WakeAllSleepers();
                break;

            case CuriosityKind.Shrine:
                _curiositySpent = true;
                _visionBonus++;
                _bonusBlooms++;
                RecomputeVisibility();
                break;
        }

        Raise(GameEvent.CuriosityFound);
    }

    /// <summary>
    /// Takes the floor's relic if the player has just stepped onto the altar.
    /// </summary>
    /// <param name="cell">The cell the player just entered.</param>
    /// <remarks>
    /// <para>
    /// The relic is free to take but not free to reach: the altar always stands off the shortest
    /// route. Touching it is loud — every sleeper wakes and the hunters lose their cached route,
    /// so the last leg back to the arch is played against a floor that knows where the player was.
    /// </para>
    /// <para>
    /// The effect is not applied here. The floor only reports that it was taken; the campaign
    /// folds the relic into the run's modifiers, which is what makes it last past this floor.
    /// </para>
    /// </remarks>
    private void ResolveRelicAt(Cell cell)
    {
        if (_relic is not { } site || _relicTaken || !SameCell(cell, site))
        {
            return;
        }

        _relicTaken = true;
        WakeAllSleepers();
        InvalidateEnemyRoute();
        Raise(GameEvent.RelicFound);
    }

    /// <summary>Throws the lock on <paramref name="cell"/>, if the floor has one there.</summary>
    /// <param name="cell">The cell the player just entered.</param>
    /// <remarks>
    /// A lock is thrown by arrival, like a bloom, so the Gilded Cage needs no new key: the player
    /// walks onto the three gilded cages and the arch opens. What the floor adds is the route, not
    /// an interaction.
    /// </remarks>
    private void TryThrowLockAt(Cell cell)
    {
        if (_config.Rule != FloorRule.ThreeLocks)
        {
            return;
        }

        foreach (var lockCell in _locks)
        {
            if (!SameCell(lockCell, cell) || !_locksThrown.Add(lockCell))
            {
                continue;
            }

            Raise(GameEvent.LockThrown);
            return;
        }
    }

    /// <summary>Collects any key touching the player's cell through an open passage.</summary>
    /// <remarks>
    /// Used by the magnetic-key card. Walls still block the pull, so the card is a reach of one
    /// step rather than a vacuum through rock, and a floor with no keys costs nothing.
    /// </remarks>
    private void CollectAdjacentKeys()
    {
        foreach (var direction in NeighbourDirections)
        {
            if (_maze.HasWall(_player.Row, _player.Column, direction))
            {
                continue;
            }

            var (rowDelta, columnDelta) = direction.Delta();
            var row = _player.Row + rowDelta;
            var column = _player.Column + columnDelta;

            if (row < 0 || row >= _maze.Rows || column < 0 || column >= _maze.Columns ||
                _maze.IsSolid(row, column))
            {
                continue;
            }

            CollectKeyAt(_maze.GetCell(row, column));
        }
    }

    /// <summary>
    /// Raises the entry and exit events exactly once when the player's cell changes sides of the
    /// safe room's doorway.
    /// </summary>
    private void SyncSafeRoom()
    {
        var inside = IsInSafeRoom;

        if (inside == _wasInSafeRoom)
        {
            return;
        }

        _wasInSafeRoom = inside;
        Raise(inside ? GameEvent.SecretRoomEntered : GameEvent.SecretRoomLeft);
    }

    /// <summary>
    /// Starts the card-granted bloom glow, if this floor has one.
    /// </summary>
    private void StartBloomGlow()
    {
        if (_config.BloomGlowReach <= 0 || !(_config.BloomGlowSeconds > 0))
        {
            return;
        }

        _bloomGlowSecondsLeft = _config.BloomGlowSeconds;
    }
}
