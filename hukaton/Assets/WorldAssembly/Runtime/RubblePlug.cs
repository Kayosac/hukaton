using Hakaton.Decks;
using Hakaton.Decks.Unity;
using Hakaton.Expeditions;
using Hakaton.Expeditions.Cards;
using Hakaton.Feel;
using UnityEngine;

namespace Hakaton.WorldAssembly.Unity
{
    /// <summary>
    /// A heap of loose earth that fills a way from wall to wall (a dungeon stash's lock). Taken at once by the «Сквозняк»
    /// card's gust, a powder barrel going off near it (<see cref="PowderBarrel.Blasted"/>), «Тяжёлый удар» thrown into it
    /// or «Камнепад» dropped on it: the heap is blown off as tumbling chunks in a cloud of dust, and the way is open for the
    /// rest of the outing. Dug away slowly (Kayosac, 2026-12-06): every kick takes a tenth off, a recruited worker ant's
    /// blow a third to a fifth (<see cref="IDiggable"/>), and the heap sinks with each, a few clods rolling off, until the
    /// last blow opens it. The heap is solid as it looks; nothing invisible blocks.
    /// </summary>
    public sealed class RubblePlug : MonoBehaviour, IDiggable
    {
        [Tooltip("The heap as it stands (with its own colliders).")]
        public GameObject intact;
        [Tooltip("Solid across the way, within the heap's shape.")]
        public Collider barrier;
        [Tooltip("A gust reaching this far from the heap's middle takes it, m.")]
        [Min(.2f)] public float reach = 1.8f;
        [Tooltip("Chunks blown off (each child is one chunk).")]
        public GameObject debris;
        [Tooltip("Dust as it goes (a VfxBurst prefab).")]
        public GameObject dust;
        [Min(1)] public int chunks = 9;
        [Tooltip("The heap going (the dungeon's collapse crash).")]
        public SfxCue sound;

        public bool Cleared { get; private set; }
        [Tooltip("Kicks it takes to dig through.")]
        [Min(1)] public int kicks = 10;
        [Tooltip("A recruited worker ant's blows to dig through: from and to.")]
        public Vector2Int digs = new Vector2Int(3, 5);
        /// <summary>What is left of the heap, 1 whole to 0 gone.</summary>
        public float Left { get; private set; } = 1;
        int digsNeeded;
        Vector3 heapScale = Vector3.one;
        [Tooltip("A powder barrel's blast takes the heap when its middle is within the blast's radius and this much more, m.")]
        [Min(0)] public float blastSlack = 1.3f;
        ExpeditionWorld world;
        float nextLook;

        public void Init(ExpeditionWorld owner, GameObject chunkPrefab, GameObject dustPrefab, SfxCue crash = null)
        {
            if (world) world.ImpactedBy -= CardHit;
            world = owner;
            if (world && isActiveAndEnabled) world.ImpactedBy += CardHit;
            if (crash) sound = crash;
            if (chunkPrefab) debris = chunkPrefab;
            if (dustPrefab) dust = dustPrefab;
        }

        void Awake()
        {
            if (intact) heapScale = intact.transform.localScale;
            digsNeeded = Random.Range(Mathf.Min(digs.x, digs.y), Mathf.Max(digs.x, digs.y) + 1);
        }

        void OnEnable()
        {
            PowderBarrel.Blasted += Blasted;
            if (world) world.ImpactedBy += CardHit;
            if (!Diggables.All.Contains(this)) Diggables.All.Add(this);
        }

        void OnDisable()
        {
            PowderBarrel.Blasted -= Blasted;
            if (world) world.ImpactedBy -= CardHit;
            Diggables.All.Remove(this);
        }

        // ---------- what takes it at once ----------

        /// <summary>«Тяжёлый удар» into it, «Камнепад» on it (after the stones' fall).</summary>
        void CardHit(CardCopy copy, CardDefinition definition, Collider target, Vector3 point)
        {
            if (Cleared || !definition) return;
            var middle = Middle;
            if (definition.id == "heavy_strike")
            {
                bool intoIt = target && target.GetComponentInParent<RubblePlug>() == this;
                if (intoIt || (point - middle).sqrMagnitude < 2.2f * 2.2f) Blow(middle - point);
            }
            else if (definition.id == "rockfall" && definition.effectAsset is RockfallEffect rockfall)
            {
                float reach = rockfall.radius.i + blastSlack;
                var flat = point - transform.position;
                flat.y = 0;
                if (flat.sqrMagnitude <= reach * reach && Mathf.Abs(point.y - transform.position.y) < 3)
                    StartCoroutine(After(rockfall.delay + .05f, Vector3.down));
            }
        }

        System.Collections.IEnumerator After(float seconds, Vector3 direction)
        {
            yield return new WaitForSeconds(seconds);
            Blow(direction.y < -.5f ? transform.forward : direction);
        }

        // ---------- dug away ----------

        public bool Open => Cleared;
        public Vector3 Middle => transform.position + Vector3.up * 1.2f;

        /// <summary>In front of the heap, on the way-in side (−Z) unless <paramref name="from"/> is behind it.</summary>
        public Vector3 DigSpot(Vector3 from)
        {
            float side = Vector3.Dot(from - transform.position, transform.forward) > 0 ? 1 : -1;
            return transform.position + transform.forward * (1.25f * side);
        }

        public bool Kicked(Vector3 point, Vector3 direction)
        {
            if (Cleared) return false;
            Chip(1f / Mathf.Max(1, kicks), point, direction);
            return true;
        }

        public void Dug(WorldCreature by)
        {
            if (Cleared || !by) return;
            Chip(1f / Mathf.Max(1, digsNeeded), Middle - transform.forward * .6f, Middle - by.transform.position);
        }

        /// <summary>Takes <paramref name="share"/> of the heap off: it sinks, a few clods roll off, dust; the last share opens it.</summary>
        public void Chip(float share, Vector3 point, Vector3 direction)
        {
            if (Cleared) return;
            Left = Mathf.Max(0, Left - share);
            if (Left <= .001f) { Blow(direction); return; }
            if (intact)
            {
                // Lower and a little narrower with each blow: a third of its height at the last one before it goes.
                float t = Left;
                intact.transform.localScale = Vector3.Scale(heapScale, new Vector3(Mathf.Lerp(.7f, 1, t), Mathf.Lerp(.3f, 1, t), Mathf.Lerp(.85f, 1, t)));
            }
            direction.y = 0;
            direction = direction.sqrMagnitude > .01f ? direction.normalized : -transform.forward;
            var burst = dust ? dust.GetComponent<VfxBurst>() : null;
            VfxBurst.Spawn(burst, point, Quaternion.LookRotation(-direction), transform, new Color(.55f, .42f, .32f), .7f);
            if (world && sound) world.Play(sound, point, .35f, Random.Range(1.15f, 1.35f));
            Clods(2, point, -direction, 2.5f, 4.5f);
        }

        void Blasted(Vector3 centre, float radius)
        {
            if (Cleared) return;
            var middle = transform.position + Vector3.up * 1.2f;
            if ((middle - centre).sqrMagnitude > (radius + blastSlack) * (radius + blastSlack)) return;
            Blow(middle - centre);
        }

        void Update()
        {
            if (Cleared || Time.time < nextLook) return;
            nextLook = Time.time + .1f;
            var middle = transform.position + Vector3.up * 1.2f;
            foreach (var gust in FindObjectsByType<DraftGust>(FindObjectsSortMode.None))
                if (gust && gust.Blowing && gust.Strip.Overlaps(middle, reach))
                {
                    Blow(gust.Strip.Direction);
                    return;
                }
        }

        /// <summary>The gust takes the heap: chunks fly off along <paramref name="wind"/>, the way opens.</summary>
        public void Blow(Vector3 wind)
        {
            if (Cleared) return;
            Cleared = true;
            wind.y = 0;
            wind = wind.sqrMagnitude > .01f ? wind.normalized : transform.forward;
            if (barrier) barrier.enabled = false;
            if (intact) intact.SetActive(false);
            var burst = dust ? dust.GetComponent<VfxBurst>() : null;
            var colour = new Color(.55f, .42f, .32f);
            VfxBurst.Spawn(burst, transform.position + Vector3.up * .8f, Quaternion.LookRotation(wind), transform, colour, 2.2f);
            VfxBurst.Spawn(burst, transform.position + wind * 2 + Vector3.up * 1.2f, Quaternion.LookRotation(wind), transform, colour, 1.8f);
            if (world && world.feel) world.feel.AddTrauma(.2f);
            if (world && sound) world.Play(sound, transform.position + Vector3.up * .8f);
            Clods(chunks, transform.position, wind, 6, 11, true);
        }

        /// <summary>Chunks of the heap thrown off along <paramref name="along"/>.</summary>
        void Clods(int count, Vector3 from, Vector3 along, float slow, float fast, bool whole = false)
        {
            if (!debris || debris.transform.childCount == 0) return;
            for (int i = 0; i < count; i++)
            {
                var source = debris.transform.GetChild(Random.Range(0, debris.transform.childCount));
                var at = whole ? transform.position + transform.right * Random.Range(-1.3f, 1.3f) + Vector3.up * Random.Range(.3f, 2.2f)
                    : from + Random.insideUnitSphere * .3f + Vector3.up * .2f;
                var chunk = Instantiate(source.gameObject, at, Random.rotation, transform);
                chunk.name = "Blown " + source.name;
                foreach (var col in chunk.GetComponentsInChildren<Collider>()) DestroyImmediate(col);
                var mesh = chunk.GetComponentInChildren<MeshFilter>();
                if (mesh)
                {
                    var mc = mesh.gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = mesh.sharedMesh;
                    mc.convex = true;
                }
                var body = chunk.AddComponent<Rigidbody>();
                body.mass = 2;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.linearVelocity = along * Random.Range(slow, fast) + Vector3.up * Random.Range(1f, 3f);
                body.angularVelocity = Random.insideUnitSphere * 8;
                chunk.AddComponent<FallenChunk>();
            }
        }
    }
}
