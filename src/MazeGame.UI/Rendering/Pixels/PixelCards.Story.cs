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
/// The narrative screens: the gardener's Echo and the relic card that names what an altar gave.
/// </summary>
public static partial class PixelCards
{
    /// <summary>
    /// Draws the Echo's card: the gardener's voice, read in the dark with the hunt held still.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="title">The page title, which names the floor's chapter.</param>
    /// <param name="lines">The lines to read, the last of which teaches the floor's rule.</param>
    /// <param name="accent">The floor's accent colour.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <remarks>
    /// The card is deliberately plain: this is a voice, not a menu. It never offers a choice and
    /// it never has a price, because an interaction that can kill you without a decision is the one
    /// thing the grammar forbids.
    /// </remarks>
    public static void Echo(PixelFont font, string title, IReadOnlyList<string> lines, Color accent)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(lines);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;

        Begin(width, height);

        var panel = PagePanel(width, height, accent);
        var panelTop = (int)panel.Y;
        var panelHeight = (int)panel.Height;
        var innerWidth = (int)panel.Width - 64;
        var top = panelTop + 26;

        font.DrawCentered("THE ECHO", centreX, top, 1, Glow);
        top += PixelFont.LineHeight + 16;

        var titleScale = 3;
        while (titleScale > 2 && PixelFont.MeasureWidth(title, titleScale) > innerWidth)
        {
            titleScale--;
        }

        font.DrawCentered(title, centreX, top, titleScale, accent);
        top += (PixelFont.LineHeight * titleScale) + 12;

        DrawTitleRule(centreX, top, Fade(accent, 0.8));
        top += 26;

        var lineScale = innerWidth >= 380 ? 2 : 1;
        var lineHeight = (PixelFont.LineHeight * lineScale) + 8;

        foreach (var line in lines)
        {
            foreach (var row in Wrap(line, lineScale, innerWidth))
            {
                font.DrawCentered(row, centreX, top, lineScale, Text);
                top += lineHeight;
            }
        }

        top += 6;

        // What the Echo actually gives, in the one place the player is already reading. A story
        // beat that only speaks is a cutscene; this one leaves a heart in the hand.
        font.DrawCentered("IT WARMS YOU: ONE HEART", centreX, top, 1, Glow);
        top += PixelFont.LineHeight + 10;

        Rule(centreX, panelTop + panelHeight - 74, accent);
        font.DrawCentered("ENTER: LET GO", centreX, panelTop + panelHeight - 56, 2, Text);
    }

    /// <summary>
    /// Draws the card shown the moment an altar's relic is taken: a gem, its family, its name and
    /// the promise it makes for the rest of the run.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="kind">The relic that was taken.</param>
    /// <param name="accent">The floor's accent colour.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="font"/> is null.</exception>
    /// <remarks>
    /// The floor is frozen while this is up, for the same reason the Echo is: a relic changes the
    /// run, not the floor, so the player should read what they gained before the hunt resumes. The
    /// gem's colour is the relic's family, which is also the colour it wears on the run details
    /// card, so the two read as the same thing.
    /// </remarks>
    public static void RelicFound(PixelFont font, RelicKind kind, Color accent)
    {
        ArgumentNullException.ThrowIfNull(font);

        var card = RelicCatalog.CardFor(kind);
        var tint = PixelRenderer.RelicTint(kind);
        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;
        var panelWidth = Math.Min(width - 64, 520);
        const int panelHeight = 330;
        var left = centreX - (panelWidth / 2);
        var top = (height / 2) - (panelHeight / 2);

        Begin(width, height);

        Raylib.DrawRectangle(0, 0, width, height, new Color(2, 7, 9, 208));
        Raylib.DrawRectangle(left + 7, top + 7, panelWidth, panelHeight, new Color(0, 0, 0, 140));
        Raylib.DrawRectangle(left, top, panelWidth, panelHeight, new Color(4, 11, 13, 250));
        Frame(left, top, panelWidth, panelHeight, Fade(tint, 0.7));
        Frame(left + 4, top + 4, panelWidth - 8, panelHeight - 8, Fade(tint, 0.2));
        Raylib.DrawRectangle(left, top, panelWidth, 2, Fade(tint, 0.95));

        // The gem is drawn from the same three rectangles the floor's altar uses, so the card
        // points back at the thing the player just touched.
        var gemY = top + 42;
        Raylib.DrawCircle(centreX, gemY, 20.0f, Fade(tint, 0.14));
        Raylib.DrawCircle(centreX, gemY, 12.0f, Fade(tint, 0.24));
        Raylib.DrawRectangle(centreX - 5, gemY - 10, 10, 10, tint);
        Raylib.DrawRectangle(centreX - 8, gemY - 4, 16, 7, tint);
        Raylib.DrawRectangle(centreX - 5, gemY + 3, 10, 5, tint);

        font.DrawCentered(
            $"RELIC FOUND - {RelicCatalog.RarityOf(kind).ToString().ToUpperInvariant()}",
            centreX,
            top + 72,
            1,
            Fade(tint, 1.0));
        Heading(font, card.Name.ToUpperInvariant(), centreX, top + 92, panelWidth - 48, accent);
        font.DrawCentered(
            Fit($"{FamilyWord(kind)} - KEPT FOR THE REST OF THE RUN", 1, panelWidth - 40),
            centreX,
            top + 140,
            1,
            Dim);

        Rule(centreX, top + 160, tint);

        var lines = Wrap(card.FaceText, 2, panelWidth - 72);

        for (var index = 0; index < lines.Count && index < 3; index++)
        {
            font.DrawCentered(lines[index], centreX, top + 180 + (index * 22), 2, Text);
        }

        Rule(centreX, top + panelHeight - 62, tint);
        font.DrawCentered(
            Fit("ENTER / SPACE: CONTINUE", 2, panelWidth - 24),
            centreX,
            top + panelHeight - 46,
            2,
            Text);
    }
}
