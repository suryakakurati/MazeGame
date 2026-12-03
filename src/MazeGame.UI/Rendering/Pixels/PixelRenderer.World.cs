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
/// The floor itself: cells from the atlas, the thin wall faces along closed edges, the signature object, the safe room, and the hashing that picks variants so a tile looks placed rather than tiled.
/// </summary>
public sealed partial class PixelRenderer
{
    /// <summary>Draws every cell the player has seen: floor, then the wall faces on its edges.</summary>
    private void DrawCells(GameState state, TileAtlas atlas)
    {
        var variants = atlas.FloorVariantCount;

        // Only the viewport is drawn: the camera moves with the player, so a cell further away than
        // the viewport could not be seen even if it were painted.
        for (var row = _camera.Row; row < _camera.Row + SpanCells; row++)
        {
            if (row < 0 || row >= _rows)
            {
                continue;
            }

            for (var column = _camera.Column; column < _camera.Column + SpanCells; column++)
            {
                if (column < 0 || column >= _columns)
                {
                    continue;
                }

                var cell = state.Maze.GetCell(row, column);

                if (!Drawn(state, cell))
                {
                    continue;
                }

                var tint = CellTint(cell);
                var x = CanvasX(column);
                var y = CanvasY(row);

                atlas.Draw($"floor-{Variant(row, column, variants)}", x, y, tint);
                DrawWalls(state, atlas, cell, x, y, tint);
            }
        }
    }

    /// <summary>
    /// Draws the wall faces that belong to this cell: the north and west ones always, and the south
    /// and east ones when no neighbour will draw them.
    /// </summary>
    /// <remarks>
    /// A wall between two cells is both the eastern cell's west face and the western cell's east
    /// face. Drawing only the north and west faces paints each wall exactly once — but it also means
    /// a wall facing a cell that has never been seen is drawn by nobody, so the corridor shows a
    /// gap where its wall should be. When the southern or eastern neighbour is unknown this cell
    /// therefore draws that face itself; the two rules together paint every wall once and none
    /// not at all.
    /// </remarks>
    private void DrawWalls(GameState state, TileAtlas atlas, Cell cell, int x, int y, Color tint)
    {
        DrawFace(atlas, state, cell, Direction.North, x, y, tint);
        DrawFace(atlas, state, cell, Direction.West, x, y, tint);

        var southKnown = cell.Row + 1 < _rows &&
            Drawn(state, state.Maze.GetCell(cell.Row + 1, cell.Column));

        if (!southKnown)
        {
            DrawFace(atlas, state, cell, Direction.South, x, y, tint);
        }

        var eastKnown = cell.Column + 1 < _columns &&
            Drawn(state, state.Maze.GetCell(cell.Row, cell.Column + 1));

        if (!eastKnown)
        {
            DrawFace(atlas, state, cell, Direction.East, x, y, tint);
        }
    }

    /// <summary>Draws one side's wall face, when that side is a wall.</summary>
    private static void DrawFace(
        TileAtlas atlas,
        GameState state,
        Cell cell,
        Direction direction,
        int x,
        int y,
        Color tint)
    {
        if (TileMask.WallFace(state.Maze, cell, direction) is { } tile)
        {
            atlas.Draw(tile, x, y, tint);
        }
    }

    /// <summary>
    /// Scatters the theme's props on the floor: one in every seven seen cells, chosen by position.
    /// </summary>
    /// <remarks>
    /// A prop is scenery, so it is skipped on every cell that holds something the player must see —
    /// a figure, a key, the arch, a barrier, the wisp — and it is drawn before the cast for the same
    /// reason. Position decides which cells get one, so a floor looks the same on every frame and a
    /// replay of the same seed is the same cave.
    /// </remarks>
    private void DrawProps(GameState state, TileAtlas atlas)
    {
        var props = atlas.SceneryPropCount;
        var hasFeature = atlas.Has("floor-feature");
        var emblem = atlas.PropCount > props ? $"prop-{props}" : null;

        for (var row = _camera.Row; row < _camera.Row + SpanCells; row++)
        {
            if (row < 0 || row >= _rows)
            {
                continue;
            }

            for (var column = _camera.Column; column < _camera.Column + SpanCells; column++)
            {
                if (column < 0 || column >= _columns)
                {
                    continue;
                }

                var cell = state.Maze.GetCell(row, column);

                if (!Drawn(state, cell) || IsBusy(state, cell))
                {
                    continue;
                }

                var hash = Hash(row, column);
                var tint = CellTint(cell);

                // The signature object is rare on purpose: it should be a landmark the player
                // remembers, not the most common thing on the floor.
                if (hasFeature && hash % FeatureSpacing == 0)
                {
                    atlas.Draw("floor-feature", CanvasX(column), CanvasY(row), tint);
                    continue;
                }

                // The emblem is rarer still: a carved mark that names the place.
                if (emblem is not null && hash % EmblemSpacing == 0)
                {
                    atlas.Draw(emblem, CanvasX(column), CanvasY(row), tint);
                    continue;
                }

                if (props == 0 || hash % PropSpacing != 0)
                {
                    continue;
                }

                atlas.Draw(
                    $"prop-{(hash / PropSpacing) % props}",
                    CanvasX(column),
                    CanvasY(row),
                    tint);
            }
        }
    }

    /// <summary>
    /// Draws the safe room as a place rather than as nine cells that happen to be open: pale
    /// flagstones with seams, a gold frame around the 3x3 block and a brazier in the middle.
    /// </summary>
    /// <param name="state">The floor being drawn.</param>
    /// <remarks>
    /// <para>
    /// The palette is the one scheme no floor uses: a bright ivory (hue 40, lightness 0.88) against
    /// deep umber seams, framed in gold. Every floor's walkable tile is over five hundred weighted
    /// units away, and the nearest palette slot of any kind — the Ossuary's bone near-white — is
    /// about seventy away, so the room reads at a glance even through the fog tint.
    /// </para>
    /// <para>
    /// It is deliberately drawn over the cave tile without replacing the wall faces: a room with
    /// its own walls missing would look like a hole in the maze. Only the interior is painted, and
    /// the frame is four corner brackets on the block's outer edge.
    /// </para>
    /// </remarks>
    private void DrawSafeRoom(GameState state)
    {
        if (state.SafeRoom is not { } room)
        {
            return;
        }

        const int Cell = PixelLayout.CellSize;
        var pulse = 0.6 + (0.4 * Math.Sin(Raylib.GetTime() * 1.7));
        var floor = new Color(RoomFloor.R, RoomFloor.G, RoomFloor.B, (byte)(state.IsInSafeRoom ? 238 : 208));

        // The entrance is the room's one tell. A warm threshold on the door cell, drawn whenever
        // the player has seen it, so a door in the rock is a find rather than an invisible seam
        // the player walks past until they happen to step on it.
        var door = room.Door;

        if (Known(state, door) && OnScreen(door))
        {
            var doorX = CanvasX(door.Column);
            var doorY = CanvasY(door.Row);
            var threshold = new Color(RoomFloor.R, RoomFloor.G, RoomFloor.B, (byte)(90 + (70 * pulse)));
            var gold = new Color(RoomFrame.R, RoomFrame.G, RoomFrame.B, (byte)(120 + (110 * pulse)));

            Raylib.DrawRectangle(doorX + 3, doorY + 3, Cell - 6, Cell - 6, threshold);
            Raylib.DrawRectangle(doorX + 3, doorY + 3, Cell - 6, 1, gold);
            Raylib.DrawRectangle(doorX + 3, doorY + Cell - 4, Cell - 6, 1, gold);
            Raylib.DrawRectangle(doorX + 3, doorY + 3, 1, Cell - 6, gold);
            Raylib.DrawRectangle(doorX + Cell - 4, doorY + 3, 1, Cell - 6, gold);
        }

        foreach (var cell in room.Cells)
        {
            if (!Known(state, cell) || !OnScreen(cell))
            {
                continue;
            }

            var x = CanvasX(cell.Column);
            var y = CanvasY(cell.Row);

            // Inset by a pixel so the room's own walls still draw along its edge.
            Raylib.DrawRectangle(x + 1, y + 1, Cell - 2, Cell - 2, floor);
            Raylib.DrawRectangle(x + 1, y + (Cell / 2), Cell - 2, 1, RoomSeam);
            Raylib.DrawRectangle(x + (Cell / 2), y + 1, 1, Cell - 2, RoomSeam);
            Raylib.DrawRectangle(x + 1, y + Cell - 2, Cell - 2, 1, RoomShade);
            Raylib.DrawRectangle(x + Cell - 2, y + 1, 1, Cell - 2, RoomShade);
        }

        // Four corner brackets around the block: the frame a carpentered room would have, without
        // a line drawn across the doorway.
        var corner = room.TopLeft;

        if (Known(state, corner) && OnScreen(corner))
        {
            var left = CanvasX(corner.Column);
            var top = CanvasY(corner.Row);
            var size = SecretRoom.Size * Cell;
            var gold = new Color(RoomFrame.R, RoomFrame.G, RoomFrame.B, (byte)(150 + (100 * pulse)));
            const int Arm = 6;
            const int Thick = 2;

            DrawBracket(left, top, Arm, Thick, 1, 1, gold);
            DrawBracket(left + size, top, Arm, Thick, -1, 1, gold);
            DrawBracket(left, top + size, Arm, Thick, 1, -1, gold);
            DrawBracket(left + size, top + size, Arm, Thick, -1, -1, gold);
        }

        // A brazier on the counter cell, so the room has a light of its own even before the player
        // walks in. The flame breathes on the same clock as the frame.
        var counter = room.Center;

        if (Known(state, counter) && OnScreen(counter))
        {
            var centreX = CanvasX(counter.Column) + (Cell / 2);
            var centreY = CanvasY(counter.Row) + (Cell / 2);
            var flame = new Color(RoomFrame.R, RoomFrame.G, RoomFrame.B, (byte)(160 + (95 * pulse)));

            Raylib.DrawRectangle(centreX - 4, centreY + 2, 8, 2, RoomShade);
            Raylib.DrawRectangle(centreX - 3, centreY + 3, 6, 1, RoomSeam);
            Raylib.DrawRectangle(centreX - 1, centreY - 3, 3, 5, flame);
            Raylib.DrawRectangle(centreX - 3, centreY - 1, 1, 3, flame);
            Raylib.DrawRectangle(centreX + 3, centreY - 1, 1, 3, flame);
        }
    }

    /// <summary>Draws one L-shaped corner bracket of the room's frame.</summary>
    /// <param name="x">The corner's x.</param>
    /// <param name="y">The corner's y.</param>
    /// <param name="arm">How long each arm is.</param>
    /// <param name="thickness">How thick each arm is.</param>
    /// <param name="horizontal">-1 to grow left, 1 to grow right.</param>
    /// <param name="vertical">-1 to grow up, 1 to grow down.</param>
    /// <param name="colour">The bracket's colour.</param>
    private static void DrawBracket(int x, int y, int arm, int thickness, int horizontal, int vertical, Color colour)
    {
        var left = horizontal > 0 ? x : x - arm;
        var top = vertical > 0 ? y : y - thickness;
        var side = horizontal > 0 ? x : x - thickness;
        var down = vertical > 0 ? y : y - arm;

        Raylib.DrawRectangle(left, top, arm, thickness, colour);
        Raylib.DrawRectangle(side, down, thickness, arm, colour);
    }

    /// <summary>Returns whether a cell holds something that must not be covered by scenery.</summary>
    private static bool IsBusy(GameState state, Cell cell) =>
        cell == state.Player ||
        HunterOn(state, cell) ||
        cell == state.Exit ||
        state.Keys.Contains(cell) ||
        state.EchoCell == cell ||
        state.CuriosityCell == cell ||
        state.RelicCell == cell ||
        state.Locks.Contains(cell);

    /// <summary>Returns a stable, positive hash of a cell, for variant and prop choices.</summary>
    private static int Hash(int row, int column) =>
        unchecked(((row * 73856093) ^ (column * 19349663)) & 0x7FFFFFFF);

    /// <summary>Returns <paramref name="value"/> wrapped into [0, <paramref name="span"/>).</summary>
    private static double Wrap(double value, double span) => value - (Math.Floor(value / span) * span);

    /// <summary>Returns the fractional part of a value, the basis of the weather hashes.</summary>
    private static double Frac(double value) => value - Math.Floor(value);

    /// <summary>Returns a stable positive hash of a string, used to seed a floor's weather.</summary>
    private static int TextHash(string text)
    {
        var hash = unchecked((int)2166136261);

        foreach (var character in text)
        {
            hash = unchecked((hash ^ character) * 16777619);
        }

        return hash & 0x7FFFFFFF;
    }

    /// <summary>
    /// Chooses which of a theme's floor variants a cell uses, by position, so the same floor always
    /// looks the same and no two neighbours share a variant by accident.
    /// </summary>
    private static int Variant(int row, int column, int variants) => Hash(row, column) % variants;
}
