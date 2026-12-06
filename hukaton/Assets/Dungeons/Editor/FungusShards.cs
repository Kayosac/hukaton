// Authoring tool (kept so the pieces can be cut again): the anthill's mushrooms cut into the pieces they break into.
// Bridge: invoke Hakaton.Dungeons.EditorTools.FungusShards.Cut — meshes, piece prefabs and one BreakableKind per mushroom;
// invoke Hakaton.Dungeons.EditorTools.FungusShards.Preview <png path> — each mushroom whole and its pieces pulled apart.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Hakaton.Dungeons.Unity;
using Hakaton.Expeditions;
using UnityEditor;
using UnityEngine;

namespace Hakaton.Dungeons.EditorTools
{
    /// <summary>
    /// Kayosac, 2026-12-06: «для разбитых грибов сделай модельки». Each mushroom prop (or its fungi part) is cut by a few
    /// planes into its own pieces: the same mesh, the same materials, every cut closed by a cap that takes the colour of
    /// the flesh at its rim. The pieces start where they were in the mushroom (<see cref="BreakableKind.piecesInPlace"/>)
    /// and fly apart from the blow.
    /// </summary>
    static class FungusShards
    {
        const string Prefabs = "Assets/AnthillArt/Prefabs";
        const string Larva = "Assets/Game/Prefabs/BubbleLarva.prefab";
        const string Kit = "Assets/Dungeons/Anthill/Anthill Kit.asset";
        /// <summary>Where the pieces of the source being cut go (its folder's Pieces).</summary>
        static string Out = Prefabs + "/Fungi/Pieces";
        const string KindDir = "Assets/Game/Data/Breakables";
        const string PumpkinKind = "Assets/Game/Data/Breakables/Pumpkin.asset";

        /// <summary>Prop, the part of it that breaks (null: the whole), the kind's name, the cuts (height of the level cut as a share of the height, yaws of the upright cuts), its folder under the anthill's prefabs.</summary>
        static readonly (string prop, string part, string kind, float level, float[] yaws, string dir)[] Sources =
        {
            ("AN37_LanternMushroom", null, "Fungus Lantern", .58f, new[] { 20f, 110f }, "Fungi"),
            ("AN38_GlowCluster", null, "Fungus Cluster", .45f, new[] { 35f, 125f }, "Fungi"),
            ("AN39_WallFungi", "AN39a_Props", "Fungus Wall", -1f, new[] { 0f, 90f }, "Fungi"),
            ("AN40_CultivationBed", "AN40a_Props", "Fungus Bed", -1f, new[] { 10f, 70f, 130f }, "Fungi"),
            // Kayosac, 2026-12-06: eggs break, and one in four lets out a larva (BubbleLarva, the anthill's only one).
            ("AN31_EggClutch", null, "Anthill Egg Clutch", .5f, new[] { 30f, 100f, 150f }, "Brood"),
            ("AN31_Egg", null, "Anthill Egg", .55f, new[] { 40f }, "Brood"),
        };

        /// <summary>The brood's kinds: a larva out of one in four.</summary>
        const float HatchChance = .25f;

        struct V { public Vector3 p, n; public Vector2 uv; }
        sealed class Soup
        {
            public readonly List<List<V>> subs = new List<List<V>>();
            public readonly List<Material> mats = new List<Material>();
            public int Triangles => subs.Sum(s => s.Count / 3);
        }

        /// <summary>Cuts every source, or those whose prop starts with <paramref name="arg"/> (e.g. AN31).</summary>
        static string Cut(string arg)
        {
            var log = new StringBuilder();
            foreach (var src in Sources)
            {
                if (!string.IsNullOrWhiteSpace(arg) && !src.prop.StartsWith(arg.Trim())) continue;
                Out = $"{Prefabs}/{src.dir}/Pieces";
                Directory.CreateDirectory(Out);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Prefabs}/{src.dir}/{src.prop}.prefab");
                if (!prefab) { log.Append($"{src.prop}: MISSING; "); continue; }
                var source = src.part == null ? prefab.transform : prefab.GetComponentsInChildren<Transform>(true).First(t => t.name.StartsWith(src.part));
                var soup = Gather(source);
                var bounds = Bounds(soup);
                var planes = new List<Plane>();
                if (src.level > 0) planes.Add(new Plane(Vector3.up, new Vector3(0, bounds.min.y + bounds.size.y * src.level, 0)));
                foreach (var yaw in src.yaws) planes.Add(new Plane(Quaternion.Euler(0, yaw, 0) * Vector3.right, bounds.center));
                var pieces = new List<Soup> { soup };
                foreach (var plane in planes)
                {
                    var next = new List<Soup>();
                    foreach (var piece in pieces)
                    {
                        Split(piece, plane, out var front, out var back);
                        if (front.Triangles > 0) next.Add(front);
                        if (back.Triangles > 0) next.Add(back);
                    }
                    pieces = next;
                }
                // Crumbs too small to see go with the dust.
                pieces = pieces.Where(p => p.Triangles >= 8 && Bounds(p).size.magnitude > .06f).ToList();
                var kind = Kind(src.kind);
                var shards = new List<IceShard>();
                var poses = new List<Pose>();
                for (int i = 0; i < pieces.Count; i++)
                {
                    var name = $"{src.prop}_Piece{i + 1}";
                    var centre = Bounds(pieces[i]).center;
                    var mesh = Build(pieces[i], centre, name);
                    string meshPath = $"{Out}/{name}.asset";
                    AssetDatabase.DeleteAsset(meshPath);
                    AssetDatabase.CreateAsset(mesh, meshPath);
                    shards.Add(Prefab(name, mesh, pieces[i].mats.ToArray()));
                    poses.Add(new Pose(centre, Quaternion.identity));
                }
                kind.shards = shards.ToArray();
                kind.piecesInPlace = true;
                kind.piecePoses = poses.ToArray();
                kind.piecesAtOwnSize = true;
                kind.shardSpeed = new Vector2(1.5f, 3.2f);
                kind.shardLifetime = new Vector2(3.5f, 5.5f);
                kind.burstTint = src.dir == "Brood" ? new Color(.95f, .9f, .62f) : new Color(.55f, .95f, .7f);
                if (src.dir == "Brood")
                {
                    kind.release = AssetDatabase.LoadAssetAtPath<GameObject>(Larva).GetComponent<WorldCreature>();
                    kind.releaseChance = HatchChance;
                    Listed(src.prop, kind);
                }
                EditorUtility.SetDirty(kind);
                log.Append($"{src.prop}: {pieces.Count} pieces ({string.Join("/", pieces.Select(p => p.Triangles))} tris); ");
            }
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        /// <summary>Puts the kind into the anthill kit's breakables (a clutch before the single egg: names match by their start).</summary>
        static void Listed(string prop, BreakableKind kind)
        {
            var kit = AssetDatabase.LoadAssetAtPath<DungeonKit>(Kit);
            int at = kit.breakables.FindIndex(b => b.prop == prop);
            if (at < 0)
            {
                int single = kit.breakables.FindIndex(b => b.prop == "AN31_Egg");
                at = prop != "AN31_Egg" && single >= 0 ? single : kit.breakables.Count;
                kit.breakables.Insert(at, new DungeonKit.PropBreak { prop = prop });
            }
            var entry = kit.breakables[at];
            entry.kind = kind;
            kit.breakables[at] = entry;
            EditorUtility.SetDirty(kit);
        }

        /// <summary>The first pass's stand-ins (pumpkin slices recoloured, Kayosac: no), gone for good.</summary>
        static string Retire(string arg)
        {
            var gone = new List<string>();
            foreach (var path in new[]
                     {
                         "Assets/Game/Data/Breakables/Mushroom.asset", "Assets/AnthillArt/Materials/M_Ant_FungusFlesh.mat",
                         "Assets/Expedition/Prefabs/Debris/DB06 Fungus SliceSmall.prefab", "Assets/Expedition/Prefabs/Debris/DB06 Fungus SliceTall.prefab",
                         "Assets/Expedition/Prefabs/Debris/DB06 Fungus SliceWide.prefab", "Assets/Expedition/Prefabs/Debris/DB06 Fungus SliceBottom.prefab",
                     })
                if (AssetDatabase.DeleteAsset(path)) gone.Add(Path.GetFileName(path));
            return "retired " + string.Join(", ", gone);
        }

        static BreakableKind Kind(string name)
        {
            string path = $"{KindDir}/{name}.asset";
            var kind = AssetDatabase.LoadAssetAtPath<BreakableKind>(path);
            if (kind) return kind;
            AssetDatabase.CopyAsset(PumpkinKind, path);
            kind = AssetDatabase.LoadAssetAtPath<BreakableKind>(path);
            kind.coinChance = 0;
            kind.itemChance = 0;
            kind.trophyCardChance = 0;
            return kind;
        }

        static IceShard Prefab(string name, Mesh mesh, Material[] mats)
        {
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats;
            var col = go.AddComponent<MeshCollider>();
            col.sharedMesh = mesh;
            col.convex = true;
            var body = go.AddComponent<Rigidbody>();
            var size = mesh.bounds.size;
            body.mass = Mathf.Clamp(size.x * size.y * size.z * 300, .1f, 3f);
            body.linearDamping = .15f;
            body.angularDamping = .3f;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            var shard = go.AddComponent<IceShard>();
            shard.body = body;
            string path = $"{Out}/{name}.prefab";
            var saved = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return saved.GetComponent<IceShard>();
        }

        // ---------- the mesh ----------

        /// <summary>Every mesh under <paramref name="source"/>, in its space, by material.</summary>
        static Soup Gather(Transform source)
        {
            var soup = new Soup();
            foreach (var filter in source.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                var renderer = filter.GetComponent<MeshRenderer>();
                if (!mesh || !renderer) continue;
                var m = source.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                var verts = mesh.vertices; var normals = mesh.normals; var uvs = mesh.uv;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var mat = renderer.sharedMaterials[Mathf.Min(s, renderer.sharedMaterials.Length - 1)];
                    int slot = soup.mats.IndexOf(mat);
                    if (slot < 0) { soup.mats.Add(mat); soup.subs.Add(new List<V>()); slot = soup.mats.Count - 1; }
                    foreach (var i in mesh.GetTriangles(s))
                        soup.subs[slot].Add(new V
                        {
                            p = m.MultiplyPoint3x4(verts[i]),
                            n = normals.Length > i ? m.MultiplyVector(normals[i]).normalized : Vector3.up,
                            uv = uvs.Length > i ? uvs[i] : Vector2.zero,
                        });
                }
            }
            return soup;
        }

        static Bounds Bounds(Soup soup)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var sub in soup.subs)
                foreach (var v in sub)
                {
                    if (!any) { b = new Bounds(v.p, Vector3.zero); any = true; }
                    else b.Encapsulate(v.p);
                }
            return b;
        }

        static V Lerp(V a, V b, float t) => new V { p = Vector3.Lerp(a.p, b.p, t), n = Vector3.Lerp(a.n, b.n, t).normalized, uv = Vector2.Lerp(a.uv, b.uv, t) };

        /// <summary>Cuts the piece in two by the plane and closes each cut with a cap.</summary>
        static void Split(Soup soup, Plane plane, out Soup front, out Soup back)
        {
            front = new Soup(); back = new Soup();
            foreach (var m in soup.mats) { front.mats.Add(m); front.subs.Add(new List<V>()); back.mats.Add(m); back.subs.Add(new List<V>()); }
            var cuts = new List<(V a, V b)>();
            for (int s = 0; s < soup.subs.Count; s++)
            {
                var tris = soup.subs[s];
                for (int t = 0; t < tris.Count; t += 3)
                {
                    var tri = new[] { tris[t], tris[t + 1], tris[t + 2] };
                    var d = tri.Select(v => plane.GetDistanceToPoint(v.p)).ToArray();
                    bool allFront = d.All(x => x >= 0), allBack = d.All(x => x <= 0);
                    if (allFront) { front.subs[s].AddRange(tri); continue; }
                    if (allBack) { back.subs[s].AddRange(tri); continue; }
                    // One vertex alone on its side.
                    int lone = d[0] * d[1] > 0 ? 2 : d[0] * d[2] > 0 ? 1 : 0;
                    var a = tri[lone]; var b = tri[(lone + 1) % 3]; var c = tri[(lone + 2) % 3];
                    float da = d[lone], db = d[(lone + 1) % 3], dc = d[(lone + 2) % 3];
                    var ab = Lerp(a, b, da / (da - db));
                    var ac = Lerp(a, c, da / (da - dc));
                    var loneSide = da >= 0 ? front.subs[s] : back.subs[s];
                    var pairSide = da >= 0 ? back.subs[s] : front.subs[s];
                    loneSide.AddRange(new[] { a, ab, ac });
                    pairSide.AddRange(new[] { ab, b, c });
                    pairSide.AddRange(new[] { ab, c, ac });
                    cuts.Add((ab, ac));
                }
            }
            Cap(front, cuts, -plane.normal);
            Cap(back, cuts, plane.normal);
        }

        /// <summary>Closes the cut: the segments joined into loops, each filled as a fan round its middle, facing <paramref name="facing"/>.</summary>
        static void Cap(Soup soup, List<(V a, V b)> cuts, Vector3 facing)
        {
            if (cuts.Count < 3 || soup.Triangles == 0) return;
            const float Snap = 1e-4f;
            var left = new List<(V a, V b)>(cuts);
            var cap = soup.subs[0];
            while (left.Count > 0)
            {
                var loop = new List<V> { left[0].a, left[0].b };
                left.RemoveAt(0);
                bool grew = true;
                while (grew && left.Count > 0)
                {
                    grew = false;
                    var end = loop[loop.Count - 1].p;
                    for (int i = 0; i < left.Count; i++)
                    {
                        if ((left[i].a.p - end).sqrMagnitude < Snap * Snap) { loop.Add(left[i].b); left.RemoveAt(i); grew = true; break; }
                        if ((left[i].b.p - end).sqrMagnitude < Snap * Snap) { loop.Add(left[i].a); left.RemoveAt(i); grew = true; break; }
                    }
                }
                if (loop.Count < 4) continue;
                var mid = new V { n = facing };
                foreach (var v in loop) { mid.p += v.p; mid.uv += v.uv; }
                mid.p /= loop.Count; mid.uv /= loop.Count;
                for (int i = 0; i + 1 < loop.Count; i++)
                {
                    var a = loop[i]; var b = loop[i + 1];
                    a.n = b.n = facing;
                    // Wound to face out of the piece.
                    if (Vector3.Dot(Vector3.Cross(a.p - mid.p, b.p - mid.p), facing) >= 0) cap.AddRange(new[] { mid, a, b });
                    else cap.AddRange(new[] { mid, b, a });
                }
            }
        }

        static Mesh Build(Soup soup, Vector3 centre, string name)
        {
            var mesh = new Mesh { name = name };
            var p = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>();
            var subs = new List<int[]>();
            var mats = new List<Material>();
            for (int s = 0; s < soup.subs.Count; s++)
            {
                if (soup.subs[s].Count == 0) continue;
                var idx = new int[soup.subs[s].Count];
                for (int i = 0; i < idx.Length; i++)
                {
                    var v = soup.subs[s][i];
                    idx[i] = p.Count;
                    p.Add(v.p - centre); n.Add(v.n); uv.Add(v.uv);
                }
                subs.Add(idx);
                mats.Add(soup.mats[s]);
            }
            soup.mats.Clear(); soup.mats.AddRange(mats);
            mesh.indexFormat = p.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(p); mesh.SetNormals(n); mesh.SetUVs(0, uv);
            mesh.subMeshCount = subs.Count;
            for (int s = 0; s < subs.Count; s++) mesh.SetTriangles(subs[s], s);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        // ---------- a look ----------

        /// <summary>Each mushroom whole (top row) and its pieces pulled a little apart (bottom row), into a PNG.</summary>
        static string Preview(string arg)
        {
            string path = string.IsNullOrEmpty(arg) ? "Logs/bridge/fungus-pieces.png" : arg.Trim();
            var pru = new PreviewRenderUtility();
            try
            {
                const int W = 1600, H = 800;
                pru.camera.clearFlags = CameraClearFlags.SolidColor;
                pru.camera.backgroundColor = new Color(.16f, .13f, .11f);
                pru.camera.fieldOfView = 30;
                pru.camera.nearClipPlane = .05f; pru.camera.farClipPlane = 100;
                pru.lights[0].intensity = 1.3f; pru.lights[0].transform.rotation = Quaternion.Euler(40, 30, 0);
                pru.lights[1].intensity = .8f;
                pru.ambientColor = new Color(.45f, .42f, .4f);
                var cells = new List<(Mesh mesh, Matrix4x4 m, Material[] mats)>();
                float x = 0;
                foreach (var src in Sources)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Prefabs}/{src.dir}/{src.prop}.prefab");
                    var source = src.part == null ? prefab.transform : prefab.GetComponentsInChildren<Transform>(true).First(t => t.name.StartsWith(src.part));
                    var kind = AssetDatabase.LoadAssetAtPath<BreakableKind>($"{KindDir}/{src.kind}.asset");
                    var soup = Gather(source);
                    var b = Bounds(soup);
                    float scale = 1.5f / Mathf.Max(.1f, Mathf.Max(b.size.x, b.size.y, b.size.z));
                    var turn = Matrix4x4.Rotate(Quaternion.Euler(0, 25, 0));
                    var whole = Matrix4x4.Translate(new Vector3(x, 1.1f, 0)) * Matrix4x4.Scale(Vector3.one * scale) * turn * Matrix4x4.Translate(-b.center);
                    foreach (var f in source.GetComponentsInChildren<MeshFilter>(true))
                        cells.Add((f.sharedMesh, whole * (source.worldToLocalMatrix * f.transform.localToWorldMatrix), f.GetComponent<MeshRenderer>().sharedMaterials));
                    if (kind)
                        for (int i = 0; i < kind.shards.Length; i++)
                        {
                            var shard = kind.shards[i];
                            var c = kind.piecePoses[i].position;
                            var apart = (c - b.center) * .5f;
                            var m = Matrix4x4.Translate(new Vector3(x, -.8f, 0)) * Matrix4x4.Scale(Vector3.one * scale) * turn * Matrix4x4.Translate(c - b.center + apart);
                            cells.Add((shard.GetComponent<MeshFilter>().sharedMesh, m, shard.GetComponent<MeshRenderer>().sharedMaterials));
                        }
                    x += 2.3f;
                }
                pru.BeginStaticPreview(new Rect(0, 0, W, H));
                pru.camera.transform.position = new Vector3((x - 2.3f) / 2, .15f, -9.5f);
                pru.camera.transform.rotation = Quaternion.Euler(4, 0, 0);
                foreach (var (mesh, m, mats) in cells)
                    for (int s = 0; s < mesh.subMeshCount; s++)
                        pru.DrawMesh(mesh, m, mats[Mathf.Min(s, mats.Length - 1)], s);
                pru.Render(true);
                var tex = pru.EndStaticPreview();
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                return "preview " + path;
            }
            finally { pru.Cleanup(); }
        }
    }
}
