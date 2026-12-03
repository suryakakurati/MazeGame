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
/// The title screen's type: the wordmark, the promise, the garden line and the menu, plus the flourishes only it uses.
/// </summary>
public static partial class PixelCards
{
    /// <summary>
    /// Draws the title's type: the wordmark, the promise and the two menu entries, in the same
    /// face the maze's HUD and cards use.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="selectedItem">The highlighted menu entry, zero-based.</param>
    /// <param name="hasContinue">
    /// Whether a saved run exists. CONTINUE is drawn only when it is; the frontend's highlight
    /// skips the entry too, so the two always agree about what is on the menu.
    /// </param>
    /// <param name="gardenBlooms">
    /// The garden the player has grown across finished runs, or zero for a first launch. It is
    /// set under the rule as a quiet line: a tally, not a score.
    /// </param>
    /// <remarks>
    /// The atmosphere behind this — the cave gradient, the breathing blooms and the drifting
    /// spores — is painted by the renderer first, so this method only sets type on top of it.
    /// Every size is derived from the window, because the frame is resizable: the wordmark is as
    /// wide as the window can hold, and the menu keeps its distance below it.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="font"/> is null.</exception>
    public static void Title(PixelFont font, int selectedItem, bool hasContinue = false, int gardenBlooms = 0)
    {
        ArgumentNullException.ThrowIfNull(font);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;
        var time = Raylib.GetTime();
        var breath = 0.74 + (Math.Sin(time * 1.5) * 0.26);

        var captionScale = width >= 760 ? 2 : 1;
        font.DrawCentered("A DESCENT IN THE DARK", centreX, (int)(height * 0.105f), captionScale, Dim);

        // One wordmark line, the second word carried in the cave's own light. The whole thing is
        // sized from the window so it fills a wide frame without crowding a narrow one.
        var wordScale = Math.Clamp(width / 96, 4, 9);
        var wordY = (int)(height * 0.145f);
        var wordmarkLeft = centreX - (PixelFont.MeasureWidth("LOST BLOOMS", wordScale) / 2);

        font.Draw("LOST", wordmarkLeft, wordY, wordScale, new Color(232, 248, 240, 255));
        font.Draw(
            "BLOOMS",
            wordmarkLeft + (5 * PixelFont.Advance * wordScale),
            wordY,
            wordScale,
            Fade(Glow, breath));

        // A pixel rule either side of a single bright seed, which is the title screen's one flourish.
        var ruleY = wordY + (PixelFont.LineHeight * wordScale) + 34;
        DrawTitleRule(centreX, ruleY, Glow);

        font.DrawCentered(
            "PICK THE BLOOMS. OPEN THE ARCH. DO NOT BE CAUGHT.",
            centreX,
            ruleY + 18,
            width >= 760 ? 2 : 1,
            Dim);

        if (gardenBlooms > 0)
        {
            font.DrawCentered($"THE GARDEN HOLDS {gardenBlooms} BLOOMS", centreX, ruleY + 44, 1, Fade(Glow, 0.7));
        }

        var menuScale = Math.Clamp(width / 260, 2, 4);
        var menuY = Math.Max(ruleY + 58, (int)(height * 0.54f));

        var rowStep = (menuScale * 10) + 14;
        var row = 0;

        DrawMenuItem(font, "DESCEND", centreX, menuY, selectedItem == 0, time, menuScale);
        row++;

        if (hasContinue)
        {
            DrawMenuItem(font, "CONTINUE", centreX, menuY + (rowStep * row), selectedItem == 1, time, menuScale);
            row++;
        }

        // The entries keep fixed numbers whether or not CONTINUE is drawn — DESCEND 0, CONTINUE 1,
        // TUTORIAL 2, CARDS 3, LEAVE 4 — because that is how the title's input numbers them: with
        // no save it skips 1 rather than renumbering. Only the row position closes the gap. The
        // highlight used to renumber as well, so on a fresh load it sat one row below the entry
        // actually selected: TUTORIAL could never light up, and pressing down appeared to jump
        // straight to CARDS.
        DrawMenuItem(font, "TUTORIAL", centreX, menuY + (rowStep * row), selectedItem == 2, time, menuScale);
        row++;

        DrawMenuItem(font, "CARDS", centreX, menuY + (rowStep * row), selectedItem == 3, time, menuScale);
        row++;

        DrawMenuItem(font, "LEAVE", centreX, menuY + (rowStep * row), selectedItem == 4, time, menuScale);

        font.DrawCentered(
            "W/S OR ARROWS: SELECT   ENTER: CONFIRM   ESC: LEAVE",
            centreX,
            height - 78,
            1,
            Dim);
        font.DrawCentered("COP3503H / GROUP 5", centreX, height - 44, 1, Fade(Dim, 0.62));
    }

    /// <summary>
    /// Draws the casino's roulette wheel, turning on the clock.
    /// </summary>
    /// <param name="centreX">The wheel's centre column.</param>
    /// <param name="centreY">The wheel's centre row.</param>
    /// <param name="radius">The wheel's outer radius in pixels.</param>
    /// <param name="time">Current time in seconds, which drives the spin.</param>
    /// <param name="resolved">Whether the card has been played, which slows the wheel to a stop.</param>
    /// <remarks>
    /// Twelve pockets in the house's two colours, a gold rim, and one pale ball running the other
    /// way. It is drawn from primitives so it costs nothing to compile and cannot drift from the
    /// card's palette.
    /// </remarks>
    private static void DrawRoulette(int centreX, int centreY, int radius, double time, bool resolved)
    {
        const int pockets = 12;
        const float pocketWidth = 360f / pockets;
        var spin = resolved ? time * 12.0 : time * 42.0;
        var centre = new Vector2(centreX, centreY);

        Raylib.DrawCircle(centreX, centreY, radius + 3, new Color(232, 198, 120, 235));

        for (var index = 0; index < pockets; index++)
        {
            var start = (float)(spin + (index * pocketWidth));
            var colour = (index % 2) == 0
                ? new Color(18, 26, 32, 255)
                : new Color(150, 52, 58, 255);

            Raylib.DrawCircleSector(centre, radius, start, start + pocketWidth - 1.5f, 8, colour);
        }

        Raylib.DrawCircle(centreX, centreY, radius * 0.30f, new Color(232, 198, 120, 255));
        Raylib.DrawCircle(centreX, centreY, (radius * 0.30f) - 2, new Color(24, 20, 16, 255));

        // The ball runs against the wheel, as a ball does.
        var ballAngle = -(time * (resolved ? 0.7 : 2.4));
        var ballRadius = radius * 0.74f;
        var ballX = centreX + (Math.Cos(ballAngle) * ballRadius);
        var ballY = centreY + (Math.Sin(ballAngle) * ballRadius);

        Raylib.DrawCircle((int)ballX, (int)ballY, 3.5f, new Color(250, 246, 226, 255));

        // The pointer at the top: wound left, point, right, which is the way Raylib keeps it.
        Raylib.DrawTriangle(
            new Vector2(centreX - 7, centreY - radius - 9),
            new Vector2(centreX, centreY - radius + 3),
            new Vector2(centreX + 7, centreY - radius - 9),
            new Color(250, 232, 178, 255));
    }

    /// <summary>
    /// Draws one title menu entry, in brackets when it is the highlighted one.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="label">The entry's label.</param>
    /// <param name="centreX">The centre column.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="selected">Whether the entry is highlighted.</param>
    /// <param name="time">Current time in seconds, for the pulse.</param>
    /// <param name="scale">The integer scale.</param>
    private static void DrawMenuItem(PixelFont font, string label, int centreX, int y, bool selected, double time, int scale)
    {
        if (selected)
        {
            // The highlight breathes, but never below 45%: the menu is the only thing to read.
            var pulse = 0.72 + (Math.Sin(time * 3.0) * 0.27);

            font.DrawCentered($"[ {label} ]", centreX, y, scale, Fade(Glow, pulse));
            return;
        }

        font.DrawCentered(label, centreX, y, scale, Fade(Dim, 0.72));
    }
}
