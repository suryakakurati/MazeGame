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
/// The pause menu, the run details page that lists what the run is carrying, and the card catalog.
/// </summary>
public static partial class PixelCards
{
    /// <summary>
    /// Draws the pause menu over a frozen floor: continue, read the cards, save and leave, or
    /// abandon the run.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="selectedItem">
    /// The highlighted entry (0 = continue, 1 = cards, 2 = save and quit, 3 = abandon run).
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="font"/> is null.</exception>
    /// <remarks>
    /// The world is still drawn underneath, dimmed rather than replaced: the pause is a hold on
    /// this floor, not another screen, so the player can see where they left off. SAVE &amp; QUIT
    /// and ABANDON RUN both return to the title and differ only in whether the save survives, so
    /// the two are named apart rather than left to be told apart after the fact.
    /// </remarks>
    public static void Pause(PixelFont font, int selectedItem)
    {
        ArgumentNullException.ThrowIfNull(font);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;
        var panelWidth = Math.Min(width - 64, 420);
        var panelHeight = 392;
        var left = centreX - (panelWidth / 2);
        var top = (height / 2) - (panelHeight / 2);
        var time = Raylib.GetTime();

        Raylib.DrawRectangle(0, 0, width, height, new Color(2, 7, 9, 196));
        Raylib.DrawRectangle(left + 7, top + 7, panelWidth, panelHeight, new Color(0, 0, 0, 130));
        Raylib.DrawRectangle(left, top, panelWidth, panelHeight, new Color(4, 11, 13, 250));
        Frame(left, top, panelWidth, panelHeight, Fade(Glow, 0.55));
        Frame(left + 4, top + 4, panelWidth - 8, panelHeight - 8, Fade(Glow, 0.18));
        Raylib.DrawRectangle(left, top, panelWidth, 2, Fade(Glow, 0.9));

        font.DrawCentered("PAUSED", centreX, top + 26, 3, Glow);
        font.DrawCentered("THE DARK WAITS", centreX, top + 66, 1, Dim);

        DrawMenuItem(font, "CONTINUE", centreX, top + 100, selectedItem == 0, time, 3);
        DrawMenuItem(font, "RUN DETAILS", centreX, top + 142, selectedItem == 1, time, 3);
        DrawMenuItem(font, "CARDS", centreX, top + 184, selectedItem == 2, time, 3);
        DrawMenuItem(font, "SAVE & QUIT", centreX, top + 226, selectedItem == 3, time, 3);
        DrawMenuItem(font, "ABANDON RUN", centreX, top + 268, selectedItem == 4, time, 3);

        Rule(centreX, top + panelHeight - 62, Glow);
        font.DrawCentered(
            Fit("W/S: SELECT   ENTER: CONFIRM   ESC: RESUME", 1, panelWidth - 24),
            centreX,
            top + panelHeight - 46,
            1,
            Text);
    }

    /// <summary>
    /// Draws the run details card: what the run is, and every card and relic it is carrying.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="campaign">The run to describe.</param>
    /// <param name="scroll">The first carried item to draw, clamped to the list.</param>
    /// <param name="accent">The floor's accent colour.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <remarks>
    /// The pause menu names the floor and the hearts; this is the page that says why the run plays
    /// the way it does. A relic is tagged as a relic rather than folded in with the drafted cards,
    /// because the player earned it by walking to an altar rather than by paying a card's price.
    /// </remarks>
    public static void RunDetails(PixelFont font, Campaign campaign, int scroll, Color accent)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(campaign);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;
        const int left = 32;
        const int rowHeight = 50;
        var right = width - left;
        const int top = 152;
        var visible = Math.Max(1, (height - top - 92) / rowHeight);
        var carried = campaign.Modifiers.Cards;
        var maxScroll = Math.Max(0, carried.Count - visible);
        var first = Math.Clamp(scroll, 0, maxScroll);
        var last = Math.Min(carried.Count, first + visible);
        var relics = 0;

        foreach (var held in carried)
        {
            if (RelicCatalog.ById(held.Id) is not null)
            {
                relics++;
            }
        }

        Begin(width, height);

        font.DrawCentered("THE RUN", centreX, 22, 1, Glow);
        Heading(font, "WHAT YOU CARRY", centreX, 38, width - 72, accent);
        font.DrawCentered(
            FormattableString.Invariant(
                $"FLOOR {campaign.FloorNumber:00} / {campaign.FloorCount:00}   HEARTS {campaign.Hearts}   BLOOMS {campaign.BloomsPicked}   GARDEN {campaign.GardenCount}   RELICS {relics}"),
            centreX,
            88,
            1,
            Dim);
        font.DrawCentered(
            Fit(campaign.Modifiers.Describe(), 1, width - 72),
            centreX,
            104,
            1,
            Text);

        var conditions = DescentConditionCatalog.Line(campaign.ActiveConditions);
        var rule = conditions.Length > 0
            ? conditions
            : campaign.CurrentFloor.Gimmick ?? string.Empty;

        if (rule.Length > 0)
        {
            font.DrawCentered(Fit(rule, 1, width - 72), centreX, 120, 1, Fade(accent, 1.0));
        }

        Rule(centreX, 140, accent);

        if (carried.Count == 0)
        {
            font.DrawCentered("NOTHING YET - THE FIRST DRAFT IS STILL AHEAD", centreX, top + 40, 2, Dim);
        }

        for (var row = first; row < last; row++)
        {
            var held = carried[row];
            var y = top + ((row - first) * rowHeight);
            var relic = RelicCatalog.KindOf(held.Id);
            var tag = relic is null ? TierWord(held.Tier) : "RELIC";
            var tagColor = relic is { } kind ? PixelRenderer.RelicTint(kind) : TierColor(held.Tier);

            font.Draw(Fit(held.Name.ToUpperInvariant(), 2, right - left - 96), left, y, 2, Text);
            font.Draw(tag, right - PixelFont.MeasureWidth(tag, 1), y + 4, 1, tagColor);

            var lines = Wrap(held.FaceText, 1, right - left);

            for (var line = 0; line < lines.Count && line < 2; line++)
            {
                var text = line == 1 && lines.Count > 2 ? $"{lines[line]} ..." : lines[line];
                font.Draw(Fit(text, 1, right - left), left, y + 20 + (line * 11), 1, Dim);
            }

            Raylib.DrawRectangle(left, y + rowHeight - 3, right - left, 1, Fade(Dim, 0.16));
        }

        if (carried.Count > 0)
        {
            font.DrawCentered(
                FormattableString.Invariant($"ITEMS {first + 1}-{last} OF {carried.Count}"),
                centreX,
                height - 62,
                1,
                Dim);
        }

        font.DrawCentered(
            Fit("W/S OR ARROWS: SCROLL   ESC: BACK", width >= 700 ? 2 : 1, width - 24),
            centreX,
            height - 38,
            width >= 700 ? 2 : 1,
            Text);
    }

    /// <summary>
    /// Draws the card codex: every shipped card, its rarity and its trade, one scrolling row each.
    /// </summary>
    /// <param name="font">The loaded font.</param>
    /// <param name="scroll">The first row to draw, clamped to the catalog.</param>
    /// <param name="accent">The accent colour for the heading and the rule.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="font"/> is null.</exception>
    /// <remarks>
    /// The catalog is the game's whole bargain, so it is readable in one place rather than only
    /// when a draft happens to offer a card: a row is a name, its tier on the right, and the same
    /// sentence the card's own face carries. The rows are in catalog order, which is tier order,
    /// so the super-rare is the last row.
    /// </remarks>
    public static void Codex(PixelFont font, int scroll, Color accent)
    {
        ArgumentNullException.ThrowIfNull(font);

        var width = Raylib.GetScreenWidth();
        var height = Raylib.GetScreenHeight();
        var centreX = width / 2;
        var cards = CardCatalog.All;
        const int left = 32;
        const int rowHeight = 48;
        var right = width - left;
        var top = 118;
        var visible = Math.Max(1, (height - top - 74) / rowHeight);
        var maxScroll = Math.Max(0, cards.Count - visible);
        var first = Math.Clamp(scroll, 0, maxScroll);
        var last = Math.Min(cards.Count, first + visible);

        Begin(width, height);

        font.DrawCentered("THE CATALOG", centreX, 26, 1, Glow);
        Heading(font, "EVERY CARD", centreX, 44, width - 72, accent);
        font.DrawCentered("COMMON, UNCOMMON, RARE - AND ONE SUPER RARE", centreX, 92, 1, Dim);
        Rule(centreX, 108, accent);

        for (var row = first; row < last; row++)
        {
            var card = cards[row];
            var y = top + ((row - first) * rowHeight);
            var tier = TierWord(card.Tier);

            font.Draw(card.Name.ToUpperInvariant(), left, y, 2, Text);
            font.Draw(tier, right - PixelFont.MeasureWidth(tier, 1), y + 4, 1, TierColor(card.Tier));

            var lines = Wrap(card.FaceText, 1, right - left);

            for (var line = 0; line < lines.Count && line < 2; line++)
            {
                var text = line == 1 && lines.Count > 2 ? $"{lines[line]} ..." : lines[line];
                font.Draw(Fit(text, 1, right - left), left, y + 20 + (line * 11), 1, Dim);
            }

            Raylib.DrawRectangle(left, y + rowHeight - 3, right - left, 1, Fade(Dim, 0.16));
        }

        font.DrawCentered(
            FormattableString.Invariant($"CARDS {first + 1}-{last} OF {cards.Count}"),
            centreX,
            height - 62,
            1,
            Dim);
        font.DrawCentered(
            Fit("W/S OR ARROWS: SCROLL   ESC: BACK", width >= 700 ? 2 : 1, width - 24),
            centreX,
            height - 38,
            width >= 700 ? 2 : 1,
            Text);
    }
}
