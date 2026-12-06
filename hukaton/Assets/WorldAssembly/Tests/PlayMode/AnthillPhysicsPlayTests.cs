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
    /// The anthill's physics (Kayosac, 2026-12-06): powder barrels stand where they have a use (by the machine-gun nest,
    /// by every rubble plug) and their blast takes a plug; mushrooms break like pumpkins, from a kick's blow, and a broken
    /// one frees the enemies' way.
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
        public IEnumerator BarrelsStandWhereTheyServeAndABlastTakesARubblePlug()
        {
            var site = streamer.Dungeons;
            Invulnerable(true);
            yield return GoIn();
            var dungeon = site.Current;
            var barrels = site.Barrels();
            Debug.Log($"[Anthill] barrels: {barrels.Length} at {string.Join(", ", barrels.Select(b => b.transform.position))}");
            var nest = dungeon.Markers.FirstOrDefault(m => m.name == "Spawn MachineGun").at;
            Assert.That(nest, Is.Not.Null, "the small anthill has its machine-gun nest");
            Assert.That(barrels.Any(b => Vector3.Distance(b.transform.position, nest.position) < 3.5f), Is.True, "a barrel by the nest");
            var entrance = dungeon.Plan.Entrance;
            foreach (var b in barrels)
                Assert.That(Within(dungeon, entrance, b.transform.position), Is.False, "none in the entrance chamber");

            // A plug: the anthill's own, or one laid here beside a barrel.
            var plug = site.StashLocks.OfType<RubblePlug>().FirstOrDefault();
            PowderBarrel barrel;
            if (plug)
            {
                var middle = plug.transform.position + Vector3.up * 1.2f;
                barrel = barrels.OrderBy(b => (b.Centre - middle).sqrMagnitude).First();
                Assert.That(Vector3.Distance(barrel.Centre, middle), Is.LessThan(barrel.Numbers.radius + plug.blastSlack), "a barrel stands by every plug");
            }
            else
            {
                barrel = barrels.First();
                var prefab = dungeon.kit.stashLocks.First(p => p && p.GetComponent<RubblePlug>());
                plug = Object.Instantiate(prefab, barrel.transform.position + Vector3.forward * 2.5f, Quaternion.identity, dungeon.transform).GetComponent<RubblePlug>();
                plug.Init(world, dungeon.kit.debris, dungeon.kit.collapseDust, dungeon.kit.collapseCrash);
                Debug.Log("[Anthill] no plug in this anthill: one laid beside a barrel");
            }
            Assert.That(plug.Cleared, Is.False);
            world.motor.Teleport(dungeon.Passage.position + Vector3.up * .1f, Quaternion.identity);
            yield return null;
            Assert.That(barrel.Ignite(IgnitionSource.Fire, barrel.Centre), Is.True, "fire lights it");
            yield return new WaitForSeconds(1f);
            Assert.That(barrel == null, Is.True, "it went off");
            Assert.That(plug.Cleared, Is.True, "the blast took the plug");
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
            Assert.That(mushrooms.All(m => m.kind && m.kind.name == "Mushroom"), Is.True);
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
