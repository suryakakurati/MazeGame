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
/// Where the viewport sits and what it may draw: the canvas-to-screen mapping, the camera that follows the explorer a cell at a time, and the culling that keeps off-screen cells out of the pass.
/// </summary>
public sealed partial class PixelRenderer
{
    /// <summary>
    /// Points the camera at the player and resizes the canvas when a card changes how far the
    /// lantern reaches.
    /// </summary>
    /// <remarks>
    /// The zoom comes from the floor's <see cref="GameConfig.VisionRadius"/> rather than the
    /// effective radius, so lighting a wisp does not shove the camera in and out; a card that adds
    /// vision is a permanent, quieter zoom out. A viewport that changes means a new render target
    /// and a new light texture, which happens once per draft, not per frame.
    /// </remarks>
    private void Follow(GameState state)
    {
        var cells = PixelLayout.ViewCells(state.Config.VisionRadius);

        if (cells != _viewCells)
        {
            _view.Dispose();
            _viewCells = cells;
            _view = new PixelView(PixelLayout.CanvasWidth(cells), PixelLayout.CanvasHeight(cells));

            Raylib.UnloadImage(_lightImage);
            _lightImage = Raylib.GenImageColor(cells + 1, cells + 1, Color.Black);

            // The light is updated in place every frame, so the texture has to be the image's size.
            Raylib.UnloadTexture(_light);
            _light = Raylib.LoadTextureFromImage(_lightImage);
            Raylib.SetTextureFilter(_light, TextureFilter.Bilinear);
            Raylib.SetTextureWrap(_light, TextureWrap.Clamp);
        }

        // The rules move the explorer a whole tile at the start of a step; the drawing glides
        // across that tile over the step's length, and the camera rides the drawn position, so
        // the floor scrolls under a walking figure instead of jumping when the step lands.
        _playerAt = state.IsPlayerStepping
            ? PixelLayout.Glide(state.PreviousPlayer, state.Player, state.PlayerStepFraction)
            : (state.Player.Row, state.Player.Column);

        _cameraX = PixelLayout.CameraOffset(_columns, _viewCells, _playerAt.Column);
        _cameraY = PixelLayout.CameraOffset(_rows, _viewCells, _playerAt.Row);
        _camera = new PixelCamera(
            (int)Math.Floor(_cameraX / (double)PixelLayout.CellSize),
            (int)Math.Floor(_cameraY / (double)PixelLayout.CellSize));
    }

    /// <summary>The canvas rectangle the maze is drawn in; nothing of the floor spills past it.</summary>
    private void BeginViewport() =>
        Raylib.BeginScissorMode(
            PixelLayout.Pad,
            PixelLayout.HeaderHeight + PixelLayout.Pad,
            _viewCells * PixelLayout.CellSize,
            _viewCells * PixelLayout.CellSize);

    /// <summary>How many cells a loop over the viewport visits: one more than the view, for the glide.</summary>
    private int SpanCells => _viewCells + 1;

    /// <summary>
    /// Returns the colour the letterbox is cleared to: the floor's accent, drowned in the cave's
    /// near-black. Each floor therefore sits in its own colour rather than the same black frame.
    /// </summary>
    private Color Backdrop() => _style.Fog;

    /// <summary>Returns the canvas x of a cell, as the camera sees it.</summary>
    private int CanvasX(int column) => PixelLayout.Pad + (column * PixelLayout.CellSize) - _cameraX;

    /// <summary>Returns the canvas y of a cell, as the camera sees it.</summary>
    private int CanvasY(int row) => PixelLayout.HeaderHeight + PixelLayout.Pad + (row * PixelLayout.CellSize) - _cameraY;

    /// <summary>Returns the canvas x of a fractional column, for a figure between two cells.</summary>
    private int CanvasX(double column) =>
        PixelLayout.Pad + (int)Math.Round(column * PixelLayout.CellSize) - _cameraX;

    /// <summary>Returns the canvas y of a fractional row, for a figure between two cells.</summary>
    private int CanvasY(double row) =>
        PixelLayout.HeaderHeight + PixelLayout.Pad + (int)Math.Round(row * PixelLayout.CellSize) - _cameraY;

    /// <summary>Returns whether any part of a cell is inside the current viewport.</summary>
    private bool OnScreen(Cell cell) => _camera.Shows(cell, SpanCells, SpanCells);

    /// <summary>Gets the atlas for the current theme, loading it the first time it is needed.</summary>
    private TileAtlas Atlas
    {
        get
        {
            if (!_atlases.TryGetValue(_themeId, out var atlas))
            {
                atlas = new TileAtlas(_manifest[_themeId], _directory);
                _atlases[_themeId] = atlas;
            }

            return atlas;
        }
    }

    /// <summary>Returns the first committed theme, used before a floor picks one.</summary>
    private string FirstTheme()
    {
        foreach (var id in _manifest.Keys)
        {
            // The font sheet is an atlas too, but it is not a place to draw a floor.
            if (!string.Equals(id, PixelFont.AtlasId, StringComparison.Ordinal))
            {
                return id;
            }
        }

        throw new InvalidOperationException("The committed manifest lists no themes.");
    }

    /// <summary>Updates the direction each figure is facing from the cell it stepped from.</summary>
    private void TrackFacing(GameState state)
    {
        _playerFacing = Facing(state.PreviousPlayer, state.Player, _playerFacing);

        var hunters = state.Enemies;

        while (_enemyFacings.Count < hunters.Count)
        {
            _enemyFacings.Add(Direction.South);
        }

        for (var index = 0; index < hunters.Count; index++)
        {
            var hunter = hunters[index];
            _enemyFacings[index] = Facing(hunter.From, hunter.Cell, _enemyFacings[index]);
        }
    }

    /// <summary>Returns the direction from one cell to another, or <paramref name="fallback"/>.</summary>
    private static Direction Facing(Cell from, Cell to, Direction fallback)
    {
        if (to.Row < from.Row)
        {
            return Direction.North;
        }

        if (to.Row > from.Row)
        {
            return Direction.South;
        }

        if (to.Column > from.Column)
        {
            return Direction.East;
        }

        if (to.Column < from.Column)
        {
            return Direction.West;
        }

        return fallback;
    }
}
