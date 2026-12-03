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
/// The guided tutorial's pages and the practice floor's overlay.
/// </summary>
public static partial class PixelCards
{
    /// <summary>
    /// Draws the interactive tutorial: the practice chamber's current instruction, and the card
    /// that ends the lesson.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="practice">The practice floor being played.</param>
    /// <param name="accent">The accent colour for the strip and the rule.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <remarks>
    /// The floor itself is drawn underneath by the pixel renderer; this only adds the line to read
    /// and replaces the footer's ability hints, which the practice floor deliberately does not
    /// have, with the keys it does use.
    /// </remarks>
    public static void Practice(PixelFont font, PracticeTutorial practice, Color accent)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(practice);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;
        var promptScale = width >= 760 ? 2 : 1;
        var lines = Wrap(practice.Prompt, promptScale, width - 64);
        var lineHeight = (PixelFont.LineHeight * promptScale) + 4;
        var stripHeight = 24 + (lines.Count * lineHeight) + 10;

        // The lesson sits at the foot of the chamber rather than over it: the HUD above the maze
        // carries the bloom count the lesson keeps talking about, and the cells stay readable.
        var footer = RaylibLayout.FooterHeight;
        var stripTop = height - footer - stripHeight;
        Raylib.DrawRectangle(0, stripTop, width, stripHeight, new Color(3, 12, 14, 234));
        Raylib.DrawRectangle(0, stripTop - 2, width, 2, Fade(accent, 0.75));
        font.DrawCentered("PRACTICE", centreX, stripTop + 8, 1, Glow);

        var y = stripTop + 24;

        foreach (var line in lines)
        {
            font.DrawCentered(line, centreX, y, promptScale, Text);
            y += lineHeight;
        }

        // The footer's ability hints are for the real floors: here the keys are the ones the
        // lesson uses, so the strip says exactly that. It is opaque so the real footer's hints
        // underneath do not show through it.
        Raylib.DrawRectangle(0, height - footer, width, footer, new Color(3, 12, 14, 255));
        font.DrawCentered(
            Fit(
                practice.IsComplete
                    ? "ENTER: BEGIN THE DESCENT   ESC: TITLE"
                    : FormattableString.Invariant(
                        $"STEP {Math.Min(practice.CompletedSteps + 1, PracticeTutorial.StepCount)} OF {PracticeTutorial.StepCount}   WASD / ARROWS: WALK   SHIFT: SPRINT   SPACE: BLINK   ESC: TITLE"),
                1,
                width - 24),
            centreX,
            height - (footer / 2) - (PixelFont.LineHeight / 2),
            1,
            practice.IsComplete ? accent : Dim);

        if (!practice.IsComplete)
        {
            return;
        }

        // The lesson is over: a panel over a room the player already cleared.
        var panelWidth = Math.Min(width - 64, 480);
        var panelHeight = 210;
        var left = centreX - (panelWidth / 2);
        var top = (height / 2) - (panelHeight / 2);

        Raylib.DrawRectangle(0, 0, width, height, new Color(2, 7, 9, 170));
        Raylib.DrawRectangle(left + 7, top + 7, panelWidth, panelHeight, new Color(0, 0, 0, 130));
        Raylib.DrawRectangle(left, top, panelWidth, panelHeight, new Color(4, 11, 13, 250));
        Frame(left, top, panelWidth, panelHeight, Fade(Glow, 0.55));
        Heading(font, "THE ARCH IS OPEN", centreX, top + 26, panelWidth - 48, Glow);

        var body = Wrap(practice.Prompt, 1, panelWidth - 40);
        var bodyY = top + 70;

        foreach (var line in body)
        {
            font.DrawCentered(line, centreX, bodyY, 1, Text);
            bodyY += 12;
        }

        Rule(centreX, top + panelHeight - 58, Glow);
        font.DrawCentered("ENTER: BEGIN THE DESCENT   ESC: TITLE", centreX, top + panelHeight - 42, 1, Dim);
    }

    /// <summary>
    /// Draws one page of the guided tutorial.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="pageIndex">The page to draw, clamped into the tutorial.</param>
    /// <param name="accent">The accent colour for the page's rule and key line.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="font"/> is null.</exception>
    /// <remarks>
    /// The tutorial is a book, not a simulation: each page states one idea, then names the exact
    /// key that does it. The dots at the foot are the page count, so a player always knows how
    /// much explaining is left before they can descend.
    /// </remarks>
    public static void DrawTutorial(PixelFont font, int pageIndex, Color accent)
    {
        ArgumentNullException.ThrowIfNull(font);

        var page = Tutorial.Page(pageIndex);
        var pageNumber = Math.Clamp(pageIndex, 0, Tutorial.PageCount - 1);
        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;

        Begin(width, height);

        font.DrawCentered(page.Caption, centreX, 32, 1, Glow);
        Heading(font, page.Title, centreX, 52, width - 72, accent);
        Rule(centreX, 94, accent);

        var lineScale = width >= 680 ? 2 : 1;
        var lineHeight = (PixelFont.LineHeight * lineScale) + 12;
        var y = 118;

        foreach (var line in page.Lines)
        {
            foreach (var row in Wrap(line, lineScale, width - 96))
            {
                font.DrawCentered(row, centreX, y, lineScale, Text);
                y += lineHeight;
            }

            y += 10;
        }

        if (page.Keys.Length > 0)
        {
            var keysY = Math.Max(y + 8, height - 142);

            Raylib.DrawRectangle(
                centreX - Math.Min(width - 80, 340),
                keysY - 10,
                Math.Min(width - 80, 340) * 2,
                2,
                Fade(accent, 0.5));

            foreach (var row in Wrap(page.Keys, 1, width - 80))
            {
                font.DrawCentered(row, centreX, keysY, 1, accent);
                keysY += PixelFont.LineHeight + 4;
            }
        }

        // The page dots: one small mark per page, the current one bright.
        var dots = Tutorial.PageCount;
        const int DotsGap = 10;
        var dotsWidth = (dots * DotsGap) - (DotsGap - 4);
        var dotX = centreX - (dotsWidth / 2);
        var dotY = height - 84;

        for (var index = 0; index < dots; index++)
        {
            Raylib.DrawRectangle(
                dotX + (index * DotsGap),
                dotY,
                4,
                4,
                index == pageNumber ? accent : Fade(Dim, 0.45));
        }

        font.DrawCentered(
            FormattableString.Invariant($"PAGE {pageNumber + 1} OF {Tutorial.PageCount}"),
            centreX,
            height - 66,
            1,
            Dim);

        // The guide is read one page at a time, but the last page is the offer to walk the loop:
        // the prompt says so there, and P does it from any page.
        var promptScale = width >= 900 ? 2 : 1;
        var prompt = pageNumber >= Tutorial.PageCount - 1
            ? "ENTER: PRACTISE THE BASICS   ESC: TITLE"
            : "ENTER: NEXT PAGE   A / D: PAGE   P: PRACTISE   ESC: TITLE";

        font.DrawCentered(Fit(prompt, promptScale, width - 24), centreX, height - 44, promptScale, Text);
    }
}
