using UnityEngine;

namespace Hakaton.Expeditions
{
    /// <summary>
    /// A light thing that floats when it ends up in water by chance (a crate knocked off a bank, a log thrown by a card,
    /// a find that rolled in): below the surface the water pushes up the corners of its box and slows it, so it bobs up,
    /// rocks and drifts to a stop lying on the water. Out of water it does nothing. Boats set in water float with their
    /// own <see cref="Floater"/>; stone, metal, clay and coins have no Buoyant and sink.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Buoyant : MonoBehaviour
    {
        /// <summary>Lift at full depth against its weight: 2 floats half under (wood), nearer 1 sits low (a soaked sack).</summary>
        public float lift = 2;

        static readonly RaycastHit[] Hits = new RaycastHit[8];
        const int WaterLayer = 4;
        const float LookEvery = .2f, LookAgainAfter = .5f;

        Rigidbody body;
        Vector3[] corners;
        float height, surface = float.NaN, nextLook;
        Vector3 lookedAt;

        /// <summary>Adds floating to <paramref name="body"/> (once) unless it already floats as a boat.</summary>
        public static Buoyant Ensure(Rigidbody body, float lift)
        {
            if (!body || body.GetComponent<Floater>()) return null;
            if (!body.TryGetComponent(out Buoyant buoyant)) buoyant = body.gameObject.AddComponent<Buoyant>();
            buoyant.lift = lift;
            return buoyant;
        }

        /// <summary>The surface it last found itself under or on (NaN away from water).</summary>
        public float Surface => surface;

        void Awake() => body = GetComponent<Rigidbody>();

        /// <summary>Its box in its own space, from its colliders (so a model's thin bits do not count).</summary>
        bool Measure()
        {
            var colliders = GetComponentsInChildren<Collider>();
            var box = new Bounds();
            bool any = false;
            var toLocal = transform.worldToLocalMatrix;
            foreach (var c in colliders)
            {
                if (!c || c.isTrigger || !c.enabled) continue;
                var b = c.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = toLocal.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z));
                    if (!any) { box = new Bounds(p, Vector3.zero); any = true; }
                    else box.Encapsulate(p);
                }
            }
            if (!any) return false;
            // A little inside the box: the corners of a crate, not of its bounding air.
            var e = box.extents * .8f;
            corners = new Vector3[8];
            for (int i = 0; i < 8; i++)
                corners[i] = box.center + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            return true;
        }

        /// <summary>The highest water surface over or under it (the Water layer), or NaN.</summary>
        float FindWater()
        {
            var at = body.worldCenterOfMass;
            int n = Physics.RaycastNonAlloc(at + Vector3.up * 8, Vector3.down, Hits, 16, 1 << WaterLayer, QueryTriggerInteraction.Ignore);
            float level = float.NaN;
            for (int i = 0; i < n; i++)
                if (Hits[i].collider) level = float.IsNaN(level) ? Hits[i].point.y : Mathf.Max(level, Hits[i].point.y);
            return level;
        }

        void FixedUpdate()
        {
            if (!body || body.isKinematic) return;
            if (Time.time >= nextLook || (body.position - lookedAt).sqrMagnitude > LookAgainAfter * LookAgainAfter)
            {
                nextLook = Time.time + LookEvery;
                lookedAt = body.position;
                surface = FindWater();
            }
            if (float.IsNaN(surface)) return;
            if (corners == null && !Measure()) return;
            // How tall it stands in the water right now: depth is measured against it, so a log lying flat floats as
            // well as one standing up.
            var b = new Bounds(transform.TransformPoint(corners[0]), Vector3.zero);
            for (int i = 1; i < 8; i++) b.Encapsulate(transform.TransformPoint(corners[i]));
            height = Mathf.Max(.05f, b.size.y / .8f);
            if (b.min.y >= surface) return;
            float weight = body.mass * -Physics.gravity.y, share = body.mass / 8;
            foreach (var corner in corners)
            {
                var at = transform.TransformPoint(corner);
                float depth = surface - at.y;
                if (depth <= 0) continue;
                var v = body.GetPointVelocity(at);
                var force = Vector3.up * (weight * lift / 8 * Mathf.Clamp01(depth / height * 2)) - new Vector3(v.x * .8f, v.y * 2.5f, v.z * .8f) * share;
                body.AddForceAtPosition(force, at);
            }
            // Water stops a spin.
            body.angularVelocity *= 1 - Mathf.Clamp01(Time.fixedDeltaTime * 1.5f);
        }
    }
}
