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
/// The floor's own cards: the intro before play, the cleared card after it, the run summary and the caught card.
/// </summary>
public static partial class PixelCards
{
    /// <summary>Draws the card shown before a floor begins.</summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="floor">The floor about to start.</param>
    /// <param name="floorCount">How many floors the run has.</param>
    /// <param name="accent">The floor's accent colour.</param>
    /// <param name="conditions">The descent conditions in force, or an empty list.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static void FloorIntro(
        PixelFont font,
        FloorDefinition floor,
        int floorCount,
        Color accent,
        IReadOnlyList<DescentCondition> conditions)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(floor);
        ArgumentNullException.ThrowIfNull(conditions);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreY = height / 2;

        Begin(width, height);

        // Every floor announces itself with its own mark and palette before it says its name:
        // the emblem is what a returning player recognises from a screenshot.
        var style = FloorStyleCatalog.For(floor.ThemeId);

        FloorEmblem.DrawCentered(floor.ThemeId, width / 2, centreY - 156, 4, accent);
        DrawPaletteStrip(style, width / 2, centreY - 114);

        font.DrawCentered(
            FormattableString.Invariant($"FLOOR {floor.Number} OF {floorCount}"),
            width / 2,
            centreY - 100,
            2,
            Dim);

        Heading(font, floor.Name.ToUpperInvariant(), width / 2, centreY - 68, width - 96, accent);

        if (floor.Gimmick is { Length: > 0 } gimmick)
        {
            font.DrawCentered(Fit(gimmick.ToUpperInvariant(), 2, width - 96), width / 2, centreY - 40, 2, Dim);
        }

        if (conditions.Count > 0)
        {
            font.DrawCentered(
                Fit(DescentConditionCatalog.Line(conditions), 1, width - 64),
                width / 2,
                centreY - 18,
                1,
                accent);
        }

        Rule(width / 2, centreY + 4, accent);
        font.DrawCentered("DESCEND", width / 2, centreY + 20, 2, Text);
        font.DrawCentered("ENTER / SPACE: BEGIN", width / 2, centreY + 52, 2, Dim);
    }

    /// <summary>Draws the page shown when a floor's exit is reached.</summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="floor">The floor that was cleared.</param>
    /// <param name="hearts">Hearts the player still has.</param>
    /// <param name="accent">The floor's accent colour.</param>
    /// <param name="page">The floor's page of the gardener's book.</param>
    /// <param name="moodLine">
    /// The line the gardener adds when the run is in a particular state, or <see langword="null"/>.
    /// </param>
    /// <param name="garden">How many blooms the garden is worth so far.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <remarks>
    /// <para>
    /// This is a page, not a HUD line: a full-window panel with a double frame, the chapter's
    /// title at heading size and the prose at two pixels per glyph. The old card drew the story at
    /// one pixel per glyph under a row of hearts, which on a laptop was the smallest text on the
    /// screen — the story was there, but nobody could read it.
    /// </para>
    /// <para>
    /// The layout is measured from the panel rather than pinned to the window's centre, so a
    /// resized frame grows the margins instead of pushing the footer off the bottom.
    /// </para>
    /// </remarks>
    public static void FloorCleared(
        PixelFont font,
        FloorDefinition floor,
        int hearts,
        Color accent,
        StoryPage page,
        string? moodLine,
        int garden)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(floor);
        ArgumentNullException.ThrowIfNull(page);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();

        Begin(width, height);

        var panel = PagePanel(width, height, accent);
        var centreX = width / 2;
        var panelLeft = (int)panel.X;
        var panelTop = (int)panel.Y;
        var panelWidth = (int)panel.Width;
        var panelHeight = (int)panel.Height;
        var innerWidth = panelWidth - 64;
        var top = panelTop + 22;

        font.DrawCentered(
            FormattableString.Invariant($"FLOOR {floor.Number} CLEARED"),
            centreX,
            top,
            1,
            Dim);

        var pageNumber = FormattableString.Invariant($"PAGE {page.FloorNumber}");
        font.Draw(pageNumber, panelLeft + panelWidth - 30 - PixelFont.MeasureWidth(pageNumber, 1), top, 1, Fade(accent, 0.7));

        top += PixelFont.LineHeight + 14;

        // The chapter title is the page's identity, so it takes heading size and only drops a
        // step for a title that would run off the panel.
        var titleScale = 3;
        while (titleScale > 2 && PixelFont.MeasureWidth(page.Title, titleScale) > innerWidth)
        {
            titleScale--;
        }

        font.DrawCentered(page.Title, centreX, top, titleScale, accent);
        top += (PixelFont.LineHeight * titleScale) + 12;

        DrawTitleRule(centreX, top, Fade(accent, 0.8));
        top += 26;

        // The prose is the point: two pixels per glyph whenever the panel can hold a sentence at
        // that size, wrapped to the panel rather than clipped.
        var lineScale = innerWidth >= 380 ? 2 : 1;
        var lineHeight = (PixelFont.LineHeight * lineScale) + 7;

        foreach (var line in page.Lines)
        {
            foreach (var row in Wrap(line, lineScale, innerWidth))
            {
                font.DrawCentered(row, centreX, top, lineScale, Text);
                top += lineHeight;
            }
        }

        if (moodLine is not null)
        {
            top += 4;
            font.DrawCentered(Fit(moodLine, 1, innerWidth), centreX, top, 1, Dim);
            top += PixelFont.LineHeight + 8;
        }

        top += 8;
        DrawGarden(centreX, top, garden, accent, Glow);
        top += 20;

        font.DrawCentered(
            Fit(FormattableString.Invariant($"GARDEN {garden}   HEARTS {hearts}"), 1, innerWidth),
            centreX,
            top,
            1,
            Fade(accent, 0.75));

        Rule(centreX, panelTop + panelHeight - 74, accent);
        font.DrawCentered(
            "ENTER: TURN THE PAGE",
            centreX,
            panelTop + panelHeight - 56,
            2,
            Text);
    }

    /// <summary>
    /// Draws the garden: one small bloom for every bloom picked this run, plus one for every page
    /// turned.
    /// </summary>
    /// <param name="centreX">The centre column.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="count">How many marks to draw.</param>
    /// <param name="accent">The marks' colour.</param>
    /// <param name="highlight">The colour of every fifth mark, so the row can be counted.</param>
    /// <remarks>
    /// It is a strip rather than a number because the strip is what grows: by the Deep it is the
    /// widest thing on the card, and it exists only in this run. Past the window's width the row
    /// stops growing instead of wrapping, so a long run cannot push the card's footer off screen.
    /// </remarks>
    private static void DrawGarden(int centreX, int y, int count, Color accent, Color highlight)
    {
        const int Mark = 4;
        const int Gap = 3;
        const int MaxMarks = 64;

        if (count <= 0)
        {
            return;
        }

        var shown = Math.Min(count, MaxMarks);
        var rowWidth = (shown * (Mark + Gap)) - Gap;
        var x = centreX - (rowWidth / 2);

        for (var index = 0; index < shown; index++)
        {
            Raylib.DrawRectangle(
                x + (index * (Mark + Gap)),
                y,
                Mark,
                Mark,
                (index % 5) == 4 ? highlight : accent);
        }
    }

    /// <summary>Draws the run summary after the last floor.</summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="floorCount">How many floors the run had.</param>
    /// <param name="hearts">Hearts the player finished with.</param>
    /// <param name="accent">The final floor's accent colour.</param>
    /// <param name="themeId">The final floor's theme, whose emblem and palette close the run.</param>
    /// <param name="garden">How many blooms the run's garden came to.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <remarks>
    /// The garden is the run's only score: every bloom picked and every page turned, drawn as a
    /// strip that will not exist once the window closes. It is not an unlock and it is not saved.
    /// </remarks>
    public static void RunComplete(
        PixelFont font,
        int floorCount,
        int hearts,
        Color accent,
        string themeId,
        int garden)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(themeId);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreY = height / 2;

        Begin(width, height);

        FloorEmblem.DrawCentered(themeId, width / 2, centreY - 164, 4, accent);
        DrawPaletteStrip(FloorStyleCatalog.For(themeId), width / 2, centreY - 122);

        Heading(font, "YOU ESCAPED", width / 2, centreY - 104, width - 96, accent);
        font.DrawCentered("THE DEPTHS", width / 2, centreY - 62, 2, Dim);
        font.DrawCentered(
            FormattableString.Invariant($"{floorCount} FLOORS CLEARED"),
            width / 2,
            centreY - 30,
            2,
            Text);
        DrawHearts(font, width / 2, centreY + 2, hearts);
        DrawGarden(width / 2, centreY + 24, garden, accent, Glow);
        Rule(width / 2, centreY + 48, accent);
        font.DrawCentered("R / ENTER: NEW RUN      ESC: QUIT", width / 2, centreY + 64, 2, Dim);
    }

    /// <summary>Draws the card shown when the killer catches the player.</summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="floorNumber">The floor the run ended on, one-based.</param>
    /// <param name="floorCount">How many floors the run had.</param>
    /// <param name="floorName">The name of the floor the run ended on.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="font"/> or <paramref name="floorName"/> is null.</exception>
    /// <remarks>
    /// A lost run has to say how far it got: the floor reached is the score, so it is the one
    /// number on the card and it is drawn larger than the heading's own supporting line. The
    /// floor's name sits under it so the run ends on a place, not just a count.
    /// </remarks>
    public static void Caught(PixelFont font, int floorNumber, int floorCount, string floorName)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(floorName);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreY = height / 2;

        Begin(width, height);

        Heading(font, "THE THING FOUND YOU", width / 2, centreY - 74, width - 96, Danger);
        font.DrawCentered("YOU MADE IT TO", width / 2, centreY - 28, 2, Dim);
        font.DrawCentered(
            FormattableString.Invariant($"FLOOR {floorNumber} OF {floorCount}"),
            width / 2,
            centreY - 4,
            3,
            Text);
        font.DrawCentered(Fit(floorName.ToUpperInvariant(), 2, width - 96), width / 2, centreY + 28, 2, Dim);
        Rule(width / 2, centreY + 58, Danger);
        font.DrawCentered("R / ENTER: NEW RUN      ESC: QUIT", width / 2, centreY + 74, 2, Dim);
    }
}
