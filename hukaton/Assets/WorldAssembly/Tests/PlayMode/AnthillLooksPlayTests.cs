#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
    /// How the anthill looks (Kayosac, 2026-12-06): wall dressing (wall fungi, roots, resin, lantern brackets) sits on the
    /// earth wall, not in the air before it. Photographs the hill round about and the dressing into Logs/anthill-looks.
    /// </summary>
    public sealed class AnthillLooksPlayTests
    {
        const string ScenePath = "Assets/Game/Scenes/Hakaton.unity";
        static readonly string[] WallDressing = { "AN39_WallFungi", "AN12_WallRoot", "AN35_ResinPatch", "FA_PR03_LanternBracket" };
        string shots;
        GameLoop game;
        ExpeditionWorld world;
        WorldStreamer streamer;
        Camera cam;
        RenderTexture rt;

        [UnitySetUp]
        public IEnumerator DepartIntoANewWorld()
        {
            GameSaveFolder.UseTemporaryForTests(nameof(AnthillLooksPlayTests));
            shots = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "anthill-looks");
            Directory.CreateDirectory(shots);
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
            if (cam) Object.Destroy(cam.gameObject);
            if (rt) rt.Release();
            SceneManager.SetActiveScene(SceneManager.CreateScene("Anthill looks teardown"));
            var gameScene = SceneManager.GetSceneByPath(ScenePath);
            if (gameScene.isLoaded) yield return SceneManager.UnloadSceneAsync(gameScene);
            GameSaveFolder.EndTemporaryForTests();
        }

        [UnityTest]
        public IEnumerator TheWallDressingSitsOnTheWall()
        {
            var site = streamer.Dungeons;
            Invulnerable(true);
            string note = streamer.GoToNearestDungeon();
            Assert.That(note, Does.StartWith("Иду"), note);
            DungeonEntrance entrance = null;
            yield return WaitFor(() => (entrance = DungeonEntrance.All.FirstOrDefault(e => e && (e.outside.position - world.motor.transform.position).sqrMagnitude < 4)) != null, 8);
            Assert.That(entrance, Is.Not.Null);
            yield return new WaitForSeconds(1.5f);
            var hill = entrance.passage.TransformPoint(new Vector3(0, 2, 5));
            for (int i = 0; i < 8; i++)
            {
                var eye = hill + Quaternion.Euler(0, i * 45, 0) * (entrance.passage.rotation * new Vector3(0, 1.5f, -15));
                yield return Shot($"hill-{i * 45:000}", eye, hill);
            }
            yield return Shot("hill-top", hill + entrance.passage.rotation * new Vector3(0, 16, -9), hill);
            yield return Shot("hill-mouth", entrance.passage.TransformPoint(new Vector3(2.5f, 1.7f, -6)), entrance.passage.TransformPoint(new Vector3(0, 1.5f, 4)));

            for (float s = 0; s <= 6.6f && !site.Underground; s += .5f) { Stand(entrance.passage, s, 0); yield return null; yield return null; }
            Assert.That(site.Underground, Is.True);
            for (float s = 6; s >= -1; s -= .5f) { Stand(site.Current.Passage, s, 180); yield return null; yield return null; }
            yield return new WaitForSeconds(.5f);
            var dungeon = site.Current;
            // Everything drawn (the culling hides far cells, and a hidden renderer has no bounds to measure).
            var culling = dungeon.GetComponent<DungeonCulling>();
            if (culling) culling.enabled = false;
            foreach (var r in dungeon.Built.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
            Physics.SyncTransforms();

            var report = new StringBuilder();
            var props = dungeon.Built.GetComponentsInChildren<Transform>().Where(t => WallDressing.Any(n => t.name.StartsWith(n)) && t.parent && !WallDressing.Any(n => t.parent.name.StartsWith(n))).ToList();
            float worst = 0;
            int shot = 0;
            var shotKinds = new Dictionary<string, int>();
            foreach (var p in props)
            {
                float gap = Gap(p, out float height);
                worst = Mathf.Max(worst, gap);
                string kind = WallDressing.First(n => p.name.StartsWith(n));
                report.AppendLine($"{kind} at {p.position} gap {gap:F2} m (at {height:F1} m)");
                shotKinds.TryGetValue(kind, out int k);
                if (k < 2 && shot < 8)
                {
                    shotKinds[kind] = k + 1;
                    var look = p.position + Vector3.up * height;
                    yield return Shot($"wall-{shot++}-{kind}", look + p.forward * 2.2f + p.right * 1.6f + Vector3.up * .3f, look);
                }
            }
            // Chains hang from the ceiling itself.
            foreach (var chain in dungeon.Built.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("AN30_Chain") && t.parent && !t.parent.name.StartsWith("AN30")))
            {
                var bb = new Bounds(chain.position, Vector3.zero);
                bool any = false;
                foreach (var r in chain.GetComponentsInChildren<Renderer>()) { if (!any) bb = r.bounds; else bb.Encapsulate(r.bounds); any = true; }
                var from = new Vector3(bb.center.x, bb.max.y - .3f, bb.center.z);
                float up = 9;
                foreach (var hit in Physics.RaycastAll(from, Vector3.up, 9, ~0, QueryTriggerInteraction.Ignore))
                    if (!hit.collider.transform.IsChildOf(chain)) up = Mathf.Min(up, hit.distance);
                float gap = up - .3f;
                worst = Mathf.Max(worst, gap);
                report.AppendLine($"AN30_Chain at {chain.position} gap {gap:F2} m above");
                float floorY = Physics.Raycast(new Vector3(bb.center.x, bb.min.y - .05f, bb.center.z), Vector3.down, out var ground, 9, ~0, QueryTriggerInteraction.Ignore) ? ground.point.y : bb.min.y - 2;
                if (shot < 10) yield return Shot($"ceiling-{shot++}-chain", new Vector3(bb.center.x + 2.2f, floorY + 1.6f, bb.center.z + 2.2f), from);
            }
            File.WriteAllText(Path.Combine(shots, "gaps.txt"), report.ToString());
            Debug.Log($"[Anthill looks] {props.Count} wall props, worst gap {worst:F2} m\n{report}");
            Assert.That(props.Count, Is.GreaterThan(0));
            Assert.That(worst, Is.LessThan(.12f), "wall dressing sits on the wall, chains hang from the ceiling");
        }

        /// <summary>
        /// Air between the prop's back (its renderers' bounds) and the earth wall behind it, m, at the height of the middle
        /// of the prop: a ray from before the prop straight back onto the shell.
        /// </summary>
        static float Gap(Transform prop, out float height)
        {
            float back = float.MaxValue, low = float.MaxValue, high = float.MinValue;
            var outward = -prop.forward;
            foreach (var r in prop.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                var bb = r.bounds;
                back = Mathf.Min(back, -Vector3.Dot(bb.center - prop.position, outward) - Vector3.Dot(bb.extents, new Vector3(Mathf.Abs(outward.x), Mathf.Abs(outward.y), Mathf.Abs(outward.z))));
                low = Mathf.Min(low, bb.min.y - prop.position.y);
                high = Mathf.Max(high, bb.max.y - prop.position.y);
            }
            height = (low + high) * .5f;
            if (back == float.MaxValue) return 0;
            var from = prop.position + Vector3.up * height + prop.forward * 1.5f;
            float wall = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(from, -prop.forward, 6, ~0, QueryTriggerInteraction.Ignore))
                if (!hit.collider.transform.IsChildOf(prop) && !hit.collider.GetComponentInParent<WorldCreature>() && !hit.collider.GetComponentInParent<CharacterController>())
                    wall = Mathf.Min(wall, hit.distance);
            if (wall == float.MaxValue) return 9;
            return back - (1.5f - wall);
        }

        IEnumerator Shot(string name, Vector3 eye, Vector3 at)
        {
            yield return new WaitForEndOfFrame();
            if (!cam)
            {
                cam = new GameObject("Looks camera").AddComponent<Camera>();
                if (Camera.main) cam.CopyFrom(Camera.main);
                cam.nearClipPlane = .05f;
                cam.fieldOfView = 60;
                rt = new RenderTexture(1280, 720, 24);
                cam.targetTexture = rt;
                cam.enabled = false;
            }
            cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye));
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(shots, name + ".png"), tex.EncodeToPNG());
            Object.Destroy(tex);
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
