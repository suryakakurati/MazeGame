using System;
using MazeGame.Core.Game;
using MazeGame.Core.Maze;
using MazeGame.UI.Audio;
using MazeGame.UI.Input;
using MazeGame.UI.Persistence;
using MazeGame.UI.Rendering;
using MazeGame.UI.Rendering.Pixels;
using Raylib_cs;
using MazeGame.Core.Game.Content;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Tutorial;

namespace MazeGame.UI.Frontends;

/// <summary>
/// Turns keys into one command per frame: walking, sprinting and the five verbs.
/// </summary>
internal static partial class RaylibFrontend
{
    /// <summary>
    /// Reads one command for this frame. Escape is not a command: play reads it as the pause,
    /// and no command in the game can end a run.
    /// </summary>
    /// <param name="state">The floor being played.</param>
    /// <param name="walk">The walking gate's memory across frames.</param>
    /// <param name="now">Seconds since the window opened.</param>
    /// <param name="command">The command to apply, when one was read.</param>
    /// <returns><see langword="true"/> when a command is waiting.</returns>
    private static bool TryReadCommand(GameState state, StepRepeat walk, double now, out GameCommand command)
    {
        // Walking is a tap or a hold (see ReadWalk). The aim cursor stays press-based: holding a
        // direction there would fly across the map.
        if (ReadDirection(state, walk, now) is { } direction)
        {
            command = direction;
            return true;
        }

        // E is the room's key. It is read even outside a room so the press does nothing visible
        // rather than falling through to a powerup.
        if (Pressed(KeyboardKey.E))
        {
            command = GameCommand.Interact;
            return true;
        }

        if (Pressed(KeyboardKey.Space))
        {
            command = GameCommand.Blink;
            return true;
        }

        if (Pressed(KeyboardKey.V))
        {
            command = GameCommand.Veil;
            return true;
        }

        if (Pressed(KeyboardKey.T))
        {
            command = GameCommand.Drag;
            return true;
        }

        if (Pressed(KeyboardKey.L))
        {
            command = GameCommand.Lantern;
            return true;
        }

        if (Pressed(KeyboardKey.F))
        {
            command = GameCommand.Shove;
            return true;
        }

        command = default;
        return false;
    }

    /// <summary>
    /// Returns the direction the player is asking for this frame, or null when nothing should be
    /// sent.
    /// </summary>
    /// <param name="state">The floor being played, for aiming and its step cooldown.</param>
    /// <param name="walk">The walking gate's memory across frames.</param>
    /// <param name="now">Seconds since the window opened.</param>
    /// <returns>A direction command, or null when the frame sends none.</returns>
    /// <remarks>
    /// While aiming the cursor moves on key presses, not holds, so its step stays one cell per tap.
    /// Walking goes through <see cref="ReadWalk"/>, which is where tap-versus-hold is decided.
    /// </remarks>
    private static GameCommand? ReadDirection(GameState state, StepRepeat walk, double now)
    {
        return ReadWalk(state, walk, now);
    }

    /// <summary>
    /// Reads walking: a tap is exactly one tile, a hold repeats, and sprint only makes the repeat
    /// faster.
    /// </summary>
    /// <param name="state">The floor being played, for its step cooldown.</param>
    /// <param name="walk">The gate's memory: which direction is down and for how long.</param>
    /// <param name="now">Seconds since the window opened.</param>
    /// <returns>A direction to send this frame, or null when nothing should be sent.</returns>
    /// <remarks>
    /// <para>
    /// The old version sent the held direction every frame, so a tap that lasted a couple of
    /// frames left a press in the buffer and could move a second tile after the player had let go.
    /// A fresh press now sends exactly one command — which the state buffers if the last step is
    /// still cooling down, so a tap is worth one tile even when pressed early.
    /// </para>
    /// <para>
    /// A hold repeats on the frame the previous step ends, at the cadence of that step, so holding
    /// down a direction walks continuously from the second tile on — no extra wait, and no rate the
    /// input invents. Sprint shortens the step in Core, and because the repeat reads the step that
    /// actually happened it speeds the walk up with it until the stamina bar is empty.
    /// </para>
    /// </remarks>
    private static GameCommand? ReadWalk(GameState state, StepRepeat walk, double now)
    {
        var held = HeldDirection();

        if (walk.Next(held, state.IsPlayerStepping, now, state.LastPlayerStepSeconds) is not { } direction)
        {
            return null;
        }

        return ToCommand(direction);
    }

    /// <summary>
    /// Returns the direction whose key is down, or null when none is.
    /// </summary>
    private static Direction? HeldDirection()
    {
        if (Held(KeyboardKey.W) || Held(KeyboardKey.Up))
        {
            return Direction.North;
        }

        if (Held(KeyboardKey.S) || Held(KeyboardKey.Down))
        {
            return Direction.South;
        }

        if (Held(KeyboardKey.A) || Held(KeyboardKey.Left))
        {
            return Direction.West;
        }

        return Held(KeyboardKey.D) || Held(KeyboardKey.Right) ? Direction.East : null;
    }

    /// <summary>
    /// Returns the movement command for a direction.
    /// </summary>
    private static GameCommand ToCommand(Direction direction) => direction switch
    {
        Direction.North => GameCommand.MoveNorth,
        Direction.South => GameCommand.MoveSouth,
        Direction.West => GameCommand.MoveWest,
        _ => GameCommand.MoveEast,
    };

    /// <summary>
    /// Returns the movement command for a key pair, or null when neither key is down.
    /// </summary>
    private static GameCommand? DirectionOf(
        Func<KeyboardKey, bool> isDown,
        KeyboardKey primary,
        KeyboardKey alternate)
    {
        if (!isDown(primary) && !isDown(alternate))
        {
            return null;
        }

        return primary switch
        {
            KeyboardKey.W => GameCommand.MoveNorth,
            KeyboardKey.S => GameCommand.MoveSouth,
            KeyboardKey.A => GameCommand.MoveWest,
            _ => GameCommand.MoveEast,
        };
    }

    /// <summary>
    /// Tests a key press including the operating system's auto-repeat. Used for the aim cursor,
    /// the menus and the draft, where one tap is one action.
    /// </summary>
    private static bool Pressed(KeyboardKey key) =>
        Raylib.IsKeyPressed(key) || Raylib.IsKeyPressedRepeat(key);

    /// <summary>Tests whether a key is being held, which is how walking and sprint are read.</summary>
    private static bool Held(KeyboardKey key) => Raylib.IsKeyDown(key);
}
