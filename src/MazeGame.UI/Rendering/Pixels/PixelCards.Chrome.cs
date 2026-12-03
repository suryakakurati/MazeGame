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
/// The shared chrome every card is built from: the backdrop, the framed page, the heading rule, the hearts row, the palette strip, and the text measuring that keeps type inside its box.
/// </summary>
public static partial class PixelCards
{
    /// <summary>
    /// Draws a heading at the largest integer scale that fits the card.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="text">The heading.</param>
    /// <param name="centreX">The centre column.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="maxWidth">The widest the heading may draw.</param>
    /// <param name="colour">The heading's colour.</param>
    /// <remarks>
    /// A floor can be named anything, and a name that runs off the window would be worse than a
    /// slightly smaller one. Three steps is enough: 4 is the designed size, 2 is the smallest that
    /// still reads like a title.
    /// </remarks>
    private static void Heading(PixelFont font, string text, int centreX, int y, int maxWidth, Color colour)
    {
        var scale = 4;

        while (scale > 2 && PixelFont.MeasureWidth(text, scale) > maxWidth)
        {
            scale--;
        }

        font.DrawCentered(text, centreX, y, scale, colour);
    }

    /// <summary>Draws a row of hearts centred on <paramref name="centreX"/>.</summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="centreX">The centre column.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="hearts">How many hearts to show.</param>
    private static void DrawHearts(PixelFont font, int centreX, int y, int hearts)
    {
        const int scale = 3;
        const int gap = 4;
        const int shown = 8;
        var count = Math.Clamp(hearts, 0, shown);
        var icon = PixelFont.IconSize * scale;

        if (count == 0)
        {
            font.DrawCentered("NO HEARTS LEFT", centreX, y, 2, Dim);
            return;
        }

        var total = (count * icon) + ((count - 1) * gap);
        var x = centreX - (total / 2);

        for (var index = 0; index < count; index++)
        {
            font.DrawIcon("heart-full", x + (index * (icon + gap)), y, scale, Color.White);
        }

        if (hearts > shown)
        {
            font.Draw(
                FormattableString.Invariant($"+{hearts - shown}"),
                centreX + (total / 2) + gap,
                y,
                2,
                Dim);
        }
    }

    /// <summary>Paints the dimmed backdrop that every card sits on.</summary>
    /// <param name="width">The window's width.</param>
    /// <param name="height">The window's height.</param>
    private static void Begin(int width, int height) =>
        Raylib.DrawRectangle(0, 0, width, height, Backdrop);

    /// <summary>
    /// Paints the full-window page a cleared floor turns: a dark sheet inside a double frame, with
    /// a shadow so it reads as a pop-up rather than as a second HUD strip.
    /// </summary>
    /// <param name="width">The window's width.</param>
    /// <param name="height">The window's height.</param>
    /// <param name="accent">The floor's accent colour.</param>
    /// <returns>The page's inner rectangle.</returns>
    private static Rectangle PagePanel(int width, int height, Color accent)
    {
        var margin = Math.Clamp(width / 18, 18, 56);
        var left = margin;
        var top = margin;
        var panelWidth = width - (2 * margin);
        var panelHeight = height - (2 * margin);

        Raylib.DrawRectangle(left + 7, top + 7, panelWidth, panelHeight, new Color(0, 0, 0, 120));
        Raylib.DrawRectangle(left, top, panelWidth, panelHeight, new Color(4, 11, 13, 250));

        Frame(left, top, panelWidth, panelHeight, Fade(accent, 0.62));
        Frame(left + 4, top + 4, panelWidth - 8, panelHeight - 8, Fade(accent, 0.22));
        Raylib.DrawRectangle(left, top, panelWidth, 2, Fade(accent, 0.9));
        Raylib.DrawRectangle(left, top + panelHeight - 2, panelWidth, 2, Fade(accent, 0.9));

        return new Rectangle(left, top, panelWidth, panelHeight);
    }

    /// <summary>
    /// Draws five small colour blocks that summarise the floor's look: accent, weather, fog and
    /// the two ends of its light. It is the quickest possible glance at what a floor is made of.
    /// </summary>
    /// <param name="style">The floor's style.</param>
    /// <param name="centreX">The centre column.</param>
    /// <param name="y">The top edge.</param>
    private static void DrawPaletteStrip(FloorStyle style, int centreX, int y)
    {
        const int cell = 8;
        const int gap = 4;
        const int count = 5;
        var total = (count * cell) + ((count - 1) * gap);
        var left = centreX - (total / 2);

        var colours = new[]
        {
            style.Accent,
            style.AmbientColor,
            style.Fog,
            FloorStyle.Hsl(style.AccentHue, 0.40, 0.32),
            style.LightTint,
        };

        for (var index = 0; index < count; index++)
        {
            Raylib.DrawRectangle(left + (index * (cell + gap)), y, cell, 4, colours[index]);
        }
    }

    /// <summary>
    /// Draws the title's rule: a dotted pixel line either side of one bright seed.
    /// </summary>
    /// <param name="centreX">The centre column.</param>
    /// <param name="y">The row to draw on.</param>
    /// <param name="colour">The rule's colour.</param>
    private static void DrawTitleRule(int centreX, int y, Color colour)
    {
        const int dash = 7;
        const int gap = 5;
        const int dashes = 9;
        var span = (dashes * dash) + ((dashes - 1) * gap);
        var left = centreX - (span / 2);

        for (var index = 0; index < dashes; index++)
        {
            var x = left + (index * (dash + gap));
            var fade = 0.35 + (0.65 * (1.0 - (Math.Abs((dashes - 1) / 2.0 - index) / (dashes / 2.0))));

            Raylib.DrawRectangle(x, y, dash, 2, Fade(colour, fade));
        }

        Raylib.DrawRectangle(centreX - 2, y - 3, 5, 7, new Color(232, 255, 246, 255));
    }

    /// <summary>Draws a one-pixel frame one pixel inside the given rectangle.</summary>
    /// <param name="left">Left edge.</param>
    /// <param name="top">Top edge.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <param name="colour">The frame's colour.</param>
    private static void Frame(int left, int top, int width, int height, Color colour)
    {
        Raylib.DrawRectangle(left, top, width, 1, colour);
        Raylib.DrawRectangle(left, top + height - 1, width, 1, colour);
        Raylib.DrawRectangle(left, top, 1, height, colour);
        Raylib.DrawRectangle(left + width - 1, top, 1, height, colour);
    }

    /// <summary>
    /// Splits <paramref name="text"/> into lines that fit <paramref name="maxWidth"/>, breaking
    /// between words and hard-splitting a word that is wider than a whole line.
    /// </summary>
    /// <param name="text">The text to wrap.</param>
    /// <param name="scale">The scale it will be drawn at.</param>
    /// <param name="maxWidth">The widest a line may draw.</param>
    /// <returns>The lines, in order.</returns>
    private static List<string> Wrap(string text, int scale, int maxWidth)
    {
        var lines = new List<string>();
        var line = string.Empty;
        var perLine = CharsPerLine(scale, maxWidth);

        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = line.Length == 0 ? word : $"{line} {word}";

            if (candidate.Length <= perLine)
            {
                line = candidate;
                continue;
            }

            if (line.Length > 0)
            {
                lines.Add(line);
                line = word;
                continue;
            }

            // A single word longer than a whole line is broken rather than left to overflow.
            lines.Add(word[..perLine]);
            line = word[perLine..];
        }

        if (line.Length > 0)
        {
            lines.Add(line);
        }

        return lines;
    }

    /// <summary>
    /// Returns <paramref name="text"/> cut to fit <paramref name="maxWidth"/> at
    /// <paramref name="scale"/>, with an ellipsis when anything was dropped.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="scale">The scale it will be drawn at.</param>
    /// <param name="maxWidth">The widest it may draw.</param>
    /// <returns>The text, possibly shortened.</returns>
    private static string Fit(string text, int scale, int maxWidth)
    {
        if (text.Length == 0 || PixelFont.MeasureWidth(text, scale) <= maxWidth)
        {
            return text;
        }

        var perLine = CharsPerLine(scale, maxWidth);

        return perLine <= 3 ? text[..perLine] : $"{text[..(perLine - 3)].TrimEnd(' ', '.', ',')}...";
    }

    /// <summary>
    /// Returns how many glyphs fit in <paramref name="maxWidth"/> at <paramref name="scale"/>.
    /// </summary>
    /// <param name="scale">The integer scale.</param>
    /// <param name="maxWidth">The available width in pixels.</param>
    /// <returns>At least one character.</returns>
    /// <remarks>
    /// <see cref="PixelFont.MeasureWidth"/> reports <c>(length * advance - 1) * scale</c>, because
    /// the trailing gap is not drawn. Inverting that exactly is what keeps a wrapped line from
    /// overflowing by one glyph, which is the difference between a card that looks set and one
    /// that looks broken.
    /// </remarks>
    private static int CharsPerLine(int scale, int maxWidth) =>
        Math.Max(1, ((maxWidth / scale) + 1) / PixelFont.Advance);

    /// <summary>Returns <paramref name="colour"/> multiplied to <paramref name="alpha"/> (0 to 1).</summary>
    /// <param name="colour">The source colour.</param>
    /// <param name="alpha">The multiplier.</param>
    private static Color Fade(Color colour, double alpha) =>
        new(colour.R, colour.G, colour.B, (byte)Math.Clamp(alpha * 255, 0, 255));

    /// <summary>Draws the two-pixel rule under a heading.</summary>
    /// <param name="centreX">The centre column.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="accent">The rule's colour.</param>
    private static void Rule(int centreX, int y, Color accent)
    {
        const int halfWidth = 120;

        Raylib.DrawRectangle(
            centreX - halfWidth,
            y,
            halfWidth * 2,
            2,
            new Color(accent.R, accent.G, accent.B, (byte)150));
    }
}
