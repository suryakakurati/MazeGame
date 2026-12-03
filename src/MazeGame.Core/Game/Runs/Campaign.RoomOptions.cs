using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game.Runs;

/// <summary>
/// What a safe room's options do to the run: stake, buy, give, confess, swap and turn.
/// </summary>
public sealed partial class Campaign
{
    /// <summary>Builds the room card for <paramref name="kind"/> from the run's current state.</summary>
    /// <param name="kind">The room this floor holds.</param>
    /// <returns>The card, with only the options the run can actually pay for.</returns>
    /// <remarks>
    /// The options are a snapshot, not a menu: a stake the player cannot cover, a swap with nothing
    /// eligible and a confession with no cards are simply absent. Every price on the card is
    /// therefore a price that can be paid, which is what makes taking the last heart impossible
    /// without a special case in the resolution.
    /// </remarks>
    private RoomOffer CreateRoom(RoomKind kind)
    {
        var options = new List<RoomOption>(4);

        switch (kind)
        {
            case RoomKind.Cartographer:
                options.Add(new RoomOption("reveal", "REVEAL THE MAP", "THE WHOLE FLOOR, UNTIL YOU LEAVE IT"));
                break;

            case RoomKind.LongTable:
                // The stake is bounded by the hearts the run is actually carrying and by the
                // floor's own table limit: the descent raises the ceiling by two hearts a floor,
                // so a deep run is offered a wager it could not take at the top of the mine.
                var most = Math.Min(_floor.Hearts - 1, RoomCatalog.MaxStakeFor(FloorNumber));

                var winPercent = CasinoWinPercent;

                for (var stake = 1; stake <= most; stake++)
                {
                    options.Add(new RoomOption(
                        $"stake-{stake}",
                        $"STAKE {stake}",
                        $"{winPercent}% DOUBLE"));
                }

                break;

            case RoomKind.Stall:
                // The last heart is not a price: at one heart there is nothing on the counter.
                if (_floor.Hearts <= 1)
                {
                    break;
                }

                var shop = DraftFactory.Offers(
                    _runSeed,
                    FloorNumber,
                    _modifiers.Cards,
                    DraftFactory.DefaultOfferCount,
                    Math.Max(0, _floors.Count - _floorIndex - 2),
                    effectiveFloor: _deepestFloor,
                    salt: ShopSalt);

                // A casino promise with no floor below it would be a torch penalty and nothing
                // else, so the last floor's stall does not stock it.
                if (_floorIndex + 1 >= _floors.Count)
                {
                    var sellable = new List<Card>(shop.Count);

                    foreach (var card in shop)
                    {
                        if (!card.Effect.GuaranteedCasino)
                        {
                            sellable.Add(card);
                        }
                    }

                    shop = sellable;
                }

                _shopCards = shop;

                for (var index = 0; index < _shopCards.Count; index++)
                {
                    var card = _shopCards[index];

                    options.Add(new RoomOption(
                        $"buy-{index}",
                        card.Name.ToUpperInvariant(),
                        $"ONE HEART - {card.Tier}",
                        card.FaceText));
                }

                break;

            case RoomKind.Confessional:
                // Removal is a heart; with one left there is nothing to give up, and no penance
                // either: the last heart is never a room's to take.
                if (_floor.Hearts <= 1 || _modifiers.Cards.Count == 0)
                {
                    break;
                }

                for (var index = 0; index < _modifiers.Cards.Count; index++)
                {
                    var card = _modifiers.Cards[index];

                    options.Add(new RoomOption(
                        $"give-{index}",
                        card.Name.ToUpperInvariant(),
                        "ONE HEART",
                        card.FaceText));
                }

                // The confessional has no free exit. Refusing is its own price, and it is the
                // room's choice of card, not the player's.
                options.Add(new RoomOption(
                    RefuseOptionId,
                    "REFUSE TO CONFESS",
                    "ONE HEART AND A CARD IT CHOOSES"));

                break;

            case RoomKind.Toll:
                if (_floor.Hearts > 1)
                {
                    options.Add(new RoomOption("toll", "PAY THE TOLL", "ONE HEART"));
                }

                break;

            case RoomKind.SeedVault:
                options.Add(new RoomOption("plant", "PLANT A SEED", "BLOOMS THREE FLOORS DOWN"));
                break;

            case RoomKind.Mirror:
                for (var index = 0; index < _modifiers.Cards.Count; index++)
                {
                    if (ReplacementFor(index) is null)
                    {
                        continue;
                    }

                    var card = _modifiers.Cards[index];

                    options.Add(new RoomOption(
                        $"swap-{index}",
                        $"GIVE {card.Name.ToUpperInvariant()}",
                        "FOR ONE THE MIRROR PICKS",
                        card.FaceText));
                }

                break;

            case RoomKind.Turn:
                options.Add(new RoomOption("back-5", "GO BACK FIVE FLOORS", "NOTHING"));

                if (_floor.Hearts > 1)
                {
                    options.Add(new RoomOption("back-1", "GO BACK TO FLOOR ONE", "ONE HEART"));
                }

                break;
        }

        // Every room but the Confessional may be read and left. A confessional that had nothing
        // to take (one heart or no cards) falls through to the plain exit above.
        if (!options.Exists(option => string.Equals(option.Id, RefuseOptionId, StringComparison.Ordinal)))
        {
            options.Add(RoomOption.Leave);
        }

        return new RoomOffer(
            kind,
            RoomCatalog.Name(kind),
            RoomCatalog.Prompt(kind, CasinoWinPercent),
            RoomCatalog.Price(kind),
            options);
    }

    /// <summary>Applies the casino's stake and roll.</summary>
    private void ResolveStake(RoomOffer offer)
    {
        var stake = OptionIndex(offer.Chosen!.Id, "stake-");

        if (stake < 1 ||
            stake > _floor.Hearts - 1 ||
            stake > RoomCatalog.MaxStakeFor(FloorNumber))
        {
            offer.RecordOutcome("THE TABLE REFUSES");
            return;
        }

        for (var spent = 0; spent < stake; spent++)
        {
            _floor.TrySpendHeart();
        }

        var winPercent = CasinoWinPercent;

        if (RoomCatalog.GambleWins(_runSeed, FloorNumber, winPercent))
        {
            var winnings = stake * 2;
            _floor.AddHearts(winnings);
            _casinoGambleUsed |= _casinoFloor == FloorNumber;
            offer.RecordOutcome($"WON {winnings} HEARTS");
            return;
        }

        // The favoured table is a single play: once this floor's gamble is made, a later visit
        // (or a rewind back to it) reads the house's usual 45%, not the card's 66%.
        _casinoGambleUsed |= _casinoFloor == FloorNumber;
        offer.RecordOutcome($"LOST {stake}");
    }

    /// <summary>Buys one card from the stall for a heart.</summary>
    private void ResolveBuy(RoomOffer offer)
    {
        var index = OptionIndex(offer.Chosen!.Id, "buy-");

        if (index < 0 || index >= _shopCards.Count)
        {
            offer.RecordOutcome("THE STALL IS EMPTY");
            return;
        }

        var card = _shopCards[index];

        if (!_floor.TrySpendHeart())
        {
            offer.RecordOutcome("NOT ENOUGH HEARTS");
            return;
        }

        AddCard(card);
        offer.RecordOutcome($"BOUGHT {card.Name.ToUpperInvariant()}");
    }

    /// <summary>Gives up one card for a heart, and rebuilds the run's totals.</summary>
    private void ResolveGive(RoomOffer offer)
    {
        var index = OptionIndex(offer.Chosen!.Id, "give-");
        var cards = _modifiers.Cards;

        if (index < 0 || index >= cards.Count)
        {
            offer.RecordOutcome("THE CONFESSIONAL IS EMPTY");
            return;
        }

        if (!_floor.TrySpendHeart())
        {
            offer.RecordOutcome("NOT ENOUGH HEARTS");
            return;
        }

        var name = cards[index].Name.ToUpperInvariant();
        _modifiers = RunModifiers.FromCards(Without(cards, index));
        offer.RecordOutcome($"GAVE UP {name}");
    }

    /// <summary>
    /// Takes the confessional's penance for walking out unshriven: a heart and a card of its own
    /// choosing.
    /// </summary>
    /// <remarks>
    /// Refusing is worse than confessing on purpose. The deal is the same price either way; what
    /// the refusal costs is the choice of which card goes. The heart is taken first and the card
    /// second, and the last heart is never taken, so the penance can never kill a run.
    /// </remarks>
    private void ResolveRefusal(RoomOffer offer)
    {
        var cards = _modifiers.Cards;

        if (cards.Count == 0)
        {
            offer.RecordOutcome("THERE IS NOTHING LEFT TO TAKE");
            return;
        }

        var random = new SeededRandom(unchecked((_runSeed * 397) ^ (FloorNumber * 7919) ^ RefusalSalt));
        var index = random.NextInt(cards.Count);
        var name = cards[index].Name.ToUpperInvariant();
        var tookHeart = _floor.TrySpendHeart();

        _modifiers = RunModifiers.FromCards(Without(cards, index));
        offer.RecordOutcome(tookHeart ? $"IT TOOK {name} AND A HEART" : $"IT TOOK {name}");
    }

    /// <summary>Swaps one card for one the mirror picks, free.</summary>
    private void ResolveSwap(RoomOffer offer)
    {
        var index = OptionIndex(offer.Chosen!.Id, "swap-");
        var replacement = ReplacementFor(index);

        if (replacement is null)
        {
            offer.RecordOutcome("THE MIRROR IS BLANK");
            return;
        }

        var kept = Without(_modifiers.Cards, index);
        var next = new List<Card>(kept) { replacement };

        _modifiers = RunModifiers.FromCards(next);
        offer.RecordOutcome($"NOW HOLDING {replacement.Name.ToUpperInvariant()}");
    }

    /// <summary>Turns the descent back, if the run can still afford to.</summary>
    private bool ResolveTurn(RoomOffer offer)
    {
        var toStart = string.Equals(offer.Chosen!.Id, "back-1", StringComparison.Ordinal);

        if (!TryReincarnate(toStart))
        {
            offer.RecordOutcome("THE TURN DOES NOT TAKE");
            return false;
        }

        offer.RecordOutcome(toStart ? "THE DESCENT BEGINS AGAIN" : $"BACK ON FLOOR {FloorNumber}");
        return true;
    }

    /// <summary>
    /// Returns the card the mirror would offer in place of the one at <paramref name="index"/>.
    /// </summary>
    /// <remarks>
    /// The replacement is drawn with the draft's own rules — eligibility, tier weights, the vision
    /// cap — from a salted stream, so a mirror on a seeded run always hands back the same card.
    /// </remarks>
    private Card? ReplacementFor(int index)
    {
        var cards = _modifiers.Cards;

        if (index < 0 || index >= cards.Count)
        {
            return null;
        }

        var offers = DraftFactory.Offers(
            _runSeed,
            FloorNumber,
            Without(cards, index),
            1,
            Math.Max(0, _floors.Count - _floorIndex - 2),
            effectiveFloor: _deepestFloor,
            salt: MirrorSalt);

        return offers.Count > 0 ? offers[0] : null;
    }

    /// <summary>Returns <paramref name="cards"/> without the entry at <paramref name="index"/>.</summary>
    private static List<Card> Without(IReadOnlyList<Card> cards, int index)
    {
        var kept = new List<Card>(cards.Count - 1);

        for (var position = 0; position < cards.Count; position++)
        {
            if (position != index)
            {
                kept.Add(cards[position]);
            }
        }

        return kept;
    }

    /// <summary>Reads the number at the end of an option id, or -1 when it is missing.</summary>
    private static int OptionIndex(string id, string prefix)
    {
        if (!id.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(id.AsSpan(prefix.Length), out var index))
        {
            return -1;
        }

        return index;
    }
}
