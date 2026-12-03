using UnityEngine;

namespace Hakaton.WorldAssembly.Unity
{
    /// <summary>
    /// Mountains beyond the fog (Kayospace «Открытый мир v2», 2: силуэты до 200 м): a coarse height field of the
    /// world's raised corners over every chunk that is not loaded, at the real heights so it meets the loaded chunks'
    /// edges. The shader fades it in from the fog colour by distance. Rebuilt when the player enters another chunk or
    /// chunks load or unload.
    /// </summary>
    [RequireComponent(typeof(WorldStreamer))]
    public sealed class FarSilhouettes : MonoBehaviour
    {
        public Material material;
        [Tooltip("Silhouettes fade in from the fog from this distance on: about where loaded chunks end (they stay up to the streamer's unload radius), so the two meet where both are fog.")]
        [Min(16)] public float nearRadius = 96;
        [Tooltip("Over this many metres past Near Radius.")]
        [Min(1)] public float fadeIn = 40;
        [Min(32)] public float farRadius = 250;
        [Tooltip("How dark the silhouettes get against the fog.")]
        [Range(0, 1)] public float strength = .5f;

        WorldStreamer streamer;
        Mesh mesh;
        Material fieldMaterial;
        Camera stretched;
        float savedFar;
        GameObject field;
        ChunkCoord last = new ChunkCoord(int.MinValue, int.MinValue);
        int lastLoaded = -1;

        void Awake() => streamer = GetComponent<WorldStreamer>();

        void LateUpdate()
        {
            bool on = streamer.Active && streamer.player && material;
            if (field) field.SetActive(on);
            Reach(on ? streamer.World?.viewCamera : null, farRadius);
            if (!on) { last = new ChunkCoord(int.MinValue, int.MinValue); fieldAt = last; lastLoaded = -1; return; }
            var here = streamer.CoordAt(streamer.player.position);
            if (!here.Equals(last) || streamer.Version != lastLoaded)
            {
                last = here;
                lastLoaded = streamer.Version;
                Rebuild(here);
            }
        }

        /// <summary>
        /// The player's camera stops at the fog (60 m) everywhere else; out in the world it has to reach the
        /// silhouettes. Chunks cull their own detail at about 70 m, so only their ground is drawn further out.
        /// Restored when the outing ends.
        /// </summary>
        void Reach(Camera cam, float range)
        {
            if (stretched && stretched != cam)
            {
                stretched.farClipPlane = savedFar;
                stretched = null;
            }
            if (!cam) return;
            if (stretched != cam) { savedFar = cam.farClipPlane; stretched = cam; }
            cam.farClipPlane = Mathf.Max(savedFar, range + 20);
        }

        void OnDisable() => Reach(null, 0);

        /// <summary>The scene's fog changed (the air of the place, see <see cref="WorldAtmosphere"/>): fade by the same fog.</summary>
        public void FogChanged()
        {
            float density = RenderSettings.fog ? RenderSettings.fogDensity : 0;
            if (fieldMaterial) fieldMaterial.SetFloat("_FogDensity", density);
        }

        void Ensure()
        {
            if (field) return;
            field = new GameObject("Far silhouettes");
            field.transform.SetParent(transform, false);
            mesh = new Mesh { name = "Far silhouettes", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            field.AddComponent<MeshFilter>().sharedMesh = mesh;
            fieldMaterial = new Material(material) { name = "Far silhouettes" };
            // Never before the loaded chunks end: they stay loaded up to the streamer's unload radius.
            fieldMaterial.SetFloat("_Near", Mathf.Max(nearRadius, streamer.unloadRadius + 6));
            fieldMaterial.SetFloat("_FadeIn", fadeIn);
            fieldMaterial.SetFloat("_Far", farRadius);
            fieldMaterial.SetFloat("_FogDensity", RenderSettings.fog ? RenderSettings.fogDensity : 0);
            var r = field.AddComponent<MeshRenderer>();
            r.sharedMaterial = fieldMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        /// <summary>Low ground in clear air: about the moss of the chunks' ground (alpha 0: only the scene's fog applies).</summary>
        static readonly Color Ground = new Color(.43f, .45f, .27f, 0).linear;

        Color Colour(float level)
        {
            var fog = RenderSettings.fogColor;
            var dark = new Color(fog.r * .45f, fog.g * .42f, fog.b * .4f);
            // Vertex colours are not converted to linear space: convert here, as the fog colour is.
            return Color.Lerp(fog, dark, Mathf.Clamp01(strength * (.7f + .3f * level))).linear;
        }

        /// <summary>Sub-steps per chunk side: enough for a cliff to stand as a wall in the middle of its chunk.</summary>
        const int Sub = 4;
        ChunkCoord fieldAt = new ChunkCoord(int.MinValue, int.MinValue);
        readonly System.Collections.Generic.List<int> fieldTriangles = new System.Collections.Generic.List<int>();

        void Rebuild(ChunkCoord here)
        {
            Ensure();
            var map = streamer.Map;
            float size = map.Rules.ChunkSize;
            var origin = streamer.root ? streamer.root.position : transform.position;
            field.transform.position = Vector3.zero;
            int reach = Mathf.CeilToInt(farRadius / size);
            int n = reach * 2 + 1;
            // Heights and colours only change when the player enters another chunk; the holes for loaded chunks
            // change with every load.
            if (!here.Equals(fieldAt)) Field(here, origin, reach, n);
            fieldTriangles.Clear();
            int row = n * Sub + 1;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    int ci = here.X - reach + i, cj = here.Y - reach + j;
                    float dx = (ci - here.X) * size, dz = (cj - here.Y) * size;
                    if (dx * dx + dz * dz > farRadius * farRadius) continue;
                    // Where the real chunk stands, it shows itself.
                    if (streamer.IsLoaded(new ChunkCoord(ci, cj))) continue;
                    for (int u = 0; u < Sub; u++)
                        for (int v = 0; v < Sub; v++)
                        {
                            int x = i * Sub + u, z = j * Sub + v;
                            int a = x * row + z, b = (x + 1) * row + z, c = (x + 1) * row + z + 1, e = x * row + z + 1;
                            fieldTriangles.Add(a); fieldTriangles.Add(e); fieldTriangles.Add(c);
                            fieldTriangles.Add(a); fieldTriangles.Add(c); fieldTriangles.Add(b);
                        }
                }
            mesh.SetTriangles(fieldTriangles, 0);
            mesh.RecalculateBounds();
        }

        /// <summary>
        /// The world's raised ground round <paramref name="here"/> at its real heights, Sub × Sub steps a chunk: inside
        /// a chunk whose corners differ the ground rises as a wall where the real cliff stands (its middle), not as a
        /// slope over the whole chunk, so far plateaus stand on the land instead of floating over a fogged slope.
        /// </summary>
        void Field(ChunkCoord here, Vector3 origin, int reach, int n)
        {
            var map = streamer.Map;
            float size = map.Rules.ChunkSize, plateau = map.Rules.PlateauHeight;
            int row = n * Sub + 1;
            var vertices = new Vector3[row * row];
            var colours = new Color[vertices.Length];
            for (int x = 0; x < row; x++)
                for (int z = 0; z < row; z++)
                {
                    // Chunk (ci, cj) runs from corner (ci, cj) (south-west) to corner (ci + 1, cj + 1).
                    int i = Mathf.Min(x / Sub, n - 1), j = Mathf.Min(z / Sub, n - 1);
                    float fx = (x - i * Sub) / (float)Sub, fz = (z - j * Sub) / (float)Sub;
                    int ci = here.X - reach + i, cj = here.Y - reach + j;
                    int sw = map.Corners.Level(ci, cj), se = map.Corners.Level(ci + 1, cj), nw = map.Corners.Level(ci, cj + 1), ne = map.Corners.Level(ci + 1, cj + 1);
                    int low = Mathf.Min(Mathf.Min(sw, se), Mathf.Min(nw, ne)), high = Mathf.Max(Mathf.Max(sw, se), Mathf.Max(nw, ne));
                    float f = Mathf.Lerp(Mathf.Lerp(sw, se, fx), Mathf.Lerp(nw, ne, fx), fz) - low;
                    float level = high > low ? low + Mathf.Clamp01((f - .5f) * 8 + .5f) : low;
                    float px = (ci - .5f + fx) * size, pz = (cj - .5f + fz) * size;
                    // A little lower than the real ground, so the field meets the loaded chunks' edges and never shows over them.
                    float y = level > .01f ? level * plateau - .3f : -.6f;
                    vertices[x * row + z] = origin + new Vector3(px, y, pz);
                    // Low ground is the fog itself; raised ground darkens out of it, its walls darkest, and the ground at
                    // their foot a little, so a plateau stands on the land.
                    bool wall = level > low + .05f && level < high - .05f;
                    colours[x * row + z] = level > .05f ? Colour(wall ? level + 1 : level) : high > low ? Colour(.4f) : Ground;
                }
            mesh.Clear();
            mesh.vertices = vertices;
            mesh.colors = colours;
            fieldAt = here;
        }

        void OnDestroy()
        {
            if (mesh) Destroy(mesh);
            if (fieldMaterial) Destroy(fieldMaterial);
        }
    }
}
