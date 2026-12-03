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
/// The one multiply pass the scene is darkened by: which cells are lit, seen or remembered, the eased lantern falloff, the killer's cold tint, and the small texture that carries it.
/// </summary>
public sealed partial class PixelRenderer
{
    /// <summary>Returns whether a cell has been seen, so an entity there may be drawn.</summary>
    private bool Known(GameState state, Cell cell) =>
        state.IsVisible(cell) || RememberedCell(state, cell);

    /// <summary>
    /// Returns whether a seen cell is close enough to the player to still be drawn.
    /// </summary>
    /// <param name="state">The floor being drawn.</param>
    /// <param name="cell">The cell to test.</param>
    /// <returns>
    /// <see langword="true"/> when the player has seen the cell and it lies within
    /// <see cref="MemoryRadius"/> of them.
    /// </returns>
    private bool RememberedCell(GameState state, Cell cell) =>
        _explored.Contains(cell) && WithinMemory(state, cell);

    /// <summary>Returns whether <paramref name="cell"/> lies within the torch's memory.</summary>
    /// <param name="state">The floor being drawn.</param>
    /// <param name="cell">The cell to test.</param>
    private static bool WithinMemory(GameState state, Cell cell) =>
        Math.Abs(cell.Row - state.Player.Row) <= MemoryRadius &&
        Math.Abs(cell.Column - state.Player.Column) <= MemoryRadius;

    /// <summary>Returns whether any hunter is standing on <paramref name="cell"/>.</summary>
    /// <param name="state">The floor being drawn.</param>
    /// <param name="cell">The cell to check.</param>
    private static bool HunterOn(GameState state, Cell cell)
    {
        foreach (var hunter in state.Enemies)
        {
            if (hunter.Cell == cell)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Multiplies the scene by one texel per cell: lantern falloff, remembered cells, and the
    /// killer's cold light.
    /// </summary>
    private void DrawLight()
    {
        UploadLight();

        // The flicker rides on the draw's tint instead of being baked into the texture.
        var flicker = Flicker();
        var light = _style.LightTint;
        var tint = new Color(
            (byte)Math.Clamp((flicker * light.R) / 255, 0, 255),
            (byte)Math.Clamp((flicker * light.G) / 255, 0, 255),
            (byte)Math.Clamp((flicker * light.B) / 255, 0, 255),
            (byte)255);

        Raylib.BeginBlendMode(BlendMode.Multiplied);
        // One texel per cell from the camera's first cell, drawn where that cell is: the light
        // scrolls with the floor, and the viewport's clip trims the extra row and column.
        Raylib.DrawTexturePro(
            _light,
            new Rectangle(0, 0, SpanCells, SpanCells),
            new Rectangle(
                CanvasX(_camera.Column),
                CanvasY(_camera.Row),
                SpanCells * PixelLayout.CellSize,
                SpanCells * PixelLayout.CellSize),
            Vector2.Zero,
            0f,
            tint);
        Raylib.EndBlendMode();
    }

    /// <summary>Returns the lantern's flicker as a multiplier, from 0.88 to 1.0.</summary>
    private static byte Flicker()
    {
        var breath = 0.88 + (0.12 * (0.5 + (0.5 * Math.Sin(Raylib.GetTime() * 6.3))));
        return (byte)Math.Clamp((int)Math.Round(breath * 255.0), 0, 255);
    }

    /// <summary>
    /// Records every cell the lantern reaches, over the whole maze.
    /// </summary>
    /// <remarks>
    /// A generous vision card can light cells further out than the viewport shows, and the map must
    /// remember them for when the camera gets there; the viewport only decides what is painted, not
    /// what has been seen.
    /// </remarks>
    private void TrackExploration(GameState state)
    {
        for (var row = 0; row < _rows; row++)
        {
            for (var column = 0; column < _columns; column++)
            {
                var cell = state.Maze.GetCell(row, column);

                if (state.IsVisible(cell))
                {
                    _explored.Add(cell);
                }
            }
        }
    }

    /// <summary>
    /// Eases every cell's light toward what the floor says it should be this frame.
    /// </summary>
    /// <param name="state">The floor being drawn.</param>
    /// <remarks>
    /// <para>
    /// The rules decide what is lit a whole tile at a time, at the moment a step starts, so a
    /// lightmap read straight from them jumps a cell with every step. Here each cell keeps its own
    /// level and slides toward its target over about a step, and the lantern's falloff is measured
    /// from where the explorer is drawn — between two cells while walking — rather than from the
    /// tile the rules have already moved them to. The edge of the light rolls forward with the
    /// walk, cells ahead brighten as they come into the torch, and the room behind dims away
    /// instead of blinking out.
    /// </para>
    /// <para>
    /// It runs over the whole floor, not only the viewport, so a cell that scrolls into view has
    /// been easing all along and does not arrive with a stale level. The largest floor is a few
    /// hundred cells, so this is cheap.
    /// </para>
    /// </remarks>
    private void EaseLight(GameState state)
    {
        var size = (_rows, _columns);

        if (size != _levelSize || _levels.Length != _rows * _columns)
        {
            _levelSize = size;
            _levels = new float[_rows * _columns];
            _seen = new float[_rows * _columns];
            _glow = new float[_rows * _columns];
            _levelsPrimed = false;
        }

        // A new floor starts at its targets: fading in from black would hide the first second.
        var step = _levelsPrimed
            ? (float)(1.0 - Math.Exp(-Math.Min(Raylib.GetFrameTime(), 0.25) / LightEaseSeconds))
            : 1f;
        _levelsPrimed = true;

        var radius = Math.Max(1, state.EffectiveVisionRadius);
        var (playerRow, playerColumn) = _playerAt;
        var glowing = state.EnemyGlow.Count > 0;

        for (var row = 0; row < _rows; row++)
        {
            for (var column = 0; column < _columns; column++)
            {
                var cell = state.Maze.GetCell(row, column);
                var index = (row * _columns) + column;
                var visible = state.IsVisible(cell);
                double level;

                if (visible)
                {
                    var distance = Math.Max(Math.Abs(row - playerRow), Math.Abs(column - playerColumn));
                    var falloff = 1.0 - (distance / (radius + 1.0));
                    level = 0.70 + (Math.Clamp(falloff, 0.0, 1.0) * 0.30);
                }
                else if (_explored.Contains(cell) && WithinMemory(state, cell))
                {
                    level = 0.55;
                }
                else
                {
                    level = 0.0;
                }

                _levels[index] += ((float)level - _levels[index]) * step;
                _seen[index] += ((visible ? 1f : 0f) - _seen[index]) * step;
                _glow[index] += ((glowing && state.EnemyGlow.Contains(cell) ? 1f : 0f) - _glow[index]) * step;
            }
        }
    }

    /// <summary>Writes the viewport's eased light into the light texture, one texel per cell.</summary>
    /// <remarks>
    /// The texture is updated in place rather than recreated, since it now changes every frame
    /// something is moving. It covers the camera's first cell and one more row and column than
    /// the view, because a gliding camera straddles two cells.
    /// </remarks>
    private void UploadLight()
    {
        var light = _style.LightTint;

        for (var row = 0; row < SpanCells; row++)
        {
            var mazeRow = _camera.Row + row;

            for (var column = 0; column < SpanCells; column++)
            {
                var mazeColumn = _camera.Column + column;
                var colour = Color.Black;

                if (mazeRow >= 0 && mazeRow < _rows && mazeColumn >= 0 && mazeColumn < _columns)
                {
                    var index = (mazeRow * _columns) + mazeColumn;
                    var brightness = Math.Clamp(_levels[index], 0f, 1f) * 255f;

                    // The hunter's light is colder: red and green give way a little to blue.
                    var cold = _glow[index];
                    var red = brightness * (1f - (0.20f * cold));
                    var green = brightness * (1f - (0.06f * cold));

                    colour = new Color(
                        (byte)Math.Clamp((int)(red * light.R / 255f), 0, 255),
                        (byte)Math.Clamp((int)(green * light.G / 255f), 0, 255),
                        (byte)Math.Clamp((int)(brightness * light.B / 255f), 0, 255),
                        (byte)255);
                }

                Raylib.ImageDrawPixel(ref _lightImage, column, row, colour);
            }
        }

        unsafe
        {
            Raylib.UpdateTexture(_light, _lightImage.Data);
        }
    }

    /// <summary>Returns a cell's eased light, 0 to 1; 0 off the floor.</summary>
    private float LevelAt(int row, int column) =>
        row < 0 || row >= _rows || column < 0 || column >= _columns || _levels.Length != _rows * _columns
            ? 0f
            : _levels[(row * _columns) + column];

    /// <summary>
    /// Returns whether a cell's floor and walls are drawn: it is seen or remembered, or it is
    /// still fading out of the light.
    /// </summary>
    private bool Drawn(GameState state, Cell cell) =>
        Known(state, cell) || LevelAt(cell.Row, cell.Column) > LightFloor;

    /// <summary>
    /// Returns the tint a cell's tiles are drawn with: white in the torch, the remembered grey
    /// out of it, and in between while it crosses from one to the other.
    /// </summary>
    private Color CellTint(Cell cell)
    {
        var seen = _seen.Length == _rows * _columns
            ? Math.Clamp(_seen[(cell.Row * _columns) + cell.Column], 0f, 1f)
            : 1f;

        return new Color(
            (byte)(Remembered.R + ((255 - Remembered.R) * seen)),
            (byte)(Remembered.G + ((255 - Remembered.G) * seen)),
            (byte)(Remembered.B + ((255 - Remembered.B) * seen)),
            (byte)255);
    }
}
