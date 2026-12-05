using Hakaton.Expeditions;
using UnityEngine;

namespace Hakaton.WorldAssembly.Unity
{
    /// <summary>
    /// A loose chunk of earth from a dungeon's ceiling fall or a blown rubble plug: it knocks like stone where it lands
    /// and rolls (the shared knock of loose things, <see cref="PropImpacts.Collided"/>, with its voice limits).
    /// </summary>
    public sealed class FallenChunk : MonoBehaviour
    {
        Rigidbody body;
        float quietUntil;

        void Awake() => body = GetComponent<Rigidbody>();

        void OnCollisionEnter(Collision collision)
        {
            if (!body) body = GetComponent<Rigidbody>();
            if (body) PropImpacts.Collided(body, PropSurface.Stone, collision, ref quietUntil);
        }
    }
}
