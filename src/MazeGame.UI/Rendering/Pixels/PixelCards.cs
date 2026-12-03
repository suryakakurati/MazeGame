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
/// Every screen outside the maze — title, draft and the four campaign cards — drawn with the
/// compiled bitmap font instead of the system typeface.
/// </summary>
/// <remarks>
/// <para>
/// These are the screens between floors, so they are drawn over the dimmed world after the canvas
/// is blitted: text lands on whole window pixels at an integer scale, which keeps it as crisp as
/// the tiles under it.
/// </para>
/// <para>
/// A card is three bands — a small caption, a large heading in the floor's accent, and the prompt —
/// with a two-pixel rule between heading and prompt. That is the whole design: the floors differ by
/// their accent and their name, and the type is the same everywhere, which is what makes the
/// screens read as one game.
/// </para>
/// </remarks>
public static partial class PixelCards
{
    private static readonly Color Backdrop = new(2, 7, 9, 236);

    private static readonly Color Text = new(238, 240, 236, 255);

    private static readonly Color Dim = new(138, 152, 150, 255);

    private static readonly Color Danger = new(255, 138, 126, 255);

    private static readonly Color Glow = new(126, 236, 186, 255);

    /// <summary>Returns the word the relic card names a family with.</summary>
    /// <param name="kind">The relic.</param>
    private static string FamilyWord(RelicKind kind) => RelicCatalog.FamilyOf(kind) switch
    {
        RelicFamily.Body => "BODY",
        RelicFamily.Light => "LIGHT",
        RelicFamily.Hunt => "THE HUNT",
        RelicFamily.Garden => "THE GARDEN",
        _ => "RITE",
    };

    /// <summary>Returns the label a card's tier is drawn with.</summary>
    /// <param name="tier">The tier.</param>
    private static string TierWord(CardTier tier) => tier switch
    {
        CardTier.Common => "COMMON",
        CardTier.Uncommon => "UNCOMMON",
        CardTier.Rare => "RARE",
        CardTier.SuperRare => "SUPER RARE",
        _ => "CURSE",
    };

    /// <summary>Returns the colour a card's tier is drawn in.</summary>
    /// <param name="tier">The tier.</param>
    private static Color TierColor(CardTier tier) => tier switch
    {
        CardTier.Common => Text,
        CardTier.Uncommon => new Color(140, 236, 168, 255),
        CardTier.Rare => new Color(248, 152, 224, 255),
        CardTier.SuperRare => new Color(255, 214, 120, 255),
        _ => Danger,
    };

    /// <summary>Returns "HEART" or "HEARTS" for a count.</summary>
    /// <param name="hearts">The number of hearts.</param>
    private static string HeartWord(int hearts) => hearts == 1 ? "HEART" : "HEARTS";
}
