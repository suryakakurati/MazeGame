using System;
using System.Collections.Generic;
using System.Numerics;
using MazeGame.Core.Game;
using Raylib_cs;
using MazeGame.Core.Game.Content;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Tutorial;

namespace MazeGame.UI.Rendering.Pixels;

/// <summary>
/// The card tables: the three-card draft, the descent gate's two rules, and the faces that state each bargain's price beside its benefit.
/// </summary>
public static partial class PixelCards
{
    /// <summary>
    /// Draws the draft between two floors: the offers as cards, the run's totals above them, and
    /// the skip-to-heal as a visible alternative.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="campaign">The run, whose open draft is being chosen from.</param>
    /// <param name="selectedIndex">The card the keyboard is on, clamped to the offers.</param>
    /// <param name="accent">The cleared floor's accent colour.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the campaign has no open draft; the frontend only asks for this screen at the
    /// right moment.
    /// </exception>
    public static void Draft(PixelFont font, Campaign campaign, int selectedIndex, Color accent)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(campaign);

        var draft = campaign.Draft
            ?? throw new InvalidOperationException("There is no draft to draw.");

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;
        var offers = draft.Offers;
        var selected = offers.Count == 0 ? -1 : Math.Clamp(selectedIndex, 0, offers.Count - 1);

        Begin(width, height);

        FloorEmblem.DrawCentered(campaign.CurrentFloor.ThemeId, centreX, 10, 2, accent);
        font.DrawCentered(
            FormattableString.Invariant($"FLOOR {campaign.FloorNumber} CLEARED"),
            centreX,
            42,
            2,
            Dim);
        Heading(font, "CHOOSE A CARD", centreX, 66, width - 48, accent);
        font.DrawCentered(
            Fit(campaign.Modifiers.Describe(), 1, width - 48),
            centreX,
            96,
            1,
            Dim);

        if (offers.Count == 0)
        {
            font.DrawCentered("OF COURSE IT IS EMPTY", centreX, height / 2 - 30, 2, Text);
            font.DrawCentered("S: TAKE THE HEART", centreX, height / 2 + 4, 2, Dim);
            return;
        }

        // Up to three cards sit in one row; four or more wrap into two, because a card narrower
        // than this cannot hold its own sentence.
        const int gap = 14;
        const int sideMargin = 24;
        var columns = offers.Count <= 3 ? offers.Count : 2;
        var rows = (offers.Count + columns - 1) / columns;
        var usable = width - (2 * sideMargin);
        var cardWidth = (usable - (gap * (columns - 1))) / columns;

        var promptTop = height - 66;
        const int headerBottom = 120;
        var room = Math.Max(96, promptTop - headerBottom - 10);

        // A card is a little taller than it is wide, which is what makes it read as a card rather
        // than a panel; the grid is then centred in the room between the header and the prompt, so
        // a tall window has no dead band under the cards.
        var cardHeight = Math.Min(
            (room - (gap * (rows - 1))) / rows,
            Math.Max(260, (int)(cardWidth * 1.15f)));
        var gridHeight = (rows * cardHeight) + ((rows - 1) * gap);
        var top = headerBottom + ((room - gridHeight) / 2);

        for (var index = 0; index < offers.Count; index++)
        {
            var column = index % columns;
            var row = index / columns;
            var left = sideMargin + (column * (cardWidth + gap));
            var cardTop = top + (row * (cardHeight + gap));

            DrawDraftCard(font, offers[index], index + 1, left, cardTop, cardWidth, cardHeight, index == selected, accent);
        }

        // The reroll key gets its own line below, with its price on it: a prompt that named R
        // here as well would be the width of the window, and the key would be the part cut off.
        var prompt = offers.Count == 1
            ? "ENTER: TAKE   S: SKIP"
            : "A / D: CHOOSE   ENTER: TAKE   S: SKIP";
        var promptScale = width >= 700 ? 2 : 1;

        font.DrawCentered(Fit(prompt, promptScale, width - 24), centreX, height - 56, promptScale, Text);
        font.DrawCentered(
            Fit($"SKIP HEALS ONE HEART - NEXT FLOOR: {campaign.HeartsOnNextFloor} {HeartWord(campaign.HeartsOnNextFloor)}", 1, width - 24),
            centreX,
            height - 30,
            1,
            Dim);

        // The reroll price is part of the card: the first one costs a heart, and the second one
        // costs two, so the player can see the ladder before pressing the key.
        var rerollCost = campaign.DraftRerollCost;
        var rerollColour = campaign.CanRerollDraft ? Glow : Fade(Dim, 0.55);
        font.DrawCentered(
            Fit(
                campaign.CanRerollDraft
                    ? FormattableString.Invariant($"R: REROLL FOR {rerollCost} {HeartWord(rerollCost).ToUpperInvariant()}")
                    : "R: NOT ENOUGH HEARTS TO REROLL",
                1,
                width - 24),
            centreX,
            height - 16,
            1,
            rerollColour);
    }

    /// <summary>
    /// Draws a gate: two descent conditions, one of which must be taken.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="offer">The open condition offer.</param>
    /// <param name="selectedIndex">The condition the keyboard is on.</param>
    /// <param name="accent">The cleared floor's accent colour.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static void ConditionPick(PixelFont font, ConditionOffer offer, int selectedIndex, Color accent)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(offer);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;
        var options = offer.Options;
        var selected = options.Count == 0 ? -1 : Math.Clamp(selectedIndex, 0, options.Count - 1);

        Begin(width, height);

        font.DrawCentered("THE DESCENT SHIFTS", centreX, 38, 2, Dim);
        Heading(font, "CHOOSE A RULE", centreX, 62, width - 64, accent);
        font.DrawCentered(
            "IT APPLIES TO EVERY FLOOR BELOW",
            centreX,
            98,
            2,
            Dim);

        const int sideMargin = 36;
        const int gap = 18;
        var cardWidth = Math.Min(360, (width - (2 * sideMargin) - gap) / 2);
        var cardHeight = Math.Min(300, height - 260);
        var gridWidth = (cardWidth * options.Count) + (gap * Math.Max(0, options.Count - 1));
        var left = centreX - (gridWidth / 2);
        var top = 136;

        for (var index = 0; index < options.Count; index++)
        {
            DrawConditionCard(
                font,
                options[index],
                index + 1,
                left + (index * (cardWidth + gap)),
                top,
                cardWidth,
                cardHeight,
                index == selected,
                accent);
        }

        var promptScale = width >= 700 ? 2 : 1;
        font.DrawCentered(
            Fit("A / D: CHOOSE   ENTER: TAKE THE RULE", promptScale, width - 24),
            centreX,
            height - 54,
            promptScale,
            Text);
        font.DrawCentered("THERE IS NO SKIP", centreX, height - 26, 1, Dim);
    }

    /// <summary>
    /// Draws one descent condition: its name, its one-line rule and the take prompt.
    /// </summary>
    private static void DrawConditionCard(
        PixelFont font,
        DescentCondition condition,
        int number,
        int left,
        int top,
        int cardWidth,
        int cardHeight,
        bool isSelected,
        Color accent)
    {
        var body = isSelected ? new Color(6, 24, 26, 248) : new Color(3, 12, 14, 238);
        var border = isSelected ? accent : Fade(accent, 0.38);

        Raylib.DrawRectangle(left, top, cardWidth, cardHeight, body);
        Raylib.DrawRectangle(left, top, cardWidth, 2, Fade(accent, isSelected ? 0.95 : 0.55));
        Frame(left, top, cardWidth, cardHeight, border);

        if (isSelected)
        {
            Frame(left + 3, top + 3, cardWidth - 6, cardHeight - 6, Fade(accent, 0.30));
            Raylib.DrawRectangle(left, top + 5, 3, cardHeight - 10, accent);
        }

        var centreX = left + (cardWidth / 2);
        var inner = cardWidth - 24;

        font.DrawCentered("DESCENT RULE", centreX, top + 14, 1, Dim);

        var nameScale = cardWidth >= 240 ? 3 : 2;
        var lines = Wrap(DescentConditionCatalog.Name(condition).ToUpperInvariant(), nameScale, inner);
        var y = top + 34;

        foreach (var line in lines)
        {
            font.DrawCentered(line, centreX, y, nameScale, Text);
            y += (PixelFont.LineHeight * nameScale) + 6;
        }

        var descriptionScale = cardWidth >= 240 ? 2 : 1;
        var description = Wrap(DescentConditionCatalog.Description(condition), descriptionScale, inner);
        var lineHeight = (PixelFont.LineHeight * descriptionScale) + 4;

        foreach (var line in description)
        {
            font.DrawCentered(line, centreX, y, descriptionScale, Dim);
            y += lineHeight;
        }

        font.DrawCentered(
            isSelected ? "TAKE" : FormattableString.Invariant($"[{number}]"),
            centreX,
            top + cardHeight - 28,
            2,
            isSelected ? accent : Fade(Dim, 0.7));
    }

    /// <summary>
    /// Draws one offer: its tier, its name and the sentence that states both halves of the trade.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="card">The card to draw.</param>
    /// <param name="number">Its one-based position in the draft.</param>
    /// <param name="left">Left edge in pixels.</param>
    /// <param name="top">Top edge in pixels.</param>
    /// <param name="cardWidth">Width in pixels.</param>
    /// <param name="cardHeight">Height in pixels.</param>
    /// <param name="isSelected">Whether the keyboard is on this card.</param>
    /// <param name="accent">The floor's accent colour, used for the selection frame.</param>
    private static void DrawDraftCard(
        PixelFont font,
        Card card,
        int number,
        int left,
        int top,
        int cardWidth,
        int cardHeight,
        bool isSelected,
        Color accent)
    {
        var tier = TierColor(card.Tier);
        var body = isSelected ? new Color(6, 24, 26, 248) : new Color(3, 12, 14, 238);
        var border = isSelected ? accent : Fade(tier, 0.42);

        Raylib.DrawRectangle(left, top, cardWidth, cardHeight, body);
        Raylib.DrawRectangle(left, top, cardWidth, 2, Fade(tier, isSelected ? 0.95 : 0.55));
        Frame(left, top, cardWidth, cardHeight, border);

        if (isSelected)
        {
            Frame(left + 3, top + 3, cardWidth - 6, cardHeight - 6, Fade(accent, 0.30));
            Raylib.DrawRectangle(left, top + 5, 3, cardHeight - 10, accent);
        }

        var centreX = left + (cardWidth / 2);
        var inner = cardWidth - 22;

        font.DrawCentered(TierWord(card.Tier), centreX, top + 12, 1, tier);

        // The name is the card's identity, so it takes the largest scale that fits; a name too
        // long for three letters' worth of room wraps rather than shrinking into a smudge.
        var nameScale = cardWidth >= 200 ? 3 : 2;
        while (nameScale > 2 && PixelFont.MeasureWidth(card.Name, nameScale) > inner)
        {
            nameScale--;
        }

        var nameY = top + 26;
        var nameLines = Wrap(card.Name.ToUpperInvariant(), nameScale, inner);

        foreach (var line in nameLines)
        {
            font.DrawCentered(line, centreX, nameY, nameScale, Text);
            nameY += (PixelFont.LineHeight * nameScale) + 6;
        }

        // The face is a full sentence: two pixels per glyph when the card has the width for it,
        // one when it does not, which is the difference between a 22 and a 44 character line.
        var faceScale = cardWidth >= 240 ? 2 : 1;
        var faceLine = (PixelFont.LineHeight * faceScale) + 4;
        var footerY = top + cardHeight - 26;
        var faceLines = Wrap(card.FaceText, faceScale, inner);
        var maxLines = Math.Max(1, (footerY - 8 - nameY) / faceLine);
        var faceY = nameY + 4;

        for (var index = 0; index < faceLines.Count && index < maxLines; index++)
        {
            var line = faceLines[index];

            if (index == maxLines - 1 && faceLines.Count > maxLines)
            {
                line = Fit($"{line.TrimEnd('.', ' ')}...", faceScale, inner);
            }

            font.DrawCentered(line, centreX, faceY, faceScale, Dim);
            faceY += faceLine;
        }

        font.DrawCentered(
            isSelected ? "TAKE" : FormattableString.Invariant($"[{number}]"),
            centreX,
            footerY,
            2,
            isSelected ? accent : Fade(Dim, 0.7));
    }
}
