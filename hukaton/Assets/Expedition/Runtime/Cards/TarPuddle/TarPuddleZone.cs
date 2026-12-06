using System.Collections.Generic;
using Hakaton.Character;
using Hakaton.Feel;
using UnityEngine;

namespace Hakaton.Expeditions.Cards
{
    /// <summary>
    /// A tar puddle left by «Лужа смолы» (prefab <c>Assets/Game/Prefabs/Cards/TarPuddle/Tar puddle.prefab</c>), alive
    /// until the end of the outing. Unlit tar slows every fighter standing on it (player, creatures, allies through
    /// <see cref="IMoveSpeedScalable"/>). Fire or Lightning (<see cref="IIgnitable"/>) lights the whole puddle: it burns
    /// for the card's time, hurting everyone in the fire by the time spent there (<see cref="TarFireExposure"/>),
    /// without slowing, and sets alight what touches its fire (<see cref="SpreadFire"/>: another puddle, the branch
    /// bridge, a powder barrel), then burns out and disappears. Rain (<see cref="IWashable"/>) removes it whole, lit or not.
    /// The rules live in <see cref="TarPuddleState"/>; numbers come from the card asset through <see cref="Setup"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TarPuddleZone : CardZoneBehaviour, IIgnitable, IWashable
    {
        [Header("Tar")]
        [Tooltip("The fire reaches this high above the tar: a fighter whose feet are lower burns.")]
        [Min(.1f)] public float fireHeight = 1.1f;
        [Tooltip("A fire or lightning hit this far past the edge still lights the tar, m.")]
        [Min(0)] public float igniteMargin = .4f;
        [Tooltip("The slow is renewed every frame for this long, so it ends this soon after stepping off, s.")]
        [Min(.02f)] public float slowRefreshSeconds = .15f;

        [Tooltip("Burning tar sets alight what touches its fire (another puddle, the branch bridge, a powder barrel, gas) within this reach, m.")]
        [Min(0)] public float spreadReach = .3f;
        [Tooltip("How often burning tar looks for things to set alight, s (0: never).")]
        [Min(0)] public float spreadInterval = .25f;

        [Header("Tarred creatures")]
        [Tooltip("A creature without its own fire vulnerability that is set alight while in this tar (on it unlit, or in its fire) burns like a fire-vulnerable one until that burn ends, by these rules (the shared Fire vulnerability asset): multipliers, flames placed as the creature sets them, setting things alight by touch. Empty: tar does not make anyone vulnerable.")]
        public FireVulnerabilitySettings tarredFire;

        [Header("Look")]
        [Tooltip("The crooked tar blob: a unit-radius mesh scaled to the puddle.")]
        public Transform blob;
        public Renderer blobRenderer;
        [Min(.01f)] public float blobThickness = .16f;
        [Tooltip("Lay the tar over the ground under it as a thin skin that follows its bumps (only where the ground stays within the puddle's layer, so it pools on a hump's top), instead of the one flat blob that floated over a hump and read as a black mound.")]
        public bool hugGround = true;
        [Tooltip("How high the tar's skin lies over the ground in its middle, m (its edge sinks into the ground).")]
        [Min(.005f)] public float skin = .045f;
        [Tooltip("Slow bubbles in unlit tar (Retro Arsenal), stopped by the fire.")]
        public ParticleSystem bubbles;
        [Tooltip("Retro Arsenal fire field, started when the tar catches fire.")]
        public ParticleSystem fire;
        [Min(0)] public float fireRatePerSquareMetre = 6;
        public Light fireLight;
        [Min(0)] public float fireLightIntensity = 3;
        public Color tarColour = new Color(.06f, .035f, .05f), charColour = new Color(.12f, .08f, .06f);
        [ColorUsage(false, true)] public Color emberColour = new Color(1.6f, .45f, .08f);
        [Min(0)] public float spreadSeconds = .5f, fadeSeconds = 1.2f;
        [Tooltip("Slow breathing of the viscous blob (fraction of its size).")]
        [Min(0)] public float wobble = .04f;
        [Min(0)] public float wobbleFrequency = .45f;

        [Header("Feedback")]
        [Tooltip("Dark splash where the tar lands.")]
        public VfxBurst landSplash;
        public VfxBurst igniteBurst, washPuff, burnOutPuff;
        public SfxCue igniteSound, crackleLoop, washSound, burnOutSound;

        static readonly List<ICombatant> Fighters = new List<ICombatant>();
        static readonly List<ICardZone> Nearby = new List<ICardZone>();
        static readonly Dictionary<ExpeditionWorld, TarFireExposure> Exposures = new Dictionary<ExpeditionWorld, TarFireExposure>();
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), EmissionId = Shader.PropertyToID("_EmissionColor");

        TarPuddleState state = new TarPuddleState(30);
        float speedMultiplier = .5f, damagePerSecond = 1;
        float born, endedAt = -1, phase, layerHeight, layerDepth, nextSpread;
        bool registeredGone;
        MaterialPropertyBlock block;
        Mesh groundSkin;
        const int SkinSpokes = 32, SkinRings = 6;
        static readonly RaycastHit[] GroundHits = new RaycastHit[16];

        public override CardZoneKind Kind => CardZoneKind.TarPuddle;
        public TarPhase Phase => state.Phase;
        public bool Burning => state.Burns;
        public float BurnRemaining => state.BurnRemaining;
        public float SpeedMultiplier => speedMultiplier;
        public float DamagePerSecond => damagePerSecond;

        /// <summary>The fire bookkeeping of an outing, shared by all its puddles (overlaps never stack).</summary>
        public static TarFireExposure ExposureFor(ExpeditionWorld world)
        {
            if (!world) return null;
            if (!Exposures.TryGetValue(world, out var exposure))
            {
                Exposures[world] = exposure = new TarFireExposure();
                world.OutingCleared += exposure.Clear;
            }
            return exposure;
        }

        /// <summary>Numbers from the card asset, right after spawning.</summary>
        public void Setup(float puddleRadius, float slowMultiplier, float burnSeconds, float burnDamagePerSecond)
        {
            radius = Mathf.Max(.05f, puddleRadius);
            speedMultiplier = Mathf.Max(0, slowMultiplier);
            damagePerSecond = Mathf.Max(0, burnDamagePerSecond);
            state = new TarPuddleState(burnSeconds);
            // On a slope the vertical zone must still cover the whole tilted puddle.
            float tilt = Mathf.Min(Vector3.Angle(Vector3.up, transform.up), 60) * Mathf.Deg2Rad;
            float rise = radius * Mathf.Tan(tilt);
            height = layerHeight + rise;
            depth = layerDepth + rise;
            if (bubbles)
            {
                var shape = bubbles.shape;
                shape.radius = radius * .75f;
            }
            if (World) World.Spawn(landSplash, transform.position + Vector3.up * .05f, Quaternion.identity, tarColour, Mathf.Max(.6f, radius * .6f));
            if (hugGround) LayOnGround();
            Animate();
        }

        void Awake()
        {
            block = new MaterialPropertyBlock();
            phase = Random.value * 10;
            layerHeight = height;
            layerDepth = depth;
            if (fire) fire.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (fireLight) fireLight.enabled = false;
        }

        public override void OnSpawned(ExpeditionWorld world)
        {
            base.OnSpawned(world);
            born = Time.time;
        }

        void OnDestroy()
        {
            if (groundSkin) Destroy(groundSkin);
        }

        /// <summary>
        /// Builds the tar as a skin over the ground (<see cref="hugGround"/>): spokes from the middle run out over the
        /// ground until the puddle's edge, or until the ground falls or rises out of its layer (a hump's flank, a
        /// stone); the edge wobbles a little so the pool is not a perfect circle.
        /// </summary>
        void LayOnGround()
        {
            if (!blob) return;
            var filter = blob.GetComponent<MeshFilter>();
            if (!filter) return;
            blob.localPosition = Vector3.zero;
            blob.localRotation = Quaternion.identity;
            blob.localScale = Vector3.one;
            var up = transform.up;
            float above = height + .6f, reach = height + depth + 1.2f;
            bool Ground(Vector3 at, out Vector3 point)
            {
                point = at;
                int count = Physics.RaycastNonAlloc(at + up * above, -up, GroundHits, reach, ~((1 << 2) | (1 << 4)), QueryTriggerInteraction.Ignore);
                // the surface nearest the puddle's own level (not a branch or a stone above it)
                float best = float.PositiveInfinity;
                for (int i = 0; i < count; i++)
                {
                    var hit = GroundHits[i];
                    float off = Mathf.Abs(Vector3.Dot(hit.point - transform.position, up));
                    if (off >= best || !CardGround.IsGround(hit.collider, hit.normal, 75)) continue;
                    best = off;
                    point = hit.point;
                }
                if (float.IsPositiveInfinity(best)) return false;
                float y = Vector3.Dot(point - transform.position, up);
                return y >= -depth && y <= height;
            }
            // How far each spoke may run.
            var stops = new float[SkinSpokes];
            bool found = false;
            float step = Mathf.Max(.08f, radius / 24);
            for (int s = 0; s < SkinSpokes; s++)
            {
                float a = s * Mathf.PI * 2 / SkinSpokes;
                float edge = radius * (.86f + .14f * Mathf.PerlinNoise(phase * 7 + Mathf.Cos(a) * 1.3f, phase * 3 + Mathf.Sin(a) * 1.3f));
                var dir = transform.TransformDirection(new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)));
                float r = 0;
                while (r + step <= edge && Ground(transform.position + dir * (r + step), out _)) r += step;
                if (r > 0) found = true;
                stops[s] = Mathf.Max(r, radius * .2f);
            }
            // No ground found round it (nothing to lie on): the old blob stays.
            if (!found) return;
            // Smooth the stops so one stone does not cut a notch.
            var smooth = new float[SkinSpokes];
            for (int s = 0; s < SkinSpokes; s++)
                smooth[s] = Mathf.Min(stops[s], (stops[(s + SkinSpokes - 1) % SkinSpokes] + 2 * stops[s] + stops[(s + 1) % SkinSpokes]) * .25f + step);
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            Vector3 Lay(Vector3 dirLocal, float r, float t)
            {
                var at = transform.TransformPoint(dirLocal * r);
                if (!Ground(at, out var g)) g = at - up * Vector3.Dot(at - transform.position, up);
                // a low dome of tar: its skin in the middle, sunk a little into the ground at the edge
                float lift = Mathf.Lerp(skin, -.015f, t * t);
                return blob.InverseTransformPoint(g + up * lift);
            }
            verts.Add(Lay(Vector3.zero, 0, 0));
            uvs.Add(new Vector2(.5f, .5f));
            for (int s = 0; s < SkinSpokes; s++)
            {
                float a = s * Mathf.PI * 2 / SkinSpokes;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                for (int k = 1; k <= SkinRings; k++)
                {
                    float t = (float)k / SkinRings, r = smooth[s] * t;
                    verts.Add(Lay(d, r, t));
                    uvs.Add(new Vector2(.5f + d.x * r / (2 * radius), .5f + d.z * r / (2 * radius)));
                }
            }
            int At(int s, int k) => k == 0 ? 0 : 1 + (s % SkinSpokes) * SkinRings + (k - 1);
            for (int s = 0; s < SkinSpokes; s++)
            {
                int n = s + 1;
                // clockwise seen from above (Unity's front face)
                tris.Add(0); tris.Add(At(n, 1)); tris.Add(At(s, 1));
                for (int k = 1; k < SkinRings; k++)
                {
                    tris.Add(At(s, k)); tris.Add(At(n, k)); tris.Add(At(n, k + 1));
                    tris.Add(At(s, k)); tris.Add(At(n, k + 1)); tris.Add(At(s, k + 1));
                }
            }
            if (!groundSkin) groundSkin = new Mesh { name = "Tar on the ground" };
            groundSkin.Clear();
            groundSkin.SetVertices(verts);
            groundSkin.SetUVs(0, uvs);
            groundSkin.SetTriangles(tris, 0);
            groundSkin.RecalculateNormals();
            groundSkin.RecalculateBounds();
            filter.sharedMesh = groundSkin;
            // It slows only as far as it is seen to reach.
            radius = Mathf.Min(radius, Mathf.Max(smooth));
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (World && World.sfx) World.sfx.StopLoop(this);
        }

        void Update()
        {
            if (!World) return;
            if (state.Gone)
            {
                FadeAway();
                return;
            }
            if (state.Slows) SlowEveryoneOnIt();
            else if (state.Burns)
            {
                BurnEveryoneInIt(Time.deltaTime);
                SpreadFire();
                if (state.Advance(Time.deltaTime)) End(burnOutPuff, burnOutSound);
            }
            Animate();
        }

        // ---------- rules ----------

        bool Inside(Vector3 feet, float top)
        {
            Vector3 o = transform.position;
            float dx = feet.x - o.x, dz = feet.z - o.z;
            return dx * dx + dz * dz <= radius * radius && feet.y >= o.y - depth && feet.y <= o.y + top;
        }

        /// <summary>Standing on unlit tar (feet within the puddle's thin layer; a jump leaves it).</summary>
        public bool OnTar(Vector3 feet) => Inside(feet, height);

        /// <summary>Standing in the fire.</summary>
        public bool InFire(Vector3 feet) => Inside(feet, fireHeight + height - layerHeight);

        /// <summary>
        /// In this tar: on it while unlit, in its fire while burning (the tar lit under a creature still holds it).
        /// Burnt-out or washed tar holds nobody.
        /// </summary>
        public bool Holds(Vector3 feet) => state.Slows ? OnTar(feet) : state.Burns && InFire(feet);

        void SlowEveryoneOnIt()
        {
            Fighters.Clear();
            World.Combatants(Fighters);
            foreach (var fighter in Fighters)
            {
                if (!OnTar(fighter.Position)) continue;
                if (ReferenceEquals(fighter, World.Player))
                {
                    if (World.motor) World.motor.ApplyModifier(MotorModifier.MoveSpeed, speedMultiplier, slowRefreshSeconds);
                }
                else if (fighter is WorldCreature creature) creature.ApplyMoveSpeedScale(speedMultiplier, slowRefreshSeconds);
                else
                {
                    var scalable = fighter as IMoveSpeedScalable ?? (fighter.Root ? fighter.Root.GetComponentInParent<IMoveSpeedScalable>() : null);
                    scalable?.ApplyMoveSpeedScale(speedMultiplier, slowRefreshSeconds);
                }
            }
        }

        void BurnEveryoneInIt(float dt)
        {
            var exposure = ExposureFor(World);
            Fighters.Clear();
            World.Combatants(Fighters);
            foreach (var fighter in Fighters)
            {
                if (!InFire(fighter.Position)) continue;
                int due = exposure.Expose(fighter, Time.frameCount, dt * damagePerSecond);
                if (due > 0) fighter.TakeDamage(new DamageInfo(due, Vector3.zero, fighter.Centre, transform.position, DamageKind.Fire));
            }
        }

        /// <summary>
        /// The fire of burning tar lights what touches it, through the shared ignition of card zones
        /// (<see cref="CardZoneRegistry.Ignite"/>): the fire is the puddle's disc up to <see cref="fireHeight"/>.
        /// </summary>
        void SpreadFire()
        {
            if (spreadInterval <= 0 || Time.time < nextSpread) return;
            nextSpread = Time.time + spreadInterval;
            Vector3 o = transform.position;
            World.Zones.Ignite(o, o + Vector3.up * fireHeight, radius, spreadReach, IgnitionSource.Fire, this);
        }

        /// <summary>Under a rain that is still falling (any new fire there goes out at once).</summary>
        public bool UnderRain()
        {
            Nearby.Clear();
            World.Zones.Overlapping(Bounds, Nearby, CardZoneKind.Rain);
            foreach (var zone in Nearby)
                if (zone is RainCloudZone rain && rain.Raining && rain.Reaches(this)) return true;
            return false;
        }

        // ---------- reactions ----------

        public bool Ignite(IgnitionSource source, Vector3 point)
        {
            if (!World || !state.Slows) return false;
            Vector3 o = transform.position;
            float dx = point.x - o.x, dz = point.z - o.z, reach = radius + igniteMargin;
            if (dx * dx + dz * dz > reach * reach || Mathf.Abs(point.y - o.y) > fireHeight + 1) return false;
            // Rain puts any new fire out at once; its next tick washes the tar away.
            if (UnderRain()) return false;
            if (!state.Ignite()) return false;
            StartFire();
            return true;
        }

        /// <summary>
        /// Wind (Сквозняк) blows the fire out: the puddle stays as unlit tar (slows again) and can be lit again. True
        /// when it was burning.
        /// </summary>
        public bool Extinguish()
        {
            if (!World || !state.Extinguish()) return false;
            if (fire) fire.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (fireLight) fireLight.enabled = false;
            if (bubbles) bubbles.Play(true);
            if (World.sfx) World.sfx.StopLoop(this);
            World.Spawn(burnOutPuff, transform.position + Vector3.up * .2f, Quaternion.identity, Color.white, Mathf.Max(.7f, radius * .55f));
            return true;
        }

        public bool Wash(ICardZone rain)
        {
            if (!World || !state.Wash()) return false;
            End(washPuff, washSound);
            return true;
        }

        // ---------- presentation ----------

        void StartFire()
        {
            if (fire)
            {
                var shape = fire.shape;
                shape.radius = radius * .85f;
                var emission = fire.emission;
                emission.rateOverTime = fireRatePerSquareMetre * Mathf.PI * radius * radius;
                fire.Play(true);
            }
            if (bubbles) bubbles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (fireLight) fireLight.enabled = true;
            World.Spawn(igniteBurst, transform.position + Vector3.up * .15f, Quaternion.identity, new Color(1f, .55f, .2f), Mathf.Max(.7f, radius * .5f));
            World.Play(igniteSound, transform.position);
            if (World.sfx && crackleLoop) World.sfx.Loop(this, crackleLoop, transform.position);
        }

        void End(VfxBurst puff, SfxCue sound)
        {
            endedAt = Time.time;
            if (!registeredGone) { registeredGone = true; World.Zones.Remove(this); }
            if (fire) fire.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (bubbles) bubbles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (World.sfx) World.sfx.StopLoop(this);
            World.Spawn(puff, transform.position + Vector3.up * .2f, Quaternion.identity, Color.white, Mathf.Max(.7f, radius * .55f));
            World.Play(sound, transform.position);
        }

        void FadeAway()
        {
            float k = fadeSeconds > 0 ? Mathf.Clamp01((Time.time - endedAt) / fadeSeconds) : 1;
            if (blob)
            {
                float burnt = state.Phase == TarPhase.BurntOut ? 1 : 0;
                float xz = (groundSkin ? 1 : radius) * Mathf.Lerp(1, .82f, burnt) * (1 - Ease.InCubic(k) * .9f);
                blob.localScale = new Vector3(xz, (groundSkin ? 1 : blobThickness) * Mathf.Lerp(1, .5f, burnt) * (1 - k), xz);
            }
            if (fireLight) fireLight.intensity = fireLightIntensity * (1 - k);
            Tint(state.Phase == TarPhase.BurntOut ? charColour : tarColour, Color.black);
            if (k >= 1 && (!fire || !fire.IsAlive(true))) Destroy(gameObject);
        }

        void Animate()
        {
            if (!blob) return;
            float age = Time.time - born;
            float spread = spreadSeconds > 0 ? Ease.OutCubic(age / spreadSeconds) : 1;
            float w = Mathf.Sin((Time.time + phase) * wobbleFrequency * Mathf.PI * 2) * wobble;
            float w2 = Mathf.Sin((Time.time * 1.7f + phase * 3) * wobbleFrequency * Mathf.PI * 2) * wobble * .5f;
            float burnt = state.BurnProgress;
            if (groundSkin)
            {
                // The skin already follows the ground: it spreads out and breathes only a little, so it stays on it.
                float f = Mathf.Lerp(.25f, 1, spread) * Mathf.Lerp(1, .94f, burnt);
                blob.localScale = new Vector3(f * (1 + w * .2f), Mathf.Lerp(1, .6f, burnt) * (1 - w * .5f), f * (1 + w2 * .2f));
            }
            else
            {
                float xz = radius * Mathf.Lerp(.25f, 1, spread) * Mathf.Lerp(1, .82f, burnt);
                float y = blobThickness * Mathf.Lerp(1, .5f, burnt) * (1 - w * 1.5f);
                blob.localScale = new Vector3(xz * (1 + w), y, xz * (1 + w2));
            }
            if (state.Burns)
            {
                float flicker = .75f + .25f * Mathf.PerlinNoise(Time.time * 6, phase);
                Tint(Color.Lerp(tarColour, charColour, burnt), emberColour * flicker * Mathf.Lerp(1, .35f, burnt));
                if (fireLight) fireLight.intensity = fireLightIntensity * flicker * Mathf.Lerp(1, .6f, burnt);
            }
            else Tint(tarColour, Color.black);
        }

        void Tint(Color baseColour, Color emission)
        {
            if (!blobRenderer) return;
            // Survives a script reload in Play (Awake does not run again).
            if (block == null) block = new MaterialPropertyBlock();
            blobRenderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, baseColour);
            block.SetColor(EmissionId, emission);
            blobRenderer.SetPropertyBlock(block);
        }

        protected override void OnDrawGizmosSelected()
        {
            base.OnDrawGizmosSelected();
            Gizmos.color = new Color(1f, .5f, .1f, .5f);
            Gizmos.DrawWireSphere(transform.position, radius);
        }
    }
}
