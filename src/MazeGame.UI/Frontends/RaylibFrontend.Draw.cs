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
/// Draws the current screen, always over the floor it belongs to.
/// </summary>
internal static partial class RaylibFrontend
{
    /// <summary>
    /// Draws one frame for the current screen. The game frame is always drawn underneath the
    /// campaign cards, so a cleared floor still shows where the player was standing.
    /// </summary>
    private static void DrawFrame(
        Screen screen,
        int selected,
        Campaign? campaign,
        PixelRenderer pixels,
        int tutorialPage = 0,
        int codexScroll = 0,
        PracticeTutorial? practice = null,
        bool hasContinue = false,
        int gardenBlooms = 0,
        int detailsScroll = 0)
    {
        Raylib.BeginDrawing();

        if (screen == Screen.Title)
        {
            RaylibRenderer.DrawTitle(pixels.Font, selected, hasContinue, gardenBlooms);
        }
        else if (screen == Screen.Tutorial)
        {
            PixelCards.DrawTutorial(pixels.Font, tutorialPage, RaylibRenderer.AccentFor("shallows"));
        }
        else if (screen == Screen.Codex)
        {
            PixelCards.Codex(pixels.Font, codexScroll, RaylibRenderer.AccentFor("shallows"));
        }
        else if (screen == Screen.Practice && practice is not null)
        {
            // The lesson is drawn over its own chamber: the floor underneath is the real one.
            pixels.Draw(practice.Floor);
            PixelCards.Practice(pixels.Font, practice, RaylibRenderer.AccentFor("shallows"));
        }
        else
        {
            pixels.Draw(campaign!.Floor);

            switch (screen)
            {
                case Screen.FloorIntro:
                    PixelCards.FloorIntro(
                        pixels.Font,
                        campaign.CurrentFloor,
                        campaign.FloorCount,
                        RaylibRenderer.AccentFor(campaign.CurrentFloor.ThemeId),
                        campaign.ActiveConditions);
                    break;

                case Screen.Room:
                    PixelCards.Room(
                        pixels.Font,
                        campaign,
                        selected,
                        RaylibRenderer.AccentFor(campaign.CurrentFloor.ThemeId));
                    break;

                case Screen.ConditionDraft:
                    PixelCards.ConditionPick(
                        pixels.Font,
                        campaign.ConditionOffer!,
                        selected,
                        RaylibRenderer.AccentFor(campaign.CurrentFloor.ThemeId));
                    break;

                case Screen.FloorCleared:
                    PixelCards.FloorCleared(
                        pixels.Font,
                        campaign.CurrentFloor,
                        campaign.Hearts,
                        RaylibRenderer.AccentFor(campaign.CurrentFloor.ThemeId),
                        campaign.CurrentPage,
                        campaign.CurrentMoodLine,
                        campaign.GardenCount);
                    break;

                case Screen.Echo:
                    PixelCards.Echo(
                        pixels.Font,
                        campaign.CurrentPage.Title,
                        campaign.Floor.EchoLines,
                        RaylibRenderer.AccentFor(campaign.CurrentFloor.ThemeId));
                    break;

                case Screen.Relic:
                    PixelCards.RelicFound(
                        pixels.Font,
                        campaign.Floor.Relic!.Value,
                        RaylibRenderer.AccentFor(campaign.CurrentFloor.ThemeId));
                    break;

                case Screen.RunDetails:
                    PixelCards.RunDetails(
                        pixels.Font,
                        campaign,
                        detailsScroll,
                        RaylibRenderer.AccentFor(campaign.CurrentFloor.ThemeId));
                    break;

                case Screen.Draft:
                    PixelCards.Draft(
                        pixels.Font,
                        campaign,
                        selected,
                        RaylibRenderer.AccentFor(campaign.CurrentFloor.ThemeId));
                    break;

                case Screen.Paused:
                    PixelCards.Pause(pixels.Font, selected);
                    break;

                case Screen.RunComplete:
                    PixelCards.RunComplete(
                        pixels.Font,
                        campaign.FloorCount,
                        campaign.Hearts,
                        RaylibRenderer.AccentFor(campaign.CurrentFloor.ThemeId),
                        campaign.CurrentFloor.ThemeId,
                        campaign.GardenCount);
                    break;

                case Screen.RunLost:
                    // The run's score is how far it got, so the death card names the floor it
                    // ended on. The campaign, not the renderer, knows the number.
                    PixelCards.Caught(
                        pixels.Font,
                        campaign.FloorNumber,
                        campaign.FloorCount,
                        campaign.CurrentFloor.Name);
                    break;
            }
        }

        Raylib.EndDrawing();
    }
}
