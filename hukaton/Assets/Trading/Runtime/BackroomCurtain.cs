using Hakaton.Feel;
using UnityEngine;

namespace Hakaton.Trading.Unity
{
    /// <summary>
    /// The cloth curtain in the backroom doorway: two halves hung from the rail, drawn apart to the jambs or together.
    /// Shut while the backroom is not yet the player's (<see cref="Locked"/>: the tutorial), and then it also stops
    /// him. <see cref="Invite"/>: the goblin first calls the player through; the curtain draws apart slowly as soon as
    /// the player looks at it (so he sees it part), and stays apart until he has come up to it. From then on it parts by itself while the player is near the doorway and
    /// falls shut behind him. The halves are built here as cloth with folds: gathered, the folds grow deep; the hem
    /// trails the rail a little, so the cloth swings.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BackroomCurtain : MonoBehaviour
    {
        [Header("Cloth")]
        public Material cloth;
        [Tooltip("Local X of the rail ends, where each half is hung (left is negative).")]
        public float railHalfWidth = .47f;
        [Tooltip("Shut, each half reaches this far past the middle so the two overlap.")]
        public float overlap = .03f;
        [Tooltip("Drawn apart, each half is gathered to this width at its jamb.")]
        public float gatheredWidth = .17f;
        [Tooltip("Local Y of the rail rings and of the hem.")]
        public float top = 2.06f, bottom = .05f;
        [Tooltip("Local Z of the left and the right half (a little apart, so the overlap does not flicker).")]
        public float leftZ = .06f, rightZ = .085f;
        [Tooltip("How much longer the cloth is than the half it covers when shut (folds even when shut).")]
        [Min(1)] public float fullness = 1.12f;
        [Tooltip("Folds across each half.")]
        [Min(1)] public int folds = 5;
        [Range(2, 64)] public int columns = 40;
        [Range(2, 32)] public int rows = 10;

        [Header("Motion")]
        [Tooltip("Seconds to part / to fall shut (smoothed).")]
        [Min(.05f)] public float openSeconds = .12f, closeSeconds = .15f;
        [Tooltip("Seconds to part when the goblin first calls the player in, after a short wait.")]
        [Min(.05f)] public float inviteSeconds = .3f;
        [Min(0)] public float inviteDelay = .2f;
        [Tooltip("The hem follows the rail on a spring: stiffness and damping.")]
        [Min(1)] public float hemStiffness = 140;
        [Min(0)] public float hemDamping = 12;

        [Header("Player")]
        [Tooltip("The player's view; the main camera when empty. Where it stands and where it looks decide the curtain.")]
        public Transform player;
        [Tooltip("From the shop: the curtain parts while the player is this close to it (metres, along the ground) and " +
                 "looks its way. The counter is right in front of the doorway, so the player's back to it keeps it shut.")]
        [Min(.2f)] public float reach = 1.3f;
        [Tooltip("This close (metres) it parts whichever way the player looks: he is in the doorway.")]
        [Min(.1f)] public float doorwayReach = .38f;
        [Tooltip("From the backroom side it parts while the player is this close, whichever way he looks.")]
        [Min(.2f)] public float backroomReach = 1.2f;
        [Tooltip("Looking its way: the cosine of the angle between the view and the curtain, along the ground.")]
        [Range(-1, 1)] public float facing = .35f;
        [Tooltip("Called in, the curtain waits until the player looks at it and only then parts, so he sees it: its " +
                 "middle this far inside the edges of the view (a share of the screen)...")]
        [Range(0, .5f)] public float seenMargin = .12f;
        [Tooltip("...and the player at most this many metres away.")]
        [Min(1)] public float seenDistance = 9;
        [Tooltip("Stops the player while the curtain is locked shut.")]
        public Collider blocker;

        [Header("Sound")]
        public SfxPlayer sfx;
        public SfxCue openCue, inviteCue, closeCue;

        /// <summary>The backroom is not yet the player's: the curtain stays shut and stops him.</summary>
        public bool Locked
        {
            get => locked;
            set
            {
                if (locked == value) return;
                locked = value;
                if (locked) invited = false;
                if (blocker) blocker.enabled = locked;
            }
        }

        /// <summary>How far the curtain is drawn apart: 0 shut, 1 gathered at the jambs.</summary>
        public float Openness => open;
        /// <summary>Called in, it stands open until the player has come up to it.</summary>
        public bool Invited => invited;
        public bool PlayerNear { get; private set; }
        /// <summary>Called in, the player has looked at the curtain: it is parting.</summary>
        public bool Seen => seen;

        bool locked, invited, wasNearSinceInvite, seen;
        float open, openVelocity, hem, hemVelocity, inviteWait, lastTarget;
        Mesh leftMesh, rightMesh;
        Vector3[] vertices;

        void Awake()
        {
            leftMesh = Build("Curtain_Cloth_Left", -1, leftZ);
            rightMesh = Build("Curtain_Cloth_Right", 1, rightZ);
            if (blocker) blocker.enabled = locked;
            Shape();
        }

        void OnDestroy()
        {
            if (leftMesh) Destroy(leftMesh);
            if (rightMesh) Destroy(rightMesh);
        }

        /// <summary>The goblin calls the player into the backroom for the first time: the curtain parts slowly.</summary>
        public void Invite()
        {
            Locked = false;
            if (invited) return;
            invited = true;
            wasNearSinceInvite = false;
            seen = false;
            inviteWait = inviteDelay;
        }

        /// <summary>The target openness now.</summary>
        public float Target
        {
            get
            {
                if (locked) return 0;
                if (invited) return seen && inviteWait <= 0 ? 1 : 0;
                return PlayerNear ? 1 : 0;
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            PlayerNear = IsPlayerNear();
            if (invited)
            {
                if (!seen) seen = InView();
                else if (inviteWait > 0) inviteWait -= dt;
                // Called in, the curtain waits for the player; once he has been at it and walks off, it is the usual one.
                if (PlayerNear) wasNearSinceInvite = true;
                else if (wasNearSinceInvite) invited = false;
            }
            float target = Target;
            if (target != lastTarget)
            {
                Play(target > lastTarget ? (invited ? inviteCue : openCue) : closeCue);
                lastTarget = target;
            }
            float seconds = target > open ? (invited ? inviteSeconds : openSeconds) : closeSeconds;
            open = Mathf.SmoothDamp(open, target, ref openVelocity, seconds, Mathf.Infinity, dt);
            // The hem trails the rings on a spring and swings a little past them.
            hemVelocity += (hemStiffness * (open - hem) - hemDamping * hemVelocity) * dt;
            hem += hemVelocity * dt;
            Shape();
        }

        Transform View => player ? player : Camera.main ? Camera.main.transform : null;

        bool IsPlayerNear()
        {
            var view = View;
            if (!view) return false;
            Vector3 local = transform.InverseTransformPoint(view.position);
            local.y = 0;
            float distance = local.magnitude;
            if (distance <= doorwayReach) return true;
            // Behind the curtain (local -Z) is the backroom.
            if (local.z < 0) return distance <= backroomReach;
            if (distance > reach) return false;
            Vector3 toCurtain = transform.position - view.position, look = view.forward;
            toCurtain.y = 0;
            look.y = 0;
            return toCurtain.sqrMagnitude < 1e-4f || look.sqrMagnitude < 1e-4f
                || Vector3.Dot(toCurtain.normalized, look.normalized) >= facing;
        }

        /// <summary>The middle of the curtain is well inside the player's view, not too far off.</summary>
        bool InView()
        {
            var view = View;
            if (!view) return true;
            Vector3 middle = transform.TransformPoint(new Vector3(0, (top + bottom) * .5f, 0));
            if ((middle - view.position).sqrMagnitude > seenDistance * seenDistance) return false;
            var camera = view.GetComponent<Camera>();
            if (!camera) return Vector3.Dot((middle - view.position).normalized, view.forward) > .8f;
            Vector3 point = camera.WorldToViewportPoint(middle);
            return point.z > 0 && point.x > seenMargin && point.x < 1 - seenMargin && point.y > seenMargin && point.y < 1 - seenMargin;
        }

        void Play(SfxCue cue)
        {
            if (!cue) return;
            if (!sfx) sfx = FindAnyObjectByType<SfxPlayer>();
            if (sfx) sfx.Play(cue, transform.position);
        }

        Mesh Build(string name, int side, float z)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.layer = gameObject.layer;
            var mesh = new Mesh { name = name };
            mesh.MarkDynamic();
            int perSide = (columns + 1) * (rows + 1);
            var uv = new Vector2[perSide * 2];
            var triangles = new int[columns * rows * 12];
            int t = 0;
            for (int face = 0; face < 2; face++)
            {
                int o = face * perSide;
                for (int r = 0; r <= rows; r++)
                for (int c = 0; c <= columns; c++)
                    uv[o + r * (columns + 1) + c] = new Vector2((float)c / columns, 1 - (float)r / rows);
                for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                {
                    int a = o + r * (columns + 1) + c, b = a + 1, d = a + columns + 1, e = d + 1;
                    // Front and back faces wind the other way round; the right half is mirrored, so it winds back too.
                    bool flip = (face == 1) ^ (side > 0);
                    if (!flip) { triangles[t++] = a; triangles[t++] = b; triangles[t++] = d; triangles[t++] = b; triangles[t++] = e; triangles[t++] = d; }
                    else { triangles[t++] = a; triangles[t++] = d; triangles[t++] = b; triangles[t++] = b; triangles[t++] = d; triangles[t++] = e; }
                }
            }
            mesh.vertices = new Vector3[perSide * 2];
            mesh.uv = uv;
            mesh.triangles = triangles;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = cloth;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
            return mesh;
        }

        void Shape()
        {
            Fill(leftMesh, -1, leftZ);
            Fill(rightMesh, 1, rightZ);
        }

        /// <summary>Lays one half out: hung at the rail end, reaching to the middle when shut, gathered at the jamb when apart.</summary>
        void Fill(Mesh mesh, int side, float z)
        {
            if (!mesh) return;
            int perSide = (columns + 1) * (rows + 1);
            if (vertices == null || vertices.Length != perSide * 2) vertices = new Vector3[perSide * 2];
            float shutWidth = railHalfWidth + overlap;
            float length = shutWidth * fullness;
            for (int r = 0; r <= rows; r++)
            {
                float down = (float)r / rows;
                // Lower down the cloth follows the hem's lagging openness more than the rings'.
                float o = Mathf.Lerp(open, hem, Mathf.Pow(down, 1.3f));
                float width = Mathf.Lerp(shutWidth, gatheredWidth, Mathf.Clamp(o, -.15f, 1.1f));
                width = Mathf.Max(.04f, width);
                // A zigzag of the same cloth length: the narrower, the deeper the folds.
                float depth = Mathf.Sqrt(Mathf.Max(0, length * length - width * width)) / (4f * folds);
                depth *= Mathf.Lerp(1, 1.25f, down);
                float y = Mathf.Lerp(top, bottom, down);
                for (int c = 0; c <= columns; c++)
                {
                    float u = (float)c / columns;
                    // Hung at the rail end (u = 0), reaching inwards.
                    float x = side * (railHalfWidth - u * width);
                    float fold = Mathf.Sin(u * folds * Mathf.PI * 2) * depth;
                    var v = new Vector3(x, y, z + fold);
                    vertices[r * (columns + 1) + c] = v;
                    vertices[perSide + r * (columns + 1) + c] = v;
                }
            }
            mesh.vertices = vertices;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
    }
}
