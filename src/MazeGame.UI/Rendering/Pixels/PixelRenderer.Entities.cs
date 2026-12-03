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
/// The cast and the marks over the world: bloom rings, hunter silhouettes and their frames, the Echo, the relic and its announcement, the gilded locks and each floor's curiosity.
/// </summary>
public sealed partial class PixelRenderer
{
    /// <summary>Draws the keys, the arch, the wisp, the barriers and the two figures.</summary>
    private void DrawEntities(GameState state, TileAtlas atlas)
    {
        var time = Raylib.GetTime();
        var frame = (int)(time * 3.0) % 3;

        // The bloom glow a card grants after a catch: a warm halo behind every bloom the rules
        // have just revealed, pulsing so it reads as a glow rather than as a bright tile.
        var glowing = state.IsBloomGlowActive;
        var halo = 0.55 + (0.45 * Math.Sin(time * 7.0));

        foreach (var key in state.Keys)
        {
            if (!Known(state, key) || !OnScreen(key))
            {
                continue;
            }

            if (glowing)
            {
                var keyX = CanvasX(key.Column) + (PixelLayout.CellSize / 2);
                var keyY = CanvasY(key.Row) + (PixelLayout.CellSize / 2);

                Raylib.DrawCircle(keyX, keyY, 7.0f, new Color(255, 232, 158, 70 + (int)(90 * halo)));
                Raylib.DrawCircle(keyX, keyY, 4.5f, new Color(255, 246, 205, 110 + (int)(90 * halo)));
            }

            atlas.Draw($"key-{(frame + (key.Column + key.Row)) % 3}", CanvasX(key.Column), CanvasY(key.Row));
        }

        // The Echo: a standing memorial stone with a slit of cold light, drawn from primitives
        // rather than from a bloom tile. It used to borrow the key art, which made the one
        // story beat on the floor look like a pickup; a grave marker cannot be mistaken for one.
        // It keeps its place after it has been heard, greyed out.
        if (state.EchoCell is { } echo && Known(state, echo) && OnScreen(echo))
        {
            var cellX = CanvasX(echo.Column);
            var cellY = CanvasY(echo.Row);
            var pale = state.IsEchoRead ? EchoDim : EchoPale;
            var alpha = state.IsEchoRead
                ? (byte)140
                : (byte)(110 + (130 * (0.5 + (0.5 * Math.Sin(time * 2.2)))));
            var glow = new Color(pale.R, pale.G, pale.B, alpha);
            const int Cell = PixelLayout.CellSize;

            // The slab leans a little: a 6-wide body with the top row offset by one pixel.
            Raylib.DrawRectangle(cellX + 5, cellY + 4, 6, 9, RoomShade);
            Raylib.DrawRectangle(cellX + 6, cellY + 3, 4, 1, RoomShade);

            // The slit of light, and the crossbar that makes it a marker rather than a face.
            Raylib.DrawRectangle(cellX + 7, cellY + 5, 2, 7, glow);
            Raylib.DrawRectangle(cellX + 4, cellY + 7, 8, 2, glow);

            if (!state.IsEchoRead)
            {
                const int Dot = 2;
                var far = Cell - Dot - 2;

                Raylib.DrawRectangle(cellX + 2, cellY + 2, Dot, Dot, glow);
                Raylib.DrawRectangle(cellX + far, cellY + 2, Dot, Dot, glow);
                Raylib.DrawRectangle(cellX + 2, cellY + far, Dot, Dot, glow);
                Raylib.DrawRectangle(cellX + far, cellY + far, Dot, Dot, glow);
            }
        }

        DrawLocks(state);
        DrawCuriosity(state);
        DrawRelic(state);

        if (state.Exit is var exit && Known(state, exit) && OnScreen(exit))
        {
            atlas.Draw(
                state.IsExitUnlocked ? "arch-open" : "arch-locked",
                CanvasX(exit.Column),
                CanvasY(exit.Row));
        }

        var hunters = state.Enemies;

        for (var index = 0; index < hunters.Count; index++)
        {
            var hunter = hunters[index];

            if (!OnScreen(hunter.Cell) && !OnScreen(hunter.From))
            {
                continue;
            }

            var facing = index < _enemyFacings.Count ? _enemyFacings[index] : Direction.South;

            // A hunter's step is as long as its clock, so it slides the whole way between two
            // cells rather than appearing on the next one.
            var (hunterRow, hunterColumn) = PixelLayout.Glide(hunter.From, hunter.Cell, hunter.StepFraction);

            // A pool of dark red under its feet, as if the floor stains where it stands.
            Raylib.DrawEllipse(
                CanvasX(hunterColumn) + (PixelLayout.CellSize / 2),
                CanvasY(hunterRow) + PixelLayout.CellSize - 1,
                7f,
                2.5f,
                hunter.Stunned ? new Color(20, 30, 60, 110) : new Color(70, 0, 6, 130));

            atlas.Draw(
                $"killer-{NameOf(facing)}-{EnemyFrame(hunter)}",
                CanvasX(hunterColumn),
                CanvasY(hunterRow),
                hunter.Stunned ? Stunned : Color.White);
        }

        atlas.Draw(
            $"player-{NameOf(_playerFacing)}-{PlayerFrame(state)}",
            CanvasX(_playerAt.Column),
            CanvasY(_playerAt.Row));

        // The tide is a wash over the whole frame rather than a change to the tiles: the water does
        // not replace the hall, it sits over it, and the player can still read the floorplan the
        // lantern gives them.
        if (state.IsTideIn)
        {
            var breath = 0.5 + (0.5 * Math.Sin(time * 1.7));
            Raylib.DrawRectangle(
                0,
                0,
                CanvasWidth,
                CanvasHeight,
                new Color(36, 92, 132, 40 + (int)(22 * breath)));

            for (var line = 0; line < 5; line++)
            {
                var y = (int)((time * 9.0) + (line * 37)) % Math.Max(1, CanvasHeight);
                Raylib.DrawRectangle(0, y, CanvasWidth, 1, new Color(150, 210, 240, 20));
            }
        }
    }

    /// <summary>
    /// Marks every bloom the player has seen so it cannot be mistaken for scenery: a pulsing gold
    /// halo, a gold outline traced around the flower's own pixels, and a twinkle above it.
    /// </summary>
    /// <param name="state">The floor being drawn.</param>
    /// <param name="atlas">The floor's atlas, for the bloom tile and its outline.</param>
    /// <remarks>
    /// The floors are full of flowers — props, emblems, signature objects — and several themes
    /// paint them in the same hue as the bloom, so the bloom alone could not be told apart. This
    /// is drawn after the lightmap on purpose: the darkness multiplies everything under it, and
    /// the one thing the player is looking for has to read at the edge of the lantern too. The
    /// gold is <see cref="BloomGold"/>, which no floor uses for its scenery.
    /// </remarks>
    private void DrawBloomMarks(GameState state, TileAtlas atlas)
    {
        var time = Raylib.GetTime();
        var frame = (int)(time * 3.0) % 3;
        const int Half = PixelLayout.CellSize / 2;

        foreach (var key in state.Keys)
        {
            if (!Known(state, key) || !OnScreen(key))
            {
                continue;
            }

            var x = CanvasX(key.Column);
            var y = CanvasY(key.Row);

            // Each bloom breathes on its own phase, so a room with three of them shimmers
            // rather than blinking in unison.
            var phase = (key.Row * 1.3) + (key.Column * 0.7);
            var pulse = 0.5 + (0.5 * Math.Sin((time * 3.2) + phase));

            // A remembered bloom (out of the torch, still in memory) keeps its mark, a little
            // quieter, so the player can walk back to one they passed.
            var strength = state.IsVisible(key) ? 1.0 : 0.7;

            Raylib.DrawCircle(x + Half, y + Half, 10.0f, Alpha(BloomGold, (35 + (35 * pulse)) * strength));
            Raylib.DrawCircle(x + Half, y + Half, 6.5f, Alpha(BloomGlow, (45 + (45 * pulse)) * strength));

            var tile = $"key-{(frame + (key.Column + key.Row)) % 3}";

            atlas.DrawOutline(tile, x, y, Alpha(BloomGold, (190 + (65 * pulse)) * strength));
            atlas.Draw(tile, x, y);

            // A four-point twinkle over the flower's shoulder, flaring on the pulse.
            if (pulse > 0.35)
            {
                var sparkle = Alpha(BloomGlow, 255 * strength * pulse);
                var sx = x + PixelLayout.CellSize - 3;
                var sy = y + 1;

                Raylib.DrawRectangle(sx, sy - 1, 1, 3, sparkle);
                Raylib.DrawRectangle(sx - 1, sy, 3, 1, sparkle);

                if (pulse > 0.8)
                {
                    Raylib.DrawRectangle(sx, sy - 2, 1, 5, sparkle);
                    Raylib.DrawRectangle(sx - 2, sy, 5, 1, sparkle);
                }
            }
        }
    }

    /// <summary>
    /// Gives every hunter in the light a blood-red rim and burning eyes, drawn over the darkness.
    /// </summary>
    /// <param name="state">The floor being drawn.</param>
    /// <param name="atlas">The floor's atlas, for the hunter's outline.</param>
    /// <remarks>
    /// <para>
    /// The hunter's cloak is the darkest colour on the floor, so under the lightmap its body is
    /// close to black: what the player sees is a red outline around a shape, and two eyes. That
    /// is drawn here, after the light, so it does not sink into the dark with the body.
    /// </para>
    /// <para>
    /// The marks are scaled by the eased light where the hunter stands, so a hunter in the dark
    /// stays hidden exactly as before — this never shows the player something the torch does not
    /// — and one walking into the light fades in rather than popping. A stunned hunter's rim goes
    /// cold blue and its eyes go out; a sleeping one keeps its rim but shuts its eyes.
    /// </para>
    /// </remarks>
    private void DrawHunterMarks(GameState state, TileAtlas atlas)
    {
        var hunters = state.Enemies;
        var time = Raylib.GetTime();

        for (var index = 0; index < hunters.Count; index++)
        {
            var hunter = hunters[index];

            if (!OnScreen(hunter.Cell) && !OnScreen(hunter.From))
            {
                continue;
            }

            var (row, column) = PixelLayout.Glide(hunter.From, hunter.Cell, hunter.StepFraction);
            var lit = LevelAt((int)Math.Round(row), (int)Math.Round(column));

            if (lit <= LightFloor)
            {
                continue;
            }

            var strength = Math.Clamp(lit / 0.6, 0.0, 1.0);
            var facing = index < _enemyFacings.Count ? _enemyFacings[index] : Direction.South;
            var x = CanvasX(column);
            var y = CanvasY(row);
            var pulse = 0.5 + (0.5 * Math.Sin((time * 4.0) + (index * 2.1)));
            var tile = $"killer-{NameOf(facing)}-{EnemyFrame(hunter)}";

            atlas.DrawOutline(
                tile,
                x,
                y,
                Alpha(hunter.Stunned ? Stunned : HunterRim, (150 + (90 * pulse)) * strength));

            // The outline is the silhouette stamped around the figure, so the body is drawn back
            // over it — dimmed by the light it stands in, as the lightmap would have, so the
            // cloak stays a shadow inside a red rim.
            var shade = (byte)Math.Clamp((int)(lit * 255f), 0, 255);
            var body = hunter.Stunned
                ? new Color((byte)(Stunned.R * shade / 255), (byte)(Stunned.G * shade / 255), (byte)(Stunned.B * shade / 255), (byte)255)
                : new Color(shade, shade, shade, (byte)255);

            atlas.Draw(tile, x, y, body);

            if (hunter.Stunned || hunter.Dormant || facing == Direction.North)
            {
                continue;
            }

            // The eyes sit where the rig draws them: both face-on, the forward pair in profile.
            var (leftEye, rightEye) = facing switch
            {
                Direction.South => (7, 9),
                Direction.East => (9, 10),
                _ => (5, 6),
            };
            const int EyeRow = 4;

            foreach (var eye in (ReadOnlySpan<int>)[leftEye, rightEye])
            {
                Raylib.DrawCircle(x + eye, y + EyeRow, 2.5f, Alpha(HunterRim, (60 + (70 * pulse)) * strength));
                Raylib.DrawRectangle(x + eye, y + EyeRow, 1, 1, Alpha(HunterEye, 255 * strength));
            }
        }
    }

    /// <summary>Returns a colour with its alpha replaced, clamped to a byte.</summary>
    private static Color Alpha(Color colour, double alpha) =>
        new(colour.R, colour.G, colour.B, (byte)Math.Clamp((int)Math.Round(alpha), 0, 255));

    /// <summary>Draws the Gilded Cage's three locks, shut or thrown.</summary>
    /// <param name="state">The floor being drawn.</param>
    private void DrawLocks(GameState state)
    {
        if (state.Locks.Count == 0)
        {
            return;
        }

        var time = Raylib.GetTime();

        foreach (var cell in state.Locks)
        {
            if (!Known(state, cell) || !OnScreen(cell))
            {
                continue;
            }

            var x = CanvasX(cell.Column);
            var y = CanvasY(cell.Row);
            var thrown = state.IsLockThrown(cell);
            var gold = thrown
                ? new Color(112, 96, 58, 190)
                : new Color(236, 198, 104, 235);
            var light = thrown
                ? new Color(70, 62, 42, 120)
                : new Color(255, 240, 186, (int)(150 + (90 * (0.5 + (0.5 * Math.Sin(time * 3.0))))));

            // A gilded cage: a small barred box with a ring on top. Thrown, it hangs open and grey.
            Raylib.DrawRectangle(x + 3, y + 6, 10, 8, light);
            Raylib.DrawRectangle(x + 4, y + 7, 8, 6, gold);
            Raylib.DrawRectangle(x + 5, y + 3, 6, 1, gold);
            Raylib.DrawRectangle(x + 4, y + 4, 1, 2, gold);
            Raylib.DrawRectangle(x + 11, y + 4, 1, 2, gold);

            if (thrown)
            {
                // The door is swung out: one bar standing clear of the box.
                Raylib.DrawRectangle(x + 13, y + 6, 1, 6, gold);
            }
            else
            {
                Raylib.DrawRectangle(x + 7, y + 7, 1, 5, new Color(96, 74, 34, 220));
                Raylib.DrawRectangle(x + 9, y + 7, 1, 5, new Color(96, 74, 34, 220));
            }
        }
    }

    /// <summary>Draws the floor's one optional find, in its three forms.</summary>
    /// <param name="state">The floor being drawn.</param>
    /// <remarks>
    /// Each is drawn from primitives rather than from a tile because there are three of them and
    /// they have to be told apart at a glance in the dark: a bell, a box, a lit stone. Once spent
    /// they stay where they were, greyed out, so the player can see what they walked past.
    /// </remarks>
    private void DrawCuriosity(GameState state)
    {
        if (state.CuriosityCell is not { } cell || !Known(state, cell) || !OnScreen(cell))
        {
            return;
        }

        var x = CanvasX(cell.Column);
        var y = CanvasY(cell.Row);
        var time = Raylib.GetTime();
        var spent = state.IsCuriositySpent;
        var pulse = 0.5 + (0.5 * Math.Sin(time * 2.6));

        if (spent)
        {
            Raylib.DrawRectangle(x + 5, y + 6, 6, 5, new Color(74, 82, 84, 150));
            return;
        }

        switch (state.Curiosity)
        {
            case CuriosityKind.Bell:
                {
                    var gold = new Color(240, 214, 138, (int)(190 + (60 * pulse)));

                    Raylib.DrawRectangle(x + 6, y + 3, 4, 1, gold);
                    Raylib.DrawRectangle(x + 4, y + 4, 8, 1, gold);
                    Raylib.DrawRectangle(x + 5, y + 5, 6, 4, gold);
                    Raylib.DrawRectangle(x + 7, y + 9, 2, 2, gold);
                    Raylib.DrawCircle(
                        x + 8,
                        y + 12,
                        4.0f,
                        new Color((byte)255, (byte)226, (byte)150, (byte)(40 + (int)(50 * pulse))));
                    break;
                }

            case CuriosityKind.Reliquary:
                {
                    var bone = new Color(206, 198, 176, 230);
                    var seal = new Color(196, 78, 88, (int)(170 + (70 * pulse)));

                    Raylib.DrawRectangle(x + 3, y + 5, 10, 7, bone);
                    Raylib.DrawRectangle(x + 3, y + 4, 10, 1, new Color(150, 142, 124, 230));
                    Raylib.DrawRectangle(x + 7, y + 7, 2, 2, seal);
                    Raylib.DrawCircle(
                        x + 8,
                        y + 9,
                        7.0f,
                        new Color((byte)210, (byte)90, (byte)100, (byte)(34 + (int)(46 * pulse))));
                    break;
                }

            default:
                {
                    var stone = new Color(120, 148, 128, 235);
                    var flame = new Color(170, 246, 186, (int)(170 + (80 * pulse)));

                    Raylib.DrawRectangle(x + 4, y + 9, 8, 3, stone);
                    Raylib.DrawRectangle(x + 6, y + 6, 4, 3, stone);
                    Raylib.DrawRectangle(x + 7, y + 3, 2, 3, flame);
                    Raylib.DrawCircle(
                        x + 8,
                        y + 6,
                        6.0f,
                        new Color((byte)150, (byte)240, (byte)170, (byte)(36 + (int)(44 * pulse))));
                    break;
                }
        }
    }

    /// <summary>
    /// Draws the altar: a low plinth holding one floating relic, colour-coded by what it does.
    /// </summary>
    /// <remarks>
    /// The altar has to read as a destination, not a pickup: it is a stone with something above
    /// it rather than a glint on the floor, and its colour is the effect's family — violet for
    /// power, gold for the run's economy, green for healing. Once taken, the plinth stays, empty.
    /// </remarks>
    private void DrawRelic(GameState state)
    {
        if (state.RelicCell is not { } cell || !Known(state, cell) || !OnScreen(cell))
        {
            return;
        }

        var x = CanvasX(cell.Column);
        var y = CanvasY(cell.Row);
        var time = Raylib.GetTime();
        var pulse = 0.5 + (0.5 * Math.Sin(time * 2.1));

        // The plinth is the same whether the relic is there or gone; only the gem changes.
        Raylib.DrawRectangle(x + 3, y + 10, 10, 2, new Color(96, 92, 112, 235));
        Raylib.DrawRectangle(x + 5, y + 8, 6, 2, new Color(118, 112, 138, 235));

        if (state.IsRelicTaken || state.Relic is not { } kind)
        {
            return;
        }

        var tint = RelicTint(kind);
        var glow = new Color(tint.R, tint.G, tint.B, (byte)(52 + (int)(70 * pulse)));
        var core = new Color(tint.R, tint.G, tint.B, (byte)(190 + (int)(60 * pulse)));

        Raylib.DrawCircle(x + 8, y + 5, 6.5f, glow);
        Raylib.DrawRectangle(x + 7, y + 2, 3, 3, core);
        Raylib.DrawRectangle(x + 6, y + 4, 5, 2, core);
        Raylib.DrawRectangle(x + 7, y + 6, 3, 1, core);
    }

    /// <summary>
    /// Floats the relic's name over the explorer for a few seconds after the altar is touched.
    /// </summary>
    /// <remarks>
    /// The relic's effect is not visible until the next floor, so without a word at the moment of
    /// taking it the biggest find in the run would pass with only a chime. The name is drawn over
    /// the player rather than in the HUD so it reads as something that happened to them.
    /// </remarks>
    private void DrawRelicAnnouncement(GameState state)
    {
        if (!state.IsRelicTaken || state.Relic is not { } kind)
        {
            return;
        }

        var time = Raylib.GetTime();

        if (_announcedRelicFloor != state.Config.FloorNumber)
        {
            _announcedRelicFloor = state.Config.FloorNumber;
            _relicAnnounceUntil = time + RelicAnnounceSeconds;
        }

        var left = _relicAnnounceUntil - time;

        if (left <= 0)
        {
            return;
        }

        var fade = (byte)(255 * Math.Clamp(left / 1.2, 0, 1));
        var centre = CanvasX(_playerAt.Column) + (PixelLayout.CellSize / 2);
        var name = RelicCatalog.CardFor(kind).Name.ToUpperInvariant();

        Font.DrawCentered(name, centre, CanvasY(_playerAt.Row) - 12, 1, new Color((byte)238, (byte)228, (byte)255, fade));
    }

    /// <summary>Returns the gem colour that names a relic's family.</summary>
    /// <remarks>
    /// The family comes from Core, so a gem and the run details card agree on what red, green and
    /// gold mean instead of each keeping its own list.
    /// </remarks>
    public static Color RelicTint(RelicKind kind) => RelicCatalog.FamilyOf(kind) switch
    {
        RelicFamily.Body => new Color(132, 214, 190, 255),
        RelicFamily.Light => new Color(140, 196, 240, 255),
        RelicFamily.Hunt => new Color(190, 168, 236, 255),
        RelicFamily.Garden => new Color(232, 196, 120, 255),
        _ => new Color(224, 118, 118, 255),
    };

    /// <summary>Returns the walk-cycle frame the explorer is on.</summary>
    private static string PlayerFrame(GameState state)
    {
        if (!state.IsPlayerStepping)
        {
            return "idle";
        }

        return Math.Clamp((int)(state.PlayerStepFraction * 3.0), 0, 2) switch
        {
            0 => "walk0",
            1 => "walk1",
            _ => "walk2",
        };
    }

    /// <summary>Returns the frame a hunter is on: its gait only moves while it is stepping.</summary>
    /// <param name="hunter">The hunter to draw.</param>
    private static string EnemyFrame(HunterView hunter) =>
        hunter.From == hunter.Cell
            ? "idle"
            : hunter.StepFraction < 0.5 ? "walk0" : "walk1";

    /// <summary>Returns the name a facing is spelled with inside a tile name.</summary>
    private static string NameOf(Direction direction) => direction switch
    {
        Direction.North => "north",
        Direction.East => "east",
        Direction.South => "south",
        _ => "west",
    };
}
