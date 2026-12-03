using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game.Runs;

/// <summary>
/// One run of the game: a fixed list of floors, the floor being played, the cards held, and the
/// hearts that carry from one floor to the next.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="GameState"/> stays exactly what it was — one floor — so every existing rule test
/// keeps meaning what it meant. The campaign is the layer above it: it builds the next floor with
/// the hearts the player has left and the cards they hold, and it owns the answer to "is the run
/// over?".
/// </para>
/// <para>
/// A cleared floor is <see cref="GameStatus.Won"/>; in a campaign that is <b>progress, not
/// victory</b>. Clearing a floor that is not the last one opens a <see cref="Draft"/>, and the run
/// will not advance until that draft is resolved — taking a card or skipping for a heart. That
/// gate is deliberate: a frontend cannot accidentally let a player skip the choice, and a replay
/// reproduces the same offers because they are derived from the run seed.
/// </para>
/// </remarks>
public sealed partial class Campaign
{
    /// <summary>How many floors the Turn takes the player back.</summary>
    private const int TurnFloors = 5;

    /// <summary>How many floors a planted seed waits before it blooms.</summary>
    private const int SeedBloomFloors = 3;

    /// <summary>How long the Cartographer's map stays revealed: the rest of the floor.</summary>
    /// <remarks>
    /// The card used to say "this floor and the next two rooms" and delivered thirty seconds and
    /// nothing about the next two rooms. A promise no system keeps is an unfinished feature, so
    /// the map now simply holds until the floor is left, which is what the card says it does.
    /// </remarks>
    private const double CartographerRevealSeconds = 3600.0;

    /// <summary>Mixed into the stall's offers, so a shop is not a second draft of the same cards.</summary>
    private const int ShopSalt = 0x5107;

    /// <summary>Mixed into the mirror's replacement, so it is not the shop's first card.</summary>
    private const int MirrorSalt = 0x33A1;

    /// <summary>
    /// Mixed into a rerolled draft, so a reroll is a new draw rather than the same three cards
    /// with one swapped.
    /// </summary>
    private const int RerollSalt = 0x72A5;

    /// <summary>How many hearts the first reroll of a draft costs.</summary>
    private const int RerollBaseCost = 1;

    /// <summary>The id of the Confessional's refusal option; it is the room's own exit.</summary>
    public const string RefuseOptionId = "refuse";

    /// <summary>Mixed into the card a refused confession takes, so it is not always the first.</summary>
    private const int RefusalSalt = 0x4C0F;

    private readonly IReadOnlyList<FloorDefinition> _floors;

    private readonly Func<FloorDefinition, int, RunModifiers, IReadOnlyList<DescentCondition>, GameState> _createFloor;

    private readonly int _runSeed;

    private readonly List<DescentCondition> _conditions = [];

    private readonly HashSet<int> _chosenGates = [];

    private int _floorIndex;

    private GameState _floor;

    private Draft? _draft;

    private ConditionOffer? _conditionOffer;

    private RunModifiers _modifiers = RunModifiers.None;

    /// <summary>
    /// Hearts waiting to be applied when the next floor is built: the skip-to-heal, a card's
    /// one-shot heal, and the per-clear heal all land here rather than on a cleared floor.
    /// </summary>
    private int _carryHearts;

    // Blooms picked on floors the run has already left, so the garden keeps growing after the
    // floor that grew it has been rebuilt or left behind.

    private int _bloomsBanked;

    private int _nextDraftBonus;

    private int _followingDraftBonus;

    // How many rerolls this floor's draft has already had. It resets with the draft, so the price
    // starts at one heart again on the next floor.

    private int _draftRerolls;

    // The safe room: the card on screen, whether this floor's room has been used, and the cards a
    // shop is selling (fixed at the moment the card is opened, so a purchase cannot reroll them).

    private RoomOffer? _room;

    private bool _roomSpent;

    private IReadOnlyList<Card> _shopCards = Array.Empty<Card>();

    // Promises a room made about the floors ahead.

    private int _huntersOffNextFloor;

    private int? _seedBloomsOnFloor;

    // The one floor a House Favour promised a casino on, and whether its favoured table has
    // already been played. The promise outlives the floor's own room state: the room is drawn
    // when it is opened, not when the floor is built.

    private int? _casinoFloor;

    private bool _casinoGambleUsed;

    // The Turn is once per run, and the draft's rarity follows the deepest floor ever reached so a
    // rewind cannot hand out late-run rares on an early floor.

    private bool _reincarnated;

    private int _deepestFloor;

    /// <summary>
    /// Starts a new run on the first floor of <paramref name="floors"/>.
    /// </summary>
    /// <param name="floors">The run's floors, in order. The list is snapshotted.</param>
    /// <param name="createFloor">
    /// Builds one playable floor from a definition, the hearts the player enters it with, and the
    /// cards held. The production implementation is <c>GameFactory.CreateFloor</c>.
    /// </param>
    /// <param name="runSeed">
    /// The run's seed, used to derive the draft offers, or <see langword="null"/> for a fresh
    /// stream of offers on every run. A seeded campaign therefore reproduces its drafts as well as
    /// its mazes.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="floors"/> or <paramref name="createFloor"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when the list is empty, when a floor is invalid, or when the floor numbers are not
    /// strictly increasing.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the floor builder returns null.
    /// </exception>
    public Campaign(
        IReadOnlyList<FloorDefinition> floors,
        Func<FloorDefinition, int, RunModifiers, IReadOnlyList<DescentCondition>, GameState> createFloor,
        int? runSeed = null)
        : this(floors, createFloor, runSeed, null)
    {
    }

    /// <summary>
    /// Builds a campaign, either at its first floor or from a saved run.
    /// </summary>
    /// <param name="floors">The run's floors, in order. The list is snapshotted.</param>
    /// <param name="createFloor">Builds one playable floor.</param>
    /// <param name="runSeed">The seed to use, or null for a fresh one.</param>
    /// <param name="resume">A saved run to restore, or null to start at floor one.</param>
    private Campaign(
        IReadOnlyList<FloorDefinition> floors,
        Func<FloorDefinition, int, RunModifiers, IReadOnlyList<DescentCondition>, GameState> createFloor,
        int? runSeed,
        RunSnapshot? resume)
    {
        ArgumentNullException.ThrowIfNull(floors);
        ArgumentNullException.ThrowIfNull(createFloor);

        if (floors.Count == 0)
        {
            throw new ArgumentException("A campaign needs at least one floor.", nameof(floors));
        }

        // The seed comes first because the run's floors wear faces drawn from it. A resume keeps
        // the saved seed, so reloading a run rebuilds the same faces on the same floors.
        _runSeed = resume?.RunSeed ?? runSeed ?? Random.Shared.Next();

        var snapshot = new FloorDefinition[floors.Count];
        for (var index = 0; index < floors.Count; index++)
        {
            var floor = floors[index]
                ?? throw new ArgumentException("The floor list contains null.", nameof(floors));

            floor.Validate();

            // Every floor of every run is bent by the face its seed rolls for it. The authored
            // floor is the common case, but a run is never guaranteed to meet it everywhere.
            var drawn = FloorFaces.Apply(floor, FloorFaces.Drawn(floor, _runSeed));
            drawn.Validate();

            if (index > 0 && drawn.Number <= snapshot[index - 1].Number)
            {
                throw new ArgumentException(
                    $"Floor numbers must increase: {snapshot[index - 1].Number} is followed by {drawn.Number}.",
                    nameof(floors));
            }

            snapshot[index] = drawn;
        }

        _floors = new ReadOnlyCollection<FloorDefinition>(snapshot);
        _createFloor = createFloor;

        if (resume is null)
        {
            _deepestFloor = snapshot[0].Number;
            _floor = Build(snapshot[0], snapshot[0].MaxHearts);
            return;
        }

        // A restore rebuilds the floor from the run's seed rather than carrying a floor's state:
        // the seed is what makes every wall, key and hunter land where they did.
        resume.Validate(snapshot.Length);
        _floorIndex = resume.FloorIndex;
        _deepestFloor = Math.Max(resume.DeepestFloor, snapshot[resume.FloorIndex].Number);
        _reincarnated = resume.Reincarnated;
        _bloomsBanked = resume.BloomsBanked;
        _carryHearts = resume.CarryHearts;
        _draftRerolls = resume.DraftRerolls;
        _nextDraftBonus = resume.NextDraftBonus;
        _followingDraftBonus = resume.FollowingDraftBonus;
        _huntersOffNextFloor = resume.HuntersOffNextFloor;
        _seedBloomsOnFloor = resume.SeedBloomsOnFloor;
        _casinoFloor = resume.CasinoFloor;
        _casinoGambleUsed = resume.CasinoGambleUsed;

        foreach (var condition in resume.Conditions)
        {
            if (!_conditions.Contains(condition))
            {
                _conditions.Add(condition);
            }
        }

        foreach (var gate in resume.ChosenGates)
        {
            _chosenGates.Add(gate);
        }

        var cards = new Card[resume.CardIds.Count];

        for (var index = 0; index < cards.Length; index++)
        {
            // A relic is stored as a card, so the save's list can name either. Both catalogs are
            // asked before a save is called corrupt.
            cards[index] = CardCatalog.ById(resume.CardIds[index])
                ?? RelicCatalog.ById(resume.CardIds[index])
                ?? throw new ArgumentException($"The save names an unknown card: '{resume.CardIds[index]}'.", nameof(resume));
        }

        _modifiers = RunModifiers.FromCards(cards);

        // The pending promises belong to the floor after this one: rebuilding the saved floor must
        // not spend a Toll or a Seed Vault heal the player has not reached yet.
        _floor = Build(snapshot[_floorIndex], resume.Hearts, consumePending: false);
    }

    /// <summary>Gets the run's floors, in order.</summary>
    public IReadOnlyList<FloorDefinition> Floors => _floors;

    /// <summary>
    /// Gets the seed the whole run was built from.
    /// </summary>
    /// <remarks>
    /// The score is a pure function of the floor's theme and this seed, so two runs from the same
    /// seed sound the same as well as look the same.
    /// </remarks>
    public int RunSeed => _runSeed;

    /// <summary>Gets the definition of the floor currently being played.</summary>
    public FloorDefinition CurrentFloor => _floors[_floorIndex];

    /// <summary>Gets the floor currently being played, with all of its rules.</summary>
    public GameState Floor => _floor;

    /// <summary>Gets the one-based number of the current floor.</summary>
    public int FloorNumber => CurrentFloor.Number;

    /// <summary>Gets how many floors the run has.</summary>
    public int FloorCount => _floors.Count;

    /// <summary>Gets the hearts the player has left on the current floor.</summary>
    public int Hearts => _floor.Hearts;

    /// <summary>Gets the most hearts the current floor allows.</summary>
    public int MaxHearts => _floor.MaxHearts;

    /// <summary>Gets how many floors have been cleared so far.</summary>
    public int FloorsCleared => _floor.Status == GameStatus.Won ? _floorIndex + 1 : _floorIndex;

    /// <summary>
    /// Gets how many blooms the run has picked, including the ones on the floor being played.
    /// </summary>
    /// <remarks>
    /// The number the garden strip draws. It is banked when a floor is left rather than when it is
    /// cleared, so a rewind keeps the blooms it took and a rebuilt floor starts its own count at
    /// zero.
    /// </remarks>
    public int BloomsPicked => _bloomsBanked + _floor.KeysCollected + _floor.BonusBlooms;

    /// <summary>
    /// Gets how many blooms the garden is worth: one for every bloom picked, plus one for every
    /// page turned.
    /// </summary>
    /// <remarks>
    /// This is the visible answer to "am I working toward something?". It grows on every cleared
    /// card and resets with the run, by design: there is no unlock and no codex behind it.
    /// </remarks>
    public int GardenCount => BloomsPicked + FloorsCleared;

    /// <summary>
    /// Gets the page of the gardener's book for the current floor.
    /// </summary>
    public StoryPage CurrentPage => StoryCatalog.Page(FloorNumber);

    /// <summary>
    /// Gets how the run looked when the current floor's page was turned, which decides whether the
    /// gardener adds a line under it.
    /// </summary>
    /// <remarks>
    /// The last heart outranks a condition: a run about to end reads differently from a run that
    /// merely took a rule at a gate.
    /// </remarks>
    public StoryMood CurrentMood =>
        _floor.Hearts <= 1 ? StoryMood.LastHeart :
        _conditions.Count > 0 ? StoryMood.Conditioned :
        StoryMood.None;

    /// <summary>
    /// Gets the extra line the gardener adds to the current page, or <see langword="null"/> when
    /// there is nothing to say.
    /// </summary>
    public string? CurrentMoodLine => StoryCatalog.MoodLine(CurrentMood);

    /// <summary>Gets a value indicating whether the current floor is the last of the run.</summary>
    public bool IsOnLastFloor => _floorIndex == _floors.Count - 1;

    /// <summary>
    /// Gets a value indicating whether the current floor's exit has been reached. The run may
    /// still continue; call <see cref="TryAdvanceFloor"/> to move on.
    /// </summary>
    public bool IsFloorCleared => _floor.Status == GameStatus.Won;

    /// <summary>Gets the cards taken this run and the totals they add up to.</summary>
    public RunModifiers Modifiers => _modifiers;

    /// <summary>Gets the descent conditions chosen this run, in the order they were taken.</summary>
    public IReadOnlyList<DescentCondition> ActiveConditions => _conditions;

    /// <summary>Gets the outcome of the whole run.</summary>
    /// <remarks>
    /// A lost floor ends the run at once. A cleared floor only ends it once the player has also
    /// left the last floor, which is what <see cref="TryAdvanceFloor"/> does.
    /// </remarks>
    public CampaignStatus Status
    {
        get
        {
            if (_floor.Status == GameStatus.Caught)
            {
                return CampaignStatus.Lost;
            }

            return IsOnLastFloor && _floor.Status == GameStatus.Won
                ? CampaignStatus.Won
                : CampaignStatus.InProgress;
        }
    }
}
