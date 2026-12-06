using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hakaton.Expeditions;
using Hakaton.Expeditions.Cards;
using Hakaton.Feel;
using Hakaton.OldApiary;
using Hakaton.WorldAssembly.Unity;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace Hakaton.WorldAssembly.EditorTools
{
    /// <summary>
    /// Generator tool for the endless world (Kayospace «Открытый мир v2», «генератор-инструмент»): builds one prefab
    /// per chunk shape and variant from <see cref="TileTerrain"/> — crooked low-poly ground with Old Apiary ground
    /// materials, water and thickets as card obstacles, bridges, logs and ForestArt dressing, sockets for finds and
    /// creatures, and the chunk's own navigation — then fills the chunk catalogue. The prefabs are the source of truth:
    /// edit them by hand afterwards; rebuilding overwrites them.
    /// </summary>
    public static class ChunkPrefabBuilder
    {
        const string Root = "Assets/WorldAssembly/Chunks";
        const string CataloguePath = "Assets/WorldAssembly/Chunk catalogue.asset";
        const string ContentPath = "Assets/WorldAssembly/World content.asset";
        const float Step = .5f;
        const float Plateau = 6f, CanyonDepth = 5f;

        static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();

        [MenuItem("Hakaton/World/Rebuild chunk prefabs")]
        static void Menu()
        {
            if (EditorUtility.DisplayDialog("Rebuild chunk prefabs", "Every chunk prefab in " + Root + " will be generated anew; hand edits are lost.", "Rebuild", "Cancel"))
                Debug.Log(BuildAll());
        }

        public static string BuildAll()
        {
            materials.Clear();
            prefabs.Clear();
            ChunkMerge.ForgetLods();
            // Collision copies are made anew with the chunks that use them.
            collisionCopies.Clear();
            hulls.Clear();
            AssetDatabase.DeleteAsset(CollisionPath);
            Directory.CreateDirectory(Root);
            RiverMaterial();
            var catalogue = AssetDatabase.LoadAssetAtPath<ChunkCatalog>(CataloguePath);
            if (!catalogue)
            {
                catalogue = ScriptableObject.CreateInstance<ChunkCatalog>();
                AssetDatabase.CreateAsset(catalogue, CataloguePath);
            }
            catalogue.entries.Clear();
            int count = 0;
            var stale = new HashSet<string>(AssetDatabase.FindAssets("", new[] { Root }).Select(AssetDatabase.GUIDToAssetPath).Where(p => !AssetDatabase.IsValidFolder(p)));
            void Add(TileShape shape, string variant, Biome biome, SwampZone part = SwampZone.Mire)
            {
                var view = Build(shape, variant, biome, part, out string data, out var built);
                catalogue.entries.Add(new ChunkCatalog.Entry { shape = shape.Id, variant = variant, biome = ChunkCatalog.Land(built, part), prefab = view });
                stale.Remove(AssetDatabase.GetAssetPath(view.gameObject));
                stale.Remove(data);
                count++;
            }
            foreach (var shape in TileShapes.All)
                foreach (var variant in shape.Variants)
                {
                    // The forest: everything but the rotten swamp's own scenes. The swamp (Kayospace «Биом: Гнилая топь»):
                    // its scenes, and the channels of the rivers that run through it; its landmarks are swamp by kind.
                    bool inSwamp = TileShapes.IsSwampScene(variant.Id) || shape.Kind == ShapeKind.Shore;
                    Add(shape, variant.Id, inSwamp ? Biome.Swamp : Biome.Forest);
                    // The swamp's parts (the reach, the drowned wood, the moss fields, the burnt swamp): its scenes and
                    // shores built for each; cliffs and landmarks are the same in all.
                    if (inSwamp)
                        foreach (SwampZone part in System.Enum.GetValues(typeof(SwampZone)))
                            if (part != SwampZone.Mire) Add(shape, variant.Id, Biome.Swamp, part);
                    // The cliffs of the swamp's raised terraces: the same steps, dressed as the swamp.
                    if (shape.Kind == ShapeKind.Cliff) Add(shape, variant.Id, Biome.Swamp);
                }
            // Variants that are gone (an old scene list) leave no prefabs behind.
            foreach (var path in stale) AssetDatabase.DeleteAsset(path);
            EditorUtility.SetDirty(catalogue);
            EnsureContent();
            AssetDatabase.SaveAssets();
            return $"built {count} chunk prefabs, removed {stale.Count} old assets";
        }

        // ---------- one chunk ----------

        static ChunkView Build(TileShape shape, string variant, Biome biome, SwampZone part, out string data, out Biome built)
        {
            var terrain = new TileTerrain(shape, variant, Plateau, CanyonDepth, biome, part);
            built = terrain.Biome;
            swamp = built == Biome.Swamp;
            zone = swamp ? part : SwampZone.Mire;
            string folder = $"{Root}/{shape.Id}";
            Directory.CreateDirectory(folder);
            // A forest shape built for the swamp (a river's channel) has a name of its own.
            string name = swamp && !TileShapes.IsSwampScene(variant) && shape.Kind != ShapeKind.Landmark ? $"{shape.Id} {variant} swamp" : $"{shape.Id} {variant}";
            if (zone != SwampZone.Mire) name += " " + zone.ToString().ToLowerInvariant();
            string meshPath = $"{folder}/{name} data.asset";
            data = meshPath;
            AssetDatabase.DeleteAsset(meshPath);
            dataPath = meshPath;

            placed.Clear();
            fixedInPlace.Clear();
            var go = new GameObject(name);
            var view = go.AddComponent<ChunkView>();
            view.shapeId = shape.Id;
            view.variantId = variant;
            var rng = new System.Random(name.GetHashCode());

            var ground = new GameObject("Ground");
            ground.transform.SetParent(go.transform, false);
            var (mesh, mats) = Ground(terrain);
            mesh.name = name + " ground";
            // The ground mesh is the main asset; water, ice and navigation are added to it.
            AssetDatabase.CreateAsset(mesh, meshPath);
            ground.AddComponent<MeshFilter>().sharedMesh = mesh;
            ground.AddComponent<MeshRenderer>().sharedMaterials = mats;
            groundCollider = ground.AddComponent<MeshCollider>();
            groundCollider.sharedMesh = mesh;
            Physics.SyncTransforms();
            view.worldUv = new[] { ground.GetComponent<MeshFilter>() };

            var obstacles = new List<WorldObstacle>();
            if (terrain.Wet) obstacles.Add(Water(go.transform, terrain, meshPath, name, false));
            if (terrain.Wet && terrain.Scene != null && terrain.Scene.Pools.Any(pool => pool.Bog)) obstacles.Add(Water(go.transform, terrain, meshPath, name, true));
            SunkenSpot(view, terrain);
            if (shape.Kind == ShapeKind.Maze && terrain.Forest != null)
            {
                ForestWalls(go.transform, terrain, rng);
                if (terrain.Forest.Deadfall && terrain.Forest.Alcove.HasValue) obstacles.Add(DeadfallPiece(go.transform, terrain, rng));
                if (terrain.Forest.Hollow) HollowTrunk(go.transform, terrain);
            }
            else if (shape.Kind == ShapeKind.Maze) StoneWalls(go.transform, terrain, rng);
            if (terrain.Scene != null) ScenePieces(go.transform, terrain, rng, obstacles);
            if (terrain.Scene != null) Places(view, terrain);
            view.gasVents = go.GetComponentsInChildren<GasVent>(true);
            view.tarSpots = go.GetComponentsInChildren<SwampTarSpot>(true);
            view.obstacles = obstacles.ToArray();

            Crossings(go.transform, terrain, rng);
            Dress(go.transform, terrain, rng);
            charred.Clear();
            if (zone == SwampZone.Burnt) Char();
            Interactive(view);
            view.navMesh = Bake(go, terrain, name);
            if (view.navMesh) AssetDatabase.AddObjectToAsset(view.navMesh, meshPath);
            Sockets(view, terrain, rng);

            if (shape.Id == Landmarks.StartHill.PartId(1, 1))
            {
                // The top of the start hill, facing north.
                var pose = new GameObject("Departure pose").transform;
                pose.SetParent(go.transform, false);
                pose.localPosition = new Vector3(0, GroundY(terrain, new Vector2(8, 8.6f)) + .1f, .6f);
                view.departurePose = pose;
            }

            view.edgeHeights = EdgeHeights(terrain);
            // Roads climb a cliff by its ramp, from its foot to its top.
            if (shape.Kind == ShapeKind.Cliff && terrain.Ramps.Count > 0)
            {
                var ramp = terrain.Ramps[0];
                view.roadGuide = new[] { new Vector3(ramp.A.x - 8, 0, ramp.A.y - 8), new Vector3(ramp.B.x - 8, Plateau, ramp.B.y - 8) };
            }
            // The still dressing drawn by material: a dozen draws a chunk instead of hundreds.
            ChunkMerge.Merge(go, meshPath, name);
            CullDetail(go.transform);

            string prefabPath = $"{folder}/{name}.prefab";
            var saved = PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            Object.DestroyImmediate(go);
            return saved.GetComponent<ChunkView>();
        }

        // ---------- ground ----------

        enum Surface { Main, Rock, Bank, Bed, Path, Humus, Count }

        static (Mesh, Material[]) Ground(TileTerrain t)
        {
            int n = Mathf.RoundToInt(TileTerrain.Size / Step);
            var pos = new Vector3[(n + 1) * (n + 1)];
            for (int i = 0; i <= n; i++)
                for (int j = 0; j <= n; j++)
                {
                    var p = new Vector2(i * Step, j * Step);
                    // Crooked: interior vertices wander a little; edge vertices stay exact.
                    float fade = TileTerrain.EdgeFade(p, 1.5f);
                    var q = p + new Vector2(t.Noise(p, 1.3f, 21), t.Noise(p, 1.3f, 22)) * .14f * fade;
                    pos[i * (n + 1) + j] = new Vector3(q.x - 8, t.Height(q), q.y - 8);
                }
            var verts = new List<Vector3>();
            var subs = new List<int>[(int)Surface.Count];
            for (int s = 0; s < subs.Length; s++) subs[s] = new List<int>();
            void Tri(int a, int b, int c)
            {
                Vector3 A = pos[a], B = pos[b], C = pos[c];
                var normal = Vector3.Cross(B - A, C - A).normalized;
                var centre = (A + B + C) / 3;
                var p = new Vector2(centre.x + 8, centre.z + 8);
                var kind = Classify(t, p, centre.y, normal);
                int index = verts.Count;
                verts.Add(A); verts.Add(B); verts.Add(C);
                subs[(int)kind].Add(index); subs[(int)kind].Add(index + 1); subs[(int)kind].Add(index + 2);
            }
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    int a = i * (n + 1) + j, b = (i + 1) * (n + 1) + j, c = (i + 1) * (n + 1) + j + 1, d = i * (n + 1) + j + 1;
                    // Alternate the diagonal for a less regular look; winding keeps normals up.
                    if (((i + j) & 1) == 0) { Tri(a, d, c); Tri(a, c, b); }
                    else { Tri(a, d, b); Tri(d, c, b); }
                }
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.subMeshCount = subs.Length;
            for (int s = 0; s < subs.Length; s++) mesh.SetTriangles(subs[s], s);
            mesh.SetUVs(0, verts.Select(v => new Vector2(v.x, v.z) / 4f).ToList());
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var mats = new Material[subs.Length];
            mats[(int)Surface.Main] = GroundMat(MainGround(t));
            mats[(int)Surface.Rock] = GroundMat("OA_Ground_Rock");
            mats[(int)Surface.Bank] = GroundMat("OA_Ground_Path");
            mats[(int)Surface.Humus] = GroundMat("OA_Ground_Humus");
            mats[(int)Surface.Bed] = GroundMat("OA_Ground_Bed");
            mats[(int)Surface.Path] = GroundMat("OA_Ground_Path");
            if (t.Biome == Biome.Swamp)
            {
                // The swamp keeps the forest's moss at its edges (no seam with a forest neighbour); round its water the
                // ground is its own silt and peat.
                mats[(int)Surface.Bed] = SwampGround("SW_Ground_Mud", "T_Swamp_Mud");
                mats[(int)Surface.Bank] = SwampGround("SW_Ground_Peat", "T_Swamp_Peat");
                mats[(int)Surface.Humus] = SwampGround("SW_Ground_Peat", "T_Swamp_Peat");
                mats[(int)Surface.Path] = SwampGround("SW_Ground_Peat", "T_Swamp_Peat");
                // The burnt swamp keeps the swamp's own ground: an ash ground of its own met the forest's moss and the
                // swamp's peat at hard straight seams. Charred wood, ash on the water and smoke say it burnt.
            }
            return (mesh, mats);
        }

        static Surface Classify(TileTerrain t, Vector2 p, float h, Vector3 normal)
        {
            if (normal.y < .72f) return Surface.Rock;
            if (t.Wet && h < TileTerrain.WaterLevel + .05f) return Surface.Bed;
            if (t.Wet && h < .08f && t.NearWater(p, .8f)) return Surface.Bank;
            if (t.Shape.Kind == ShapeKind.Canyon && h < -t.CanyonDepth + .4f) return Surface.Bed;
            if (t.OnRamp(p)) return Surface.Path;
            if (t.Forest != null) return t.Forest.IsWall(p) ? Surface.Humus : t.Forest.OnTrail(p) ? Surface.Path : Surface.Main;
            if (t.Shape.Kind == ShapeKind.Maze) return t.InMazeWall(p) ? Surface.Humus : Surface.Path;
            if (t.SceneFloor(p) || t.SceneTrail(p)) return Surface.Path;
            if (t.SceneThicket(p)) return Surface.Humus;
            // The swamp's peat where its water reaches, the forest's moss on the dry side of a shore: chunks meet on
            // the same ground at every edge.
            // The moss fields: their land is moss, only the water's edge is peat.
            if (t.Zone == SwampZone.Moss && h > TileTerrain.WaterLevel + .14f) return Surface.Main;
            if (t.Biome == Biome.Swamp && t.Wetness(p) > .3f) return Surface.Humus;
            return Surface.Main;
        }

        /// <summary>One ground everywhere, so chunks never show their borders; variety comes from rock, paths and dressing.</summary>
        static string MainGround(TileTerrain t) => "OA_Ground_Moss";

        const string GroundMaterials = "Assets/WorldAssembly/Materials/Ground";

        /// <summary>
        /// The world's own copy of an Old Apiary ground material on Hakaton/World Ground Lit: same textures, tinted by
        /// biome. Made once; edit it freely afterwards (rebuilding keeps it).
        /// </summary>
        static Material GroundMat(string name)
        {
            string path = $"{GroundMaterials}/{name}.mat";
            if (materials.TryGetValue(path, out var cached)) return cached;
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m)
            {
                var original = Mat(name);
                var shader = Shader.Find("Hakaton/World Ground Lit");
                if (!original || !shader) return original;
                Directory.CreateDirectory(GroundMaterials);
                m = new Material(original) { name = name, shader = shader };
                AssetDatabase.CreateAsset(m, path);
            }
            materials[path] = m;
            return m;
        }

        /// <summary>A swamp ground: the world ground material with a swamp texture (made once; edit it freely afterwards).</summary>
        static Material SwampGround(string name, string texture, Color? tint = null)
        {
            string path = $"{GroundMaterials}/{name}.mat";
            if (materials.TryGetValue(path, out var cached)) return cached;
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m)
            {
                var source = GroundMat("OA_Ground_Humus");
                m = new Material(source) { name = name };
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/SwampArt/Textures/{texture}.png");
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
                if (tint.HasValue && m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint.Value);
                AssetDatabase.CreateAsset(m, path);
            }
            materials[path] = m;
            return m;
        }

        /// <summary>The chunk being built belongs to the rotten swamp: its art, its water, its dressing.</summary>
        static bool swamp;
        /// <summary>The part of the swamp the chunk is built for.</summary>
        static SwampZone zone;

        static Material Mat(string name)
        {
            if (materials.TryGetValue(name, out var m)) return m;
            string path = name.StartsWith("Assets/") ? name : $"Assets/OldApiary/Materials/{name}.mat";
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) Debug.LogWarning("[World] missing material " + path);
            materials[name] = m;
            return m;
        }

        // ---------- water ----------

        /// <summary>
        /// The chunk's water (<paramref name="bog"/> false) or its bog windows (true, Kayospace «Биом: Гнилая топь»:
        /// mire of its own colour that swallows slowly, <see cref="BogMire"/>). The swamp's water is murky.
        /// </summary>
        static WorldObstacle Water(Transform parent, TileTerrain t, string assetPath, string name, bool bog)
        {
            // Water surface: grid cells with water under any corner, flat at the water level; flow along the river.
            // Each obstacle measures its depth from its own cells (the lake's water drowns, the bog swallows slowly).
            bool hasBog = t.Scene != null && t.Scene.Pools.Any(pool => pool.Bog);
            var water = WaterMesh(t, name + (bog ? " bog" : " water"), cell => t.IsBog(cell) == bog, false);
            AssetDatabase.AddObjectToAsset(water, assetPath);
            // What shows is one surface over both, the mire blending into the water round its window (UV1: how much
            // mire), so a bog window is a round dark patch with a soft edge rather than a pasted square of cells.
            Mesh look = null;
            if (hasBog && !bog)
            {
                look = WaterMesh(t, name + " water look", cell => true, true);
                AssetDatabase.AddObjectToAsset(look, assetPath);
            }
            // No baked ice: the Ice card freezes water in a radius as a card-made IcePatch.

            var root = new GameObject(bog ? "Bog" : "Water");
            root.transform.SetParent(parent, false);
            var bounds = water.bounds;
            var barrier = root.AddComponent<BoxCollider>();
            barrier.isTrigger = true;
            barrier.center = new Vector3(bounds.center.x, -1.0f, bounds.center.z);
            barrier.size = new Vector3(bounds.size.x + .2f, 2.6f, bounds.size.z + .2f);

            var surface = new GameObject("Surface (Water layer)") { layer = 4 };
            surface.transform.SetParent(root.transform, false);
            surface.AddComponent<MeshCollider>().sharedMesh = water;

            var visual = new GameObject("Water mesh");
            visual.transform.SetParent(root.transform, false);
            visual.AddComponent<MeshFilter>().sharedMesh = water;
            var waterMat = Mat(swamp ? "Assets/WorldAssembly/Materials/Swamp water.mat" : "Assets/WorldAssembly/Materials/River water.mat");
            var renderer = visual.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = waterMat;
            if (hasBog)
            {
                // The obstacles' own cells stay for their depth; the shared look is drawn under the water's.
                renderer.enabled = false;
                if (look)
                {
                    var shown = new GameObject("Water mesh");
                    shown.transform.SetParent(visual.transform, false);
                    shown.AddComponent<MeshFilter>().sharedMesh = look;
                    shown.AddComponent<MeshRenderer>().sharedMaterial = waterMat;
                }
            }

            var obstacle = root.AddComponent<WorldObstacle>();
            obstacle.kind = ObstacleKind.Lake;
            obstacle.barrier = barrier;
            obstacle.intact = visual;
            obstacle.waterSurface = surface.GetComponent<Collider>();
            obstacle.tint = bog ? new Color(.5f, .38f, .22f) : swamp ? new Color(.55f, .66f, .42f) : new Color(.55f, .85f, 1f);
            Feedback(obstacle, "883ca243c76bf4c7788012001a4f876b", null, "aedb344531d8648dc9cce21ac4fd52e3", null);
            if (bog)
            {
                var mire = root.AddComponent<BogMire>();
                mire.gulp = AssetDatabase.LoadAssetAtPath<VfxBurst>("Assets/Game/Prefabs/Cards/TarPuddle/Tar splash.prefab");
                mire.sinkLoop = Cue("bog-sink");
                mire.lungeSound = Cue("bog-lunge");
                mire.swallowSound = Cue("bog-swallow");
            }
            return obstacle;
        }

        /// <summary>
        /// Flat cells at the water level where the water has some depth and <paramref name="take"/> accepts the cell's
        /// centre. With <paramref name="mire"/>, UV1.x says how much of the bog's mire is at each vertex (1 inside its
        /// window, fading out over about a metre round it) for the water shader's mire blend.
        /// </summary>
        static Mesh WaterMesh(TileTerrain t, string name, Func<Vector2, bool> take, bool mire)
        {
            int n = Mathf.RoundToInt(TileTerrain.Size / Step);
            var verts = new List<Vector3>();
            var flow = new List<Vector2>();
            var mud = new List<Vector2>();
            var tris = new List<int>();
            float y = TileTerrain.WaterLevel;
            float Mire(Vector2 q) => 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-.9f, .45f, t.BogDistance(q)));
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    var p0 = new Vector2(i * Step, j * Step);
                    // Only where the water has some depth: shallow rims would show as a band of foam.
                    bool any = t.IsDeep(p0) || t.IsDeep(p0 + new Vector2(Step, 0)) || t.IsDeep(p0 + new Vector2(0, Step)) || t.IsDeep(p0 + new Vector2(Step, Step));
                    if (!any || !take(p0 + Vector2.one * Step / 2)) continue;
                    int b = verts.Count;
                    var corners = new[] { p0, p0 + new Vector2(0, Step), p0 + new Vector2(Step, Step), p0 + new Vector2(Step, 0) };
                    foreach (var c in corners)
                    {
                        verts.Add(new Vector3(c.x - 8, y, c.y - 8));
                        mud.Add(new Vector2(mire ? Mire(c) : 0, 0));
                    }
                    var dir = FlowAt(t, p0 + Vector2.one * Step / 2);
                    for (int k = 0; k < 4; k++) flow.Add(dir);
                    tris.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
                }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.SetUVs(0, flow);
            mesh.SetUVs(1, mud);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// The deepest spot of the chunk's open water, if it is deep enough to hide a chest from a wading player
        /// (WorldStreamer.SpawnSunken): its bed, local. Kept off the edges, where the neighbour's water may differ.
        /// </summary>
        static void SunkenSpot(ChunkView view, TileTerrain t)
        {
            view.hasSunkenSpot = false;
            if (!t.Wet) return;
            float best = 1.15f;
            for (float x = 2.5f; x <= 13.5f; x += .5f)
                for (float y = 2.5f; y <= 13.5f; y += .5f)
                {
                    var p = new Vector2(x, y);
                    if (!t.IsWater(p) || t.IsBog(p)) continue;
                    float depth = TileTerrain.WaterLevel - t.Height(p);
                    // A spot deep all round, so the chest lies under water whole.
                    bool round = true;
                    for (int k = 0; k < 6 && round; k++)
                    {
                        var q = p + new Vector2(Mathf.Cos(k * 1.047f), Mathf.Sin(k * 1.047f)) * .8f;
                        round = t.IsWater(q) && !t.IsBog(q) && TileTerrain.WaterLevel - t.Height(q) > 1.05f;
                    }
                    if (!round || depth <= best) continue;
                    best = depth;
                    view.hasSunkenSpot = true;
                    view.sunkenSpot = new Vector3(x - 8, t.Height(p) + .02f, y - 8);
                }
        }

        static Vector2 FlowAt(TileTerrain t, Vector2 p)
        {
            if (t.Shape.Kind != ShapeKind.River || t.Centreline.Count == 0) return Vector2.zero;
            if (t.Shape.Id == "river-end" && Vector2.Distance(p, new Vector2(8, 8)) < TileTerrain.LakeRadius) return Vector2.zero;
            var line = t.Centreline[0];
            float best = float.MaxValue;
            Vector2 dir = Vector2.zero;
            for (int i = 0; i + 1 < line.Length; i++)
            {
                float d = Vector2.Distance(p, (line[i] + line[i + 1]) / 2);
                if (d < best) { best = d; dir = (line[i + 1] - line[i]).normalized; }
            }
            return dir;
        }

        static void Feedback(WorldObstacle obstacle, string react, string loop, string reactSound, string loopSound)
        {
            var so = new SerializedObject(obstacle);
            void Set(string field, string guid, bool vfx)
            {
                if (guid == null) return;
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path)) return;
                Object asset = vfx ? AssetDatabase.LoadAssetAtPath<VfxBurst>(path) : AssetDatabase.LoadAssetAtPath<SfxCue>(path);
                so.FindProperty(field).objectReferenceValue = asset;
            }
            Set("reactVfx", react, true);
            Set("loopVfx", loop, true);
            Set("reactSound", reactSound, false);
            Set("loopSound", loopSound, false);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Flowing water for rivers: the Old Apiary flowing water, with the flow taken from the mesh.</summary>
        static void RiverMaterial()
        {
            const string path = "Assets/WorldAssembly/Materials/River water.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                Directory.CreateDirectory("Assets/WorldAssembly/Materials");
                var source = AssetDatabase.LoadAssetAtPath<Material>("Assets/OldApiary/Materials/OA_WaterFlow.mat");
                if (!source) return;
                mat = new Material(source);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetFloat("_UseMeshFlow", 1);
            // A thin lip of foam: the banks are gentle, so the default shore foam reads as snow.
            mat.SetFloat("_FoamDepth", .1f);
            mat.SetFloat("_ShoreFoam", .12f);
            // Finer pixels and a fainter caustic web: in shallow pools the default web reads as cracked ice, and near
            // the camera the coarse pixels of the foam flicker.
            mat.SetFloat("_PixelsPerMeter", 24);
            mat.SetFloat("_CausticStrength", 1.1f);
            mat.SetFloat("_CausticWidth", .09f);
            mat.SetFloat("_FlowFoam", .22f);
            EditorUtility.SetDirty(mat);
        }

        // ---------- thickets ----------

        static readonly string[] WallRocks = { "FA_RK08_RocksTallGroup", "FA_RK09_CliffWall", "FA_RK03_BoulderLarge", "FA_RK06_BoulderSplit", "FA_RK05_StoneTall" };

        /// <summary>
        /// Walls of a stone maze: the blocks between corridors (and the walled sides) are old overgrown rock that
        /// nothing burns or crosses — one solid barrier each, dressed with tall rocks, ivy, bushes and a tree here and
        /// there; the corridors stay open.
        /// </summary>
        static void StoneWalls(Transform parent, TileTerrain t, System.Random rng)
        {
            float c0 = 8 - TileTerrain.Corridor, c1 = 8 + TileTerrain.Corridor;
            var pieces = new List<Rect>
            {
                Rect.MinMaxRect(0, 0, c0, c0), Rect.MinMaxRect(c1, 0, 16, c0), Rect.MinMaxRect(0, c1, c0, 16), Rect.MinMaxRect(c1, c1, 16, 16),
            };
            if (t.Shape.Mids[0] != Mid.MazeOpen) pieces.Add(Rect.MinMaxRect(c0, c1, c1, 16));
            if (t.Shape.Mids[1] != Mid.MazeOpen) pieces.Add(Rect.MinMaxRect(c1, c0, 16, c1));
            if (t.Shape.Mids[2] != Mid.MazeOpen) pieces.Add(Rect.MinMaxRect(c0, 0, c1, c0));
            if (t.Shape.Mids[3] != Mid.MazeOpen) pieces.Add(Rect.MinMaxRect(0, c0, c0, c1));
            var walls = new GameObject("Stone walls").transform;
            walls.SetParent(parent, false);
            var blocks = new List<(Rect r, Transform block)>();
            var rocks = new List<(Transform block, GameObject rock)>();
            foreach (var r in pieces)
            {
                var block = new GameObject("Wall").transform;
                block.SetParent(walls, false);
                block.localPosition = new Vector3(r.center.x - 8, 0, r.center.y - 8);
                blocks.Add((r, block));
                // Rocks on a loose grid inside the block, tall enough to hide what is behind; solid as they look.
                for (float x = r.xMin + 1f; x < r.xMax - .6f; x += 2.1f)
                    for (float z = r.yMin + 1f; z < r.yMax - .6f; z += 2.1f)
                    {
                        var p = new Vector2(x + (float)rng.NextDouble() * .6f - .3f, z + (float)rng.NextDouble() * .6f - .3f);
                        float s = 1.25f + (float)rng.NextDouble() * .6f;
                        rocks.Add((block, Place(block, "Rocks/" + WallRocks[rng.Next(WallRocks.Length)], t, p, (float)rng.NextDouble() * 360, new Vector3(s, s * (1.3f + (float)rng.NextDouble() * .4f), s))));
                    }
                for (int k = 0; k < 3; k++)
                {
                    var p = new Vector2(Mathf.Lerp(r.xMin + .8f, r.xMax - .8f, (float)rng.NextDouble()), Mathf.Lerp(r.yMin + .8f, r.yMax - .8f, (float)rng.NextDouble()));
                    var green = Place(block, "Plants/" + (k == 0 ? "FA_VG14_IvyLong" : Bushes[rng.Next(Bushes.Length)]), t, p, (float)rng.NextDouble() * 360, Vector3.one * (1.2f + (float)rng.NextDouble() * .5f));
                    if (green) green.transform.position += Vector3.up * 2.4f;
                }
                if (r.width > 5 && r.height > 5 && rng.NextDouble() < .6)
                {
                    // Keeps its collider: a card can hit it and wake it up.
                    Place(block, "Trees/" + Trees[rng.Next(Trees.Length)], t, r.center, (float)rng.NextDouble() * 360, Vector3.one * (.8f + (float)rng.NextDouble() * .6f));
                }
            }
            // No invisible boxes: the rocks are solid as they look and keep out of the corridors; where they leave a way
            // in, another rock.
            float Depth(Vector2 p)
            {
                float best = -1;
                foreach (var (r, _) in blocks)
                    best = Mathf.Max(best, Mathf.Min(Mathf.Min(p.x - r.xMin, r.xMax - p.x), Mathf.Min(p.y - r.yMin, r.yMax - p.y)));
                return best;
            }
            foreach (var (_, rock) in rocks) Fit(rock, t, Depth);
            Seal(parent, t, Depth, .6f, null, p =>
            {
                var home = blocks.OrderBy(b => b.r.Contains(p) ? 0 : 1).First().block;
                float s = 1.2f + (float)rng.NextDouble() * .5f;
                return Fit(Place(home, "Rocks/" + WallRocks[rng.Next(WallRocks.Length)], t, p, (float)rng.NextDouble() * 360, new Vector3(s, s * (1.3f + (float)rng.NextDouble() * .4f), s)), t, Depth)
                    ?? Fit(Place(home, "Rocks/FA_RK05_StoneTall", t, p, (float)rng.NextDouble() * 360, new Vector3(.9f, 1.4f, .9f)), t, Depth);
            }, 80, "stone wall");
        }

        // ---------- alive as the Old Apiary ----------

        /// <summary>Every ForestArt piece placed on the chunk being built, with its asset path ("Plants/FA_VG04_GrassLow").</summary>
        static readonly List<(GameObject go, string asset)> placed = new List<(GameObject, string)>();

        /// <summary>What burns and for how long, by prefab, as the Old Apiary has it. Everything that burns burns away; the style is no longer told apart.</summary>
        static readonly Dictionary<string, (BurnStyle style, float seconds)> BurnRules = new Dictionary<string, (BurnStyle, float)>
        {
            ["FA_VG01_FernLow"] = (BurnStyle.Ash, 1.4f), ["FA_VG02_FernTall"] = (BurnStyle.Ash, 1.6f), ["FA_VG03_FernDrooping"] = (BurnStyle.Ash, 1.4f),
            ["FA_VG04_GrassLow"] = (BurnStyle.Ash, 1.1f), ["FA_VG05_GrassTall"] = (BurnStyle.Ash, 1.4f), ["FA_VG06_GrassSparse"] = (BurnStyle.Ash, 1.1f),
            ["FA_VG07_GrassDrooping"] = (BurnStyle.Ash, 1.3f), ["FA_VG08_BushRound"] = (BurnStyle.Ash, 2.2f), ["FA_VG09_BushTallThorny"] = (BurnStyle.Ash, 2.4f),
            ["FA_VG10_ThornThicket"] = (BurnStyle.Char, 3f), ["FA_VG11_BroadLeavesLow"] = (BurnStyle.Ash, 1.2f), ["FA_VG12_BroadLeavesTall"] = (BurnStyle.Ash, 1.5f),
            ["FA_TR07_YoungStraight"] = (BurnStyle.Ash, 4.5f), ["FA_TR08_YoungBow"] = (BurnStyle.Ash, 4.5f), ["FA_TR09_YoungFork"] = (BurnStyle.Ash, 4.5f),
            ["FA_DW01_LogWhole"] = (BurnStyle.Char, 6f), ["FA_DW02_LogSplit"] = (BurnStyle.Char, 5f), ["FA_DW03_LogHollow"] = (BurnStyle.Char, 6f),
            ["FA_DW04_LogRotten"] = (BurnStyle.Char, 5f), ["FA_DW09_SticksSmall"] = (BurnStyle.Ash, 2f), ["FA_DW10_SticksLarge"] = (BurnStyle.Ash, 2.6f),
            ["FA_DW11_BranchForked"] = (BurnStyle.Ash, 2f), ["FA_DW12_BarkSlab"] = (BurnStyle.Ash, 1.6f),
            ["FA_ST01_FenceSection"] = (BurnStyle.Char, 4f), ["FA_ST02_FenceBroken"] = (BurnStyle.Char, 4f), ["FA_ST03_FenceCorner"] = (BurnStyle.Char, 4f),
            ["FA_ST04_Post"] = (BurnStyle.Char, 4f), ["FA_ST05_PostCrooked"] = (BurnStyle.Char, 4f), ["FA_ST06_GateCrooked"] = (BurnStyle.Char, 4f),
            ["FA_ST07_GateRuined"] = (BurnStyle.Char, 4f), ["FA_ST12_Bench"] = (BurnStyle.Char, 5f),
            ["FA_MK01_SignArrow"] = (BurnStyle.Char, 3f), ["FA_MK02_SignFork"] = (BurnStyle.Char, 3f), ["FA_MK03_SignBroken"] = (BurnStyle.Char, 3f),
            ["FA_MK07_ClothShort"] = (BurnStyle.Ash, 1.2f), ["FA_MK08_ClothLong"] = (BurnStyle.Ash, 1.2f), ["FA_MK09_ClothPennants"] = (BurnStyle.Ash, 1.2f),
            ["FA_MK10_CharmTwigDiamond"] = (BurnStyle.Ash, 1f), ["FA_MK11_CharmHerbs"] = (BurnStyle.Ash, 1f), ["FA_MK17_MobileTwigs"] = (BurnStyle.Ash, 1f),
            ["FA_MK13_CageSmall"] = (BurnStyle.Ash, 2f), ["FA_MK14_CageCrooked"] = (BurnStyle.Ash, 2f),
            ["FA_PR11_SackSmall"] = (BurnStyle.Ash, 2.2f), ["FA_PR12_SackLarge"] = (BurnStyle.Ash, 2.8f), ["FA_PR13_CrateClosed"] = (BurnStyle.Ash, 3.4f),
            ["FA_PR14_CrateOpen"] = (BurnStyle.Ash, 3.4f), ["FA_PR15_HerbBundle"] = (BurnStyle.Ash, 1f),
            ["FA_SP04_Beehive"] = (BurnStyle.Ash, 3.6f), ["FA_SP09_Scarecrow"] = (BurnStyle.Ash, 4f),
            // The rotten swamp (its art's manifests: what burns). The log road is raw wet logs: it does not burn.
            ["SM_SW02_CattailTallLean"] = (BurnStyle.Ash, 1.4f), ["SM_SW02_CattailShortBroken"] = (BurnStyle.Ash, 1.2f), ["SM_SW02_CattailWideArch"] = (BurnStyle.Ash, 1.6f),
            ["SM_SW03_SedgeFan"] = (BurnStyle.Ash, 1.1f), ["SM_SW03_SedgeRosette"] = (BurnStyle.Ash, 1f), ["SM_SW03_SedgeLean"] = (BurnStyle.Ash, 1f),
            ["SM_SW07_LongSnag"] = (BurnStyle.Char, 5f), ["SM_SW07_ForkSnag"] = (BurnStyle.Char, 4.5f), ["SM_SW07_DiagonalSnag"] = (BurnStyle.Char, 5f),
            ["SM_SW08_StiltAlderTall"] = (BurnStyle.Char, 6f), ["SM_SW08_StiltAlderLow"] = (BurnStyle.Char, 5.5f),
            ["SM_SW09_DrownedWillowArch"] = (BurnStyle.Char, 6.5f), ["SM_SW09_DrownedWillowFork"] = (BurnStyle.Char, 6f),
            ["SM_SW10_SnagRootFan"] = (BurnStyle.Char, 5f), ["SM_SW10_SnagLowSideways"] = (BurnStyle.Char, 5f), ["SM_SW10_SnagHollowSplit"] = (BurnStyle.Char, 5f),
            ["SM_SW12_StumpLowClosed"] = (BurnStyle.Char, 4f), ["SM_SW12_StumpTallHollow"] = (BurnStyle.Char, 4.5f),
            ["SM_SW14_RottenBoardwalk"] = (BurnStyle.Char, 4f), ["SM_SW14_RottenBoardwalkSagged"] = (BurnStyle.Char, 4f),
            ["SM_SW15_StakeBare"] = (BurnStyle.Char, 3f), ["SM_SW15_StakeRope"] = (BurnStyle.Char, 3f), ["SM_SW15_StakeRag"] = (BurnStyle.Char, 3f),
            ["SM_SW18_WellSweep"] = (BurnStyle.Char, 5f), ["SM_SW19_WaterFenceRails"] = (BurnStyle.Char, 4f), ["SM_SW19_WaterFenceWattle"] = (BurnStyle.Char, 4f),
            ["SM_SW19_WaterFenceBroken"] = (BurnStyle.Char, 4f), ["SM_SW21_SunkenBoatNarrow"] = (BurnStyle.Char, 4.5f), ["SM_SW21_SunkenBoatWide"] = (BurnStyle.Char, 5f),
            ["SM_SW22_NetRack"] = (BurnStyle.Ash, 2.6f),
            ["SM_SW24_WoodenCrossTall"] = (BurnStyle.Char, 3f), ["SM_SW24_WoodenCrossThinBroken"] = (BurnStyle.Char, 2.6f), ["SM_SW24_WoodenCrossHeavy"] = (BurnStyle.Char, 3.4f),
        };

        /// <summary>
        /// The trees' old upright capsules (local centre, radius, height), from before the bark itself became their
        /// collider: they still measure a tree's footprint when it is placed (<see cref="Footprint"/>).
        /// </summary>
        static readonly Dictionary<string, (Vector3 centre, float radius, float height)[]> TreeCapsules = new Dictionary<string, (Vector3, float, float)[]>
        {
            ["FA_TR01_ThickCrooked"] = new[] { (new Vector3(-.35f, 1.9f, .15f), .95f, 3.9f) },
            ["FA_TR02_TallNarrow"] = new[] { (new Vector3(.28f, 2.6f, 0), .36f, 5.2f) },
            ["FA_TR03_DoubleFork"] = new[] { (new Vector3(-.15f, 1.6f, .05f), .65f, 3.2f) },
            ["FA_TR04_Leaning"] = new[] { (new Vector3(-.25f, 1.4f, .03f), .6f, 2.8f), (new Vector3(-1, 3.5f, 0), .45f, 2f) },
            ["FA_TR05_Zigzag"] = new[] { (new Vector3(.45f, 1.4f, .03f), .6f, 2.8f), (new Vector3(0, 3.8f, 0), .5f, 2.4f) },
            ["FA_TR06_Hollow"] = new[] { (new Vector3(0, 1.8f, 0), .95f, 3.6f) },
            ["FA_TR07_YoungStraight"] = new[] { (new Vector3(.02f, 1.3f, 0), .18f, 2.6f) },
            ["FA_TR08_YoungBow"] = new[] { (new Vector3(-.1f, 1.2f, 0), .2f, 2.4f) },
            ["FA_TR09_YoungFork"] = new[] { (new Vector3(0, .9f, 0), .18f, 1.8f) },
            ["FA_TR10_DeadBare"] = new[] { (new Vector3(-.05f, 2.4f, .02f), .5f, 4.8f) },
            ["FA_TR11_Snapped"] = new[] { (new Vector3(.05f, 1.8f, 0), .5f, 3.6f) },
            ["FA_TR12_Split"] = new[] { (new Vector3(0, 1.5f, 0), .6f, 3f), (new Vector3(0, 3.2f, 0), .55f, 1.6f) },
            ["FA_TR13_Arch"] = new[] { (new Vector3(-1.9f, 1.3f, 0), .62f, 2.6f), (new Vector3(1.92f, 1.3f, 0), .62f, 2.6f) },
            ["FA_TR14_KnottyGiant"] = new[] { (new Vector3(-.3f, 2.2f, .1f), 1.45f, 4.4f), (new Vector3(.2f, 5.6f, -.05f), 1f, 3.4f) },
        };

        /// <summary>Loose things the player and cards push about, with their mass at scale 1 (the Old Apiary's bodies).</summary>
        internal static readonly Dictionary<string, float> LooseMass = new Dictionary<string, float>
        {
            ["FA_DW01_LogWhole"] = 5, ["FA_DW02_LogSplit"] = 3, ["FA_DW04_LogRotten"] = 3, ["FA_DW09_SticksSmall"] = .4f, ["FA_DW10_SticksLarge"] = 1.5f,
            ["FA_DW11_BranchForked"] = .5f, ["FA_DW12_BarkSlab"] = .3f, ["FA_DW03_LogHollow"] = 4,
            ["SM_SW21_SunkenBoatNarrow"] = 12, ["SM_SW21_SunkenBoatWide"] = 16,
            ["FA_PR02_LanternGround"] = .5f, ["FA_PR04_CandleThick"] = .15f, ["FA_PR05_CandlesDish"] = .3f, ["FA_PR06_BottleSquat"] = .2f,
            ["FA_PR07_BottleTall"] = .2f, ["FA_PR09_PotLow"] = .3f, ["FA_PR10_Pitcher"] = .35f, ["FA_PR11_SackSmall"] = .6f, ["FA_PR12_SackLarge"] = 1.2f,
            ["FA_PR13_CrateClosed"] = 1.6f, ["FA_PR14_CrateOpen"] = 1.3f, ["FA_SP04_Beehive"] = 1.8f, ["FA_MK13_CageSmall"] = .5f, ["FA_MK14_CageCrooked"] = .8f,
            // Dormant scenery (2026-11-15): stands still until something touches it, then rolls, tips and slides.
            ["FA_RK01_BoulderSmall"] = 6, ["FA_RK02_BoulderMedium"] = 14, ["FA_RK04_BoulderFlat"] = 9, ["FA_ST12_Bench"] = 6,
            ["FA_SP05_GravestoneSmall"] = 8, ["FA_SP06_GravestoneMedium"] = 12, ["FA_SP07_GravestoneLarge"] = 22, ["FA_MK05_StoneMarkTall"] = 14,
            ["SM_SW15_StakeRag"] = 1.5f, ["SM_SW15_StakeRope"] = 1.5f, ["SM_SW15_StakeBare"] = 1.2f,
            ["SM_SW24_WoodenCrossTall"] = 3, ["SM_SW24_WoodenCrossHeavy"] = 4, ["SM_SW24_WoodenCrossThinBroken"] = 2,
        };

        /// <summary>
        /// Fixed things that come apart under a hard blow, piece by piece where they stood (a Breakable without a
        /// body): the fences, with their kind in Game/Data/Breakables/Fences.
        /// </summary>
        internal static readonly Dictionary<string, string> BreakApart = new Dictionary<string, string>
        {
            ["FA_ST01_FenceSection"] = "Fences/Fence ST01", ["FA_ST02_FenceBroken"] = "Fences/Fence ST02", ["FA_ST03_FenceCorner"] = "Fences/Fence ST03",
            ["SM_SW19_WaterFenceRails"] = "Fences/Fence SW19a", ["SM_SW19_WaterFenceWattle"] = "Fences/Fence SW19b",
            ["SM_SW19_WaterFenceBroken"] = "Fences/Fence SW19c", ["SM_SW25_GraveFenceTilted"] = "Fences/Fence SW25a",
            ["SM_SW25_GraveFenceBroken"] = "Fences/Fence SW25b",
        };

        /// <summary>Hollow loose things, with the shape their convex pieces follow (<see cref="ChunkHulls"/>).</summary>
        static readonly Dictionary<string, ChunkHulls.Shape> Hollow = new Dictionary<string, ChunkHulls.Shape>
        {
            ["SM_SW21_SunkenBoatNarrow"] = ChunkHulls.Shape.Boat, ["SM_SW21_SunkenBoatWide"] = ChunkHulls.Shape.Boat,
            ["FA_DW03_LogHollow"] = ChunkHulls.Shape.Tube,
        };

        static readonly Dictionary<string, Mesh[]> hulls = new Dictionary<string, Mesh[]>();

        /// <summary>Its drawn parts' colliders give way to convex pieces along its walls (one "Hull" child); returns them.</summary>
        static Collider[] HollowShape(GameObject go, string id, ChunkHulls.Shape shape)
        {
            if (!hulls.TryGetValue(id, out var meshes) || meshes.Any(m => !m))
            {
                // Measured on the thing as made (scale 1, upright), shared by every chunk.
                var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ArtPath(id, go)));
                model.transform.SetPositionAndRotation(new Vector3(0, -5000, 0), Quaternion.identity);
                model.transform.localScale = Vector3.one;
                var pieces = ChunkHulls.Pieces(model.transform, shape);
                Object.DestroyImmediate(model);
                meshes = new Mesh[pieces.Count];
                for (int i = 0; i < pieces.Count; i++)
                {
                    meshes[i] = ChunkHulls.Mesh(pieces[i], $"{id} hull {i}");
                    if (!AssetDatabase.LoadAssetAtPath<Mesh>(CollisionPath)) AssetDatabase.CreateAsset(meshes[i], CollisionPath);
                    else AssetDatabase.AddObjectToAsset(meshes[i], CollisionPath);
                }
                hulls[id] = meshes;
            }
            foreach (var c in go.GetComponentsInChildren<Collider>()) if (!c.isTrigger) Object.DestroyImmediate(c);
            var hull = new GameObject("Hull") { layer = go.layer };
            hull.transform.SetParent(go.transform, false);
            foreach (var mesh in meshes)
            {
                var piece = hull.AddComponent<MeshCollider>();
                piece.sharedMesh = mesh;
                piece.convex = true;
            }
            Physics.SyncTransforms();
            return hull.GetComponents<Collider>();
        }

        /// <summary>A hollow thing that stays put after all is hit as drawn again.</summary>
        static void RestoreShape(GameObject go, string asset)
        {
            var hull = go.transform.Find("Hull");
            if (hull) Object.DestroyImmediate(hull.gameObject);
            Shape(go, asset);
        }

        /// <summary>The art prefab a placed thing was made from.</summary>
        static string ArtPath(string id, GameObject go)
        {
            var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(go);
            return source ? AssetDatabase.GetAssetPath(source) : AssetDatabase.FindAssets(id + " t:Prefab").Select(AssetDatabase.GUIDToAssetPath).First(p => p.EndsWith("/" + id + ".prefab"));
        }

        /// <summary>
        /// A boat set in water floats there (<see cref="Floater"/>): the water holds up points along its bottom at the
        /// depth it was set to. One on the bank is a plain loose thing.
        /// </summary>
        static void Afloat(GameObject go, PhysicsProp prop)
        {
            Physics.SyncTransforms();
            var renderers = go.GetComponentsInChildren<Renderer>();
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            if (!Physics.Raycast(new Vector3(b.center.x, b.max.y + 5, b.center.z), Vector3.down, out var water, b.size.y + 10, 1 << 4, QueryTriggerInteraction.Ignore)) return;
            // Along its bottom in its own space: three pairs from stern to bow.
            var local = new Bounds();
            bool any = false;
            foreach (var f in go.GetComponentsInChildren<MeshFilter>())
            {
                if (!f.sharedMesh || ChunkLooks.SoftPart(f.name)) continue;
                foreach (var v in f.sharedMesh.vertices)
                {
                    var p = go.transform.InverseTransformPoint(f.transform.TransformPoint(v));
                    if (any) local.Encapsulate(p); else { local = new Bounds(p, Vector3.zero); any = true; }
                }
            }
            int along = local.size.z >= local.size.x ? 2 : 0, across = along == 2 ? 0 : 2;
            var points = new List<Vector3>();
            foreach (float a in new[] { -.32f, 0, .32f })
                foreach (float s in new[] { -.28f, .28f })
                {
                    var p = local.center;
                    p[along] += a * local.size[along];
                    p[across] += s * local.size[across];
                    p.y = local.min.y + .08f;
                    points.Add(p);
                }
            float draft = water.point.y - go.transform.TransformPoint(points[0]).y;
            if (draft < .05f) return;
            var floater = go.AddComponent<Floater>();
            floater.prop = prop;
            floater.points = points.ToArray();
            floater.draft = draft;
        }

        /// <summary>Loose things that break (Breakable), with their kind in Game/Data/Breakables.</summary>
        internal static readonly Dictionary<string, string> BreakKind = new Dictionary<string, string>
        {
            ["FA_PR09_PotLow"] = "Clay pot", ["FA_PR10_Pitcher"] = "Clay pot", ["FA_PR06_BottleSquat"] = "Bottle", ["FA_PR07_BottleTall"] = "Bottle",
            ["FA_PR13_CrateClosed"] = "Crate", ["FA_PR14_CrateOpen"] = "Crate", ["FA_PR02_LanternGround"] = "Lantern",
            ["FA_SP04_Beehive"] = "Beehive",
        };

        /// <summary>What a loose thing knocks like (PropImpacts); wood when not listed.</summary>
        internal static PropSurface SurfaceOf(string id) =>
            id.Contains("_RK") || id.Contains("_SP05") || id.Contains("_SP06") || id.Contains("_SP07") || id.Contains("_MK05") ? PropSurface.Stone
            : id.Contains("PotLow") || id.Contains("Pitcher") || id.Contains("Bottle") ? PropSurface.Clay
            : id.Contains("Lantern") || id.Contains("Candle") || id.Contains("Cage") ? PropSurface.Metal
            : id.Contains("Sack") ? PropSurface.Soft
            : PropSurface.Wood;

        /// <summary>
        /// Makes the chunk's things as alive as the Old Apiary's (its authoring rules): grass, bushes, young trees, wood,
        /// sacks and hives burn (<see cref="Burnable"/>, run by the streamer's fire field); every tree that stands with
        /// its own collider can be awakened (<see cref="AwakenableTree"/>); light loose things get a body and are pushed
        /// about (<see cref="PhysicsProp"/>). Pieces of card obstacles (thorn walls) keep to their obstacle; dressing
        /// that lost its colliders (inside maze and forest walls) only burns; big pieces (a log bridge) stay put.
        /// </summary>
        static readonly HashSet<GameObject> charred = new HashSet<GameObject>();
        /// <summary>Placed things that never get a body whatever their kind (a ford's stepping stones).</summary>
        static readonly HashSet<GameObject> fixedInPlace = new HashSet<GameObject>();

        /// <summary>
        /// The burnt swamp: everything placed is charred black (its materials' charred copies), what floats is ash grey.
        /// </summary>
        static void Char()
        {
            foreach (var (go, asset) in placed)
            {
                if (!go || asset.StartsWith("VFX/") || go.GetComponentInParent<WorldObstacle>()) continue;
                bool ash = SwampFloating.Any(asset.EndsWith);
                // Wood chars; hummocks, reeds and stones stay as they are; what floats is ash.
                bool wood = asset.Contains("Trees/") || asset.Contains("Deadwood/") || asset.Contains("Buildings/") || asset.Contains("Paths/") || asset.Contains("Graveyard/");
                if (!wood && !ash) continue;
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer) continue;
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) if (mats[i]) mats[i] = Charred(mats[i], ash);
                    r.sharedMaterials = mats;
                }
                charred.Add(go);
            }
        }

        const string BurntMaterials = "Assets/WorldAssembly/Materials/Burnt";

        /// <summary>A charred (or ash grey) copy of a material: a variant of it, darkened. Made once; edit freely.</summary>
        static Material Charred(Material source, bool ash)
        {
            if (source.name.EndsWith(" Charred") || source.name.EndsWith(" Ash")) return source;
            string path = $"{BurntMaterials}/{source.name}{(ash ? " Ash" : " Charred")}.mat";
            if (materials.TryGetValue(path, out var cached)) return cached;
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m)
            {
                Directory.CreateDirectory(BurntMaterials);
                m = new Material(source) { name = Path.GetFileNameWithoutExtension(path) };
                if (AssetDatabase.Contains(source)) m.parent = source;
                var tint = ash ? new Color(.5f, .48f, .46f) : new Color(.26f, .23f, .21f);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
                else if (m.HasProperty("_Color")) m.SetColor("_Color", tint);
                AssetDatabase.CreateAsset(m, path);
            }
            materials[path] = m;
            return m;
        }

        static void Interactive(ChunkView view)
        {
            var burnables = new List<Burnable>();
            var trees = new List<AwakenableTree>();
            var props = new List<PhysicsProp>();
            var apart = new List<Breakable>();
            var pinned = Pinned(view);
            foreach (var (go, asset) in placed)
            {
                if (!go || asset.StartsWith("VFX/") || go.GetComponentInParent<WorldObstacle>()) continue;
                // What burnt long ago neither burns nor wakes.
                if (charred.Contains(go)) continue;
                string id = asset.Substring(asset.LastIndexOf('/') + 1);
                var colliders = go.GetComponentsInChildren<Collider>();
                var scale = go.transform.lossyScale;
                // A hollow thing that may move (a boat, a hollow log) is hit on convex pieces along its walls, not on one
                // hull that would shut it with a lid.
                bool hollow = Hollow.TryGetValue(id, out var hollowShape) && LooseMass.ContainsKey(id) && colliders.Length > 0 && !InWall(go.transform)
                    && !pinned.Contains(go) && Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z)) <= 1.6f;
                if (hollow) colliders = HollowShape(go, id, hollowShape);
                if (BurnRules.TryGetValue(id, out var burn))
                {
                    var b = go.AddComponent<Burnable>();
                    // What dresses a maze or forest wall burns away like anything else: fire cuts through the thorns (Kayosac, 2026-12-05).
                    b.style = burn.style;
                    b.seconds = burn.seconds;
                    burnables.Add(b);
                }
                if ((asset.StartsWith("Trees/") || asset.StartsWith("Swamp/Trees/")) && colliders.Length > 0) trees.Add(go.AddComponent<AwakenableTree>());
                // What makes a wall stays put: a log that rolled off would open it.
                bool loose = LooseMass.TryGetValue(id, out float mass) && colliders.Length > 0 && !InWall(go.transform) && !pinned.Contains(go) && !fixedInPlace.Contains(go)
                    && Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z)) <= 1.6f
                    && colliders.All(c => !(c is MeshCollider mesh) || mesh.convex);
                // A body set into a rock, a trunk or a shed as they are drawn would stick there or jump out of it: it
                // is eased out; one that cannot be stays put.
                if (loose) loose = EaseOut(go, colliders);
                // What stays put is hit as drawn, not by its hull.
                if (!loose && hollow) RestoreShape(go, asset);
                if (!loose) foreach (var c in go.GetComponentsInChildren<Collider>()) if (c is MeshCollider mesh && mesh.convex) mesh.convex = false;
                if (loose)
                {
                    // Dormant: still scenery (a kinematic body, merged with the chunk's look, hit as drawn) until
                    // something touches it (PhysicsProp.Wake). Nothing simulates or draws apart while nobody comes near.
                    if (!hollow) foreach (var c in colliders) if (c is MeshCollider mesh) mesh.convex = false;
                    var body = go.AddComponent<Rigidbody>();
                    body.mass = mass * Mathf.Abs(scale.x * scale.y * scale.z);
                    body.angularDamping = .05f;
                    body.isKinematic = true;
                    body.interpolation = RigidbodyInterpolation.None;
                    body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                    var prop = go.AddComponent<PhysicsProp>();
                    prop.body = body;
                    prop.dormant = true;
                    prop.surface = SurfaceOf(id);
                    props.Add(prop);
                    if (BreakKind.TryGetValue(id, out var kindName))
                        go.AddComponent<Breakable>().kind = AssetDatabase.LoadAssetAtPath<BreakableKind>($"Assets/Game/Data/Breakables/{kindName}.asset");
                    if (hollow && hollowShape == ChunkHulls.Shape.Boat) Afloat(go, prop);
                }
                // A fence stands where it is and comes apart under a hard blow; one that makes a wall stays whole.
                else if (BreakApart.TryGetValue(id, out var apartName) && colliders.Length > 0 && !InWall(go.transform))
                {
                    var breakable = go.AddComponent<Breakable>();
                    breakable.kind = AssetDatabase.LoadAssetAtPath<BreakableKind>($"Assets/Game/Data/Breakables/{apartName}.asset");
                    if (breakable.kind) apart.Add(breakable); else Object.DestroyImmediate(breakable);
                }
            }
            // What turned out to hold something that stays put (decided above: in a wall, too big, could not be eased
            // out) stays put too; that in turn may hold the next one, so round again until nothing changes.
            for (int round = 0; round < 6; round++)
            {
                var holding = Holding(props);
                if (holding.Count == 0) break;
                foreach (var prop in holding)
                {
                    props.Remove(prop);
                    var go = prop.gameObject;
                    if (go.TryGetComponent(out Breakable breakable)) Object.DestroyImmediate(breakable);
                    var body = prop.body;
                    Object.DestroyImmediate(prop);
                    if (body) Object.DestroyImmediate(body);
                    foreach (var c in go.GetComponentsInChildren<MeshCollider>()) c.convex = false;
                }
                Physics.SyncTransforms();
            }
            view.burnables = burnables.ToArray();
            view.trees = trees.ToArray();
            view.props = props.ToArray();
            // A fence that holds what cannot move (a flame, a lantern, a cloth on its post) stays whole.
            foreach (var fence in Holding(apart)) { apart.Remove(fence); Object.DestroyImmediate(fence); }
            view.breakables = apart.ToArray();
        }

        /// <summary>
        /// Loose props that something fixed depends on: a flame, smoke, light or sound on them, a fixed piece resting on
        /// them (straight down from under it) or stuck into them.
        /// </summary>
        static List<T> Holding<T>(List<T> props) where T : Component
        {
            var result = new List<T>();
            if (props.Count == 0) return result;
            var loose = new Dictionary<Collider, T>();
            foreach (var prop in props) foreach (var c in prop.GetComponentsInChildren<Collider>()) if (!c.isTrigger) loose[c] = prop;
            var root = props[0].GetComponentInParent<ChunkView>().transform;
            var ground = root.Find("Ground");
            Physics.SyncTransforms();
            var spots = new List<Vector3>();
            // Flies and bees hang in the air over a yard, not on a thing: they do not hold it.
            foreach (var (go, asset) in placed) if (go && asset.StartsWith("VFX/") && !asset.StartsWith("VFX/Insects/")) spots.Add(go.transform.position);
            foreach (var spot in root.GetComponentsInChildren<AmbientSpot>(true)) spots.Add(spot.transform.position);
            foreach (var light in root.GetComponentsInChildren<Light>(true))
                if (!light.GetComponentInParent<PhysicsProp>()) spots.Add(light.transform.position);
            var marked = new HashSet<T>();
            foreach (var kv in loose)
            {
                var b = kv.Key.bounds;
                b.Expand(new Vector3(.5f, 1.4f, .5f));
                foreach (var at in spots) if (b.Contains(at)) marked.Add(kv.Value);
            }
            foreach (var c in root.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger || loose.ContainsKey(c) || ground && c.transform.IsChildOf(ground)) continue;
                if (c.attachedRigidbody && c.attachedRigidbody.GetComponent<PhysicsProp>()) continue;
                var b = c.bounds;
                if (b.size.y > 2.5f) continue;
                if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) < 1.5f)
                    foreach (var kv in loose)
                        if (kv.Key.bounds.Intersects(b)
                            && Physics.ComputePenetration(c, c.transform.position, c.transform.rotation, kv.Key, kv.Key.transform.position, kv.Key.transform.rotation, out _, out float depth)
                            && depth > .02f)
                            marked.Add(kv.Value);
                foreach (var dx in new[] { -.3f, 0, .3f })
                foreach (var dz in new[] { -.3f, 0, .3f })
                {
                    var from = new Vector3(b.center.x + b.extents.x * dx * 2, b.min.y + .08f, b.center.z + b.extents.z * dz * 2);
                    foreach (var hit in Physics.RaycastAll(from, Vector3.down, .5f, ~(1 << 4), QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                    {
                        if (hit.collider == c || hit.collider.transform.IsChildOf(c.transform)) continue;
                        if (loose.TryGetValue(hit.collider, out var under)) marked.Add(under);
                        break;
                    }
                }
            }
            result.AddRange(marked);
            return result;
        }

        /// <summary>
        /// Loose candidates that must stay put because something else depends on them where they lie: a fire, its smoke
        /// or a sound burns on them (a campfire's sticks), or a piece that is not loose rests on them (a hatchet on a
        /// log). Thrown off, they would leave the flame in the air or the hatchet floating.
        /// </summary>
        static HashSet<GameObject> Pinned(ChunkView view)
        {
            var pinned = new HashSet<GameObject>();
            var candidates = new Dictionary<Collider, GameObject>();
            foreach (var (go, asset) in placed)
            {
                if (!go || asset.StartsWith("VFX/")) continue;
                if (!LooseMass.ContainsKey(asset.Substring(asset.LastIndexOf('/') + 1))) continue;
                foreach (var c in go.GetComponentsInChildren<Collider>()) if (!c.isTrigger) candidates[c] = go;
            }
            if (candidates.Count == 0) return pinned;
            Physics.SyncTransforms();
            // What burns or sounds on it: effects and the scene's sound places, a hand's breadth round them.
            var spots = new List<Vector3>();
            // Flies and bees hang in the air over a yard, not on a thing: they do not hold it.
            foreach (var (go, asset) in placed) if (go && asset.StartsWith("VFX/") && !asset.StartsWith("VFX/Insects/")) spots.Add(go.transform.position);
            foreach (var spot in view.GetComponentsInChildren<AmbientSpot>(true)) spots.Add(spot.transform.position);
            foreach (var light in view.GetComponentsInChildren<Light>(true)) spots.Add(light.transform.position);
            foreach (var at in spots)
                foreach (var kv in candidates)
                {
                    var b = kv.Key.bounds;
                    b.Expand(new Vector3(.5f, 1.4f, .5f));
                    if (b.Contains(at)) pinned.Add(kv.Value);
                }
            // What rests on it: straight down from under each piece that stays put for sure (not loose by kind, or set
            // into a wall, too big, part of an obstacle), the first thing hit.
            bool Fixed(GameObject go, string asset)
            {
                if (!LooseMass.ContainsKey(asset.Substring(asset.LastIndexOf('/') + 1))) return true;
                var s = go.transform.lossyScale;
                return InWall(go.transform) || go.GetComponentInParent<WorldObstacle>() || charred.Contains(go)
                    || Mathf.Max(s.x, Mathf.Max(s.y, s.z)) > 1.6f;
            }
            foreach (var (go, asset) in placed)
            {
                if (!go || asset.StartsWith("VFX/") || !Fixed(go, asset)) continue;
                foreach (var c in go.GetComponentsInChildren<Collider>())
                {
                    if (c.isTrigger) continue;
                    var b = c.bounds;
                    // A small piece stuck into it (a hatchet in a log) goes nowhere without it.
                    if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) < 1.5f)
                        foreach (var kv in candidates)
                            if (kv.Value != go && kv.Key.bounds.Intersects(b)
                                && Physics.ComputePenetration(c, c.transform.position, c.transform.rotation, kv.Key, kv.Key.transform.position, kv.Key.transform.rotation, out _, out float depth)
                                && depth > .02f)
                                pinned.Add(kv.Value);
                    foreach (var dx in new[] { -.3f, 0, .3f })
                    foreach (var dz in new[] { -.3f, 0, .3f })
                    {
                        var from = new Vector3(b.center.x + b.extents.x * dx * 2, b.min.y + .08f, b.center.z + b.extents.z * dz * 2);
                        foreach (var hit in Physics.RaycastAll(from, Vector3.down, .5f, ~(1 << 4), QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                        {
                            if (hit.collider.transform.IsChildOf(go.transform)) continue;
                            if (candidates.TryGetValue(hit.collider, out var under)) pinned.Add(under);
                            break;
                        }
                    }
                }
            }
            return pinned;
        }

        static readonly Collider[] easeHits = new Collider[32];

        /// <summary>Moves a loose thing out of whatever solid it is set into (the ground too); false when it stays in deeper than 3 cm.</summary>
        /// <param name="down">May it be eased downwards? Not in a cave, whose floor is a thin shell it would go through.</param>
        internal static bool EaseOut(GameObject go, Collider[] own, bool down = true)
        {
            for (int pass = 0; pass < 6; pass++)
            {
                Physics.SyncTransforms();
                Vector3 push = Vector3.zero;
                float deepest = 0;
                foreach (var mine in own)
                {
                    var b = mine.bounds;
                    int n = Physics.OverlapBoxNonAlloc(b.center, b.extents + Vector3.one * .02f, easeHits, Quaternion.identity, ~(1 << 4), QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < n; i++)
                    {
                        var other = easeHits[i];
                        if (other.transform.IsChildOf(go.transform) || other.isTrigger) continue;
                        if (!Physics.ComputePenetration(mine, mine.transform.position, mine.transform.rotation, other, other.transform.position, other.transform.rotation, out var away, out float depth)) continue;
                        if (depth > deepest) { deepest = depth; push = away * (depth + .02f); }
                    }
                }
                if (deepest <= .03f) return true;
                if (!down && push.y < -.01f) return false;
                go.transform.position += push;
            }
            return false;
        }

        /// <summary>Lowers a piece whose lowest part stays clear of the ground under it (all of its footprint) onto the ground.</summary>
        static void SinkToBed(GameObject go, TileTerrain t)
        {
            var renderers = go.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0 || !groundCollider) return;
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            var chunk = groundCollider.transform;
            float highest = float.MinValue;
            foreach (var (fx, fz) in new[] { (-.3f, -.3f), (.3f, -.3f), (-.3f, .3f), (.3f, .3f), (0f, 0f) })
            {
                var local = chunk.InverseTransformPoint(new Vector3(b.center.x + b.size.x * fx, 0, b.center.z + b.size.z * fz));
                var at = new Vector2(local.x + 8, local.z + 8);
                highest = Mathf.Max(highest, chunk.TransformPoint(new Vector3(local.x, GroundY(t, at), local.z)).y);
            }
            // Still standing on the ground somewhere under it: left as set.
            if (b.min.y <= highest) return;
            go.transform.position += Vector3.down * (b.min.y - highest + .05f);
            Physics.SyncTransforms();
        }

        /// <summary>
        /// Hangs a piece by its top from the first solid thing over it (a bough, a crown), trying spots from
        /// <paramref name="at"/> in towards <paramref name="toward"/>. False when nothing solid is over any of them.
        /// </summary>
        static bool HangFromAbove(GameObject go, TileTerrain t, Vector2 at, Vector2 toward, float keepOff)
        {
            var renderers = go.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return false;
            Physics.SyncTransforms();
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            float top = b.max.y - go.transform.position.y, height = b.size.y;
            var chunk = go.transform;
            while (chunk.parent) chunk = chunk.parent;
            for (float k = 0; k <= 1.001f; k += .1f)
            {
                var p = Vector2.Lerp(at, toward, k);
                if (Vector2.Distance(p, toward) < keepOff) break;
                var foot = chunk.TransformPoint(new Vector3(p.x - 8, GroundY(t, p), p.y - 8));
                // A bough between 2.2 m (the charm clears a head) and 9 m up.
                var from = foot + Vector3.up * (1.8f + height);
                foreach (var hit in Physics.RaycastAll(from, Vector3.up, 9 - 1.8f - height, ~(1 << 4), QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                {
                    if (hit.collider.transform.IsChildOf(go.transform)) continue;
                    go.transform.position = new Vector3(foot.x, hit.point.y - top + .05f, foot.z);
                    Physics.SyncTransforms();
                    return true;
                }
            }
            return false;
        }

        /// <summary>Tips a piece over onto its side and sets it down on whatever is under it.</summary>
        static void LayDown(GameObject go)
        {
            go.transform.rotation *= Quaternion.Euler(0, 0, 90);
            Physics.SyncTransforms();
            var renderers = go.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            float ground = b.min.y;
            foreach (var hit in Physics.RaycastAll(new Vector3(b.center.x, b.max.y + 1, b.center.z), Vector3.down, b.size.y + 3, ~(1 << 4), QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                if (!hit.collider.transform.IsChildOf(go.transform)) { ground = hit.point.y; break; }
            go.transform.position += Vector3.up * (ground - b.min.y + .01f);
            Physics.SyncTransforms();
        }

        static bool InWall(Transform t)
        {
            for (var p = t.parent; p; p = p.parent)
                if (p.name == "Forest" || p.name == "Stone walls") return true;
            return false;
        }


        // ---------- the giant tangled forest ----------

        /// <summary>Giant trees for the tangle: prefab, trunk radius at scale 1 (its collider), and the scales it grows to.</summary>
        static readonly (string asset, float trunk, float min, float max)[] GiantTrees =
        {
            ("FA_TR14_KnottyGiant", 1.45f, 1.25f, 1.6f),
            ("FA_TR01_ThickCrooked", .95f, 1.8f, 2.3f),
            ("FA_TR06_Hollow", .95f, 1.8f, 2.2f),
            ("FA_TR03_DoubleFork", .65f, 2.2f, 2.7f),
            ("FA_TR12_Split", .6f, 2.2f, 2.6f),
            ("FA_TR02_TallNarrow", .36f, 2.6f, 3.2f),
        };
        static readonly string[] Undergrowth = { "FA_VG02_FernTall", "FA_VG03_FernDrooping", "FA_VG12_BroadLeavesTall", "FA_VG08_BushRound", "FA_VG09_BushTallThorny", "FA_VG02_FernTall" };
        static readonly string[] Fallen = { "FA_DW01_LogWhole", "FA_DW04_LogRotten", "FA_DW02_LogSplit", "FA_DW01_LogWhole" };

        /// <summary>
        /// A cell of the giant tangled forest (Kayospace «Открытый мир v2»): its wall is what stands where the ground
        /// plan calls wall — giant trees two and three times the usual size, root plates, fallen trunks and thorns, each
        /// solid as it looks, with no invisible boxes (<see cref="Seal"/> fills every way in with more of them) — and
        /// dense undergrowth along the lanes; the heart is the greatest tree of all with its shrine, the
        /// reward at its foot. Crowns close over the lanes: under them the air is the forest's (see WorldAtmosphere).
        /// </summary>
        static void ForestWalls(Transform parent, TileTerrain t, System.Random rng)
        {
            var f = t.Forest;
            var root = new GameObject("Forest").transform;
            root.SetParent(parent, false);
            // A giant tree takes the solid pieces round its trunk along (see Own): woken, it leaves its place open.
            var owners = new List<(GameObject go, Vector2 at, float reach)>();
            float Rnd(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
            float EdgeRoom(Vector2 p) => Mathf.Min(Mathf.Min(p.x, 16 - p.x), Mathf.Min(p.y, 16 - p.y));
            void Bare(GameObject go) { if (go) foreach (var c in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c); }
            void NoShadow(GameObject go) { if (go) foreach (var r in go.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
            // A solid piece of the wall near a giant tree is the tree's: woken, the tree takes it along and its place is open.
            // Near by where it was set, or by what it is: a big piece set further off (a root plate at twice its size, a
            // fallen trunk) whose body reaches into a trunk's place goes with that tree first, or the place stays shut by it.
            // One in the places of two trunks cannot go with both: it is left out (null), unless it must stay (keep).
            GameObject Own(GameObject go, Vector2 at, bool keep = false)
            {
                if (!go) return null;
                GameObject owner = null;
                (bool, float) best = (false, float.MaxValue);
                int places = 0;
                foreach (var o in owners)
                {
                    if (!o.go) continue;
                    float s = Vector2.Distance(at, o.at) - o.reach - .8f;
                    bool inPlace = InTrunkPlace(go, o.go, o.reach);
                    if (inPlace) places++;
                    if (!inPlace && s > 0) continue;
                    // In a trunk's place beats near a trunk; then the nearest.
                    if (owner == null || (inPlace && !best.Item1) || (inPlace == best.Item1 && s < best.Item2)) { best = (inPlace, s); owner = o.go; }
                }
                if (places > 1 && !keep) { Object.DestroyImmediate(go); return null; }
                if (owner) go.transform.SetParent(owner.transform, true);
                return go;
            }

            // Grid of points in the tangle, shuffled.
            var points = new List<Vector2>();
            for (float x = .5f; x < 16; x += .5f)
                for (float z = .5f; z < 16; z += .5f)
                    points.Add(new Vector2(x + Rnd(-.2f, .2f), z + Rnd(-.2f, .2f)));
            for (int i = points.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (points[i], points[j]) = (points[j], points[i]); }

            // Giant trees: the biggest that fits at each spot, trunks inside the wall and inside the chunk.
            // They keep their colliders: cards hit them, «Оживление дерева» wakes even the greatest.
            var trunks = new List<(Vector2 at, float radius)>();
            var trees = new GameObject("Giant trees").transform;
            trees.SetParent(root, false);
            GameObject great = null;
            if (f.Heart)
            {
                // Its own collider is the heart's middle (the barrier leaves the trunk out): woken, it leaves the place open.
                great = Place(trees, "Trees/FA_TR14_KnottyGiant", t, f.Hub, Rnd(0, 360), Vector3.one * (ForestLayout.TrunkRadius / 1.45f));
                if (great) TurnClear(great, t, f);
                trunks.Add((f.Hub, ForestLayout.TrunkRadius));
            }
            foreach (var p in points)
            {
                if (trunks.Count >= (f.Heart ? 5 : 7)) break;
                float depth = f.WallDepth(p);
                if (depth < .9f || f.InTrunk(p, 1.5f)) continue;
                foreach (var (asset, trunk, min, max) in GiantTrees)
                {
                    float scale = Rnd(min, max), radius = trunk * scale;
                    if (depth < radius + .3f || EdgeRoom(p) < radius + .4f) continue;
                    if (trunks.Any(q => Vector2.Distance(q.at, p) < q.radius + radius + 1.6f)) continue;
                    if (f.InLog(p, radius + .3f)) continue;
                    // Its roots and low boughs are solid as drawn: they keep out of the lanes (a little over the edge is roots).
                    var tree = Fit(Place(trees, "Trees/" + asset, t, p, Rnd(0, 360), Vector3.one * scale), t, f.WallDepth, .35f);
                    if (!tree) continue;
                    var stands = tree.transform.localPosition;
                    var at = new Vector2(stands.x + 8, stands.z + 8);
                    radius *= tree.transform.localScale.x / scale;
                    trunks.Add((at, radius));
                    owners.Add((tree, at, radius));
                    // Moss and fungus on the big ones.
                    if (radius > 1.4f && rng.NextDouble() < .7)
                    {
                        float a = Rnd(0, Mathf.PI * 2);
                        var side = at + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius * .85f;
                        var fungus = Place(trees, "Plants/FA_VG16_ShelfFungusGroup", null, Vector2.zero, -a * Mathf.Rad2Deg + 90, Vector3.one * Rnd(1.2f, 1.7f));
                        if (fungus) fungus.transform.localPosition = new Vector3(side.x - 8, GroundY(t, side) + Rnd(.9f, 2.2f), side.y - 8);
                        // Solid as it looks; out of the lane, or not at all.
                        fungus = Fit(fungus, t, f.WallDepth);
                        // Goes with its tree when the tree walks off.
                        if (fungus) fungus.transform.SetParent(tree.transform, true);
                    }
                    break;
                }
            }

            // Deadfall: fallen trunks lying along the lanes' sides, root plates and branches deeper in.
            var dead = new GameObject("Deadfall").transform;
            dead.SetParent(root, false);
            var logs = new List<Vector2>();
            foreach (var p in points)
            {
                if (logs.Count >= 5) break;
                float depth = f.WallDepth(p);
                if (depth < .5f || depth > 1.3f || EdgeRoom(p) < 1.5f || f.InLog(p, 1.5f)) continue;
                if (logs.Any(q => Vector2.Distance(q, p) < 3.6f) || trunks.Any(q => Vector2.Distance(q.at, p) < q.radius + .6f)) continue;
                // Along the edge of the lane: across the slope of the wall depth.
                var grad = new Vector2(f.WallDepth(p + Vector2.right * .3f) - f.WallDepth(p - Vector2.right * .3f), f.WallDepth(p + Vector2.up * .3f) - f.WallDepth(p - Vector2.up * .3f));
                if (grad.sqrMagnitude < 1e-4f) continue;
                var along = new Vector2(-grad.y, grad.x).normalized;
                float length = Rnd(3.6f, 5.4f);
                var a = p + along * length * .5f;
                var b = p - along * length * .5f;
                if (f.WallDepth(a) < .25f || f.WallDepth(b) < .25f || EdgeRoom(a) < .4f || EdgeRoom(b) < .4f) continue;
                float yaw = Mathf.Atan2(along.x, along.y) * Mathf.Rad2Deg;
                var log = Fit(Place(dead, "Deadwood/" + Fallen[rng.Next(Fallen.Length)], t, p, yaw, new Vector3(Rnd(1.2f, 1.5f), Rnd(1.2f, 1.5f), length / 3.55f)), t, f.WallDepth);
                if (!log) continue;
                // One in the places of two trunks is left out; its spot stays taken, the wall round it as it was.
                Own(log, p);
                logs.Add(p);
            }
            int plates = 0, sticks = 0;
            foreach (var p in points)
            {
                if (plates >= 3 && sticks >= 4) break;
                float depth = f.WallDepth(p);
                if (EdgeRoom(p) < 1.2f || trunks.Any(q => Vector2.Distance(q.at, p) < q.radius + .5f)) continue;
                if (plates < 3 && depth > 1.3f && logs.All(q => Vector2.Distance(q, p) > 2.2f))
                {
                    Own(Fit(Place(dead, "Deadwood/FA_DW08_StumpUprooted", t, p, Rnd(0, 360), Vector3.one * Rnd(1.8f, 2.5f)), t, f.WallDepth), p);
                    logs.Add(p);
                    plates++;
                }
                else if (sticks < 4 && depth > .2f && depth < 1.4f && logs.All(q => Vector2.Distance(q, p) > 1.6f))
                {
                    Own(Fit(Place(dead, "Deadwood/" + (rng.NextDouble() < .5 ? "FA_DW10_SticksLarge" : "FA_DW11_BranchForked"), t, p, Rnd(0, 360), Vector3.one * Rnd(1.2f, 1.6f)), t, f.WallDepth), p);
                    logs.Add(p);
                    sticks++;
                }
            }

            // Undergrowth thick along the lanes, and behind it brambles over everything the lanes leave: the tangle
            // hides what lies beyond and shows where the barrier stands.
            var growth = new GameObject("Undergrowth").transform;
            growth.SetParent(root, false);
            var green = new List<Vector2>();
            foreach (var p in points)
            {
                if (green.Count >= 40) break;
                float depth = f.WallDepth(p);
                if (depth < .05f || depth > 1f || f.InTrunk(p, .3f) || f.InLog(p)) continue;
                if (green.Any(q => Vector2.Distance(q, p) < 1.05f)) continue;
                var plant = Place(growth, "Plants/" + Undergrowth[rng.Next(Undergrowth.Length)], t, p, Rnd(0, 360), Vector3.one * Rnd(1.8f, 2.7f));
                Bare(plant);
                NoShadow(plant);
                green.Add(p);
            }
            var tangle = new List<Vector2>();
            foreach (var p in points)
            {
                if (tangle.Count >= 56) break;
                float depth = f.WallDepth(p);
                if (depth < .6f || f.InTrunk(p, .3f) || f.InLog(p)) continue;
                if (trunks.Any(q => Vector2.Distance(q.at, p) < q.radius + .15f)) continue;
                if (tangle.Any(q => Vector2.Distance(q, p) < 1.35f) || green.Any(q => Vector2.Distance(q, p) < .8f)) continue;
                double kind = rng.NextDouble();
                GameObject piece;
                bool solid = false;
                if (kind < .5)
                {
                    float w = Rnd(1f, 1.5f);
                    piece = Place(growth, "Plants/FA_VG10_ThornThicket", t, p, Rnd(0, 360), new Vector3(w, w * Rnd(1.8f, 2.6f), w));
                    solid = true;
                }
                else if (kind < .7) piece = Place(growth, "Plants/FA_VG09_BushTallThorny", t, p, Rnd(0, 360), Vector3.one * Rnd(1.6f, 2.3f));
                else if (kind < .85) piece = Place(growth, "Plants/FA_VG12_BroadLeavesTall", t, p, Rnd(0, 360), Vector3.one * Rnd(1.6f, 2.4f));
                else
                {
                    // A broken trunk propped across the tangle.
                    piece = Place(growth, "Deadwood/" + Fallen[rng.Next(Fallen.Length)], t, p, Rnd(0, 360), new Vector3(Rnd(1f, 1.3f), Rnd(1f, 1.3f), Rnd(.8f, 1.2f)));
                    if (piece) piece.transform.rotation *= Quaternion.Euler(Rnd(-18, 18), 0, Rnd(-10, 10));
                    solid = true;
                }
                // Thorns and trunks are as solid as they look (and keep out of the lanes); leaves and ferns are not.
                if (solid) piece = Own(Fit(piece, t, f.WallDepth), p); else Bare(piece);
                NoShadow(piece);
                tangle.Add(p);
            }
            // Roots over the lanes' sides, leaves on the lanes, now and then a web between the trunks.
            var floor = new GameObject("Floor").transform;
            floor.SetParent(root, false);
            int roots = 0, leaves = 0;
            foreach (var p in points)
            {
                if (roots >= 5 && leaves >= 5) break;
                if (f.InLog(p, .2f)) continue;
                float depth = f.WallDepth(p);
                if (roots < 5 && depth > -.5f && depth < .3f && !f.InTrunk(p, .2f))
                {
                    var r = Place(floor, "Plants/FA_VG17_MossOnRoot", t, p, Rnd(0, 360), Vector3.one * Rnd(1.3f, 1.9f));
                    Bare(r);
                    roots++;
                }
                else if (leaves < 5 && depth < -.6f && !f.InTrunk(p, .4f))
                {
                    var l = Place(floor, "Decals/" + (rng.NextDouble() < .5 ? "FA_D11_LeavesPile" : "FA_D12_LeavesTrail"), t, p, Rnd(0, 360), Vector3.one * Rnd(1.2f, 1.8f));
                    Bare(l);
                    leaves++;
                }
            }
            if (rng.NextDouble() < .45 && trunks.Count >= 2)
            {
                var (a, ra) = trunks[0];
                var (b, rb) = trunks[1];
                var web = Place(floor, "Decals/FA_D21_WebDrape", null, Vector2.zero, Mathf.Atan2(b.x - a.x, b.y - a.y) * Mathf.Rad2Deg, Vector3.one * 1.6f);
                var mid = (a + b) / 2;
                if (web) web.transform.localPosition = new Vector3(mid.x - 8, GroundY(t, mid) + 2.4f, mid.y - 8);
                // Hung from a bough over the gap (in towards the nearer trunk), not from the air.
                if (web && !HangFromAbove(web, t, mid, a, ra + .3f)) { Object.DestroyImmediate(web); web = null; }
                if (web) Bare(web);
            }

            if (f.Heart)
            {
                // The shrine of the forest: a mask on the great tree, charms hanging round it, fireflies, a hum.
                var shrine = new GameObject("Heart").transform;
                shrine.SetParent(root, false);
                var toward = (f.PocketSpot - f.Hub).normalized;
                var face = f.Hub + toward * (ForestLayout.TrunkRadius - .1f);
                var mask = Place(shrine, "Markers/FA_MK15_WoodMask", null, Vector2.zero, Mathf.Atan2(toward.x, toward.y) * Mathf.Rad2Deg, Vector3.one * 1.8f);
                if (mask) mask.transform.localPosition = new Vector3(face.x - 8, GroundY(t, face) + 1.4f, face.y - 8);
                // The mask and the charms belong to the great tree: they go with it when it wakes.
                if (mask && great) mask.transform.SetParent(great.transform, true);
                for (int k = 0; k < 4; k++)
                {
                    float a = Mathf.Atan2(toward.y, toward.x) + (k - 1.5f) * .9f;
                    var at = f.Hub + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (ForestLayout.TrunkRadius + 3.2f);
                    var charm = Place(shrine, "Markers/" + (k % 2 == 0 ? "FA_MK17_MobileTwigs" : "FA_MK10_CharmTwigDiamond"), null, Vector2.zero, Rnd(0, 360), Vector3.one * 1.3f);
                    if (charm) charm.transform.localPosition = new Vector3(at.x - 8, GroundY(t, at) + Rnd(2.6f, 3.4f), at.y - 8);
                    // A charm hangs from a bough of the great tree, never from the air (Kayosac, 2026-12-06): moved in
                    // towards the trunk until a bough is over it, hung by its top from there; with none, left out.
                    if (charm && !HangFromAbove(charm, t, at, f.Hub, ForestLayout.TrunkRadius + .5f)) { Object.DestroyImmediate(charm); continue; }
                    Bare(charm);
                    if (charm && great) charm.transform.SetParent(great.transform, true);
                }
                if (great) GreatStair(great.transform, root, t, f);
                var flies = Place(shrine, "VFX/Insects/Fireflies/FirefliesGreen", null, Vector2.zero, 0, Vector3.one);
                if (flies) flies.transform.localPosition = new Vector3(f.Hub.x - 8, GroundY(t, f.PocketSpot) + 1.2f, f.Hub.y - 8);
                for (int k = 0; k < 6; k++)
                {
                    float a = k * Mathf.PI / 3 + Rnd(-.3f, .3f);
                    var at = f.Hub + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (ForestLayout.TrunkRadius + .3f);
                    Bare(Place(shrine, "Plants/FA_VG17_MossOnRoot", t, at, -a * Mathf.Rad2Deg + 90, Vector3.one * Rnd(1.6f, 2.2f)));
                }
            }
            if (f.Glade)
            {
                // Motes drifting in the light over the glade.
                var motes = Place(root, "VFX/Dust/DustFloaty", null, Vector2.zero, 0, Vector3.one * 1.4f);
                if (motes) motes.transform.localPosition = new Vector3(f.Hub.x - 8, GroundY(t, f.Hub) + 1.6f, f.Hub.y - 8);
            }
            // The wall is what stands in it — giant trees, trunks, root plates, thorns — and nothing invisible: where they
            // leave a way in, more thorns (or a stump, a boulder), each with its own collider.
            var thorns = new GameObject("Wall").transform;
            thorns.SetParent(root, false);
            Seal(parent, t, f.WallDepth, .6f, null, p =>
            {
                double kind = rng.NextDouble();
                GameObject piece;
                if (kind < .75)
                {
                    float w = Rnd(1.1f, 1.5f);
                    piece = Place(thorns, "Plants/FA_VG10_ThornThicket", t, p, Rnd(0, 360), new Vector3(w, w * Rnd(1.8f, 2.4f), w));
                }
                else if (kind < .9) piece = Place(thorns, "Deadwood/FA_DW08_StumpUprooted", t, p, Rnd(0, 360), Vector3.one * Rnd(1.2f, 1.6f));
                else piece = Place(thorns, "Rocks/FA_RK06_BoulderSplit", t, p, Rnd(0, 360), Vector3.one * Rnd(1.1f, 1.5f));
                // Kept out of the lanes (and out of the places of two trunks); where nothing that size fits, a small thicket.
                piece = Own(Fit(piece, t, f.WallDepth), p) ?? Own(Fit(Place(thorns, "Plants/FA_VG10_ThornThicket", t, p, Rnd(0, 360), new Vector3(.8f, 1.6f, .8f)), t, f.WallDepth), p, true);
                NoShadow(piece);
                return piece;
            }, 160, "forest wall");
        }


        /// <summary>
        /// Whether the solid body of <paramref name="piece"/> stands in the place of a giant tree's trunk: the column
        /// of the trunk, a walker's shoulder wider, from a little over its foot to over a walker's head. What stands
        /// there would keep the place shut after the tree walks off.
        /// </summary>
        static bool InTrunkPlace(GameObject piece, GameObject tree, float trunk)
        {
            const float Shoulder = .3f, Low = .3f, High = 1.8f;
            Physics.SyncTransforms();
            var foot = tree.transform.position;
            float reach = trunk + Shoulder;
            var solids = piece.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger).ToList();
            if (!solids.Any(c => c.bounds.SqrDistance(new Vector3(foot.x, Mathf.Clamp(foot.y + (Low + High) / 2, c.bounds.min.y, c.bounds.max.y), foot.z)) < reach * reach)) return false;
            int n = Physics.OverlapCapsuleNonAlloc(foot + Vector3.up * Low, foot + Vector3.up * High, reach, trunkHits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (solids.Contains(trunkHits[i])) return true;
            return false;
        }

        static readonly Collider[] trunkHits = new Collider[512];

        /// <summary>
        /// The way up the greatest tree to its lookout: giant shelf fungi winding round the trunk, a walkable ramp hidden
        /// in their caps, and a broad cap at the top with the lookout. The whole stair belongs to the tree: woken, it takes
        /// its fungi with it.
        /// </summary>
        // Wide enough that a walker keeps a clear strip round the bend, not a thread the navigation loses.
        // Under the crown, not into it: a walker stands on the lookout with the leaves over his head.
        const float StairRadius = 3.2f, StairRise = 6.4f, StairSweepDeg = 290f, StairWidth = 2f;
        const int StairSteps = 26;

        /// <summary>Where the great tree's stair starts round its trunk: its foot faces the first way in, a little to the side.</summary>
        static float StairStart(ForestLayout f)
        {
            for (int s = 0; s < 4; s++)
                if (f.Open[s])
                {
                    var d = ForestLayout.Middle[s] - f.Hub;
                    return Mathf.Atan2(d.y, d.x) + 50 * Mathf.Deg2Rad;
                }
            return 0;
        }

        /// <summary>
        /// The great tree is solid as drawn — its roots, boughs and crown — so it is turned until the way up its stair
        /// and the lookout at the top keep a walker's room clear of it (tried every 5°; the clearest wins).
        /// </summary>
        static void TurnClear(GameObject tree, TileTerrain t, ForestLayout f)
        {
            var chunk = tree.transform;
            while (chunk.parent) chunk = chunk.parent;
            float a0 = StairStart(f), sweep = StairSweepDeg * Mathf.Deg2Rad;
            float h0 = GroundY(t, f.Hub + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * StairRadius) - .05f;
            var way = new List<Vector3>();
            for (int k = 0; k < StairSteps; k++)
            {
                float a = a0 + sweep * (k + .5f) / StairSteps, floor = h0 + StairRise * (k + .5f) / StairSteps;
                // The foot of the stair is stepped onto from outside, over the roots by the trunk.
                foreach (float r in k < 2 ? new[] { StairRadius, StairRadius + .5f } : new[] { StairRadius - .5f, StairRadius, StairRadius + .5f })
                    way.Add(new Vector3(f.Hub.x + Mathf.Cos(a) * r - 8, floor, f.Hub.y + Mathf.Sin(a) * r - 8));
            }
            float top = a0 + sweep + .3f;
            for (int k = -1; k <= 1; k++)
                way.Add(new Vector3(f.Hub.x + Mathf.Cos(top + k * .15f) * (StairRadius + .2f) - 8, h0 + StairRise, f.Hub.y + Mathf.Sin(top + k * .15f) * (StairRadius + .2f) - 8));
            float bestYaw = 0;
            int best = int.MaxValue;
            for (int k = 0; k < 72 && best > 0; k++)
            {
                tree.transform.localRotation = Quaternion.Euler(0, k * 5, 0);
                Physics.SyncTransforms();
                int hits = 0;
                foreach (var w in way)
                {
                    var feet = chunk.TransformPoint(w);
                    int n = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * .45f, feet + Vector3.up * 1.6f, .32f, touchHits, ~(1 << 4), QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < n; i++)
                        if (touchHits[i].transform.IsChildOf(tree.transform)) { hits++; break; }
                }
                if (hits < best) { best = hits; bestYaw = k * 5; }
            }
            tree.transform.localRotation = Quaternion.Euler(0, bestYaw, 0);
            Physics.SyncTransforms();
            if (best == 0) return;
            var where = new List<string>();
            for (int i = 0; i < way.Count; i++)
            {
                var feet = chunk.TransformPoint(way[i]);
                int steps = way.Count - 3;
                int n = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * .45f, feet + Vector3.up * 1.6f, .32f, touchHits, ~(1 << 4), QueryTriggerInteraction.Ignore);
                for (int j = 0; j < n; j++)
                    if (touchHits[j].transform.IsChildOf(tree.transform)) { where.Add($"{(i < steps ? "step " + (i + 2) / 3 : "top")} ({touchHits[j].name})"); break; }
            }
            Debug.LogWarning($"[World] {chunk.name}: the great tree still stands in its stair's way at {best} of {way.Count} places: {string.Join(", ", where)}");
        }

        static void GreatStair(Transform tree, Transform root, TileTerrain t, ForestLayout f)
        {
            const float radius = StairRadius, rise = StairRise, sweepDeg = StairSweepDeg, width = StairWidth;
            const int steps = StairSteps;
            var stair = new GameObject("Stair").transform;
            stair.SetParent(root, false);
            float a0 = StairStart(f);
            float sweep = sweepDeg * Mathf.Deg2Rad;
            Vector2 At(float a, float r) => f.Hub + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            float h0 = GroundY(t, At(a0, radius)) - .05f;
            for (int k = 0; k < steps; k++)
            {
                float a = a0 + sweep * k / steps, b = a0 + sweep * (k + 1) / steps;
                Vector2 pa = At(a, radius), pb = At(b, radius);
                float ha = h0 + rise * k / steps, hb = h0 + rise * (k + 1) / steps;
                var from = new Vector3(pa.x - 8, ha, pa.y - 8);
                var to = new Vector3(pb.x - 8, hb, pb.y - 8);
                var step = new GameObject("Step").transform;
                step.SetParent(stair, false);
                var forward = to - from;
                step.localRotation = Quaternion.LookRotation(forward, Vector3.up);
                step.localPosition = (from + to) / 2 - step.localRotation * Vector3.up * .125f;
                var box = step.gameObject.AddComponent<BoxCollider>();
                box.size = new Vector3(width, .25f, forward.magnitude + .2f);
                // Every step is a cap you can see (nothing to stand on that is not there).
                {
                    // A cap from the trunk out over the step: its shelf sticks out of the bark the way the prefab grows it.
                    float m = (a + b) / 2 + sweep / steps * .5f;
                    var bark = At(m, ForestLayout.TrunkRadius - .1f);
                    var inward = -new Vector2(Mathf.Cos(m), Mathf.Sin(m));
                    var cap = Place(stair, "Plants/FA_VG15_ShelfFungus", null, Vector2.zero, Mathf.Atan2(inward.x, inward.y) * Mathf.Rad2Deg, new Vector3(5.5f, 3.6f, 6f));
                    if (cap)
                    {
                        // Solid as drawn too: the shelf over the edge of the step holds a rope and a foot.
                        cap.transform.localPosition = new Vector3(bark.x - 8, (ha + hb) / 2 - .33f, bark.y - 8);
                    }
                }
            }
            // The top: a broad cap to stand on and look out from.
            float top = a0 + sweep + .3f;
            var platform = At(top, radius + .2f);
            var deck = new GameObject("Lookout cap").transform;
            deck.SetParent(stair, false);
            deck.localPosition = new Vector3(platform.x - 8, h0 + rise - .15f, platform.y - 8);
            // Within the broad caps you see: no ledge of air round them.
            var floor = deck.gameObject.AddComponent<BoxCollider>();
            floor.size = new Vector3(2.6f, .3f, 2.6f);
            var topInward = -new Vector2(Mathf.Cos(top), Mathf.Sin(top));
            var group = Place(stair, "Plants/FA_VG16_ShelfFungusGroup", null, Vector2.zero, Mathf.Atan2(topInward.x, topInward.y) * Mathf.Rad2Deg, new Vector3(8, 4, 8));
            if (group)
            {
                var bark = At(top, ForestLayout.TrunkRadius - .1f);
                group.transform.localPosition = new Vector3(bark.x - 8, h0 + rise - .5f, bark.y - 8);
            }
            var lantern = Place(stair, "Props/FA_PR02_LanternGround", null, Vector2.zero, 0, Vector3.one);
            if (lantern)
            {
                var spot = At(top + .25f, radius + .9f);
                lantern.transform.localPosition = new Vector3(spot.x - 8, h0 + rise, spot.y - 8);
            }
            stair.SetParent(tree, true);
        }

        /// <summary>
        /// A giant hollow trunk lying along a lane, half sunk in the ground: the lane runs through it. It keeps its own
        /// shape as its collider, so inside it is open and its walls are solid.
        /// </summary>
        static void HollowTrunk(Transform parent, TileTerrain t)
        {
            var f = t.Forest;
            const float scale = 4.6f;
            float low = float.MaxValue;
            for (float k = -.5f; k <= .5f; k += .1f) low = Mathf.Min(low, GroundY(t, f.LogAt + f.LogDir * f.LogLength * k));
            var log = Place(parent, "Deadwood/FA_DW03_LogHollow", null, Vector2.zero, Mathf.Atan2(f.LogDir.x, f.LogDir.y) * Mathf.Rad2Deg, new Vector3(scale, scale, f.LogLength / 2.86f));
            if (!log) return;
            log.name = "Hollow trunk";
            // Sunk so the hollow's floor is the ground: inside, the walk is on the lane itself.
            log.transform.localPosition = new Vector3(f.LogAt.x - 8, low - .97f, f.LogAt.y - 8);
            // Its drawn shape is its collider (Shape): inside it is open, its walls are solid.
        }

        /// <summary>
        /// Deadfall closing the blind alcove of a forest cell: trunks piled across its mouth, a card obstacle like a
        /// thorn thicket — Fire burns it to ashes and the way to the reward at the alcove's end is open.
        /// </summary>
        static WorldObstacle DeadfallPiece(Transform parent, TileTerrain t, System.Random rng)
        {
            var f = t.Forest;
            float Rnd(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
            var root = new GameObject("Deadfall");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = new Vector3(f.DeadfallAt.x - 8, GroundY(t, f.DeadfallAt), f.DeadfallAt.y - 8);
            root.transform.localRotation = Quaternion.Euler(0, Mathf.Atan2(f.DeadfallDir.x, f.DeadfallDir.y) * Mathf.Rad2Deg, 0);
            var live = new GameObject("Deadfall pile").transform;
            live.SetParent(root.transform, false);
            var burnt = new GameObject("Ashes").transform;
            burnt.SetParent(root.transform, false);
            GameObject Piece(Transform under, string asset, Vector3 at, Vector3 euler, Vector3 size)
            {
                var go = Place(under, asset, null, Vector2.zero, 0, size);
                if (!go) return null;
                go.transform.localPosition = at;
                go.transform.localRotation = Quaternion.Euler(euler);
                // The pile is solid as it looks (its pieces' own colliders, merged below); the ashes are not.
                if (under != live) foreach (var c in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
                return go;
            }
            // Trunks across the mouth, one on another, crossing a little.
            for (int k = 0; k < 4; k++)
                Piece(live, "Deadwood/" + Fallen[rng.Next(Fallen.Length)], new Vector3(Rnd(-.3f, .3f), .1f + k * .55f, Rnd(-.45f, .45f)),
                    new Vector3(Rnd(-6, 6), 90 + Rnd(-22, 22), Rnd(-8, 8)), new Vector3(Rnd(1.2f, 1.45f), Rnd(1.2f, 1.45f), Rnd(1f, 1.15f)));
            Piece(live, "Deadwood/FA_DW08_StumpUprooted", new Vector3(Rnd(-1.4f, 1.4f), 0, Rnd(.3f, .7f)), new Vector3(0, Rnd(0, 360), 0), Vector3.one * 1.7f);
            for (int k = 0; k < 3; k++)
                Piece(live, "Deadwood/" + (k % 2 == 0 ? "FA_DW10_SticksLarge" : "FA_DW11_BranchForked"), new Vector3(Rnd(-1.5f, 1.5f), Rnd(.4f, 2f), Rnd(-.6f, .6f)),
                    new Vector3(Rnd(-30, 30), Rnd(0, 360), Rnd(-30, 30)), Vector3.one * Rnd(1.3f, 1.7f));
            // What is left after the fire: a low black heap.
            for (int k = 0; k < 3; k++)
                Piece(burnt, "Plants/FA_VG10_ThornThicketBurnt", new Vector3(-1.2f + k * 1.2f, 0, Rnd(-.3f, .3f)), new Vector3(0, Rnd(0, 360), 0), new Vector3(1.2f, .45f, 1.2f));
            Piece(burnt, "Deadwood/FA_DW09_SticksSmall", new Vector3(Rnd(-.8f, .8f), 0, Rnd(-.3f, .3f)), new Vector3(0, Rnd(0, 360), 0), Vector3.one * 1.4f);
            burnt.gameObject.SetActive(false);
            // Where the pile leaves a gap into the alcove, more trunks and branches across it (they burn with it).
            var chunk = parent;
            while (chunk.parent) chunk = chunk.parent;
            bool Behind(Vector2 p) => f.InAlcove(p) && Vector2.Dot(p - f.DeadfallAt, f.DeadfallDir) > .9f;
            float AlcoveWall(Vector2 p) => f.InAlcove(p) && Vector2.Dot(p - f.DeadfallAt, f.DeadfallDir) > -.6f ? 1 : f.WallDepth(p);
            Seal(chunk, t, f.WallDepth, .6f, Behind, p =>
            {
                var go = Place(live, "Deadwood/" + (rng.NextDouble() < .6 ? Fallen[rng.Next(Fallen.Length)] : "FA_DW08_StumpUprooted"), t, p, Rnd(0, 360), Vector3.one * Rnd(1.1f, 1.4f));
                return Fit(go, t, AlcoveWall) ?? Fit(Place(live, "Deadwood/FA_DW10_SticksLarge", t, p, Rnd(0, 360), Vector3.one * 1.3f), t, AlcoveWall);
            }, 30, "deadfall");
            var barrier = SolidFromParts(live.gameObject, "deadfall");
            var obstacle = root.AddComponent<WorldObstacle>();
            obstacle.kind = ObstacleKind.Thorns;
            obstacle.barrier = barrier;
            obstacle.intact = live.gameObject;
            obstacle.changed = burnt.gameObject;
            obstacle.tint = new Color(1f, .62f, .3f);
            Feedback(obstacle, "1c053b046a88e4e7b8c543f06e64b7e2", "40b80550388374f72a36150a39fb3d81", "a7ef1d25e7e664753b75a51a4803f109", "3070caddd61f843dd8ba16ca7c10784a");
            return obstacle;
        }

        /// <summary>A block of thorns over a rectangle (canonical metres): a wall until Fire burns it.</summary>
        static WorldObstacle ThornPiece(Transform parent, Rect r, System.Random rng, TileTerrain t = null)
        {
            var root = new GameObject("Thorns");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = new Vector3(r.center.x - 8, 0, r.center.y - 8);
            var live = new GameObject("Live thorns");
            live.transform.SetParent(root.transform, false);
            var burnt = new GameObject("Burnt thorns");
            burnt.transform.SetParent(root.transform, false);
            // Kept inside the piece so corridors stay open; tall enough to hide what is behind.
            for (float x = r.xMin + .9f; x < r.xMax - .5f; x += 1.5f)
                for (float z = r.yMin + .8f; z < r.yMax - .5f; z += 1.2f)
                {
                    var p = new Vector2(x + (float)rng.NextDouble() * .6f - .3f, z + (float)rng.NextDouble() * .6f - .3f);
                    float yaw = (float)rng.NextDouble() * 360, s = .85f + (float)rng.NextDouble() * .45f;
                    var a = Place(live.transform, "Plants/FA_VG10_ThornThicket", null, Vector2.zero, yaw, new Vector3(s, s * 1.9f, s));
                    if (a) a.transform.position = root.transform.position + new Vector3(p.x - r.center.x, 0, p.y - r.center.y);
                    var b = Place(burnt.transform, "Plants/FA_VG10_ThornThicketBurnt", null, Vector2.zero, yaw, new Vector3(s, s * .6f, s));
                    if (b) b.transform.position = root.transform.position + new Vector3(p.x - r.center.x, 0, p.y - r.center.y);
                }
            foreach (var c in burnt.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
            // The thicket is solid as it looks: its bushes' own colliders; where they leave a way through, more bushes.
            if (t != null)
            {
                var chunk = parent;
                while (chunk.parent) chunk = chunk.parent;
                float Depth(Vector2 p) => Mathf.Min(Mathf.Min(p.x - r.xMin, r.xMax - p.x), Mathf.Min(p.y - r.yMin, r.yMax - p.y));
                float thick = Mathf.Min(r.width, r.height) / 2;
                Seal(chunk, t, Depth, Mathf.Min(.6f, thick * .7f), null, p =>
                {
                    float yaw = (float)rng.NextDouble() * 360, s = .9f + (float)rng.NextDouble() * .4f;
                    var a = Place(live.transform, "Plants/FA_VG10_ThornThicket", t, p, yaw, new Vector3(s, s * 1.9f, s));
                    var b = Place(burnt.transform, "Plants/FA_VG10_ThornThicketBurnt", t, p, yaw, new Vector3(s, s * .6f, s));
                    if (b) foreach (var c in b.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
                    return a;
                }, 30, "thorns");
            }
            var barrier = SolidFromParts(live, "thorns");
            burnt.SetActive(false);
            var obstacle = root.AddComponent<WorldObstacle>();
            obstacle.kind = ObstacleKind.Thorns;
            obstacle.barrier = barrier;
            obstacle.intact = live;
            obstacle.changed = burnt;
            obstacle.tint = new Color(1f, .62f, .3f);
            Feedback(obstacle, "1c053b046a88e4e7b8c543f06e64b7e2", "40b80550388374f72a36150a39fb3d81", "a7ef1d25e7e664753b75a51a4803f109", "3070caddd61f843dd8ba16ca7c10784a");
            return obstacle;
        }

        // ---------- scenes ----------

        static readonly string[] RidgeStones = { "FA_RK03_BoulderLarge", "FA_RK06_BoulderSplit", "FA_RK08_RocksTallGroup", "FA_RK02_BoulderMedium", "FA_RK05_StoneTall" };

        /// <summary>Set pieces of a plain or plateau-top scene: props, rocks along its ridges, its thicket.</summary>
        static void ScenePieces(Transform parent, TileTerrain t, System.Random rng, List<WorldObstacle> obstacles)
        {
            var scene = t.Scene;
            var group = new GameObject("Scene " + scene.Id).transform;
            group.SetParent(parent, false);
            foreach (var prop in scene.Props)
            {
                // A landmark's things go to the part they stand in.
                if (!t.InPart(prop.At)) continue;
                var go = Place(group, prop.Asset, t, t.Local(prop.At), prop.Yaw, prop.Scale);
                if (!go) continue;
                // Effects over water (mist, a spring's bubbles) sit on its surface, not on the bed.
                if (prop.Asset.StartsWith("VFX/") && t.IsWater(t.Local(prop.At)))
                {
                    var at = go.transform.localPosition;
                    go.transform.localPosition = new Vector3(at.x, TileTerrain.WaterLevel, at.z);
                }
                // Swamp pieces set by the water: so deep that their water line is at the surface, or floating on it.
                if (prop.WaterLine.HasValue || prop.OnWater)
                {
                    var at = go.transform.localPosition;
                    go.transform.localRotation = Quaternion.Euler(0, prop.Yaw, 0);
                    go.transform.localPosition = new Vector3(at.x, TileTerrain.WaterLevel + (prop.OnWater ? .015f : -prop.WaterLine.Value), at.z);
                    Physics.SyncTransforms();
                    // Set by its water line it may stand short of a shallow bed and hang in the water: it goes down to the
                    // bed (Kayosac, 2026-12-06: better sunk than hanging).
                    if (!prop.OnWater) SinkToBed(go, t);
                }
                if (prop.Lift != 0) go.transform.position += Vector3.up * prop.Lift;
                if (prop.Lying) LayDown(go);
                // The drowned mill's wheel turns by itself, with no current to turn it.
                var wheel = go.transform.Find("Wheel");
                if (wheel && prop.Asset.EndsWith("SM_SW20_DrownedMill")) wheel.gameObject.AddComponent<SwampSpin>();
                // Decoration is still solid if it looks solid (a stone circle, a ruined wall): only soft things stay soft.
            }
            foreach (var (at, asset, yaw) in scene.GasVents)
            {
                if (!t.InPart(at)) continue;
                var local = t.Local(at);
                var mound = Place(group, asset, t, local, yaw, Vector3.one);
                if (!mound) continue;
                // Set into the ground up to the mound's ground line.
                mound.transform.position += Vector3.down * (asset.EndsWith("Round") ? .315f : .16f);
                Vent(mound, local, t);
            }
            foreach (var (at, scale) in scene.Beacons)
            {
                if (!t.InPart(at)) continue;
                var local = t.Local(at);
                var mound = Place(group, SwampArt + "Deadwood/SM_SW27_GasVentRound", t, local, 30, Vector3.one * scale);
                if (!mound) continue;
                mound.transform.position += Vector3.down * .315f * scale;
                Physics.SyncTransforms();
                float top = mound.GetComponentsInChildren<Renderer>().Select(r => r.bounds.max.y).DefaultIfEmpty(mound.transform.position.y).Max();
                Beacon(group, new Vector3(mound.transform.position.x, top - .15f, mound.transform.position.z));
            }
            foreach (var (at, radius) in scene.TarSpots)
            {
                if (!t.InPart(at)) continue;
                var local = t.Local(at);
                var spot = new GameObject("Tar spot").AddComponent<SwampTarSpot>();
                spot.transform.SetParent(group, false);
                spot.transform.localPosition = new Vector3(local.x - 8, GroundY(t, local) + .02f, local.y - 8);
                spot.radius = radius;
            }
            // Same stones in every part of a landmark: each part keeps those standing on it.
            var stones = new System.Random(scene.Id.GetHashCode());
            foreach (var (index, spacing) in scene.RidgeRocks)
            {
                var ridge = scene.Ridges[index];
                for (int i = 0; i + 1 < ridge.Line.Length; i++)
                {
                    var a = ridge.Line[i];
                    var ab = ridge.Line[i + 1] - a;
                    int n = Mathf.Max(1, Mathf.RoundToInt(ab.magnitude / spacing));
                    for (int k = 0; k < n; k++)
                    {
                        var p = a + ab * ((k + .3f + (float)stones.NextDouble() * .4f) / n);
                        float s = Mathf.Lerp(.75f, 1.15f, (float)stones.NextDouble()) * Mathf.Clamp(ridge.Half / .85f, .7f, 1.1f);
                        float yaw = (float)stones.NextDouble() * 360;
                        string stoneName = RidgeStones[stones.Next(RidgeStones.Length)];
                        // The pass stays open.
                        if (scene.Gaps.Any(g => Vector2.Distance(p, g.Centre) < g.Radius + 1.1f)) continue;
                        if (!t.InPart(p)) continue;
                        var stone = Place(group, "Rocks/" + stoneName, t, t.Local(p), yaw, Vector3.one * s);
                        if (stone) stone.transform.position += Vector3.down * .15f;
                    }
                }
            }
            foreach (var (at, yaw, length) in scene.Walkways)
            {
                if (!t.InPart(at)) continue;
                // A whole trunk across a gully: resting a little sunk at both rims, with a flat walkway on top.
                var along = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
                var dir = new Vector2(along.x, along.z);
                var local = t.Local(at);
                float rest = Mathf.Min(GroundY(t, local + dir * length * .45f), GroundY(t, local - dir * length * .45f)) - .85f;
                // You walk on the trunk itself: its own collider is flat on top.
                var log = Place(group, "Deadwood/FA_DW01_LogWhole", null, Vector2.zero, yaw, new Vector3(2.4f, 2.2f, length / 3.9f));
                if (log) log.transform.localPosition = new Vector3(local.x - 8, rest, local.y - 8);
            }
            foreach (var (line, deck) in scene.Boardwalks)
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    // Plank sections 2 m long on posts, level at the deck height, end to end along the line; each part
                    // keeps the sections that start in it.
                    var a = line[i];
                    var ab = line[i + 1] - a;
                    int n = Mathf.Max(1, Mathf.CeilToInt(ab.magnitude / 2));
                    float yaw = Mathf.Atan2(ab.x, ab.y) * Mathf.Rad2Deg;
                    for (int k = 0; k < n; k++)
                    {
                        var from = a + ab * k / n;
                        if (!t.InPart(from + ab / n * .5f)) continue;
                        var local = t.Local(from);
                        if (t.Biome == Biome.Swamp)
                        {
                            // The swamp's own rotten boardwalk (a section 3.1 m long), standing in the water.
                            // A section runs back from its pivot (the middle of its entry joint): set at the section's far end.
                            var end = t.Local(from + ab / n);
                            var rotten = Place(group, SwampArt + "Paths/SM_SW14_RottenBoardwalk" + (k % 3 == 2 ? "Sagged" : ""), null, Vector2.zero, yaw, new Vector3(1, 1, ab.magnitude / n / 3.1f));
                            if (rotten) rotten.transform.localPosition = new Vector3(end.x - 8, TileTerrain.WaterLevel - .38f + deck * .3f, end.y - 8);
                            continue;
                        }
                        var board = Place(group, "Structures/FA_ST10_Boardwalk", null, Vector2.zero, yaw, new Vector3(1, 1, ab.magnitude / n / 2));
                        if (board) board.transform.localPosition = new Vector3(local.x - 8, deck - .25f, local.y - 8);
                    }
                }
            if (scene.Thicket.HasValue && t.InPart(scene.Thicket.Value.center))
            {
                var r = scene.Thicket.Value;
                obstacles.Add(ThornPiece(group, new Rect(r.position - t.Offset, r.size), rng, t));
            }
        }

        /// <summary>
        /// A gas vent of the rotten swamp on its mound (<see cref="GasVent"/>): the gas column over the mouth is its card
        /// zone; toxic bubbles while it is full, a belch now and then, a fiery flash with a light when it goes off.
        /// </summary>
        static void Vent(GameObject mound, Vector2 local, TileTerrain t)
        {
            var vent = mound.AddComponent<GasVent>();
            vent.radius = 1.1f;
            vent.height = 2.4f;
            vent.depth = .3f;
            var bubbles = Place(mound.transform, "VFX/Bubbles/Stream/ToxicBubbleStream", null, Vector2.zero, 0, Vector3.one * .7f);
            if (bubbles)
            {
                bubbles.transform.localPosition = new Vector3(0, .5f, 0);
                bubbles.transform.localRotation = Quaternion.identity;
                bubbles.transform.localScale = Vector3.one * .7f;
                vent.bubbles = bubbles.GetComponentInChildren<ParticleSystem>();
            }
            vent.belch = AssetDatabase.LoadAssetAtPath<VfxBurst>("Assets/Game/Prefabs/Effects/Retro/Bubble pop.prefab");
            vent.flash = AssetDatabase.LoadAssetAtPath<VfxBurst>("Assets/Game/Prefabs/Effects/Retro/Fire explosion.prefab");
            vent.belchSound = Cue("gas-belch");
            vent.flashSound = Cue("gas-flash");
            var light = new GameObject("Flash light").AddComponent<Light>();
            light.transform.SetParent(mound.transform, false);
            light.transform.localPosition = new Vector3(0, 1.2f, 0);
            light.type = LightType.Point;
            light.color = new Color(1f, .62f, .25f);
            light.range = 9;
            light.intensity = 0;
            light.enabled = false;
            vent.flashLight = light;
        }

        /// <summary>
        /// An eternal flame: a tall blue-green fire of marsh gas with its light, under a "Beacon" object the chunk's
        /// detail culling leaves alone, so it is seen as far as the fog lets anything be seen.
        /// </summary>
        static void Beacon(Transform group, Vector3 at)
        {
            var beacon = new GameObject("Beacon").transform;
            beacon.SetParent(group, false);
            beacon.position = at;
            // The fire's pixels keep the size every fire in the game has (a scaled effect turns into blobs): a column
            // of a few flames at their own size, burning longer and rising faster; no smoke (marsh gas burns clean).
            void Flame(string asset, Vector3 offset, float life, float speed)
            {
                var fx = Place(beacon, asset, null, Vector2.zero, 0, Vector3.one);
                if (!fx) return;
                fx.transform.localPosition = offset;
                foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (ps.name == "Smoke") { ps.gameObject.SetActive(false); continue; }
                    var main = ps.main;
                    main.scalingMode = ParticleSystemScalingMode.Shape;
                    main.startLifetimeMultiplier *= life;
                    main.startSpeedMultiplier *= speed;
                }
            }
            // A bed of flame on the mound, and tongues out of it rising high and fast: a column, not a campfire.
            Flame("VFX/Fire/FieldTall/FireFieldTallGreen", Vector3.zero, 1.3f, 1.2f);
            Flame("VFX/Fire/Torch/FireTorchBlue", new Vector3(0, .05f, 0), 1, 1);
            // A second bed a little higher and narrower: a flame taller than a campfire, at the pixel size every
            // fire in the game has.
            Flame("VFX/Fire/Torch/FireTorchGreen", new Vector3(.15f, .35f, .1f), 1.3f, 1.4f);
            var light = new GameObject("Beacon light").AddComponent<Light>();
            light.transform.SetParent(beacon, false);
            light.transform.localPosition = Vector3.up * 2.4f;
            light.type = LightType.Point;
            light.color = new Color(.45f, .85f, .95f);
            light.range = 24;
            light.intensity = 4f;
            light.shadows = LightShadows.None;
        }

        static readonly Dictionary<string, (string clip, float volume, float min, float max)> SoundCues = new Dictionary<string, (string, float, float, float)>
        {
            ["fire-small"] = ("Assets/Plugins/Retro Arsenal/Sound/Fire/retro_fire_tiny_loop.wav", .3f, 1.5f, 11),
            ["bubbles"] = ("Assets/Plugins/Retro Arsenal/Sound/Misc/retro_bubble_loop.wav", .22f, 1.5f, 10),
            ["hum"] = ("Assets/Audio/Sfx/backroom/magic_hum_loop.wav", .3f, 2, 13),
            // The rotten swamp: gas vents and bog windows.
            ["gas-belch"] = ("Assets/Plugins/Retro Arsenal/Sound/Explosion/retro_explosion_bubble.wav", .35f, 1.5f, 14),
            ["gas-flash"] = ("Assets/Plugins/Retro Arsenal/Sound/Explosion/retro_explosion_gas.wav", .8f, 2, 30),
            ["bog-sink"] = ("Assets/Plugins/Retro Arsenal/Sound/Misc/retro_bubble_loop.wav", .35f, 1, 8),
            ["bog-lunge"] = ("Assets/Plugins/Retro Arsenal/Sound/Explosion/retro_explosion_water.wav", .45f, 1, 12),
            ["bog-swallow"] = ("Assets/Plugins/Retro Arsenal/Sound/Explosion/retro_explosion_slime2.wav", .6f, 1, 14),
            ["gas-roar"] = ("Assets/Plugins/Retro Arsenal/Sound/Fire/retro_fire_big_loop.wav", .45f, 2, 30),
        };

        const string CueFolder = "Assets/WorldAssembly/Audio";

        /// <summary>The world's own looping cue for a place that sounds, made once (edit it freely afterwards).</summary>
        static SfxCue Cue(string id)
        {
            string path = $"{CueFolder}/world_{id}.asset";
            var cue = AssetDatabase.LoadAssetAtPath<SfxCue>(path);
            if (cue) return cue;
            if (!SoundCues.TryGetValue(id, out var spec)) return null;
            Directory.CreateDirectory(CueFolder);
            cue = ScriptableObject.CreateInstance<SfxCue>();
            cue.clips = new[] { AssetDatabase.LoadAssetAtPath<AudioClip>(spec.clip) };
            cue.volume = spec.volume;
            cue.pitch = new Vector2(.97f, 1.03f);
            cue.spatialBlend = 1;
            cue.minDistance = spec.min;
            cue.maxDistance = spec.max;
            cue.cooldown = 0;
            AssetDatabase.CreateAsset(cue, path);
            return cue;
        }

        /// <summary>The scene's places that sound, in this part.</summary>
        static void Places(ChunkView view, TileTerrain t)
        {
            var scene = t.Scene;
            var group = new GameObject("Places").transform;
            group.SetParent(view.transform, false);
            var ambient = new List<AmbientSpot>();
            foreach (var (at, cue, lift) in scene.Sounds)
            {
                if (!t.InPart(at)) continue;
                var local = t.Local(at);
                var go = new GameObject("Sound " + cue);
                go.transform.SetParent(group, false);
                float y = t.IsWater(local) ? TileTerrain.WaterLevel : GroundY(t, local);
                go.transform.localPosition = new Vector3(local.x - 8, y + lift, local.y - 8);
                var spot = go.AddComponent<AmbientSpot>();
                spot.cue = Cue(cue);
                ambient.Add(spot);
            }
            view.ambient = ambient.ToArray();
        }

        /// <summary>Height of whatever stands under a canonical point in the chunk being built (a deck over water), or the ground.</summary>
        static float SurfaceY(Transform chunk, TileTerrain t, Vector2 p)
        {
            Physics.SyncTransforms();
            var from = chunk.TransformPoint(new Vector3(p.x - 8, 40, p.y - 8));
            float best = float.NegativeInfinity;
            foreach (var hit in Physics.RaycastAll(from, Vector3.down, 80, ~(1 << 4), QueryTriggerInteraction.Ignore))
                if (hit.collider.transform.IsChildOf(chunk)) best = Mathf.Max(best, chunk.InverseTransformPoint(hit.point).y);
            return float.IsNegativeInfinity(best) ? GroundY(t, p) : best;
        }

        // ---------- bridges, logs, fords ----------

        static void Crossings(Transform parent, TileTerrain t, System.Random rng)
        {
            if (t.Biome == Biome.Swamp && t.Shape.Kind == ShapeKind.River)
            {
                // The swamp's channels: the log road over them instead of a bridge, hummocks to hop instead of stones.
                switch (t.Shape.Id + "/" + t.Variant)
                {
                    case "river-straight/bridge":
                        for (int i = 0; i < 3; i++)
                        {
                            var road = Place(parent, SwampArt + "Paths/SM_SW13_CorduroyStraight", null, Vector2.zero, 90, Vector3.one);
                            // A module runs 4 m back from its pivot (the middle of its entry joint).
                            if (road) road.transform.localPosition = new Vector3(-2 + i * 4, TileTerrain.WaterLevel - .3f, 0);
                        }
                        return;
                    case "river-straight/ford":
                    case "river-bend/ford":
                    {
                        var centre = t.Shape.Id == "river-bend" ? new Vector2(16 - 8 * .7071f, 16 - 8 * .7071f) : new Vector2(8, 8);
                        for (int i = -2; i <= 2; i++)
                        {
                            var p = centre + (t.Shape.Id == "river-bend" ? new Vector2(.7071f, .7071f) : Vector2.right) * i * 1.3f;
                            var hummock = Place(parent, SwampArt + "Plants/SM_SW01_HummockFlat", null, Vector2.zero, (float)rng.NextDouble() * 360, Vector3.one * .9f);
                            if (hummock) hummock.transform.localPosition = new Vector3(p.x - 8, TileTerrain.WaterLevel - .25f, p.y - 8);
                        }
                        return;
                    }
                }
                return;
            }
            switch (t.Shape.Id + "/" + t.Variant)
            {
                case "river-straight/bridge":
                {
                    var bridge = Place(parent, "Structures/FA_ST08_Bridge", null, Vector2.zero, 90, new Vector3(1.6f, 1, 2.05f));
                    if (bridge) bridge.transform.localPosition = new Vector3(-4.1f, .02f, 0);
                    break;
                }
                case "river-straight/ford":
                case "river-bend/ford":
                {
                    // Stepping stones: set in the riverbed for good (no body, they never wake or roll), each turned with
                    // its narrow side along the crossing and spaced so none lies on or in its neighbour.
                    var centre = t.Shape.Id == "river-bend" ? new Vector2(16 - 8 * .7071f, 16 - 8 * .7071f) : new Vector2(8, 8);
                    var along = t.Shape.Id == "river-bend" ? new Vector2(.7071f, .7071f) : Vector2.right;
                    float heading = Mathf.Atan2(along.x, along.y) * Mathf.Rad2Deg;
                    for (int i = -2; i <= 2; i++)
                    {
                        var p = centre + along * i * 1.5f;
                        float yaw = heading + ((float)rng.NextDouble() * 2 - 1) * 5 + (rng.Next(2) == 0 ? 0 : 180);
                        var stone = Place(parent, "Rocks/FA_RK04_BoulderFlat", t, p, yaw, Vector3.one * 1.05f);
                        if (!stone) continue;
                        stone.transform.localPosition = new Vector3(p.x - 8, TileTerrain.WaterLevel - .15f, p.y - 8);
                        fixedInPlace.Add(stone);
                    }
                    break;
                }
                case "canyon-straight/log":
                {
                    // You walk on the trunk itself: its own collider is flat on top.
                    var log = Place(parent, "Deadwood/FA_DW01_LogWhole", null, Vector2.zero, 90, new Vector3(1.5f, 1.2f, 2.15f));
                    if (log) log.transform.localPosition = new Vector3(-3.8f, -.15f, 0);
                    break;
                }
            }
        }

        // ---------- dressing ----------

        static readonly string[] Trees = { "FA_TR01_ThickCrooked", "FA_TR02_TallNarrow", "FA_TR03_DoubleFork", "FA_TR04_Leaning", "FA_TR05_Zigzag", "FA_TR06_Hollow", "FA_TR07_YoungStraight", "FA_TR08_YoungBow", "FA_TR09_YoungFork", "FA_TR10_DeadBare", "FA_TR12_Split", "FA_TR14_KnottyGiant" };
        static readonly string[] Grass = { "FA_VG04_GrassLow", "FA_VG05_GrassTall", "FA_VG06_GrassSparse", "FA_VG07_GrassDrooping", "FA_VG01_FernLow", "FA_VG11_BroadLeavesLow" };
        static readonly string[] Ferns = { "FA_VG01_FernLow", "FA_VG02_FernTall", "FA_VG03_FernDrooping", "FA_VG12_BroadLeavesTall", "FA_VG08_BushRound" };
        static readonly string[] Boulders = { "FA_RK01_BoulderSmall", "FA_RK02_BoulderMedium", "FA_RK03_BoulderLarge", "FA_RK05_StoneTall", "FA_RK06_BoulderSplit", "FA_RK07_RocksLowGroup" };
        static readonly string[] Bushes = { "FA_VG08_BushRound", "FA_VG09_BushTallThorny", "FA_VG12_BroadLeavesTall", "FA_VG02_FernTall", "FA_VG08_BushRound" };
        static readonly string[] Litter = { "FA_DW05_StumpLow", "FA_DW09_SticksSmall", "FA_DW11_BranchForked", "FA_DW04_LogRotten", "FA_DW07_StumpHollow" };
        static readonly string[] Pebbles = { "FA_RK01_BoulderSmall", "FA_RK07_RocksLowGroup", "FA_RK04_BoulderFlat" };
        static readonly string[] Deadwood = { "FA_DW01_LogWhole", "FA_DW04_LogRotten", "FA_DW05_StumpLow", "FA_DW06_StumpTall", "FA_DW09_SticksSmall", "FA_DW11_BranchForked" };

        // The rotten swamp's dressing.
        static readonly string[] SwampSedge = { "SM_SW03_SedgeFan", "SM_SW03_SedgeRosette", "SM_SW03_SedgeLean" };
        static readonly string[] SwampReeds = { "SM_SW02_CattailTallLean", "SM_SW02_CattailShortBroken", "SM_SW02_CattailWideArch" };
        static readonly string[] SwampLitter = { "SM_SW12_StumpLowClosed", "SM_SW15_StakeBare", "SM_SW12_StumpTallHollow", "SM_SW15_StakeRope" };
        static readonly string[] SwampTrees = { "SM_SW07_LongSnag", "SM_SW07_ForkSnag", "SM_SW07_DiagonalSnag", "SM_SW07_ForkSnag" };
        static readonly string[] SwampWaterTrees = { "SM_SW08_StiltAlderTall", "SM_SW08_StiltAlderLow", "SM_SW09_DrownedWillowArch", "SM_SW09_DrownedWillowFork", "SM_SW07_LongSnag", "SM_SW08_StiltAlderLow", "SM_SW07_DiagonalSnag" };
        static readonly string[] SwampHummocks = { "SM_SW01_HummockTall", "SM_SW01_HummockLong", "SM_SW01_HummockDouble", "SM_SW01_HummockFlat" };
        static readonly string[] SwampLogs = { "SM_SW11_SunkenLogLong", "SM_SW11_SunkenLogBent", "SM_SW10_SnagLowSideways", "SM_SW10_SnagRootFan" };
        static readonly string[] SwampFloating = { "SM_SW04_DuckweedPatch", "SM_SW04_DuckweedCrescent", "SM_SW04_DuckweedDouble", "SM_SW05_LilyPads", "SM_SW05_LilyPadsFlower" };
        static readonly string[] MossPines = { "FA_TR07_YoungStraight", "FA_TR02_TallNarrow", "FA_TR09_YoungFork", "FA_TR07_YoungStraight" };
        static readonly string[] BurntReeds = { "SM_SW02_CattailShortBroken", "SM_SW02_CattailShortBroken", "SM_SW03_SedgeLean" };
        static readonly string[] Smoulder = { "SmokeSmallGrey", "SmokeTinyGrey" };

        /// <summary>How much of everything the swamp's parts hold (Kayospace «Биом: Гнилая топь», подзоны).</summary>
        struct SwampDress
        {
            public int waterTrees, dryTrees, pines, hummocks, logs, reeds, sedge, mushrooms, litter, floating;
            public float treeRoom;

            public static SwampDress Of(SwampZone zone) => zone switch
            {
                // Open water to the far trees: a snag or two, lilies and duckweed, reeds along what land there is.
                SwampZone.Reach => new SwampDress { waterTrees = 1, dryTrees = 1, hummocks = 3, logs = 1, reeds = 9, sedge = 5, mushrooms = 1, litter = 1, floating = 18, treeRoom = 3 },
                // Trunk by trunk, dark under the willows.
                SwampZone.Drowned => new SwampDress { waterTrees = 14, dryTrees = 4, hummocks = 3, logs = 3, reeds = 6, sedge = 6, mushrooms = 4, litter = 3, floating = 4, treeRoom = 1.9f },
                // More land than water: hummocks, sedge, young pines, pale mushrooms.
                SwampZone.Moss => new SwampDress { waterTrees = 2, dryTrees = 2, pines = 5, hummocks = 9, logs = 1, reeds = 8, sedge = 20, mushrooms = 5, litter = 2, floating = 3, treeRoom = 2.6f },
                // Charred snags and stumps, broken reeds, ash on the water.
                SwampZone.Burnt => new SwampDress { waterTrees = 7, dryTrees = 5, hummocks = 2, logs = 4, reeds = 4, sedge = 2, litter = 5, floating = 9, treeRoom = 2.4f },
                _ => new SwampDress { waterTrees = 7, dryTrees = 2, hummocks = 4, logs = 2, reeds = 14, sedge = 9, mushrooms = 2, litter = 2, floating = 7, treeRoom = 2.6f },
            };
        }

        static readonly string[] SwampMushrooms = { "SM_SW06_PaleMushroomsCluster", "SM_SW06_PaleMushroomsTall" };

        static void Dress(Transform parent, TileTerrain t, System.Random rng)
        {
            if (t.Biome == Biome.Swamp && t.Shape.Kind != ShapeKind.Cliff) { DressSwamp(parent, t, rng); return; }
            var dressing = new GameObject("Dressing").transform;
            dressing.SetParent(parent, false);
            void Scatter(string folder, string[] names, int count, float edge, float minSpacing, float scaleMin, float scaleMax, Func<Vector2, bool> where = null)
            {
                var placed = new List<Vector2>();
                for (int attempt = 0; attempt < count * 12 && placed.Count < count; attempt++)
                {
                    var p = new Vector2(edge + (float)rng.NextDouble() * (16 - 2 * edge), edge + (float)rng.NextDouble() * (16 - 2 * edge));
                    if (!Free(t, p) || (where != null && !where(p)) || placed.Any(q => Vector2.Distance(p, q) < minSpacing)) continue;
                    if (!folder.EndsWith("Plants") && NearLink(p, 2.2f)) continue;
                    float s = Mathf.Lerp(scaleMin, scaleMax, (float)rng.NextDouble());
                    var placedGo = Place(dressing, folder + "/" + names[rng.Next(names.Length)], t, p, (float)rng.NextDouble() * 360, Vector3.one * s);
                    // Nothing on ground that falls away under it: trees and stones would hang over the slope.
                    if (placedGo && lastFall > (folder.EndsWith("Trees") ? .25f : folder.EndsWith("Plants") ? .5f : .35f))
                    {
                        Object.DestroyImmediate(placedGo);
                        continue;
                    }
                    placed.Add(p);
                    // Grass and bushes cast no shadows: many small draws for little.
                    if (placedGo && folder.EndsWith("Plants"))
                        foreach (var r in placedGo.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            bool High(Vector2 p) => t.Height(p) > Plateau * .8f;
            bool Low(Vector2 p) => t.Height(p) < Plateau * .2f;
            switch (t.Shape.Kind)
            {
                case ShapeKind.Plain:
                case ShapeKind.PlateauTop:
                case ShapeKind.Landmark:
                {
                    var scene = t.Scene;
                    Func<Vector2, bool> open = p => !t.SceneBusy(p) && !t.SceneTrail(p);
                    Scatter("Plants", Grass, scene.Grass, 1, 1.1f, .8f, 1.3f, open);
                    if (scene.Ferns > 0) Scatter("Plants", Ferns, scene.Ferns, 1.2f, 1.3f, .8f, 1.2f, open);
                    // Undergrowth and litter so no corner of a scene is bare: bushes without colliders, a few stumps and stones.
                    Scatter("Plants", Bushes, scene.Bushes, 1.2f, 1.9f, 1f, 1.7f, open);
                    // Things with colliders keep clear of the edges, where neighbours' navigation links land.
                    Scatter("Deadwood", Litter, 2, 2.6f, 2.4f, .8f, 1.1f, open);
                    Scatter("Rocks", Pebbles, 2, 2.6f, 2.4f, .7f, 1f, open);
                    // Trees only near the edges' corners, clear of the scene's lanes.
                    if (scene.Trees > 0) Scatter("Trees", Trees, scene.Trees, 1.8f, 3.4f, .65f, 1.45f, open);
                    break;
                }
                case ShapeKind.Cliff when t.Biome == Biome.Swamp:
                    // A terrace of the rotten swamp: sedge and dead trees on its moss, the rock as anywhere.
                    Scatter(SwampArt + "Plants", SwampSedge, 18, 1, 1f, .8f, 1.3f);
                    Scatter(SwampArt + "Plants", SwampMushrooms, 3, 1.2f, 1.4f, .8f, 1.2f);
                    if (!t.IsSaddle) Scatter("Rocks", Boulders, 2, 2.4f, 3, .7f, 1.4f, Low);
                    Scatter(SwampArt + "Trees", SwampTrees, 3, 2, 2.8f, .7f, 1f, High);
                    Scatter(SwampArt + "Trees", SwampWaterTrees, 1, 2, 3f, .75f, 1f, High);
                    if (!t.IsSaddle) Scatter(SwampArt + "Trees", SwampTrees, 3, 2, 2.8f, .7f, 1f, Low);
                    if (!t.IsSaddle) Scatter(SwampArt + "Trees", SwampWaterTrees, 1, 2, 3f, .75f, 1f, Low);
                    if (!t.IsSaddle) Scatter(SwampArt + "Deadwood", SwampLitter, 2, 2.4f, 2.4f, .8f, 1.05f, Low);
                    if (!t.IsSaddle) Scatter(SwampArt + "Deadwood", SwampLogs, 1, 2.6f, 2.6f, .8f, 1f, Low);
                    if (t.Variant == "ledge") Ledge(dressing, t);
                    if (t.HasFalls) Falls(dressing, t);
                    CliffFace(dressing, t, rng);
                    break;
                case ShapeKind.Cliff:
                    Scatter("Plants", Grass, 10, 1, 1.2f, .7f, 1.2f);
                    Scatter("Plants", Bushes, 4, 1.2f, 1.8f, .9f, 1.5f);
                    // A saddle's low band is narrow: nothing solid on it.
                    if (!t.IsSaddle) Scatter("Rocks", Boulders, 3, 2.4f, 3, .7f, 1.4f, Low);
                    Scatter("Trees", Trees, 2, 2, 3.4f, .65f, 1.4f, High);
                    if (!t.IsSaddle) Scatter("Trees", Trees, 2, 2, 3.4f, .65f, 1.4f, Low);
                    if (t.Variant == "ledge") Ledge(dressing, t);
                    if (t.HasFalls) Falls(dressing, t);
                    CliffFace(dressing, t, rng);
                    break;
                case ShapeKind.River:
                    Scatter("Plants", Ferns, 8, 1, 1.2f, .8f, 1.3f);
                    Scatter("Plants", Grass, 8, 1, 1, .9f, 1.3f);
                    Scatter("Plants", Bushes, 3, 1.2f, 1.8f, .9f, 1.5f, p => t.WaterDistance(p) > 1);
                    Scatter("Trees", Trees, 2, 2, 3.6f, .65f, 1.4f, p => t.WaterDistance(p) > 1.6f);
                    break;
                case ShapeKind.Canyon:
                    Scatter("Plants", Grass, 8, 1, 1.3f, .7f, 1.2f, p => t.Height(p) > -.2f);
                    // On the floor only along the walls: the floor is the way through.
                    if (t.Ramps.Count == 0) Scatter("Rocks", Boulders, 2, 1.5f, 2.5f, .6f, .9f, p => t.Height(p) < -t.CanyonDepth + .3f && t.DistanceToCentre(p) > TileTerrain.FloorHalf - .7f);
                    Scatter("Trees", Trees, 2, 2, 3.6f, .65f, 1.35f, p => t.Height(p) > -.2f && t.DistanceToCentre(p) > TileTerrain.RimHalf + 1.4f);
                    break;
                case ShapeKind.Maze when t.Forest != null:
                    // The lanes stay clear to walk; a little growth at their sides, a meadow in a glade.
                    Scatter("Plants", Ferns, 5, 1, 1.4f, .7f, 1.1f, p => t.Forest.WallDepth(p) > -.9f);
                    Scatter("Plants", Grass, t.Forest.Glade ? 22 : 6, 1, 1f, .8f, 1.3f);
                    break;
                case ShapeKind.Maze:
                    Scatter("Deadwood", Deadwood, 1, 6.5f, 2, .7f, .9f);
                    Scatter("Plants", Grass, 6, 1, 1.1f, .7f, 1.1f);
                    break;
            }
        }

        /// <summary>
        /// The rotten swamp's dressing (Kayospace «Биом: Гнилая топь»: it is never bare): trees standing in the water
        /// all over — stilt alders, drowned willows, dead birches — and more on the islands; hummocks and sunken logs to
        /// step on; cattails along every shore, sedge on the islands; duckweed and lilies on the water (never on the
        /// mire: the windows keep their own look); stumps, stakes and pale mushrooms. On a shore's dry side the forest's
        /// own trees take over.
        /// </summary>
        static void DressSwamp(Transform parent, TileTerrain t, System.Random rng)
        {
            var dressing = new GameObject("Dressing").transform;
            dressing.SetParent(parent, false);
            var scene = t.Scene;
            var taken = new List<(Vector2 at, float radius)>();
            bool Clear(Vector2 p, float radius) => taken.All(q => Vector2.Distance(p, q.at) > radius + q.radius);
            bool Open(Vector2 p) => scene == null || (!t.SceneBusy(p) && !t.SceneTrail(p));
            bool Shallow(Vector2 p) => t.IsWater(p) && !t.IsBog(p) && TileTerrain.WaterLevel - t.Height(p) < .75f && t.WaterDistance(p) > -3.5f;
            bool DryLand(Vector2 p) => !t.IsWater(p) && t.WaterDistance(p) > .3f && Free(t, p);
            bool Shore(Vector2 p) => t.WaterDistance(p) > -.9f && t.WaterDistance(p) < .5f && !t.IsBog(p);
            int Scatter(string asset, string[] names, int count, float edge, float radius, float scaleMin, float scaleMax, Func<Vector2, bool> where, bool soft, bool solid = false)
            {
                int made = 0;
                for (int attempt = 0; attempt < count * 16 && made < count; attempt++)
                {
                    var p = new Vector2(edge + (float)rng.NextDouble() * (16 - 2 * edge), edge + (float)rng.NextDouble() * (16 - 2 * edge));
                    if (!Open(p) || !where(p) || !Clear(p, radius)) continue;
                    if (solid && NearLink(p, 1.6f)) continue;
                    var go = Place(dressing, asset + names[rng.Next(names.Length)], t, p, (float)rng.NextDouble() * 360, Vector3.one * Mathf.Lerp(scaleMin, scaleMax, (float)rng.NextDouble()));
                    if (!go) continue;
                    if (lastFall > (soft ? .6f : .45f)) { Object.DestroyImmediate(go); continue; }
                    taken.Add((p, radius));
                    made++;
                    if (soft) foreach (var r in go.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                return made;
            }
            void Floating(int count)
            {
                for (int attempt = 0, made = 0; attempt < count * 20 && made < count; attempt++)
                {
                    var p = new Vector2(.8f + (float)rng.NextDouble() * 14.4f, .8f + (float)rng.NextDouble() * 14.4f);
                    if (!t.IsDeep(p) || t.IsBog(p) || !Clear(p, .9f)) continue;
                    var go = Place(dressing, SwampArt + "Plants/" + SwampFloating[rng.Next(SwampFloating.Length)], null, Vector2.zero, (float)rng.NextDouble() * 360, Vector3.one * Mathf.Lerp(.6f, 1.1f, (float)rng.NextDouble()));
                    if (!go) continue;
                    go.transform.localPosition = new Vector3(p.x - 8, TileTerrain.WaterLevel + .015f, p.y - 8);
                    foreach (var r in go.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    taken.Add((p, .6f));
                    made++;
                }
            }
            // What the scene placed keeps its room.
            if (scene != null)
                foreach (var prop in scene.Props)
                    if (!prop.NoCollider && t.InPart(prop.At)) taken.Add((t.Local(prop.At), 1.4f * prop.Scale.x));
            float big = scene != null && scene.Size > 16 ? 1.6f : 1;
            int N(float n) => Mathf.RoundToInt(n * big);
            // The part of the swamp sets how much of everything there is (the mire: the mix).
            var z = SwampDress.Of(zone);
            // Trees first: the swamp is a drowned wood (the reach keeps only a few snags, the drowned wood is thick).
            Scatter(SwampArt + "Trees/", zone == SwampZone.Reach || zone == SwampZone.Burnt ? SwampTrees : SwampWaterTrees, N(scene != null ? z.waterTrees - 1 : z.waterTrees), 1.4f, z.treeRoom, .75f, 1.05f, Shallow, false, true);
            Scatter(SwampArt + "Trees/", SwampTrees, N(scene != null ? z.dryTrees + 1 : z.dryTrees), 1.4f, 2.4f, .7f, 1f, DryLand, false, true);
            if (t.Shape.Kind == ShapeKind.Shore && zone != SwampZone.Burnt) Scatter("Trees/", Trees, 3, 1.6f, 2.6f, .65f, 1.3f, p => DryLand(p) && t.Wetness(p) < .05f, false, true);
            // The moss fields: young pines on their low land.
            if (z.pines > 0) Scatter("Trees/", MossPines, N(z.pines), 1.6f, 2.4f, .55f, .9f, p => DryLand(p) && t.WaterDistance(p) > .8f, false, true);
            // A bog window is fenced by growth: cattails and sedge right round its mire, hummocks a step off.
            if (scene != null && scene.Pools.Any(pool => pool.Bog))
            {
                bool Rim(Vector2 p, float from, float to) => t.BogDistance(p) > from && t.BogDistance(p) < to && (Shallow(p) || Shore(p) || DryLand(p));
                Scatter(SwampArt + "Plants/", SwampReeds, 10, .6f, .45f, .8f, 1.25f, p => Rim(p, .1f, 1.1f), true);
                Scatter(SwampArt + "Plants/", SwampSedge, 6, .6f, .45f, .8f, 1.2f, p => Rim(p, .2f, 1.4f), true);
                Scatter(SwampArt + "Plants/", SwampHummocks, 2, 1.2f, 1.2f, .75f, 1f, p => Rim(p, .9f, 2.4f) && Shallow(p), false, true);
            }
            Scatter(SwampArt + "Plants/", SwampHummocks, N(z.hummocks), 1.2f, 1.3f, .8f, 1.15f, Shallow, false, true);
            Scatter(SwampArt + "Deadwood/", SwampLogs, N(z.logs), 2, 2.4f, .8f, 1f, Shallow, false, true);
            Scatter(SwampArt + "Plants/", zone == SwampZone.Burnt ? BurntReeds : SwampReeds, N(z.reeds), .8f, .55f, .75f, 1.25f, Shore, true);
            Scatter(SwampArt + "Plants/", SwampSedge, N(z.sedge), .8f, .5f, .8f, 1.3f, p => DryLand(p) || Shore(p), true);
            Scatter(SwampArt + "Plants/", SwampMushrooms, N(z.mushrooms), 1.2f, .8f, .8f, 1.2f, DryLand, true);
            Scatter(SwampArt + "Deadwood/", SwampLitter, N(z.litter), 2.2f, 1.6f, .8f, 1.05f, p => DryLand(p) || Shallow(p), false, true);
            // The burnt swamp: its peat still smoulders here and there.
            if (zone == SwampZone.Burnt) Scatter("VFX/Smoke/Grey/", Smoulder, 2, 2.4f, 4, .8f, 1.1f, p => DryLand(p) && t.WaterDistance(p) > .6f, true);
            Floating(N(z.floating));
        }

        /// <summary>
        /// Everything on a chunk but its ground and water vanishes together once the chunk is small on screen (about
        /// 70 m away, deep in the fog): the camera reaches far for the silhouettes, and the loaded chunks out there
        /// would be thousands of draws for nothing. Their ground stays, so the land runs on into the fog.
        /// </summary>
        static void CullDetail(Transform chunk)
        {
            // An eternal flame (a "Beacon") is seen as far as anything: not culled with the rest.
            var renderers = chunk.GetComponentsInChildren<Renderer>(true)
                .Where(r => !r.transform.IsChildOf(chunk.Find("Ground")) && !(chunk.Find("Water") && r.transform.IsChildOf(chunk.Find("Water"))))
                .Where(r => !r.GetComponentsInParent<Transform>(true).Any(p => p.name == "Beacon"))
                .ToArray();
            if (renderers.Length == 0) return;
            var group = chunk.gameObject.AddComponent<LODGroup>();
            var near = chunk.Find("Merged look/Near");
            var far = chunk.Find("Merged look/Far");
            // Past about 30 m the merged dressing is drawn with fewer triangles; past about 70 m not at all.
            if (near && far)
                group.SetLODs(new[]
                {
                    new LOD(.45f, renderers.Where(r => !r.transform.IsChildOf(far)).ToArray()),
                    new LOD(.2f, renderers.Where(r => !r.transform.IsChildOf(near)).ToArray()),
                });
            else group.SetLODs(new[] { new LOD(.2f, renderers) });
            group.localReferencePoint = new Vector3(0, 2, 0);
            group.size = 16;
        }

        static readonly string[] FaceRocks = { "FA_RK09_CliffWall", "FA_RK10_CliffCornerInner", "FA_RK11_CliffCornerOuter", "FA_RK12_CliffLedge", "FA_RK08_RocksTallGroup" };

        /// <summary>
        /// Rock slabs set into a cliff face, turned to face out of it, and scree at its foot: the face stops reading as
        /// one smooth wall. The slabs have no colliders, so they give no hold the face itself does not.
        /// </summary>
        static void CliffFace(Transform parent, TileTerrain t, System.Random rng)
        {
            var spots = new List<(Vector2 p, Vector2 outward)>();
            for (float x = 1.5f; x < 15; x += .75f)
                for (float z = 1.5f; z < 15; z += .75f)
                {
                    var p = new Vector2(x, z);
                    float h = t.Height(p);
                    if (h < Plateau * .3f || h > Plateau * .7f || t.OnRamp(p)) continue;
                    var gradient = new Vector2(t.Height(p + Vector2.right * .3f) - t.Height(p - Vector2.right * .3f), t.Height(p + Vector2.up * .3f) - t.Height(p - Vector2.up * .3f)) / .6f;
                    if (gradient.magnitude < 1.5f) continue;
                    // The waterfall's strip of the face stays bare.
                    if (t.HasFalls && Mathf.Abs(Vector2.Dot(p - t.FallsTop, new Vector2(-t.FallsDown.y, t.FallsDown.x))) < 2.2f) continue;
                    spots.Add((p, -gradient.normalized));
                }
            var chosen = new List<Vector2>();
            foreach (var (p, outward) in spots.OrderBy(_ => rng.NextDouble()))
            {
                if (chosen.Count >= 7 || chosen.Any(q => Vector2.Distance(p, q) < 2.6f)) continue;
                chosen.Add(p);
                float yaw = Mathf.Atan2(outward.x, outward.y) * Mathf.Rad2Deg + (float)rng.NextDouble() * 30 - 15;
                float s = 1.1f + (float)rng.NextDouble() * .7f;
                var rock = Place(parent, "Rocks/" + FaceRocks[rng.Next(FaceRocks.Length)], null, Vector2.zero, yaw, new Vector3(s, s * (1 + (float)rng.NextDouble() * .5f), s));
                if (!rock) continue;
                // Set into the face: a little behind the surface, at the height of the spot.
                var at = p - outward * .5f;
                rock.transform.localPosition = new Vector3(at.x - 8, t.Height(p) - 1.2f * s, at.y - 8);
                // Scree below it.
                var foot = p + outward * 1.6f;
                if (!t.IsSaddle && t.Height(foot) < Plateau * .25f && !t.OnRamp(foot) && !NearLink(foot, 1.6f) && t.WaterDistance(foot) > .5f && rng.NextDouble() < .6)
                    Place(parent, "Rocks/" + (rng.NextDouble() < .5 ? "FA_RK07_RocksLowGroup" : "FA_RK01_BoulderSmall"), t, foot, (float)rng.NextDouble() * 360, Vector3.one * (.8f + (float)rng.NextDouble() * .5f));
            }
        }

        /// <summary>Water over the edge of a straight cliff into the pool at its foot: the fall, spray and reeds.</summary>
        static void Falls(Transform parent, TileTerrain t)
        {
            // The effect pours out along its local back (its edge emitter is turned that way).
            float yaw = Mathf.Atan2(t.FallsDown.x, t.FallsDown.y) * Mathf.Rad2Deg + 180;
            var top = Place(parent, "VFX/Liquids/Water/WaterFallBig", null, Vector2.zero, yaw, Vector3.one);
            if (top) top.transform.localPosition = new Vector3(t.FallsTop.x - 8, GroundY(t, t.FallsTop) + .1f, t.FallsTop.y - 8);
            var foot = t.FallsTop + t.FallsDown * 2.2f;
            var splash = Place(parent, "VFX/Liquids/Water/RippleSplash", null, Vector2.zero, 0, Vector3.one * 1.2f);
            if (splash) splash.transform.localPosition = new Vector3(foot.x - 8, TileTerrain.WaterLevel + .05f, foot.y - 8);
            var mist = Place(parent, "VFX/Smoke/White/SmokeFlatWhite", null, Vector2.zero, 0, Vector3.one);
            if (mist) mist.transform.localPosition = new Vector3(foot.x - 8, TileTerrain.WaterLevel + .2f, foot.y - 8);
            var side = new Vector2(-t.FallsDown.y, t.FallsDown.x);
            foreach (float s in new[] { -1f, 1f })
            {
                var at = t.FallsPool + side * s * (TileTerrain.FallsBank - .2f);
                var reeds = Place(parent, "Plants/FA_VG05_GrassTall", t, at, s * 50, Vector3.one * 1.3f);
                if (reeds) foreach (var c in reeds.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
            }
            // A mossy rock to each side of the fall on top.
            foreach (float s in new[] { -1.3f, 1.3f })
            {
                var at = t.FallsTop + side * s - t.FallsDown * .3f;
                var rock = Place(parent, "Rocks/FA_RK06_BoulderSplit", t, at, s * 70, Vector3.one * .7f);
                if (rock) rock.transform.position += Vector3.down * .2f;
            }
        }

        /// <summary>A rock shelf halfway up a straight cliff: Impulse I twice.</summary>
        static void Ledge(Transform parent, TileTerrain t)
        {
            var shelf = new GameObject("Ledge");
            shelf.transform.SetParent(parent, false);
            shelf.transform.localPosition = new Vector3(4.5f - 8, 0, 7.2f - 8);
            // The rock's own collider is the shelf.
            var rock = Place(shelf.transform, "Rocks/FA_RK13_StepFlat", null, Vector2.zero, 0, new Vector3(2.4f, 1.6f, 2.4f));
            if (rock) rock.transform.localPosition = new Vector3(0, Plateau * .5f - .8f, 0);
        }

        static bool Free(TileTerrain t, Vector2 p)
        {
            if (t.IsWater(p) || t.OnRamp(p) || t.InMazeWall(p)) return false;
            if (t.Wet && t.WaterDistance(p) < .3f) return false;
            if (t.SceneThicket(p)) return false;
            if (t.Shape.Kind == ShapeKind.River && t.DistanceToCentre(p) < TileTerrain.BankHalf + .6f) return false;
            if (t.Shape.Kind == ShapeKind.Canyon && t.DistanceToCentre(p) < TileTerrain.RimHalf + .4f && t.DistanceToCentre(p) > TileTerrain.FloorHalf - .3f) return false;
            if (t.Shape.Kind == ShapeKind.Maze && t.Forest == null && Mathf.Abs(p.x - 8) < 1.6f && Mathf.Abs(p.y - 8) < 1.6f) return false;
            if (t.Forest != null && (t.Forest.InTrunk(p, 1.1f) || t.Forest.InLog(p, .3f))) return false;
            // Steep ground (cliff faces) stays bare.
            float h = t.Height(p);
            float slope = Mathf.Max(Mathf.Abs(t.Height(p + Vector2.right * .5f) - h), Mathf.Abs(t.Height(p + Vector2.up * .5f) - h)) / .5f;
            return slope < .5f;
        }

        /// <summary>The ground collider of the chunk being built: things are set on the mesh as built, not on the height function.</summary>
        static MeshCollider groundCollider;
        /// <summary>The chunk's data asset (ground mesh): meshes made while dressing go into it.</summary>
        static string dataPath;

        // ---------- walls without invisible boxes ----------

        /// <summary>The player's capsule radius (FirstPersonPlayer): narrower gaps stop him.</summary>
        const float PlayerRadius = .28f;
        const float SealCell = .25f;
        static readonly Collider[] sealHits = new Collider[24];
        static readonly (int di, int dj)[] Steps4 = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        /// <summary>
        /// Whether the player could stand at a canonical point: nothing solid but the ground (and water, triggers)
        /// within his radius at his feet, waist and head.
        /// </summary>
        static bool Standable(Transform chunk, TileTerrain t, Vector2 p)
        {
            float y = GroundY(t, p);
            for (int k = 0; k < 3; k++)
            {
                var at = chunk.TransformPoint(new Vector3(p.x - 8, y + .45f + k * .55f, p.y - 8));
                int n = Physics.OverlapSphereNonAlloc(at, PlayerRadius, sealHits, ~(1 << 4), QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                    if (sealHits[i] != groundCollider && sealHits[i].transform.IsChildOf(chunk)) return false;
            }
            return true;
        }

        /// <summary>
        /// Walls of visible things only (no invisible boxes): from the lanes — <paramref name="depth"/> below 0 and not
        /// <paramref name="shut"/> — the player must not get <paramref name="leakDepth"/> into a wall, nor into a shut
        /// place. Wherever he could, <paramref name="fill"/> stands one more visible piece with its own collider at the
        /// mouth of the gap, and the check runs again. Returns the pieces added; −1 when it gave up.
        /// </summary>
        static int Seal(Transform chunk, TileTerrain t, Func<Vector2, float> depth, float leakDepth, Func<Vector2, bool> shut, Func<Vector2, GameObject> fill, int max, string what)
        {
            int n = Mathf.RoundToInt(TileTerrain.Size / SealCell);
            var free = new bool[n, n];
            var deep = new float[n, n];
            var closed = new bool[n, n];
            Vector2 At(int i, int j) => new Vector2((i + .5f) * SealCell, (j + .5f) * SealCell);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    deep[i, j] = depth(At(i, j));
                    closed[i, j] = shut != null && shut(At(i, j));
                }
            void Measure(int i0, int j0, int i1, int j1)
            {
                Physics.SyncTransforms();
                for (int i = Mathf.Max(0, i0); i <= Mathf.Min(n - 1, i1); i++)
                    for (int j = Mathf.Max(0, j0); j <= Mathf.Min(n - 1, j1); j++)
                        free[i, j] = Standable(chunk, t, At(i, j));
            }
            Measure(0, 0, n - 1, n - 1);
            var from = new int[n * n];
            var queue = new Queue<int>();
            for (int added = 0; ; added++)
            {
                for (int k = 0; k < from.Length; k++) from[k] = -2;
                queue.Clear();
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                        if (free[i, j] && deep[i, j] < 0 && !closed[i, j]) { from[i * n + j] = -1; queue.Enqueue(i * n + j); }
                int leak = -1;
                while (queue.Count > 0 && leak < 0)
                {
                    int c = queue.Dequeue();
                    foreach (var (di, dj) in Steps4)
                    {
                        int i = c / n + di, j = c % n + dj;
                        if (i < 0 || j < 0 || i >= n || j >= n || !free[i, j] || from[i * n + j] != -2) continue;
                        from[i * n + j] = c;
                        if (deep[i, j] >= leakDepth || closed[i, j]) { leak = i * n + j; break; }
                        queue.Enqueue(i * n + j);
                    }
                }
                if (leak < 0) return added;
                if (added >= max)
                {
                    Debug.LogWarning($"[World] {chunk.name}: {what} still open at {At(leak / n, leak % n)} after {added} pieces");
                    return -1;
                }
                // The mouth of the gap: walking back from the leak toward the lane, the last cell still in the wall.
                int mouth = leak;
                for (int c = from[leak]; c >= 0; c = from[c])
                {
                    if (deep[c / n, c % n] < .3f && !closed[c / n, c % n]) break;
                    mouth = c;
                }
                var piece = fill(At(mouth / n, mouth % n));
                if (!piece) return -1;
                int r = Mathf.CeilToInt(2.5f / SealCell);
                Measure(mouth / n - r, mouth % n - r, mouth / n + r, mouth % n + r);
            }
        }

        /// <summary>
        /// Keeps a solid piece out of the lanes: where its collider pokes more than <paramref name="allowance"/> out of
        /// the wall (<paramref name="depth"/> below 0) at body height, it moves deeper into the wall, then shrinks;
        /// failing that it goes. Returns the piece, or null.
        /// </summary>
        static readonly Collider[] touchHits = new Collider[32];

        /// <summary>Is <paramref name="c"/>'s surface within <paramref name="radius"/> of a point?</summary>
        static bool Touches(Collider c, Vector3 point, float radius)
        {
            int n = Physics.OverlapSphereNonAlloc(point, radius, touchHits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (touchHits[i] == c) return true;
            return false;
        }

        static GameObject Fit(GameObject go, TileTerrain t, Func<Vector2, float> depth, float allowance = .15f)
        {
            if (!go) return null;
            var chunk = go.transform;
            while (chunk.parent) chunk = chunk.parent;
            Vector2 Canon(Vector3 world) { var l = chunk.InverseTransformPoint(world); return new Vector2(l.x + 8, l.z + 8); }
            float GroundAt(Vector2 p) => chunk.TransformPoint(new Vector3(p.x - 8, GroundY(t, p), p.y - 8)).y;
            bool Out()
            {
                Physics.SyncTransforms();
                foreach (var c in go.GetComponentsInChildren<Collider>())
                {
                    if (c.isTrigger) continue;
                    // A hollow mesh (a rock, a trunk as drawn) has no inside to test: its surface near the point counts.
                    bool hollow = c is MeshCollider mc && !mc.convex;
                    var b = c.bounds;
                    for (float x = b.min.x; x <= b.max.x + .01f; x += .25f)
                        for (float z = b.min.z; z <= b.max.z + .01f; z += .25f)
                        {
                            var p = Canon(new Vector3(x, 0, z));
                            if (depth(p) >= -allowance) continue;
                            float y = GroundAt(p);
                            for (int k = 0; k < 4; k++)
                            {
                                var q = new Vector3(x, y + .35f + k * .45f, z);
                                if (q.y < b.min.y - .15f || q.y > b.max.y + .15f) continue;
                                if (hollow ? Touches(c, q, .13f) : (c.ClosestPoint(q) - q).sqrMagnitude < .0025f) return true;
                            }
                        }
                }
                return false;
            }
            if (!Out()) return go;
            var start = go.transform.position;
            var scale = go.transform.localScale;
            var p0 = Canon(start);
            float lift = start.y - GroundAt(p0);
            var grad = new Vector2(depth(p0 + Vector2.right * .3f) - depth(p0 - Vector2.right * .3f), depth(p0 + Vector2.up * .3f) - depth(p0 - Vector2.up * .3f));
            if (grad.sqrMagnitude > 1e-8f) grad.Normalize();
            foreach (float shrink in new[] { 1f, .8f, .65f })
                foreach (float d in new[] { 0f, .3f, .6f, .9f, 1.2f })
                {
                    var p = p0 + grad * d;
                    var w = chunk.TransformPoint(new Vector3(p.x - 8, 0, p.y - 8));
                    go.transform.position = new Vector3(w.x, GroundAt(p) + lift * shrink, w.z);
                    go.transform.localScale = scale * shrink;
                    if (!Out()) return go;
                }
            Object.DestroyImmediate(go);
            return null;
        }

        /// <summary>
        /// One collider for an obstacle made of pieces (a card barrier that must stay one collider): the pieces' own
        /// colliders, merged into a mesh on <paramref name="root"/> and taken off the pieces. It stands exactly where
        /// the pieces are, and goes with them.
        /// </summary>
        static MeshCollider SolidFromParts(GameObject root, string meshName)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var toRoot = root.transform.worldToLocalMatrix;
            void Box(Matrix4x4 m, Vector3 centre, Vector3 size)
            {
                int b = verts.Count;
                for (int k = 0; k < 8; k++)
                {
                    var corner = centre + Vector3.Scale(size * .5f, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                    verts.Add(toRoot.MultiplyPoint3x4(m.MultiplyPoint3x4(corner)));
                }
                int[] faces = { 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5 };
                foreach (int f in faces) tris.Add(b + f);
            }
            foreach (var c in root.GetComponentsInChildren<Collider>(true).ToList())
            {
                if (c.isTrigger) continue;
                var m = c.transform.localToWorldMatrix;
                switch (c)
                {
                    case BoxCollider box: Box(m, box.center, box.size); break;
                    case CapsuleCollider cap:
                    {
                        var size = Vector3.one * cap.radius * 2;
                        size[cap.direction] = Mathf.Max(cap.height, cap.radius * 2);
                        Box(m, cap.center, size);
                        break;
                    }
                    case SphereCollider sphere: Box(m, sphere.center, Vector3.one * sphere.radius * 2); break;
                    case MeshCollider mc when mc.sharedMesh:
                    {
                        int b = verts.Count;
                        foreach (var v in mc.sharedMesh.vertices) verts.Add(toRoot.MultiplyPoint3x4(m.MultiplyPoint3x4(v)));
                        foreach (int i in mc.sharedMesh.triangles) tris.Add(b + i);
                        break;
                    }
                }
                Object.DestroyImmediate(c);
            }
            var mesh = new Mesh { name = meshName, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            if (!string.IsNullOrEmpty(dataPath)) AssetDatabase.AddObjectToAsset(mesh, dataPath);
            var collider = root.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            return collider;
        }
        /// <summary>How far the ground falls away under the footprint of the last thing placed on it, m.</summary>
        static float lastFall;

        /// <summary>Height of the built ground mesh at a canonical point (the mesh's vertices wander a little from the height function).</summary>
        static float GroundY(TileTerrain t, Vector2 p)
        {
            if (groundCollider)
            {
                var from = groundCollider.transform.TransformPoint(new Vector3(p.x - 8, 80, p.y - 8));
                if (groundCollider.Raycast(new Ray(from, Vector3.down), out var hit, 200)) return groundCollider.transform.InverseTransformPoint(hit.point).y;
            }
            return t.Height(p);
        }

        /// <summary>
        /// A ForestArt prefab on the chunk. With terrain: set on the lowest point of the ground under its footprint (its
        /// colliders, or a little of its renderers for plants), so no edge hangs in the air; <see cref="lastFall"/> says
        /// how far the ground falls away under it, for callers that would rather not place it on such ground.
        /// </summary>
        static GameObject Place(Transform parent, string asset, TileTerrain t, Vector2 p, float yaw, Vector3 scale)
        {
            string path = asset.StartsWith("VFX/") ? $"Assets/Plugins/Retro Arsenal/Prefabs/Environment/{asset.Substring(4)}.prefab"
                : asset.StartsWith(SwampArt) ? $"Assets/SwampArt/Prefabs/{asset.Substring(SwampArt.Length)}.prefab"
                : $"Assets/ForestArt/Prefabs/{asset}.prefab";
            if (!prefabs.TryGetValue(path, out var prefab))
            {
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                prefabs[path] = prefab;
                if (!prefab) Debug.LogWarning("[World] missing prefab " + path);
            }
            lastFall = 0;
            if (!prefab) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            placed.Add((go, asset));
            go.transform.localPosition = new Vector3(p.x - 8, 0, p.y - 8);
            go.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            go.transform.localScale = scale;
            if (t == null) { Shape(go, asset); return go; }
            // Chunk-local: the parent may be a nested group at the chunk origin.
            var chunk = parent;
            while (chunk.parent) chunk = chunk.parent;
            go.transform.position = chunk.TransformPoint(new Vector3(p.x - 8, 0, p.y - 8));
            Physics.SyncTransforms();
            float radius = Footprint(go, asset);
            float low = GroundY(t, p), high = low;
            for (int k = 0; k < 8 && radius > .05f; k++)
            {
                float a = k * Mathf.PI / 4;
                var q = p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
                float h = GroundY(t, q);
                low = Mathf.Min(low, h);
                high = Mathf.Max(high, h);
            }
            lastFall = high - low;
            if (Lies(asset))
            {
                // Things that lie on the ground follow its slope: set flush on the ground's mean normal under them.
                var normal = GroundNormal(t, p, Mathf.Max(radius, .3f));
                go.transform.rotation = chunk.rotation * Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0, yaw, 0);
                go.transform.position = chunk.TransformPoint(new Vector3(p.x - 8, GroundY(t, p) - .06f, p.y - 8));
            }
            else go.transform.position = chunk.TransformPoint(new Vector3(p.x - 8, low - .04f, p.y - 8));
            // Set by the prefab's own colliders (its trunk, its footprint); from here on it is hit where it is drawn.
            Shape(go, asset);
            return go;
        }

        // ---------- what you see is what you hit ----------

        /// <summary>Readable copies of the ForestArt meshes (their models are not readable): the colliders of the chunks.</summary>
        const string CollisionPath = "Assets/WorldAssembly/Collision meshes.asset";
        static readonly Dictionary<Mesh, Mesh> collisionCopies = new Dictionary<Mesh, Mesh>();

        /// <summary>
        /// Everything solid is hit exactly where it is drawn (Kayospace: colliders as close as can be to what the player
        /// sees — a rope holds on a branch, a card stops on a rock's edge, nothing stands in the air): each of its meshes
        /// is its own collider, crowns and branches too, no boxes or capsules standing in for them. Light loose things
        /// get the convex hull of each part, so they can have a body. Soft things (<see cref="ChunkLooks.Soft"/>: grass,
        /// ferns, leaves, bushes, ivy, moss, cobwebs, cloth, decals) are walked through as they look: no collider.
        /// </summary>
        /// <summary>The rotten swamp's art (Assets/SwampArt/Prefabs) is named "Swamp/…" in scenes and dressing.</summary>
        const string SwampArt = "Swamp/";

        static void Shape(GameObject go, string asset)
        {
            if (!go || asset.StartsWith("VFX/")) return;
            foreach (var c in go.GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger) Object.DestroyImmediate(c);
            if (ChunkLooks.Soft(asset)) return;
            bool convex = LooseMass.ContainsKey(asset.Substring(asset.LastIndexOf('/') + 1));
            foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.sharedMesh || !filter.GetComponent<MeshRenderer>()) continue;
                // A solid piece's grass, reeds and strands (its "_Plants" part, the swamp art) are walked through.
                if (ChunkLooks.SoftPart(filter.name)) continue;
                var collider = filter.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = CollisionCopy(filter.sharedMesh);
                collider.convex = convex;
            }
            Physics.SyncTransforms();
        }

        /// <summary>A closed shape: every edge (its seams welded) shared by two faces.</summary>
        static bool Closed(Vector3[] vertices, List<int> triangles)
        {
            var id = new int[vertices.Length];
            var welded = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < vertices.Length; i++)
            {
                var key = Vector3Int.RoundToInt(vertices[i] * 1000);
                if (!welded.TryGetValue(key, out int k)) welded[key] = k = welded.Count;
                id[i] = k;
            }
            var edges = new Dictionary<(int, int), int>();
            for (int i = 0; i + 2 < triangles.Count; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = id[triangles[i + e]], b = id[triangles[i + (e + 1) % 3]];
                    var edge = a < b ? (a, b) : (b, a);
                    edges.TryGetValue(edge, out int count);
                    edges[edge] = count + 1;
                }
            return edges.Values.All(count => count % 2 == 0);
        }

        /// <summary>A readable copy of a mesh's shape (all its parts as one), shared by every chunk that uses it.</summary>
        static Mesh CollisionCopy(Mesh source)
        {
            if (collisionCopies.TryGetValue(source, out var copy) && copy) return copy;
            copy = new Mesh { name = source.name + " collision", indexFormat = source.vertexCount > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            copy.vertices = source.vertices;
            var triangles = new List<int>();
            for (int s = 0; s < source.subMeshCount; s++) triangles.AddRange(source.GetTriangles(s));
            // An open shape (leaf sheets of a crown, a moss cap on a rock) is drawn from both sides: it is hit from both
            // sides too, so nothing passes through it from behind (casts and rays see front faces only).
            if (!Closed(copy.vertices, triangles))
                for (int i = 0, n = triangles.Count; i + 2 < n; i += 3)
                {
                    triangles.Add(triangles[i]);
                    triangles.Add(triangles[i + 2]);
                    triangles.Add(triangles[i + 1]);
                }
            copy.triangles = triangles.ToArray();
            copy.RecalculateBounds();
            if (!AssetDatabase.LoadAssetAtPath<Mesh>(CollisionPath)) AssetDatabase.CreateAsset(copy, CollisionPath);
            else AssetDatabase.AddObjectToAsset(copy, CollisionPath);
            collisionCopies[source] = copy;
            return copy;
        }

        /// <summary>Lying things follow the ground; standing ones (trees, posts, walls, houses, signs) stay upright.</summary>
        static bool Lies(string asset) =>
            asset.StartsWith("Swamp/Plants/") || asset.StartsWith("Swamp/Deadwood/SM_SW10") || asset.StartsWith("Swamp/Deadwood/SM_SW11") ||
            asset.StartsWith("Swamp/Deadwood/SM_SW12") || asset.StartsWith("Rocks/") || asset.StartsWith("Deadwood/") || asset.StartsWith("Props/") || asset.StartsWith("Decals/") ||
            asset.StartsWith("Plants/") || asset == "Special/FA_SP11_BrokenWagon" || asset == "Markers/FA_MK16_StoneCircle";

        /// <summary>Mean normal of the built ground round a point.</summary>
        static Vector3 GroundNormal(TileTerrain t, Vector2 p, float radius)
        {
            var sum = Vector3.zero;
            for (int k = 0; k < 5; k++)
            {
                var q = k == 0 ? p : p + new Vector2(Mathf.Cos(k * Mathf.PI / 2), Mathf.Sin(k * Mathf.PI / 2)) * radius;
                if (!groundCollider) break;
                var from = groundCollider.transform.TransformPoint(new Vector3(q.x - 8, 80, q.y - 8));
                if (groundCollider.Raycast(new Ray(from, Vector3.down), out var hit, 200)) sum += groundCollider.transform.InverseTransformDirection(hit.normal);
            }
            return sum.sqrMagnitude > 1e-6f ? sum.normalized : Vector3.up;
        }

        /// <summary>Radius of what stands on the ground: the colliders' footprint, else a little of the renderers'.</summary>
        static float Footprint(GameObject go, string asset)
        {
            string id = asset.Substring(asset.LastIndexOf('/') + 1);
            if (asset.StartsWith("Trees/") && TreeCapsules.TryGetValue(id, out var capsules))
            {
                // A tree is measured by its old upright capsules, not its bark (wider, with the branches): it stands
                // where and how deep it always did, and the slopes keep their trees.
                var tr = go.transform;
                Vector3 scale = tr.lossyScale;
                float across = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
                Bounds? all = null;
                foreach (var (centre, r, height) in capsules)
                {
                    float half = Mathf.Max(0, height * Mathf.Abs(scale.y) * .5f - r * across);
                    Vector3 mid = tr.TransformPoint(centre);
                    var box = new Bounds(mid + tr.up * half, Vector3.zero);
                    box.Encapsulate(mid - tr.up * half);
                    box.Expand(r * across * 2);
                    if (all == null) all = box; else { var x = all.Value; x.Encapsulate(box); all = x; }
                }
                return Mathf.Clamp(Mathf.Min(all.Value.extents.x, all.Value.extents.z) * .85f, .1f, 2.2f);
            }
            var colliders = go.GetComponentsInChildren<Collider>();
            Bounds? b = null;
            foreach (var c in colliders) { if (b == null) b = c.bounds; else { var x = b.Value; x.Encapsulate(c.bounds); b = x; } }
            if (b != null) return Mathf.Clamp(Mathf.Min(b.Value.extents.x, b.Value.extents.z) * .85f, .1f, 2.2f);
            foreach (var r in go.GetComponentsInChildren<Renderer>()) { if (b == null) b = r.bounds; else { var x = b.Value; x.Encapsulate(r.bounds); b = x; } }
            return b != null ? Mathf.Clamp(Mathf.Min(b.Value.extents.x, b.Value.extents.z) * .4f, .1f, .6f) : .1f;
        }

        static readonly Vector2[] CornerAt = { new Vector2(0, 16), new Vector2(16, 16), new Vector2(16, 0), new Vector2(0, 0) };

        /// <summary>Near the middle of an edge segment, where the links to neighbouring chunks land.</summary>
        static bool NearLink(Vector2 p, float distance)
        {
            for (int side = 0; side < 4; side++)
                for (int seg = 0; seg < 3; seg++)
                    if (Vector2.Distance(p, Vector2.Lerp(CornerAt[side], CornerAt[(side + 1) & 3], (seg + .5f) / 3)) < distance + .9f) return true;
            return false;
        }

        /// <summary>
        /// Ground height next to the middle of each edge segment (canonical side × 3 + segment, 0.9 m inside): where
        /// the streamer's navigation links between chunks land. Landmark parts meet their neighbours above ground level.
        /// </summary>
        static float[] EdgeHeights(TileTerrain t)
        {
            var result = new float[12];
            for (int side = 0; side < 4; side++)
                for (int seg = 0; seg < 3; seg++)
                {
                    var p = Vector2.Lerp(CornerAt[side], CornerAt[(side + 1) & 3], (seg + .5f) / 3);
                    p += (new Vector2(8, 8) - p).normalized * .9f;
                    result[side * 3 + seg] = GroundY(t, p);
                }
            return result;
        }

        // ---------- sockets ----------

        static void Sockets(ChunkView view, TileTerrain t, System.Random rng)
        {
            var group = new GameObject("Sockets").transform;
            group.SetParent(view.transform, false);
            var candidates = new List<Vector2>();
            for (float x = 1.5f; x <= 14.5f; x += 1f)
                for (float z = 1.5f; z <= 14.5f; z += 1f)
                {
                    var p = new Vector2(x, z);
                    if (!Free(t, p)) continue;
                    candidates.Add(p);
                }
            // Only where the chunk's own navigation is: never inside a rock or under a wall.
            if (view.navMesh)
            {
                var far = new Vector3(-20000, 0, -20000);
                var instance = NavMesh.AddNavMeshData(view.navMesh, far, Quaternion.identity);
                candidates = candidates.Where(p => NavMesh.SamplePosition(far + new Vector3(p.x - 8, GroundY(t, p), p.y - 8), out var hit, .3f, NavMesh.AllAreas)).ToList();
                NavMesh.RemoveNavMeshData(instance);
            }
            // Finds: on the best ground the shape has — the top of a cliff, the floor of a canyon, the corridor of a maze.
            Func<Vector2, bool> prefer = t.Shape.Kind switch
            {
                ShapeKind.Cliff => p => t.Height(p) > Plateau * .8f,
                ShapeKind.Canyon => p => t.Height(p) < -t.CanyonDepth + .3f,
                _ => p => true,
            };
            // A glade keeps its finds in the open.
            if (t.Forest != null && t.Forest.Glade) prefer = p => Vector2.Distance(p, t.Forest.Hub) < ForestLayout.GladeRadius - 1;
            // Behind the deadfall lies only the alcove's own reward.
            if (t.Forest != null && t.Forest.Deadfall) candidates = candidates.Where(p => !t.Forest.InAlcove(p)).ToList();
            var finds = Spread(candidates.Where(prefer).ToList(), 4, rng);
            if (finds.Count == 0) finds = Spread(candidates, 3, rng);
            // Scenes put their finds where the scene points: the top of the knoll, the floor of the ruin.
            if (t.Scene != null)
            {
                var own = t.Scene.Finds.Where(t.InPart).Select(t.Local).ToList();
                // Landmark parts without a spot of their own keep the spread ones.
                if (own.Count > 0 || t.Shape.Kind != ShapeKind.Landmark) finds = own;
            }
            if (t.Variant == "ledge") finds.Insert(0, new Vector2(4.5f, 7.2f));
            float? FindHeight(Vector2 p, int i)
            {
                if (t.Variant == "ledge" && i == 0) return Plateau * .5f + .05f;
                if (t.Scene != null && t.Scene.OnBoardwalk(p + t.Offset, 1.2f)) return SurfaceY(view.transform, t, p);
                return null;
            }
            view.findSockets = finds.Select((p, i) => Socket(group, "Find " + i, t, p, FindHeight(p, i))).ToArray();

            if (t.Variant == "island") view.pocketSocket = Socket(group, "Pocket", t, new Vector2(8, 8), null);
            if (t.Shape.Kind == ShapeKind.Maze) view.pocketSocket = Socket(group, "Pocket", t, t.Forest != null ? t.Forest.PocketSpot : new Vector2(8, 8), null);
            if (t.Scene?.Pocket != null && t.InPart(t.Scene.Pocket.Value))
            {
                // A reward up on what stands there (a sunken hut's roof, a mill) lies on top of it.
                var local = t.Local(t.Scene.Pocket.Value);
                view.pocketSocket = Socket(group, "Pocket", t, local, t.Scene.PocketOnTop ? SurfaceY(view.transform, t, local) : (float?)null);
            }

            Func<Vector2, bool> home = t.Shape.Kind switch
            {
                ShapeKind.Canyon => p => t.Height(p) < -t.CanyonDepth + .3f,
                ShapeKind.Cliff => p => true,
                _ => p => true,
            };
            var creatures = Spread(candidates.Where(home).ToList(), 2, rng);
            if (t.Shape.Kind == ShapeKind.Maze) creatures = new List<Vector2> { new Vector2(8, 8) };
            // In the forest they wait at the heart's tree, in the blind alcove, or where the lanes meet.
            if (t.Forest != null) creatures = new List<Vector2> { t.Forest.Heart || t.Forest.Deadfall ? t.Forest.GuardSpot : t.Forest.Alcove ?? t.Forest.Hub };
            if (t.Scene != null)
            {
                var own = t.Scene.Creatures.Where(t.InPart).Select(t.Local).ToList();
                if (own.Count > 0 || t.Shape.Kind != ShapeKind.Landmark) creatures = own;
            }
            view.creatureSockets = creatures.Select((p, i) => Socket(group, "Creature " + i, t, p, null)).ToArray();
        }

        static Transform Socket(Transform parent, string name, TileTerrain t, Vector2 p, float? height)
        {
            var s = new GameObject(name).transform;
            s.SetParent(parent, false);
            s.localPosition = new Vector3(p.x - 8, (height ?? GroundY(t, p)) + .15f, p.y - 8);
            return s;
        }

        /// <summary>Up to <paramref name="count"/> points far apart from each other (farthest-point sampling).</summary>
        static List<Vector2> Spread(List<Vector2> pool, int count, System.Random rng)
        {
            var result = new List<Vector2>();
            if (pool.Count == 0) return result;
            result.Add(pool[rng.Next(pool.Count)]);
            while (result.Count < count && result.Count < pool.Count)
            {
                Vector2 best = pool[0];
                float bestD = -1;
                foreach (var p in pool)
                {
                    float d = result.Min(q => Vector2.Distance(p, q));
                    if (d > bestD) { bestD = d; best = p; }
                }
                if (bestD < 2.5f) break;
                result.Add(best);
            }
            return result;
        }

        // ---------- navigation ----------

        /// <summary>Navigation area of shallow water (ProjectSettings/NavMeshAreas: «Shallow water», cost 3).</summary>
        public const int ShallowWaterArea = 3;
        /// <summary>Creatures wade in water up to this deep, m; deeper is not walkable for them.</summary>
        public const float CreatureWadeDepth = .7f;

        static NavMeshData Bake(GameObject root, TileTerrain t, string name)
        {
            var triggers = root.GetComponentsInChildren<Collider>(true).Where(c => c.isTrigger && c.enabled).ToList();
            foreach (var c in triggers) c.enabled = false;
            var sources = new List<NavMeshBuildSource>();
            var bounds = new Bounds(new Vector3(0, 2, 0), new Vector3(16, 24, 16));
            // Light loose things are no obstacle to a creature: it shoves them aside (a moved one would leave a stale hole).
            var markups = root.GetComponentsInChildren<PhysicsProp>(true).Where(p => p.body && p.body.mass <= 1.5f)
                .Select(p => new NavMeshBuildMarkup { root = p.transform, ignoreFromBuild = true }).ToList();
            NavMeshBuilder.CollectSources(bounds, ~(1 << 4), NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);
            foreach (var c in triggers) c.enabled = true;
            // Tree crowns are solid as drawn, but nobody walks over them: no navigation up there (where a crown hangs
            // low, the ground under it is still too low to stand on).
            for (int i = 0; i < sources.Count; i++)
                if (sources[i].component is Collider c && c.name.EndsWith("_Crown"))
                {
                    var source = sources[i];
                    source.area = 1;
                    sources[i] = source;
                }
            // Creatures wade (Kayospace «Биом: Гнилая топь»): shallow water is their own, dearer area, so they go in
            // when they must and keep to dry ground when they can; deep water is not walkable. One box per run of
            // like cells along each row, so dry ground inside a river's bend stays plain ground.
            if (t.Wet)
            {
                int n = Mathf.RoundToInt(TileTerrain.Size / Step);
                for (int j = 0; j < n; j++)
                {
                    int run = -1, runArea = 0;
                    for (int i = 0; i <= n; i++)
                    {
                        var p = new Vector2((i + .5f) * Step, (j + .5f) * Step);
                        int area = i < n && t.IsWater(p) ? (t.IsBog(p) || TileTerrain.WaterLevel - t.Height(p) > CreatureWadeDepth ? 1 : ShallowWaterArea) : 0;
                        if (run >= 0 && area == runArea) continue;
                        if (run >= 0)
                        {
                            float x0 = run * Step, x1 = i * Step, z = (j + .5f) * Step;
                            sources.Add(new NavMeshBuildSource
                            {
                                shape = NavMeshBuildSourceShape.ModifierBox,
                                // Up to just over the water: decks over it stay plain walkable ground.
                                transform = Matrix4x4.Translate(new Vector3((x0 + x1) / 2 - 8, -1.75f, z - 8)),
                                size = new Vector3(x1 - x0 + .1f, 3.6f, Step + .1f),
                                area = runArea,
                            });
                        }
                        run = area != 0 ? i : -1;
                        runArea = area;
                    }
                }
            }
            var settings = NavMesh.GetSettingsByID(0);
            var data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (data) data.name = name + " navmesh";
            return data;
        }

        // ---------- content ----------

        /// <summary>Asset ids of the common, the special (was Assets/Game/Prefabs/Trophy …) and the crystal find prefab.</summary>
        const string CommonFind = "e63587611541a43df91765f109770ab8", SpecialFind = "3ce5eb435103343309e6c134c49adce5",
            CrystalFind = "efbf809b7e0ce489daf3213edd5297e6";

        /// <summary>A prefab by file name: in Assets/Game/Prefabs, or wherever else it was moved.</summary>
        static GameObject Prefab(string file)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Game/Prefabs/{file}.prefab");
            if (go) return go;
            foreach (var guid in AssetDatabase.FindAssets($"\"{file}\" t:Prefab"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (System.IO.Path.GetFileNameWithoutExtension(path) == file) return AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }
            return null;
        }

        /// <summary>The content asset: loot by id and every creature the themes name, by id ("bee-swarm" → Bee swarm.prefab).</summary>
        static void EnsureContent()
        {
            var content = AssetDatabase.LoadAssetAtPath<WorldContent>(ContentPath);
            bool created = !content;
            if (created) content = ScriptableObject.CreateInstance<WorldContent>();
            // Loot by asset id: the find prefabs keep it wherever they are moved or renamed.
            WorldLoot Loot(string guid) => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid))?.GetComponent<WorldLoot>();
            WorldCreature[] Creatures(params string[] files) => files.Select(f => Prefab(f)?.GetComponent<WorldCreature>()).Where(c => c).ToArray();
            content.loot.Clear();
            content.loot.Add(new WorldContent.LootEntry { id = "find", prefab = Loot(CommonFind) });
            content.loot.Add(new WorldContent.LootEntry { id = "find-hard", prefab = Loot(SpecialFind) });
            content.loot.Add(new WorldContent.LootEntry { id = "crystal", prefab = Loot(CrystalFind) });
            if (content.loot.Any(e => !e.prefab)) Debug.LogWarning("[World] a find prefab is missing: " + string.Join(", ", content.loot.Where(e => !e.prefab).Select(e => e.id)));
            const string sparkle = "Assets/Plugins/Retro Arsenal/Prefabs/Environment/Sparkle/Mini/";
            content.hardGlow = AssetDatabase.LoadAssetAtPath<GameObject>(sparkle + "SparkleMiniYellowLoop.prefab");
            content.crystalGlow = AssetDatabase.LoadAssetAtPath<GameObject>(sparkle + "SparkleMiniPurpleLoop.prefab");
            content.roadMaterial = GroundMat("OA_Ground_Path");
            content.creatures.Clear();
            foreach (var id in CreatureThemes.AllCreatures())
            {
                string file = char.ToUpperInvariant(id[0]) + id.Substring(1).Replace('-', ' ');
                var prefabs = Creatures(file);
                if (prefabs.Length == 0) Debug.LogWarning("[World] no creature prefab " + file);
                content.creatures.Add(new WorldContent.CreatureEntry { role = id, prefabs = prefabs });
            }
            SwampLifeAssets.Wire(content);
            if (created) AssetDatabase.CreateAsset(content, ContentPath);
            else EditorUtility.SetDirty(content);
        }
    }

}
