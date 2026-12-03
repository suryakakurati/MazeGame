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
/// Plays a whole campaign in a Raylib window: the title, a floor intro, the floor itself, the
/// floor-cleared card and the run summary.
/// </summary>
/// <remarks>
/// <para>
/// The frontend owns the screen state and the timers; the rules stay in Core. A floor is cleared
/// when its <see cref="GameState.Status"/> becomes <see cref="GameStatus.Won"/>, which is progress
/// rather than victory — <see cref="Campaign.TryAdvanceFloor"/> builds the next floor with the
/// hearts the player has left.
/// </para>
/// <para>
/// Starting a run is a call to the injected factory, so a replay is a fresh campaign with full
/// hearts and fresh floors. The renderer only remembers explored cells, which are cleared on every
/// new floor.
/// </para>
/// </remarks>
internal static partial class RaylibFrontend
{
    /// <summary>Menu entries on the title screen.</summary>
    private const int MenuItemCount = 5;

    private const int DescendItem = 0;

    /// <summary>The saved run, offered only while there is one.</summary>
    private const int ContinueItem = 1;

    private const int TutorialItem = 2;

    private const int CodexItem = 3;

    private const int LeaveItem = 4;

    /// <summary>The pause menu's five entries.</summary>
    private const int PauseContinueItem = 0;

    /// <summary>The page that lists every card and relic the run is carrying.</summary>
    private const int PauseDetailsItem = 1;

    private const int PauseCodexItem = 2;

    /// <summary>Leaves the run on the title, keeping it for CONTINUE.</summary>
    private const int PauseSaveQuitItem = 3;

    /// <summary>Leaves the run on the title and throws it away.</summary>
    private const int PauseQuitItem = 4;

    /// <summary>How long a floor intro card stays up before play begins.</summary>
    private const double IntroSeconds = 1.6;

    /// <summary>
    /// Opens the window and plays campaigns until the player leaves.
    /// </summary>
    /// <param name="config">The settings the window geometry is built from.</param>
    /// <param name="createCampaign">
    /// Builds a fresh run. Called on the first descent and on every new run, so a restart always
    /// starts on floor 1 with full hearts.
    /// </param>
    /// <param name="restoreCampaign">
    /// Rebuilds a saved run for CONTINUE. Called only when the player asks for it and a save
    /// exists.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when a window was opened and the session ran;
    /// <see langword="false"/> when no window is available (for example on a headless
    /// machine), so the caller can fall back to the console frontend.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="config"/> or <paramref name="createCampaign"/> is null.
    /// </exception>
    public static bool TryRun(
        GameConfig config,
        Func<Campaign> createCampaign,
        Func<RunSnapshot, Campaign> restoreCampaign)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(createCampaign);
        ArgumentNullException.ThrowIfNull(restoreCampaign);

        var (width, height) = RaylibLayout.WindowSize(config);

        // Warnings only: Raylib's startup banner would otherwise be printed over the ending.
        Raylib.SetTraceLogLevel(TraceLogLevel.Warning);

        // Draggable and maximisable: the canvas scales by a whole number to whatever room the frame
        // gives it, so a bigger window is a bigger view rather than a blurrier one.
        Raylib.SetConfigFlags(ConfigFlags.ResizableWindow);
        Raylib.InitWindow(width, height, RaylibLayout.Title);
        Raylib.SetWindowMinSize(RaylibLayout.MinWindowWidth, RaylibLayout.MinWindowHeight);

        // Raylib closes the window on Escape by default, which would quit the game before the loop
        // below ever sees the key: Escape is the pause key in play, "back" on the tutorial and the
        // practice floor, and a cancel while aiming. Only the title's LEAVE ends the session, so
        // the exit key is cleared and WindowShouldClose listens to the window's close button alone.
        Raylib.SetExitKey(KeyboardKey.Null);

        if (!Raylib.IsWindowReady())
        {
            Console.WriteLine("No game window available; falling back to the console version.");
            Raylib.CloseWindow();
            return false;
        }

        Raylib.SetTargetFPS(RaylibLayout.TargetFps);

        try
        {
            var lastRun = RunLoop(config, createCampaign, restoreCampaign);

            // Only report an outcome if there is one: leaving from the title, or mid-run, should
            // not print a summary for a run the player walked away from.
            if (lastRun is not null)
            {
                if (lastRun.Status == CampaignStatus.Lost)
                {
                    Console.WriteLine(ConsoleFrontend.DescribeEnding(GameStatus.Caught));
                }
                else if (lastRun.Status == CampaignStatus.Won)
                {
                    Console.WriteLine(
                        $"You escaped the depths: {lastRun.FloorCount} floors, {lastRun.Hearts} hearts left.");
                }
            }
        }
        finally
        {
            Raylib.CloseWindow();
        }

        return true;
    }


    /// <summary>Which screen the window is showing.</summary>
    private enum Screen
    {
        /// <summary>The title menu.</summary>
        Title,

        /// <summary>The guided tutorial, read before a run.</summary>
        Tutorial,

        /// <summary>The practice floor: the tutorial's loop, walked once.</summary>
        Practice,

        /// <summary>The card catalog, readable from the title or from a pause.</summary>
        Codex,

        /// <summary>A pause menu drawn over a frozen floor.</summary>
        Paused,

        /// <summary>A floor card, before its first frame of play.</summary>
        FloorIntro,

        /// <summary>A floor being played.</summary>
        Play,

        /// <summary>The card shown after a floor that is not the last one.</summary>
        FloorCleared,

        /// <summary>The choice between two floors.</summary>
        Draft,

        /// <summary>The choice of a descent condition at a gate.</summary>
        ConditionDraft,

        /// <summary>An open safe-room card, drawn over the paused floor.</summary>
        Room,

        /// <summary>The Echo's card: the gardener's voice, read over a frozen floor.</summary>
        Echo,

        /// <summary>The relic card, opened the moment an altar is touched.</summary>
        Relic,

        /// <summary>The run details: every card and relic the run is carrying.</summary>
        RunDetails,

        /// <summary>The run summary after the final floor.</summary>
        RunComplete,

        /// <summary>The run summary after the last heart was spent.</summary>
        RunLost,
    }

    /// <summary>What the player asked for on the title screen.</summary>
    private enum TitleChoice
    {
        /// <summary>Nothing yet: keep showing the title.</summary>
        None,

        /// <summary>Start a run.</summary>
        Descend,

        /// <summary>Resume the saved run.</summary>
        Continue,

        /// <summary>Open the guided tutorial.</summary>
        Tutorial,

        /// <summary>Open the card catalog.</summary>
        Codex,

        /// <summary>Close the window.</summary>
        Quit,
    }
}
