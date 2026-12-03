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
/// The safe room's card: its list of trades, the price under each, and the outcome once one is taken.
/// </summary>
public static partial class PixelCards
{
    /// <summary>
    /// Draws a safe room's card: its name, its prose, its price and its options.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="campaign">The run, whose open room is being read.</param>
    /// <param name="selectedIndex">The option the keyboard is on, clamped to the card.</param>
    /// <param name="accent">The floor's accent colour.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the campaign has no open room; the frontend only asks for this screen at the
    /// right moment.
    /// </exception>
    /// <remarks>
    /// The whole card is one column of lines rather than a grid of cards: a room asks one question
    /// with two or three answers, and a list reads faster than a row. Once it is resolved the
    /// options are replaced by what the choice actually did, so the player learns the odds.
    /// </remarks>
    public static void Room(PixelFont font, Campaign campaign, int selectedIndex, Color accent)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(campaign);

        var room = campaign.Room
            ?? throw new InvalidOperationException("There is no room card to draw.");

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;
        var options = room.Options;
        var selected = options.Count == 0 ? -1 : Math.Clamp(selectedIndex, 0, options.Count - 1);

        Begin(width, height);

        FloorEmblem.DrawCentered(campaign.CurrentFloor.ThemeId, centreX, 10, 2, accent);
        font.DrawCentered("SAFE ROOM", centreX, 42, 2, Glow);
        Heading(font, room.Name.ToUpperInvariant(), centreX, 66, width - 48, accent);

        var proseScale = width >= 700 ? 2 : 1;
        var y = 100;

        foreach (var line in Wrap(room.Prompt, proseScale, width - 80))
        {
            font.DrawCentered(line, centreX, y, proseScale, Text);
            y += (PixelFont.LineHeight * proseScale) + 4;
        }

        font.DrawCentered(Fit(room.Price, 2, width - 48), centreX, y + 6, 2, Dim);

        // The casino's wheel turns while the card is open: the table is the one room whose whole
        // promise is a spin, so it is shown rather than described.
        var wheelBottom = y + 44;

        if (room.Kind == RoomKind.LongTable)
        {
            const int radius = 46;
            DrawRoulette(centreX, y + 22 + radius, radius, Raylib.GetTime(), room.IsResolved);
            wheelBottom = y + 22 + (radius * 2) + 12;
        }

        const int rowHeight = 46;
        var promptTop = height - 54;
        var listTop = Math.Max(wheelBottom, y + 44);

        // A room's list is a window, not the whole card: the Long Table offers a stake per heart
        // up to the floor's own limit, which on a deep floor is dozens of rows. The preview of a
        // card takes its own space under the window, and the selected row is always kept in it.
        var previewed = selected >= 0 && options[selected].Preview is { Length: > 0 };
        var previewReserve = previewed ? 76 : 0;
        var capacity = Math.Max(1, (promptTop - 12 - previewReserve - listTop) / rowHeight);
        var visibleRows = Math.Min(capacity, options.Count);
        var first = options.Count <= visibleRows
            ? 0
            : Math.Clamp(selected - (visibleRows / 2), 0, options.Count - visibleRows);

        // A list short enough to fit is centred in the room it has; a long one starts at the top
        // of the space below the prose and fills downward.
        if (options.Count <= capacity)
        {
            var centred = (height - previewReserve - (options.Count * rowHeight)) / 2;
            listTop = Math.Max(
                listTop,
                Math.Min(centred, promptTop - previewReserve - (options.Count * rowHeight)));
        }

        var rowWidth = Math.Min(width - 96, 520);
        var left = centreX - (rowWidth / 2);

        if (room.IsResolved)
        {
            var outcome = room.Outcome ?? "IT IS DONE";
            font.DrawCentered(Fit(outcome, 2, width - 48), centreX, listTop + 20, 2, Glow);
            font.DrawCentered("ENTER: LEAVE", centreX, height - 54, 2, Text);
            return;
        }

        for (var row = 0; row < visibleRows; row++)
        {
            var index = first + row;
            var top = listTop + (row * rowHeight);
            var isSelected = index == selected;
            var colour = isSelected ? accent : Fade(accent, 0.40);

            Raylib.DrawRectangle(left, top, rowWidth, rowHeight - 6, isSelected ? new Color(6, 24, 26, 248) : new Color(3, 12, 14, 238));
            Frame(left, top, rowWidth, rowHeight - 6, colour);

            if (isSelected)
            {
                Raylib.DrawRectangle(left, top + 4, 3, rowHeight - 14, accent);
            }

            font.DrawCentered(
                Fit(options[index].Label, 2, rowWidth - 24),
                centreX,
                top + 6,
                2,
                isSelected ? Text : Dim);

            if (options[index].Note is { } note)
            {
                font.DrawCentered(Fit(note, 1, rowWidth - 24), centreX, top + 24, 1, isSelected ? Glow : Dim);
            }
        }

        var listBottom = listTop + (visibleRows * rowHeight);
        var scrolling = visibleRows < options.Count;

        if (scrolling)
        {
            font.DrawCentered(
                FormattableString.Invariant($"SHOWING {first + 1}-{first + visibleRows} OF {options.Count}"),
                centreX,
                listBottom,
                1,
                Dim);
        }

        // A card's face under the list. A name and a price is not enough to spend a heart on:
        // the player has not memorised the catalog, and the draft's own cards are the reference.
        if (previewed)
        {
            var previewWidth = Math.Min(width - 72, 660);
            var previewLines = Wrap(options[selected].Preview!, 1, previewWidth);
            var previewTop = listBottom + (scrolling ? 16 : 6);
            var maxLines = Math.Max(0, (height - 96 - previewTop) / (PixelFont.LineHeight + 3));

            if (maxLines > 0)
            {
                font.DrawCentered("CARD PREVIEW", centreX, previewTop, 1, Dim);

                var lineY = previewTop + PixelFont.LineHeight + 3;
                var shown = Math.Min(previewLines.Count, maxLines);

                for (var index = 0; index < shown; index++)
                {
                    var line = previewLines[index];

                    if (index == shown - 1 && previewLines.Count > shown)
                    {
                        line = Fit($"{line.TrimEnd('.', ' ')}...", 1, previewWidth);
                    }

                    font.DrawCentered(line, centreX, lineY, 1, Text);
                    lineY += PixelFont.LineHeight + 3;
                }
            }
        }

        var promptScale = width >= 700 ? 2 : 1;

        font.DrawCentered(
            Fit(
                scrolling
                    ? "A / D: CHOOSE   PGUP / PGDN: SCROLL   ENTER: TAKE"
                    : "A / D: CHOOSE   ENTER: TAKE   ESC: LEAVE",
                promptScale,
                width - 24),
            centreX,
            height - 54,
            promptScale,
            Text);
        font.DrawCentered(
            // No denominator: the run has no heart ceiling to compare against.
            Fit($"HEARTS {campaign.Hearts}", 1, width - 24),
            centreX,
            height - 28,
            1,
            Dim);
    }
}
