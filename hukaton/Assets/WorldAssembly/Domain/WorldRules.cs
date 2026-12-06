using System;
using System.Collections.Generic;

namespace Hakaton.WorldAssembly
{
    /// <summary>
    /// Tuning of the endless world: sizes, rings and how often each form and variant appears per ring.
    /// Defaults are the spec «Открытый мир v2» (Kayospace pg_open-world-v2); everything here is for playtest.
    /// </summary>
    public sealed class WorldRules
    {
        public float ChunkSize = 16f;
        /// <summary>
        /// Stretches every distance from the start at once (the rings, the flat start, where the swamp begins and where it
        /// reaches its full share, where rain and storms begin), keeping all their shares. 1 is the first, compact world
        /// (ring 0 out to 64 m, ring 1 to 112 m); 7.25, with ring 0 halved and the rest moved in (<see cref="RingZeroScale"/>),
        /// puts the middle of ring 2 (208 m at 1, the middle of its 176–240 m band) about four minutes of plain running
        /// from the start (sprinting on the base stamina averages about 5 m/s).
        /// Forms, districts, swamp patches and the chances per chunk do not change: each ring keeps its density, there is
        /// just more of it, and the way from the calm start to the wild far reaches is longer.
        /// </summary>
        public float RingScale = 7.25f;
        /// <summary>Ring 0 shrinks by this on top of <see cref="RingScale"/>, and everything beyond it moves in by as many
        /// metres (<see cref="ShiftIn"/>), keeping its width: .5 makes the calm start 232 m in radius, not 464 m; ring 1
        /// then runs 232–580 m, the swamp begins at ~250 m, the middle of ring 2 is ~1276 m (~4¼ min of running).</summary>
        public float RingZeroScale = .5f;
        /// <summary>How far in everything beyond ring 0 moves: the metres ring 0 lost to <see cref="RingZeroScale"/>.</summary>
        public float ShiftIn => InnerRadiusBase * RingScale * (1 - RingZeroScale);
        /// <summary>Ring 0 ends here at <see cref="RingScale"/> 1 (metres from the start, chunk centre).</summary>
        public float InnerRadiusBase = 64f;
        /// <summary>Ring 1 ends here at <see cref="RingScale"/> 1; ring 2 goes on forever.</summary>
        public float MiddleRadiusBase = 112f;
        /// <summary>Corners closer than this (at <see cref="RingScale"/> 1) stay low, so every ring 0 chunk is flat.</summary>
        public float FlatRadiusBase = 76f;
        /// <summary>Ring 0 ends here (metres from the start, chunk centre).</summary>
        public float InnerRadius => InnerRadiusBase * RingScale * RingZeroScale;
        /// <summary>Ring 1 ends here; ring 2 goes on forever.</summary>
        public float MiddleRadius => MiddleRadiusBase * RingScale - ShiftIn;
        /// <summary>Corners closer than this stay low, so every ring 0 chunk is flat (a chunk's reach past ring 0's edge).</summary>
        public float FlatRadius => InnerRadius + (FlatRadiusBase - InnerRadiusBase) * RingScale;
        /// <summary>Large forms are planned per district of this many chunks a side.</summary>
        public int District = 8;

        /// <summary>Patches of rotten swamp (<see cref="BiomeField"/>); off: the whole world is forest.</summary>
        public bool Swamp = true;
        /// <summary>Swamp noise feature size, in chunks: bigger cells, bigger patches.</summary>
        public int SwampNoiseCell = 7;
        /// <summary>No swamp nearer than this to the start at <see cref="RingScale"/> 1 (metres, chunk centre); its share
        /// grows linearly out to SwampFullBase. 66.48 puts the first swamp ~250 m from the centre in the real world
        /// (66.48 × 7.25 − 232), just past ring 0 (it ends at 232 m): ring 0 stays forest, ring 1 has swamp almost from its start.</summary>
        public float SwampFromBase = 66.48f, SwampFullBase = 272f;
        public float SwampFrom => SwampFromBase * RingScale - ShiftIn;
        public float SwampFull => SwampFullBase * RingScale - ShiftIn;
        /// <summary>Share of chunks that are swamp at SwampFrom and at SwampFull and beyond, growing linearly between
        /// (<see cref="BiomeField.ThresholdForShare"/> turns a share into the swamp noise threshold): a fifth of the chunks
        /// 250–300 m from the start, so the swamp is seen from its first steps; about 40% of 112–176 m, 48% of 176–240 m,
        /// 60% from 240 m on at <see cref="RingScale"/> 1).</summary>
        public double SwampShareNear = .20, SwampShareFar = .6;
        /// <summary>Rise noise above this lifts the swamp one level (6 m) deep inside a patch: its raised terraces.</summary>
        public double SwampRise = .56;
        /// <summary>The swamp's parts (<see cref="SwampZone"/>) lie round points this many chunks apart.</summary>
        public int SwampZoneCell = 5;

        public float PlateauHeight = 6f;
        /// <summary>Rain fronts and thunderstorms (<see cref="WorldWeather"/>).</summary>
        public WeatherRules Weather = new WeatherRules();
        public float CanyonDepth = 5f;

        /// <summary>
        /// Corner noise above these lifts a corner one level (6 m) more, per ring: ring 0 stays low (but for the start),
        /// ring 1 rises to two levels, ring 2 to three. Neighbouring corners never differ by more than one level.
        /// </summary>
        public double[][] LevelThresholds =
        {
            new double[0],
            new[] { .6, .74 },
            new[] { .55, .67, .79 },
        };
        /// <summary>The start area (3 × 3 chunks round the centre) stands on this level.</summary>
        public int StartLevel = 1;
        /// <summary>Noise feature size, in corners.</summary>
        public int NoiseCell = 6;

        /// <summary>Chance that a river crosses a district border, per ring of the border.</summary>
        public double[] RiverCrossing = { .6, .8, .8 };
        public double[] CanyonCrossing = { 0, .4, .5 };
        /// <summary>Chance of a river that starts and ends inside a district without crossings.</summary>
        public double[] InnerRiver = { .2, .12, .08 };
        public double[] Maze = { .5, .85, .85 };
        /// <summary>Chance that a district away from the start grows a giant tangled forest instead of its first maze.</summary>
        public double[] Forest = { 0, .5, .55 };
        /// <summary>Share of a forest's ordinary cells with deadfall closing a blind alcove (a reward behind), and with a hollow trunk across the lane.</summary>
        public double ForestDeadfall = .18, ForestHollow = .2;

        /// <summary>A bridge or ford every N river chunks along the river (0 = by chance only), per ring.</summary>
        public int[] RiverCrossingEvery = { 2, 4, 0 };
        public double FarRiverCrossingChance = .1;
        /// <summary>A log bridge or descent every N canyon chunks, per ring.</summary>
        public int[] CanyonCrossingEvery = { 2, 3, 0 };
        public double FarCanyonCrossingChance = .12;
        /// <summary>Chance that a straight cliff is a ramp, per ring; summit cliffs use the last value.</summary>
        public double[] RampChance = { .7, .25, .05 };
        /// <summary>Ramps between the first and second level are this much rarer; above that almost none.</summary>
        public double UpperRampFactor = .5;
        public double SummitRampChance = .02;
        /// <summary>Chance that a straight cliff without a ramp has a ledge (Impulse I twice).</summary>
        public double LedgeChance = .35;
        /// <summary>A straight cliff without ramp or ledge has water falling over it into a pool at its foot.</summary>
        public double FallsChance = .3;

        /// <summary>Chance of a creature per chunk of each habitat, per ring.</summary>
        public double[] CreatureChance = { .25, .3, .4 };
        /// <summary>Chance of a beast brawl on a chunk where one fits (roomy flat scenes) by ring; any ring, rarer near the
        /// start (ring 0 has the most roomy flat scenes: ~2% of its chunks).</summary>
        public double[] BrawlChance = { .04, .08, .12 };
        /// <summary>Chance of a payphone or a television on a chunk where one fits, by ring: very rare, never in ring 0.</summary>
        public double[] OddityChance = { 0, .015, .015 };
        /// <summary>Chance per fitting forest chunk to hold a dungeon entrance (an anthill mound), by ring: rare but not too rare,
        /// and none in ring 0 (no anthill within <see cref="InnerRadius"/> of the start: the first outings are not met by
        /// its garrison; the nearest ones stand just beyond, in ring 1).</summary>
        public double[] DungeonChance = { 0, .03, .03 };
        /// <summary>Just past ring 0, out to <see cref="NearDungeonBand"/> metres beyond its edge, anthills are this much
        /// likelier (in place of ring 1's <see cref="DungeonChance"/>): whichever way the player first walks out of the calm
        /// start, an anthill stands not far off (the first ones were met only after the demo's end).</summary>
        public double NearDungeonChance = .09;
        public float NearDungeonBand = 112f;
        /// <summary>
        /// No two anthills nearer than this (metres between their chunk centres): from one mouth the other is not even
        /// streamed in (WorldStreamer loads chunks within 72 m). Of two too near, the lower roll stands
        /// (WorldEvents.DungeonRoll); the other chunk takes another event or none. Kayosac, 2026-12-06: a tester often met
        /// two anthills facing each other.
        /// </summary>
        public float MinDungeonSpacing = 80f;
        /// <summary>
        /// While the story sends the player to find an anthill and none has been found yet (DungeonProgress.HuntOuting), the
        /// chance just past the calm start by outing of that search (the last value holds from then on): the first outings
        /// keep the world's own <see cref="NearDungeonChance"/>, so a quick player searches as usual; a slow one finds them a
        /// little thicker every outing, at most .2 (the old first-time exception: one in nearly every direction, ~31 within
        /// 360 m, against ~15 at .09). Once one is found the world's own chance holds again (Kayosac, 2026-12-06: .35 that
        /// lasted until the apron was home put them «на каждом шагу»).
        /// </summary>
        public double[] HuntDungeonChance = { .09, .09, .12, .15, .18, .2 };

        /// <summary>The chance just past the calm start on outing <paramref name="outing"/> of the search (-1: no search).</summary>
        public double HuntChanceAt(int outing) =>
            outing < 0 || HuntDungeonChance.Length == 0 ? NearDungeonChance
            : Math.Max(NearDungeonChance, HuntDungeonChance[Math.Min(outing, HuntDungeonChance.Length - 1)]);

        /// <summary>Chance of a dungeon entrance on a fitting chunk <paramref name="c"/> of ring <paramref name="ring"/>.</summary>
        public double DungeonChanceAt(ChunkCoord c, int ring)
        {
            if (ring != 1) return DungeonChance[ring];
            double d = Math.Sqrt((double)c.X * c.X + (double)c.Y * c.Y) * ChunkSize;
            return d < InnerRadius + NearDungeonBand ? NearDungeonChance : DungeonChance[1];
        }
        /// <summary>Chance of a find on a chunk of the plainer forms (rivers, canyons, mazes, slopes…), by ring: the further
        /// from the start, the richer (with <see cref="SceneFindChance"/> finds are worth ~17 / 30 / 37 a chunk by ring).</summary>
        public double[] FindChance = { .20, .45, .55 };
        /// <summary>Chance of a find on a flat scene (a plain; a landmark without a focus has six tenths of it), by ring.</summary>
        public double[] SceneFindChance = { .35, .60, .80 };
        public double[] SecondMaze = { 0, .5, .6 };
        /// <summary>Chance of a landmark (2 × 2 chunks) in a district, and of a second one, per ring.</summary>
        public double[] Landmark = { .6, .85, .85 };
        public double[] SecondLandmark = { 0, .45, .5 };

        public int RingOf(ChunkCoord c)
        {
            double d = Math.Sqrt((double)c.X * c.X + (double)c.Y * c.Y) * ChunkSize;
            return d < InnerRadius ? 0 : d < MiddleRadius ? 1 : 2;
        }

        public int RingAt(double metresX, double metresY)
        {
            double d = Math.Sqrt(metresX * metresX + metresY * metresY);
            return d < InnerRadius ? 0 : d < MiddleRadius ? 1 : 2;
        }

        /// <summary>The start overlook and its neighbours stay plain.</summary>
        public static bool IsStartArea(ChunkCoord c) => Math.Abs(c.X) <= 1 && Math.Abs(c.Y) <= 1;
    }

    /// <summary>
    /// Heights at the corners of the chunk grid: 0 low, 1 plateau, 2 summit. A function of the seed and the corner
    /// only, so neighbours always agree. Corner (i, j) is the south-west corner of chunk (i, j).
    /// Neighbouring corners never differ by more than one level.
    /// </summary>
    public sealed class CornerField
    {
        readonly int seed;
        readonly WorldRules rules;
        readonly Dictionary<(int, int), int> levels = new Dictionary<(int, int), int>();
        readonly int maxLevel;
        readonly BiomeField biomes;

        public CornerField(int seed, WorldRules rules, BiomeField biomes = null)
        {
            this.seed = seed;
            this.rules = rules;
            this.biomes = biomes;
            foreach (var t in rules.LevelThresholds) maxLevel = Math.Max(maxLevel, t.Length);
            maxLevel = Math.Max(maxLevel, rules.StartLevel);
        }

        /// <summary>
        /// Level of a corner: the level its noise asks for, lowered so that no two neighbouring corners (diagonals
        /// too) differ by more than one — every chunk then has at most two levels, which the cliff shapes cover.
        /// A pure function of the coordinate (the lower envelope of the wanted levels), cached.
        /// </summary>
        public int Level(int i, int j)
        {
            if (levels.TryGetValue((i, j), out int cached)) return cached;
            int level = Wanted(i, j);
            for (int r = 1; r <= maxLevel && level > r - 1; r++)
                for (int di = -r; di <= r; di++)
                    for (int dj = -r; dj <= r; dj++)
                    {
                        if (Math.Max(Math.Abs(di), Math.Abs(dj)) != r) continue;
                        level = Math.Min(level, Wanted(i + di, j + dj) + r);
                    }
            levels[(i, j)] = level;
            return level;
        }

        public void Corners(ChunkCoord c, int[] result)
        {
            result[0] = Level(c.X, c.Y + 1);
            result[1] = Level(c.X + 1, c.Y + 1);
            result[2] = Level(c.X + 1, c.Y);
            result[3] = Level(c.X, c.Y);
        }

        public bool IsFlatLow(ChunkCoord c) =>
            Level(c.X, c.Y) == 0 && Level(c.X + 1, c.Y) == 0 && Level(c.X, c.Y + 1) == 0 && Level(c.X + 1, c.Y + 1) == 0;

        /// <summary>Corners of the start area (chunks −1…1 round the centre).</summary>
        public static bool IsStartCorner(int i, int j) => i >= -1 && i <= 2 && j >= -1 && j <= 2;

        int Wanted(int i, int j)
        {
            if (IsStartCorner(i, j)) return rules.StartLevel;
            double x = (i - .5) * rules.ChunkSize, y = (j - .5) * rules.ChunkSize;
            if (Math.Sqrt(x * x + y * y) < rules.FlatRadius) return 0;
            // The swamp lies low and rises one level at most: terraces of swamp a cliff above the rest.
            if (biomes != null && (biomes.IsSwamp(new ChunkCoord(i, j)) || biomes.IsSwamp(new ChunkCoord(i - 1, j)) ||
                                   biomes.IsSwamp(new ChunkCoord(i, j - 1)) || biomes.IsSwamp(new ChunkCoord(i - 1, j - 1))))
                return biomes.Raised(i, j) ? 1 : 0;
            var thresholds = rules.LevelThresholds[rules.RingAt(x, y)];
            double noise = Noise(i, j);
            int level = 0;
            while (level < thresholds.Length && noise > thresholds[level]) level++;
            return level;
        }

        double Noise(int i, int j) => (Value(i, j, rules.NoiseCell, Salt.Noise) * 2 + Value(i, j, Math.Max(1, rules.NoiseCell / 2), Salt.Noise2)) / 3;

        double Value(int i, int j, int cell, int salt)
        {
            int gx = FloorDiv(i, cell), gy = FloorDiv(j, cell);
            double fx = (i - gx * cell) / (double)cell, fy = (j - gy * cell) / (double)cell;
            double sx = fx * fx * (3 - 2 * fx), sy = fy * fy * (3 - 2 * fy);
            double a = Hash.Unit(seed, salt, gx, gy), b = Hash.Unit(seed, salt, gx + 1, gy);
            double c = Hash.Unit(seed, salt, gx, gy + 1), d = Hash.Unit(seed, salt, gx + 1, gy + 1);
            return (a * (1 - sx) + b * sx) * (1 - sy) + (c * (1 - sx) + d * sx) * sy;
        }

        internal static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
    }
}
