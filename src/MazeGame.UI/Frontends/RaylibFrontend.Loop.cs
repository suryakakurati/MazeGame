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
/// The session loop: one frame per screen, from the title to the run summary.
/// </summary>
internal static partial class RaylibFrontend
{
    /// <summary>
    /// Runs frames until the window closes or the player leaves, switching between the title, the
    /// floor intro, play and the outcome cards.
    /// </summary>
    /// <param name="config">The settings the pixel canvas is sized from.</param>
    /// <param name="createCampaign">Builds each new run.</param>
    /// <param name="restoreCampaign">Rebuilds a saved run.</param>
    /// <returns>
    /// The run being played, or <see langword="null"/> when the player left from the title screen
    /// without ever descending.
    /// </returns>
    private static Campaign? RunLoop(
        GameConfig config,
        Func<Campaign> createCampaign,
        Func<RunSnapshot, Campaign> restoreCampaign)
    {
        // The floors are drawn from the committed atlases; the pixel renderer also paints the
        // title, the campaign cards and the HUD chrome around the canvas.
        using var pixels = new PixelRenderer(config);

        // No device is a silent game, not a broken one: the director is null on a machine with no
        // sound card, and every use of it is a no-op.
        using var audio = AudioDirector.TryCreate();

        // The save lives outside the window: a run survives a crash, and the garden outlives the
        // run. Both are read once at the start and written at each floor and at each ending.
        var saves = new SaveStore();
        var garden = saves.LoadGarden();
        Campaign? campaign = null;

        // The garden is banked once per ending: the card can be left with Escape and re-read, and
        // a second visit must not count the same run twice.
        var runBanked = false;
        var screen = Screen.Title;
        var selected = DescendItem;
        var introEndsAt = 0.0;
        var tutorialPage = 0;
        var codexScroll = 0;
        var codexReturn = Screen.Title;
        var detailsScroll = 0;
        PracticeTutorial? practice = null;

        // The relic card is shown once per floor, at the moment the altar is touched. Tracking the
        // campaign as well as the number keeps a second run from inheriting the first one's marks.
        Campaign? relicCardShown = null;
        var relicCardFloor = -1;

        // Walking is a tap or a hold, and the difference is what keeps one press worth one tile.
        // The rule itself is Core's, so it is tested without a window.
        var walk = new StepRepeat();

        while (!Raylib.WindowShouldClose())
        {
            switch (screen)
            {
                case Screen.Title:
                    switch (ReadTitleChoice(ref selected, saves.HasRun))
                    {
                        case TitleChoice.Quit:
                            return null;

                        case TitleChoice.Descend:
                            StartRun();
                            break;

                        case TitleChoice.Continue:
                            ResumeRun();
                            break;

                        case TitleChoice.Tutorial:
                            tutorialPage = 0;
                            screen = Screen.Tutorial;
                            break;

                        case TitleChoice.Codex:
                            codexScroll = 0;
                            codexReturn = Screen.Title;
                            screen = Screen.Codex;
                            break;
                    }

                    break;

                case Screen.Tutorial:
                    // A guided read, not a menu: each page is one idea, and the last one hands the
                    // player to the practice floor so they walk the loop once before descending.
                    if (Pressed(KeyboardKey.Escape))
                    {
                        screen = Screen.Title;
                        selected = TutorialItem;
                    }
                    else if (Pressed(KeyboardKey.A) || Pressed(KeyboardKey.Left) ||
                             Pressed(KeyboardKey.W) || Pressed(KeyboardKey.Up))
                    {
                        tutorialPage = Math.Max(0, tutorialPage - 1);
                    }
                    else if (Pressed(KeyboardKey.D) || Pressed(KeyboardKey.Right) ||
                             Pressed(KeyboardKey.S) || Pressed(KeyboardKey.Down))
                    {
                        tutorialPage = Math.Min(Tutorial.PageCount - 1, tutorialPage + 1);
                    }
                    else if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) ||
                             Pressed(KeyboardKey.Space))
                    {
                        if (tutorialPage >= Tutorial.PageCount - 1)
                        {
                            // The last page hands the player to the practice floor: they have
                            // read the loop, so the next beat is walking it once.
                            StartPractice();
                        }
                        else
                        {
                            tutorialPage++;
                        }
                    }
                    else if (Pressed(KeyboardKey.P))
                    {
                        StartPractice();
                    }

                    break;

                case Screen.Codex:
                    if (Pressed(KeyboardKey.S) || Pressed(KeyboardKey.Down))
                    {
                        codexScroll = Math.Min(CardCatalog.All.Count - 1, codexScroll + 1);
                    }
                    else if (Pressed(KeyboardKey.W) || Pressed(KeyboardKey.Up))
                    {
                        codexScroll = Math.Max(0, codexScroll - 1);
                    }
                    else if (Pressed(KeyboardKey.Escape) ||
                             Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter))
                    {
                        // Back to wherever the codex was opened from, with that menu's entry on
                        // the codex highlighted so the eye lands where it left.
                        screen = codexReturn;
                        selected = codexReturn == Screen.Paused ? PauseCodexItem : CodexItem;
                    }

                    break;

                case Screen.Practice:
                    if (practice is null)
                    {
                        screen = Screen.Title;
                        break;
                    }

                    if (Pressed(KeyboardKey.Escape))
                    {
                        practice = null;
                        screen = Screen.Title;
                        selected = TutorialItem;
                        break;
                    }

                    if (practice.IsComplete)
                    {
                        if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) ||
                            Pressed(KeyboardKey.Space))
                        {
                            practice = null;
                            StartRun();
                        }

                        break;
                    }

                    // The practice floor reads input exactly as a real floor does — a tap is one
                    // tile, a hold keeps walking, Shift sprints and Space blinks — so what the
                    // lesson teaches is what the descent will do. It used to read taps only, which
                    // made its own "hold a key to keep walking" untrue.
                    practice.Floor.SetSprinting(
                        Held(KeyboardKey.LeftShift) || Held(KeyboardKey.RightShift));

                    if (TryReadCommand(practice.Floor, walk, Raylib.GetTime(), out var lesson) &&
                        lesson != GameCommand.Interact)
                    {
                        GameCommands.Apply(practice.Floor, lesson);
                    }

                    // The lesson checks itself before the tick as well as after it: sprinting is
                    // counted on the frame a step starts, while Shift is still known to be down.
                    practice.Update();

                    // The floor ticks even though nothing hunts: the step is timed, so a walk has
                    // to be spent before the next tap counts.
                    practice.Floor.Tick(Raylib.GetFrameTime());
                    practice.Update();
                    audio?.Handle(practice.Floor.DrainEvents());

                    break;

                case Screen.FloorIntro:
                    if (Raylib.GetTime() >= introEndsAt || Pressed(KeyboardKey.Enter) ||
                        Pressed(KeyboardKey.KpEnter) || Pressed(KeyboardKey.Space))
                    {
                        screen = Screen.Play;
                    }

                    break;

                case Screen.Play:
                    // Escape is the pause key, not the quit key: the run only ends from a menu
                    // the player chose.
                    if (Pressed(KeyboardKey.Escape))
                    {
                        screen = Screen.Paused;
                        selected = PauseContinueItem;
                        walk.Clear();
                        campaign?.Floor.SetSprinting(false);
                        break;
                    }

                    // Sprint is a hold, so it is sampled every frame; the state decides whether it
                    // is granted (stamina, aiming, a timed floor) rather than the input layer.
                    campaign!.Floor.SetSprinting(
                        Held(KeyboardKey.LeftShift) || Held(KeyboardKey.RightShift));

                    if (TryReadCommand(campaign.Floor, walk, Raylib.GetTime(), out var command))
                    {
                        if (command == GameCommand.Interact)
                        {
                            // The room is the run's, not the floor's: the card is opened here and
                            // the floor keeps ticking (which the safe room pauses anyway).
                            if (campaign!.CanOpenRoom)
                            {
                                campaign.OpenRoom();
                                screen = Screen.Room;
                                selected = 0;
                            }
                        }
                        else
                        {
                            GameCommands.Apply(campaign.Floor, command);
                        }
                    }

                    // Measured frame time: the killer's pace must not depend on the frame rate.
                    campaign.Floor.Tick(Raylib.GetFrameTime());

                    // An altar touched during that tick becomes part of the run now rather than at
                    // the next floor, so the HUD, the next save and the run summary all agree.
                    campaign.Sync();

                    // An altar touched on this tick opens its card. It is checked before the Echo
                    // so the relic is read first; if the Echo opened on the same step, it takes the
                    // screen after this card closes.
                    if (campaign.Floor.Relic is not null && campaign.Floor.IsRelicTaken &&
                        (!ReferenceEquals(relicCardShown, campaign) || relicCardFloor != campaign.FloorNumber))
                    {
                        relicCardShown = campaign;
                        relicCardFloor = campaign.FloorNumber;
                        screen = Screen.Relic;
                    }

                    // The Echo's card owns the screen while the floor is frozen: the hunt does not
                    // resume until the player has read the gardener's last line.
                    if (campaign.Floor.IsEchoOpen)
                    {
                        screen = Screen.Echo;
                    }

                    // The floor's events are the only thing the sound layer listens to: it never
                    // diffs two frames to guess that a key was lifted.
                    audio?.Handle(campaign.Floor.DrainEvents());
                    audio?.Update(campaign.Floor, Raylib.GetFrameTime());

                    if (campaign.Floor.Status == GameStatus.Caught)
                    {
                        screen = Screen.RunLost;
                    }
                    else if (campaign.IsFloorCleared)
                    {
                        screen = campaign.IsOnLastFloor ? Screen.RunComplete : Screen.FloorCleared;
                    }

                    break;

                case Screen.Paused:
                    // The floor is frozen because Tick is simply not called on this screen: a pause
                    // that let the hunters keep walking would be a slower game, not a stop.
                    if (Pressed(KeyboardKey.Escape))
                    {
                        screen = Screen.Play;
                        selected = PauseContinueItem;
                    }
                    else if (Pressed(KeyboardKey.W) || Pressed(KeyboardKey.Up) ||
                             Pressed(KeyboardKey.A) || Pressed(KeyboardKey.Left))
                    {
                        selected = selected == PauseContinueItem ? PauseQuitItem : selected - 1;
                    }
                    else if (Pressed(KeyboardKey.S) || Pressed(KeyboardKey.Down) ||
                             Pressed(KeyboardKey.D) || Pressed(KeyboardKey.Right))
                    {
                        selected = selected == PauseQuitItem ? PauseContinueItem : selected + 1;
                    }
                    else if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) ||
                             Pressed(KeyboardKey.Space))
                    {
                        if (selected == PauseDetailsItem)
                        {
                            // Reading the run does not end the pause either: the floor stays frozen
                            // and Escape comes back to this menu.
                            detailsScroll = 0;
                            screen = Screen.RunDetails;
                        }
                        else if (selected == PauseCodexItem)
                        {
                            // Reading the catalog does not end the pause: the floor is still
                            // frozen, and Escape comes back to this menu.
                            codexScroll = 0;
                            codexReturn = Screen.Paused;
                            screen = Screen.Codex;
                        }
                        else if (selected == PauseSaveQuitItem)
                        {
                            // SAVE & QUIT is the way out for the night: the run is written now,
                            // with the hearts and blooms earned on this floor, and the title
                            // offers CONTINUE for it. Leaving this screen returns to the title
                            // rather than closing the game, the same as quitting.
                            saves.SaveRun(campaign!.Snapshot());
                            campaign = null;
                            audio?.StopMusic();
                            Raylib.SetWindowTitle(RaylibLayout.Title);
                            screen = Screen.Title;
                            selected = ContinueItem;
                        }
                        else if (selected == PauseQuitItem)
                        {
                            // Quitting the run returns to the title rather than closing the game:
                            // the title's LEAVE is the only way out for good. The save goes with
                            // it, because this is the player saying they are done with this run.
                            saves.ClearRun();
                            campaign = null;
                            audio?.StopMusic();

                            // The window title named the floor the run was on; with no run, it
                            // names the game again.
                            Raylib.SetWindowTitle(RaylibLayout.Title);
                            screen = Screen.Title;
                            selected = DescendItem;
                        }
                        else
                        {
                            screen = Screen.Play;
                            selected = PauseContinueItem;
                        }
                    }

                    break;

                case Screen.FloorCleared:
                    // Escape dismisses the card the same way Enter does: it is progress, not a
                    // decision, so "back" and "continue" are the same beat.
                    if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) ||
                        Pressed(KeyboardKey.Space) || Pressed(KeyboardKey.Escape))
                    {
                        // The cleared card is the results beat; the choice itself is the next
                        // screen. A gate comes first: the run changes its rules before it offers
                        // a card, so the draft's heart preview already includes Mute.
                        screen = campaign!.ConditionOffer is not null ? Screen.ConditionDraft : Screen.Draft;
                        selected = 0;

                        // The killer is not on this screen; drop to the bed while the cards are up.
                        audio?.SetIntensity(MusicIntensity.Calm);
                    }

                    break;

                case Screen.Echo:
                    if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) ||
                        Pressed(KeyboardKey.Space) || Pressed(KeyboardKey.Escape))
                    {
                        // Let go: the floor comes back to life exactly as it was left.
                        campaign!.Floor.CloseEcho();
                        screen = Screen.Play;
                    }

                    break;

                case Screen.Relic:
                    if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) ||
                        Pressed(KeyboardKey.Space) || Pressed(KeyboardKey.Escape))
                    {
                        // The relic is already in the run's cards (campaign.Sync did that before
                        // this card opened), so closing it only gives the floor back.
                        audio?.PlayCardResolved(true);
                        screen = Screen.Play;
                        walk.Clear();
                    }

                    break;

                case Screen.RunDetails:
                    if (Pressed(KeyboardKey.S) || Pressed(KeyboardKey.Down))
                    {
                        detailsScroll = Math.Min(
                            Math.Max(0, campaign!.Modifiers.Cards.Count - 1),
                            detailsScroll + 1);
                    }
                    else if (Pressed(KeyboardKey.W) || Pressed(KeyboardKey.Up))
                    {
                        detailsScroll = Math.Max(0, detailsScroll - 1);
                    }
                    else if (Pressed(KeyboardKey.Escape) || Pressed(KeyboardKey.Enter) ||
                             Pressed(KeyboardKey.KpEnter))
                    {
                        screen = Screen.Paused;
                        selected = PauseDetailsItem;
                    }

                    break;

                case Screen.Room:
                    if (ReadRoomChoice(campaign!, ref selected, pixels, audio))
                    {
                        screen = Screen.Play;
                        selected = 0;
                    }

                    break;

                case Screen.ConditionDraft:
                    if (ReadConditionChoice(campaign!, ref selected))
                    {
                        audio?.PlayCardResolved(true);
                        screen = Screen.Draft;
                        selected = 0;
                    }

                    // No escape hatch: the gate exists to make the late run different, so the
                    // player has to choose one of the rules on the table.
                    break;

                case Screen.Draft:
                    var previousSelection = selected;

                    if (Pressed(KeyboardKey.R) && campaign!.CanRerollDraft)
                    {
                        // The price is Core's: the frontend only asks, and the campaign charges
                        // the heart and draws the new table.
                        campaign.TryRerollDraft();
                        selected = 0;
                        audio?.PlayCardHover();
                        break;
                    }

                    if (ReadDraftChoice(campaign!, ref selected, out var take, out var skip))
                    {
                        if (take is not null && !campaign!.TakeCard(take))
                        {
                            break;
                        }

                        if (skip)
                        {
                            campaign!.SkipDraft();
                        }

                        audio?.PlayCardResolved(take is not null);

                        // Only move on if the floor was actually built: a refused advance must
                        // leave the draft on screen rather than loop back to a floor intro for a
                        // floor that is already cleared.
                        if (!campaign!.TryAdvanceFloor())
                        {
                            break;
                        }

                        pixels.Reset();
                        StartFloorIntro();
                    }
                    else if (selected != previousSelection)
                    {
                        audio?.PlayCardHover();
                    }

                    break;

                case Screen.RunComplete:
                case Screen.RunLost:
                    if (!runBanked && campaign is not null)
                    {
                        garden = saves.RecordRun(campaign.GardenCount, campaign.FloorNumber);
                        saves.ClearRun();
                        runBanked = true;
                    }

                    if (Pressed(KeyboardKey.R) || Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter))
                    {
                        StartRun();
                    }
                    else if (Pressed(KeyboardKey.Escape))
                    {
                        // The run is over, so leaving the card returns to the title rather than
                        // closing the window: the title's LEAVE is the only way out for good.
                        campaign = null;
                        audio?.StopMusic();
                        Raylib.SetWindowTitle(RaylibLayout.Title);
                        screen = Screen.Title;
                        selected = DescendItem;
                    }

                    break;
            }

            // A screen must never outlive the model it draws. This is a last guard, not the fix
            // for any one transition: if a card closes without the screen being moved, fall back
            // to play rather than throwing out of the draw call and killing the window.
            if (screen == Screen.Room && campaign?.Room is null)
            {
                screen = Screen.Play;
                selected = 0;
            }

            // The same guard for the two cards the pause can outlive: a relic card on a floor that
            // has none, and run details with no run, must fall back rather than throw in the draw.
            if (screen == Screen.Relic && campaign?.Floor.Relic is null)
            {
                screen = Screen.Play;
            }

            if (screen == Screen.RunDetails && campaign is null)
            {
                screen = Screen.Title;
                selected = DescendItem;
            }

            DrawFrame(
                screen,
                selected,
                campaign,
                pixels,
                tutorialPage,
                codexScroll,
                practice,
                saves.HasRun,
                garden.Blooms,
                detailsScroll);
        }

        return screen == Screen.Title ? null : campaign;

        void StartRun()
        {
            campaign = createCampaign();
            runBanked = false;
            saves.SaveRun(campaign.Snapshot());
            pixels.Reset();
            StartFloorIntro();
        }

        void ResumeRun()
        {
            var snapshot = saves.LoadRun();

            if (snapshot is null)
            {
                // The file vanished or was unreadable between the title and this press: fall back
                // to a fresh run rather than leaving the player on a title with no way in.
                saves.ClearRun();
                StartRun();
                return;
            }

            try
            {
                campaign = restoreCampaign(snapshot);
                runBanked = false;
            }
            catch (ArgumentException)
            {
                // A save from another build, or one naming content this build dropped. Refusing it
                // is the honest answer; starting over is better than starting nothing.
                saves.ClearRun();
                StartRun();
                return;
            }

            pixels.Reset();
            StartFloorIntro();
        }

        void StartPractice()
        {
            practice = new PracticeTutorial();
            walk.Clear();
            pixels.Reset();
            pixels.SetFloor(practice.Definition);
            pixels.SetTheme(practice.Definition.ThemeId);
            audio?.SetIntensity(MusicIntensity.Calm);
            screen = Screen.Practice;
            selected = 0;
        }

        void StartFloorIntro()
        {
            screen = Screen.FloorIntro;

            // Every floor is drawn in its own theme's palette, so the atlas is chosen here — the
            // one place both "a run started" and "the next floor was built" pass through. The
            // score is arranged here too, while the intro card holds the screen.
            pixels.SetFloor(campaign!.CurrentFloor, campaign.ActiveConditions);
            pixels.SetTheme(campaign.CurrentFloor.ThemeId);
            audio?.PlayFloor(
                campaign.CurrentFloor.ThemeId,
                campaign.FloorNumber,
                campaign.RunSeed);
            introEndsAt = Raylib.GetTime() + IntroSeconds;
            Raylib.SetWindowTitle(
                $"{RaylibLayout.Title} — Floor {campaign!.FloorNumber}/{campaign.FloorCount}");
        }
    }
}
