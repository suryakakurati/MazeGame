using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game.Runs;

/// <summary>
/// The altar: folding a relic the player touched into the run, and choosing the next one.
/// </summary>
public sealed partial class Campaign
{
    /// <summary>
    /// Folds a relic the player has taken into the run's cards.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The floor records that its altar was touched; only the campaign can make the relic last
    /// past it. Frontends call this once a frame, immediately after the floor ticks, so the new
    /// effect is live before the next step — and a save taken after the altar already holds it.
    /// </para>
    /// <para>
    /// The run never holds two of the same relic, so a second call for the same altar does
    /// nothing. That also makes the call idempotent for a frontend that ticks twice in a frame.
    /// </para>
    /// </remarks>
    public void Sync()
    {
        if (_floor.Relic is not { } kind || !_floor.IsRelicTaken)
        {
            return;
        }

        var relic = RelicCatalog.CardFor(kind);

        if (_modifiers.Cards.All(card => !string.Equals(card.Id, relic.Id, StringComparison.Ordinal)))
        {
            AddCard(relic);
        }
    }

    /// <summary>
    /// Returns the relic a floor's altar should hold, skipping every relic the run already has.
    /// </summary>
    /// <param name="floorNumber">The floor being built.</param>
    /// <returns>A kind the run does not hold, or null when it holds them all.</returns>
    /// <remarks>
    /// The walk is deterministic from the seed and the floor, so a restored run stocks the same
    /// altar. It is a walk rather than a re-roll because re-rolling could, in principle, keep
    /// landing on held relics; stepping once per held relic is bounded by the pool size.
    /// </remarks>
    private RelicKind? NextRelic(int floorNumber)
    {
        for (var skip = 0; skip < RelicCatalog.Cards.Count; skip++)
        {
            var kind = RelicCatalog.Pick(_runSeed, floorNumber, skip);
            var id = RelicCatalog.CardFor(kind).Id;

            if (_modifiers.Cards.All(card => !string.Equals(card.Id, id, StringComparison.Ordinal)))
            {
                return kind;
            }
        }

        return null;
    }
}
