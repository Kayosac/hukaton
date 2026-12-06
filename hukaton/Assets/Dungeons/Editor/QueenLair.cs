// Authoring aid (2026-12-06, Kayosac: «комната матки пиздец скучно выглядит»): dresses the Queen's chamber prefab with
// brood, fungi, tribute and root columns, and photographs the chamber in a throw-away dungeon (Logs/queen-lair).
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Hakaton.Dungeons.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Hakaton.Dungeons.EditorTools
{
    static class QueenLair
    {
        const string ChamberPath = "Assets/Dungeons/Anthill/Chambers/anthill-queen.prefab";
        const string Tag = " lair";

        static GameObject P(string name)
        {
            var path = AssetDatabase.FindAssets(name + " t:Prefab", new[] { "Assets/AnthillArt/Prefabs", "Assets/ForestArt/Prefabs" })
                .Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name);
            return path == null ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        // Chamber frame: cells 0..4 at 4 m, middles x/z 0..16 (walls at -2 and 18), the door south at x 8, the Queen's
        // bed at (8, 11.5), the way out under the arch at (8, 16) (its cell, x 6..10 z 14..18, stays clear). Small props
        // (PropFootprint.Underfoot: eggs, nests, glow clusters, bowls, seeds, wall fungi) stop no one and may stand thick
        // anywhere off the middle; the big ones (columns, mounds, lantern mushrooms) only where they leave the ways along
        // the walls and round the bed open (QueenLair.Nav checks it).
        static readonly (string prefab, Vector3 at, float yaw, float scale)[] Dressing =
        {
            // Root columns: the hall is no box, the fight has something to go round.
            // Earth hummocks in the back corners, lantern mushrooms flanking the arch.
            ("AN41_CompostMound", new Vector3(-1f, 0, 17.4f), 20, .8f),
            ("AN41_CompostMound", new Vector3(17f, 0, 17.4f), -30, .8f),
            ("AN37_LanternMushroom", new Vector3(5.2f, 0, 16.8f), 60, 1f),
            ("AN37_LanternMushroom", new Vector3(10.8f, 0, 16.8f), 200, 1f),
            // Brood everywhere along the walls and round the bed: nests with clutches, clutches, loose eggs.
            ("AN32_LeafNest", new Vector3(-.6f, 0, 8.6f), 100, 1),
            ("AN31_EggClutch", new Vector3(-.6f, .12f, 8.6f), 10, .9f),
            ("AN32_LeafNest", new Vector3(16.6f, 0, 8.6f), 260, 1),
            ("AN31_EggClutch", new Vector3(16.6f, .12f, 8.6f), 200, .9f),
            ("AN32_LeafNest", new Vector3(.6f, 0, 16f), 30, 1.1f),
            ("AN31_EggClutch", new Vector3(.6f, .12f, 16f), 80, 1),
            ("AN32_LeafNest", new Vector3(15.4f, 0, 16f), 210, 1.1f),
            ("AN31_EggClutch", new Vector3(15.4f, .12f, 16f), 300, 1),
            ("AN32_LeafNest", new Vector3(5.4f, 0, 12.8f), 100, .9f),
            ("AN31_EggClutch", new Vector3(5.4f, .12f, 12.8f), 10, .8f),
            ("AN32_LeafNest", new Vector3(10.6f, 0, 12.8f), 260, .9f),
            ("AN31_EggClutch", new Vector3(10.6f, .12f, 12.8f), 200, .8f),
            ("AN31_EggClutch", new Vector3(-.9f, 0, 1.9f), 60, .8f),
            ("AN31_EggClutch", new Vector3(16.9f, 0, 1.9f), 150, .8f),
            ("AN31_EggClutch", new Vector3(-1f, 0, 12.6f), 20, .8f),
            ("AN31_EggClutch", new Vector3(17f, 0, 12.4f), 110, .8f),
            ("AN31_Egg", new Vector3(2.6f, 0, 13.9f), 0, 1),
            ("AN31_Egg", new Vector3(5.6f, 0, 14.0f), 40, .9f),
            ("AN31_Egg", new Vector3(10.4f, 0, 14.0f), 90, .9f),
            ("AN31_Egg", new Vector3(13.4f, 0, 13.9f), 130, 1),
            ("AN31_Egg", new Vector3(-1.1f, 0, 10.8f), 10, 1.1f),
            ("AN31_Egg", new Vector3(17.1f, 0, 10.6f), 70, 1.1f),
            ("AN31_Egg", new Vector3(1.6f, 0, 14.6f), 200, .8f),
            ("AN31_Egg", new Vector3(14.4f, 0, 14.8f), 250, .8f),
            ("AN31_Egg", new Vector3(5.4f, 0, 9.8f), 0, 1),
            ("AN31_Egg", new Vector3(10.6f, 0, 9.8f), 90, 1),
            ("AN31_Egg", new Vector3(-1.2f, 0, 4.2f), 300, .9f),
            ("AN31_Egg", new Vector3(17.2f, 0, 4.6f), 30, .9f),
            ("AN31_Egg", new Vector3(3.4f, 0, 16.8f), 160, .9f),
            ("AN31_Egg", new Vector3(12.6f, 0, 16.9f), 220, .9f),
            // Glow clusters at the walls' feet and by the bed, shelves of fungi on the walls at eye height.
            ("AN38_GlowCluster", new Vector3(2.2f, 0, -1.2f), 0, 1),
            ("AN38_GlowCluster", new Vector3(13.8f, 0, -1.2f), 90, 1),
            ("AN38_GlowCluster", new Vector3(5.2f, 0, 11.0f), 120, .8f),
            ("AN38_GlowCluster", new Vector3(10.8f, 0, 11.0f), 240, .8f),
            ("AN38_GlowCluster", new Vector3(1.4f, 0, 10.4f), 120, .8f),
            ("AN38_GlowCluster", new Vector3(14.6f, 0, 10.4f), 240, .8f),
            ("AN38_GlowCluster", new Vector3(-1.1f, 0, 6.4f), 30, .9f),
            ("AN38_GlowCluster", new Vector3(17.1f, 0, 6.4f), 200, .9f),
            ("AN38_GlowCluster", new Vector3(2.4f, 0, 17.1f), 300, 1),
            ("AN38_GlowCluster", new Vector3(13.6f, 0, 17.1f), 60, 1),
            ("AN39_WallFungi", new Vector3(-1.4f, .8f, 3f), 90, 1),
            ("AN39_WallFungi", new Vector3(-1.4f, 1f, 11.6f), 90, 1.2f),
            ("AN39_WallFungi", new Vector3(17.4f, .8f, 3f), -90, 1),
            ("AN39_WallFungi", new Vector3(17.4f, 1f, 12.2f), -90, 1.2f),
            ("AN39_WallFungi", new Vector3(5.4f, .9f, 17.4f), 180, 1.1f),
            ("AN39_WallFungi", new Vector3(10.6f, .9f, 17.4f), 180, 1.1f),
            ("AN39_WallFungi", new Vector3(-1.4f, 1.2f, 14.6f), 90, 1),
            ("AN39_WallFungi", new Vector3(17.4f, 1.2f, 14.8f), -90, 1),
            ("AN35_ResinPatch", new Vector3(-1.5f, 1.4f, 7.5f), 90, 1),
            // Tribute brought to her: bowls of nuts and seeds by the nests, bundles in the corners by the door.
            ("AN21_WalnutBowl", new Vector3(.8f, 0, 10.6f), 30, 1),
            ("AN22_Seed", new Vector3(.4f, 0, 11.6f), 80, .9f),
            ("AN21_WalnutBowl", new Vector3(15.2f, 0, 10.6f), 200, 1),
            ("AN22_Seed", new Vector3(15.6f, 0, 11.6f), 10, .9f),
            ("AN21_WalnutBowl", new Vector3(-.8f, 0, .6f), 30, 1),
            ("AN21_WalnutBowl", new Vector3(16.8f, 0, .6f), 200, 1),
            ("AN23_LeafBundle", new Vector3(-.8f, 0, -1f), 110, 1),
            ("AN23_LeafBundle", new Vector3(16.8f, 0, -1f), 250, 1),
            // More hanging from the vault (settled on the ceiling when the dungeon is built).
            ("AN30_Chain", new Vector3(2.5f, 7.9f, 12.5f), 0, 1),
            ("AN30_Chain", new Vector3(13.5f, 7.9f, 12.5f), 0, 1),
        };

        /// <summary>
        /// The enemies' navigation in the Queen's chamber of throw-away deep dungeons (<c>seed seed ...</c>): a map of
        /// it (# walkable, . not) and the share walkable behind her bed and round it.
        /// </summary>
        static string Nav(string arg)
        {
            var kit = AssetDatabase.LoadAssetAtPath<DungeonKit>("Assets/Dungeons/Anthill/Anthill Kit.asset");
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "queen-lair");
            Directory.CreateDirectory(dir);
            var seeds = (arg ?? "").Split(' ').Where(x => int.TryParse(x, out _)).Select(int.Parse).ToList();
            if (seeds.Count == 0) seeds.AddRange(new[] { 3, 7, 11 });
            var active = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var log = new StringBuilder();
            var map = new StringBuilder();
            try
            {
                SceneManager.SetActiveScene(scene);
                foreach (int seed in seeds)
                {
                    var rootGo = new GameObject("Queen Lair Nav");
                    SceneManager.MoveGameObjectToScene(rootGo, scene);
                    rootGo.transform.position = new Vector3(0, -2000, 0);
                    var builder = rootGo.AddComponent<DungeonBuilder>();
                    builder.kit = kit;
                    var plan = builder.Build(seed);
                    var queen = plan.Boss;
                    if (queen == null) { log.Append($"seed {seed}: no Queen; "); Object.DestroyImmediate(rootGo); continue; }
                    var chamber = builder.Chambers[queen.Index].transform;
                    int back = 0, backOpen = 0, all = 0, allOpen = 0;
                    map.AppendLine($"seed {seed} (z down from the back wall, x across; B bed middle)");
                    for (float z = 17.5f; z >= -1.5f; z -= .5f)
                    {
                        for (float x = -1.5f; x <= 17.5f; x += .5f)
                        {
                            var p = chamber.TransformPoint(new Vector3(x, 0, z));
                            bool open = NavMesh.SamplePosition(p, out var hit, .4f, NavMesh.AllAreas) && new Vector2(hit.position.x - p.x, hit.position.z - p.z).magnitude < .2f;
                            all++; if (open) allOpen++;
                            if (z >= 11.5f) { back++; if (open) backOpen++; }
                            map.Append(Mathf.Approximately(x, 8) && Mathf.Approximately(z, 11.5f) ? 'B' : open ? '#' : '.');
                        }
                        map.AppendLine();
                    }
                    // Round the bed: can one walk from before it to behind it, either side?
                    var path = new NavMeshPath();
                    string Way(Vector3 a, Vector3 b) =>
                        NavMesh.SamplePosition(chamber.TransformPoint(a), out var ha, 1, NavMesh.AllAreas) && NavMesh.SamplePosition(chamber.TransformPoint(b), out var hb, 1, NavMesh.AllAreas)
                        && NavMesh.CalculatePath(ha.position, hb.position, NavMesh.AllAreas, path) ? path.status.ToString() : "none";
                    log.Append($"seed {seed}: chamber {100f * allOpen / all:F0}% walkable, behind the bed (z>=11.5) {100f * backOpen / back:F0}%, door->arch {Way(new Vector3(8, 0, 0), new Vector3(8, 0, 15.6f))}, left round {Way(new Vector3(4, 0, 8), new Vector3(8, 0, 15f))}, right round {Way(new Vector3(12, 0, 8), new Vector3(8, 0, 15f))}; ");
                    // What stands between the bed and the arch (x 3..13, z 9.5..18.5), in the chamber's frame.
                    map.AppendLine("in the way behind the bed:");
                    foreach (var col in chamber.GetComponentsInChildren<Collider>())
                    {
                        if (col.isTrigger || !col.enabled || PropFootprint.IsUnderfoot(col, chamber)) continue;
                        var wb = col.bounds;
                        var b = new Bounds(chamber.InverseTransformPoint(wb.center), Vector3.zero);
                        for (int k = 0; k < 8; k++)
                            b.Encapsulate(chamber.InverseTransformPoint(wb.center + Vector3.Scale(wb.extents, new Vector3((k & 1) * 2 - 1, (k & 2) - 1, (k & 4) / 2 - 1))));
                        if (b.max.x < 3 || b.min.x > 13 || b.max.z < 9.5f || b.min.z > 18.5f) continue;
                        if (b.size.x > 15 && b.size.z > 15) continue;
                        map.AppendLine($"  {col.transform.parent?.name}/{col.name} ({col.GetType().Name}) x {b.min.x:F1}..{b.max.x:F1} y {b.min.y:F1}..{b.max.y:F1} z {b.min.z:F1}..{b.max.z:F1}");
                    }
                    builder.Clear();
                    Object.DestroyImmediate(rootGo);
                }
            }
            finally
            {
                if (active.IsValid()) SceneManager.SetActiveScene(active);
                EditorSceneManager.CloseScene(scene, true);
            }
            File.WriteAllText(Path.Combine(dir, "nav.txt"), log + "\n" + map);
            return log.ToString();
        }

        /// <summary>Lays <see cref="Dressing"/> into the chamber's Props (again: the earlier lair props go first).</summary>
        static string Dress(string arg)
        {
            var root = PrefabUtility.LoadPrefabContents(ChamberPath);
            var log = new StringBuilder();
            try
            {
                var props = root.transform.Find("Props");
                foreach (Transform t in props.Cast<Transform>().ToList()) if (t.name.EndsWith(Tag)) Object.DestroyImmediate(t.gameObject);
                int n = 0;
                foreach (var (name, at, yaw, scale) in Dressing)
                {
                    var prefab = P(name);
                    if (!prefab) { log.Append("MISSING ").Append(name).Append(' '); continue; }
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, props);
                    go.name = name + Tag;
                    go.transform.localPosition = at;
                    go.transform.localRotation = Quaternion.Euler(0, yaw, 0);
                    go.transform.localScale = Vector3.one * scale;
                    n++;
                }
                PrefabUtility.SaveAsPrefabAsset(root, ChamberPath);
                log.Append("laid ").Append(n);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return log.ToString();
        }

        /// <summary>Moves one part of the chamber (<c>name x y z [scale]</c>, the first one whose name starts so, lair props aside).</summary>
        static string Place(string arg)
        {
            var a = (arg ?? "").Split(' ');
            var root = PrefabUtility.LoadPrefabContents(ChamberPath);
            try
            {
                var t = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name.StartsWith(a[0]) && !x.name.EndsWith(Tag));
                if (!t) return "no " + a[0];
                var was = t.localPosition;
                t.localPosition = new Vector3(float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture), float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture));
                if (a.Length > 4) t.localScale = Vector3.one * float.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture);
                PrefabUtility.SaveAsPrefabAsset(root, ChamberPath);
                return $"{t.name} {was} -> {t.localPosition} x{t.localScale.x}";
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>Sizes of the props the dressing uses (renderer bounds at scale 1), to place them apart.</summary>
        static string Sizes(string arg)
        {
            var sb = new StringBuilder();
            foreach (var name in Dressing.Select(d => d.prefab).Distinct().Concat(new[] { "AN33_QueenBed", "AN13_RootButtress" }))
            {
                var p = P(name);
                if (!p) { sb.Append(name).Append(" missing; "); continue; }
                var b = new Bounds(); bool any = false;
                foreach (var r in p.GetComponentsInChildren<Renderer>()) { if (!any) b = r.bounds; else b.Encapsulate(r.bounds); any = true; }
                sb.Append($"{name}: centre {b.center.x:F1},{b.center.y:F1},{b.center.z:F1} size {b.size.x:F1}x{b.size.y:F1}x{b.size.z:F1}; ");
            }
            return sb.ToString();
        }

        /// <summary>Photographs the Queen's chamber of a throw-away deep dungeon: <c>tag [seed]</c>.</summary>
        static string Shots(string arg)
        {
            var parts = (arg ?? "").Split(' ');
            string tag = parts.Length > 0 && parts[0].Length > 0 ? parts[0] : "now";
            int seed = parts.Length > 1 && int.TryParse(parts[1], out var s0) ? s0 : 3;
            var kit = AssetDatabase.LoadAssetAtPath<DungeonKit>("Assets/Dungeons/Anthill/Anthill Kit.asset");
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "queen-lair");
            Directory.CreateDirectory(dir);
            var active = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var foreign = Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(l => l.enabled).ToList();
            foreach (var l in foreign) l.enabled = false;
            var saved = (RenderSettings.fog, RenderSettings.fogColor, RenderSettings.fogDensity, RenderSettings.fogMode, RenderSettings.ambientMode, RenderSettings.ambientLight);
            var log = new StringBuilder();
            try
            {
                SceneManager.SetActiveScene(scene);
                var rootGo = new GameObject("Queen Lair Preview");
                SceneManager.MoveGameObjectToScene(rootGo, scene);
                rootGo.transform.position = new Vector3(0, -2000, 0);
                var builder = rootGo.AddComponent<DungeonBuilder>();
                builder.kit = kit;
                var plan = builder.Build(seed);
                var queen = plan.Boss;
                if (queen == null) return "no Queen in seed " + seed;
                var chamber = builder.Chambers[queen.Index].transform;
                Vector3 L(float x, float y, float z) => chamber.TransformPoint(new Vector3(x, y, z));
                log.Append($"seed {seed} queen room {queen.Index} at floor {queen.Floor} rot {queen.Rotation}; ");

                var camGo = new GameObject("Lair Camera");
                SceneManager.MoveGameObjectToScene(camGo, scene);
                var cam = camGo.AddComponent<Camera>();
                cam.nearClipPlane = .05f; cam.farClipPlane = 300;
                var rt = new RenderTexture(1600, 1000, 24);
                cam.targetTexture = rt;

                // From above, lit, vaults off.
                RenderSettings.fog = false;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(.55f, .5f, .45f);
                var sun = new GameObject("Sun").AddComponent<Light>();
                SceneManager.MoveGameObjectToScene(sun.gameObject, scene);
                sun.type = LightType.Directional; sun.intensity = 1.1f; sun.transform.rotation = Quaternion.Euler(60, 30, 0);
                var vaults = rootGo.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("AN03") || t.name.StartsWith("AN10")).Select(t => t.gameObject).ToList();
                foreach (var v in vaults) v.SetActive(false);
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(.12f, .1f, .09f);
                cam.orthographic = true; cam.orthographicSize = 12;
                cam.transform.SetPositionAndRotation(L(8, 60, 8), Quaternion.LookRotation(Vector3.down, chamber.forward));
                Save(cam, rt, Path.Combine(dir, tag + "-above.png"));
                cam.orthographic = false; cam.fieldOfView = 55;
                cam.transform.position = L(8, 26, -14);
                cam.transform.LookAt(L(8, 0, 9));
                Save(cam, rt, Path.Combine(dir, tag + "-above-slant.png"));
                foreach (var v in vaults) v.SetActive(true);

                // As the player sees it: dark, the chamber's own lights and the fungi.
                sun.intensity = 0;
                RenderSettings.ambientLight = kit.ambient;
                RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared; RenderSettings.fogDensity = kit.fogDensity;
                RenderSettings.fogColor = kit.fogColor;
                cam.backgroundColor = kit.fogColor;
                cam.fieldOfView = 75;
                foreach (var (name, eye, at) in new[]
                {
                    ("door", new Vector3(8, 1.7f, -1.2f), new Vector3(8, 1.5f, 11)),
                    ("left", new Vector3(-.5f, 1.7f, 1), new Vector3(10, 1.2f, 12)),
                    ("right", new Vector3(16.5f, 1.7f, 1), new Vector3(6, 1.2f, 12)),
                    ("back", new Vector3(8, 1.9f, 14.6f), new Vector3(8, 1.2f, 0)),
                })
                {
                    cam.transform.position = L(eye.x, eye.y, eye.z);
                    cam.transform.LookAt(L(at.x, at.y, at.z));
                    Save(cam, rt, Path.Combine(dir, $"{tag}-{name}.png"));
                }
                cam.targetTexture = null; Object.DestroyImmediate(rt);
                builder.Clear();
            }
            finally
            {
                (RenderSettings.fog, RenderSettings.fogColor, RenderSettings.fogDensity, RenderSettings.fogMode, RenderSettings.ambientMode, RenderSettings.ambientLight) = saved;
                if (active.IsValid()) SceneManager.SetActiveScene(active);
                EditorSceneManager.CloseScene(scene, true);
                foreach (var l in foreign) if (l) l.enabled = true;
            }
            return log.ToString();
        }

        static void Save(Camera cam, RenderTexture rt, string file)
        {
            cam.Render();
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
