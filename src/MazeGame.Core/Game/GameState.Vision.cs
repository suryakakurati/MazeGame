using System;
using System.Collections.Generic;
using MazeGame.Core.Abstractions;
using MazeGame.Core.Maze;
using MazeGame.Core.Game.Runs;
using MazeGame.Core.Game.Content;

namespace MazeGame.Core.Game;

/// <summary>
/// What the player may see: the lantern's radius measured down corridors rather than
/// through rock, and the cold light a nearby killer carries.
/// </summary>
public sealed partial class GameState
{
    /// <summary>
    /// Determines whether the player can currently see <paramref name="cell"/>.
    /// </summary>
    /// <param name="cell">The cell to test.</param>
    /// <returns>
    /// <see langword="true"/> when the cell is the player's own cell or lies within
    /// <see cref="GameConfig.VisionRadius"/> steps through open passages, or within
    /// <see cref="NearSightRadius"/> of the player's own cell.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Visibility is a <b>rule</b>, not a drawing decision: it says what the player is
    /// allowed to know, so it lives here and the renderers only decide how to darken what
    /// they are told. That is also why it is a query rather than a stored per-cell flag the
    /// UI could set.
    /// </para>
    /// <para>
    /// Sight travels along open passages, so a wall really does block it: the corridor on the
    /// far side of a wall stays hidden until there is a way round. Distance is counted in steps
    /// of walking, which makes the radius a torch range rather than a circle drawn through rock.
    /// </para>
    /// <para>
    /// The one exception is <see cref="NearSightRadius"/>: the lantern also spills onto the stone
    /// within two cells of the player, whether or not a wall stands between them. That is what
    /// draws the near side of a wall you are standing against — without it the wall's face belongs
    /// to a cell you have never seen and the corridor looks like it has a gap in it.
    /// </para>
    /// <para>
    /// The killer carries its own light. Once it is within
    /// <see cref="GameConfig.EnemyAuraDistance"/> steps, the cells within
    /// <see cref="GameConfig.EnemyAuraRadius"/> of it also count as visible — even when the
    /// corridor between the two of you is pitch black — so its approach can be seen coming.
    /// </para>
    /// </remarks>
    public bool IsVisible(Cell cell) => _visible.Contains(cell);

    /// <summary>
    /// Gets the vision radius in force right now: the floor's radius, less what a burning wisp
    /// costs.
    /// </summary>
    /// <remarks>
    /// The wisp is a beacon, and a card may make watching it expensive. The penalty is subtracted
    /// only while the wisp is actually burning, and the visible set is rebuilt when it starts and
    /// when it clears, so the cost comes and goes with the glow. It never reduces sight below the
    /// player's own cell.
    /// </remarks>
    public int EffectiveVisionRadius
    {
        get
        {
            var radius = _config.VisionRadius + _visionBonus - _lanternLoss;

            if (IsTideIn)
            {
                radius -= TideVisionCost;
            }

            if (_eclipseDark)
            {
                radius--;
            }

            return Math.Max(0, radius);
        }
    }

    /// <summary>
    /// Gets the radius of the lantern spill that ignores walls: the configured
    /// <see cref="GameConfig.NearSightRadius"/>, capped so it can never see further than the
    /// torch itself in a straight line.
    /// </summary>
    /// <remarks>
    /// One cell is the floor when the torch is down to a single step (The Hush), and nothing when
    /// the torch is out entirely, so the rule cannot be used as a way to keep seeing on a blind
    /// floor.
    /// </remarks>
    public int NearSightRadius
    {
        get
        {
            var torch = EffectiveVisionRadius;
            return torch <= 0 ? 0 : Math.Min(_config.NearSightRadius, torch);
        }
    }

    /// <summary>
    /// Gets the cells that are visible only because the killer is lighting them.
    /// </summary>
    /// <remarks>
    /// A renderer uses this to tint the killer's aura differently from the player's own torch;
    /// the game itself only cares that those cells are visible. The set is empty while the
    /// killer is further away than <see cref="GameConfig.EnemyAuraDistance"/>.
    /// </remarks>
    public IReadOnlySet<Cell> EnemyGlow => _enemyGlow;

    /// <summary>
    /// Rebuilds the set of cells the player can see: their own torch range, the light around
    /// an active wisp, plus the killer's aura once the killer is close enough.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One breadth-first walk out from the player answers both questions at once, because it
    /// yields walking distances: cells within <see cref="GameConfig.VisionRadius"/> are visible,
    /// and the killer's own distance is read out of the same map. The walk is done to the
    /// larger of the two radii so the distance is known even when the killer is outside the
    /// torch.
    /// </para>
    /// <para>
    /// Walls are respected simply by only crossing passages, which is what keeps sight from
    /// leaking through them. The killer's aura then walks out from the killer itself, which is
    /// why its surroundings can be seen even when the route between player and killer is dark:
    /// it is the killer that is lighting them, not the player.
    /// </para>
    /// </remarks>
    private void RecomputeVisibility()
    {
        _visible.Clear();
        _enemyGlow.Clear();

        // A bought map lights every cell of the floor, walls and all: the point of paying for it is
        // to see the route the torch would have hidden.
        if (IsMapRevealed)
        {
            for (var row = 0; row < _maze.Rows; row++)
            {
                for (var column = 0; column < _maze.Columns; column++)
                {
                    if (!_maze.IsSolid(row, column))
                    {
                        _visible.Add(_maze.GetCell(row, column));
                    }
                }
            }
        }

        // Inside the room every one of its nine cells is lit: resting there must read as a safe
        // island, not as a dark box with a card in it.
        if (IsInSafeRoom && _safeRoom is not null)
        {
            foreach (var cell in _safeRoom.Cells)
            {
                _visible.Add(cell);
            }
        }
        else if (_safeRoom is { } hiddenRoom &&
                 DistancesFrom(_maze, _player, SafeRoomClueDistance).ContainsKey(hiddenRoom.Door))
        {
            // The entrance is the room's one tell: lit from a few steps away so the corridor ends
            // in a seam the player can choose to follow, not in unbroken rock.
            _visible.Add(hiddenRoom.Door);
            _visible.Add(hiddenRoom.Doorway);
        }

        // A burning wisp, an Eclipse or a veil can shrink the torch, so read the radius in force
        // rather than the floor's own number. The light comes from the lantern when it is thrown.
        var visionRadius = EffectiveVisionRadius;
        var searchRadius = Math.Max(visionRadius, _config.EnemyAuraDistance);
        var origin = LightOrigin;
        var lightDistances = DistancesFrom(_maze, origin, searchRadius);
        var playerDistances = origin == _player
            ? lightDistances
            : DistancesFrom(_maze, _player, _config.EnemyAuraDistance);

        foreach (var (cell, distance) in lightDistances)
        {
            if (distance <= visionRadius)
            {
                _visible.Add(cell);
            }
        }

        // The lantern spills onto the rock around the light, walls or no walls. Walking distance
        // alone leaves the far side of a wall undrawn, which reads as a hole in the corridor
        // rather than as stone; this is the one place sight is allowed to ignore a wall.
        foreach (var cell in CellsWithin(origin, NearSightRadius))
        {
            _visible.Add(cell);
        }

        // A catch with the right card wakes the flowers: every bloom on the floor is visible for a
        // couple of seconds, walls or no walls. It is a scent rather than sight, so a bloom is
        // revealed on its own tile without revealing the corridor around it; a second copy of the
        // card widens each bloom's own halo by a step rather than adding more blooms to the list.
        if (_bloomGlowSecondsLeft > 0 && _config.BloomGlowReach > 0)
        {
            var halo = _config.BloomGlowReach - 1;

            foreach (var bloom in _keys)
            {
                foreach (var cell in DistancesFrom(_maze, bloom, halo).Keys)
                {
                    _visible.Add(cell);
                }
            }
        }

        // The Grave Lantern: a bloom within the sense radius is felt where it grows, walls or no
        // walls. The reach is straight-line in tiles rather than walking steps, which is why a
        // flower can show through rock; only the bloom's own cell is lit, never the corridor to
        // it, so the sense is a direction to walk in, not a map of the way.
        if (_config.BloomSenseRadius > 0)
        {
            var reach = _config.BloomSenseRadius * _config.BloomSenseRadius;

            foreach (var bloom in _keys)
            {
                var row = bloom.Row - _player.Row;
                var column = bloom.Column - _player.Column;

                if ((row * row) + (column * column) <= reach)
                {
                    _visible.Add(bloom);
                }
            }
        }

        // The Echo makes its own light, one ring wider than the torch, once the player is close
        // enough to be drawn to it. It is not a map reveal: the pool only shows in the corridor
        // the player is already walking.
        if (_echo is { } echo && !_echoRead &&
            DistancesFrom(_maze, _player, visionRadius + EchoGlowRadius).ContainsKey(echo))
        {
            foreach (var cell in DistancesFrom(_maze, echo, EchoGlowRadius).Keys)
            {
                _visible.Add(cell);
            }
        }

        // A hunter further away than its aura is invisible, and so is the light it carries. Each
        // hunter is asked separately, so one that has just been thrown into the dark does not dim
        // the one standing three cells behind you.
        for (var index = 0; index < _hunters.Count; index++)
        {
            var hunter = _hunters[index];

            // A sleeper carries no light until it wakes: that is the whole tell that one of them is
            // dormant, and it is what makes a stalking floor readable before it is dangerous.
            if (hunter.Dormant)
            {
                continue;
            }

            var alwaysVisible = HasCondition(DescentCondition.Hunted) && index == 0;

            if (!alwaysVisible &&
                (!playerDistances.TryGetValue(hunter.Cell, out var enemyDistance) ||
                 enemyDistance > _config.EnemyAuraDistance))
            {
                continue;
            }

            foreach (var cell in DistancesFrom(_maze, hunter.Cell, _config.EnemyAuraRadius).Keys)
            {
                _enemyGlow.Add(cell);
                _visible.Add(cell);
            }
        }
    }

    /// <summary>
    /// Returns every cell whose straight-line distance from <paramref name="origin"/> is at most
    /// <paramref name="radius"/>, clipped to the maze.
    /// </summary>
    /// <param name="origin">The centre of the circle.</param>
    /// <param name="radius">The circle's radius in cells; zero yields the origin alone.</param>
    /// <returns>The cells in no particular order.</returns>
    private IEnumerable<Cell> CellsWithin(Cell origin, int radius)
    {
        if (radius <= 0)
        {
            yield return origin;
            yield break;
        }

        var squared = radius * radius;

        for (var rowDelta = -radius; rowDelta <= radius; rowDelta++)
        {
            for (var columnDelta = -radius; columnDelta <= radius; columnDelta++)
            {
                if ((rowDelta * rowDelta) + (columnDelta * columnDelta) > squared)
                {
                    continue;
                }

                var row = origin.Row + rowDelta;
                var column = origin.Column + columnDelta;

                if (row < 0 || row >= _maze.Rows || column < 0 || column >= _maze.Columns)
                {
                    continue;
                }

                yield return _maze.GetCell(row, column);
            }
        }
    }

    /// <summary>
    /// Walks out from <paramref name="origin"/> through open passages, returning every cell
    /// reached together with the number of steps needed to reach it.
    /// </summary>
    /// <remarks>
    /// Breadth-first search visits cells in order of walking distance, so cutting the walk at
    /// <paramref name="radius"/> is exact: nothing beyond the radius is explored, and every
    /// cell that is reached is genuinely that many steps away.
    /// </remarks>
    private static Dictionary<Cell, int> DistancesFrom(Grid maze, Cell origin, int radius)
    {
        ArgumentNullException.ThrowIfNull(maze);

        var distances = new Dictionary<Cell, int> { [origin] = 0 };

        if (radius == 0)
        {
            return distances;
        }

        var frontier = new Queue<Cell>();
        frontier.Enqueue(origin);

        while (frontier.Count > 0)
        {
            var cell = frontier.Dequeue();
            var distance = distances[cell];

            if (distance == radius)
            {
                continue;
            }

            foreach (var direction in NeighbourDirections)
            {
                if (maze.HasWall(cell.Row, cell.Column, direction))
                {
                    continue;
                }

                var (rowDelta, columnDelta) = direction.Delta();
                var neighbour = maze.GetCell(cell.Row + rowDelta, cell.Column + columnDelta);

                // Already reached means it was found on a shorter or equal route.
                if (distances.ContainsKey(neighbour))
                {
                    continue;
                }

                distances[neighbour] = distance + 1;
                frontier.Enqueue(neighbour);
            }
        }

        return distances;
    }
}
