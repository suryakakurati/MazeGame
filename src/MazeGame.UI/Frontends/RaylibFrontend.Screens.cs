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
/// Reads the menu screens: the title, the draft, a gate, a room and the pause.
/// </summary>
internal static partial class RaylibFrontend
{
    /// <summary>
    /// Reads one condition choice at a gate: move the highlight or take the rule under it.
    /// </summary>
    /// <param name="campaign">The run whose gate is open.</param>
    /// <param name="selected">The highlighted condition, moved in place.</param>
    /// <returns><see langword="true"/> when a condition was taken this frame.</returns>
    private static bool ReadConditionChoice(Campaign campaign, ref int selected)
    {
        var offer = campaign.ConditionOffer;

        if (offer is null || offer.Options.Count == 0)
        {
            return true;
        }

        if (Pressed(KeyboardKey.A) || Pressed(KeyboardKey.Left) ||
            Pressed(KeyboardKey.W) || Pressed(KeyboardKey.Up))
        {
            selected = (selected + offer.Options.Count - 1) % offer.Options.Count;
        }
        else if (Pressed(KeyboardKey.D) || Pressed(KeyboardKey.Right) ||
                 Pressed(KeyboardKey.S) || Pressed(KeyboardKey.Down))
        {
            selected = (selected + 1) % offer.Options.Count;
        }

        if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) || Pressed(KeyboardKey.Space))
        {
            return campaign.TakeCondition(offer.Options[Math.Clamp(selected, 0, offer.Options.Count - 1)]);
        }

        return false;
    }

    /// <summary>How many rows one page key moves a room's list by.</summary>
    private const int RoomPage = 8;

    /// <summary>
    /// Reads one safe-room command for this frame.
    /// </summary>
    /// <param name="campaign">The run, whose open room card is being read.</param>
    /// <param name="selected">The highlighted option, moved in place.</param>
    /// <param name="pixels">The pixel renderer, reset when a Turn rebuilds the floor.</param>
    /// <param name="audio">The music director, retuned when a Turn changes the floor.</param>
    /// <returns><see langword="true"/> when the card was closed and play should resume.</returns>
    /// <remarks>
    /// A resolved card shows what the choice did and waits for one more press, so the player always
    /// reads the outcome. A Turn is the one option that changes the floor under the card: the
    /// renderer is reset and the intro card is skipped, because the run is already in play and
    /// the room it lands in is the same session.
    /// </remarks>
    private static bool ReadRoomChoice(
        Campaign campaign,
        ref int selected,
        PixelRenderer pixels,
        AudioDirector? audio)
    {
        var room = campaign.Room;

        if (room is null)
        {
            return true;
        }

        if (room.IsResolved)
        {
            if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) ||
                Pressed(KeyboardKey.Space) || Pressed(KeyboardKey.E) ||
                Pressed(KeyboardKey.Escape))
            {
                campaign.CloseRoom();
                return true;
            }

            return false;
        }

        var options = room.Options;

        if (Pressed(KeyboardKey.A) || Pressed(KeyboardKey.Left) ||
            Pressed(KeyboardKey.W) || Pressed(KeyboardKey.Up))
        {
            selected = (selected + options.Count - 1) % options.Count;
        }
        else if (Pressed(KeyboardKey.D) || Pressed(KeyboardKey.Right) ||
                 Pressed(KeyboardKey.S) || Pressed(KeyboardKey.Down))
        {
            selected = (selected + 1) % options.Count;
        }

        // A long list — the casino's stakes, a chest of cards — is walked a page at a time as
        // well as a row at a time. One press per row would make thirty-eight stakes thirty-eight
        // presses, and the card would stop being a choice and become a chore.
        if (Pressed(KeyboardKey.PageUp))
        {
            selected = Math.Max(0, selected - RoomPage);
        }
        else if (Pressed(KeyboardKey.PageDown))
        {
            selected = Math.Min(options.Count - 1, selected + RoomPage);
        }
        else if (Pressed(KeyboardKey.Home))
        {
            selected = 0;
        }
        else if (Pressed(KeyboardKey.End))
        {
            selected = options.Count - 1;
        }

        if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) || Pressed(KeyboardKey.Space))
        {
            var floorBefore = campaign.FloorNumber;

            campaign.ResolveRoom(options[Math.Clamp(selected, 0, options.Count - 1)]);

            if (campaign.FloorNumber != floorBefore)
            {
                // The Turn rebuilt the run on an earlier floor: draw it from scratch, and hand
                // the new floor's place to the music and the window title as well. Only the
                // picture used to change, so a rewind kept the theme it had just left.
                pixels.Reset();
                pixels.SetFloor(campaign.CurrentFloor, campaign.ActiveConditions);
                pixels.SetTheme(campaign.CurrentFloor.ThemeId);
                audio?.PlayFloor(
                    campaign.CurrentFloor.ThemeId,
                    campaign.FloorNumber,
                    campaign.RunSeed);
                Raylib.SetWindowTitle(
                    $"{RaylibLayout.Title} — Floor {campaign.FloorNumber}/{campaign.FloorCount}");
                selected = 0;
            }

            // Leaving, and the Turn rebuilding the run, both clear the campaign's card. Staying on
            // the room screen with no card asks the renderer to draw one that does not exist, so
            // hand the floor back immediately. A normal purchase keeps the resolved card on
            // screen to show its outcome.
            if (campaign.Room is null)
            {
                selected = 0;
                return true;
            }

            return false;
        }

        if (Pressed(KeyboardKey.Escape) || Pressed(KeyboardKey.E))
        {
            // The Confessional does not let a run walk out unshriven: its card's own refusal is
            // the price of leaving, so Escape takes that option and stays on the card to show
            // what it took. Every other room closes for free.
            if (RefusalOn(room) is { } refusal)
            {
                campaign.ResolveRoom(refusal);
                return false;
            }

            campaign.CloseRoom();
            return true;
        }

        return false;
    }

    /// <summary>Returns the Confessional's refusal option, or null when the card offers none.</summary>
    /// <param name="room">The open room card.</param>
    private static RoomOption? RefusalOn(RoomOffer room)
    {
        foreach (var option in room.Options)
        {
            if (string.Equals(option.Id, Campaign.RefuseOptionId, StringComparison.Ordinal))
            {
                return option;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads one draft command for this frame: move the highlight, take a card, or skip.
    /// </summary>
    /// <param name="campaign">The run, whose open draft is being chosen from.</param>
    /// <param name="selected">The highlighted card, moved in place.</param>
    /// <param name="take">The card to take this frame, or null when none was chosen.</param>
    /// <param name="skip">Whether the player chose to skip for a heart.</param>
    /// <returns><see langword="true"/> when the draft is resolved by this frame's input.</returns>
    private static bool ReadDraftChoice(Campaign campaign, ref int selected, out Card? take, out bool skip)
    {
        take = null;
        skip = false;

        var offers = campaign.Draft?.Offers ?? Array.Empty<Card>();
        if (offers.Count == 0)
        {
            if (Pressed(KeyboardKey.S) || Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.Space))
            {
                skip = true;
                return true;
            }

            return false;
        }

        // Four or more cards are laid out in two columns, so down has to move by a row.
        var columns = offers.Count <= 3 ? offers.Count : 2;

        if (Pressed(KeyboardKey.A) || Pressed(KeyboardKey.Left))
        {
            selected = (selected + offers.Count - 1) % offers.Count;
        }
        else if (Pressed(KeyboardKey.D) || Pressed(KeyboardKey.Right))
        {
            selected = (selected + 1) % offers.Count;
        }
        else if (Pressed(KeyboardKey.W) || Pressed(KeyboardKey.Up))
        {
            selected = Math.Max(0, selected - columns);
        }
        else if (Pressed(KeyboardKey.S) || Pressed(KeyboardKey.Down))
        {
            // S is the skip key, so it must not also move the highlight; the arrows and A/D do
            // the moving, while S always means "take the heart".
            if (Pressed(KeyboardKey.S) && !Pressed(KeyboardKey.Down))
            {
                skip = true;
                return true;
            }

            selected = Math.Min(offers.Count - 1, selected + columns);
        }

        if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) || Pressed(KeyboardKey.Space))
        {
            take = offers[Math.Clamp(selected, 0, offers.Count - 1)];
            return true;
        }

        // The number keys take a card directly, which is faster than moving the highlight.
        for (var index = 0; index < offers.Count && index < 9; index++)
        {
            if (Pressed((KeyboardKey)((int)KeyboardKey.One + index)))
            {
                take = offers[index];
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reads one title-screen command: move the highlight, start a descent, resume, or leave.
    /// </summary>
    /// <param name="selected">The highlighted entry, updated in place by W/S or the arrows.</param>
    /// <param name="hasContinue">
    /// Whether a saved run exists, which decides whether CONTINUE is on the menu at all.
    /// </param>
    /// <returns>What the player chose this frame.</returns>
    /// <remarks>
    /// The highlight walks the entries that are actually drawn: a title with no save steps from
    /// DESCEND straight to TUTORIAL, so a player never has to press past a greyed-out row.
    /// </remarks>
    private static TitleChoice ReadTitleChoice(ref int selected, bool hasContinue)
    {
        if (Pressed(KeyboardKey.Q) || Pressed(KeyboardKey.Escape))
        {
            return TitleChoice.Quit;
        }

        if (Pressed(KeyboardKey.W) || Pressed(KeyboardKey.Up))
        {
            selected = StepTitleMenu(selected, -1, hasContinue);
            return TitleChoice.None;
        }

        if (Pressed(KeyboardKey.S) || Pressed(KeyboardKey.Down))
        {
            selected = StepTitleMenu(selected, 1, hasContinue);
            return TitleChoice.None;
        }

        if (Pressed(KeyboardKey.Enter) || Pressed(KeyboardKey.KpEnter) || Pressed(KeyboardKey.Space))
        {
            return selected switch
            {
                DescendItem => TitleChoice.Descend,
                ContinueItem => hasContinue ? TitleChoice.Continue : TitleChoice.None,
                TutorialItem => TitleChoice.Tutorial,
                CodexItem => TitleChoice.Codex,
                _ => TitleChoice.Quit,
            };
        }

        return TitleChoice.None;
    }

    /// <summary>
    /// Moves the title highlight by <paramref name="delta"/> entries, skipping CONTINUE when
    /// there is no save to resume.
    /// </summary>
    /// <param name="selected">The entry the highlight is on.</param>
    /// <param name="delta">+1 for down, -1 for up.</param>
    /// <param name="hasContinue">Whether CONTINUE is on the menu.</param>
    /// <returns>The entry the highlight lands on.</returns>
    private static int StepTitleMenu(int selected, int delta, bool hasContinue)
    {
        var count = hasContinue ? MenuItemCount : MenuItemCount - 1;

        var position = selected;
        if (!hasContinue && selected > ContinueItem)
        {
            position--;
        }

        position = (position + delta + count) % count;

        return !hasContinue && position >= ContinueItem ? position + 1 : position;
    }
}
