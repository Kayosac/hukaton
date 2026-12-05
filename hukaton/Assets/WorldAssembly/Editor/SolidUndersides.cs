using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hakaton.WorldAssembly.EditorTools
{
    /// <summary>
    /// The things that move by physics were modelled to stand on the ground: their undersides (and a few broken ends)
    /// have no faces, so a thing that tips over, rolls or is kicked shows straight through. On import, each such model
    /// gets every flat hole in its solid surface that does not look up closed with a cap in the material of the faces round it (normals of the
    /// cap, the hole's own UVs). Moss, plants, flames and other thin cards are left as they are. What was closed is
    /// written to Logs/solid-undersides.txt.
    /// </summary>
    class SolidUndersides : AssetPostprocessor
    {
        /// <summary>Models (file names) of the things with a Rigidbody, or that get one at runtime.</summary>
        internal static readonly HashSet<string> Models = new HashSet<string>
        {
            // chests and mimics
            "SM_CH01_Beggar", "SM_CH02_Common", "SM_CH03_Sturdy", "SM_CH04_Rich", "SM_CH05_Legendary",
            // deadwood
            "SM_DW01_LogWhole", "SM_DW02_LogSplit", "SM_DW03_LogHollow", "SM_DW04_LogRotten", "SM_DW09_SticksSmall",
            "SM_DW10_SticksLarge", "SM_DW11_BranchForked", "SM_DW12_BarkSlab",
            // markers, props, rocks, special
            "SM_MK05_StoneMarkTall", "SM_MK13_CageSmall", "SM_MK14_CageCrooked",
            "SM_PR02_LanternGround", "SM_PR04_CandleThick", "SM_PR05_CandlesDish", "SM_PR06_BottleSquat", "SM_PR07_BottleTall",
            "SM_PR08_BottleFlat", "SM_PR09_PotLow", "SM_PR10_Pitcher", "SM_PR11_SackSmall", "SM_PR12_SackLarge",
            "SM_PR13_CrateClosed", "SM_PR14_CrateOpen", "SM_PR17_CrateBound",
            "SM_RK01_BoulderSmall", "SM_RK02_BoulderMedium", "SM_RK04_BoulderFlat",
            "SM_SP04_Beehive", "SM_SP05_GravestoneSmall", "SM_SP06_GravestoneMedium", "SM_SP07_GravestoneLarge",
            // fences that come apart, the bench
            "SM_ST01_FenceSection_Parts", "SM_ST02_FenceBroken_Parts", "SM_ST03_FenceCorner_Parts", "SM_ST12_Bench",
            "SM_SW19_WaterFenceBroken_Parts", "SM_SW19_WaterFenceRails_Parts", "SM_SW19_WaterFenceWattle_Parts",
            "SM_SW25_GraveFenceBroken_Parts", "SM_SW25_GraveFenceTilted_Parts",
            // swamp
            "SM_SW21_SunkenBoatNarrow", "SM_SW21_SunkenBoatWide", "SM_SW15_StakeBare", "SM_SW15_StakeRag", "SM_SW15_StakeRope",
            "SM_SW24_WoodenCrossHeavy", "SM_SW24_WoodenCrossTall", "SM_SW24_WoodenCrossThinBroken",
            // game props and cards
            "SM_Pumpkin_A", "SM_Pumpkin_B", "SM_Pumpkin_C", "SM_PowderBarrel", "SM_ClayJar",
            // the cave's loose things and falling rocks, the anthill's falling debris, the god's rolling rocks
            "SM_CV_RopeCoilFloor", "SM_CV_Skull", "SM_CV_Stool", "SM_CV_WashTub",
            "SM_CV_BoulderA", "SM_CV_BoulderB", "SM_CV_BoulderC", "SM_CV_BoulderD", "SM_AN43_Debris",
            "P05_Chunk_A", "P05_Chunk_B", "A05_Boulder_B",
        };

        /// <summary>Thin cards drawn on or round a thing: open on purpose.</summary>
        static readonly string[] Soft = { "Moss", "Plants", "Flame", "Light", "Fill", "Water", "Teeth", "Tongue", "Glass", "Grass", "Leaf", "Leaves", "Web", "Rag", "Cloth" };

        /// <summary>How far a hole's edge may stray from its plane, against its perimeter, to be capped flat.</summary>
        const float Flatness = .09f;

        public override uint GetVersion() => 5;

        /// <summary>Editor-only switch for before/after pictures: while set, models import as they were made.</summary>
        internal static bool Off;

        void OnPostprocessModel(GameObject root)
        {
            if (Off || !Models.Contains(Path.GetFileNameWithoutExtension(assetPath))) return;
            var report = new StringBuilder();
            int capped = Close(root, report);
            try
            {
                var log = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "solid-undersides.txt");
                File.AppendAllText(log, $"{System.DateTime.Now:HH:mm:ss} {assetPath}: {capped} holes closed\n{report}");
            }
            catch (IOException) { }
        }

        struct Edge { public int filter, a, b, c, sub; public float area; }

        internal static int Close(GameObject root, StringBuilder report)
        {
            var filters = root.GetComponentsInChildren<MeshFilter>(true)
                .Where(f => f.sharedMesh && !Soft.Any(s => f.sharedMesh.name.Contains(s) || f.name.Contains(s))).ToArray();
            if (filters.Length == 0) return 0;
            // One surface for the whole model: a hole is only where no piece of it goes on.
            var weld = new Dictionary<Vector3Int, int>();
            var weldPos = new List<Vector3>();
            var ids = new int[filters.Length][];
            var verts = filters.Select(f => f.sharedMesh.vertices).ToArray();
            var half = new Dictionary<long, Edge>();
            var twice = new HashSet<long>();
            var toRoot = filters.Select(f => root.transform.worldToLocalMatrix * f.transform.localToWorldMatrix).ToArray();
            for (int fi = 0; fi < filters.Length; fi++)
            {
                var mesh = filters[fi].sharedMesh;
                var v = verts[fi];
                ids[fi] = new int[v.Length];
                for (int i = 0; i < v.Length; i++)
                {
                    var p = toRoot[fi].MultiplyPoint3x4(v[i]);
                    var key = Vector3Int.RoundToInt(p * 2000f);
                    if (!weld.TryGetValue(key, out int id)) { id = weldPos.Count; weld[key] = id; weldPos.Add(p); }
                    ids[fi][i] = id;
                }
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    var t = mesh.GetTriangles(s);
                    for (int i = 0; i < t.Length; i += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        int ia = t[i + e], ib = t[i + (e + 1) % 3], ic = t[i + (e + 2) % 3];
                        int a = ids[fi][ia], b = ids[fi][ib];
                        if (a == b) continue;
                        long k = ((long)a << 32) | (uint)b;
                        if (half.ContainsKey(k)) twice.Add(k);
                        else half[k] = new Edge { filter = fi, a = ia, b = ib, c = ic, sub = s, area = Vector3.Cross(v[ib] - v[ia], v[ic] - v[ia]).magnitude };
                    }
                }
            }
            // Edges with no face on their other side, chained into loops.
            var outgoing = new Dictionary<int, List<long>>();
            foreach (var k in half.Keys)
            {
                int a = (int)(k >> 32), b = (int)(k & 0xffffffff);
                if (half.ContainsKey(((long)b << 32) | (uint)a) || twice.Contains(k)) continue;
                if (!outgoing.TryGetValue(a, out var list)) outgoing[a] = list = new List<long>();
                list.Add(k);
            }
            var caps = new Dictionary<int, List<(List<int> loop, int sub, Vector3 normal, Edge face)>>();
            int closed = 0;
            while (outgoing.Count > 0)
            {
                int start = outgoing.Keys.First(), at = start;
                var loop = new List<Edge>();
                bool ok = true;
                for (int guard = 0; guard < 100000; guard++)
                {
                    if (!outgoing.TryGetValue(at, out var list)) { ok = false; break; }
                    long k = list[list.Count - 1];
                    list.RemoveAt(list.Count - 1);
                    if (list.Count == 0) outgoing.Remove(at);
                    loop.Add(half[k]);
                    at = (int)(k & 0xffffffff);
                    if (at == start) break;
                }
                if (!ok || at != start || loop.Count < 3) { report.Append($"  left: broken edge chain of {loop.Count}\n"); continue; }
                int fi = loop[0].filter;
                string meshName = filters[fi].sharedMesh.name;
                if (loop.Any(e => e.filter != fi)) { report.Append($"  left: hole across several pieces ({meshName}, {loop.Count} edges)\n"); continue; }
                // The cap runs against the hole's edges; its normal by Newell, in the model's own space.
                var ring = loop.Select(e => e.b).Reverse().ToList();
                var rootPts = ring.Select(i => toRoot[fi].MultiplyPoint3x4(verts[fi][i])).ToList();
                var n = Newell(rootPts);
                float perimeter = 0;
                for (int i = 0; i < rootPts.Count; i++) perimeter += Vector3.Distance(rootPts[i], rootPts[(i + 1) % rootPts.Count]);
                if (n.sqrMagnitude < 1e-12f || perimeter <= 0) { report.Append($"  left: degenerate hole in {meshName}\n"); continue; }
                var centre = rootPts.Aggregate(Vector3.zero, (s, p) => s + p) / rootPts.Count;
                var normal = n.normalized;
                float off = rootPts.Max(p => Mathf.Abs(Vector3.Dot(p - centre, normal)));
                string facing = normal.y < -.5f ? "underside" : normal.y > .5f ? "top" : "side";
                // Openings that look up are mouths (a pot, a tub, a chest under its lid): they stay open.
                if (facing == "top") { report.Append($"  left: opening on top of {meshName} ({ring.Count} edges)\n"); continue; }
                if (off / perimeter > Flatness) { report.Append($"  left: curved hole in {meshName} ({facing}, {ring.Count} edges, bend {off / perimeter:0.000})\n"); continue; }
                var test = Flatten(rootPts, normal);
                float drawn = Triangulate(test).Sum(t => Mathf.Abs((test[t.Item2].x - test[t.Item1].x) * (test[t.Item3].y - test[t.Item1].y) - (test[t.Item2].y - test[t.Item1].y) * (test[t.Item3].x - test[t.Item1].x))) * .5f;
                float whole = 0;
                for (int i = 0; i < test.Count; i++) { var p0 = test[i]; var p1 = test[(i + 1) % test.Count]; whole += p0.x * p1.y - p1.x * p0.y; }
                whole = Mathf.Abs(whole) * .5f;
                // An edge that crosses itself has no flat cap: the triangles would stick out past it.
                if (whole <= 0 || Mathf.Abs(drawn / whole - 1) > .05f) { report.Append($"  left: tangled hole in {meshName} ({facing}, {ring.Count} edges)\n"); continue; }
                if (!caps.TryGetValue(fi, out var mine)) caps[fi] = mine = new List<(List<int>, int, Vector3, Edge)>();
                // the biggest face round the hole lends the cap its material and its patch of texture
                var face = loop.OrderByDescending(e => e.area).First();
                mine.Add((ring, face.sub, normal, face));
                report.Append($"  closed: {meshName} {facing}, {ring.Count} edges, {perimeter:0.00} m round\n");
                closed++;
            }
            foreach (var kv in caps) Cap(filters[kv.Key], toRoot[kv.Key], kv.Value);
            return closed;
        }

        static Vector3 Newell(IList<Vector3> p)
        {
            var n = Vector3.zero;
            for (int i = 0; i < p.Count; i++)
            {
                var a = p[i]; var b = p[(i + 1) % p.Count];
                n += new Vector3((a.y - b.y) * (a.z + b.z), (a.z - b.z) * (a.x + b.x), (a.x - b.x) * (a.y + b.y));
            }
            return n;
        }

        static void Cap(MeshFilter filter, Matrix4x4 toRoot, List<(List<int> ring, int sub, Vector3 normal, Edge face)> holes)
        {
            var mesh = filter.sharedMesh;
            var pos = new List<Vector3>(); mesh.GetVertices(pos);
            var nrm = new List<Vector3>(); mesh.GetNormals(nrm);
            var tan = new List<Vector4>(); mesh.GetTangents(tan);
            var col = new List<Color32>(); mesh.GetColors(col);
            var uvs = new List<List<Vector4>>();
            for (int c = 0; c < 8; c++) { var l = new List<Vector4>(); mesh.GetUVs(c, l); uvs.Add(l); }
            var tris = Enumerable.Range(0, mesh.subMeshCount).Select(s => new List<int>(mesh.GetTriangles(s))).ToList();
            var fromRoot = toRoot.inverse;
            foreach (var (ring, sub, rootNormal, face) in holes)
            {
                var localNormal = fromRoot.MultiplyVector(rootNormal).normalized;
                var flat = Flatten(ring.Select(i => pos[i]).ToList(), localNormal);
                // The cap shows the texture patch of the face beside it, stretched over it (its own edge UVs would
                // smear whatever the atlas holds between them across the cap).
                var uv0 = uvs[0];
                Vector4 origin = default, axisS = default, axisT = default;
                bool patch = uv0.Count > 0;
                if (patch)
                {
                    int[] corner = { face.a, face.b, face.c };
                    float best = float.MaxValue;
                    for (int k = 0; k < 3; k++)
                    {
                        Vector2 o = uv0[corner[k]], p1 = uv0[corner[(k + 1) % 3]], p2 = uv0[corner[(k + 2) % 3]];
                        Vector2 d1 = p1 - o, d2 = p2 - o;
                        if (d1.sqrMagnitude < 1e-12f || d2.sqrMagnitude < 1e-12f) continue;
                        float skew = Mathf.Abs(Vector2.Dot(d1.normalized, d2.normalized));
                        if (skew < best) { best = skew; origin = uv0[corner[k]]; axisS = uv0[corner[(k + 1) % 3]] - origin; axisT = uv0[corner[(k + 2) % 3]] - origin; }
                    }
                    patch = best < float.MaxValue;
                }
                var lo = new Vector2(flat.Min(q => q.x), flat.Min(q => q.y));
                var span = new Vector2(Mathf.Max(1e-6f, flat.Max(q => q.x) - lo.x), Mathf.Max(1e-6f, flat.Max(q => q.y) - lo.y));
                // the hole's own points, set apart so the cap is lit flat
                int first = pos.Count;
                for (int r = 0; r < ring.Count; r++)
                {
                    int i = ring[r];
                    pos.Add(pos[i]);
                    if (nrm.Count > 0) nrm.Add(localNormal);
                    if (tan.Count > 0) { var t = Vector3.Cross(localNormal, Mathf.Abs(localNormal.y) < .9f ? Vector3.up : Vector3.right).normalized; tan.Add(new Vector4(t.x, t.y, t.z, 1)); }
                    if (col.Count > 0) col.Add(col[i]);
                    for (int c = 0; c < uvs.Count; c++)
                    {
                        var l = uvs[c];
                        if (l.Count == 0) continue;
                        if (c == 0 && patch)
                        {
                            float sx = (flat[r].x - lo.x) / span.x, ty = (flat[r].y - lo.y) / span.y;
                            l.Add(origin + axisS * sx + axisT * ty);
                        }
                        else l.Add(l[i]);
                    }
                }
                foreach (var (a, b, c) in Triangulate(flat)) { tris[sub].Add(first + a); tris[sub].Add(first + b); tris[sub].Add(first + c); }
            }
            if (pos.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(pos);
            if (nrm.Count > 0) mesh.SetNormals(nrm);
            if (tan.Count > 0) mesh.SetTangents(tan);
            if (col.Count > 0) mesh.SetColors(col);
            for (int c = 0; c < 8; c++) if (uvs[c].Count > 0) mesh.SetUVs(c, uvs[c]);
            for (int s = 0; s < tris.Count; s++) mesh.SetTriangles(tris[s], s, false);
            mesh.RecalculateBounds();
        }

        static List<Vector2> Flatten(List<Vector3> p, Vector3 n)
        {
            var u = Vector3.Cross(n, Mathf.Abs(n.y) < .9f ? Vector3.up : Vector3.right).normalized;
            var w = Vector3.Cross(n, u);
            return p.Select(x => new Vector2(Vector3.Dot(x, u), Vector3.Dot(x, w))).ToList();
        }

        /// <summary>Ear clipping, keeping the polygon's own winding (a fan if it will not clip).</summary>
        static IEnumerable<(int, int, int)> Triangulate(List<Vector2> p)
        {
            var result = new List<(int, int, int)>();
            var idx = Enumerable.Range(0, p.Count).ToList();
            float area = 0;
            for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; area += a.x * b.y - b.x * a.y; }
            float sign = Mathf.Sign(area);
            int guard = 0;
            while (idx.Count > 3 && guard++ < 10000)
            {
                bool clipped = false;
                for (int k = 0; k < idx.Count; k++)
                {
                    int i0 = idx[(k + idx.Count - 1) % idx.Count], i1 = idx[k], i2 = idx[(k + 1) % idx.Count];
                    var a = p[i0]; var b = p[i1]; var c = p[i2];
                    float cross = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                    if (cross * sign < -1e-9f) continue;
                    // a point on a straight run (a plank's joint) is no corner: drop it, nothing to draw
                    if (Mathf.Abs(cross) <= 1e-9f) { idx.RemoveAt(k); clipped = true; break; }
                    bool inside = false;
                    foreach (int j in idx)
                    {
                        if (j == i0 || j == i1 || j == i2) continue;
                        if (Inside(p[j], a, b, c, sign)) { inside = true; break; }
                    }
                    if (inside) continue;
                    result.Add((i0, i1, i2));
                    idx.RemoveAt(k);
                    clipped = true;
                    break;
                }
                if (!clipped) break;
            }
            if (idx.Count == 3) result.Add((idx[0], idx[1], idx[2]));
            else for (int k = 1; k + 1 < idx.Count; k++) result.Add((idx[0], idx[k], idx[k + 1]));
            return result;
        }

        static bool Inside(Vector2 q, Vector2 a, Vector2 b, Vector2 c, float sign)
        {
            float Side(Vector2 p0, Vector2 p1) => ((p1.x - p0.x) * (q.y - p0.y) - (p1.y - p0.y) * (q.x - p0.x)) * sign;
            return Side(a, b) > 0 && Side(b, c) > 0 && Side(c, a) > 0;
        }

        /// <summary>Re-imports the listed models (after the rules change). Bridge: invoke ...SolidUndersides.Reimport</summary>
        public static string Reimport(string off)
        {
            Off = off == "off";
            var paths = AssetDatabase.FindAssets("t:Model").Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => Models.Contains(Path.GetFileNameWithoutExtension(p))).ToList();
            AssetDatabase.StartAssetEditing();
            try { foreach (var p in paths) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate); }
            finally { AssetDatabase.StopAssetEditing(); Off = false; }
            return $"{paths.Count} models re-imported";
        }
    }
}
