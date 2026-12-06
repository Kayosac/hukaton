#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Hakaton.Dungeons.Unity;
using Hakaton.Expeditions;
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
    /// The story's small anthill (Kayosac, 2026-12-06): its prize chest pours the apron out lit by a beacon; once the apron
    /// is in the bag daylight comes down beside the chest, «Муравейник пройден!» is said, and walking into the light takes
    /// the player up to the hill's mouth, as after the Queen.
    /// </summary>
    public sealed class AnthillWayUpByPrizePlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";
        /// <summary>On: frames of the lit apron and the way up go to Logs/bridge (for a report).</summary>
        static readonly bool Shots = false;
        GameLoop game;
        ExpeditionWorld world;
        WorldStreamer streamer;

        [UnitySetUp]
        public IEnumerator DepartIntoANewWorld()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(AnthillWayUpByPrizePlayTests));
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
            SceneManager.SetActiveScene(SceneManager.CreateScene("Anthill way up teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
            DungeonProgress.Restore(false);
        }

        [UnityTest]
        public IEnumerator TheApronIsLitAndTakingItOpensTheWayUp()
        {
            var site = streamer.Dungeons;
            Invulnerable(true);
            Assert.That(DungeonProgress.KeepsakeDue, Is.True, "a new game: the apron is still in the anthill");
            DungeonEntrance entrance = null;
            yield return GoIn(e => entrance = e);
            var dungeon = site.Current;
            Assert.That(dungeon.Plan.Large, Is.False, "the story's anthill is the small one");
            Assert.That(dungeon.Exit, Is.Null, "the small anthill has no way up of its own");
            foreach (var c in site.Creatures) if (c && c.Alive) c.gameObject.SetActive(false);

            var prize = site.Chests.Single(c => c.tier && c.tier.displayName == "Сундук муравейника");
            Assert.That(prize.keepsake, Is.Not.Null, "the prize chest holds the apron");
            // Far enough that the apron is not pulled into the bag at once.
            var stand = prize.transform.position + prize.transform.forward * 5f; // behind it: finds spill out of its front (-z)
            world.motor.Teleport(stand + Vector3.up * .1f, Quaternion.LookRotation(Flat(prize.transform.position - stand)));
            yield return new WaitForSeconds(.3f);
            Assert.That(prize.Open(), Is.True);
            yield return WaitFor(() => prize.PaidOut, 8);
            Assert.That(prize.PaidOut, Is.True);
            var apron = prize.KeepsakeDrop;
            Assert.That(apron, Is.Not.Null, "the apron poured out");
            Debug.Log($"[Anthill way up] apron at {Flat(apron.transform.position - world.motor.transform.position).magnitude:F1} m, taken {apron.Taken}");
            yield return new WaitForSeconds(.3f);
            var beacon = Object.FindObjectsByType<KeepsakeBeacon>(FindObjectsSortMode.None).SingleOrDefault();
            Assert.That(beacon, Is.Not.Null, "the apron is lit");
            Assert.That(beacon.GetComponentsInChildren<Light>().Length, Is.EqualTo(2));
            Assert.That(dungeon.Exit, Is.Null, "no way up while the apron lies there");
            if (!apron.Taken)
            {
                Look(apron.transform.position);
                yield return Shot("anthill-apron-lit");
            }

            if (!apron.Taken) apron.PickUp(world.viewCamera.transform);
            yield return new WaitForSeconds(.6f);
            Assert.That(beacon == null, Is.True, "the beacon goes with the apron");
            Assert.That(dungeon.Exit, Is.Not.Null, "daylight comes down by the prize");
            Assert.That(dungeon.ExitOpen, Is.True);
            Assert.That(world.Notice, Is.EqualTo(DungeonSite.PrizeExitLine), "the anthill is said to be done");
            var exit = dungeon.Exit.position;
            Debug.Log($"[Anthill way up] chest {prize.transform.position}, exit {exit}, {Flat(exit - prize.transform.position).magnitude:F1} m from it");
            Assert.That(Flat(exit - prize.transform.position).magnitude, Is.InRange(2f, 4.5f), "a few steps from the chest");
            Assert.That(dungeon.Exit.GetComponentsInChildren<Light>().Any(l => l.gameObject.activeInHierarchy), Is.True, "lit");
            var back = Flat(stand - exit).normalized;
            world.motor.Teleport(exit + back * 5f + Vector3.up * .1f, Quaternion.LookRotation(-back));
            yield return new WaitForSeconds(.3f);
            Look(exit + Vector3.up * 1f);
            yield return Shot("anthill-way-up");

            // Walking into the light takes the player up, out before the hill's mouth.
            for (float d = 4.5f; d >= 0 && site.Underground; d -= .25f)
            {
                world.motor.Teleport(exit + back * d + Vector3.up * .1f, Quaternion.LookRotation(-back));
                yield return null; yield return null;
            }
            Assert.That(site.Underground, Is.False, "the light carried the player up");
            yield return new WaitForSeconds(.5f);
            float fromMouth = Flat(world.motor.transform.position - entrance.passage.position).magnitude;
            Debug.Log($"[Anthill way up] up at {fromMouth:F1} m from the mouth");
            Assert.That(fromMouth, Is.LessThan(6f), "out before this anthill's mouth");
        }

        void Look(Vector3 at)
        {
            var eye = world.viewCamera.transform.position;
            var dir = at - eye;
            float yaw = Quaternion.LookRotation(Flat(dir)).eulerAngles.y;
            float pitch = -Mathf.Atan2(dir.y, Flat(dir).magnitude) * Mathf.Rad2Deg;
            world.motor.Teleport(world.motor.transform.position, Quaternion.Euler(pitch, yaw, 0));
        }

        static IEnumerator Shot(string name)
        {
            if (!Shots) yield break;
            yield return new WaitForSeconds(.4f);
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            System.IO.File.WriteAllBytes($"Logs/bridge/{name}.png", tex.EncodeToPNG());
            Object.Destroy(tex);
        }

        IEnumerator GoIn(System.Action<DungeonEntrance> found)
        {
            var site = streamer.Dungeons;
            // A hill of its own a few steps ahead (the nearest one of the world may be hundreds of metres off, and
            // chunks stream only near the player), laid the way the world lays one.
            var body = world.motor.transform;
            var at = body.position + Flat(body.forward).normalized * 18f;
            if (Physics.Raycast(at + Vector3.up * 60, Vector3.down, out var ground, 120, ~(1 << 2 | 1 << 4), QueryTriggerInteraction.Ignore)) at = ground.point;
            var mound = Object.Instantiate(streamer.content.dungeonEntrance, at, Quaternion.LookRotation(-Flat(body.forward)));
            mound.name = streamer.content.dungeonEntrance.name;
            mound.site = site;
            mound.coord = new ChunkCoord(9999, 9999);
            mound.seed = 12345;
            mound.Lay(streamer.content.anthillKit);
            Physics.SyncTransforms();
            yield return null;
            world.motor.Teleport(mound.outside.position + Vector3.up * .1f, mound.outside.rotation);
            yield return null; yield return null;
            var entrance = mound;
            Debug.Log($"[Anthill way up] hill laid at {at}");
            Assert.That(entrance, Is.Not.Null, "the player stands before a hill's mouth");
            found(entrance);
            yield return new WaitForSeconds(1f);
            for (float s = 0; s <= 6.6f && !site.Underground; s += .5f) { Stand(entrance.passage, s, 0); yield return null; yield return null; }
            Assert.That(site.Underground, Is.True);
            for (float s = 6; s >= -1; s -= .5f) { Stand(site.Current.Passage, s, 180); yield return null; yield return null; }
            yield return new WaitForSeconds(.3f);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v.sqrMagnitude > 1e-4f ? v : Vector3.forward; }

        static void Invulnerable(bool on)
        {
            var cheats = Object.FindAnyObjectByType<CheatPowers>();
            if (cheats) cheats.SetInvulnerable(on);
        }

        void Stand(Transform passage, float s, float yaw)
        {
            var at = passage.TransformPoint(new Vector3(0, .1f, s));
            world.motor.Teleport(at, passage.rotation * Quaternion.Euler(0, yaw, 0));
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < until) yield return null;
        }
    }
}
#endif
