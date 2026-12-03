using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game.Runs;

/// <summary>
/// The descent gates: the rule offered at floors 8 and 14, and taking one for the rest of the run.
/// </summary>
public sealed partial class Campaign
{
    /// <summary>
    /// Gets the condition choice open at a gate, or <see langword="null"/> when the run is not at
    /// one.
    /// </summary>
    /// <remarks>
    /// Reading this after a floor is cleared is what opens the offer, exactly as <see cref="Draft"/> is
    /// what opens the card choice. A gate is resolved once; the run then carries its choice for
    /// the rest of the descent.
    /// </remarks>
    public ConditionOffer? ConditionOffer
    {
        get
        {
            if (!IsFloorCleared || IsOnLastFloor)
            {
                return null;
            }

            var next = _floors[_floorIndex + 1].Number;

            if (!IsConditionGate(next) || _chosenGates.Contains(next))
            {
                return null;
            }

            return _conditionOffer ??= new ConditionOffer(
                DescentConditionCatalog.Offer(_runSeed, next, _conditions));
        }
    }

    /// <summary>
    /// Takes <paramref name="condition"/> from the open gate and makes it part of the run.
    /// </summary>
    /// <param name="condition">The condition to take; it must be on the table.</param>
    /// <returns>
    /// <see langword="true"/> when it was taken; <see langword="false"/> when no gate is open or
    /// the condition is not one of the offers.
    /// </returns>
    /// <remarks>
    /// There is no skip. The gate exists to make the late run different, so the player has to
    /// choose one of the rules on the table.
    /// </remarks>
    public bool TakeCondition(DescentCondition condition)
    {
        var offer = ConditionOffer;

        if (offer is null || !offer.TryTake(condition))
        {
            return false;
        }

        _conditions.Add(condition);
        _chosenGates.Add(_floors[_floorIndex + 1].Number);
        return true;
    }

    /// <summary>Returns whether <paramref name="floorNumber"/> is a condition gate.</summary>
    /// <param name="floorNumber">The floor the run is about to enter.</param>
    /// <returns><see langword="true"/> for the two gates.</returns>
    private static bool IsConditionGate(int floorNumber) => floorNumber is 8 or 14;
}
