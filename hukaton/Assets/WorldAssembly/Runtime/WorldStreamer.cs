using System.Collections.Generic;
using Hakaton.Expeditions;
using Hakaton.Expeditions.Cards;
using Hakaton.Expeditions.Events;
using Hakaton.Feel;
using Hakaton.OldApiary;
using UnityEngine;
using UnityEngine.AI;

namespace Hakaton.WorldAssembly.Unity
{
    /// <summary>
    /// The endless world of the outing (Kayospace «Открытый мир v2»): a new <see cref="WorldMap"/> each outing, chunk
    /// prefabs loaded around the player and unloaded behind, each with its own baked navigation joined to its
    /// neighbours by links. What happened in a chunk is remembered when it unloads (loot taken, creatures hurt or
    /// dead, ice and burnt thickets, moved props, burnt grass and wood, trees that came alive, things lying around) and
    /// restored when it loads again. Chunks are as alive as the Old Apiary: what burns there burns here (through
    /// <see cref="fire"/>), its trees can be awakened, its loose props pushed about.
    /// </summary>
    public sealed class WorldStreamer : MonoBehaviour, IOutingWorld, IOutingLocation, IOutingCheats, IOutingCentre
    {
        [Header("Content")]
        public ChunkCatalog catalog;
        public WorldContent content;
        [Tooltip("Loaded chunks live here.")]
        public Transform root;
        [Tooltip("Whose position decides what is loaded (the player).")]
        public Transform player;
        [Tooltip("Runs fire across the loaded chunks' burnables, as the Old Apiary's own field does there.")]
        public BurnableField fire;

        [Header("Streaming")]
        [Min(16)] public float loadRadius = 72;
        [Min(16)] public float unloadRadius = 104;
        [Min(1)] public int loadsPerFrame = 2;
        [Tooltip("0: a new random world every outing. Any other value: always this world (testing).")]
        public int fixedSeed;
        [Tooltip("0: the world rules' own ring scale. Any other value: the rings stretched by this instead (tests use 1, the compact world, ring 0 at its full 64 m).")]
        public float ringScale;
        [Tooltip("Until the first anthill has been come up to: the chance of one per fitting chunk just past the calm start " +
                 "(WorldRules.NearDungeonChance otherwise), so the first is hard to miss.")]
        [Range(0, 1)] public float firstAnthillChance = .2f;

        public WorldMap Map { get; private set; }
        public int Seed { get; private set; }
        public bool Active { get; private set; }
        public int LoadedCount => loaded.Count;
        /// <summary>Treasure chests in the loaded chunks (tests, debug).</summary>
        public int ChestCount { get { int n = 0; foreach (var e in loaded.Values) if (e.chest) n++; return n; } }
        public bool IsLoaded(ChunkCoord c) => loaded.ContainsKey(c);
        /// <summary>The expedition of the current outing (null between outings).</summary>
        public ExpeditionWorld World => Active ? world : null;
        /// <summary>Changes whenever a chunk loads or unloads.</summary>
        public int Version { get; private set; }

        sealed class Loaded
        {
            public ChunkPlan plan;
            public ChunkView view;
            public NavMeshDataInstance nav;
            public readonly List<Mesh> meshes = new List<Mesh>();
            public readonly List<(int index, WorldLoot loot)> loot = new List<(int, WorldLoot)>();
            public readonly List<(int index, WorldCreature creature)> creatures = new List<(int, WorldCreature)>();
            public readonly List<(int index, TarPuddleZone tar)> tar = new List<(int, TarPuddleZone)>();
            public TreasureChest chest;
            public TreasureChest sunken;
            /// <summary>The prop patches' things laid on this load, in laying order.</summary>
            public readonly List<GameObject> patch = new List<GameObject>();
            public BeastBrawl brawl;
            public Oddity oddity;
            public CraterPit pit;
        }

        sealed class Memory
        {
            public readonly HashSet<int> takenLoot = new HashSet<int>();
            public readonly Dictionary<int, (bool alive, int health, Vector3 position)> creatures = new Dictionary<int, (bool, int, Vector3)>();
            public readonly HashSet<int> resolved = new HashSet<int>();
            public readonly Dictionary<int, (Vector3 position, Quaternion rotation)> props = new Dictionary<int, (Vector3, Quaternion)>();
            public readonly HashSet<int> burnt = new HashSet<int>();
            /// <summary>Props broken to pieces: they do not come back (nor what was inside).</summary>
            public readonly HashSet<int> broken = new HashSet<int>();
            /// <summary>Fixed things taken apart (fences): they do not come back either.</summary>
            public readonly HashSet<int> brokenFixed = new HashSet<int>();
            /// <summary>The prop patches' things (pumpkins) by the order they are laid in: broken ones, and where moved ones lie.</summary>
            public readonly HashSet<int> patchBroken = new HashSet<int>();
            public readonly Dictionary<int, (Vector3 position, Quaternion rotation)> patchMoved = new Dictionary<int, (Vector3, Quaternion)>();
            public readonly HashSet<int> awakened = new HashSet<int>();
            /// <summary>Natural tar pools burnt out or washed away: they do not come back.</summary>
            public readonly HashSet<int> tarGone = new HashSet<int>();
            public readonly List<GameObject> loose = new List<GameObject>();
            public bool chestOpened;
            public bool sunkenOpened;
            /// <summary>A mimic as it was left: shut, on guard where it last hid, killed or opened.</summary>
            public ChestMimic.Snapshot? mimic;
            public BeastBrawl.Save brawl;
            public Oddity.State? oddity;
            public CraterPit.Save? pit;
        }

        const int PocketIndex = 1000;

        readonly Dictionary<ChunkCoord, Loaded> loaded = new Dictionary<ChunkCoord, Loaded>();
        readonly Dictionary<ChunkCoord, Memory> memory = new Dictionary<ChunkCoord, Memory>();
        readonly Dictionary<(ChunkCoord, Side), List<NavMeshLinkInstance>> links = new Dictionary<(ChunkCoord, Side), List<NavMeshLinkInstance>>();
        readonly List<ChunkCoord> wanted = new List<ChunkCoord>();
        readonly List<ChunkCoord> leaving = new List<ChunkCoord>();
        ExpeditionWorld world;

        float Size => Map.Rules.ChunkSize;
        /// <summary>The world is laid out around the chunk root (rotation is ignored).</summary>
        Vector3 Origin => root ? root.position : transform.position;

        // ---------- IOutingWorld ----------

        public Pose BeginOuting(ExpeditionWorld expedition)
        {
            EndOuting();
            world = expedition;
            Seed = fixedSeed != 0 ? fixedSeed : new System.Random().Next(1, int.MaxValue);
            var rules = ringScale > 0 ? new WorldRules { RingScale = ringScale, RingZeroScale = ringScale == 1 ? 1 : new WorldRules().RingZeroScale } : new WorldRules();
            // Until the player has come up to an anthill once, they stand thick just past the calm start: the first one
            // is not missed (an exception for the first time only; after it the world's own chance holds).
            if (world.Firsts != null && !world.Firsts.anthillLineShown) rules.NearDungeonChance = System.Math.Max(rules.NearDungeonChance, firstAnthillChance);
            Map = new WorldMap(Seed, rules);
            Active = true;
            world.finds.Clear();
            world.obstacles.Clear();
            world.creatures.Clear();
            world.props.Clear();
            // Everything around the start loads behind the departure fade.
            Stream(Origin, int.MaxValue);
            var start = loaded.TryGetValue(new ChunkCoord(0, 0), out var s) && s.view.departurePose ? s.view.departurePose : null;
            return start ? new Pose(start.position, start.rotation) : new Pose(Origin + Vector3.up * 2, Quaternion.identity);
        }

        DungeonSite dungeons;
        /// <summary>The dungeons under this world's entrances.</summary>
        public DungeonSite Dungeons
        {
            get
            {
                if (!dungeons) dungeons = GetComponent<DungeonSite>();
                if (!dungeons) dungeons = gameObject.AddComponent<DungeonSite>();
                return dungeons;
            }
        }

        /// <summary>The start hill (the world's origin); not underground, where the dungeon lies elsewhere.</summary>
        public bool TryGetCentre(out Vector3 centre)
        {
            centre = Origin;
            return Active && !(dungeons && dungeons.Underground);
        }

        /// <summary>Ring 1 begins here (<see cref="WorldRules.InnerRadius"/>): the beasts grow wilder, the finds richer.</summary>
        public float WilderFrom => Map != null ? Map.Rules.InnerRadius : 0;

        public void EndOuting()
        {
            if (dungeons) dungeons.Clear();
            if (!Active && loaded.Count == 0) return;
            foreach (var coord in new List<ChunkCoord>(loaded.Keys)) Unload(coord, remember: false);
            foreach (var m in memory.Values)
                foreach (var go in m.loose)
                    if (go) Destroy(go);
            memory.Clear();
            links.Clear();
            Active = false;
            Map = null;
            roadLines.Clear();
            if (world)
            {
                world.finds.Clear();
                world.obstacles.Clear();
                world.creatures.Clear();
                world.props.Clear();
            }
        }

        void OnDisable() { if (Active) EndOuting(); }

        void Update()
        {
            if (!Active || !player) return;
            // WebGL runs on one thread: one chunk a frame keeps the walk smooth (a chunk costs about 1–3 ms in the
            // editor, several times that in a browser).
            Stream(player.position, Application.platform == RuntimePlatform.WebGLPlayer ? 1 : loadsPerFrame);
            Ambience();
        }

        // ---------- roads ----------

        [Tooltip("Width of the worn roads between landmarks, m.")]
        [Min(.5f)] public float roadWidth = 1.7f;
        public int RoadsPainted { get; private set; }

        /// <summary>
        /// The roads through a chunk, laid on its ground as it stands: a strip of path ground following a smooth line
        /// from edge middle to edge middle (where chunks join) through a wandering point inside. Where something stands
        /// on the road, the ground is steep or under water, the strip breaks. Landmarks keep their own trails.
        /// </summary>
        void PaintRoads(Loaded entry, ChunkCoord coord)
        {
            if (!content || !content.roadMaterial || entry.plan.Shape.Kind == ShapeKind.Landmark) return;
            var roads = Map.RoadsThrough(coord);
            if (roads.Count == 0) return;
            var ground = entry.view.worldUv.Length > 0 && entry.view.worldUv[0] ? entry.view.worldUv[0].GetComponent<MeshCollider>() : null;
            if (!ground) return;
            Physics.SyncTransforms();
            float baseY = entry.view.transform.position.y;
            foreach (var road in roads)
            {
                int k = road.Cells.IndexOf(coord);
                var mesh = RoadStrip(road, k, ground, baseY);
                if (!mesh) continue;
                var go = new GameObject("Road");
                go.transform.SetParent(entry.view.transform, false);
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = content.roadMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                entry.meshes.Add(mesh);
                RoadsPainted++;
            }
        }

        sealed class RoadLine
        {
            public readonly List<Vector2> Points = new List<Vector2>();
            /// <summary>Per cell of the road: the control points from where it comes in to where it goes out.</summary>
            public int[] In, Out;
        }

        readonly Dictionary<int, RoadLine> roadLines = new Dictionary<int, RoadLine>();

        /// <summary>
        /// Control points of a road in world XZ: the edge middles where it passes from chunk to chunk and, inside each
        /// chunk, a wandering point — the middle at its ends and over river crossings, the two ends of a ramp.
        /// </summary>
        RoadLine Line(Road road)
        {
            if (roadLines.TryGetValue(road.Id, out var line)) return line;
            line = new RoadLine { In = new int[road.Cells.Count], Out = new int[road.Cells.Count] };
            var o = new Vector2(Origin.x, Origin.z);
            int last = road.Cells.Count - 1;
            for (int k = 0; k <= last; k++)
            {
                var c = road.Cells[k];
                var centre = o + new Vector2(c.X, c.Y) * Size;
                if (k > 0)
                {
                    var p = road.Cells[k - 1];
                    line.Points.Add(o + new Vector2(p.X + c.X, p.Y + c.Y) * Size / 2);
                    line.Out[k - 1] = line.In[k] = line.Points.Count - 1;
                }
                else line.In[k] = 0;
                var plan = Map.Chunk(c);
                var prefab = catalog ? catalog.Find(plan.Shape.Id, plan.Variant.Id, ChunkCatalog.Land(plan.Biome, plan.Zone)) : null;
                if (k == 0 || k == last || plan.Shape.Kind == ShapeKind.River) line.Points.Add(centre);
                else if (prefab && prefab.roadGuide.Length >= 2)
                {
                    // Up the ramp: its end nearer to where the road comes in first.
                    var turn = Quaternion.Euler(0, 90 * plan.Rotation, 0);
                    var a = turn * prefab.roadGuide[0];
                    var b = turn * prefab.roadGuide[prefab.roadGuide.Length - 1];
                    Vector2 pa = centre + new Vector2(a.x, a.z), pb = centre + new Vector2(b.x, b.z);
                    var entry = line.Points[line.Points.Count - 1];
                    if (Vector2.Distance(entry, pb) < Vector2.Distance(entry, pa)) (pa, pb) = (pb, pa);
                    line.Points.Add(pa);
                    line.Points.Add(pb);
                }
                else
                {
                    float jx = (float)Hash.Unit(Seed, road.Id, c.X, c.Y) * 2 - 1, jy = (float)Hash.Unit(Seed, road.Id + 1, c.X, c.Y) * 2 - 1;
                    line.Points.Add(centre + new Vector2(jx, jy) * 2.6f);
                }
                if (k == last) line.Out[k] = line.Points.Count - 1;
            }
            roadLines[road.Id] = line;
            return line;
        }

        static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return .5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (3 * p1 - p0 - 3 * p2 + p3) * t3);
        }

        readonly List<Vector2> roadLine = new List<Vector2>();
        readonly List<Vector3> roadVertices = new List<Vector3>();
        readonly List<Vector2> roadUv = new List<Vector2>();
        readonly List<int> roadTriangles = new List<int>();

        Mesh RoadStrip(Road road, int k, MeshCollider ground, float baseY)
        {
            if (k < 0) return null;
            // The line over this chunk: from the edge middle where it comes in to the one where it goes out.
            var line = Line(road);
            var pts = line.Points;
            Vector2 At(int i) => pts[Mathf.Clamp(i, 0, pts.Count - 1)];
            roadLine.Clear();
            for (int seg = line.In[k]; seg < line.Out[k]; seg++)
            {
                Vector2 p0 = At(seg - 1), p1 = At(seg), p2 = At(seg + 1), p3 = At(seg + 2);
                int n = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(p1, p2) / .5f));
                for (int s = roadLine.Count == 0 ? 0 : 1; s <= n; s++) roadLine.Add(CatmullRom(p0, p1, p2, p3, s / (float)n));
            }
            if (roadLine.Count < 2) return null;
            roadVertices.Clear(); roadUv.Clear(); roadTriangles.Clear();
            bool open = false;
            float waterY = baseY - .25f;
            for (int i = 0; i < roadLine.Count; i++)
            {
                var p = roadLine[i];
                var along = (roadLine[Mathf.Min(i + 1, roadLine.Count - 1)] - roadLine[Mathf.Max(i - 1, 0)]).normalized;
                var across = new Vector2(-along.y, along.x);
                float w = roadWidth * (.85f + .3f * (float)Hash.Unit(Seed, road.Id + 2, Mathf.RoundToInt(p.x * 2), Mathf.RoundToInt(p.y * 2))) / 2;
                bool ok = true;
                var row = new Vector3[3];
                for (int j = 0; j < 3 && ok; j++)
                {
                    var q = p + across * (j - 1) * w;
                    var from = new Vector3(q.x, baseY + 40, q.y);
                    if (!ground.Raycast(new Ray(from, Vector3.down), out var hit, 80) || hit.normal.y < .8f || hit.point.y < waterY) { ok = false; break; }
                    // Anything standing on the road (a rock, a fence, a bridge) breaks it.
                    if (Physics.Raycast(from, Vector3.down, out var any, 80, ~(1 << 4), QueryTriggerInteraction.Ignore) && any.collider != ground && any.point.y > hit.point.y + .1f) { ok = false; break; }
                    row[j] = hit.point + hit.normal * .045f;
                }
                if (!ok) { open = false; continue; }
                int b = roadVertices.Count;
                for (int j = 0; j < 3; j++) { roadVertices.Add(row[j]); roadUv.Add(new Vector2(row[j].x, row[j].z) / 4f); }
                if (open) roadTriangles.AddRange(new[] { b - 3, b - 2, b, b - 2, b + 1, b, b - 2, b - 1, b + 1, b - 1, b + 2, b + 1 });
                open = true;
            }
            if (roadTriangles.Count == 0) return null;
            var mesh = new Mesh { name = "Road" };
            mesh.SetVertices(roadVertices);
            mesh.SetUVs(0, roadUv);
            mesh.SetTriangles(roadTriangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // ---------- places that sound ----------

        [Tooltip("At most this many places sound at once (each takes one of the sound player's sources).")]
        [Min(0)] public int ambientVoices = 2;
        readonly List<AmbientSpot> sounding = new List<AmbientSpot>();
        readonly List<(float distance, AmbientSpot spot)> heard = new List<(float, AmbientSpot)>();

        /// <summary>The nearest few places in earshot loop through the expedition's sound player; the rest are quiet.</summary>
        void Ambience()
        {
            var sfx = world ? world.sfx : null;
            if (!sfx) return;
            heard.Clear();
            var at = player.position;
            foreach (var entry in loaded.Values)
                foreach (var spot in entry.view.ambient)
                {
                    if (!spot || !spot.cue) continue;
                    float d = Vector3.Distance(at, spot.transform.position);
                    if (d < spot.cue.maxDistance) heard.Add((d, spot));
                }
            heard.Sort((a, b) => a.distance.CompareTo(b.distance));
            for (int i = sounding.Count - 1; i >= 0; i--)
            {
                var spot = sounding[i];
                int rank = heard.FindIndex(h => h.spot == spot);
                if (spot && rank >= 0 && rank < ambientVoices) continue;
                if (spot) sfx.StopLoop(spot);
                sounding.RemoveAt(i);
            }
            for (int i = 0; i < heard.Count && i < ambientVoices; i++)
            {
                var spot = heard[i].spot;
                // Fades in over the last few metres of its reach instead of starting at full volume.
                float edge = Mathf.Clamp01((spot.cue.maxDistance - heard[i].distance) / 4);
                sfx.Loop(spot, spot.cue, spot.transform.position, spot.volume * edge);
                if (!sounding.Contains(spot)) sounding.Add(spot);
            }
        }

        void Quiet(ChunkView view)
        {
            var sfx = world ? world.sfx : null;
            foreach (var spot in view.ambient)
            {
                if (!spot) continue;
                if (sfx) sfx.StopLoop(spot);
                sounding.Remove(spot);
            }
        }

        // ---------- streaming ----------

        public ChunkCoord CoordAt(Vector3 position) =>
            new ChunkCoord(Mathf.RoundToInt((position.x - Origin.x) / Size), Mathf.RoundToInt((position.z - Origin.z) / Size));

        // ---------- debug ----------

        /// <summary>For the cheat menu: the chunk under <paramref name="position"/> as the map planned it.</summary>
        public string DescribeLocation(Vector3 position)
        {
            if (!Active || Map == null) return "Бесконечный мир не загружен.";
            if (dungeons && dungeons.Underground) return dungeons.Describe(position);
            var rules = Map.Rules;
            var c = CoordAt(position);
            var plan = Map.Chunk(c);
            float dx = position.x - Origin.x, dz = position.z - Origin.z, dy = position.y - Origin.y;
            float metres = Mathf.Sqrt(dx * dx + dz * dz);
            string ringSpan = plan.Ring == 0 ? $"0–{rules.InnerRadius:0} м"
                : plan.Ring == 1 ? $"{rules.InnerRadius:0}–{rules.MiddleRadius:0} м" : $"от {rules.MiddleRadius:0} м";
            var sb = new System.Text.StringBuilder();
            sb.Append("Бесконечный мир, сид ").Append(Seed).Append('\n');
            sb.Append("От центра: ").Append(metres.ToString("0")).Append(" м, высота ").Append(dy.ToString("0.0")).Append(" м\n");
            sb.Append("Кольцо: ").Append(plan.Ring).Append(" (").Append(ringSpan).Append(")\n");
            sb.Append("Биом: ").Append(BiomeName(plan)).Append('\n');
            sb.Append("Чанк: ").Append(c.X).Append(", ").Append(c.Y);
            if (WorldRules.IsStartArea(c)) sb.Append(" (старт)");
            sb.Append('\n');
            sb.Append("Заготовка: ").Append(plan.Shape.Id).Append(" / ").Append(plan.Variant.Id)
                .Append(", поворот ").Append(plan.Rotation * 90).Append("°, уровень ").Append(plan.BaseLevel).Append('\n');
            sb.Append("Тип: ").Append(plan.Shape.Kind);
            if (plan.Forest) sb.Append(", чаща");
            if (plan.MazeHeart) sb.Append(", сердце лабиринта");
            if (!string.IsNullOrEmpty(plan.Theme)) sb.Append("\nЖители: ").Append(plan.Theme).Append(" (групп ").Append(plan.Spawns.Count).Append(')');
            if (!string.IsNullOrEmpty(plan.Event)) sb.Append("\nСобытие: ").Append(plan.Event);
            if (!string.IsNullOrEmpty(plan.PocketReward)) sb.Append("\nНаграда в кармане: ").Append(plan.PocketReward);
            if (plan.Loot.Count > 0) sb.Append("\nНаходки: ").Append(string.Join(", ", plan.Loot));
            return sb.ToString();
        }

        public string GoToNearestDungeon()
        {
            if (!Active || Map == null || !player) return "Бесконечный мир не загружен.";
            if (Dungeons.Underground) return "Вы уже в данже.";
            var here = CoordAt(player.position);
            for (int r = 0; r <= 24; r++)
                for (int dx = -r; dx <= r; dx++)
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                        var c = new ChunkCoord(here.X + dx, here.Y + dy);
                        if (Map.Chunk(c).Event != WorldEvents.Dungeon) continue;
                        Dungeons.GoTo(c, Origin + new Vector3(c.X * Size, 0, c.Y * Size));
                        return $"Иду к муравейнику в чанке {c.X}, {c.Y}.";
                    }
            return "В радиусе 24 чанков данжей нет.";
        }

        /// <summary>
        /// The nearest chunk (by straight distance) within <paramref name="reach"/> chunks of <paramref name="from"/> that
        /// holds a dungeon entrance, and its centre (the ant compass, before the hill itself is loaded).
        /// </summary>
        public bool NearestDungeonChunk(Vector3 from, int reach, out ChunkCoord coord, out Vector3 centre)
        {
            coord = default;
            centre = default;
            if (!Active || Map == null) return false;
            if (!Map.NearestEvent(WorldEvents.Dungeon, from.x - Origin.x, from.z - Origin.z, reach, out coord)) return false;
            centre = Origin + new Vector3(coord.X * Size, 0, coord.Y * Size);
            return true;
        }

        static string BiomeName(ChunkPlan plan)
        {
            if (plan.Biome != Biome.Swamp) return "Лес";
            switch (plan.Zone)
            {
                case SwampZone.Reach: return "Болото — плёс";
                case SwampZone.Drowned: return "Болото — утопленный лес";
                case SwampZone.Moss: return "Болото — моховые поля";
                case SwampZone.Burnt: return "Болото — гарь";
                default: return "Болото — топь";
            }
        }

        /// <summary>Loads up to <paramref name="budget"/> missing chunks round <paramref name="centre"/> now, nearest first (before a jump there).</summary>
        public void StreamNow(Vector3 centre, int budget)
        {
            if (Active) Stream(centre, budget);
        }

        void Stream(Vector3 centre, int budget)
        {
            var here = CoordAt(centre);
            int reach = Mathf.CeilToInt(loadRadius / Size) + 1;
            wanted.Clear();
            for (int dx = -reach; dx <= reach; dx++)
                for (int dy = -reach; dy <= reach; dy++)
                {
                    var c = new ChunkCoord(here.X + dx, here.Y + dy);
                    if (loaded.ContainsKey(c) || Distance(c, centre) > loadRadius) continue;
                    wanted.Add(c);
                }
            wanted.Sort((a, b) => Distance(a, centre).CompareTo(Distance(b, centre)));
            for (int i = 0; i < wanted.Count && i < budget; i++)
            {
                clock.Restart();
                Load(wanted[i]);
                Note(ref LoadTimes, (float)clock.Elapsed.TotalMilliseconds);
            }

            leaving.Clear();
            foreach (var c in loaded.Keys) if (Distance(c, centre) > unloadRadius) leaving.Add(c);
            foreach (var c in leaving)
            {
                clock.Restart();
                Unload(c, remember: true);
                Note(ref UnloadTimes, (float)clock.Elapsed.TotalMilliseconds);
            }
        }

        /// <summary>Running cost of streaming, for measuring (count, total and worst in ms).</summary>
        public struct Timing
        {
            public int Count;
            public float Total, Worst;
            public float Average => Count > 0 ? Total / Count : 0;
            public override string ToString() => $"{Count} × avg {Average:0.0} ms, worst {Worst:0.0} ms";
        }

        public Timing LoadTimes, UnloadTimes;
        readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();

        static void Note(ref Timing timing, float ms)
        {
            timing.Count++;
            timing.Total += ms;
            timing.Worst = Mathf.Max(timing.Worst, ms);
        }

        float Distance(ChunkCoord c, Vector3 p)
        {
            float dx = c.X * Size + Origin.x - p.x, dz = c.Y * Size + Origin.z - p.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        uint Pick(ChunkCoord c, int salt) => Hash.Of(Seed, 900 + salt, c.X, c.Y);

        void Load(ChunkCoord coord)
        {
            var plan = Map.Chunk(coord);
            var prefab = catalog ? catalog.Find(plan.Shape.Id, plan.Variant.Id, ChunkCatalog.Land(plan.Biome, plan.Zone)) : null;
            if (!prefab)
            {
                Debug.LogWarning($"[World] no prefab for {plan.Shape.Id}/{plan.Variant.Id}");
                prefab = catalog ? catalog.Find("plain", "grove") : null;
                if (!prefab) return;
            }
            var position = Origin + new Vector3(coord.X * Size, plan.BaseLevel * Map.Rules.PlateauHeight, coord.Y * Size);
            var rotation = Quaternion.Euler(0, 90 * plan.Rotation, 0);
            var view = Instantiate(prefab, position, rotation, root);
            view.name = $"{plan.Shape.Id}/{plan.Variant.Id} {coord}";
            var entry = new Loaded { plan = plan, view = view };
            loaded[coord] = entry;
            Version++;
            memory.TryGetValue(coord, out var mem);

            foreach (var filter in view.worldUv) if (filter) entry.meshes.Add(WorldSpaceUv(filter));
            if (view.navMesh) entry.nav = NavMesh.AddNavMeshData(view.navMesh, position, rotation);

            for (int i = 0; i < view.obstacles.Length; i++)
            {
                var o = view.obstacles[i];
                if (!o) continue;
                o.world = world;
                if (mem != null && mem.resolved.Contains(i)) o.ResolveAtOnce(); else o.ResetForOuting();
                world.obstacles.Add(o);
                if (fire) fire.JoinThorns(o);
            }
            for (int i = 0; i < view.props.Length; i++)
            {
                var p = view.props[i];
                if (!p) continue;
                if (mem != null && mem.broken.Contains(i) && p.TryGetComponent(out Breakable breakable)) { breakable.MarkBroken(); continue; }
                // A prop that fell out of the world comes back where it was made.
                if (mem != null && mem.props.TryGetValue(i, out var pose) && pose.position.y > position.y - 20)
                    p.Restore(pose.position, pose.rotation);
                world.props.Add(p);
            }
            if (mem != null)
                for (int i = 0; i < view.breakables.Length; i++)
                    if (view.breakables[i] && mem.brokenFixed.Contains(i)) view.breakables[i].MarkBroken();
            for (int i = 0; i < view.trees.Length; i++)
                if (view.trees[i] && mem != null && mem.awakened.Contains(i))
                {
                    MergedLooks.Unmerge(view.trees[i].gameObject);
                    view.trees[i].gameObject.SetActive(false);
                }
            if (fire)
                for (int i = 0; i < view.burnables.Length; i++)
                {
                    var b = view.burnables[i];
                    if (!b) continue;
                    fire.Join(b);
                    if (mem != null && mem.burnt.Contains(i)) fire.Burnt(b);
                }

            SwampPieces(entry, mem);
            SpawnLoot(entry, mem);
            SpawnChest(entry, mem);
            SpawnSunken(entry, mem);
            SpawnWisp(entry);
            SpawnEvent(entry, mem);
            SpawnCreatures(entry, mem);
            SpawnPit(entry, mem);
            LayPatches(entry);
            // The patches are laid again the same way: what was broken stays broken, what was moved lies where it was left.
            for (int i = 0; i < entry.patch.Count && mem != null; i++)
            {
                var thing = entry.patch[i];
                if (!thing) continue;
                if (mem.patchBroken.Contains(i) && thing.TryGetComponent(out Breakable gone)) gone.MarkBroken();
                else if (mem.patchMoved.TryGetValue(i, out var pose) && thing.TryGetComponent(out PhysicsProp moved)) moved.Restore(pose.position, pose.rotation);
            }
            PaintRoads(entry, coord);
            if (mem != null)
            {
                foreach (var go in mem.loose) if (go) go.SetActive(true);
                mem.loose.Clear();
            }
            foreach (var side in Sides.All)
            {
                var other = coord.Step(side);
                if (loaded.ContainsKey(other)) Join(coord, side);
            }
            Clearings(entry);
        }

        // ---------- dungeon entrances ----------

        readonly List<MeshCollider> groundHits = new List<MeshCollider>();

        /// <summary>
        /// Where the anthill's hill goes (the mouth of its passage, on the ground; the hill runs +Z from it): the spot and
        /// way round, of a few dozen tried, where the ground under the passage is level, the mouth can be walked into
        /// from the ground before it, the hill's skirt reaches the ground all round, no card obstacle stands, and no part
        /// of the scene's ground rises into the passage (<see cref="Pokes"/>). Round the chunk's middle first, a step
        /// further out when nothing there fits. Trees and loose things there are cleared afterwards (<see cref="Clearings"/>). Same answer every load.
        /// </summary>
        bool EntranceSpot(Loaded entry, out Vector3 place, out Quaternion turn)
        {
            var c = entry.plan.Coord;
            var middle = entry.view.transform.position;
            groundHits.Clear();
            foreach (var other in loaded.Values)
            {
                if ((other.view.transform.position - middle).sqrMagnitude > Size * Size * 2.5f) continue;
                foreach (var f in other.view.worldUv)
                    if (f && f.TryGetComponent(out MeshCollider mc) && mc.enabled) groundHits.Add(mc);
            }
            Physics.SyncTransforms();
            float spin = (float)(Hash.Unit(Seed, Salt.EventSpot, c.X, c.Y, 2) * 45);
            float best = float.MaxValue;
            place = default; turn = Quaternion.identity;
            // Round the chunk's middle first; only if nothing there fits, a step further out (a scene with something
            // standing in its middle).
            var centres = new List<Vector3>();
            for (int ring = 1; ring <= 2 && best == float.MaxValue; ring++)
            {
                centres.Clear();
                for (int x = -ring; x <= ring; x++)
                    for (int z = -ring; z <= ring; z++)
                        if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) == ring || ring == 1) centres.Add(middle + new Vector3(x * 2.5f, 0, z * 2.5f));
                foreach (var centre in centres)
                    for (int k = 0; k < 8; k++)
                    {
                        var q = Quaternion.Euler(0, spin + k * 45, 0);
                        var mouth = centre - q * new Vector3(0, 0, 4.25f);
                        float top = float.MinValue, low = float.MaxValue;
                        bool ok = true;
                        for (int ix = -1; ix <= 1 && ok; ix++)
                            for (int iz = 0; iz < 3 && ok; iz++)
                            {
                                if (!Ground(mouth + q * new Vector3(ix * 2.2f, 0, .5f + iz * 3.8f), out float h)) ok = false;
                                else { top = Mathf.Max(top, h); low = Mathf.Min(low, h); }
                            }
                        if (!ok) continue;
                        // Before the mouth: about the floor's height, so the player walks in.
                        if (!Ground(mouth + q * new Vector3(0, 0, -1.6f), out float front) || !Ground(mouth + q * new Vector3(0, 0, -3.2f), out float before)) continue;
                        float step = top - Mathf.Min(front, before);
                        if (step > .55f || Mathf.Max(front, before) > top + .35f) continue;
                        // The skirt goes a metre into the ground: the ground round the hill may not fall away further.
                        float skirt = 0;
                        foreach (var r in Skirt)
                            if (Ground(mouth + q * r, out float h)) skirt = Mathf.Max(skirt, top - h);
                        if (skirt > 1.05f) continue;
                        bool blocked = false;
                        foreach (var o in entry.view.obstacles)
                            if (o && Flat(o.transform.position - centre).sqrMagnitude < 8 * 8) { blocked = true; break; }
                        if (blocked) continue;
                        float score = (top - low) * 2 + Mathf.Abs(step) * 3 + skirt * .5f + Flat(centre - middle).magnitude * .15f;
                        if (score >= best || Pokes(mouth, q, top)) continue;
                        best = score; place = new Vector3(mouth.x, top, mouth.z); turn = q;
                    }
            }
            return best < float.MaxValue;
        }

        /// <summary>
        /// Whether the ground rises into the passage anywhere between the few points the spot was judged by (a step or a
        /// rock of the scene a metre or two wide can stand between them and block the way in): looked at every metre
        /// or so across its whole floor.
        /// </summary>
        bool Pokes(Vector3 mouth, Quaternion q, float floor)
        {
            for (int ix = -4; ix <= 4; ix++)
                for (int iz = 0; iz <= 8; iz++)
                    if (Ground(mouth + q * new Vector3(ix * .55f, 0, .3f + iz * .95f), out float h) && h > floor + .3f) return true;
            return false;
        }

        /// <summary>Round the hill's foot (15.5 m wide, 14 m deep from the mouth), in the passage's frame.</summary>
        static readonly Vector3[] Skirt =
        {
            new Vector3(-7.5f, 0, 0), new Vector3(7.5f, 0, 0), new Vector3(-7.5f, 0, 5), new Vector3(7.5f, 0, 5), new Vector3(-6, 0, 10),
            new Vector3(6, 0, 10), new Vector3(0, 0, 13.5f), new Vector3(-4, 0, 12.5f), new Vector3(4, 0, 12.5f),
        };

        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

        bool Ground(Vector3 at, out float height)
        {
            height = float.MinValue;
            var ray = new Ray(new Vector3(at.x, at.y + 60, at.z), Vector3.down);
            foreach (var mc in groundHits)
                if (mc && mc.Raycast(ray, out var hit, 160)) height = Mathf.Max(height, hit.point.y);
            return height > float.MinValue;
        }

        /// <summary>
        /// Clears round every dungeon entrance near <paramref name="entry"/>: its trees, bushes, stones and other still
        /// dressing, loose props, patches, and (under the hill itself) finds and chests are taken away, so nothing
        /// stands in the hill or before its mouth.
        /// </summary>
        void Clearings(Loaded entry)
        {
            if (!entry.view) return;
            var at = entry.view.transform.position;
            foreach (var e in DungeonEntrance.All)
            {
                if (!e) continue;
                var c = e.ClearCentre;
                float r = e.clearRadius;
                if (Flat(at - c).magnitude > r + Size * .75f) continue;
                Clear(entry, c, r, e.transform);
            }
        }

        void Clear(Loaded entry, Vector3 centre, float radius, Transform keep)
        {
            var view = entry.view;
            bool Near(Vector3 p, float r) => Flat(p - centre).sqrMagnitude < r * r;
            void Hide(GameObject go)
            {
                if (!go || !go.activeSelf || go.transform.IsChildOf(keep)) return;
                MergedLooks.Unmerge(go);
                go.SetActive(false);
            }
            foreach (var t in view.trees) if (t && Near(t.transform.position, radius)) Hide(t.gameObject);
            foreach (var p in view.props) if (p && Near(p.transform.position, radius)) Hide(p.gameObject);
            foreach (var b in view.breakables) if (b && Near(b.transform.position, radius)) Hide(b.gameObject);
            foreach (var b in view.burnables) if (b && Near(b.transform.position, radius)) Hide(b.gameObject);
            foreach (var thing in entry.patch) if (thing && Near(thing.transform.position, radius)) Hide(thing);
            // Under the hill: finds and the chest would be buried.
            const float hill = 10f;
            foreach (var (_, loot) in entry.loot) if (loot && Near(loot.transform.position, hill)) Hide(loot.gameObject);
            if (entry.chest && Near(entry.chest.transform.position, hill)) Hide(entry.chest.gameObject);
            // Still dressing drawn merged (bushes, stones, stumps, fallen logs): whatever stands up off the ground is cut
            // out of the merged mesh and switched off, and so are the colliders standing there.
            var ground = new HashSet<Component>();
            foreach (var f in view.worldUv)
                if (f)
                {
                    if (f.TryGetComponent(out Renderer gr)) ground.Add(gr);
                    if (f.TryGetComponent(out Collider gc)) ground.Add(gc);
                }
            bool Small(Bounds b) => b.size.x <= 9 && b.size.z <= 9 && b.size.y >= .25f;
            foreach (var look in view.GetComponentsInChildren<MergedLook>(true))
                for (int i = 0; i < look.sources.Length; i++)
                {
                    var r = look.sources[i];
                    if (!r || ground.Contains(r) || !r.enabled || !r.gameObject.activeInHierarchy || r.transform.IsChildOf(keep)) continue;
                    if (!Small(r.bounds) || !Near(r.bounds.center, radius)) continue;
                    look.Unmerge(i);
                    r.enabled = false;
                }
            foreach (var col in view.GetComponentsInChildren<Collider>())
            {
                if (ground.Contains(col) || col.isTrigger || col.attachedRigidbody || col.transform.IsChildOf(keep)) continue;
                if (col.GetComponentInParent<WorldObstacle>() || col.GetComponentInParent<WorldCreature>()) continue;
                if (Small(col.bounds) && Near(col.bounds.center, radius)) col.enabled = false;
            }
        }

        /// <summary>
        /// The rotten swamp's live pieces: gas vents join the outing's card zones; natural tar pools are laid as tar
        /// puddles (the «Лужа смолы» rules), except those that burnt out or were washed away before.
        /// </summary>
        void SwampPieces(Loaded entry, Memory mem)
        {
            var view = entry.view;
            foreach (var vent in view.gasVents) if (vent) vent.OnSpawned(world);
            if (!content || !content.tarPuddle) return;
            for (int i = 0; i < view.tarSpots.Length; i++)
            {
                var spot = view.tarSpots[i];
                if (!spot || (mem != null && mem.tarGone.Contains(i))) continue;
                var tar = world.SpawnForOuting(content.tarPuddle, spot.transform.position, spot.transform.rotation, view.transform);
                if (!tar) continue;
                tar.Setup(spot.radius, content.tarSlow, content.tarBurnSeconds, content.tarBurnDamage);
                entry.tar.Add((i, tar));
            }
        }

        void SpawnLoot(Loaded entry, Memory mem)
        {
            var plan = entry.plan;
            var sockets = entry.view.findSockets;
            if (sockets.Length > 0)
                for (int i = 0; i < plan.Loot.Count; i++)
                {
                    if (mem != null && mem.takenLoot.Contains(i)) continue;
                    // A valuable reward goes to the place the scene made for it (its first find spot); ordinary finds anywhere.
                    bool valuable = plan.Loot[i] != "find";
                    var socket = valuable ? sockets[0] : sockets[(Pick(plan.Coord, i) + (uint)i) % (uint)sockets.Length];
                    var loot = PlaceLoot(plan.Loot[i], socket, Pick(plan.Coord, 60 + i));
                    if (loot) entry.loot.Add((i, loot));
                }
            if (plan.PocketReward != null && entry.view.pocketSocket && (mem == null || !mem.takenLoot.Contains(PocketIndex)))
            {
                var loot = PlaceLoot(plan.PocketReward, entry.view.pocketSocket, Pick(plan.Coord, 59));
                if (loot) entry.loot.Add((PocketIndex, loot));
            }
        }

        readonly List<int> freeSockets = new List<int>();
        readonly RaycastHit[] chestHits = new RaycastHit[8];

        /// <summary>
        /// A treasure chest, maybe: the ring's table rolls whether the chunk has one and which (richer further out),
        /// from the seed and the chunk only. It stands on a find spot no find of this chunk uses; the start has none.
        /// An opened chest stays opened and empty when its chunk comes back.
        /// </summary>
        /// <summary>
        /// A chest on the bed of the chunk's deepest water (some chunks with deep water): the ring's sunken table rolls
        /// whether there is one and its tier (rich, but no legendary one in the centre and a very rare one in the middle),
        /// paying <see cref="WorldContent.sunkenRiches"/> times over; reached with «Притяжение» (<see cref="SunkenChest"/>).
        /// </summary>
        void SpawnSunken(Loaded entry, Memory mem)
        {
            var plan = entry.plan;
            var c = plan.Coord;
            if (!content || !entry.view.hasSunkenSpot || WorldRules.IsStartArea(c)) return;
            var table = content.SunkenTable(plan.Ring);
            if (!table) return;
            var prefab = table.Roll(Hash.Unit(Seed, Salt.ChestPresence, c.X, c.Y, 7), Hash.Unit(Seed, Salt.ChestTier, c.X, c.Y, 7));
            // No mimic lies under water.
            if (!prefab || prefab.GetComponent<ChestMimic>()) return;
            var at = entry.view.transform.TransformPoint(entry.view.sunkenSpot);
            float yaw = (float)Hash.Unit(Seed, Salt.ChestSpot, c.X, c.Y, 7) * 360;
            var chest = Instantiate(prefab, at, Quaternion.Euler(0, yaw, 0), entry.view.transform);
            chest.name = prefab.name + " (sunken)";
            chest.world = world;
            if (mem != null && mem.sunkenOpened) chest.SetEmpty();
            else chest.ResetForOuting();
            chest.CoinMultiplier = content.sunkenRiches;
            KeepOnBed(chest, true);
            var body = chest.GetComponent<Rigidbody>();
            if (!body) body = chest.gameObject.AddComponent<Rigidbody>();
            body.isKinematic = false;
            body.mass = 2;
            body.constraints = RigidbodyConstraints.FreezeRotation;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            var sunken = chest.gameObject.AddComponent<SunkenChest>();
            sunken.level = entry.view.transform.position.y - .3f;
            sunken.player = player;
            if (content.sunkenBubbles && !chest.Opened)
            {
                sunken.bubbles = Instantiate(content.sunkenBubbles, at + Vector3.up * .4f, Quaternion.identity, chest.transform);
                sunken.bubbles.name = "Bubbles";
            }
            entry.sunken = chest;
        }

        /// <summary>
        /// A will-o'-the-wisp over some swamp chunks: it leads to the chunk's treasure (a find, its chest, its sunken
        /// chest) or into one of its bog windows, by the seed.
        /// </summary>
        void SpawnWisp(Loaded entry)
        {
            var plan = entry.plan;
            var c = plan.Coord;
            if (!content || !content.wisp || plan.Biome != Biome.Swamp || plan.Shape.Kind == ShapeKind.Cliff) return;
            if (Hash.Unit(Seed, Salt.Event + 9, c.X, c.Y) >= .3) return;
            Vector3? treasure = null, bog = null;
            if (entry.sunken && !entry.sunken.Opened) treasure = entry.sunken.transform.position;
            else if (entry.chest && !entry.chest.Opened) treasure = entry.chest.transform.position;
            else foreach (var (_, find) in entry.loot) if (find && find.Available) { treasure = find.transform.position; break; }
            foreach (var o in entry.view.obstacles)
                if (o && o.GetComponent<BogMire>()) { bog = o.HasSurface ? o.SurfaceBounds.center : o.transform.position; break; }
            bool lure = Hash.Unit(Seed, Salt.Event + 10, c.X, c.Y) < .45;
            var target = lure && bog.HasValue ? bog : treasure ?? bog;
            if (!target.HasValue) return;
            double a = Hash.Unit(Seed, Salt.Event + 11, c.X, c.Y) * Mathf.PI * 2;
            var start = target.Value + new Vector3((float)System.Math.Cos(a), 0, (float)System.Math.Sin(a)) * 11 + Vector3.up * 1.3f;
            var wisp = Instantiate(content.wisp, start, Quaternion.identity, entry.view.transform);
            wisp.name = content.wisp.name;
            wisp.Lead(world, player, start, target.Value);
        }

        void SpawnChest(Loaded entry, Memory mem)
        {
            var plan = entry.plan;
            var c = plan.Coord;
            if (!content || WorldRules.IsStartArea(c)) return;
            var table = content.ChestTable(plan.Ring);
            if (!table) return;
            var prefab = table.Roll(Hash.Unit(Seed, Salt.ChestPresence, c.X, c.Y), Hash.Unit(Seed, Salt.ChestTier, c.X, c.Y));
            if (!prefab) return;
            int spot = ChestSpot(entry);
            if (spot < 0) return;
            var socket = entry.view.findSockets[spot];

            // On the ground under the spot (sockets sit .15 m above it); not on a branch or a roof overhead.
            Physics.SyncTransforms();
            var at = socket.position + Vector3.down * .15f;
            int count = Physics.RaycastNonAlloc(socket.position + Vector3.up * 2, Vector3.down, chestHits, 6, ~((1 << 2) | (1 << 4)), QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int h = 0; h < count; h++)
            {
                var hit = chestHits[h];
                if (hit.point.y > socket.position.y + .5f || hit.distance >= best) continue;
                best = hit.distance;
                at = hit.point;
            }
            // The lock (the chest's -Z) toward the middle of the chunk, where the player comes from, a little askew.
            var toMiddle = entry.view.transform.position - at;
            toMiddle.y = 0;
            float skew = (float)(Hash.Unit(Seed, Salt.ChestSpot, c.X, c.Y, 1) - .5) * 40;
            var facing = toMiddle.sqrMagnitude > .25f ? Quaternion.LookRotation(-toMiddle) * Quaternion.Euler(0, skew, 0) : Quaternion.Euler(0, skew * 9, 0);
            var chest = Instantiate(prefab, at, facing, entry.view.transform);
            chest.name = prefab.name;
            chest.world = world;
            var mimic = chest.GetComponent<ChestMimic>();
            if (mimic && mem != null && mem.mimic.HasValue)
            {
                chest.ResetForOuting();
                mimic.Restore(mem.mimic.Value);
            }
            else if (mem != null && mem.chestOpened) chest.SetEmpty();
            else chest.ResetForOuting();
            KeepOnBed(chest, false);
            entry.chest = chest;
        }

        /// <summary>
        /// A chest set down under water stays on the bed: its wood does not lift it (Kayosac). <paramref name="always"/>
        /// for the sunken chest; any other only when the water's surface is over it where it is put. One knocked into
        /// water from land still floats; the sunken chest still comes up when «Притяжение» tears it loose (SunkenChest).
        /// </summary>
        static void KeepOnBed(TreasureChest chest, bool always)
        {
            if (!chest || !chest.TryGetComponent(out Buoyant buoyant)) return;
            if (!always)
            {
                var at = chest.transform.position + Vector3.up * .2f;
                if (!Physics.Raycast(at + Vector3.up * 8, Vector3.down, 8, 1 << 4, QueryTriggerInteraction.Ignore)) return;
            }
            buoyant.enabled = false;
            Destroy(buoyant);
        }

        /// <summary>
        /// Find spots no find of this chunk uses (taken or not, so the choice never changes), as SpawnLoot picks them;
        /// in socket order.
        /// </summary>
        void FreeSockets(Loaded entry)
        {
            var plan = entry.plan;
            var sockets = entry.view.findSockets;
            int n = sockets.Length;
            freeSockets.Clear();
            for (int s = 0; s < n; s++) if (sockets[s]) freeSockets.Add(s);
            for (int i = 0; i < plan.Loot.Count && n > 0; i++)
                freeSockets.Remove(plan.Loot[i] != "find" ? 0 : (int)((Pick(plan.Coord, i) + (uint)i) % (uint)n));
        }

        /// <summary>The find spot the chunk's chest takes, whether the chest is there or not: −1 for none free.</summary>
        int ChestSpot(Loaded entry)
        {
            var c = entry.plan.Coord;
            FreeSockets(entry);
            if (freeSockets.Count == 0) return -1;
            return freeSockets[(int)(Hash.Of(Seed, Salt.ChestSpot, c.X, c.Y) % (uint)freeSockets.Count)];
        }

        /// <summary>
        /// Where a payphone or a television stands: a find spot no find and no chest uses; else, when the scene has too
        /// few, a creature spot; else the navigation nearest the middle of the chunk.
        /// </summary>
        bool OdditySpot(Loaded entry, out Vector3 spot)
        {
            var c = entry.plan.Coord;
            uint pick = Hash.Of(Seed, Salt.EventSpot, c.X, c.Y);
            FreeSockets(entry);
            if (entry.chest)
                for (int i = freeSockets.Count - 1; i >= 0; i--)
                    if (Vector3.Distance(entry.view.findSockets[freeSockets[i]].position, entry.chest.transform.position) < 2.5f) freeSockets.RemoveAt(i);
            if (freeSockets.Count > 0)
            {
                spot = entry.view.findSockets[freeSockets[(int)(pick % (uint)freeSockets.Count)]].position;
                return true;
            }
            var creatureSockets = entry.view.creatureSockets;
            if (creatureSockets.Length > 0 && creatureSockets[(int)(pick % (uint)creatureSockets.Length)])
            {
                // A step aside, so the chunk's beasts gather round it rather than inside it.
                var socket = creatureSockets[(int)(pick % (uint)creatureSockets.Length)];
                spot = socket.position + socket.right * 1.6f;
                if (NavMesh.SamplePosition(spot, out var near, 1.5f, NavMesh.AllAreas)) { spot = near.position; return true; }
                spot = socket.position;
                return true;
            }
            if (NavMesh.SamplePosition(entry.view.transform.position, out var hit, 5, NavMesh.AllAreas)) { spot = hit.position; return true; }
            spot = default;
            return false;
        }

        /// <summary>
        /// The chunk's small event (<see cref="WorldEvents"/>), if its plan has one. A payphone or a television stands on
        /// a free spot (<see cref="OdditySpot"/>), facing the middle of the chunk; a brawl takes the creature spot nearest
        /// the middle, its packs and variant from the seed. Remembered events come back as left.
        /// </summary>
        void SpawnEvent(Loaded entry, Memory mem)
        {
            var plan = entry.plan;
            if (plan.Event == null || !content) return;
            var c = plan.Coord;
            var middle = entry.view.transform.position;
            if (plan.Event == WorldEvents.Brawl)
            {
                if (!content.brawl) return;
                var sockets = entry.view.creatureSockets;
                Vector3 at = middle;
                float best = float.MaxValue;
                foreach (var s in sockets)
                {
                    if (!s) continue;
                    float d = (s.position - middle).sqrMagnitude;
                    if (d < best) { best = d; at = s.position; }
                }
                if (NavMesh.SamplePosition(at, out var hit, 3, NavMesh.AllAreas)) at = hit.position;
                var brawl = Instantiate(content.brawl, at, Quaternion.identity, entry.view.transform);
                brawl.name = content.brawl.name;
                brawl.world = world;
                brawl.variant = Hash.Unit(Seed, Salt.EventKind + 2, c.X, c.Y) < .5 ? BeastBrawl.Variant.AlreadyFighting : BeastBrawl.Variant.Calm;
                if (mem != null && mem.brawl != null) brawl.Restore(mem.brawl);
                else brawl.Spawn((int)Hash.Of(Seed, Salt.EventSeed, c.X, c.Y));
                entry.brawl = brawl;
                return;
            }

            if (plan.Event == WorldEvents.Dungeon)
            {
                if (!content.dungeonEntrance || !content.anthillKit) return;
                if (!EntranceSpot(entry, out var place, out var turn)) { Debug.LogWarning($"[World] no room for a dungeon entrance on {plan}"); return; }
                var mound = Instantiate(content.dungeonEntrance, place, turn, entry.view.transform);
                mound.name = content.dungeonEntrance.name;
                mound.site = Dungeons;
                mound.coord = c;
                mound.seed = (int)(Hash.Of(Seed, Salt.Dungeon, c.X, c.Y) & 0x7fffffff);
                mound.Lay(content.anthillKit);
                // The neighbours already standing lose what grows into the clearing; this chunk's own go when it is done.
                foreach (var other in loaded.Values) if (other != entry) Clearings(other);
                return;
            }

            var prefab = plan.Event == WorldEvents.Payphone ? content.payphone : plan.Event == WorldEvents.Television ? content.television : null;
            if (!prefab) { Debug.LogWarning($"[World] no prefab for the event {plan.Event}"); return; }
            if (!OdditySpot(entry, out var spot))
            {
                Debug.LogWarning($"[World] no room for the {plan.Event} on {plan}");
                return;
            }
            var toMiddle = middle - spot;
            toMiddle.y = 0;
            var facing = toMiddle.sqrMagnitude > .25f ? Quaternion.LookRotation(toMiddle) : Quaternion.Euler(0, (float)(Hash.Unit(Seed, Salt.EventSpot, c.X, c.Y, 1) * 360), 0);
            var oddity = Instantiate(prefab, spot, facing, entry.view.transform);
            oddity.name = prefab.name;
            oddity.world = world;
            if (mem != null && mem.oddity.HasValue) oddity.Restore(mem.oddity.Value);
            entry.oddity = oddity;
        }

        /// <param name="pick">Seeds which item a pooled find turns out to be: the same for the same spot of the same world.</param>
        WorldLoot PlaceLoot(string id, Transform socket, uint pick)
        {
            var prefab = content ? content.Loot(id) : null;
            if (!prefab) return null;
            var loot = Instantiate(prefab, socket.position, socket.rotation, socket);
            loot.world = world;
            loot.PickFromPool(new System.Random((int)(pick & 0x7fffffff)));
            loot.guaranteed = true;
            loot.spawnPoints = null;
            loot.wander = 0;
            world.finds.Add(loot);
            // Rewards worth a detour sparkle, so they are seen from where the way to them starts; the glow goes with them.
            var glow = content.Glow(id);
            if (glow) Instantiate(glow, loot.transform.position + Vector3.up * .5f, Quaternion.identity, loot.transform);
            return loot;
        }

        /// <summary>The loot index of an element stone's find (CraterPit): past any the plan can make.</summary>
        const int PitBonusIndex = 950;
        /// <summary>Creature indices of what a pit lets out: past any group of the plan.</summary>
        const int PitCreatureIndex = 1000;

        /// <summary>
        /// A crater's focus part: its pit (CraterPit). The prize lies on the scene's first find spot near the bottom
        /// (rule one: always there); the pit adds one twist from the seed and remembers having gone off.
        /// </summary>
        void SpawnPit(Loaded entry, Memory mem)
        {
            var plan = entry.plan;
            if (!content || !world || plan.Shape.Kind != ShapeKind.Landmark) return;
            var (kind, i, j) = Landmarks.Parse(plan.Shape.Id);
            if (kind.Id != "crater" || !kind.HasFocus || i != kind.FocusI || j != kind.FocusJ) return;
            WorldLoot prize = null;
            foreach (var (index, loot) in entry.loot)
                if (index < plan.Loot.Count && plan.Loot[index] != "find") { prize = loot; break; }
            var twist = CraterPit.ForcedTwist ?? CraterPit.Pick(Hash.Unit(Seed, Salt.Loot, plan.Coord.X, plan.Coord.Y, 31));
            var pit = entry.view.gameObject.AddComponent<CraterPit>();
            int let = 0;
            pit.Begin(world, content, twist, prize, plan.Ring, Pick(plan.Coord, 31), mem?.pit,
                (at, radius, name) => NamedNear(at, radius, name),
                (role, at, pick) =>
                {
                    var prefab = content.Creature(role, pick);
                    if (!prefab) return null;
                    var creature = Instantiate(prefab, at, Quaternion.identity, entry.view.transform);
                    creature.world = world;
                    creature.spawnPoints = null;
                    creature.ResetForOuting(null);
                    entry.creatures.Add((PitCreatureIndex + let++, creature));
                    world.creatures.Add(creature);
                    return creature;
                },
                (id, at, pick) =>
                {
                    var socket = new GameObject("Pit find").transform;
                    socket.SetParent(entry.view.transform, false);
                    socket.position = at;
                    var loot = PlaceLoot(id, socket, pick);
                    if (loot) entry.loot.Add((PitBonusIndex, loot));
                    return loot;
                });
            entry.pit = pit;
        }

        /// <summary>The loaded chunks' scene objects whose name has <paramref name="name"/> in it, within a radius (seen from above).</summary>
        List<Transform> NamedNear(Vector3 at, float radius, string name)
        {
            var found = new List<Transform>();
            foreach (var entry in loaded.Values)
            {
                if (!entry.view) continue;
                var centre = entry.view.transform.position;
                if (new Vector2(centre.x - at.x, centre.z - at.z).magnitude > radius + Size) continue;
                foreach (var t in entry.view.GetComponentsInChildren<Transform>(true))
                {
                    if (!t.name.Contains(name)) continue;
                    // The scene object itself, not a child of it with a like name.
                    if (t.parent && t.parent.name.Contains(name)) continue;
                    var d = t.position - at;
                    if (new Vector2(d.x, d.z).magnitude <= radius) found.Add(t);
                }
            }
            return found;
        }

        /// <summary>
        /// The chunk's creature groups: each group round one of the chunk's creature sockets, the leader on it and the
        /// rest in a loose ring on the navigation. Remembered creatures come back as left; dead ones stay dead.
        /// </summary>
        void SpawnCreatures(Loaded entry, Memory mem)
        {
            var plan = entry.plan;
            var sockets = entry.view.creatureSockets;
            if (plan.Spawns.Count == 0 || sockets.Length == 0 || !content) return;
            int k = 0;
            // Ambushers of this chunk each take their own clump of cover.
            var cover = new List<Vector3>();
            for (int g = 0; g < plan.Spawns.Count; g++)
            {
                var spawn = plan.Spawns[g];
                var prefab = content.Creature(spawn.Creature, Pick(plan.Coord, 50 + g));
                var socket = sockets[(Pick(plan.Coord, 60) + (uint)g) % (uint)sockets.Length];
                float turn = Pick(plan.Coord, 70 + g) % 628 / 100f;
                // More groups than spots: the later ones settle a few metres off.
                int lap = g / sockets.Length;
                var centre = socket.position;
                if (lap > 0)
                {
                    float a = turn + lap * 2.1f;
                    var aside = centre + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (2.6f + .8f * lap);
                    if (NavMesh.SamplePosition(aside, out var spot, 2f, NavMesh.AllAreas)) centre = spot.position + Vector3.up * .15f;
                }
                var taken = new List<Vector3>();
                var group = new List<WorldCreature>();
                for (int m = 0; m < spawn.Count; m++, k++)
                {
                    bool remembered = false;
                    (bool alive, int health, Vector3 position) state = default;
                    if (mem != null && mem.creatures.TryGetValue(k, out state))
                    {
                        remembered = true;
                        if (!state.alive) continue;
                    }
                    if (!prefab) continue;
                    var at = Roomy(centre, taken, turn + m * 2.4f, m > 0 ? 1.4f + .45f * m : 0) ?? centre;
                    taken.Add(at);
                    var creature = Instantiate(prefab, at, socket.rotation, entry.view.transform);
                    creature.world = world;
                    creature.spawnPoints = null;
                    if (remembered) creature.Resume(state.health, state.position);
                    else creature.ResetForOuting(null);
                    // An ambusher (mantis man) settles in the nearest reeds round its spot.
                    // A leech goes under the nearest water instead.
                    if (creature.ambush.inWater) creature.HideInWater(entry.view.obstacles, cover, !remembered);
                    else if (creature.ambush.enabled) creature.HideIn(entry.view.burnables, cover, !remembered);
                    entry.creatures.Add((k, creature));
                    world.creatures.Add(creature);
                    group.Add(creature);
                }
                // Ambushers that hide among props like their disguise (rat pumpkins) lie in a patch of them.
                if (prefab && prefab.ambush.patch.Length > 0 && group.Count > 0)
                    group[0].LayOutPatch(centre, entry.view.transform, new System.Random((int)(Pick(plan.Coord, 90 + g) & 0x7fffffff)), taken);
                // Squad creatures (giant dung beetles) walk a route round their spot together.
                if (prefab && prefab.patrol.enabled && group.Count > 0) PatrolSquad.Form(group, centre, (int)(Pick(plan.Coord, 80 + g) & 0x7fffffff));
            }
        }

        /// <summary>
        /// Empty prop patches of the place (pumpkin patches on farms and in villages, WorldContent.patches): laid the same
        /// way every time the chunk loads, round its creature spots but apart from the creatures, so a patch alone gives
        /// nothing away.
        /// </summary>
        void LayPatches(Loaded entry)
        {
            var plan = entry.plan;
            var sockets = entry.view.creatureSockets;
            if (!content || string.IsNullOrEmpty(plan.Theme) || sockets.Length == 0) return;
            float half = Map.Rules.ChunkSize * .5f;
            var inside = new Bounds(entry.view.transform.position, new Vector3(half * 2 - .2f, 1000, half * 2 - .2f));
            foreach (var kind in content.patches)
            {
                if (kind.themes == null || System.Array.IndexOf(kind.themes, plan.Theme) < 0 || kind.props == null || kind.props.Length == 0) continue;
                var random = new System.Random((int)(Pick(plan.Coord, 110) & 0x7fffffff));
                // Kept apart from where the creatures appear, not from where they wander now: the patch must come out the
                // same every time the chunk loads (its broken and moved things are remembered by laying order).
                var taken = new List<Vector3>();
                foreach (var socket in sockets) if (socket) taken.Add(socket.position);
                int low = Mathf.Min(kind.patches.x, kind.patches.y), high = Mathf.Max(kind.patches.x, kind.patches.y);
                int patches = low + random.Next(high - low + 1);
                for (int i = 0; i < patches; i++)
                {
                    var socket = sockets[random.Next(sockets.Length)];
                    double a = random.NextDouble() * System.Math.PI * 2, r = 4 + random.NextDouble() * 5;
                    var probe = socket.position + new Vector3((float)System.Math.Cos(a), 0, (float)System.Math.Sin(a)) * (float)r;
                    // Kept inside the chunk: near its edge the navigation found would depend on whether the neighbour has loaded.
                    probe.x = Mathf.Clamp(probe.x, inside.min.x + 1, inside.max.x - 1);
                    probe.z = Mathf.Clamp(probe.z, inside.min.z + 1, inside.max.z - 1);
                    if (!NavMesh.SamplePosition(probe, out var hit, 3, NavMesh.AllAreas) || !inside.Contains(new Vector3(hit.position.x, inside.center.y, hit.position.z))) continue;
                    int lowP = Mathf.Min(kind.perPatch.x, kind.perPatch.y), highP = Mathf.Max(kind.perPatch.x, kind.perPatch.y);
                    PropPatch.Lay(kind.props, hit.position, kind.radius, kind.spacing, lowP + random.Next(highP - lowP + 1), entry.view.transform, random, taken, entry.patch, inside);
                }
            }
        }

        static readonly Collider[] spawnHits = new Collider[8];

        /// <summary>
        /// A spot for one of a group on the navigation round <paramref name="centre"/> where its body has room: no other
        /// of the group within a metre, nothing solid (a low bough, a rock) where it stands — else a body pushed out of
        /// another flies up and lands in a tree. Null when none is found.
        /// </summary>
        static Vector3? Roomy(Vector3 centre, List<Vector3> taken, float angle, float radius)
        {
            for (int k = 0; k < 14; k++)
            {
                float a = angle + k * .9f, r = radius + (k > 0 ? .5f + k * .2f : 0);
                var probe = centre + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r;
                if (!NavMesh.SamplePosition(probe, out var hit, 1.6f, NavMesh.AllAreas)) continue;
                var at = hit.position + Vector3.up * .15f;
                bool apart = true;
                foreach (var other in taken) if ((other - at).sqrMagnitude < 1) { apart = false; break; }
                if (!apart) continue;
                int n = Physics.OverlapCapsuleNonAlloc(at + Vector3.up * .45f, at + Vector3.up * 1.4f, .35f, spawnHits, ~(1 << 4), QueryTriggerInteraction.Ignore);
                bool clear = true;
                for (int i = 0; i < n; i++) if (!PropPhysics.Movable(spawnHits[i].attachedRigidbody)) { clear = false; break; }
                if (clear) return at;
            }
            return null;
        }

        void Unload(ChunkCoord coord, bool remember)
        {
            if (!loaded.TryGetValue(coord, out var entry)) return;
            loaded.Remove(coord);
            Version++;
            if (remember && world)
            {
                if (!memory.TryGetValue(coord, out var mem)) memory[coord] = mem = new Memory();
                foreach (var (index, loot) in entry.loot) if (!loot || loot.Taken) mem.takenLoot.Add(index);
                // Tar that caught fire is as good as burnt out.
                foreach (var (index, tar) in entry.tar) if (!tar || tar.Phase != TarPhase.Tar) mem.tarGone.Add(index);
                if (entry.chest && entry.chest.Opened) mem.chestOpened = true;
                if (entry.sunken && entry.sunken.Opened) mem.sunkenOpened = true;
                if (entry.chest && entry.chest.TryGetComponent<ChestMimic>(out var mimic)) mem.mimic = mimic.Capture();
                if (entry.brawl) mem.brawl = entry.brawl.Capture();
                if (entry.oddity) mem.oddity = entry.oddity.Capture();
                if (entry.pit) mem.pit = entry.pit.Capture();
                foreach (var (index, creature) in entry.creatures)
                    mem.creatures[index] = creature && creature.gameObject.activeSelf && creature.Alive
                        ? (true, creature.Health, creature.transform.position)
                        : (false, 0, Vector3.zero);
                for (int i = 0; i < entry.view.obstacles.Length; i++)
                    if (entry.view.obstacles[i] && entry.view.obstacles[i].Resolved) mem.resolved.Add(i);
                for (int i = 0; i < entry.view.props.Length; i++)
                {
                    // A dormant prop nobody touched is where it was made: nothing to remember.
                    var p = entry.view.props[i];
                    if (p && p.TryGetComponent(out Breakable breakable) && breakable.Broken) { mem.broken.Add(i); continue; }
                    if (p && (!p.dormant || p.Stirred)) mem.props[i] = (p.transform.position, p.transform.rotation);
                }
                for (int i = 0; i < entry.view.breakables.Length; i++)
                    if (entry.view.breakables[i] && entry.view.breakables[i].Broken) mem.brokenFixed.Add(i);
                for (int i = 0; i < entry.view.burnables.Length; i++)
                    if (fire && fire.Touched(entry.view.burnables[i])) mem.burnt.Add(i);
                // A tree that came alive walks on as an ally; its chunk keeps the empty place.
                for (int i = 0; i < entry.view.trees.Length; i++)
                    if (entry.view.trees[i] && !entry.view.trees[i].gameObject.activeSelf) mem.awakened.Add(i);
                for (int i = 0; i < entry.patch.Count; i++)
                {
                    var thing = entry.patch[i];
                    if (!thing) continue;
                    if (thing.TryGetComponent(out Breakable gone) && gone.Broken) mem.patchBroken.Add(i);
                    else if (thing.TryGetComponent(out PhysicsProp moved) && moved.Stirred) mem.patchMoved[i] = (thing.transform.position, thing.transform.rotation);
                }
                HideLoose(coord, mem);
            }
            if (fire)
            {
                foreach (var b in entry.view.burnables) fire.Leave(b);
                foreach (var o in entry.view.obstacles) fire.LeaveThorns(o);
            }
            if (world)
            {
                foreach (var (_, loot) in entry.loot) world.finds.Remove(loot);
                foreach (var (_, creature) in entry.creatures) world.creatures.Remove(creature);
                if (entry.brawl) foreach (var beast in entry.brawl.Beasts) world.creatures.Remove(beast);
                foreach (var o in entry.view.obstacles) world.obstacles.Remove(o);
                foreach (var p in entry.view.props) world.props.Remove(p);
            }
            foreach (var side in Sides.All) Unjoin(coord, side);
            Quiet(entry.view);
            entry.nav.Remove();
            foreach (var mesh in entry.meshes) Destroy(mesh);
            Destroy(entry.view.gameObject);
        }

        /// <summary>Trophies and other loose things lying in an unloading chunk wait, hidden, for it to come back.</summary>
        void HideLoose(ChunkCoord coord, Memory mem)
        {
            if (!world.spawnedObjects) return;
            float half = Size / 2;
            foreach (Transform child in world.spawnedObjects)
            {
                if (!child.gameObject.activeSelf || child.GetComponent<VfxBurst>()) continue;
                // Allies (awakened trees) go with the player, even while under the ground: never left behind in a chunk.
                if (child.GetComponent<ICombatant>() is ICombatant fighter && fighter.Faction == Faction.Player) continue;
                var p = child.position;
                if (Mathf.Abs(p.x - Origin.x - coord.X * Size) > half || Mathf.Abs(p.z - Origin.z - coord.Y * Size) > half) continue;
                child.gameObject.SetActive(false);
                mem.loose.Add(child.gameObject);
            }
        }

        // ---------- navigation between chunks ----------

        void Join(ChunkCoord coord, Side side)
        {
            // One owner per edge: the chunk to the south or west.
            if (side == Side.South || side == Side.West) { Join(coord.Step(side), side.Opposite()); return; }
            var key = (coord, side);
            if (links.ContainsKey(key)) return;
            var a = loaded[coord].plan;
            var b = loaded[coord.Step(side)].plan;
            var list = new List<NavMeshLinkInstance>();
            Vector3 normal = side == Side.North ? Vector3.forward : Vector3.right;
            for (int segment = 0; segment < 3; segment++)
            {
                int ra = a.Port(side, segment), rb = b.Port(side.Opposite(), 2 - segment);
                if (ra < 0 || rb < 0) continue;
                if (a.Gate(side, segment) != Need.Walk || b.Gate(side.Opposite(), 2 - segment) != Need.Walk) continue;
                int level = a.AbsoluteLevel(ra);
                if (level != b.AbsoluteLevel(rb)) continue;
                var mid = SegmentMiddle(a.Coord, side, segment) + Vector3.up * Origin.y;
                var data = new NavMeshLinkData
                {
                    startPosition = mid - normal * .9f + Vector3.up * LinkHeight(loaded[coord], side, segment, level),
                    endPosition = mid + normal * .9f + Vector3.up * LinkHeight(loaded[coord.Step(side)], side.Opposite(), 2 - segment, level),
                    width = Size / 3 * .8f,
                    bidirectional = true,
                    costModifier = -1,
                    area = 0,
                    agentTypeID = 0,
                };
                list.Add(NavMesh.AddLink(data));
            }
            links[key] = list;
        }

        void Unjoin(ChunkCoord coord, Side side)
        {
            var key = side == Side.South || side == Side.West ? (coord.Step(side), side.Opposite()) : (coord, side);
            if (!links.TryGetValue(key, out var list)) return;
            foreach (var link in list) NavMesh.RemoveLink(link);
            links.Remove(key);
        }

        float Height(int level) => level >= 0 ? level * Map.Rules.PlateauHeight : -Map.Rules.CanyonDepth;

        /// <summary>
        /// Where a link lands on one side of an edge: on the ground the chunk's prefab measured there (landmarks meet
        /// their neighbours wherever their hill or crater has it; every edge rolls a little); the region's level for
        /// prefabs built before edge heights.
        /// </summary>
        float LinkHeight(Loaded chunk, Side side, int segment, int level)
        {
            var plan = chunk.plan;
            var heights = chunk.view ? chunk.view.edgeHeights : null;
            if (heights == null || heights.Length != 12) return Height(level);
            int canonical = ((int)side - plan.Rotation) & 3;
            return plan.BaseLevel * Map.Rules.PlateauHeight + heights[canonical * 3 + segment];
        }

        /// <summary>World position (height 0) of the middle of an edge segment; segments run clockwise.</summary>
        Vector3 SegmentMiddle(ChunkCoord c, Side side, int segment)
        {
            float h = Size / 2, x = c.X * Size + Origin.x, z = c.Y * Size + Origin.z;
            Vector3 from, to;
            switch (side)
            {
                case Side.North: from = new Vector3(x - h, 0, z + h); to = new Vector3(x + h, 0, z + h); break;
                case Side.East: from = new Vector3(x + h, 0, z + h); to = new Vector3(x + h, 0, z - h); break;
                case Side.South: from = new Vector3(x + h, 0, z - h); to = new Vector3(x - h, 0, z - h); break;
                default: from = new Vector3(x - h, 0, z - h); to = new Vector3(x - h, 0, z + h); break;
            }
            return Vector3.Lerp(from, to, (segment + .5f) / 3f);
        }

        // ---------- ground textures ----------

        /// <summary>
        /// Gives a placed ground mesh world-space UVs (4 m texture tiles), projected per triangle on its dominant axis,
        /// so ground textures run on across chunks whatever their rotation. Returns the copy to destroy on unload.
        /// </summary>
        static Mesh WorldSpaceUv(MeshFilter filter)
        {
            var source = filter.sharedMesh;
            if (!source) return null;
            var mesh = Instantiate(source);
            var vertices = mesh.vertices;
            var uv = new Vector2[vertices.Length];
            var toWorld = filter.transform.localToWorldMatrix;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                var tris = mesh.GetTriangles(sub);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    Vector3 a = toWorld.MultiplyPoint3x4(vertices[tris[t]]), b = toWorld.MultiplyPoint3x4(vertices[tris[t + 1]]), c = toWorld.MultiplyPoint3x4(vertices[tris[t + 2]]);
                    var n = Vector3.Cross(b - a, c - a);
                    n = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
                    for (int k = 0; k < 3; k++)
                    {
                        var p = toWorld.MultiplyPoint3x4(vertices[tris[t + k]]);
                        uv[tris[t + k]] = (n.y >= n.x && n.y >= n.z ? new Vector2(p.x, p.z) : n.x >= n.z ? new Vector2(p.z, p.y) : new Vector2(p.x, p.y)) / 4f;
                    }
                }
            }
            mesh.uv = uv;
            filter.sharedMesh = mesh;
            return mesh;
        }
    }
}
