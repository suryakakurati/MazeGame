using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game.Runs;

/// <summary>
/// The choice between floors: the draft, the cards taken from it, and rerolling the table.
/// </summary>
public sealed partial class Campaign
{
    /// <summary>
    /// Gets the draft for the next floor, or <see langword="null"/> while the floor is still being
    /// played or when the run is on its last floor.
    /// </summary>
    /// <remarks>
    /// Reading this after the floor is cleared is what opens the draft: the offers are generated
    /// once, seeded from the run and the floor, and then cached until the draft is resolved.
    /// </remarks>
    public Draft? Draft
    {
        get
        {
            if (!IsFloorCleared || IsOnLastFloor)
            {
                return null;
            }

            return _draft ??= CreateDraft();
        }
    }

    /// <summary>
    /// Gets how many hearts the next reroll of the open draft costs.
    /// </summary>
    /// <remarks>
    /// The first reroll costs one heart, the second two, and so on: the price is the reroll's
    /// ordinal, not a fraction of the run's health. It resets with every floor's draft, so a run
    /// that rerolls once per floor never pays more than a heart.
    /// </remarks>
    public int DraftRerollCost => RerollBaseCost + _draftRerolls;

    /// <summary>Gets how many rerolls the open draft has had.</summary>
    public int DraftRerolls => _draftRerolls;

    /// <summary>
    /// Gets a value indicating whether a reroll can be paid for right now.
    /// </summary>
    /// <remarks>
    /// The last heart is never a price: a reroll cannot turn a choice between floors into the end
    /// of the run.
    /// </remarks>
    public bool CanRerollDraft =>
        Draft is { IsResolved: false, Offers.Count: > 0 } &&
        _floor.Hearts - DraftRerollCost >= 1;

    /// <summary>
    /// Spends hearts to replace the open draft's offers with a fresh seeded draw.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the table changed; <see langword="false"/> when there is no
    /// open draft, it is resolved, or the run cannot pay without spending its last heart.
    /// </returns>
    /// <remarks>
    /// The draw is seeded from the run, the floor and the reroll number, so a replay reproduces
    /// the same sequence of tables. Nothing about the run changes except the offers and the hearts
    /// that bought them.
    /// </remarks>
    public bool TryRerollDraft()
    {
        var draft = Draft;

        if (draft is null || draft.IsResolved || draft.Offers.Count == 0)
        {
            return false;
        }

        var cost = DraftRerollCost;

        if (!_floor.TrySpendHearts(cost))
        {
            return false;
        }

        _draftRerolls++;

        var draftsRemaining = _floors.Count - _floorIndex - 2;
        var offers = DraftFactory.Offers(
            _runSeed,
            FloorNumber,
            _modifiers.Cards,
            draft.Offers.Count,
            draftsRemaining,
            effectiveFloor: _deepestFloor,
            salt: unchecked(RerollSalt ^ (_draftRerolls * 7919)));

        return draft.TryReplace(offers);
    }

    /// <summary>
    /// Takes <paramref name="card"/> from the open draft and folds it into the run's modifiers.
    /// </summary>
    /// <param name="card">The card to take; it must be one of the draft's offers.</param>
    /// <returns>
    /// <see langword="true"/> when the card was taken; <see langword="false"/> when there is no
    /// open draft, the draft is already resolved, or the card is not on the table.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="card"/> is null.</exception>
    /// <remarks>
    /// A card's one-shot effects land here: a heal is banked for the next floor, and a change to
    /// the size of a coming draft is queued rather than applied to the draft already on screen.
    /// </remarks>
    public bool TakeCard(Card card)
    {
        ArgumentNullException.ThrowIfNull(card);

        var draft = Draft;
        if (draft is null || !draft.TryTake(card))
        {
            return false;
        }

        // The bonus applies to the next draft and the penalty to the one after it, so the queue
        // is read one draft late. That is what makes the extra choice cost something.
        AddCard(card);

        return true;
    }

    /// <summary>
    /// Skips the open draft, healing one heart instead.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the draft was skipped; <see langword="false"/> when there is no
    /// open draft or it is already resolved.
    /// </returns>
    /// <remarks>
    /// One heart, not a full bar: skipping is a real choice for a wounded run, not a reset button.
    /// </remarks>
    public bool SkipDraft()
    {
        var draft = Draft;
        if (draft is null || !draft.TrySkip())
        {
            return false;
        }

        _carryHearts++;
        return true;
    }

    /// <summary>
    /// Builds the draft for the floor that was just cleared.
    /// </summary>
    /// <returns>The open draft.</returns>
    /// <remarks>
    /// This is where the queued size adjustments are read: the draft being built consumes the
    /// pending bonus and promotes the following one. The per-clear heal is not banked here — it
    /// belongs to <see cref="TryAdvanceFloor"/>, so that looking at a draft cannot change the
    /// run's health.
    /// </remarks>
    private Draft CreateDraft()
    {
        var count = Math.Clamp(
            DraftFactory.DefaultOfferCount + _nextDraftBonus,
            DraftFactory.MinOfferCount,
            DraftFactory.MaxOfferCount);

        _nextDraftBonus = _followingDraftBonus;
        _followingDraftBonus = 0;

        // A run has one draft after each floor but the last, so the drafts still to come are the
        // floors after the one this draft leads into. A card paid for in a later draft is withheld
        // when those do not exist — the shipped three-floor run has no second draft after its
        // first, which is why lucky-find cannot appear there.
        var draftsRemaining = _floors.Count - _floorIndex - 2;

        var offers = DraftFactory.Offers(
            _runSeed,
            FloorNumber,
            _modifiers.Cards,
            count,
            draftsRemaining,
            effectiveFloor: _deepestFloor);

        return new Draft(offers);
    }

    /// <summary>Adds a card to the run, banking its one-shot effects exactly as a draft does.</summary>
    private void AddCard(Card card)
    {
        _modifiers = _modifiers.With(card);
        _carryHearts += card.Effect.HealNow;
        _nextDraftBonus += card.Effect.NextDraftOfferBonus;
        _followingDraftBonus += card.Effect.FollowingDraftOfferBonus;

        // A casino promise needs a floor to land on. A stall on the last floor cannot offer the
        // card (see CreateRoom), so this only protects a direct resolution from inventing one.
        if (card.Effect.GuaranteedCasino && _floorIndex + 1 < _floors.Count)
        {
            _casinoFloor = _floors[_floorIndex + 1].Number;
        }
    }
}
