using System;
using System.Collections.Generic;
using System.Text;
using MazeGame.Core.Game;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Content;
using MazeGame.Core.Game.Runs;

namespace MazeGame.UI.Rendering;

/// <summary>
/// Draws the maze and its contents as ASCII art in the terminal.
/// </summary>
/// <remarks>
/// <para>
/// This is the fallback view for machines without a window, and it plays by the same rules as
/// the graphical one — including fog of war. It therefore hides what
/// <see cref="GameState.IsVisible"/> says the player cannot see; hiding is a presentation
/// choice, the rule itself lives in Core.
/// </para>
/// <para>
/// The one thing the renderer remembers is which cells the player has already seen, so explored
/// walls and floors stay drawn faintly ('.') instead of vanishing when the torch moves on.
/// Entities are only drawn where the player can see them right now.
/// </para>
/// </remarks>
public sealed class ConsoleRenderer : IRenderer
{
    private const char PlayerSymbol = '@';
    private const char EnemySymbol = 'K';
    private const char KeySymbol = 'k';
    private const char CuriositySymbol = '!';
    private const char RelicSymbol = 'A';
    private const char LockSymbol = '#';
    private const char EchoSymbol = 'e';
    private const char ExitSymbol = 'E';
    private const char RoomSymbol = ':';
    private const char EmptySymbol = ' ';
    private const char RememberedSymbol = '.';

    /// <summary>
    /// How many cells behind the player stay remembered, so the terminal view does not turn the
    /// fog of war into a map of the whole run.
    /// </summary>
    private const int MemoryRadius = 3;

    private readonly HashSet<Cell> _explored = [];

    /// <inheritdoc />
    public void Draw(GameState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var frame = BuildFrame(state);

        // Console.Clear throws when output is redirected (a log file, a pipe). Drawing the
        // frames one after another still works there, which keeps smoke tests possible.
        if (!Console.IsOutputRedirected)
        {
            Console.Clear();
        }

        Console.Write(frame);
    }

    /// <summary>
    /// Builds the whole frame as a string so it can be written in one go, noting newly seen
    /// cells on the way.
    /// </summary>
    private string BuildFrame(GameState state)
    {
        var frame = new StringBuilder();

        var charges = state.PowerupsRemaining;

        // No ceiling: the run keeps every heart it earns, so the strip shows a count and not a
        // fraction of a cap that no longer exists.
        frame.Append("hearts ")
            .Append(state.Hearts)
            .Append("   blooms ")
            .Append(state.KeysCollected)
            .Append('/')
            .Append(state.Config.KeyCount)
            .Append("   blink ")
            .Append(charges.Blink)
            .Append("  veil ")
            .Append(charges.Veil)
            .Append("  drag ")
            .Append(charges.Drag)
            .Append("  lantern ")
            .Append(charges.Lantern)
            .Append("  shove ")
            .Append(charges.Shove)
            .Append("   exit ")
            .Append(state.IsExitUnlocked ? "OPEN" : "LOCKED");

        // The Deep's arch is stood on rather than walked into, so its hold is counted here: a
        // door that must be held for five seconds looks broken if nothing moves while you hold it.
        if (state.ExitHoldFraction > 0)
        {
            var tenths = (int)Math.Round(state.ExitHoldFraction * 10);
            frame.Append("   hold [")
                .Append('#', tenths)
                .Append('-', 10 - tenths)
                .Append("] ")
                .Append((int)Math.Round(state.ExitHoldFraction * 100))
                .Append('%');
        }

        // The Gilded Cage's locks and the Drowned Halls' tide are state the player has to be able
        // to count from a still frame: a lock left unthrown is a walk that must still happen, and
        // the tide is a window that is about to close.
        if (state.Locks.Count > 0)
        {
            frame.Append("   locks ").Append(state.LocksRemaining).Append('/').Append(state.Locks.Count);
        }

        if (state.Rule == FloorRule.Tide)
        {
            frame.Append("   tide ").Append(state.Tide.ToString().ToUpperInvariant())
                .Append(' ').Append((int)Math.Ceiling(state.TideSecondsLeft)).Append('s');
        }

        // The find is announced, not mapped: the player knows the floor holds one, and has to
        // find it. Once spent, the line is silent.
        if (state.CuriosityCell is not null && !state.IsCuriositySpent)
        {
            frame.Append("   off the path: ").Append(CuriosityCatalog.Name(state.Curiosity));
        }

        // The altar is announced the same way, by name, because the reward is the reason to walk
        // to it; the gem's colour cannot carry that in ASCII.
        if (state.Relic is { } relic && !state.IsRelicTaken)
        {
            frame.Append("   altar: ").Append(RelicCatalog.CardFor(relic).Name);
        }

        frame.Append("   ")
            .Append(state.Status)
            .AppendLine();

        var conditions = DescentConditionCatalog.Line(state.Conditions);

        if (conditions.Length > 0)
        {
            frame.AppendLine(conditions);
        }

        AppendMaze(frame, state);

        frame.AppendLine(DescribeHints(state));

        return frame.ToString();
    }

    /// <summary>
    /// Returns the one line of keys for the floor: the verbs the player still has charges for,
    /// plus walking and leaving.
    /// </summary>
    /// <param name="state">The floor being drawn.</param>
    /// <returns>The hint line.</returns>
    /// <remarks>
    /// The practice floor has no charges at all, and a Mute floor loses one: a line that lists
    /// a key which does nothing teaches the wrong thing, and the shorter line fits a terminal.
    /// </remarks>
    private static string DescribeHints(GameState state)
    {
        // A safe room is the one place nothing moves, said in the one place the player is looking.
        if (state.IsInSafeRoom)
        {
            return "SAFE ROOM — E: look around    WASD: walk    Esc: pause";
        }

        var charges = state.PowerupsRemaining;
        var verbs = new List<string>(5);

        if (charges.Blink > 0)
        {
            verbs.Add("Space: blink");
        }

        if (charges.Veil > 0)
        {
            verbs.Add("V: veil");
        }

        if (charges.Drag > 0)
        {
            verbs.Add("T: drag");
        }

        if (charges.Lantern > 0)
        {
            verbs.Add("L: lantern");
        }

        if (charges.Shove > 0)
        {
            verbs.Add("F: shove");
        }

        var line = verbs.Count == 0
            ? "WASD / arrows: move"
            : $"WASD / arrows: move    {string.Join("   ", verbs)}";

        return $"{line}    Esc: pause";
    }

    /// <summary>
    /// Appends the maze, one screen row of cell rows at a time (a wall row, then a cell row).
    /// Cell groups the player has never seen are left blank, including their outer edge, so the
    /// fog does not reveal the size or shape of the unexplored part of the maze.
    /// </summary>
    private void AppendMaze(StringBuilder frame, GameState state)
    {
        var maze = state.Maze;

        for (var row = 0; row < maze.Rows; row++)
        {
            AppendWallRow(frame, state, row);
            AppendCellRow(frame, state, row);
        }

        AppendWallRow(frame, state, row: null);
    }

    /// <summary>
    /// Appends the top edge of a row of cells, or the bottom edge of the maze when
    /// <paramref name="row"/> is <see langword="null"/>.
    /// </summary>
    private void AppendWallRow(StringBuilder frame, GameState state, int? row)
    {
        var maze = state.Maze;
        var last = maze.Columns - 1;
        var knownLast = false;

        for (var column = 0; column < maze.Columns; column++)
        {
            var known = row is { } value
                ? IsKnown(state, maze.GetCell(value, column))
                : IsKnown(state, maze.GetCell(maze.Rows - 1, column));

            if (column == last)
            {
                knownLast = known;
            }

            // A wall row is the top edge of its cells; the bottom edge of the maze is a wall
            // row for the last row of cells, so it is always solid.
            var open = row is { } current && known && !maze.HasWall(current, column, Direction.North);
            frame.Append(!known ? "    " : open ? "+   " : "+---");
        }

        frame.AppendLine(knownLast ? "+" : " ");
    }

    /// <summary>Appends the cell symbols of one row, leaving unknown cells blank.</summary>
    private void AppendCellRow(StringBuilder frame, GameState state, int row)
    {
        var maze = state.Maze;
        var last = maze.Columns - 1;
        var knownLast = false;

        for (var column = 0; column < maze.Columns; column++)
        {
            var cell = maze.GetCell(row, column);
            var known = IsKnown(state, cell);

            if (column == last)
            {
                knownLast = known;
            }

            if (!known)
            {
                frame.Append("    ");
                continue;
            }

            frame.Append(maze.HasWall(row, column, Direction.West) ? '|' : ' ');
            frame.Append(' ')
                .Append(SymbolAt(state, cell))
                .Append(' ');
        }

        frame.AppendLine(knownLast ? "|" : " ");
    }

    /// <summary>
    /// Reports whether the player can currently see or still remember <paramref name="cell"/>, which
    /// is what decides whether its walls and floor are drawn at all. A visible cell is recorded on
    /// the way; memory only reaches <see cref="MemoryRadius"/> cells, so the view is a dark cave
    /// with the room you just left in it rather than a map of everywhere you have been.
    /// </summary>
    private bool IsKnown(GameState state, Cell cell)
    {
        if (!state.IsVisible(cell))
        {
            return _explored.Contains(cell) && WithinMemory(state, cell);
        }

        _explored.Add(cell);
        return true;
    }

    /// <summary>Returns whether <paramref name="cell"/> lies within the torch's memory.</summary>
    private static bool WithinMemory(GameState state, Cell cell) =>
        Math.Abs(cell.Row - state.Player.Row) <= MemoryRadius &&
        Math.Abs(cell.Column - state.Player.Column) <= MemoryRadius;

    /// <summary>
    /// Chooses the character for a cell the player has seen. The player is drawn on top of
    /// everything, because that is the one thing the player must always be able to find.
    /// </summary>
    private static char SymbolAt(GameState state, Cell cell)
    {
        if (cell == state.Player)
        {
            return PlayerSymbol;
        }

        // Remembered cells keep their floor, but not the killer, the keys or the exit: those
        // must be seen to be known.
        if (!state.IsVisible(cell))
        {
            return RememberedSymbol;
        }

        // A hunter is drawn on its own cell; with more than one they are the same glyph, because
        // the ASCII view is about where the danger is, not which hunter it is.
        foreach (var hunter in state.Enemies)
        {
            if (hunter.Cell == cell)
            {
                return EnemySymbol;
            }
        }

        // The Echo is a landmark, not a pickup: it stays on its cell after it has been heard.
        if (state.EchoCell is { } echo && cell == echo)
        {
            return EchoSymbol;
        }

        // The safe room's floor is marked, so the detour reads as a place to go rather than as
        // nine cells that happen to be open. Nothing findable is ever placed inside it, so this
        // cannot hide a bloom.
        if (state.SafeRoom is { } room && room.Contains(cell))
        {
            return RoomSymbol;
        }

        if (state.Keys.Contains(cell))
        {
            return KeySymbol;
        }

        foreach (var lockCell in state.Locks)
        {
            if (cell == lockCell)
            {
                return state.IsLockThrown(lockCell) ? EmptySymbol : LockSymbol;
            }
        }

        if (state.CuriosityCell is { } find && cell == find)
        {
            return state.IsCuriositySpent ? EmptySymbol : CuriositySymbol;
        }

        // The plinth keeps its place after the relic is taken, marked with a full stop so the
        // player can tell an emptied altar from a wall they never visited.
        if (state.RelicCell is { } altar && cell == altar)
        {
            return state.IsRelicTaken ? RememberedSymbol : RelicSymbol;
        }

        return cell == state.Exit ? ExitSymbol : EmptySymbol;
    }
}
