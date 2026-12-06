using System.Collections;
using System.Collections.Generic;
using Hakaton.Dungeons.Unity;
using Hakaton.Expeditions;
using Hakaton.Expeditions.Cards;
using Hakaton.OldApiary;
using UnityEngine;
using UnityEngine.AI;

namespace Hakaton.WorldAssembly.Unity
{
    /// <summary>
    /// The endless world's dungeons: each entrance's dungeon is built deep under it the first time the player goes in
    /// (same scene, no loading), kept as the player left it for the rest of the outing, and thrown away when the outing
    /// ends. While the player is underground the air holds the <see cref="WorldAtmosphere.Burrow"/> mood.
    /// <para>
    /// While the story sends the player to the anthill (until Delmon's apron is home, <see cref="DungeonProgress.KeepsakeHome"/>,
    /// saved with the game) every anthill is laid small and easy: one level, no Queen. After it every anthill is deep, with
    /// the Queen at the bottom (Kayosac, 2026-12-06). A dungeon is sized when it is first laid, so one already laid this
    /// outing stays as it is.
    /// </para>
    /// <para>
    /// The way between is walked, not jumped: the surface mound and the dungeon's entrance chamber each have the same
    /// short dead-end passage (<see cref="DungeonBuilder.BuildPassage"/>). Walking into one, the screen darkens with
    /// every step; at the dark end the player is moved into the other passage at the same depth, turned to its mouth,
    /// and the screen lightens as they keep walking out. As if the two passages were one tunnel.
    /// </para>
    /// </summary>
    [RequireComponent(typeof(WorldStreamer))]
    public sealed class DungeonSite : MonoBehaviour
    {
        [Tooltip("How far below the entrance the dungeon is laid, m (deeper than any ground the world has).")]
        [Min(20)] public float depth = 90f;
        [Tooltip("Into a passage: the screen starts darkening this far from the mouth, m.")]
        [Min(0)] public float darkFrom = 1.2f;
        [Tooltip("...and is black this far in: here the player crosses to the other passage.")]
        [Min(1)] public float darkAt = 6.3f;
        [Min(0)] public float fadeOut = .3f, fadeIn = .45f;

        WorldStreamer streamer;
        WorldAtmosphere atmosphere;
        readonly Dictionary<ChunkCoord, DungeonBuilder> built = new Dictionary<ChunkCoord, DungeonBuilder>();
        DungeonBuilder current;
        DungeonEntrance currentEntrance;
        ChunkCoord currentCoord;
        /// <summary>The surface passage's frame, kept: the mound's chunk may unload while the player is below.</summary>
        Pose surfacePassage;
        bool moving;
        /// <summary>After a crossing the player stands near the dark end: no crossing back until they step towards the mouth.</summary>
        bool armed = true;
        float darkness;
        /// <summary>What the screen fades to: black into the surface passage, daylight into the dungeon's (towards the
        /// surface). After a crossing the colour of the way the player came stays until they are out of the passage.</summary>
        Color tint = Color.black;
        bool carried;

        public bool Underground => current;
        public DungeonBuilder Current => current;
        public bool CanEnter => !moving && !current && World && World.Running;
        /// <summary>How dark the passage the player is in has made the screen (0 outside any).</summary>
        public float Darkness => darkness;
        ExpeditionWorld World => streamer ? streamer.World : null;
        public Vector3 PlayerPosition => streamer && streamer.player ? streamer.player.position : Vector3.one * 1e6f;

        void Awake()
        {
            streamer = GetComponent<WorldStreamer>();
            atmosphere = GetComponent<WorldAtmosphere>();
            bearing = Bearing;
        }

        // ---------- the ant compass ----------

        [Tooltip("The ant compass smells anthills this many chunks round the player. Ring 0 has none (232 m round the " +
                 "start), so from the start it has to reach well into ring 1; with nothing in reach the ant wanders round the dial.")]
        [Min(1)] public int compassReach = 24;
        System.Func<Vector3, CompassTarget> bearing;
        ChunkCoord compassFrom;
        bool compassKnown, compassFound;
        ChunkCoord compassCoord;
        Vector3 compassCentre;
        object compassMap;

        void OnEnable() { if (bearing != null) CompassBearings.Source = bearing; }

        void OnDisable() { if (CompassBearings.Source == bearing) CompassBearings.Source = null; }

        /// <summary>
        /// What the ant compass is drawn to from <paramref name="from"/>: below, the nearest stash with its chest still
        /// shut, or the way up when none is left; above, the nearest anthill's mouth (or its chunk while it is not loaded).
        /// </summary>
        public CompassTarget Bearing(Vector3 from)
        {
            if (current)
            {
                string stash = current.kit && current.kit.stashChest ? current.kit.stashChest.name : null;
                TreasureChest best = null;
                float bestDistance = float.MaxValue;
                if (stash != null)
                    foreach (var chest in Chests)
                    {
                        if (!chest || chest.Opened || chest.name != stash) continue;
                        float d = (chest.transform.position - from).sqrMagnitude;
                        if (d < bestDistance) { bestDistance = d; best = chest; }
                    }
                if (best) return new CompassTarget(CompassTargetKind.Stash, best.transform.position);
                return current.Passage ? new CompassTarget(CompassTargetKind.WayOut, current.Passage.position) : default;
            }
            if (!streamer || !streamer.Active || streamer.Map == null) return default;
            var here = streamer.CoordAt(from);
            // A new outing has a new world: look again.
            if (!compassKnown || !here.Equals(compassFrom) || !ReferenceEquals(compassMap, streamer.Map))
            {
                compassMap = streamer.Map;
                compassFound = streamer.NearestDungeonChunk(from, compassReach, out compassCoord, out compassCentre);
                compassFrom = here;
                compassKnown = true;
            }
            if (!compassFound) return default;
            foreach (var e in DungeonEntrance.All)
                if (e && e.coord.Equals(compassCoord) && e.passage) return new CompassTarget(CompassTargetKind.Entrance, e.passage.position);
            return new CompassTarget(CompassTargetKind.Entrance, compassCentre);
        }

        void Update()
        {
            NotePrize();
            WatchAshes();
            var world = World;
            // Underground the trophy cards include the dungeon's own (Вербовка, Эхолот).
            if (world && world.trophies) world.trophies.Underground = current;
            if (!world || !world.Running || moving) return;
            var p = PlayerPosition;
            float dark = 0;
            if (current)
            {
                if (!current.Exit) WayUpByPrize();
                if (current.Passage && Along(current.Passage, p, out float s)) dark = Walk(s, null);
                else if (current.Exit) dark = Climb(p);
            }
            else
            {
                foreach (var e in DungeonEntrance.All)
                    if (e && e.passage && Along(e.passage, p, out float s)) { dark = Walk(s, e); break; }
            }
            Darken(dark);
        }

        /// <summary>How deep into a passage <paramref name="p"/> is, if it is inside one at all.</summary>
        static bool Along(Transform passage, Vector3 p, out float s)
        {
            var local = passage.InverseTransformPoint(p);
            s = local.z;
            return Mathf.Abs(local.x) < 2.3f && local.y > -1f && local.y < 3.5f && s > -1f && s < DungeonBuilder.PassageDepth + .5f;
        }

        float Walk(float s, DungeonEntrance from)
        {
            if (s < darkAt - .5f) armed = true;
            if (s < darkFrom - .2f) carried = false;
            if (!carried) tint = from ? Color.black : Daylight;
            float dark = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(darkFrom, darkAt, s));
            if (armed && s >= darkAt)
            {
                armed = false;
                carried = true;
                if (from) Down(from); else Up();
                return 1;
            }
            return dark;
        }

        // ---------- the way up after the boss ----------

        [Tooltip("Under the exit shaft: the screen starts going to daylight this far from its middle, m...")]
        [Min(.5f)] public float exitFrom = 2.8f;
        [Tooltip("...and the player goes up this close to it.")]
        [Min(.1f)] public float exitAt = .7f;

        /// <summary>
        /// The queen's chamber has a shaft to the surface under its light slot: dark while she lives, daylight down it
        /// once she is dead. Stepping under it the screen goes to daylight; in its middle the player is up, in the
        /// hill's passage, walking out of it.
        /// </summary>
        float Climb(Vector3 p)
        {
            var exit = current.Exit;
            if (!current.ExitOpen)
            {
                if (!QueenAlive())
                {
                    current.OpenExit();
                    Cleared(ExitOpenLine);
                }
                return 0;
            }
            var d = p - exit.position;
            if (Mathf.Abs(d.y) > 3) return 0;
            float r = new Vector2(d.x, d.z).magnitude;
            if (r > exitFrom) { armed = true; carried = false; return 0; }
            if (!carried) tint = Daylight;
            if (armed && r <= exitAt)
            {
                armed = false;
                carried = true;
                Up(true);
                return 1;
            }
            return Mathf.SmoothStep(0, 1, Mathf.InverseLerp(exitFrom, exitAt, r));
        }

        /// <summary>Said once the Queen is dead and daylight comes down through the arch behind her bed (translated by game.csv).</summary>
        public const string ExitOpenLine = "Муравейник пройден! Матка мертва, за её ложем пробился дневной свет: там выход.";

        /// <summary>Said in the small anthill once its prize is taken (the apron, if the chest gave it) and daylight comes down by it.</summary>
        public const string PrizeExitLine = "Муравейник пройден! Рядом пробился дневной свет: там выход наверх.";

        /// <summary>
        /// The anthill is done (Kayosac, 2026-12-06: «после прохождения муравейника нужно давать игроку понять что он его
        /// прошел»): a line no passing notice replaces, the title sting, a jolt.
        /// </summary>
        void Cleared(string line)
        {
            var world = World;
            if (!world) return;
            world.AnnounceHeld(line, 7);
            world.Play(world.cues ? world.cues.locationTitle : null);
            if (world.feel) world.feel.AddTrauma(.18f);
        }

        // ---------- the way up from the small anthill ----------

        [Tooltip("The small anthill's way up opens this far from its prize chest, beside or behind it (out of the spill), m.")]
        [Min(2)] public float prizeExitDistance = 3.2f;

        /// <summary>
        /// The small anthill (no Queen, no way up of its own) gets the same way up as hers once its prize is taken: the
        /// chest has poured everything and the apron it gave, if any, is in the bag (Kayosac, 2026-12-06: «добавь такой
        /// же выход быстрый наверх как после победы над маткой»). Daylight comes down a few steps from the chest.
        /// </summary>
        void WayUpByPrize()
        {
            TreasureChest prize = null;
            foreach (var chest in prizes)
                if (chest && chest.transform.IsChildOf(current.transform)) { prize = chest; break; }
            if (!prize || !prize.PaidOut) return;
            var apron = prize.KeepsakeDrop;
            if (apron && !apron.Taken) return;
            var at = WayUpSpot(prize.transform, PlayerPosition);
            var facing = prize.transform.position - at;
            facing.y = 0;
            current.LayExitAt(at, facing.sqrMagnitude > .01f ? Quaternion.LookRotation(facing) : prize.transform.rotation,
                current.Plan.Goal != null ? current.Plan.Goal.Index : -1);
            current.OpenExit();
            Cleared(PrizeExitLine);
        }

        /// <summary>
        /// Walkable floor <see cref="prizeExitDistance"/> from the chest with room for the player, best beside it (finds
        /// spill out of its front, the player stands at the front or back) and not where the player stands now, so the
        /// light does not carry them up before they mean to go; reachable from the chest.
        /// </summary>
        Vector3 WayUpSpot(Transform chest, Vector3 player)
        {
            var front = chest.position - chest.forward * 1.2f;
            if (NavMesh.SamplePosition(front, out var frontHit, 1.5f, NavMesh.AllAreas)) front = frontHit.position;
            var path = new NavMeshPath();
            Vector3 best = default;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < 16; i++)
            {
                var dir = Quaternion.Euler(0, i * 22.5f, 0) * chest.forward;
                dir.y = 0;
                dir.Normalize();
                foreach (float reach in new[] { prizeExitDistance, prizeExitDistance * .8f, prizeExitDistance * 1.25f })
                {
                    if (!NavMesh.SamplePosition(chest.position + dir * reach, out var hit, .7f, NavMesh.AllAreas)) continue;
                    if (Mathf.Abs(hit.position.y - chest.position.y) > 1.2f) continue;
                    var p = hit.position;
                    if (Physics.CheckCapsule(p + Vector3.up * .5f, p + Vector3.up * 1.6f, .38f, ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                    if (!NavMesh.CalculatePath(front, p, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                    float away = Vector3.Distance(p, chest.position);
                    float score = -Mathf.Abs(Vector3.Dot(dir, chest.forward)) * 2 - Mathf.Abs(away - prizeExitDistance)
                                  + Mathf.Min(Vector3.Distance(Flat(p), Flat(player)), exitFrom + 1);
                    if (score > bestScore) { bestScore = score; best = p; }
                    break;
                }
            }
            if (bestScore > float.NegativeInfinity) return best;
            var fallback = chest.position + chest.right * prizeExitDistance;
            return NavMesh.SamplePosition(fallback, out var near, 2, NavMesh.AllAreas) ? near.position : chest.position;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

        bool QueenAlive()
        {
            foreach (var c in Creatures) if (c && c.name == "AntQueen" && c.Alive) return true;
            return false;
        }

        void Darken(float dark)
        {
            var fade = World ? World.fade : null;
            if (!fade) return;
            if (dark <= 0 && darkness <= 0) return;
            darkness = dark;
            fade.Set(dark, tint);
        }

        Color Daylight
        {
            get
            {
                var kit = streamer && streamer.content ? streamer.content.anthillKit : null;
                return Color.Lerp(kit ? kit.surfaceLight : new Color(1f, .95f, .82f), Color.white, .35f);
            }
        }

        // ---------- crossing ----------

        void Down(DungeonEntrance entrance)
        {
            var dungeon = Prepare(entrance);
            if (!dungeon || !dungeon.Passage) return;
            current = dungeon;
            currentEntrance = entrance;
            currentCoord = entrance.coord;
            surfacePassage = new Pose(entrance.passage.position, entrance.passage.rotation);
            dungeon.gameObject.SetActive(true);
            Physics.SyncTransforms();
            Wake(dungeon, true);
            Air(dungeon.kit, true);
            Cross(entrance.passage, dungeon.Passage.position, dungeon.Passage.rotation);
        }

        void Up(bool byShaft = false)
        {
            var dungeon = current;
            current = null;
            Air(dungeon.kit, false);
            // The mound's chunk may have gone while the player was below: have it (and the ground round it) back first.
            var frame = Surface();
            if (!frame)
            {
                streamer.StreamNow(surfacePassage.position, 9);
                Physics.SyncTransforms();
                frame = Surface();
            }
            var to = frame ? new Pose(frame.position, frame.rotation) : surfacePassage;
            if (byShaft) Arrive(to);
            else Cross(dungeon.Passage, to.position, to.rotation);
            Wake(dungeon, false);
            dungeon.gameObject.SetActive(false);
            currentEntrance = null;
        }

        Transform Surface()
        {
            if (currentEntrance && currentEntrance.passage) return currentEntrance.passage;
            foreach (var e in DungeonEntrance.All)
                if (e && e.coord.Equals(currentCoord) && e.passage) { currentEntrance = e; return e.passage; }
            return null;
        }

        /// <summary>
        /// Moves the player from one passage to the other as if the two were one tunnel joined at their dark ends:
        /// the same depth in (a step short of the crossing), the same offset from the middle seen from the mouth's
        /// side, and turned half round, so walking on leads out of the other passage's mouth.
        /// </summary>
        void Cross(Transform from, Vector3 toPosition, Quaternion toRotation)
        {
            var world = World;
            var body = world.motor.transform;
            var local = from.InverseTransformPoint(body.position);
            // Kept near the middle: the two passages are not equally wide.
            var target = toPosition + toRotation * new Vector3(Mathf.Clamp(-local.x, -.8f, .8f), local.y, darkAt - .25f);
            float yaw = body.eulerAngles.y - from.eulerAngles.y + 180 + toRotation.eulerAngles.y;
            float pitch = Camera.main ? Camera.main.transform.eulerAngles.x : 0;
            world.thrower.Cancel();
            world.motor.Teleport(target + Vector3.up * .05f, Quaternion.Euler(pitch, yaw, 0));
            Physics.SyncTransforms();
        }

        /// <summary>Up the shaft: in the middle of the hill's passage, as deep as a crossing leaves one, facing its mouth.</summary>
        /// <summary>
        /// Up the shaft after the Queen: the player stands outside this anthill's mouth, a few steps out, facing away from
        /// the hill (Kayosac, 2026-12-06: «после выхода нужно чтобы игрок появлялся у входа в муравейник»).
        /// </summary>
        void Arrive(Pose passage)
        {
            var world = World;
            var target = passage.position + passage.rotation * new Vector3(0, 0, -2.5f);
            if (Physics.Raycast(target + Vector3.up * 4, Vector3.down, out var ground, 10, ~(1 << 2), QueryTriggerInteraction.Ignore)) target = ground.point;
            float yaw = passage.rotation.eulerAngles.y + 180;
            world.thrower.Cancel();
            world.motor.Teleport(target + Vector3.up * .05f, Quaternion.Euler(0, yaw, 0));
            Physics.SyncTransforms();
        }

        /// <summary>A dungeon laid now is the deep one (levels, the Queen) once the story's anthill is done: the apron is home.</summary>
        public static bool Deep => DungeonProgress.KeepsakeHome;

        /// <summary>The prize chests of the dungeons laid this outing: the first one opened is noted for good.</summary>
        readonly List<TreasureChest> prizes = new List<TreasureChest>();

        void NotePrize()
        {
            if (DungeonProgress.AnthillPrizeOpened || prizes.Count == 0) return;
            foreach (var prize in prizes)
                if (prize && prize.Opened) { DungeonProgress.NoteAnthillPrizeOpened(); return; }
        }

        DungeonBuilder Prepare(DungeonEntrance entrance)
        {
            if (built.TryGetValue(entrance.coord, out var b) && b) return b;
            var kit = streamer.content ? streamer.content.anthillKit : null;
            if (!kit) return null;
            var go = new GameObject($"Dungeon {entrance.coord}");
            go.transform.SetParent(transform, false);
            // Under the mound, turned with it so the way in lies beneath the way down.
            go.transform.SetPositionAndRotation(entrance.transform.position + Vector3.down * depth, Quaternion.Euler(0, entrance.transform.eulerAngles.y, 0));
            b = go.AddComponent<DungeonBuilder>();
            b.kit = kit;
            go.AddComponent<DungeonCulling>().viewer = Camera.main ? Camera.main.transform : null;
            b.Build(entrance.seed, Deep);
            Populate(b, entrance.seed);
            DungeonHazards.Lay(b, World, entrance.seed);
            Kindle(b);
            Shatterable(b);
            Barrels(b, new System.Random(entrance.seed ^ 0x6a09e667));
            built[entrance.coord] = b;
            return b;
        }

        // ---------- what burns ----------

        /// <summary>
        /// What of the anthill's props burns, and for how long, s (by prefab, as the surface has it in
        /// ChunkPrefabBuilder.BurnRules): wood, roots, leaves, cloth, sacks and crates. Like everything that burns, they
        /// burn away (<see cref="BurnableField"/>). Earth, stone, fungi (alive, wet), eggs, resin, seeds, nut bowls, pots,
        /// lanterns, chains, the Queen's bed and the compost do not burn and do not change under fire. Nor does the root
        /// arch behind the Queen (AN13_RootButtress): it is the way up after her (the Exit marker and its daylight shaft).
        /// Nothing else wooden is on the way through: ramps are earth, and a burnt timber or barricade only opens room.
        /// </summary>
        static readonly (string id, float seconds)[] AnthillKindling =
        {
            ("AN11_RootPillar", 6f), ("AN12_WallRoot", 4f),
            ("AN14_TimberProp", 5f), ("AN16_DeckBracket", 4f), ("AN17_RopeRailing", 2.5f), ("AN18_Barricade", 4f), ("AN19_Handcart", 4.5f),
            ("AN23_LeafBundle", 1.5f), ("AN26_Parcel", 2f), ("AN32_LeafNest", 2f), ("AN34_BurgundyCloth", 1.5f),
            ("FA_PR11_SackSmall", 2.2f), ("FA_PR12_SackLarge", 2.8f), ("FA_PR13_CrateClosed", 3.4f), ("FA_PR14_CrateOpen", 3.4f),
            ("FA_D10_LeavesSparse", 1f), ("FA_D11_LeavesPile", 1.2f),
        };

        /// <summary>
        /// The anthill's props were never burnables (Kayosac, 2026-12-06: «какого хуя ветки в муравейнике не горят?»):
        /// each wooden, rooty, leafy thing of a dungeon just laid becomes one and joins the world's fire, as a chunk's do.
        /// </summary>
        void Kindle(DungeonBuilder dungeon)
        {
            if (!streamer || !streamer.fire) return;
            var list = new List<Burnable>();
            var stack = new Stack<Transform>();
            stack.Push(dungeon.transform);
            while (stack.Count > 0)
            {
                var t = stack.Pop();
                float seconds = 0;
                foreach (var k in AnthillKindling) if (t.name.StartsWith(k.id)) { seconds = k.seconds; break; }
                if (seconds > 0 && !t.GetComponentInParent<TreasureChest>() && !t.GetComponentInParent<WorldObstacle>())
                {
                    if (!t.TryGetComponent(out Burnable b)) b = t.gameObject.AddComponent<Burnable>();
                    b.seconds = seconds;
                    b.style = BurnStyle.Ash;
                    list.Add(b);
                    continue;
                }
                for (int i = 0; i < t.childCount; i++) stack.Push(t.GetChild(i));
            }
            foreach (var b in list) streamer.fire.Join(b);
            kindling[dungeon] = list;
        }

        readonly Dictionary<DungeonBuilder, List<Burnable>> kindling = new Dictionary<DungeonBuilder, List<Burnable>>();
        readonly Dictionary<Burnable, Collider[]> kindlingBodies = new Dictionary<Burnable, Collider[]>();
        DungeonBuilder ashesOf;
        int ashes;
        float nextAshes;

        /// <summary>
        /// A prop burnt to ash (its colliders off, BurnableField.Finish) is out of the enemies' way too: when the count
        /// of the current dungeon's burnt props changes (one more burnt, or all put back for a new outing), its
        /// navigation is built again from what stands now (<see cref="DungeonBuilder.RefreshNavigation"/>).
        /// </summary>
        void WatchAshes()
        {
            if (!current || Time.time < nextAshes) return;
            nextAshes = Time.time + .25f;
            if (!kindling.TryGetValue(current, out var list)) return;
            int gone = 0;
            foreach (var b in list)
            {
                if (!b) continue;
                if (!kindlingBodies.TryGetValue(b, out var bodies)) kindlingBodies[b] = bodies = b.GetComponentsInChildren<Collider>();
                bool stands = false;
                foreach (var c in bodies)
                    if (c && c.enabled && !c.isTrigger && c.gameObject.activeInHierarchy) { stands = true; break; }
                if (!stands && bodies.Length > 0) gone++;
            }
            // A broken prop (a mushroom, a crate, a pot) is out of the way just the same.
            if (shattering.TryGetValue(current, out var breakables))
                foreach (var b in breakables) if (b && b.Broken) gone++;
            if (ashesOf != current) { ashesOf = current; ashes = gone; return; }
            if (gone == ashes) return;
            ashes = gone;
            current.RefreshNavigation();
        }

        // ---------- what breaks ----------

        readonly Dictionary<DungeonBuilder, List<Breakable>> shattering = new Dictionary<DungeonBuilder, List<Breakable>>();

        /// <summary>
        /// The anthill's props that break like the surface's pumpkins, pots and crates (Kayosac, 2026-12-06: «хотя бы грибы
        /// нужно иметь возможность разбивать»): <see cref="DungeonKit.breakables"/> by prop name. They stand fixed, so
        /// the blows come as to a fence (<see cref="PropPhysics.HitFixed"/>): a kick, a striking card, a blast, a charging
        /// ant. A broken one frees the enemies' way like one burnt (<see cref="WatchAshes"/>); a glow whose part broke goes
        /// out with it.
        /// </summary>
        void Shatterable(DungeonBuilder dungeon)
        {
            var kit = dungeon.kit;
            var list = new List<Breakable>();
            shattering[dungeon] = list;
            var creatures = dungeon.transform.Find(CreaturesName);
            if (kit.breakables == null || kit.breakables.Count == 0) return;
            var stack = new Stack<Transform>();
            stack.Push(dungeon.transform);
            while (stack.Count > 0)
            {
                var t = stack.Pop();
                int match = -1;
                for (int i = 0; i < kit.breakables.Count; i++)
                    if (!string.IsNullOrEmpty(kit.breakables[i].prop) && kit.breakables[i].kind is BreakableKind && t.name.StartsWith(kit.breakables[i].prop)) { match = i; break; }
                if (match < 0 || t.GetComponentInParent<TreasureChest>() || t.GetComponentInParent<WorldObstacle>() || t.GetComponentInParent<RubblePlug>())
                {
                    if (match < 0) for (int i = 0; i < t.childCount; i++) stack.Push(t.GetChild(i));
                    continue;
                }
                var rule = kit.breakables[match];
                var target = string.IsNullOrEmpty(rule.part) ? t : Part(t, rule.part);
                if (!target || !target.GetComponentInChildren<Collider>()) continue;
                if (!target.TryGetComponent(out Breakable breakable)) breakable = target.gameObject.AddComponent<Breakable>();
                breakable.kind = (BreakableKind)rule.kind;
                list.Add(breakable);
                // A larva out of an egg joins the dungeon's creatures (put away and woken with them) and, like them,
                // walks through the small props.
                if (breakable.kind.release && creatures)
                {
                    breakable.releaseInto = creatures;
                    breakable.Released += c => { Settle(c); Trample(dungeon, c.transform); };
                }
                if (target != t)
                    foreach (var glow in t.GetComponentsInChildren<Light>(true))
                        if (!glow.transform.IsChildOf(target)) target.gameObject.AddComponent<DimWhenBroken>().Watch(breakable, glow);
            }
        }

        static Transform Part(Transform prop, string name)
        {
            foreach (var t in prop.GetComponentsInChildren<Transform>(true)) if (t != prop && t.name.StartsWith(name)) return t;
            return null;
        }

        /// <summary>The wall fungi's glow, on the prop beside its fungi: it goes out when they are broken off.</summary>
        sealed class DimWhenBroken : MonoBehaviour
        {
            Breakable part;
            Light glow;

            public void Watch(Breakable breakable, Light light) { part = breakable; glow = light; }

            void OnDisable() { if (part && part.Broken && glow) glow.gameObject.SetActive(false); }
        }

        // ---------- powder barrels ----------

        /// <summary>
        /// Powder barrels (<see cref="DungeonKit.powderBarrel"/>, Kayosac, 2026-12-06: «раскиданные тнт бочки… помогут
        /// подрывать завалы и будут добавлять риска… осмысленно», then «не у каждого завала, время от времени»), now and
        /// then, each where it has a use and a risk:
        /// <list type="bullet">
        /// <item>by a rubble plug (one in three), a step aside from the stash's mouth: its blast takes the plug
        /// (<see cref="RubblePlug"/>), and whoever set it off from too near;</item>
        /// <item>by the machine-gun nest (one in two): the crew behind its cover can be blown out, but its own bullets set it
        /// off too (<see cref="PowderBarrel.Shot"/>), so hiding behind it is no cover;</item>
        /// <item>beside the Queen (each side one in three): a blast for her, or for the player fighting there.</item>
        /// </list>
        /// Never in the entrance chamber, within 3.5 m of a chest or of the ways in and out, nor on top of anything. Fire sets
        /// them off as the card's do (Fire, lightning, a burning creature close by, another barrel), and so do a combat card
        /// thrown into one and the machine-gun crew's bullets; kicked or pushed, they roll.
        /// </summary>
        const float BarrelByPlug = .33f, BarrelByNest = .5f, BarrelByQueen = .33f;

        void Barrels(DungeonBuilder dungeon, System.Random random)
        {
            var kit = dungeon.kit;
            var world = World;
            var root = dungeon.transform.Find(CreaturesName);
            if (!kit.powderBarrel || !kit.powderBarrel.GetComponent<PowderBarrel>() || !world || !root) return;
            Physics.SyncTransforms();
            var keepAway = new List<Vector3>();
            foreach (var chest in root.GetComponentsInChildren<TreasureChest>(true)) keepAway.Add(chest.transform.position);
            if (dungeon.Exit) keepAway.Add(dungeon.Exit.position);
            if (dungeon.Passage) keepAway.Add(dungeon.Passage.position);
            var placed = new List<Vector3>();
            const float S = Hakaton.Dungeons.DungeonPlan.CellSize;

            bool InEntrance(Vector3 p)
            {
                var local = dungeon.Built.InverseTransformPoint(p);
                var cell = new Hakaton.Dungeons.Cell(Mathf.RoundToInt(local.x / S), Mathf.RoundToInt(local.z / S));
                return !dungeon.Plan.Cells.TryGetValue(cell, out var info)
                       || info.Kind == Hakaton.Dungeons.CellKind.Room && info.Room == dungeon.Plan.Entrance.Index;
            }

            bool Free(Vector3 at, out Vector3 spot)
            {
                spot = at;
                if (!NavMesh.SamplePosition(at, out var hit, 1f, NavMesh.AllAreas) || Mathf.Abs(hit.position.y - at.y) > .8f) return false;
                spot = hit.position;
                if (InEntrance(spot)) return false;
                foreach (var p in keepAway) if ((p - spot).sqrMagnitude < 3.5f * 3.5f) return false;
                foreach (var p in placed) if ((p - spot).sqrMagnitude < 1.4f * 1.4f) return false;
                return !Physics.CheckCapsule(spot + Vector3.up * .55f, spot + Vector3.up * 1.1f, .42f, ~0, QueryTriggerInteraction.Ignore);
            }

            // At the spot or as near it as is free (rings of 0.7 and 1.4 m).
            bool Put(Vector3 at, Vector3 forward)
            {
                for (int ring = 0; ring <= 2; ring++)
                    for (int k = 0; k < (ring == 0 ? 1 : 8); k++)
                    {
                        var p = at + Quaternion.Euler(0, k * 45, 0) * forward * (.7f * ring);
                        if (!Free(p, out var spot)) continue;
                        world.SpawnForOuting(kit.powderBarrel, spot + Vector3.up * .02f, Quaternion.Euler(0, (float)random.NextDouble() * 360, 0), root);
                        placed.Add(spot);
                        return true;
                    }
                return false;
            }

            foreach (var plug in root.GetComponentsInChildren<RubblePlug>(true))
            {
                var t = plug.transform;
                var mouth = t.position - t.forward * 1.4f;
                float side = random.NextDouble() < .5 ? 1 : -1;
                if (random.NextDouble() >= BarrelByPlug) continue;
                if (!Put(mouth - t.forward * 1.6f + t.right * 1.3f * side, -t.forward))
                    Put(mouth - t.forward * 1.6f - t.right * 1.3f * side, -t.forward);
            }
            foreach (var (_, name, at) in dungeon.Markers)
            {
                if (!at) continue;
                if (name == "Spawn MachineGun")
                {
                    float side = random.NextDouble() < .5 ? 1 : -1;
                    if (random.NextDouble() < BarrelByNest) Put(at.position + at.right * 1.8f * side, at.forward);
                }
                else if (name == "Spawn Boss")
                {
                    if (random.NextDouble() < BarrelByQueen) Put(at.position + at.right * 4.5f, at.forward);
                    if (random.NextDouble() < BarrelByQueen) Put(at.position - at.right * 4.5f, at.forward);
                }
            }
        }

        /// <summary>The powder barrels of the dungeon the player is in (debug, tests).</summary>
        public PowderBarrel[] Barrels()
        {
            var root = current ? current.transform.Find(CreaturesName) : null;
            return root ? root.GetComponentsInChildren<PowderBarrel>(true) : new PowderBarrel[0];
        }

        // ---------- inhabitants ----------

        /// <summary>
        /// The dungeon's garrison (<see cref="DungeonKit.garrison"/>) at its chambers' markers, once, when it is first
        /// laid: squads walk a route round their marker. They live under the dungeon's "Creatures" and are kept as they
        /// are left (the dead stay dead) for the rest of the outing.
        /// </summary>
        void Populate(DungeonBuilder dungeon, int seed)
        {
            var kit = dungeon.kit;
            var world = World;
            if (!kit || kit.garrison == null || !world) return;
            var root = new GameObject(CreaturesName).transform;
            root.SetParent(dungeon.transform, false);
            var random = new System.Random(seed ^ 0x51ed27);
            // Its own dice, so the chambers' rolls (and the chests and stashes after them) stay as they were.
            var spread = new System.Random(seed ^ 0x2545f491);
            var posted = new HashSet<Hakaton.Dungeons.Cell>();
            // How many stand at a marker already: a second group there (larvae by the store's workers) takes the next places round it.
            var taken = new Dictionary<Transform, int>();
            foreach (var room in dungeon.Plan.Rooms)
                foreach (var g in kit.garrison)
                {
                    if (g.role != room.Shape.Role || !g.creature || !g.creature.TryGetComponent(out WorldCreature prefab)) continue;
                    var marks = new List<Transform>();
                    foreach (var (r, name, at) in dungeon.Markers) if (r == room.Index && name == g.marker && at) marks.Add(at);
                    if (marks.Count == 0) continue;
                    for (int i = 0; i < marks.Count; i++)
                    {
                        if (g.slot >= 0 && i != g.slot % marks.Count) continue;
                        if (random.NextDouble() > g.chance) continue;
                        int low = Mathf.Max(0, Mathf.Min(g.count.x, g.count.y)), high = Mathf.Max(g.count.x, g.count.y);
                        int n = low + random.Next(high - low + 1);
                        var group = new List<WorldCreature>();
                        var centre = marks[i].position;
                        // Kayosac: everyone clumped in the chambers and the corridors stood empty. A third of a walking
                        // group goes out into a corridor by the chamber: sentries at its mouth, a patrol to the next
                        // chamber, or now and then 2-3 lying in wait in the middle of a long one. As many enemies in all.
                        int sent = Posted(dungeon, room, prefab, n, spread, posted, root, world);
                        n -= sent;
                        taken.TryGetValue(marks[i], out int before);
                        taken[marks[i]] = before + n;
                        for (int m = 0; m < n; m++)
                        {
                            int place = before + m;
                            float a = (float)random.NextDouble() * 6.28f + place * 2.4f;
                            var at = place == 0 ? centre : centre + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (1.3f + .45f * place);
                            if (NavMesh.SamplePosition(at, out var hit, 2.5f, NavMesh.AllAreas)) at = hit.position;
                            var creature = Instantiate(prefab, at, marks[i].rotation, root);
                            creature.name = prefab.name;
                            creature.world = world;
                            creature.spawnPoints = null;
                            creature.ResetForOuting(null);
                            world.creatures.Add(creature);
                            group.Add(creature);
                        }
                        if (prefab.patrol.enabled && group.Count > 0) PatrolSquad.Form(group, centre, random.Next());
                    }
                }
            Trample(dungeon, root);
            Reward(dungeon, root, random);
            Stashes(dungeon, root, random);
        }

        /// <summary>
        /// The chambers' small props (<see cref="PropFootprint.Underfoot"/>: eggs, nests, glow clusters, bowls) are left
        /// out of the navigation; the creatures pass through them too, else they would stick on an egg the way runs over.
        /// </summary>
        static void Trample(DungeonBuilder dungeon, Transform creatures)
        {
            var small = new List<Collider>();
            foreach (var chamber in dungeon.Chambers.Values)
            {
                if (!chamber) continue;
                foreach (var col in chamber.GetComponentsInChildren<Collider>())
                    if (!col.isTrigger && PropFootprint.IsUnderfoot(col, chamber.transform)) small.Add(col);
            }
            // The Queen steps over the rim of her own bed: she is wider (1.05 m) than the ways are kept off it, and
            // caught on it she could neither leave the bed nor go round it to the arch (Kayosac, 2026-12-06).
            var rim = new List<Collider>();
            foreach (var chamber in dungeon.Chambers.Values)
            {
                if (!chamber) continue;
                foreach (var col in chamber.GetComponentsInChildren<Collider>())
                    if (!col.isTrigger && !col.name.EndsWith("_Floor") && InBed(col.transform, chamber.transform)) rim.Add(col);
            }
            foreach (var creature in creatures.GetComponentsInChildren<WorldCreature>())
            {
                bool queen = creature.name.Contains("Queen");
                foreach (var body in creature.GetComponentsInChildren<Collider>())
                {
                    foreach (var col in small) Physics.IgnoreCollision(body, col);
                    if (queen) foreach (var col in rim) Physics.IgnoreCollision(body, col);
                }
            }
        }

        /// <summary>
        /// Onto the enemies' ways if it came out off them (an egg high by the wall: the creature's own search, 2.5 m,
        /// may not reach down to them), else it would stand in the earth's bulge.
        /// </summary>
        static void Settle(WorldCreature creature)
        {
            var at = creature.transform.position;
            if (NavMesh.SamplePosition(at, out _, .5f, NavMesh.AllAreas) || !NavMesh.SamplePosition(at, out var hit, 5, NavMesh.AllAreas)) return;
            var to = hit.position + Vector3.up * .15f;
            creature.transform.position = to;
            if (creature.TryGetComponent(out Rigidbody body)) body.position = to;
        }

        static bool InBed(Transform t, Transform chamber)
        {
            for (; t && t != chamber; t = t.parent)
                if (t.name.StartsWith("AN33_QueenBed")) return true;
            return false;
        }

        const float AmbushChance = .35f, PatrolChance = .5f;
        const int AmbushLength = 4;

        /// <summary>
        /// Sends a third of a walking group (2 or more; larvae, the machine-gun crew, plugs and the Queen stay put) out
        /// of <paramref name="room"/> into a corridor of its: in one of 4+ cells, by <see cref="AmbushChance"/> 2-3 of the
        /// group wait in its middle; otherwise the third stands at the mouth, half the time walking the corridor to the
        /// next chamber and back. Never in the corridor by the entrance chamber, nor in a stash. How many went.
        /// </summary>
        int Posted(DungeonBuilder dungeon, Hakaton.Dungeons.PlacedRoom room, WorldCreature prefab, int n, System.Random random,
            HashSet<Hakaton.Dungeons.Cell> posted, Transform root, ExpeditionWorld world)
        {
            if (n < 2 || !prefab.patrol.enabled || prefab.name.Contains("Larva") || room.Shape.Role == Hakaton.Dungeons.RoomRole.Entrance) return 0;
            var plan = dungeon.Plan;
            var runs = new List<List<Hakaton.Dungeons.Cell>>();
            foreach (var c in room.Cells)
                for (int d = 0; d < 4; d++)
                {
                    var side = (Hakaton.Dungeons.Dir)d;
                    var run = Run(plan, c, side);
                    if (run.Count > 0 && !posted.Contains(run[0])) runs.Add(run);
                }
            if (runs.Count == 0) return 0;
            var way = runs[random.Next(runs.Count)];
            const float S = Hakaton.Dungeons.DungeonPlan.CellSize;
            Vector3 At(Hakaton.Dungeons.Cell c) => dungeon.Built.TransformPoint(DungeonGeometry.Center(c, plan.Cells[c].Floor));
            var door = At(way[0]) + (At(way[0]) - (way.Count > 1 ? At(way[1]) : At(way[0]))) * .5f;
            int count;
            Hakaton.Dungeons.Cell spot;
            bool walk = false;
            if (way.Count >= AmbushLength && n >= 3 && random.NextDouble() < AmbushChance)
            {
                count = Mathf.Min(n - 1, 2 + random.Next(2));
                spot = way[way.Count / 2];
            }
            else
            {
                count = Mathf.Max(1, (n + 1) / 3);
                spot = way[0];
                walk = way.Count >= 2 && random.NextDouble() < PatrolChance;
            }
            if (posted.Contains(spot)) return 0;
            foreach (var c in way) posted.Add(c);
            var centre = At(spot);
            var group = new List<WorldCreature>();
            for (int m = 0; m < count; m++)
            {
                // Abreast across the corridor, a step apart, facing the way the player comes from.
                var along = (door - centre); along.y = 0;
                var facing = along.sqrMagnitude > .01f ? Quaternion.LookRotation(along) : Quaternion.identity;
                var at = centre + facing * Vector3.right * ((m - (count - 1) * .5f) * 1.1f) + facing * Vector3.back * (m % 2 * .6f);
                if (NavMesh.SamplePosition(at, out var hit, S * .5f, NavMesh.AllAreas)) at = hit.position;
                else if (NavMesh.SamplePosition(centre, out hit, S * .5f, NavMesh.AllAreas)) at = hit.position;
                var creature = Instantiate(prefab, at, facing, root);
                creature.name = prefab.name;
                creature.world = world;
                creature.spawnPoints = null;
                creature.ResetForOuting(null);
                world.creatures.Add(creature);
                group.Add(creature);
            }
            if (walk)
            {
                var route = new List<Vector3>();
                foreach (var c in new[] { way[0], way[way.Count - 1] })
                    if (NavMesh.SamplePosition(At(c), out var hit, S * .5f, NavMesh.AllAreas)) route.Add(hit.position);
                if (route.Count == 2) PatrolSquad.Along(group, route, random.Next());
            }
            return group.Count;
        }

        /// <summary>
        /// The corridor that leaves room cell <paramref name="from"/> by <paramref name="side"/>, cell by cell up to the
        /// next room (ramps end it too); empty when there is none there, it is a stash or it touches the entrance chamber.
        /// </summary>
        static List<Hakaton.Dungeons.Cell> Run(Hakaton.Dungeons.DungeonPlan plan, Hakaton.Dungeons.Cell from, Hakaton.Dungeons.Dir side)
        {
            var run = new List<Hakaton.Dungeons.Cell>();
            if (!plan.IsOpen(from, side)) return run;
            var stash = new HashSet<Hakaton.Dungeons.Cell>();
            foreach (var s in plan.Stashes) foreach (var c in s.Cells) stash.Add(c);
            int entrance = plan.Entrance != null ? plan.Entrance.Index : -1;
            var cell = from.Step(side);
            var came = side;
            while (run.Count < 16 && plan.Cells.TryGetValue(cell, out var info) && info.Kind == Hakaton.Dungeons.CellKind.Corridor)
            {
                if (stash.Contains(cell)) return new List<Hakaton.Dungeons.Cell>();
                run.Add(cell);
                bool onward = false;
                for (int d = 0; d < 4; d++)
                {
                    var dir = (Hakaton.Dungeons.Dir)d;
                    if (dir == Hakaton.Dungeons.Dirs.Opposite(came) || !plan.IsOpen(cell, dir)) continue;
                    var next = cell.Step(dir);
                    if (!plan.Cells.TryGetValue(next, out var ni)) continue;
                    if (ni.Kind == Hakaton.Dungeons.CellKind.Room && ni.Room == entrance) return new List<Hakaton.Dungeons.Cell>();
                    if (ni.Kind != Hakaton.Dungeons.CellKind.Corridor || run.Contains(next)) continue;
                    cell = next; came = dir; onward = true;
                    break;
                }
                if (!onward) break;
            }
            return run;
        }

        /// <summary>
        /// Hidden stashes (<see cref="Hakaton.Dungeons.DungeonPlan.Stashes"/>): a lock only a card opens across the first
        /// cell (one of <see cref="DungeonKit.stashLocks"/>: roots Fire burns, rubble Сквозняк blows away) and a chest at
        /// the dead end.
        /// </summary>
        void Stashes(DungeonBuilder dungeon, Transform root, System.Random random)
        {
            var kit = dungeon.kit;
            const float S = Hakaton.Dungeons.DungeonPlan.CellSize;
            foreach (var stash in dungeon.Plan.Stashes)
            {
                var info = dungeon.Plan.Cells[stash.Room];
                var turn = dungeon.Built.rotation * Quaternion.Euler(0, DungeonGeometry.Yaw(stash.Side), 0);
                var mouth = dungeon.Built.TransformPoint(DungeonGeometry.Center(stash.Room, info.Floor) + DungeonGeometry.Offset(stash.Side) * (S / 2));
                if (kit.stashLocks != null && kit.stashLocks.Length > 0)
                {
                    var prefab = kit.stashLocks[random.Next(kit.stashLocks.Length)];
                    if (prefab)
                    {
                        var lockGo = Instantiate(prefab, mouth + turn * Vector3.forward * 1.4f, turn, root);
                        lockGo.name = prefab.name;
                        if (lockGo.TryGetComponent(out WorldObstacle thicket))
                        {
                            thicket.world = World;
                            thicket.ResetForOuting();
                            World.obstacles.Add(thicket);
                            if (streamer.fire) streamer.fire.JoinThorns(thicket);
                        }
                        if (lockGo.TryGetComponent(out RubblePlug plug)) plug.Init(World, kit.debris, kit.collapseDust, kit.collapseCrash);
                        // The creatures plan round it until it is opened.
                        lockGo.AddComponent<StashLockNavigation>();
                    }
                }
                var end = stash.Cells[stash.Cells.Count - 1];
                var at = dungeon.Built.TransformPoint(DungeonGeometry.Center(end, info.Floor)) + turn * Vector3.forward * .6f;
                // Its lock (−Z) towards the way in.
                Chest(kit.stashChest, at, turn, root);
            }
        }

        /// <summary>The locks of the dungeon the player is in, nearest first (debug, tests).</summary>
        public Component[] StashLocks
        {
            get
            {
                var root = current ? current.transform.Find(CreaturesName) : null;
                if (!root) return new Component[0];
                var list = new List<Component>();
                list.AddRange(root.GetComponentsInChildren<WorldObstacle>(true));
                list.AddRange(root.GetComponentsInChildren<RubblePlug>(true));
                return list.ToArray();
            }
        }

        /// <summary>
        /// Chests: the prize (rich, a rare curio guaranteed) in the goal chamber, at its Reward marker or, in the queen's
        /// chamber, under the way up a few steps towards where she sits; ordinary ones at the other Reward markers by
        /// chance. Opened ones stay opened (they live under the dungeon).
        /// </summary>
        void Reward(DungeonBuilder dungeon, Transform root, System.Random random)
        {
            var kit = dungeon.kit;
            var goal = dungeon.Plan.Goal;
            bool prized = false;
            foreach (var (room, name, at) in dungeon.Markers)
            {
                if (name != "Reward" || !at) continue;
                bool prize = !prized && goal != null && room == goal.Index;
                if (prize) prized = true;
                else if (random.NextDouble() > kit.sideChestChance) continue;
                var chest = Chest(prize ? kit.prizeChest : kit.sideChest, at.position, at.rotation, root);
                if (prize && chest) prizes.Add(chest);
            }
            if (!prized && dungeon.Exit)
            {
                var boss = dungeon.Markers.Find(m => m.name == "Spawn Boss").at;
                var toward = boss ? boss.position - dungeon.Exit.position : dungeon.Exit.forward;
                toward.y = 0;
                // Beside the way, not on it: the way up is the arch behind her bed, so straight towards her is the bed.
                var side = Vector3.Cross(Vector3.up, toward).normalized;
                var at = dungeon.Exit.position + toward.normalized * 1.6f + side * 3.4f;
                if (NavMesh.SamplePosition(at, out var hit, 2, NavMesh.AllAreas)) at = hit.position;
                var chest = Chest(kit.prizeChest, at, Quaternion.LookRotation(-toward.normalized), root);
                if (chest) prizes.Add(chest);
            }
        }

        TreasureChest Chest(GameObject prefab, Vector3 at, Quaternion facing, Transform parent)
        {
            if (!prefab || !prefab.TryGetComponent(out TreasureChest _)) return null;
            var chest = Instantiate(prefab, at, facing, parent).GetComponent<TreasureChest>();
            chest.name = prefab.name;
            chest.world = World;
            chest.ResetForOuting();
            return chest;
        }

        /// <summary>The chests of the dungeon the player is in (debug, tests).</summary>
        public TreasureChest[] Chests => current && current.transform.Find(CreaturesName) ? current.transform.Find(CreaturesName).GetComponentsInChildren<TreasureChest>(true) : new TreasureChest[0];

        const string CreaturesName = "Creatures";

        /// <summary>
        /// The dungeon's creatures join the outing while the player is below and leave it while the dungeon sleeps
        /// (switched off with it). Those that came into being below on their own (the queen's summoned workers) are
        /// taken in under the dungeon too.
        /// </summary>
        void Wake(DungeonBuilder dungeon, bool on)
        {
            var world = World;
            var root = dungeon.transform.Find(CreaturesName);
            if (!world || !root) return;
            if (on)
            {
                foreach (var c in root.GetComponentsInChildren<WorldCreature>(true))
                    if (c && !world.creatures.Contains(c)) world.creatures.Add(c);
                // Ignored collisions are forgotten when the dungeon was put away (deactivated): pass through again.
                Trample(dungeon, root);
                return;
            }
            float below = dungeon.transform.position.y + depth * .5f;
            for (int i = world.creatures.Count - 1; i >= 0; i--)
            {
                var c = world.creatures[i];
                if (!c) continue;
                bool ours = c.transform.IsChildOf(dungeon.transform);
                if (!ours && c.transform.position.y < below && Vector3.Distance(c.transform.position, dungeon.transform.position) < 400)
                {
                    c.transform.SetParent(root, true);
                    ours = true;
                }
                if (ours) world.creatures.RemoveAt(i);
            }
        }

        /// <summary>The creatures of the dungeon the player is in (debug, tests).</summary>
        public WorldCreature[] Creatures => current && current.transform.Find(CreaturesName) ? current.transform.Find(CreaturesName).GetComponentsInChildren<WorldCreature>() : new WorldCreature[0];

        // The sky's ambient light (cool blue from above) has no business underground: while below, the scene's
        // ambient is the dungeon's own flat warm light, and the open world's is put back on the way up.
        bool ambientSaved;
        UnityEngine.Rendering.AmbientMode savedMode;
        Color savedFlat, savedSky, savedEquator, savedGround;
        float savedIntensity;

        void Air(DungeonKit kit, bool underground)
        {
            // At once: the crossing happens in the dark, the mood must not be seen catching up.
            if (atmosphere) atmosphere.Hold(WorldAtmosphere.Burrow, underground ? 1 : 0, true);
            // The open world's grade (teal split toning, heavy vignette) is made for daylight; underground it would bury
            // the lamplight, so it is mostly let go below.
            if (atmosphere && atmosphere.postProcess) atmosphere.postProcess.weight = underground ? (kit ? kit.postProcessWeight : .15f) : 1;
            if (underground && !ambientSaved)
            {
                savedMode = RenderSettings.ambientMode; savedFlat = RenderSettings.ambientLight;
                savedSky = RenderSettings.ambientSkyColor; savedEquator = RenderSettings.ambientEquatorColor; savedGround = RenderSettings.ambientGroundColor;
                savedIntensity = RenderSettings.ambientIntensity;
                ambientSaved = true;
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = kit ? kit.ambient : new Color(.36f, .29f, .25f);
                DynamicGI.UpdateEnvironment();   // the ambient probe is not rebuilt by itself at runtime
            }
            else if (!underground && ambientSaved)
            {
                RenderSettings.ambientMode = savedMode; RenderSettings.ambientLight = savedFlat;
                RenderSettings.ambientSkyColor = savedSky; RenderSettings.ambientEquatorColor = savedEquator; RenderSettings.ambientGroundColor = savedGround;
                RenderSettings.ambientIntensity = savedIntensity;
                ambientSaved = false;
                DynamicGI.UpdateEnvironment();
            }
        }

        /// <summary>The outing is over: every dungeon goes.</summary>
        public void Clear()
        {
            StopAllCoroutines();
            if (moving && World) World.control.SetBlocked(this, false);
            moving = false;
            if (current) Air(current.kit, false);
            if (darkness > 0 && World && World.fade) World.fade.Set(0);
            darkness = 0;
            armed = true;
            carried = false;
            current = null;
            currentEntrance = null;
            NotePrize();
            DungeonProgress.NewOuting();
            if (streamer && streamer.fire)
                foreach (var list in kindling.Values)
                    foreach (var k in list) if (k) streamer.fire.Leave(k);
            kindling.Clear();
            kindlingBodies.Clear();
            ashesOf = null;
            foreach (var b in built.Values) if (b) Destroy(b.gameObject);
            built.Clear();
            prizes.Clear();
        }

        /// <summary>Debug (F1): fly to the entrance on chunk <paramref name="coord"/> and stand before its mouth.</summary>
        public void GoTo(ChunkCoord coord, Vector3 roughly)
        {
            if (moving || current || !World) return;
            StartCoroutine(Fly(coord, roughly));
        }

        IEnumerator Fly(ChunkCoord coord, Vector3 roughly)
        {
            moving = true;
            var world = World;
            world.thrower.Cancel();
            world.control.SetBlocked(this, true);
            if (world.fade) yield return world.fade.FadeTo(1, fadeOut);
            world.motor.Teleport(new Vector3(roughly.x, PlayerPosition.y + 40, roughly.z), world.motor.transform.rotation);
            DungeonEntrance found = null;
            for (float t = 0; t < 4 && !found; t += Time.unscaledDeltaTime)
            {
                foreach (var e in DungeonEntrance.All)
                    if (e && e.coord.Equals(coord)) found = e;
                if (!found) yield return null;
            }
            if (found && found.outside) world.motor.Teleport(found.outside.position + Vector3.up * .1f, found.outside.rotation);
            yield return new WaitForSecondsRealtime(.15f);
            world.control.SetBlocked(this, false);
            if (world.fade) yield return world.fade.FadeTo(0, fadeIn);
            moving = false;
        }

        /// <summary>Debug: where in the dungeon the position is.</summary>
        public string Describe(Vector3 position)
        {
            if (!current || current.Plan == null) return "Данж";
            var plan = current.Plan;
            var local = current.Built.InverseTransformPoint(position);
            var cell = new Hakaton.Dungeons.Cell(Mathf.RoundToInt(local.x / Hakaton.Dungeons.DungeonPlan.CellSize), Mathf.RoundToInt(local.z / Hakaton.Dungeons.DungeonPlan.CellSize));
            var sb = new System.Text.StringBuilder();
            sb.Append("Муравейник, сид ").Append(plan.Seed).Append(plan.Large ? ", большой" : ", малый").Append(", этажей ").Append(plan.Levels).Append('\n');
            sb.Append("Комнат ").Append(plan.Rooms.Count).Append(", клеток ").Append(plan.Cells.Count).Append('\n');
            if (plan.Cells.TryGetValue(cell, out var info))
            {
                sb.Append("Клетка ").Append(cell.X).Append(", ").Append(cell.Y).Append(": ");
                if (info.Room >= 0) { var room = plan.Rooms[info.Room]; sb.Append(room.Shape.Role).Append(" (").Append(room.Shape.Id).Append("), этаж ").Append(room.Level + 1); }
                else sb.Append(info.Kind == Hakaton.Dungeons.CellKind.Ramp ? "пандус" : info.Kind == Hakaton.Dungeons.CellKind.Passage ? "выход" : "коридор");
                sb.Append(", пол ").Append(info.Floor.ToString("0")).Append(" м");
            }
            var cull = current.GetComponent<DungeonCulling>();
            if (cull) sb.Append("\nРисуется клеток: ").Append(cull.Shown).Append(" из ").Append(cull.Total);
            return sb.ToString();
        }

        /// <summary>Debug: the nearest dungeon entrance among the loaded chunks, or null.</summary>
        public DungeonEntrance Nearest(Vector3 from)
        {
            DungeonEntrance best = null; float bestD = float.MaxValue;
            foreach (var e in DungeonEntrance.All)
            {
                if (!e) continue;
                float d = (e.transform.position - from).sqrMagnitude;
                if (d < bestD) { bestD = d; best = e; }
            }
            return best;
        }
    }
}
