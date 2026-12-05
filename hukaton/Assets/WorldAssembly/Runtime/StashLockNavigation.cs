using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace Hakaton.WorldAssembly.Unity
{
    /// <summary>
    /// A dungeon stash's lock (a root curtain, a rubble plug) cut out of the navigation while it stands: the creatures do
    /// not plan their way through it and press against it. Once the card has opened it (nothing solid of it is left
    /// standing: its barrier off, its heap gone; flying chunks do not count) the way is theirs again.
    /// </summary>
    public sealed class StashLockNavigation : MonoBehaviour
    {
        NavMeshObstacle cut;
        readonly List<Collider> solid = new List<Collider>();
        float nextLook;

        void Start()
        {
            var bounds = new Bounds();
            bool any = false;
            foreach (var col in GetComponentsInChildren<Collider>())
            {
                if (!Solid(col)) continue;
                solid.Add(col);
                // The collider's world box seen from the lock: its eight corners in the lock's own frame.
                var b = col.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = transform.InverseTransformPoint(new Vector3(i % 2 == 0 ? b.min.x : b.max.x, i / 2 % 2 == 0 ? b.min.y : b.max.y, i / 4 == 0 ? b.min.z : b.max.z));
                    if (!any) { bounds = new Bounds(corner, Vector3.zero); any = true; }
                    else bounds.Encapsulate(corner);
                }
            }
            if (!any) { enabled = false; return; }
            cut = gameObject.AddComponent<NavMeshObstacle>();
            cut.shape = NavMeshObstacleShape.Box;
            cut.center = bounds.center;
            cut.size = Vector3.Max(bounds.size, new Vector3(.3f, .5f, .3f));
            cut.carving = true;
            cut.carveOnlyStationary = true;
        }

        void Update()
        {
            if (!cut || Time.time < nextLook) return;
            nextLook = Time.time + .5f;
            foreach (var col in solid)
                if (col && col.enabled && col.gameObject.activeInHierarchy) return;
            // Opened: the way through is walkable again.
            cut.enabled = false;
            enabled = false;
        }

        static bool Solid(Collider col) => col && col.enabled && !col.isTrigger && col.gameObject.activeInHierarchy
                                           && !(col.attachedRigidbody && !col.attachedRigidbody.isKinematic);
    }
}
