using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game.Runs;

/// <summary>
/// Saving and restoring a run: the snapshot the UI writes and the rebuild that continues it.
/// </summary>
public sealed partial class Campaign
{
    /// <summary>
    /// Writes the run in a form the UI can store and <see cref="Restore"/> can rebuild.
    /// </summary>
    /// <returns>The run's progress, with this floor's blooms already banked.</returns>
    /// <remarks>
    /// The snapshot is taken from a floor that still has a heart: saving a run after the last
    /// catch would save a game that cannot be played.
    /// </remarks>
    public RunSnapshot Snapshot() => new()
    {
        RunSeed = _runSeed,
        FloorIndex = _floorIndex,
        Hearts = _floor.Hearts,
        CarryHearts = _carryHearts,
        BloomsBanked = _bloomsBanked + _floor.KeysCollected,
        DraftRerolls = _draftRerolls,
        DeepestFloor = _deepestFloor,
        Reincarnated = _reincarnated,
        NextDraftBonus = _nextDraftBonus,
        FollowingDraftBonus = _followingDraftBonus,
        HuntersOffNextFloor = _huntersOffNextFloor,
        SeedBloomsOnFloor = _seedBloomsOnFloor,
        CasinoFloor = _casinoFloor,
        CasinoGambleUsed = _casinoGambleUsed,
        CardIds = new List<string>(_modifiers.Cards.Select(card => card.Id)),
        Conditions = new List<DescentCondition>(_conditions),
        ChosenGates = new List<int>(_chosenGates.OrderBy(number => number)),
    };

    /// <summary>
    /// Rebuilds a run from a saved snapshot, starting again at the beginning of its floor.
    /// </summary>
    /// <param name="floors">The run's floors, in order.</param>
    /// <param name="createFloor">Builds one playable floor.</param>
    /// <param name="snapshot">The saved run.</param>
    /// <returns>A campaign whose current floor is the saved one, already playable.</returns>
    /// <exception cref="ArgumentNullException">Thrown when any argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when the snapshot is from another build, names a floor the catalog does not hold, or
    /// has no hearts left.
    /// </exception>
    /// <exception cref="ArgumentException">Thrown when the snapshot names a card this build does not ship.</exception>
    public static Campaign Restore(
        IReadOnlyList<FloorDefinition> floors,
        Func<FloorDefinition, int, RunModifiers, IReadOnlyList<DescentCondition>, GameState> createFloor,
        RunSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(floors);
        ArgumentNullException.ThrowIfNull(createFloor);
        ArgumentNullException.ThrowIfNull(snapshot);

        return new Campaign(floors, createFloor, snapshot.RunSeed, snapshot);
    }
}
