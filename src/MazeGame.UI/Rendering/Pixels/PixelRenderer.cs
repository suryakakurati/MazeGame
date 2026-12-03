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
/// Draws one floor as pixel art: committed atlas tiles, autotiled wall faces, the cast, a per-cell
/// lightmap, and the existing HUD chrome around the canvas.
/// </summary>
/// <remarks>
/// <para>
/// The maze is a floor tile per cell with thin wall faces along its closed edges — the shape this
/// maze actually has, since walls live <i>between</i> cells. The compiler's solid wall and autotile
/// set is left for the floors that grow chasm and veto cells, where a cell is wall.
/// </para>
/// <para>
/// Nothing here reads a colour from the rules: the palette lives in the PNG, and this class only
/// decides <i>which</i> tile and what to multiply it by. Fog and the lantern falloff both go through
/// one small light texture, so the scene is darkened in a single multiply pass instead of a
/// gradient call per cell.
/// </para>
/// <para>
/// The rules move a figure a whole tile at the start of its step; the drawing glides it across
/// that tile over the step's length, and the camera follows the drawn explorer by the pixel, so
/// walking reads as continuous motion while the game itself stays on the grid. The sprite frame
/// still comes from the step's fraction (a walk cycle).
/// </para>
/// </remarks>
public sealed partial class PixelRenderer : IRenderer, IDisposable
{
    /// <summary>Screen pixels kept free around the canvas, so it does not touch the HUD strips.</summary>
    private const int Margin = 12;

    /// <summary>About one cell in this many gets a prop.</summary>
    private const int PropSpacing = 7;

    /// <summary>About one cell in this many gets the floor's signature object.</summary>
    private const int FeatureSpacing = 29;

    /// <summary>About one cell in this many gets the floor's carved emblem.</summary>
    private const int EmblemSpacing = 53;

    /// <summary>How many particles each floor's weather draws.</summary>
    private const int AmbientCount = 30;

    /// <summary>
    /// How many cells behind the player stay drawn after the lantern has moved on.
    /// </summary>
    /// <remarks>
    /// Memory used to be permanent for the whole floor, which quietly turned the fog into a map:
    /// by the middle of a run the screen was a drawing of everywhere the player had been, and the
    /// dark stopped being dark. Three cells is the room the player just left — enough to orient
    /// by, not enough to navigate a floor blind.
    /// </remarks>
    private const int MemoryRadius = 3;

    private static readonly Color CanvasColour = new(3, 9, 11, 255);

    /// <summary>
    /// The safe room's floor: a bright ivory at hue 40 and lightness 0.88. No floor palette uses a
    /// walkable surface anywhere near this light; the closest walkable tile in any of the twenty
    /// floors is over five hundred weighted units away.
    /// </summary>
    private static readonly Color RoomFloor = new(244, 232, 202, 255);

    /// <summary>The seams between the room's flagstones: deep umber, to carry the ivory.</summary>
    private static readonly Color RoomSeam = new(126, 104, 88, 255);

    /// <summary>The room's frame and brazier: a warm gold used by no floor's accent.</summary>
    private static readonly Color RoomFrame = new(242, 206, 136, 255);

    /// <summary>The room's shadow, used to set the pale floor off from the cave.</summary>
    private static readonly Color RoomShade = new(58, 46, 44, 255);

    /// <summary>How long the relic's name floats over the explorer after it is taken.</summary>
    private const double RelicAnnounceSeconds = 4.5;

    /// <summary>The floor whose relic has already been announced, so it happens once.</summary>
    private int _announcedRelicFloor = int.MinValue;

    /// <summary>When the current relic announcement fades out.</summary>
    private double _relicAnnounceUntil;

    /// <summary>The ring traced around every bloom: a saturated marigold no floor's scenery uses.</summary>
    private static readonly Color BloomGold = new(255, 196, 46, 255);

    /// <summary>The bloom's inner glow and twinkle: a pale, warm white-gold.</summary>
    private static readonly Color BloomGlow = new(255, 240, 170, 255);

    /// <summary>The hunter's rim and the bloom around its eyes: a deep blood red.</summary>
    private static readonly Color HunterRim = new(214, 22, 34, 255);

    /// <summary>The hunter's eyes themselves: a hot, near-white red.</summary>
    private static readonly Color HunterEye = new(255, 120, 96, 255);

    /// <summary>The Echo's mark: cold moonlight, deliberately nothing like a bloom's gold.</summary>
    private static readonly Color EchoPale = new(198, 206, 255, 255);

    /// <summary>The Echo's mark once it has been heard.</summary>
    private static readonly Color EchoDim = new(104, 112, 136, 255);

    /// <summary>
    /// How a seen-but-not-lit cell is tinted.
    /// </summary>
    /// <remarks>
    /// Brighter than the lantern's memory used to be: the maze is read from the part of the screen
    /// the torch is not on — the wall you just walked past, the passage you turned out of — and at
    /// 45% the floor and its walls both sank into the same black.
    /// </remarks>
    private static readonly Color Remembered = new(152, 167, 172, 255);

    private static readonly Color Cursor = new(210, 255, 225, 255);

    /// <summary>How a stunned hunter is tinted: cold and half-lit, so the reprieve is legible.</summary>
    private static readonly Color Stunned = new(150, 172, 205, 255);

    private PixelView _view;

    private readonly RaylibRenderer _chrome = new();

    private readonly IReadOnlyDictionary<string, ThemeAtlas> _manifest;

    private readonly string _directory;

    private readonly Dictionary<string, TileAtlas> _atlases = new(StringComparer.Ordinal);

    private readonly HashSet<Cell> _explored = [];

    private int _columns;

    private int _rows;

    private Image _lightImage;

    private Texture2D _light;

    /// <summary>
    /// How quickly a cell's light eases toward where it should be, in seconds: about a step's
    /// length to settle, so the lantern's edge rolls forward with the walk instead of jumping.
    /// </summary>
    private const double LightEaseSeconds = 0.08;

    /// <summary>A cell dimmer than this is drawn as unlit and skipped.</summary>
    private const float LightFloor = 0.02f;

    /// <summary>Each cell's current light, 0 to 1, row-major over the floor; eased every frame.</summary>
    private float[] _levels = [];

    /// <summary>How much each cell is "in the torch" rather than remembered, 0 to 1, eased the same way.</summary>
    private float[] _seen = [];

    /// <summary>How much each cell is in a hunter's cold light, 0 to 1, eased the same way.</summary>
    private float[] _glow = [];

    /// <summary>The floor size the eased arrays were made for.</summary>
    private (int Rows, int Columns) _levelSize;

    /// <summary>Whether the eased arrays hold a real frame yet; a new floor starts at its targets.</summary>
    private bool _levelsPrimed;

    /// <summary>
    /// The first cell the viewport touches, top-left. Loops over the viewport start here and run
    /// one cell further than the view, because a gliding camera straddles two cells.
    /// </summary>
    private PixelCamera _camera;

    /// <summary>The camera's left edge in atlas pixels from the floor's first column.</summary>
    private int _cameraX;

    /// <summary>The camera's top edge in atlas pixels from the floor's first row.</summary>
    private int _cameraY;

    /// <summary>Where the explorer is drawn this frame, in cells; fractional mid-step.</summary>
    private (double Row, double Column) _playerAt;

    private int _viewCells;

    private string _themeId;

    private FloorStyle _style;

    private FloorChrome? _floorChrome;

    private Direction _playerFacing = Direction.South;

    // One facing per hunter, in placement order, so two killers never share a walk direction.

    private readonly List<Direction> _enemyFacings = [];

    private bool _disposed;

    /// <summary>Creates the renderer and loads the manifest.</summary>
    /// <param name="config">The floor's settings, for the canvas size.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="config"/> is null.</exception>
    /// <exception cref="System.IO.FileNotFoundException">Thrown when the atlases are missing.</exception>
    public PixelRenderer(GameConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        _columns = config.Columns;
        _rows = config.Rows;
        _manifest = AtlasManifest.LoadShipped();
        _directory = AssetPaths.GeneratedDirectory();
        _viewCells = PixelLayout.ViewCells(config);
        _view = new PixelView(PixelLayout.CanvasWidth(_viewCells), PixelLayout.CanvasHeight(_viewCells));

        _themeId = FirstTheme();
        _style = FloorStyleCatalog.For(_themeId);
        Font = new PixelFont(_manifest[PixelFont.AtlasId], _directory);

        // The HUD and footer strips are drawn by the vector renderer, but they set their text in
        // the same compiled face as the canvas, so it has to be handed over before the first frame.
        _chrome.UsePixelFont(Font);

        _lightImage = Raylib.GenImageColor(_viewCells + 1, _viewCells + 1, Color.Black);
        _light = Raylib.LoadTextureFromImage(_lightImage);
        Raylib.SetTextureFilter(_light, TextureFilter.Bilinear);
        Raylib.SetTextureWrap(_light, TextureWrap.Clamp);
    }

    /// <summary>Gets the theme being drawn.</summary>
    public string ThemeId => _themeId;

    /// <summary>Gets the compiled font, shared with the campaign cards.</summary>
    public PixelFont Font { get; }

    /// <summary>Gets the canvas width in atlas pixels.</summary>
    public int CanvasWidth => _view.Width;

    /// <summary>Gets the canvas height in atlas pixels.</summary>
    public int CanvasHeight => _view.Height;

    /// <summary>
    /// Chooses the theme whose atlas the next frames are drawn from.
    /// </summary>
    /// <param name="themeId">The floor's theme id, for example <c>shallows</c>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="themeId"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">
    /// Thrown when no committed atlas has that id. A floor with no art must fail loudly, not fall
    /// back to another floor's palette.
    /// </exception>
    public void SetTheme(string themeId)
    {
        ArgumentNullException.ThrowIfNull(themeId);

        if (string.Equals(themeId, _themeId, StringComparison.Ordinal))
        {
            return;
        }

        if (string.Equals(themeId, PixelFont.AtlasId, StringComparison.Ordinal))
        {
            throw new KeyNotFoundException("'font' is the text sheet, not a floor theme.");
        }

        if (!_manifest.ContainsKey(themeId))
        {
            throw new KeyNotFoundException(
                $"No committed atlas for theme '{themeId}'. Known themes: {string.Join(", ", _manifest.Keys)}.");
        }

        _themeId = themeId;
        _style = FloorStyleCatalog.For(themeId);
    }

    /// <summary>
    /// Tells the renderer which floor it is drawing, so the HUD can say its name and the cards can
    /// carry its emblem. Called once per floor, beside <see cref="SetTheme"/>.
    /// </summary>
    /// <param name="floor">The floor about to be played.</param>
    /// <param name="conditions">
    /// The descent conditions riding on this floor, or null for a plain floor. They ride the HUD
    /// as small marks beside the floor name, so the player always knows what is bending the rules.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="floor"/> is null.</exception>
    public void SetFloor(FloorDefinition floor, IReadOnlyList<DescentCondition>? conditions = null)
    {
        ArgumentNullException.ThrowIfNull(floor);

        _floorChrome = FloorChrome.For(floor, conditions);
    }

    /// <summary>Forgets which cells have been explored, for the start of a new floor.</summary>
    public void Reset()
    {
        _explored.Clear();
        _levelsPrimed = false;
        _playerFacing = Direction.South;
        _enemyFacings.Clear();
        _chrome.Reset();
    }

    /// <inheritdoc />
    public void Draw(GameState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var atlas = Atlas;

        // Floors are not all the same size: the gallery is 21x21 and the warren is 11x11. The
        // viewport is sized from the lantern, but the maze bounds have to come from the floor
        // being drawn, not from the settings the renderer was constructed with.
        _rows = state.Maze.Rows;
        _columns = state.Maze.Columns;

        TrackFacing(state);
        Follow(state);
        TrackExploration(state);
        EaseLight(state);

        _view.Begin(CanvasColour);

        // The camera glides by the pixel, so the edge cells are half in view: everything of the
        // floor is clipped to the viewport rather than spilling into the canvas margin.
        BeginViewport();
        DrawCells(state, atlas);
        DrawProps(state, atlas);
        DrawSafeRoom(state);
        DrawEntities(state, atlas);
        DrawLight();
        DrawBloomMarks(state, atlas);
        DrawHunterMarks(state, atlas);
        DrawAmbience();
        Raylib.EndScissorMode();

        DrawRelicAnnouncement(state);
        PixelView.End();

        // The chrome is the existing HUD: pulled, glass status strip and hints. It draws in window
        // pixels, so it is applied after the canvas is scaled up, in the letterbox around it.
        var fit = _view.Present(RaylibLayout.HudHeight, RaylibLayout.FooterHeight, Margin, Backdrop());
        _chrome.DrawOverlay(state, _floorChrome);
    }

    /// <summary>Releases the canvas, the light texture and every loaded atlas.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        foreach (var atlas in _atlases.Values)
        {
            atlas.Dispose();
        }

        _atlases.Clear();
        Font.Dispose();

        if (_light.Id != 0)
        {
            Raylib.UnloadTexture(_light);
        }

        if (_lightImage.Width > 0)
        {
            Raylib.UnloadImage(_lightImage);
        }

        _view.Dispose();
    }
}
