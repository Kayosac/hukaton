#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using Hakaton.Tutorial;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hakaton.Game.Tests
{
    /// <summary>
    /// The glow on what to do next in the shop: the free display place, then the counter in the goblin's lesson;
    /// nothing while he talks; the curtain, then the rope, while the goblin's card is the goal. A lit thing gets its
    /// own look back when the glow moves on.
    /// The save goes to a temporary folder of the test (GameSaveFolder): the player's own files are never touched.
    /// </summary>
    public sealed class ShopMarkersPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";
        /// <summary>Frames of every glow for a look by eye, kept only when the switch file is there (never in normal runs).</summary>
        const string ShotFolder = "Logs/marker-shots", ShotSwitch = "Logs/marker-shots.on";

        [UnitySetUp]
        public IEnumerator LoadTheGameWithAFreshSave()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(ShopMarkersPlayTests));
            MainMenu.SkipNextLaunch = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return WaitFor(() => Object.FindAnyObjectByType<GameLoop>()?.Ready == true, 5);
        }

        [UnityTearDown]
        public IEnumerator RestoreThePlayersSave()
        {
            SceneManager.SetActiveScene(SceneManager.CreateScene("Shop markers teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
        }

        [UnityTest]
        public IEnumerator TheGlowLeadsThroughTheLessonAndToTheGoblin()
        {
            var game = Object.FindAnyObjectByType<GameLoop>();
            var markers = game.GetComponent<ShopMarkers>();
            Assert.That(markers, Is.Not.Null, "Added to the game on its own.");
            var tutorial = game.tutorial;
            var session = game.trade.Session;
            game.SkipTutorial();
            for (int i = 0; i < session.Slots.Count; i++) if (session.Slots[i] != null) session.RemoveItem(i);
            game.trade.RefreshPresentation();

            tutorial.Begin();
            yield return null;
            yield return null;
            Assert.That(markers.Current, Is.EqualTo(ShopMarkers.Target.None), "Nothing while the goblin talks.");
            for (int i = 0; i < 20 && tutorial.Stage == ShopTutorialStage.Arrival; i++) { tutorial.Continue(); yield return null; yield return null; }
            Assert.That(tutorial.Stage, Is.EqualTo(ShopTutorialStage.Stocking));
            yield return WaitFor(() => markers.Current == ShopMarkers.Target.DisplaySlot, 2);
            Assert.That(markers.Current, Is.EqualTo(ShopMarkers.Target.DisplaySlot));
            var slot = game.trade.World.SlotRenderers[0];
            Assert.That(markers.Lit, Is.EquivalentTo(new[] { slot }), "The first free place glows.");
            yield return Shot(game, markers, "1-slot");

            while (session.Inventory.Count > 0 && session.Slots.Any(s => s == null))
                Assert.That(session.PlaceItem(0, session.Slots.ToList().FindIndex(s => s == null)), Is.True);
            game.trade.RefreshPresentation();
            // The goblin's «open the shop» line first, then the counter.
            for (int i = 0; i < 30 && tutorial.Stage == ShopTutorialStage.Stocking; i++) { tutorial.Continue(); yield return null; yield return null; }
            yield return WaitFor(() => markers.Current == ShopMarkers.Target.Counter, 2);
            Assert.That(markers.Current, Is.EqualTo(ShopMarkers.Target.Counter));
            Assert.That(markers.Lit, Is.Not.Empty);
            Assert.That(slot.HasPropertyBlock(), Is.False, "The display place has its own look back.");
            yield return Shot(game, markers, "2-counter");

            tutorial.Skip();
            yield return null;
            Assert.That(game.CurrentGoal, Is.EqualTo(MainGoal.GoblinCard));
            yield return WaitFor(() => markers.Current == ShopMarkers.Target.Curtain, 2);
            Assert.That(markers.Current, Is.EqualTo(ShopMarkers.Target.Curtain), "From the shop: the curtain.");
            Assert.That(markers.Lit, Is.Not.Empty);
            yield return Shot(game, markers, "3-curtain");

            var rig = game.services.goblin;
            var motor = game.player;
            // In the backroom, a step from the rope towards the curtain: near enough to see it whole.
            var cloth = Object.FindAnyObjectByType<Hakaton.Trading.Unity.BackroomCurtain>();
            Vector3 handle = new Vector3(rig.pullHandle.position.x, motor.transform.position.y, rig.pullHandle.position.z);
            Vector3 back = cloth ? Vector3.ProjectOnPlane(cloth.transform.position - handle, Vector3.up) : Vector3.zero;
            motor.TeleportKeepingVelocity(handle + (back.sqrMagnitude > .01f ? back.normalized * Mathf.Min(1f, back.magnitude * .6f) : Vector3.zero));
            yield return null;
            yield return WaitFor(() => markers.Current == ShopMarkers.Target.Rope, 2);
            Assert.That(markers.Current, Is.EqualTo(ShopMarkers.Target.Rope), "In the backroom: the rope.");
            Assert.That(markers.Lit, Is.Not.Empty);
            yield return Shot(game, markers, "4-rope");
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>A frame through the player's own eyes, looking at what glows (only with <see cref="ShotSwitch"/>).</summary>
        static IEnumerator Shot(GameLoop game, ShopMarkers markers, string name)
        {
            if (!File.Exists(ShotSwitch)) yield break;
            var main = game.trade.World.ViewCamera;
            var view = game.player.GetComponentInChildren<Hakaton.Character.FirstPersonView>();
            var bounds = markers.Lit[0].bounds;
            foreach (var r in markers.Lit) bounds.Encapsulate(r.bounds);
            if (view) view.ResetPose(Quaternion.LookRotation(bounds.center - main.transform.position));
            yield return WaitFor(() => false, 1f);
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            Directory.CreateDirectory(ShotFolder);
            File.WriteAllBytes(Path.Combine(ShotFolder, name + ".png"), tex.EncodeToPNG());
            string parts = string.Join(" | ", markers.Lit.Select(r => $"{r.GetType().Name} {r.name} mat={(r.sharedMaterial ? r.sharedMaterial.shader.name : "null")}"));
            File.AppendAllText(Path.Combine(ShotFolder, "shots.txt"), $"{name} target={markers.Current} cam={main.transform.position:F2} lit: {parts}\n");
            Object.Destroy(tex);
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < until) yield return null;
        }
    }
}
#endif
