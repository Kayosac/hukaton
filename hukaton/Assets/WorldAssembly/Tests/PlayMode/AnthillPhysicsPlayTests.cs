#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Hakaton.Dungeons.Unity;
using Hakaton.Expeditions;
using Hakaton.Expeditions.Cards;
using Hakaton.Game;
using Hakaton.WorldAssembly.Unity;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.WorldAssembly.Tests
{
    /// <summary>
    /// The anthill's physics (Kayosac, 2026-12-06): powder barrels (never in the entrance chamber) go off from the
    /// machine-gun crew's bullets and take a rubble plug; a plug sinks under ten kicks or three to five blows of a recruited
    /// worker; mushrooms break like pumpkins, from a kick's blow, and a broken one frees the enemies' way.
    /// </summary>
    public sealed class AnthillPhysicsPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";
        GameLoop game;
        ExpeditionWorld world;
        WorldStreamer streamer;

        [UnitySetUp]
        public IEnumerator DepartIntoANewWorld()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(AnthillPhysicsPlayTests));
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
            SceneManager.SetActiveScene(SceneManager.CreateScene("Anthill physics teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
            DungeonProgress.Restore(false);
        }

        [UnityTest]
        public IEnumerator BarrelsKeepTheirRulesAndTheHeapGoesByBlastKickOrDigging()
        {
            var site = streamer.Dungeons;
            Invulnerable(true);
            yield return GoIn();
            var dungeon = site.Current;
            var barrels = site.Barrels();
            Debug.Log($"[Anthill] barrels: {barrels.Length} at {string.Join(", ", barrels.Select(b => b.transform.position))}");
            foreach (var b in barrels)
                Assert.That(Within(dungeon, dungeon.Plan.Entrance, b.transform.position), Is.False, "none in the entrance chamber");
            // Not all in the chambers: some stand or walk in the corridors (sentries, patrols, ambushes).
            const float S = Hakaton.Dungeons.DungeonPlan.CellSize;
            int inCorridors = 0, below = 0;
            foreach (var c in world.creatures)
            {
                if (!c || !c.transform.IsChildOf(dungeon.transform)) continue;
                below++;
                var local = dungeon.Built.InverseTransformPoint(c.transform.position);
                var cell = new Hakaton.Dungeons.Cell(Mathf.RoundToInt(local.x / S), Mathf.RoundToInt(local.z / S));
                if (dungeon.Plan.Cells.TryGetValue(cell, out var info) && info.Kind == Hakaton.Dungeons.CellKind.Corridor) inCorridors++;
            }
            Debug.Log($"[Anthill] creatures {below}, in corridors {inCorridors}");
            Assert.That(inCorridors, Is.GreaterThan(0), "some enemies are out in the corridors");
            var prefab = dungeon.kit.stashLocks.First(p => p && p.GetComponent<RubblePlug>());
            var marks = dungeon.Markers.Where(m => m.at && m.name.StartsWith("Spawn")).Select(m => m.at).ToArray();
            RubblePlug Plug(Transform at)
            {
                var plug = Object.Instantiate(prefab, at.position, at.rotation, dungeon.transform).GetComponent<RubblePlug>();
                plug.Init(world, dungeon.kit.debris, dungeon.kit.collapseDust, dungeon.kit.collapseCrash);
                return plug;
            }
            world.motor.Teleport(dungeon.Passage.position + Vector3.up * .1f, Quaternion.identity);

            // A barrel set off by the machine-gun crew's bullet takes the heap beside it.
            var blasted = Plug(marks[0]);
            var barrel = world.SpawnForOuting(dungeon.kit.powderBarrel, blasted.transform.position - blasted.transform.forward * 2.6f + Vector3.up * .3f, Quaternion.identity, dungeon.transform).GetComponent<PowderBarrel>();
            yield return new WaitForSeconds(.3f);
            Assert.That(barrel.Shot(barrel.Centre), Is.True, "a bullet lights it");
            yield return new WaitForSeconds(1f);
            Assert.That(barrel == null, Is.True, "it went off");
            Assert.That(blasted.Cleared, Is.True, "the blast took the heap");

            // Ten kicks: it sinks with every one, the tenth opens it.
            var kicked = Plug(marks[1 % marks.Length]);
            var heap = kicked.intact.transform;
            float height = heap.localScale.y;
            for (int k = 1; k < kicked.kicks; k++)
            {
                Assert.That(kicked.Kicked(kicked.Middle, kicked.transform.forward), Is.True);
                Assert.That(heap.localScale.y, Is.LessThan(height), $"kick {k}: lower");
                height = heap.localScale.y;
            }
            Assert.That(kicked.Cleared, Is.False, "nine kicks are not enough");
            Assert.That(kicked.Kicked(kicked.Middle, kicked.transform.forward), Is.True);
            Assert.That(kicked.Cleared, Is.True, "the tenth opens it");

            // A recruited worker's pick: three to five blows.
            var dug = Plug(marks[2 % marks.Length]);
            var worker = site.Creatures.First(c => c && c.name == "AntWorker");
            Assert.That(worker.digs, Is.True, "the worker ant digs");
            int blows = 0;
            while (!dug.Cleared && blows < 10) { dug.Dug(worker); blows++; }
            Assert.That(blows, Is.InRange(3, 5), "three to five blows");
        }

        [UnityTest]
        public IEnumerator AMushroomBreaksFromAKickAndFreesTheWay()
        {
            var site = streamer.Dungeons;
            Invulnerable(true);
            yield return GoIn();
            var dungeon = site.Current;
            var mushrooms = dungeon.GetComponentsInChildren<Breakable>(true).Where(b => b.name.StartsWith("AN37") || b.name.StartsWith("AN38")).ToArray();
            Debug.Log($"[Anthill] breakable: {dungeon.GetComponentsInChildren<Breakable>(true).Length}, mushrooms {mushrooms.Length}");
            Assert.That(mushrooms.Length, Is.GreaterThan(0), "the anthill's mushrooms break");
            Assert.That(mushrooms.All(m => m.kind && m.kind.name.StartsWith("Fungus") && m.kind.piecesInPlace && m.kind.shards.Length >= 4), Is.True, "they break into their own pieces");
            var mushroom = mushrooms.First();
            var col = mushroom.GetComponentInChildren<Collider>();
            yield return new WaitForSeconds(.6f);
            int before = dungeon.NavigationRefreshes;
            // The boot's blow on a fixed thing (PlayerKick: propSpeed 6).
            Assert.That(PropPhysics.HitFixed(col, col.bounds.center, Vector3.forward, 6), Is.True, "a kick breaks it");
            Assert.That(mushroom.Broken, Is.True);
            yield return WaitFor(() => dungeon.NavigationRefreshes > before, 2);
            Assert.That(dungeon.NavigationRefreshes, Is.GreaterThan(before), "the enemies' way is laid again without it");
        }

        IEnumerator GoIn()
        {
            var site = streamer.Dungeons;
            string note = streamer.GoToNearestDungeon();
            Assert.That(note, Does.StartWith("Иду"), note);
            DungeonEntrance entrance = null;
            yield return WaitFor(() => (entrance = DungeonEntrance.All.FirstOrDefault(e => e && (e.outside.position - world.motor.transform.position).sqrMagnitude < 4)) != null, 8);
            Assert.That(entrance, Is.Not.Null);
            yield return new WaitForSeconds(1f);
            for (float s = 0; s <= 6.6f && !site.Underground; s += .5f) { Stand(entrance.passage, s, 0); yield return null; yield return null; }
            Assert.That(site.Underground, Is.True);
            for (float s = 6; s >= -1; s -= .5f) { Stand(site.Current.Passage, s, 180); yield return null; yield return null; }
            yield return new WaitForSeconds(.3f);
        }

        static bool Within(DungeonBuilder dungeon, Hakaton.Dungeons.PlacedRoom room, Vector3 p)
        {
            var local = dungeon.Built.InverseTransformPoint(p);
            const float S = Hakaton.Dungeons.DungeonPlan.CellSize;
            return room.Cells.Contains(new Hakaton.Dungeons.Cell(Mathf.RoundToInt(local.x / S), Mathf.RoundToInt(local.z / S)));
        }

        static void Invulnerable(bool on)
        {
            var cheats = Object.FindAnyObjectByType<CheatPowers>();
            if (cheats) cheats.SetInvulnerable(on);
        }

        void Stand(Transform passage, float s, float yaw)
        {
            world.motor.Teleport(passage.TransformPoint(new Vector3(0, .1f, s)), passage.rotation * Quaternion.Euler(0, yaw, 0));
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < until) yield return null;
        }
    }
}
#endif
