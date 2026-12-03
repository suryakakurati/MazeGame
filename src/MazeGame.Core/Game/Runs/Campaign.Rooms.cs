using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game.Runs;

/// <summary>
/// The safe room: opening its card, the casino's odds, and resolving what the player chose.
/// </summary>
public sealed partial class Campaign
{
    /// <summary>
    /// Gets a value indicating whether the player is standing in this floor's safe room.
    /// </summary>
    /// <remarks>
    /// Entering is enough: no key opens the room, because a safe room behind a keypress is a safe
    /// room half the players never find. The world is already paused while this is true.
    /// </remarks>
    public bool IsInSafeRoom => _floor.IsInSafeRoom;

    /// <summary>
    /// Gets a value indicating whether the room's interaction can be opened right now.
    /// </summary>
    /// <remarks>
    /// Being inside is not enough on its own: a spent room is a bare counter, and the player has to
    /// be able to hear the floor's rules before a card covers them.
    /// </remarks>
    public bool CanOpenRoom =>
        _floor.SafeRoom is not null &&
        _floor.IsInSafeRoom &&
        !_roomSpent &&
        _floor.Status == GameStatus.InProgress;

    /// <summary>Gets the room card on screen, or <see langword="null"/> when none is open.</summary>
    public RoomOffer? Room => _room;

    /// <summary>
    /// Gets the percentage chance this floor's casino table pays on a stake.
    /// </summary>
    /// <remarks>
    /// The house's usual 45% applies everywhere except the single floor a House Favour promised,
    /// where the first gamble pays 66%. The card is spent by making that bet, win or lose, so the
    /// second visit reads the ordinary price again.
    /// </remarks>
    public int CasinoWinPercent =>
        _casinoFloor == FloorNumber && !_casinoGambleUsed
            ? RoomCatalog.FavouredGambleWinPercent
            : RoomCatalog.GambleWinPercent;

    /// <summary>
    /// Opens the safe room's card.
    /// </summary>
    /// <returns><see langword="true"/> when the card is now open; false when the player is not in a
    /// room, the room is spent, or a card is already open.</returns>
    /// <remarks>
    /// The room's kind is drawn from the run's seed and this floor, so a replay visits the same
    /// rooms in the same order. The card is built once and cached, so the offers cannot change
    /// under the player while it is on screen.
    /// </remarks>
    public bool OpenRoom()
    {
        if (CanOpenRoom is false)
        {
            return false;
        }

        // A House Favour replaces the floor's draw rather than adding a second room: the floor it
        // promised holds the Long Table and nothing else.
        var kind = _casinoFloor == FloorNumber
            ? RoomKind.LongTable
            : RoomCatalog.Pick(_runSeed, FloorNumber);

        _room ??= CreateRoom(kind);
        return true;
    }

    /// <summary>Closes the card without spending the room.</summary>
    /// <remarks>
    /// Looking is free: a player who wants to read the odds and walk away can come back to the same
    /// card, which is why only a resolved choice marks a room spent.
    /// </remarks>
    public void CloseRoom() => _room = null;

    /// <summary>
    /// Resolves the open room card with <paramref name="option"/>.
    /// </summary>
    /// <param name="option">The option to take; it must be one of the card's.</param>
    /// <returns>
    /// <see langword="true"/> when the option was applied; false when no card is open, the card is
    /// spent, or the option is not offered.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="option"/> is null.</exception>
    public bool ResolveRoom(RoomOption option)
    {
        ArgumentNullException.ThrowIfNull(option);

        var offer = _room;

        if (offer is null || offer.IsResolved)
        {
            return false;
        }

        // Leaving is not a resolution: the counter stays as it was and the player can return.
        if (string.Equals(option.Id, RoomOption.Leave.Id, StringComparison.Ordinal))
        {
            _room = null;
            return true;
        }

        if (!offer.TryResolve(option))
        {
            return false;
        }

        // A Turn rebuilds the run, which resets the room state: it must not then be marked spent
        // on the floor the player just arrived on.
        var rebuilt = false;

        switch (offer.Kind)
        {
            case RoomKind.Cartographer:
                _floor.RevealMapFor(CartographerRevealSeconds);
                offer.RecordOutcome("THE MAP IS YOURS");
                break;

            case RoomKind.LongTable:
                ResolveStake(offer);
                break;

            case RoomKind.Stall:
                ResolveBuy(offer);
                break;

            case RoomKind.Confessional:
                if (string.Equals(offer.Chosen!.Id, RefuseOptionId, StringComparison.Ordinal))
                {
                    ResolveRefusal(offer);
                }
                else
                {
                    ResolveGive(offer);
                }

                break;

            case RoomKind.Toll:
                if (!_floor.TrySpendHeart())
                {
                    offer.RecordOutcome("NOT ENOUGH HEARTS");
                    break;
                }

                _huntersOffNextFloor = 1;
                offer.RecordOutcome("THE NEXT FLOOR KEEPS ONE AT HOME");
                break;

            case RoomKind.SeedVault:
                _seedBloomsOnFloor = FloorNumber + SeedBloomFloors;
                offer.RecordOutcome($"IT BLOOMS ON FLOOR {_seedBloomsOnFloor}");
                break;

            case RoomKind.Mirror:
                ResolveSwap(offer);
                break;

            case RoomKind.Turn:
                rebuilt = ResolveTurn(offer);
                break;
        }

        if (!rebuilt)
        {
            _roomSpent = true;
        }

        return true;
    }
}
