#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Hakaton.Decks;
using Hakaton.Decks.Unity;
using Hakaton.Dungeons.Unity;
using Hakaton.Expeditions;
using Hakaton.Expeditions.Cards;
using Hakaton.Game;
using Hakaton.WorldAssembly.Unity;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.WorldAssembly.Tests
{
    /// <summary>
    /// A prop of the anthill burnt to ash is out of the enemies' way too: the navigation is built again without it
    /// (DungeonSite watches the dungeon's burnables, <see cref="DungeonBuilder.RefreshNavigation"/>).
    /// </summary>
    public sealed class AnthillAshesNavigationPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";
        GameLoop game;
        ExpeditionWorld world;
        WorldStreamer streamer;

        [UnitySetUp]
        public IEnumerator DepartIntoANewWorld()
        {
            // The save lives in a temporary folder of this test: the player's own files are never read or touched.
            GameSaveFolder.UseTemporaryForTests(nameof(AnthillAshesNavigationPlayTests));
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
            SceneManager.SetActiveScene(SceneManager.CreateScene("Anthill ashes teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
        }

        [UnityTest]
        public IEnumerator TheWayRunsThroughWhereTheTimberPropBurnt()
        {
            var site = streamer.Dungeons;
            var cheats = Object.FindAnyObjectByType<CheatPowers>();
            if (cheats) cheats.SetInvulnerable(true);
            var rain = streamer.GetComponent<WorldRain>();
            if (rain) rain.enabled = false;
            string note = streamer.GoToNearestDungeon();
            Assert.That(note, Does.StartWith("Иду"), note);
            DungeonEntrance entrance = null;
            yield return WaitFor(() => (entrance = DungeonEntrance.All.FirstOrDefault(e => e && (e.outside.position - world.motor.transform.position).sqrMagnitude < 4)) != null, 8);
            Assert.That(entrance, Is.Not.Null);
            yield return new WaitForSeconds(1f);
            for (float s = 0; s <= 6.6f && !site.Underground; s += .5f)
            {
                Stand(entrance.passage, s, 0);
                yield return null; yield return null;
            }
            Assert.That(site.Underground, Is.True);
            var dungeon = site.Current;
            for (float s = 6; s >= -1; s -= .5f)
            {
                Stand(dungeon.Passage, s, 180);
                yield return null; yield return null;
            }
            yield return null;

            var chamber = dungeon.Chambers[dungeon.Plan.Entrance.Index];
            var frame = chamber.transform;
            var timber = chamber.GetComponentsInChildren<Hakaton.OldApiary.Burnable>().First(b => b.name.StartsWith("AN14_TimberProp"));
            var colliders = timber.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger && c.enabled).ToArray();
            Assert.That(colliders, Is.Not.Empty);
            Bounds box = default;
            bool first = true;
            foreach (var c in colliders)
                foreach (var corner in Corners(c.bounds))
                {
                    var local = frame.InverseTransformPoint(corner);
                    if (first) { box = new Bounds(local, Vector3.zero); first = false; } else box.Encapsulate(local);
                }
            Assert.That(NavMesh.SamplePosition(frame.TransformPoint(new Vector3(box.center.x, 0, box.min.z - 2.5f)), out var from, 1.2f, NavMesh.AllAreas), Is.True, "room before the timber prop");
            Assert.That(NavMesh.SamplePosition(frame.TransformPoint(new Vector3(box.center.x, 0, box.max.z + 2.5f)), out var to, 1.2f, NavMesh.AllAreas), Is.True, "room behind the timber prop");
            var under = frame.TransformPoint(new Vector3(box.center.x, 0, box.center.z));
            float straight = Flat(to.position - from.position).magnitude;
            float before = Way(from.position, to.position);
            bool standingBefore = NavMesh.SamplePosition(under, out _, .2f, NavMesh.AllAreas);
            Debug.Log($"[Anthill ashes] before: way {before:F2} m for {straight:F2} m straight, floor under the prop walkable {standingBefore}");
            Assert.That(standingBefore, Is.False, "while it stands, the floor under the timber prop is out of the way");
            Assert.That(before, Is.GreaterThan(straight + .3f), "while it stands, the way goes round it");

            var fire = world.workshop.config.Find("fire");
            var col = colliders[0];
            var eye = col.bounds.center + frame.forward * 3 + Vector3.up;
            world.ApplyImpact(null, fire, col, col.ClosestPoint(eye), (eye - col.bounds.center).normalized, (col.bounds.center - eye).normalized * 18, eye);
            yield return null;
            Assert.That(streamer.fire.Touched(timber), Is.True, "fire takes the timber prop");
            int refreshes = dungeon.NavigationRefreshes;
            yield return WaitFor(() => timber.GetComponentsInChildren<Collider>().All(c => !c.enabled || c.isTrigger), timber.seconds + 3);
            Assert.That(timber.GetComponentsInChildren<Collider>().Any(c => c.enabled && !c.isTrigger), Is.False, "burnt, it stops nobody");
            yield return WaitFor(() => dungeon.NavigationRefreshes > refreshes && !dungeon.RefreshingNavigation, 3);
            Assert.That(dungeon.NavigationRefreshes, Is.GreaterThan(refreshes), "the navigation was built again");
            float after = Way(from.position, to.position);
            bool standingAfter = NavMesh.SamplePosition(under, out _, .2f, NavMesh.AllAreas);
            Debug.Log($"[Anthill ashes] after: way {after:F2} m for {straight:F2} m straight, floor under the prop walkable {standingAfter}");
            Assert.That(standingAfter, Is.True, "the floor where it stood is open");
            Assert.That(after, Is.LessThan(straight + .3f), "the way runs straight through where it stood");
            if (cheats) cheats.SetInvulnerable(false);
        }

        static float Way(Vector3 a, Vector3 b)
        {
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(a, b, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) return float.PositiveInfinity;
            float length = 0;
            for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            return length;
        }

        static Vector3[] Corners(Bounds b)
        {
            var corners = new Vector3[8];
            for (int c = 0; c < 8; c++)
                corners[c] = b.center + Vector3.Scale(b.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
            return corners;
        }

        void Stand(Transform passage, float s, float yaw)
        {
            var at = passage.TransformPoint(new Vector3(0, .1f, s));
            world.motor.Teleport(at, passage.rotation * Quaternion.Euler(0, yaw, 0));
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < until) yield return null;
        }
    }
}
#endif
