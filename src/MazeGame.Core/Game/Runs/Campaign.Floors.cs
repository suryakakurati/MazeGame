using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game.Runs;

/// <summary>
/// Carrying hearts between floors: the advance, the rewind, and building each floor with what the run holds.
/// </summary>
public sealed partial class Campaign
{
    /// <summary>Gets the hearts already banked for the next floor, including a pending skip-to-heal.</summary>
    /// <remarks>
    /// The skip-to-heal and a card's one-shot heal cannot be applied to a cleared floor, so they
    /// wait here until the next floor is built. <see cref="TryAdvanceFloor"/> also adds the
    /// per-clear heal of a card such as <c>trophy-hunter</c>, which is a property of holding the
    /// card rather than a banked event; <see cref="HeartsOnNextFloor"/> is the total the next
    /// floor will actually start with.
    /// </remarks>
    public int PendingHeals => _carryHearts;

    /// <summary>
    /// Gets the hearts the next floor will start with, or the current hearts when this is the
    /// last floor.
    /// </summary>
    /// <remarks>
    /// There is no ceiling to clip against: the run keeps every heart it has earned, so a player
    /// who banked a heal at full health walks into the next floor holding it.
    /// </remarks>
    public int HeartsOnNextFloor
    {
        get
        {
            if (IsOnLastFloor)
            {
                return _floor.Hearts;
            }

            return _floor.Hearts + _carryHearts + _modifiers.HealOnFloorClear;
        }
    }

    /// <summary>
    /// Moves from the cleared floor to the next one, carrying the hearts, cards and conditions of
    /// the run.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when a new floor was built; <see langword="false"/> when the current
    /// floor has not been cleared, when it was the last floor, or when its draft is still open.
    /// </returns>
    /// <remarks>
    /// The new floor starts with the hearts left on the old one plus any pending heals, with no
    /// ceiling, so damage is remembered across the run without a second health model. Keys,
    /// barriers and the layout are per floor and are naturally reset by building a new
    /// <see cref="GameState"/>; the cards are not, because they live in
    /// <see cref="RunModifiers"/> and are applied to every floor built from now on.
    /// </remarks>
    public bool TryAdvanceFloor()
    {
        if (!IsFloorCleared || IsOnLastFloor || Draft is { IsResolved: false })
        {
            return false;
        }

        var next = _floors[_floorIndex + 1];

        // A gate is not a suggestion: the run cannot step onto floor 8 or 14 until its rule has
        // been chosen. Checking the chosen set rather than the live offer also stops a frontend
        // that never read the offer from skipping it.
        if (IsConditionGate(next.Number) && !_chosenGates.Contains(next.Number))
        {
            return false;
        }

        var hearts = HeartsOnNextFloor;

        // The garden keeps what this run picked: a floor's blooms are banked before the next floor
        // starts its own count at zero.
        _bloomsBanked += _floor.KeysCollected;

        _floorIndex++;
        _deepestFloor = Math.Max(_deepestFloor, next.Number);

        // The reroll ladder belongs to the draft it was paid against, so it dies with it: the
        // next draft starts at one heart again.
        _draft = null;
        _draftRerolls = 0;
        _conditionOffer = null;
        _carryHearts = 0;
        _room = null;
        _roomSpent = false;
        _floor = Build(next, hearts);
        return true;
    }

    /// <summary>
    /// Turns the descent back: to floor one, or five floors up.
    /// </summary>
    /// <param name="toStart">
    /// When true, go back to the first floor for one heart; otherwise rewind five floors for free.
    /// </param>
    /// <returns><see langword="true"/> when the run was rebuilt on the target floor.</returns>
    /// <remarks>
    /// <para>
    /// Cards, conditions and hearts are kept: a rewind undoes position and difficulty, not damage.
    /// The floors are rebuilt from their definitions, so a replayed floor's hunters move at that
    /// floor's own cadence times the cards, never at the speed of the floor the player left.
    /// </para>
    /// <para>
    /// Once per run, and there has to be somewhere to go: a floor-five Turn has no five floors
    /// behind it, so the card is not offered there.
    /// </para>
    /// </remarks>
    public bool TryReincarnate(bool toStart)
    {
        if (_reincarnated || _floor.Status != GameStatus.InProgress)
        {
            return false;
        }

        var target = toStart ? 0 : Math.Max(0, _floorIndex - TurnFloors);

        if (target >= _floorIndex)
        {
            return false;
        }

        if (toStart && !_floor.TrySpendHeart())
        {
            return false;
        }

        var hearts = _floor.Hearts;

        _reincarnated = true;
        _bloomsBanked += _floor.KeysCollected;
        _floorIndex = target;
        _draft = null;
        _draftRerolls = 0;
        _conditionOffer = null;
        _carryHearts = 0;
        _room = null;
        _roomSpent = false;
        _floor = Build(_floors[target], hearts);
        return true;
    }

    /// <summary>
    /// Builds one floor with the run's cards, the promises rooms made and rejects a builder that
    /// returns nothing.
    /// </summary>
    /// <param name="floor">The floor to build.</param>
    /// <param name="hearts">Hearts the player brings to it.</param>
    /// <param name="consumePending">
    /// Whether the promises that pay on this floor are spent by building it. A restore passes
    /// false: its pending promises belong to the floor after the saved one.
    /// </param>
    private GameState Build(FloorDefinition floor, int hearts, bool consumePending = true)
    {
        var definition = floor;

        // The Toll: one hunter stays home, never below one. Consumed by the next floor only.
        if (consumePending && _huntersOffNextFloor > 0)
        {
            definition = floor with
            {
                HunterCount = Math.Max(1, floor.HunterCount - _huntersOffNextFloor),
            };

            _huntersOffNextFloor = 0;
        }

        // The Seed Vault: the bloom pays on the floor it lands on, not a floor later. The heart
        // is never clipped, like every other heal in the run.
        if (consumePending && _seedBloomsOnFloor is { } bloom && floor.Number >= bloom)
        {
            hearts++;
            _seedBloomsOnFloor = null;
        }

        // A promised casino needs a room to stand in, so the roll is skipped for that one floor.
        if (_casinoFloor == floor.Number)
        {
            definition = definition with { ForceRoom = true };
        }

        // The altar is stocked here rather than authored, because it is a run decision: the relic
        // a floor offers must be one the run does not already hold. A test floor that names its
        // own relic keeps it.
        if (definition.Relic is null)
        {
            definition = definition with { Relic = NextRelic(floor.Number) };
        }

        return _createFloor(definition, hearts, _modifiers, _conditions)
            ?? throw new InvalidOperationException("The floor builder returned null.");
    }
}
