using System;
using System.Collections.Generic;
using System.Numerics;
using MazeGame.Core.Game;
using MazeGame.Core.Maze;
using Raylib_cs;
using MazeGame.Core.Game.Content;
using MazeGame.Core.Game.Runs;

namespace MazeGame.UI.Rendering.Pixels;

/// <summary>
/// The drifting layer above the world: one floor's thirty particles, each family drawn from the theme's own weather.
/// </summary>
public sealed partial class PixelRenderer
{
    /// <summary>
    /// Draws the floor's weather: a handful of pixel particles whose motion and colour come from
    /// <see cref="FloorStyle.Ambient"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The layer is drawn after the lightmap, so it glows in the dark rather than being dimmed by
    /// it. Its particles are small and sparse: this is atmosphere, and the player still has to
    /// read a key at the edge of the lantern.
    /// </para>
    /// <para>
    /// Every position is a hash of the particle index and a per-floor seed, so the same floor's
    /// weather is the same on every replay without storing any particle state.
    /// </para>
    /// </remarks>
    private void DrawAmbience()
    {
        var time = Raylib.GetTime();
        var seed = TextHash(_themeId);
        var areaWidth = _viewCells * PixelLayout.CellSize;
        var areaHeight = _viewCells * PixelLayout.CellSize;
        var left = (float)PixelLayout.Pad;
        var top = (float)PixelLayout.HeaderHeight + PixelLayout.Pad;
        var colour = _style.AmbientColor;

        for (var index = 0; index < AmbientCount; index++)
        {
            var a = Frac(Math.Sin((index * 12.9898) + (seed * 0.0001) + 4.1414) * 43758.5453);
            var b = Frac(Math.Sin((index * 78.233) + (seed * 0.0002) + 1.618) * 12345.6789);
            var phase = (time * 0.7) + (index * 1.7);
            double x;
            double y;
            byte alpha = 150;
            var width = 1;
            var height = 1;

            switch (_style.Ambient)
            {
                case FloorAmbient.Motes:
                    x = left + (Frac(a + (time * 0.012)) * areaWidth);
                    y = top + (Frac(b - (time * 0.010)) * areaHeight);
                    alpha = (byte)(55 + (115 * (0.5 + (0.5 * Math.Sin(phase * 1.3)))));
                    break;

                case FloorAmbient.Bubbles:
                    x = left + (a * areaWidth) + (Math.Sin(phase * 1.4) * 3);
                    y = top + (Frac(b - (time * 0.045)) * areaHeight);
                    alpha = (byte)(80 + (70 * (0.5 + (0.5 * Math.Sin(phase)))));
                    width = 2;
                    height = 2;
                    break;

                case FloorAmbient.Spores:
                    x = left + (Frac(a + (time * 0.006) + (Math.Sin(phase * 0.6) * 0.02)) * areaWidth);
                    y = top + (Frac(b + (Math.Cos(phase * 0.5) * 0.02)) * areaHeight);
                    alpha = (byte)(50 + (110 * (0.5 + (0.5 * Math.Sin(phase * 1.7)))));
                    break;

                case FloorAmbient.Embers:
                    x = left + (Frac(a + (time * 0.02) + (Math.Sin(phase * 2.1) * 0.01)) * areaWidth);
                    y = top + (Frac(b - (time * 0.075)) * areaHeight);
                    alpha = (byte)(170 * (1.0 - Frac(b - (time * 0.075))));
                    break;

                case FloorAmbient.Drips:
                    var drop = Frac(b + (time * 0.45));
                    x = left + (a * areaWidth);
                    y = top + (drop * areaHeight);
                    alpha = (byte)(drop < 0.25 ? 190 : 0);
                    height = 3;
                    break;

                case FloorAmbient.Dust:
                    x = left + (Frac(a + (time * 0.007)) * areaWidth);
                    y = top + (Frac(b + (time * 0.004)) * areaHeight);
                    alpha = (byte)(35 + (55 * (0.5 + (0.5 * Math.Sin(phase * 0.8)))));
                    break;

                case FloorAmbient.Moths:
                    x = left + ((a * areaWidth) + (Math.Cos(phase * 1.9) * 14));
                    y = top + ((b * areaHeight) + (Math.Sin(phase * 2.6) * 10));
                    alpha = (byte)(100 + (90 * (0.5 + (0.5 * Math.Sin(phase * 3.1)))));
                    width = 2;
                    break;

                case FloorAmbient.Petals:
                    x = left + (Frac(a + (time * 0.015) + (Math.Sin(phase) * 0.02)) * areaWidth);
                    y = top + (Frac(b + (time * 0.030)) * areaHeight);
                    alpha = (byte)(80 + (80 * (0.5 + (0.5 * Math.Sin(phase * 1.1)))));
                    width = index % 2 == 0 ? 2 : 1;
                    height = index % 2 == 0 ? 1 : 2;
                    break;

                case FloorAmbient.Ash:
                    x = left + (Frac(a + (time * 0.018) + (Math.Sin(phase * 0.7) * 0.015)) * areaWidth);
                    y = top + (Frac(b + (time * 0.024)) * areaHeight);
                    alpha = (byte)(40 + (70 * (0.5 + (0.5 * Math.Sin(phase)))));
                    break;

                case FloorAmbient.Rain:
                    x = left + (Frac(a + (time * 0.10)) * areaWidth);
                    y = top + (Frac(b + (time * 0.55)) * areaHeight);
                    alpha = (byte)110;
                    height = 4;
                    break;

                case FloorAmbient.Static:
                    x = left + (a * areaWidth);
                    y = top + (b * areaHeight);
                    alpha = (byte)(Math.Sin((time * 8.0) + (index * 2.3)) > 0.25 ? 170 : 0);
                    break;

                default:
                    x = left + (Frac(a + (time * 0.01) + (Math.Cos(phase * 0.7) * 0.03)) * areaWidth);
                    y = top + (Frac(b + (time * 0.012) + (Math.Sin(phase * 0.5) * 0.03)) * areaHeight);
                    alpha = (byte)(70 + (130 * (0.5 + (0.5 * Math.Sin(phase * 2.0)))));
                    width = 2;
                    height = 2;
                    break;
            }

            if (alpha == 0)
            {
                continue;
            }

            // The weather hangs in the cave, not on the lens: it is shifted by the camera and
            // wrapped, so it scrolls with the floor as the explorer walks.
            x = left + Wrap(x - left - _cameraX, areaWidth);
            y = top + Wrap(y - top - _cameraY, areaHeight);

            Raylib.DrawRectangle(
                (int)Math.Round(x),
                (int)Math.Round(y),
                width,
                height,
                new Color(colour.R, colour.G, colour.B, alpha));
        }
    }
}
