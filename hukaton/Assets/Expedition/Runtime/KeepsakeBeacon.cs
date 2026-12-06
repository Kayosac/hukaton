using UnityEngine;

namespace Hakaton.Expeditions
{
    /// <summary>
    /// Lights the previous owner's apron where a prize chest poured it out, so it reads in the dark of the anthill
    /// (Kayosac, 2026-12-06: «заметнее подсвети фартук»): a warm pulsing glow round it, a pool of light from above and a
    /// sparkle now and then. Follows the find (not parented: the find tumbles) and goes when it is picked up.
    /// </summary>
    public sealed class KeepsakeBeacon : MonoBehaviour
    {
        public static readonly Color Colour = new Color(1f, .8f, .42f);

        const float GlowRange = 5.5f, GlowLow = 2.2f, GlowHigh = 4.2f, PulseRate = 2.4f;
        const float SpotHeight = 3.2f, SpotIntensity = 9f, SpotAngle = 34f, SparkleEvery = .55f;

        WorldLoot loot;
        ExpeditionWorld world;
        Light glow, spot;
        float sparkleAt;

        /// <summary>Lights <paramref name="loot"/> until it is picked up.</summary>
        public static KeepsakeBeacon Light(WorldLoot loot, ExpeditionWorld world)
        {
            if (!loot) return null;
            var beacon = new GameObject("Keepsake Beacon").AddComponent<KeepsakeBeacon>();
            beacon.transform.SetParent(world && world.spawnedObjects ? world.spawnedObjects : null, true);
            beacon.loot = loot;
            beacon.world = world;
            beacon.Build();
            beacon.LateUpdate();
            return beacon;
        }

        void Build()
        {
            glow = new GameObject("Glow").AddComponent<Light>();
            glow.transform.SetParent(transform, false);
            glow.type = LightType.Point;
            glow.color = Colour;
            glow.range = GlowRange;
            glow.intensity = GlowHigh;
            glow.shadows = LightShadows.None;
            spot = new GameObject("From Above").AddComponent<Light>();
            spot.transform.SetParent(transform, false);
            spot.transform.localPosition = Vector3.up * SpotHeight;
            spot.transform.localRotation = Quaternion.LookRotation(Vector3.down);
            spot.type = LightType.Spot;
            spot.color = Color.Lerp(Colour, Color.white, .4f);
            spot.range = SpotHeight + 2;
            spot.spotAngle = SpotAngle;
            spot.innerSpotAngle = SpotAngle * .5f;
            spot.intensity = SpotIntensity;
            spot.shadows = LightShadows.None;
        }

        /// <summary>The beacon is still lit (the find lies there, not yet picked up).</summary>
        public bool Lit => loot && !loot.Taken && loot.gameObject.activeInHierarchy;

        void LateUpdate()
        {
            if (!Lit) { Destroy(gameObject); return; }
            var at = loot.transform.position;
            transform.SetPositionAndRotation(at, Quaternion.identity);
            glow.transform.localPosition = Vector3.up * .45f;
            glow.intensity = Mathf.Lerp(GlowLow, GlowHigh, .5f + .5f * Mathf.Sin(Time.time * PulseRate));
            if (world && world.vfx && Time.time >= sparkleAt)
            {
                sparkleAt = Time.time + SparkleEvery;
                world.Spawn(world.vfx.pickupSparkle, at + Vector3.up * .3f + Random.insideUnitSphere * .25f, Quaternion.identity, Colour, 1.1f);
            }
        }
    }
}
