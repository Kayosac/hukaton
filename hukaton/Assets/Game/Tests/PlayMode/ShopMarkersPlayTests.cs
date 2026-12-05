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
    /// The diamond over what to do next in the shop: the free display place, then the counter in the goblin's lesson;
    /// nothing while he talks; the curtain, then the rope, while the goblin's card is the goal.
    /// The save goes to a temporary folder of the test (GameSaveFolder): the player's own files are never touched.
    /// </summary>
    public sealed class ShopMarkersPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";
        /// <summary>Frames of every marker for a look by eye, kept only when the switch file is there (never in normal runs).</summary>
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
        public IEnumerator TheDiamondLeadsThroughTheLessonAndToTheGoblin()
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
            yield return WaitFor(() => markers.Visible, 2);
            Assert.That(markers.Current, Is.EqualTo(ShopMarkers.Target.DisplaySlot));
            Assert.That(Vector3.Distance(markers.Spot, game.trade.World.SlotAnchors[0].position), Is.LessThan(.7f), "Over the first free place.");
            yield return Shot(game, markers, "1-slot");

            while (session.Inventory.Count > 0 && session.Slots.Any(s => s == null))
                Assert.That(session.PlaceItem(0, session.Slots.ToList().FindIndex(s => s == null)), Is.True);
            game.trade.RefreshPresentation();
            // The goblin's «open the shop» line first, then the counter.
            for (int i = 0; i < 30 && tutorial.Stage == ShopTutorialStage.Stocking; i++) { tutorial.Continue(); yield return null; yield return null; }
            yield return WaitFor(() => markers.Current == ShopMarkers.Target.Counter, 2);
            Assert.That(markers.Current, Is.EqualTo(ShopMarkers.Target.Counter));
            yield return Shot(game, markers, "2-counter");

            tutorial.Skip();
            yield return null;
            Assert.That(game.CurrentGoal, Is.EqualTo(MainGoal.GoblinCard));
            yield return WaitFor(() => markers.Current == ShopMarkers.Target.Curtain, 2);
            Assert.That(markers.Current, Is.EqualTo(ShopMarkers.Target.Curtain), "From the shop: to the curtain.");
            var entrance = GameObject.Find("Curtained Backroom Entrance").transform.position;
            yield return Shot(game, markers, "3-curtain", entrance + (game.trade.World.CounterPose.position - entrance) * 1.6f);

            var rig = game.services.goblin;
            var motor = game.player;
            motor.TeleportKeepingVelocity(new Vector3(rig.pullHandle.position.x, motor.transform.position.y, rig.pullHandle.position.z));
            yield return null;
            yield return WaitFor(() => markers.Current == ShopMarkers.Target.Rope, 2);
            Assert.That(markers.Current, Is.EqualTo(ShopMarkers.Target.Rope), "In the backroom: to the rope.");
            var curtain = GameObject.Find("Curtained Backroom Entrance");
            yield return Shot(game, markers, "4-rope", curtain ? curtain.transform.position : (Vector3?)null);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>A frame through the player's own eyes from a little way off, looking at the diamond (only with <see cref="ShotSwitch"/>).</summary>
        static IEnumerator Shot(GameLoop game, ShopMarkers markers, string name, Vector3? from = null)
        {
            if (!File.Exists(ShotSwitch)) yield break;
            Vector3 back = game.player.transform.position;
            var main = game.trade.World.ViewCamera;
            var view = game.player.GetComponentInChildren<Hakaton.Character.FirstPersonView>();
            Vector3 eye = main.transform.position, feet = game.player.transform.position;
            // Stand between the diamond and a point on the same side of the walls (the counter, or the curtain in the backroom).
            Vector3 anchor = from ?? game.trade.World.CounterPose.position;
            Vector3 flat = anchor - markers.Spot;
            flat.y = 0;
            Vector3 stand = new Vector3(markers.Spot.x, feet.y, markers.Spot.z) + flat.normalized * Mathf.Min(2.2f, flat.magnitude * .8f);
            game.player.TeleportKeepingVelocity(stand);
            yield return null;
            if (view) view.ResetPose(Quaternion.LookRotation(markers.Spot - (stand + (eye - feet))));
            yield return WaitFor(() => false, .7f);
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            Directory.CreateDirectory(ShotFolder);
            File.WriteAllBytes(Path.Combine(ShotFolder, name + ".png"), tex.EncodeToPNG());
            var parts = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.transform.parent && r.transform.parent.name == "Shop marker").ToArray();
            string info = string.Join(" | ", parts.Select(r => $"{r.name} on={r.gameObject.activeInHierarchy} layer={r.gameObject.layer} b={r.bounds.center:F2}/{r.bounds.size:F2} mat={(r.sharedMaterial ? r.sharedMaterial.shader.name : "null")}"));
            var rig = game.services.goblin;
            string ropeInfo = string.Join(" ; ", Object.FindObjectsByType<Hakaton.ShopBlockout.ShopInteractionTarget>(FindObjectsSortMode.None)
                .Select(t => $"{t.kind}:{string.Join(",", t.GetComponentsInChildren<Collider>().Select(c => c.bounds.center.ToString("F2") + "/" + c.bounds.size.ToString("F2")))}"));
            string handleInfo = string.Join(",", rig.pullHandle.GetComponentsInChildren<Renderer>().Select(r => r.name + r.bounds.center.ToString("F2") + "/" + r.bounds.size.ToString("F2")));
            var hits = Physics.RaycastAll(main.transform.position, markers.Spot - main.transform.position, Vector3.Distance(main.transform.position, markers.Spot), ~0, QueryTriggerInteraction.Collide);
            info += " || between " + string.Join(",", hits.Select(h => h.collider.name + "@" + h.distance.ToString("F2")));
            var near = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.enabled && r.bounds.Contains(markers.Spot) && r.transform.parent?.name != "Shop marker").Select(r => r.name);
            info += " || around " + string.Join(",", near);
            info += " || targets " + ropeInfo + " || handle " + rig.pullHandle.position.ToString("F2") + " " + handleInfo;
            File.AppendAllText(Path.Combine(ShotFolder, "shots.txt"), $"{name} target={markers.Current} visible={markers.Visible} spot={markers.Spot:F2} cam={main.transform.position:F2} mask={main.cullingMask} rt={main.targetTexture} {info}\n");
            Object.Destroy(tex);
            game.player.TeleportKeepingVelocity(back);
            yield return null;
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < until) yield return null;
        }
    }
}
#endif
