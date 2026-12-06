#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hakaton.Dungeons.Unity;
using Hakaton.Expeditions;
using Hakaton.Game;
using Hakaton.WorldAssembly;
using Hakaton.WorldAssembly.Unity;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.WorldAssembly.Tests
{
    /// <summary>
    /// The Queen's arena with live enemies (Kayosac, 2026-12-06: «ОНИ ВСЕ ТАМ ТУПА ЗАСТРЕВАЮТ»): in a deep anthill the
    /// Queen and workers set round her chamber (its back corners, behind and beside her bed, by the door) go for the
    /// player across the whole chamber, first at the door, then at the arch behind the bed; every one gets there.
    /// Who did not, and what stood round it, goes to the log.
    /// </summary>
    public sealed class AnthillQueenArenaPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";
        // The Queen walks at .4 m/s: round her bed to the arch is ~15 m. A creature that has not moved for Stall seconds
        // is stuck, unless it stands by the player behind another one (a crowd, not the chamber, holds it).
        const float Reach = 3.2f, Seconds = 50, Stall = 4;
        GameLoop game;
        ExpeditionWorld world;
        WorldStreamer streamer;

        [UnitySetUp]
        public IEnumerator DepartIntoANewWorld()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(AnthillQueenArenaPlayTests));
            MainMenu.SkipNextLaunch = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return WaitFor(() => Object.FindAnyObjectByType<GameLoop>()?.Ready == true, 5);
            game = Object.FindAnyObjectByType<GameLoop>();
            world = Object.FindAnyObjectByType<ExpeditionWorld>();
            streamer = Object.FindAnyObjectByType<WorldStreamer>();
            streamer.fixedSeed = 2;
            game.SkipTutorial();
            Assert.That(game.TryDepart(), Is.True);
            yield return WaitFor(() => world.Running, 3);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator RestoreThePlayersSave()
        {
            Invulnerable(false);
            SceneManager.SetActiveScene(SceneManager.CreateScene("Queen arena teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
            DungeonProgress.Restore(false);
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator EveryoneCrossesTheQueensChamber()
        {
            var site = streamer.Dungeons;
            Invulnerable(true);
            // The story's anthill is done: this one is deep, with the Queen.
            DungeonProgress.Restore(true, true);
            yield return GoIn();
            var dungeon = site.Current;
            var plan = dungeon.Plan;
            Assert.That(plan.Boss, Is.Not.Null, "a deep anthill has the Queen");
            var chamber = dungeon.Chambers[plan.Boss.Index].transform;
            Vector3 L(float x, float z) => chamber.TransformPoint(new Vector3(x, .1f, z));

            var queen = world.creatures.FirstOrDefault(c => c && c.name == "AntQueen" && c.Alive);
            Assert.That(queen, Is.Not.Null, "the Queen is there");
            // Workers from all over the anthill, brought into her chamber.
            var workers = world.creatures.Where(c => c && c.Alive && c.name == "AntWorker" && c.transform.IsChildOf(dungeon.transform)).Take(8).ToList();
            Assert.That(workers.Count, Is.GreaterThanOrEqualTo(4), "workers to send");
            var report = new StringBuilder();
            int failed = 0;

            var phases = new[]
            {
                ("at the door", new Vector2(8, .8f), new[] { new Vector2(0, 15), new Vector2(16, 15), new Vector2(3, 14), new Vector2(13, 14), new Vector2(-.5f, 9), new Vector2(16.5f, 9), new Vector2(6.2f, 13.6f), new Vector2(9.8f, 13.6f) }),
                ("at the arch", new Vector2(8, 15.4f), new[] { new Vector2(0, 1), new Vector2(16, 1), new Vector2(-.5f, 6), new Vector2(16.5f, 6), new Vector2(3.2f, 8), new Vector2(12.8f, 8), new Vector2(2, 11), new Vector2(14, 11) }),
            };
            foreach (var (label, at, starts) in phases)
            {
                world.motor.Teleport(L(at.x, at.y), Quaternion.LookRotation(chamber.TransformDirection(at.y < 8 ? Vector3.forward : Vector3.back)));
                var team = new List<(WorldCreature c, Vector2 from)>();
                for (int i = 0; i < workers.Count && i < starts.Length; i++)
                {
                    var w = workers[i];
                    if (!w || !w.Alive) continue;
                    w.Resume(w.maximumHealth, L(starts[i].x, starts[i].y));
                    team.Add((w, starts[i]));
                }
                if (queen && queen.Alive) { queen.Resume(queen.maximumHealth, L(8, 9.5f)); team.Add((queen, new Vector2(8, 9.5f))); }
                yield return null;
                foreach (var (c, _) in team) { c.MarkPlayer(Seconds + 5); c.FightPlayer(); }
                var reachedAt = new Dictionary<WorldCreature, float>();
                var moved = new Dictionary<WorldCreature, (Vector3 at, float time)>();
                float start = Time.time;
                while (Time.time - start < Seconds && reachedAt.Count < team.Count)
                {
                    bool anyWalking = false;
                    foreach (var (c, _) in team)
                    {
                        if (!c || reachedAt.ContainsKey(c)) continue;
                        var d = c.Position - world.motor.transform.position; d.y = 0;
                        // The Queen spits from afar: at her distance (keepDistance, 8 m) she stops on purpose and shoots.
                        if (d.magnitude < (c == queen ? Mathf.Max(Reach + 1.2f, queen.ranged.keepDistance + 1) : Reach)) { reachedAt[c] = Time.time - start; continue; }
                        c.MarkPlayer(5);
                        if (!moved.TryGetValue(c, out var m) || (c.Position - m.at).magnitude > .3f) moved[c] = m = (c.Position, Time.time);
                        if (Time.time - m.time < Stall || Time.time - start < Stall) anyWalking = true;
                    }
                    if (!anyWalking) break;
                    yield return null;
                }
                foreach (var (c, from) in team)
                {
                    if (!c) continue;
                    if (reachedAt.TryGetValue(c, out float t)) { report.AppendLine($"{label}: {c.name} from {from} reached in {t:F1} s"); continue; }
                    var toPlayer = c.Position - world.motor.transform.position; toPlayer.y = 0;
                    var ahead = team.Select(o => o.Item1).FirstOrDefault(o => o && o != c && reachedAt.ContainsKey(o)
                        && Vector3.Distance(o.Position, c.Position) < 2.6f && (o.Position - world.motor.transform.position).magnitude < toPlayer.magnitude);
                    if (ahead && toPlayer.magnitude < 6)
                    {
                        report.AppendLine($"{label}: {c.name} from {from} waits {toPlayer.magnitude:F1} m off, behind {ahead.name} (a crowd)");
                        continue;
                    }
                    failed++;
                    var local = chamber.InverseTransformPoint(c.Position);
                    var round = Physics.OverlapSphere(c.Position + Vector3.up * .6f, 1.2f, ~0, QueryTriggerInteraction.Ignore)
                        .Where(col => !col.GetComponentInParent<WorldCreature>() && !col.GetComponentInParent<CharacterController>())
                        .Select(col => Prop(col, chamber)).Distinct();
                    report.AppendLine($"{label}: {c.name} from {from} STUCK at ({local.x:F1}, {local.z:F1}), state {c.State}, round it: {string.Join(", ", round)}");
                    var agent = c.GetComponent<UnityEngine.AI.NavMeshAgent>();
                    var bodies = c.GetComponentsInChildren<Collider>();
                    var touching = Physics.OverlapSphere(c.Position + Vector3.up * .6f, 1.6f, ~0, QueryTriggerInteraction.Ignore)
                        .Where(col => !col.GetComponentInParent<WorldCreature>() && !col.GetComponentInParent<CharacterController>())
                        .Select(col => $"{col.name}{(bodies.All(b => Physics.GetIgnoreCollision(b, col)) ? " (ignored)" : "")}");
                    var rb = c.GetComponent<Rigidbody>();
                    report.AppendLine($"    agent {(agent ? $"on {agent.isOnNavMesh} path {agent.pathStatus} corners {string.Join(" ", agent.path.corners.Select(k => { var l = chamber.InverseTransformPoint(k); return $"({l.x:F1},{l.z:F1})"; }))} desired {agent.desiredVelocity.magnitude:F2}" : "none")}, body v {(rb ? rb.linearVelocity.magnitude : 0):F2}, colliders {string.Join(", ", bodies.Select(b => b.GetType().Name + " " + b.bounds.size.ToString("F1")))}; near: {string.Join(", ", touching)}");
                }
            }
            // They ran through the brood: no egg broke under their feet (Kayosac wants eggs broken by the player, not by them).
            int trampled = chamber.GetComponentsInChildren<Breakable>(true).Count(b => b.name.StartsWith("AN31") && b.Broken);
            if (trampled > 0) { failed++; report.AppendLine($"{trampled} eggs broken by the creatures running past"); }
            Debug.Log("[Queen arena] " + report);
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "Logs", "queen-arena.txt"), report.ToString());
            Assert.That(failed, Is.EqualTo(0), report.ToString());
        }

        /// <summary>
        /// Kayosac, 2026-12-06: eggs break, one in four lets out a larva. Here every egg hatches (the chance set to 1 for
        /// the test): each broken egg's larva stands on the enemies' ways among the dungeon's creatures, passes through the
        /// small props like them and comes for the player across the Queen's chamber.
        /// </summary>
        [UnityTest, Timeout(240000)]
        public IEnumerator BrokenEggsHatchLarvaeThatComeForThePlayer()
        {
            var site = streamer.Dungeons;
            Invulnerable(true);
            DungeonProgress.Restore(true, true);
            yield return GoIn();
            var dungeon = site.Current;
            var chamber = dungeon.Chambers[dungeon.Plan.Boss.Index].transform;
            var root = dungeon.transform.Find("Creatures");
            foreach (var c in world.creatures.Where(c => c && c.Alive && c.transform.IsChildOf(dungeon.transform)).ToList())
                c.gameObject.SetActive(false);
            var eggs = chamber.GetComponentsInChildren<Breakable>().Where(b => b.name.StartsWith("AN31")).ToList();
            Assert.That(eggs.Count, Is.GreaterThanOrEqualTo(10), "the Queen's chamber is thick with breakable eggs");
            Assert.That(eggs.All(b => b.kind && b.kind.release && b.kind.release.name.Contains("Larva") && Mathf.Approximately(b.kind.releaseChance, .25f)),
                "every egg and clutch lets out a larva one time in four");
            world.motor.Teleport(chamber.TransformPoint(new Vector3(8, .1f, 1)), chamber.rotation);
            yield return null;
            var kinds = eggs.Select(b => b.kind).Distinct().ToList();
            var hatched = new List<WorldCreature>();
            var report = new StringBuilder();
            int failed = 0;
            try
            {
                foreach (var k in kinds) k.releaseChance = 1;
                // Six eggs round the chamber: the farthest from one another first.
                var picked = new List<Breakable>();
                foreach (var egg in eggs.OrderByDescending(e => e.transform.position.z))
                    if (picked.Count < 6 && picked.All(o => Vector3.Distance(o.transform.position, egg.transform.position) > 3)) picked.Add(egg);
                foreach (var egg in picked)
                {
                    egg.Released += hatched.Add;
                    Assert.That(egg.Hit(99, egg.transform.position, Vector3.down), Is.True, egg.name + " breaks");
                }
            }
            finally { foreach (var k in kinds) k.releaseChance = .25f; }
            Assert.That(hatched.Count, Is.EqualTo(6), "a larva out of every egg broken");
            var small = chamber.GetComponentsInChildren<Collider>().FirstOrDefault(col => col.name.StartsWith("AN3") && Dungeons.Unity.PropFootprint.IsUnderfoot(col, chamber));
            foreach (var larva in hatched)
            {
                var local = chamber.InverseTransformPoint(larva.Position);
                // An egg by the wall hatches by the ways' edge (they keep off the earth): within a step of them.
                bool onWay = UnityEngine.AI.NavMesh.SamplePosition(larva.Position, out var hit, 1.2f, UnityEngine.AI.NavMesh.AllAreas);
                if (onWay) report.AppendLine($"larva at ({local.x:F1}, {local.z:F1}), {Vector3.Distance(hit.position, larva.Position):F2} m off the ways");
                if (!larva.transform.IsChildOf(root)) { failed++; report.AppendLine($"larva at ({local.x:F1}, {local.z:F1}) not among the dungeon's creatures"); }
                if (!onWay) { failed++; report.AppendLine($"larva at ({local.x:F1}, {local.z:F1}) off the ways"); }
                if (small && larva.GetComponentsInChildren<Collider>().Any(b => !Physics.GetIgnoreCollision(b, small))) { failed++; report.AppendLine($"larva at ({local.x:F1}, {local.z:F1}) bumps into the small props"); }
                larva.MarkPlayer(40);
                larva.FightPlayer();
            }
            var reachedAt = new Dictionary<WorldCreature, float>();
            float start = Time.time;
            while (Time.time - start < 30 && reachedAt.Count < hatched.Count)
            {
                foreach (var larva in hatched)
                {
                    if (!larva || reachedAt.ContainsKey(larva)) continue;
                    var d = larva.Position - world.motor.transform.position; d.y = 0;
                    float reach = larva.HasRangedAttack ? Mathf.Max(Reach, larva.ranged.keepDistance + 1) : Reach;
                    if (d.magnitude < reach || !larva.Alive) reachedAt[larva] = Time.time - start;
                    else larva.MarkPlayer(5);
                }
                yield return null;
            }
            foreach (var larva in hatched)
            {
                if (!larva) continue;
                var local = chamber.InverseTransformPoint(larva.Position);
                if (reachedAt.TryGetValue(larva, out float t)) report.AppendLine($"larva reached the player in {t:F1} s");
                else { failed++; report.AppendLine($"larva STUCK at ({local.x:F1}, {local.z:F1}), state {larva.State}"); }
            }
            Debug.Log("[Queen arena eggs] " + report);
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "Logs", "queen-eggs.txt"), report.ToString());
            Assert.That(failed, Is.EqualTo(0), report.ToString());
        }

        static string Prop(Collider col, Transform chamber)
        {
            var t = col.transform;
            while (t.parent && t.parent.name != "Props" && t.parent != chamber && !t.parent.name.StartsWith("Cell")) t = t.parent;
            return t.name;
        }

        /// <summary>
        /// To the mouth of the nearest anthill whose hill found room in its chunk (one may not: «no room for a dungeon
        /// entrance»), then down its passage.
        /// </summary>
        IEnumerator GoIn()
        {
            var site = streamer.Dungeons;
            Assert.That(streamer.NearestDungeonChunk(world.motor.transform.position, 24, out var first, out var centre), Is.True, "an anthill on the map");
            float size = streamer.Map.Rules.ChunkSize;
            var origin = centre - new Vector3(first.X * size, 0, first.Y * size);
            var here = streamer.CoordAt(world.motor.transform.position);
            var tried = new List<ChunkCoord>();
            DungeonEntrance entrance = null;
            for (int r = 0; r <= 24 && !entrance && tried.Count < 6; r++)
                for (int dx = -r; dx <= r && !entrance && tried.Count < 6; dx++)
                    for (int dy = -r; dy <= r && !entrance && tried.Count < 6; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                        var c = new ChunkCoord(here.X + dx, here.Y + dy);
                        if (streamer.Map.Chunk(c).Event != WorldEvents.Dungeon) continue;
                        tried.Add(c);
                        site.GoTo(c, origin + new Vector3(c.X * size, 0, c.Y * size));
                        yield return WaitFor(() => (entrance = DungeonEntrance.All.FirstOrDefault(e => e && (e.outside.position - world.motor.transform.position).sqrMagnitude < 4)) != null, 10);
                        if (!entrance) yield return new WaitForSeconds(1f);
                    }
            Assert.That(entrance, Is.Not.Null, "an anthill's mouth among " + string.Join(" ", tried));
            yield return new WaitForSeconds(1f);
            for (float s = 0; s <= 6.6f && !site.Underground; s += .5f) { Stand(entrance.passage, s, 0); yield return null; yield return null; }
            Assert.That(site.Underground, Is.True);
            for (float s = 6; s >= -1; s -= .5f) { Stand(site.Current.Passage, s, 180); yield return null; yield return null; }
            yield return new WaitForSeconds(.3f);
        }

        void Stand(Transform passage, float s, float yaw)
        {
            var at = passage.TransformPoint(new Vector3(0, .1f, s));
            world.motor.Teleport(at, passage.rotation * Quaternion.Euler(0, yaw, 0));
        }

        static void Invulnerable(bool on)
        {
            var cheats = Object.FindAnyObjectByType<CheatPowers>();
            if (cheats) cheats.SetInvulnerable(on);
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < until) yield return null;
        }
    }
}
#endif
