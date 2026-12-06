using System.Collections;
using Hakaton.Feel;
using UnityEngine;
using UnityEngine.AI;
using Hakaton.Character;

namespace Hakaton.Expeditions
{
    /// <summary>
    /// A chest that bites. It sits on a <see cref="TreasureChest"/> (same prefab, same tier, same marker) and looks like
    /// one; only close up (<see cref="tellDistance"/>) the box gives a small shiver now and then (the lid stays shut) and it breathes.
    /// E without ice: a warning like every creature attack (red «!!», the lid gapes, the body jerks, a growl), the bite
    /// (half hearts and a shove). Awake it hunts: hops after the player along the walkable ground (navmesh paths round
    /// obstacles), faster than a walk and slower than a sprint, pounces and bites again every
    /// <see cref="HuntBiteEvery"/> seconds, smells him within <see cref="ScentRange"/> even behind a wall and keeps the trail for a few seconds when it loses him. It gives up when the
    /// player outruns it (<see cref="GiveUpDistance"/>) or leaves its hunting ground (<see cref="HuntLeash"/> around
    /// where it appeared), hops home and plays chest again — on guard: then it springs at a player who comes close,
    /// E or not. Hits never scare it off. Killed by cards it pours out more than a plain chest of its tier; frozen by
    /// Ice it can be opened with E for the plain payout. It stands on uneven ground by itself.
    /// Its state can be taken and given back (<see cref="Capture"/> / <see cref="Restore"/>) for a world that unloads.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TreasureChest))]
    public sealed class ChestMimic : MonoBehaviour, ICardCreature, IChestOccupant, IDistractable, IMoveSpeedScalable
    {
        /// <summary>What survives an unload: shut and unsuspecting, shut and on guard, killed, opened while frozen.</summary>
        public enum State { Closed, Alert, Dead, Opened }

        /// <summary>A saved mimic: its state, where it stands and where it appeared (the centre of its circle).</summary>
        [System.Serializable]
        public struct Snapshot
        {
            public State state;
            public Vector3 position;
            public Quaternion rotation;
            public Vector3 home;
        }

        enum Mode { Disguised, Warning, Biting, Hunting, Returning, Dazed, Dead, Opened }

        // Hunting numbers are constants on purpose: a changed serialized default does not reach prefabs already loaded.
        /// <summary>Chase speed, m/s. The player walks at 4 and sprints at 6.5: walking away does not save him.</summary>
        public const float HuntSpeed = 5.1f;
        /// <summary>Hops a second while hunting.</summary>
        public const float HuntHops = 3.3f;
        /// <summary>Hops home at this speed, m/s.</summary>
        public const float ReturnSpeed = 3f;
        /// <summary>Within this distance (feet to feet) it gapes for the next bite, m.</summary>
        public const float AttackRange = 2.1f;
        /// <summary>The warning before a bite while hunting (the first one, from the disguise, is <see cref="warnSeconds"/>).</summary>
        public const float HuntWarnSeconds = .42f;
        /// <summary>From one bite to the next while hunting at least, s.</summary>
        public const float HuntBiteEvery = 1.35f;
        /// <summary>How far it pounces at the player while hunting, m.</summary>
        public const float Pounce = 1.3f;
        /// <summary>The player farther than this from it: it gives up, m.</summary>
        public const float GiveUpDistance = 15f;
        /// <summary>Never farther from where it appeared, m (the chase and the wind included).</summary>
        public const float HuntLeash = 20f;
        /// <summary>Out of sight this long: it gives up, s.</summary>
        public const float LoseTrailSeconds = 3.5f;
        /// <summary>On guard and shut, it springs at a player who comes this close (feet to feet), m.</summary>
        public const float AmbushRange = 2.3f;
        /// <summary>Within this distance it finds the player without seeing him (behind a wall, round a tree), m.</summary>
        public const float ScentRange = 8f;
        /// <summary>Hopping home, it turns back for a player seen this close, m.</summary>
        public const float ReaggroRange = 7f;

        /// <summary>
        /// How dangerous a mimic of a chest tier is. The richest (rank 5) hunts with the constants above; every tier below
        /// is slower, bites less often, gives up sooner and smells less far; the beggar's (rank 1) does not hunt at all:
        /// it snaps once at whoever opens it and runs off to hide (<see cref="coward"/>). Health and bite damage per tier
        /// live in the mimic prefabs (rank 1 has one health point: any hit kills it).
        /// </summary>
        public readonly struct Strength
        {
            public readonly float speed, biteEvery, warn, pounce, giveUp, scent, ambush, reaggro;
            /// <summary>Never hunts: after its one bite, or when woken, it runs away from the player and hides.</summary>
            public readonly bool coward;
            public Strength(float speed, float biteEvery, float warn, float pounce, float giveUp, float scent, float ambush, float reaggro, bool coward = false)
            {
                this.speed = speed; this.biteEvery = biteEvery; this.warn = warn; this.pounce = pounce; this.giveUp = giveUp;
                this.scent = scent; this.ambush = ambush; this.reaggro = reaggro; this.coward = coward;
            }
        }

        /// <summary>The strength of a mimic of the given chest rank (1 beggar … 5 legendary).</summary>
        public static Strength StrengthOf(int rank)
        {
            switch (rank)
            {
                case 1: return new Strength(CowardSpeed, 99, .6f, 0, 0, 0, 0, 0, coward: true);
                case 2: return new Strength(3.8f, 2.6f, .66f, .7f, 9, 3.5f, 0, 4);
                case 3: return new Strength(4.3f, 2.1f, .58f, .9f, 11, 5, 1.7f, 5);
                case 4: return new Strength(4.7f, 1.7f, .5f, 1.1f, 13, 6.5f, 2f, 6);
                default: return new Strength(HuntSpeed, HuntBiteEvery, HuntWarnSeconds, Pounce, GiveUpDistance, ScentRange, AmbushRange, ReaggroRange);
            }
        }

        /// <summary>A coward runs off to hide at this speed, m/s.</summary>
        public const float CowardSpeed = 4.6f;
        /// <summary>A coward that has hidden runs again when the player comes this close, m.</summary>
        public const float CowardSpookRange = 3.5f;
        /// <summary>A coward hides at most this far from where it appeared, m.</summary>
        public const float CowardHideRadius = 9f;

        /// <summary>This mimic's strength, by its chest's tier.</summary>
        public Strength Power => StrengthOf(chest && chest.tier ? chest.tier.rank : 5);

        [Header("Parts")]
        public TreasureChest chest;
        [Tooltip("Hangs out of the mouth when it gapes and when it dies; pivot at the back of the tongue.")]
        public Transform tongue;
        [Tooltip("Red «!!» before the bite and health pips after a hit (the creatures' Overhead).")]
        public CreatureOverhead overhead;
        [Tooltip("Turn ice-blue while frozen.")]
        public Renderer[] tinted = new Renderer[0];
        [Tooltip("Body height for the aim point (Centre) and the overhead, m.")]
        [Min(.1f)] public float height = .5f;

        [Header("Tells (only close up)")]
        [Min(0)] public float tellDistance = 6;
        [Tooltip("Seconds between shivers: from and to. On guard a little more often. Rare on purpose: it is a trap.")]
        public Vector2 twitchEvery = new Vector2(7f, 15f);
        [Tooltip("How far the box sways in a shiver, degrees. The lid never opens.")]
        [Min(0)] public float twitchAngle = 1.5f;
        [Min(.05f)] public float twitchSeconds = .35f;
        [Tooltip("Quiet breathing loop heard within the tell distance.")]
        public SfxCue breath;
        [Range(0, 1)] public float breathVolume = .7f;

        [Header("Given away (Gilding card)")]
        [Tooltip("Gilded, it gives itself away: the lid chatters open a crack this many degrees (a white «!»), then it hops off without biting.")]
        [Range(0, 60)] public float revealGape = 22;
        [Min(.1f)] public float revealSeconds = .7f;

        [Header("Bite")]
        [Tooltip("The warning before the bite, seconds (the player can step back).")]
        [Min(.1f)] public float warnSeconds = .6f;
        [Tooltip("How wide the mouth gapes in the warning, degrees.")]
        [Range(20, 110)] public float gapeAngle = 75;
        [Tooltip("Damage of the bite in ½ hearts.")]
        [Min(1)] public int biteHalfHearts = 2;
        [Tooltip("The bite lands when the player's body is this close to the mouth, m.")]
        [Min(.5f)] public float biteReach = 2.6f;
        [Min(0)] public float biteKnockback = 6;
        [Tooltip("How far it lunges at the player, m.")]
        [Min(0)] public float lunge = .6f;
        public SfxCue warnCue, biteCue;
        public VfxBurst biteBurst;
        [Min(.01f)] public float biteBurstScale = .5f;

        [Header("Hopping (speeds and ranges: the Hunt* constants)")]
        [Min(0)] public float hopHeight = .3f;
        public SfxCue hopCue, rattleCue;

        [Header("Body")]
        [Min(1)] public int maxHealth = 8;
        public SfxCue hurtCue, deathCue;
        public VfxBurst deathBurst;
        [Min(.01f)] public float deathBurstScale = .8f;
        [Tooltip("Killed: the tier's coins times this.")]
        [Min(1)] public float killCoinMultiplier = 1.8f;
        [Tooltip("Killed: the tier's bonus finds are rolled this many times.")]
        [Min(1)] public int killBonusRolls = 2;

        [Header("Frozen")]
        [ColorUsage(false, true)] public Color frozenTint = new Color(.75f, 1.25f, 1.9f);
        public VfxBurst freezeBurst;
        [Min(.01f)] public float freezeBurstScale = .6f;

        public int Health { get; private set; }
        public bool Frozen => Time.time < frozenUntil && mode != Mode.Dead && mode != Mode.Opened;
        public State Current => mode == Mode.Dead ? State.Dead : mode == Mode.Opened ? State.Opened : alert ? State.Alert : State.Closed;
        /// <summary>Where it appeared: the centre of its circle.</summary>
        public Vector3 Home => home;
        /// <summary>Bites landed on the player (tests, debug).</summary>
        public int Bites { get; private set; }
        public bool Busy => mode == Mode.Warning || mode == Mode.Biting || mode == Mode.Hunting || mode == Mode.Returning || mode == Mode.Dazed;
        /// <summary>Awake and after the player (tests, debug).</summary>
        public bool Hunting => mode == Mode.Hunting || mode == Mode.Warning || mode == Mode.Biting;
        /// <summary>Giving up and hopping home to play chest again (tests, debug).</summary>
        public bool Returning => mode == Mode.Returning && !hiding;
        /// <summary>A coward running off to hide (tests, debug).</summary>
        public bool Hiding => mode == Mode.Returning && hiding;

        // ---------------- like every beast ----------------

        /// <summary>Who it bites: the player unless a decoy (the scarecrow) drew it (<see cref="SetTarget"/>).</summary>
        public ICombatant Target => Combat.IsAlive(target) ? target : World ? World.Player : null;
        /// <summary>Sets who it goes for (null: the player again), as <see cref="WorldCreature.SetTarget"/>.</summary>
        public void SetTarget(ICombatant fighter) => target = ReferenceEquals(fighter, this) ? null : fighter;
        bool TargetIsPlayer => World && ReferenceEquals(Target, World.Player);

        /// <summary>
        /// A noise (the Lure card) like <see cref="WorldCreature.Investigate"/>: an awake mimic forgets the player and
        /// hops over to it, jaws clacking, until it stops or a hit wakes it up. Shut and playing chest it stays a chest.
        /// </summary>
        public bool Investigate(Vector3 point, float seconds)
        {
            if (!Alive || Frozen || seconds <= 0 || Power.coward) return false;
            if (mode != Mode.Hunting && mode != Mode.Returning) return false;
            lurePoint = point;
            lureUntil = Time.time + seconds;
            if (mode == Mode.Returning) StartHunt();
            return true;
        }
        public bool Lured => Alive && Time.time < lureUntil;

        /// <summary>Tar, the sticky hour: its hops (chase, bites, running off) slow down for a while.</summary>
        public void ApplyMoveSpeedScale(float scale, float seconds) => speedScale.Apply(Mathf.Max(.05f, scale), seconds, Time.time);
        /// <summary>Speed now: 1 normally, less in tar or the sticky hour.</summary>
        public float SpeedScale => speedScale.Current(Time.time, 1);

        /// <summary>Alight (a fire hit, a powder keg): flickers fiery for a while.</summary>
        public bool Burning => Alive && !Frozen && Time.time < burnUntil;

        /// <summary>
        /// Knocked off its feet (a heavy strike, a blast, rocks): any bite is cut short, it lies stunned under circling
        /// stars, then comes for the player. Shut and playing chest it wakes the same way.
        /// </summary>
        public void Stagger(float seconds)
        {
            var world = World;
            if (!Alive || Frozen || seconds <= 0 || !world || !world.Running) return;
            stunnedUntil = Mathf.Max(stunnedUntil, Time.time + seconds);
            // Already flying from a shove: it lands stunned (Shoved holds it until stunnedUntil).
            bool shoved = mode == Mode.Dazed && recoverAt == float.MaxValue;
            if (!shoved)
            {
                StopAllCoroutines();
                EndShiver();
                hopping = false;
                SetLid(0, true);
                transform.rotation = Quaternion.Euler(0, transform.eulerAngles.y, 0);
                mode = Mode.Dazed;
                recoverAt = stunnedUntil;
            }
            alert = true;
            SetTongue(0);
            if (overhead) overhead.SetAlert(0);
            if (world.sfx) world.sfx.StopLoop(this);
            if (!stunStars) stunStars = world.Spawn(world.vfx ? world.vfx.stunned : null, transform.position, Quaternion.identity, Color.white, .9f);
            if (stunStars)
            {
                stunStars.Follow(transform, Vector3.up * (height + .35f));
                stunStars.HoldFor(seconds);
            }
        }

        /// <summary>
        /// A shove (a hit, a blast, a pull): awake, it is thrown along the impulse — farther the harder the hit, farther
        /// still under Lightness — and lands to come back for the player. Shut it lies as a chest and physics pushes it.
        /// </summary>
        public void Knock(Vector3 impulse)
        {
            var world = World;
            if (!Alive || Frozen || !world || !world.Running || mode == Mode.Disguised) return;
            Vector3 flat = Flat(impulse);
            float lightness = chest && chest.Body ? BodyModifierStatus.ImpulseScaleOf(chest.Body) : 1;
            float distance = Mathf.Clamp(flat.magnitude * .16f * lightness / Mathf.Max(.3f, shownScale), 0, 3.5f);
            if (distance < .35f) return;
            bool interrupts = distance >= .8f;
            if (!interrupts && (mode == Mode.Warning || mode == Mode.Biting)) return;
            StopAllCoroutines();
            hopping = false;
            SetTongue(0);
            if (overhead) overhead.SetAlert(0);
            mode = Mode.Dazed;
            recoverAt = float.MaxValue;
            StartCoroutine(Shoved(flat.normalized * distance, Mathf.Max(.1f, impulse.y)));
        }

        IEnumerator Shoved(Vector3 offset, float lift)
        {
            Vector3 start = transform.position;
            Vector3 end = Ground(KeptOut(Leashed(Clear(start, start + offset))));
            if (Mathf.Abs(end.y - start.y) > 1.2f) end = start;
            float seconds = Mathf.Clamp(offset.magnitude / 8, .18f, .4f), arc = Mathf.Clamp(lift * .08f, .1f, .6f);
            Quaternion from = transform.rotation;
            Vector3 axis = Vector3.Cross(Vector3.up, offset.normalized);
            float time = 0;
            while (time < seconds)
            {
                time += Time.deltaTime;
                float k = Mathf.Clamp01(time / seconds);
                transform.position = Vector3.Lerp(start, end, 1 - (1 - k) * (1 - k)) + Vector3.up * Mathf.Sin(k * Mathf.PI) * arc;
                transform.rotation = Quaternion.AngleAxis(Mathf.Sin(k * Mathf.PI) * 25, axis) * from;
                lidAngle = Mathf.Sin(k * Mathf.PI) * 30;
                ApplyLid();
                yield return null;
            }
            transform.rotation = from;
            SnapToGround();
            var world = World;
            if (world) world.Play(hopCue, transform.position, .8f);
            SetLid(0, true);
            // Stunned stars (Stagger) may still hold it a moment longer.
            recoverAt = Mathf.Max(Time.time + .15f, stunnedUntil);
        }

        /// <summary>
        /// Thrown by a blast or a pull (Impulse, Attraction, a gas vent) like a beast: awake it flies along the impulse
        /// and lands stunned; shut and playing chest it tumbles over, wakes up and comes for the player (as in the wind).
        /// </summary>
        public bool Hurl(Vector3 impulse, float stunSeconds)
        {
            if (!Alive) return false;
            if (mode == Mode.Disguised && !Frozen)
                return Blow(impulse, Mathf.Clamp(Flat(impulse).magnitude * .16f, .6f, 3.5f));
            Knock(impulse);
            Stagger(stunSeconds);
            return true;
        }

        /// <summary>
        /// «Кривое зеркало»: shrinks to <paramref name="multiplier"/> of its size for a while, then grows back; its bite
        /// deals that share (never below ½ heart) and shoves throw it farther.
        /// </summary>
        public bool Shrink(float multiplier, float seconds)
        {
            if (!Alive || seconds <= 0) return false;
            shrinkScale = Mathf.Clamp(multiplier, .1f, 1);
            shrinkUntil = Hakaton.Expeditions.Cards.CrookedMirrorRules.Until(shrinkUntil, Time.time, seconds);
            return true;
        }
        /// <summary>Its size now as a share of the authored one (1 normally).</summary>
        public float SizeScale => shownScale;

        /// <summary>The bite's damage now: shrunk by the mirror it bites softer.</summary>
        int BiteDamage => WorldCreature.ScaledDamage(biteHalfHearts, shownScale);

        // Отвлечение (Вороньё): пока отвлечён, не кусает — от удара и открытия только убегает, начатый укус щёлкает впустую.
        float distractedUntil;
        public bool Distracted => Alive && Time.time < distractedUntil;
        public bool Distract(float seconds)
        {
            if (!Alive || seconds <= 0) return false;
            distractedUntil = Mathf.Max(distractedUntil, Time.time + seconds);
            return true;
        }
        public void EndDistraction() => distractedUntil = 0;

        // ICombatant
        public Faction Faction => Faction.Wild;
        public bool Alive => mode != Mode.Dead && mode != Mode.Opened;
        public Vector3 Position => transform.position;
        public Vector3 Centre => transform.position + transform.up * height * .5f;
        public Transform Root => transform;

        ExpeditionWorld World => chest ? chest.world : null;
        Transform Lid => chest && chest.lid ? chest.lid.Lid : null;

        Mode mode;
        bool alert, homed, posed;
        Vector3 home;
        Quaternion lidClosed, tongueRest;
        float lidAngle, lidTarget, lidSpeed = 300;
        float shiverUntil = -1, shiverStrength;
        Quaternion shiverBase;
        float nextTwitch, frozenUntil = -1, recoverAt, tilt;
        bool registered, startled;
        // The hunt: the hop under way, the trail, the path round obstacles.
        bool hopping, hiding;
        // Like any beast (cards act on it the same way): who it goes for, a lure, slowing, knock-down, fire, the mirror.
        ICombatant target;
        Vector3 lurePoint;
        float lureUntil, burnUntil, shrinkUntil, stunnedUntil, shrinkScale = 1, shownScale = 1;
        TimedModifier speedScale;
        Vector3 authoredScale = Vector3.one;
        VfxBurst stunStars;
        Vector3 hopFrom, hopTo, lastSeen, retreat;
        float hopTime, hopSeconds, unseenFor, nextBiteAt, nextPathAt, stuckSince, modeSince;
        float yaw;
        Vector3 progressFrom;
        NavMeshPath path;
        readonly Vector3[] corners = new Vector3[16];
        int cornerCount;
        Vector3 pathGoal;
        MaterialPropertyBlock block;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly RaycastHit[] Hits = new RaycastHit[12];

        void Reset() => chest = GetComponent<TreasureChest>();

        void Awake()
        {
            if (!chest) chest = GetComponent<TreasureChest>();
            authoredScale = transform.localScale;
            scaleRecorded = true;
            Health = maxHealth;
            Pose();
        }

        /// <summary>Records the closed lid and resting tongue once (the authored pose).</summary>
        void Pose()
        {
            if (posed) return;
            posed = true;
            if (Lid) lidClosed = Lid.localRotation;
            if (tongue) tongueRest = tongue.localRotation;
        }

        void Start()
        {
            if (!homed) { home = transform.position; homed = true; }
            SnapToGround();
            ScheduleTwitch();
            // The spawner sets the chest's world after instantiation (after OnEnable).
            Register(true);
        }

        void OnEnable() { Register(true); }

        void OnDisable()
        {
            Register(false);
            var world = World;
            if (world && world.sfx) world.sfx.StopLoop(this);
        }

        void Register(bool on)
        {
            var world = World;
            if (!world) return;
            if (on && !registered && Alive) { world.Wild.Add(this); registered = true; }
            else if (!on && registered) { world.Wild.Remove(this); registered = false; }
        }

        // ---------------- chest occupant ----------------

        public bool CanBeOpened => Alive && (Frozen || mode == Mode.Disguised);

        /// <summary>Lying still as a chest it is as physical as one; whenever it moves itself (a tell, the bite, the run,
        /// frozen, dead) its body is held.</summary>
        public bool HoldsBody => mode != Mode.Disguised || Frozen || shiverUntil >= 0 || startled;

        public bool InterceptOpen()
        {
            if (!Alive) return true;
            if (Frozen)
            {
                // Iced over: it cannot bite; the chest opens as a plain one and the mimic is spent.
                float thaw = frozenUntil - Time.time;
                bool encased = IceEncasement.IsEncased(this);
                End(Mode.Opened);
                // Opening cracks an ice shell off harmlessly; a plain freeze just wears off.
                if (encased) { IceEncasement.Break(this); Tint(false); }
                else StartCoroutine(ThawLater(thaw));
                return false;
            }
            if (mode != Mode.Disguised) return true;
            EndShiver();
            // Отвлечён воронами: не кусает, а просыпается и щёлкает по воронам, пока не отстанут.
            if (Distracted) StartHunt();
            else StartCoroutine(Bite(warnSeconds));
            return true;
        }

        IEnumerator ThawLater(float seconds)
        {
            yield return new WaitForSeconds(Mathf.Max(0, seconds));
            Tint(false);
        }

        /// <summary>
        /// Something gives it away (the Gilding card): it wakes, shows what it is — the lid chatters open a crack under a
        /// white «!» — and then hunts the player like after a hit (a far player it soon gives up on, and plays chest
        /// again, on guard). Hopping home, it turns back to hunt. False when it cannot react (frozen, dead, already busy).
        /// </summary>
        public bool Expose()
        {
            var world = World;
            if (!Alive || Frozen || !world || !world.Running) return false;
            if (mode == Mode.Returning) { StartHunt(); return true; }
            if (mode != Mode.Disguised) return false;
            EndShiver();
            alert = true;
            StartCoroutine(Reveal());
            return true;
        }

        IEnumerator Reveal()
        {
            var world = World;
            mode = Mode.Warning;
            if (world.sfx) world.sfx.StopLoop(this);
            if (overhead) overhead.SetAlert(1);
            world.Play(warnCue, Centre, .6f, 1.15f);
            float time = 0;
            while (time < revealSeconds)
            {
                time += Time.deltaTime;
                float k = Mathf.Clamp01(time / revealSeconds);
                lidAngle = Mathf.Abs(Mathf.Sin(time * 26)) * revealGape * (1 - k * .5f);
                ApplyLid();
                SetTongue(Mathf.Sin(k * Mathf.PI) * .25f);
                yield return null;
            }
            SetTongue(0);
            if (overhead) overhead.SetAlert(0);
            StartHunt();
        }

        /// <summary>
        /// A sudden light on it (the Merchant's nose card): one small shiver now, wherever the player is — the same rare,
        /// subtle sway as its tell close up, the lid shut. Only while shut and disguised; false otherwise.
        /// </summary>
        public bool Startle()
        {
            if (!Alive || Frozen || mode != Mode.Disguised || shiverUntil >= 0) return false;
            shiverBase = transform.rotation;
            shiverUntil = Time.time + twitchSeconds;
            shiverStrength = twitchAngle * Random.Range(.7f, 1.1f);
            startled = true;
            return true;
        }

        /// <summary>
        /// Blown away by the wind («Сквозняк»): it tumbles <paramref name="distance"/> along the wind (inside its circle,
        /// out of card barriers). Shut and unsuspecting, it is now on guard and runs off as after a hit; frozen, it slides
        /// in its ice and stays frozen. Landed, it hunts. False when it cannot be blown (dead, opened).
        /// </summary>
        public bool Blow(Vector3 direction, float distance)
        {
            var world = World;
            direction.y = 0;
            if (!Alive || !world || !world.Running || distance <= 0 || direction.sqrMagnitude < 1e-6f) return false;
            bool frozen = Frozen;
            StopAllCoroutines();
            EndShiver();
            SetTongue(0);
            hopping = false;
            if (overhead) overhead.SetAlert(0);
            if (!frozen)
            {
                alert = true;
                mode = Mode.Dazed;
                recoverAt = float.MaxValue; // the tumble itself ends the daze
                if (world.sfx) world.sfx.StopLoop(this);
            }
            StartCoroutine(Tumble(direction.normalized * distance, frozen));
            return true;
        }

        IEnumerator Tumble(Vector3 offset, bool frozen)
        {
            var world = World;
            Vector3 start = transform.position;
            Vector3 end = Ground(KeptOut(Leashed(start + offset)));
            float seconds = Mathf.Clamp(offset.magnitude / 7, .3f, .8f), height = Mathf.Max(hopHeight, .5f);
            Quaternion from = transform.rotation;
            Vector3 axis = Vector3.Cross(Vector3.up, offset.normalized);
            if (!frozen) world.Play(rattleCue, Centre, 1, Random.Range(1.05f, 1.2f));
            float time = 0;
            while (time < seconds)
            {
                time += Time.deltaTime;
                float k = Mathf.Clamp01(time / seconds);
                transform.position = Vector3.Lerp(start, end, 1 - (1 - k) * (1 - k)) + Vector3.up * Mathf.Sin(k * Mathf.PI) * height;
                // A tumble: one full roll over along the wind.
                transform.rotation = Quaternion.AngleAxis(k * 360, axis) * from;
                if (!frozen) { lidAngle = Mathf.Sin(k * Mathf.PI) * 25; ApplyLid(); }
                yield return null;
            }
            transform.rotation = from;
            SnapToGround();
            world.Play(hopCue, transform.position, .9f);
            if (frozen) yield break;
            SetLid(0, true);
            // Landed: furious, it comes for the player.
            StartHunt();
        }

        public void OnChestReset()
        {
            StopAllCoroutines();
            shiverUntil = -1;
            Pose();
            mode = Mode.Disguised;
            alert = false;
            hopping = false;
            hiding = false;
            target = null;
            lureUntil = burnUntil = shrinkUntil = stunnedUntil = 0;
            speedScale.Clear();
            shownScale = shrinkScale = 1;
            if (scaleRecorded) transform.localScale = authoredScale;
            burnShown = false;
            Health = maxHealth;
            frozenUntil = -1;
            IceEncasement.Remove(this);
            tilt = 0;
            SetLid(0, true);
            SetTongue(0);
            Tint(false);
            if (overhead) overhead.Clear();
            ScheduleTwitch();
            Register(true);
        }

        public void OnChestEmptied()
        {
            // A world that only remembers "opened" gives it back opened and spent.
            if (mode != Mode.Dead) End(Mode.Opened);
        }

        // ---------------- saving ----------------

        public Snapshot Capture() => new Snapshot { state = Current, position = transform.position, rotation = transform.rotation, home = homed ? home : transform.position };

        /// <summary>Puts the mimic back as it was left: shut, on guard (where it last hid), killed or opened.</summary>
        public void Restore(Snapshot snapshot)
        {
            Pose();
            StopAllCoroutines();
            home = snapshot.home;
            homed = true;
            chest.Place(snapshot.position, snapshot.rotation);
            SnapToGround();
            switch (snapshot.state)
            {
                case State.Closed:
                case State.Alert:
                    chest.ResetForOuting(); // calls OnChestReset; the chest puts back its spawn pose, so place it again
                    alert = snapshot.state == State.Alert;
                    chest.Place(snapshot.position, snapshot.rotation);
                    SnapToGround();
                    break;
                case State.Opened:
                    chest.SetEmpty(); // calls OnChestEmptied
                    break;
                case State.Dead:
                    mode = Mode.Dead;
                    chest.SetEmpty();
                    DeadPose();
                    break;
            }
        }

        // ---------------- fighting ----------------

        public bool TakeDamage(in DamageInfo damage)
        {
            var world = World;
            if (!Alive || !world || !world.Running || damage.Amount <= 0) return false;
            // Encased in ice: a physical hit shatters the shell and lands twice as hard, fire melts it.
            int amount = IceEncasement.ResolveHit(this, damage.Amount, damage.Kind, damage.Impulse, damage.Point, Health);
            // Shut and playing chest (frozen or not): any damage from the player's cards kills it outright.
            if (ClosedKill(mode == Mode.Disguised, damage.Instigator)) amount = Health;
            Health = Mathf.Max(0, Health - amount);
            if (overhead) overhead.ShowHealth(Health, maxHealth);
            world.Play(hurtCue, Centre);
            EndShiver();
            StartCoroutine(Flinch());
            if (Health == 0) { Die(); return true; }
            // Fire sets it alight for a moment, as any beast.
            if (damage.Kind == DamageKind.Fire) burnUntil = Mathf.Max(burnUntil, Time.time + BurnSeconds);
            if (Frozen) return true;
            // Hurt while listening to a lure: it snaps out of it.
            lureUntil = 0;
            // A hit wakes it and makes it angry: it bites a player standing close, otherwise it comes for him.
            Wake();
            // And it is thrown along the hit, as any beast's body is.
            Knock(damage.Impulse);
            return true;
        }

        /// <summary>A fire hit keeps it alight this long, s.</summary>
        public const float BurnSeconds = 2f;
        static readonly Color BurnTint = new Color(1.6f, .75f, .35f);

        /// <summary>
        /// The player's kick (<see cref="PlayerKick"/>). Shut and playing chest (all but the beggar's coward, which a kick kills), it never dies of it: it wakes and goes
        /// for the player (bites when he is close, which a kick means, otherwise hunts). Awake, a kick is a plain physical
        /// hit of <see cref="KickRules.Damage"/>. Frozen and shut, it only rattles. False when it is gone.
        /// </summary>
        public bool Kicked(Vector3 point, Vector3 direction)
        {
            var world = World;
            if (!Alive || !world || !world.Running) return false;
            // The beggar's coward is flimsy: a kick, shut or not, is a hit that kills it.
            if (mode == Mode.Disguised && !Power.coward)
            {
                if (Frozen) { world.Play(rattleCue, Centre); return true; }
                world.Play(hurtCue, Centre);
                EndShiver();
                StartCoroutine(Flinch());
                Wake();
                return true;
            }
            // Awake: a kick is a hit like any other (with no instigator a shut mimic would die: it is not shut here).
            return TakeDamage(new DamageInfo(KickRules.Hit, direction.normalized * 2, point, world.viewCamera ? world.viewCamera.transform.position : (Vector3?)null));
        }

        /// <summary>
        /// Pure rule (tests): a hit kills it outright while it is shut and playing chest, when the hit is the player's
        /// (his cards: no instigator, or one of his side).
        /// </summary>
        public static bool ClosedKill(bool shut, ICombatant instigator) =>
            shut && (instigator == null || instigator.Faction == Faction.Player);

        public void Freeze(float seconds)
        {
            var world = World;
            if (!Alive || seconds <= 0) return;
            bool was = Frozen;
            frozenUntil = Mathf.Max(frozenUntil, Time.time + seconds);
            if (was) return;
            EndShiver();
            // Caught mid-move: everything stops where it is, mouth shut.
            StopAllCoroutines();
            hopping = false;
            if (mode != Mode.Disguised) { mode = Mode.Dazed; recoverAt = frozenUntil + 1; }
            if (overhead) overhead.SetAlert(0);
            SetLid(0, true);
            SetTongue(0);
            Tint(true);
            if (world) world.Spawn(freezeBurst, Centre, Quaternion.identity, frozenTint, freezeBurstScale);
            if (world && world.sfx) world.sfx.StopLoop(this);
        }

        /// <summary>Ends a freeze at once (its ice shell melted or shattered); it wakes up a moment later.</summary>
        public void Thaw()
        {
            if (frozenUntil < 0) return;
            frozenUntil = -1;
            Tint(false);
            if (Alive && mode == Mode.Dazed) recoverAt = Mathf.Min(recoverAt, Time.time + 1);
        }

        void Die()
        {
            var world = World;
            StopAllCoroutines();
            End(Mode.Dead);
            Tint(false);
            if (overhead) overhead.Clear();
            world.Play(deathCue, Centre);
            world.Spawn(deathBurst, Centre, Quaternion.identity, Color.white, deathBurstScale);
            if (world.trophies) world.trophies.MimicKilled(Centre);
            StartCoroutine(Dying());
        }

        IEnumerator Dying()
        {
            // The lid flops open, the tongue lolls out, the box keels over a little; then the contents pour out.
            float time = 0;
            while (time < .35f)
            {
                time += Time.deltaTime;
                float k = Ease.OutBack(Mathf.Clamp01(time / .35f));
                lidAngle = Mathf.LerpUnclamped(lidAngle, 100, k);
                ApplyLid();
                SetTongue(k);
                tilt = Mathf.LerpUnclamped(0, 11, k);
                ApplyTilt();
                yield return null;
            }
            // «Мародёр»: a loot mark on it rolls its payout more than once (ILootRollBonus), as a beast's drop table.
            int rolls = 1;
            foreach (var bonus in GetComponentsInChildren<ILootRollBonus>()) rolls = Mathf.Max(rolls, bonus.LootRolls);
            chest.Spill(killCoinMultiplier * rolls, killBonusRolls * rolls);
        }

        void DeadPose()
        {
            lidAngle = lidTarget = 100;
            ApplyLid();
            SetTongue(1);
            tilt = 11;
            ApplyTilt();
        }

        void End(Mode final)
        {
            mode = final;
            frozenUntil = -1;
            Register(false);
            var world = World;
            if (world && world.sfx) world.sfx.StopLoop(this);
            if (overhead) overhead.SetAlert(0);
        }

        /// <summary>
        /// Wakes it angry (a hit, a kick, a cracked-open disguise): it bites a player standing close, otherwise hunts him.
        /// Already hunting it just keeps on; hopping home, it turns back.
        /// </summary>
        void Wake()
        {
            alert = true;
            if (mode == Mode.Disguised)
            {
                if (!Distracted && !Power.coward && PlayerDistance() <= biteReach + .4f) StartCoroutine(Bite(warnSeconds));
                else StartHunt();
            }
            else if (mode == Mode.Returning && !Power.coward) StartHunt();
        }

        /// <summary>Warning (like every creature attack), the pounce and the bite, then back to the hunt.</summary>
        IEnumerator Bite(float warn)
        {
            var world = World;
            hopping = false;
            yaw = transform.eulerAngles.y;
            mode = Mode.Warning;
            alert = true;
            if (world.sfx) world.sfx.StopLoop(this);
            if (overhead) overhead.SetAlert(2);
            world.Play(warnCue, Centre);
            float time = 0;
            while (time < warn)
            {
                time += Time.deltaTime;
                float k = time / warn;
                // Turns its mouth (the front, -z) to the player and gapes, shaking.
                Vector3 to = Flat(TargetFeet() - transform.position);
                if (to.sqrMagnitude > .01f) yaw = Mathf.MoveTowardsAngle(yaw, Quaternion.LookRotation(-to).eulerAngles.y, Time.deltaTime * 720);
                lidAngle = Mathf.Lerp(0, gapeAngle, Ease.OutBack(Mathf.Clamp01(k * 1.6f)));
                ApplyLid();
                SetTongue(Mathf.Clamp01(k * 1.4f) * .6f);
                float shake = Mathf.Sin(time * 60) * 4 * (.4f + k);
                transform.rotation = Quaternion.Euler(0, yaw, shake);
                yield return null;
            }

            // The pounce: the first bite (from the disguise) only lunges a little, a hunting bite leaps.
            mode = Mode.Biting;
            if (overhead) overhead.SetAlert(0);
            Vector3 toPlayer = Flat(TargetFeet() - transform.position);
            float leap = warn >= warnSeconds ? lunge : Mathf.Max(lunge, Power.pounce);
            float reach = Mathf.Min(leap, Mathf.Max(0, toPlayer.magnitude - .7f));
            Vector3 from = transform.position, to2 = from + (toPlayer.sqrMagnitude > .01f ? toPlayer.normalized : -transform.forward) * reach;
            to2 = Ground(KeptOut(Leashed(Clear(from, to2))));
            if (Mathf.Abs(to2.y - from.y) > 1) to2 = from;
            float pounce = reach > .8f ? .2f : .12f, arc = reach > .8f ? .35f : .15f;
            time = 0;
            bool snapped = false;
            transform.rotation = Quaternion.Euler(0, yaw, 0);
            while (time < pounce)
            {
                time += Time.deltaTime;
                float k = Mathf.Clamp01(time / pounce);
                transform.position = Vector3.Lerp(from, to2, Ease.OutCubic(k)) + Vector3.up * Mathf.Sin(k * Mathf.PI) * arc;
                lidAngle = Mathf.Lerp(gapeAngle, 0, k * k);
                ApplyLid();
                SetTongue((1 - k) * .6f);
                if (!snapped && k > .6f) { snapped = true; Snap(); }
                yield return null;
            }
            transform.position = to2;
            SnapToGround();
            nextBiteAt = Time.time + Power.biteEvery / SpeedScale;
            // Chewing for a moment, the jaws clacking: the window to hit back.
            time = 0;
            while (time < .45f)
            {
                time += Time.deltaTime;
                lidAngle = Mathf.Abs(Mathf.Sin(time * 22)) * 14;
                ApplyLid();
                yield return null;
            }
            SetLid(0, true);
            StartHunt();
        }


        /// <summary>The jaws shut: the bite lands when the player is still within reach of the mouth.</summary>
        void Snap()
        {
            var world = World;
            world.Play(biteCue, Centre);
            // Отвлечён воронами: челюсти щёлкают по воронам, не по игроку.
            if (world.vitals == null || Distracted) return;
            // Drawn to a decoy (the scarecrow): the jaws close on it.
            if (!TargetIsPlayer && Target is ICombatant decoy)
            {
                Vector3 jaw = Centre - transform.forward * .3f;
                if (Vector3.Distance(jaw, decoy.Centre) > biteReach + .4f) return;
                Vector3 shove = Flat(decoy.Centre - transform.position);
                shove = (shove.sqrMagnitude > .01f ? shove.normalized : -transform.forward) * 2 + Vector3.up;
                decoy.TakeDamage(new DamageInfo(BiteDamage, shove, decoy.Centre, transform.position, DamageKind.Hit, this));
                return;
            }
            Vector3 mouth = Centre - transform.forward * .3f;
            if (Vector3.Distance(mouth, world.vitals.Centre) > biteReach) return;
            Vector3 push = Flat(world.vitals.Centre - transform.position);
            push = (push.sqrMagnitude > .01f ? push.normalized : -transform.forward) * biteKnockback + Vector3.up * 2.5f;
            // A card shield around the player (the Bubble) takes the bite: no damage, no push.
            if (CardBarriers.BlockStrike(world, this, world.vitals, world.vitals.Centre)) return;
            if (world.vitals.TakeDamage(new DamageInfo(BiteDamage, push, world.vitals.Centre, transform.position, DamageKind.Hit, this)))
            {
                Bites++;
                world.NoteMimicBite();
                // The burst shows at its jaws, small, never in front of the camera (there it read as two grey squares
                // over the screen, and the hunt bites often).
                Vector3 jaws = Centre - transform.forward * .45f + Vector3.up * .1f;
                world.Spawn(biteBurst, jaws, Quaternion.LookRotation(-transform.forward), Color.white, biteBurstScale * .45f);
            }
        }

        // ---------------- the hunt ----------------

        /// <summary>Awake and after the player: hops along the ground towards him, bites when close.</summary>
        void StartHunt()
        {
            var world = World;
            if (!Alive || !world) return;
            alert = true;
            // The beggar's mimic never hunts: it runs off and hides.
            if (Power.coward) { StartHide(); return; }
            if (mode != Mode.Hunting) { unseenFor = 0; lastSeen = PlayerFeet(); }
            if (mode == Mode.Disguised || mode == Mode.Returning || mode == Mode.Dazed) nextBiteAt = Mathf.Max(nextBiteAt, Time.time + .35f);
            Enter(Mode.Hunting);
        }

        /// <summary>Lost the player: hops home to play chest again, on guard.</summary>
        void StartReturn() { hiding = false; Enter(Mode.Returning); }

        /// <summary>A coward runs to a spot within <see cref="CowardHideRadius"/> of home as far from the player as it can find.</summary>
        void StartHide()
        {
            hiding = true;
            retreat = HideSpot();
            Enter(Mode.Returning);
        }

        Vector3 HideSpot()
        {
            Vector3 player = PlayerFeet(), best = transform.position;
            float bestScore = float.MinValue;
            for (int ring = 0; ring < 3; ring++)
                for (int i = 0; i < 12; i++)
                {
                    float radius = CowardHideRadius * (.4f + ring * .3f), angle = (i * 30 + ring * 15) * Mathf.Deg2Rad;
                    Vector3 candidate = home + new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle)) * radius;
                    if (!TryGround(candidate, out var ground, out var normal) || normal.y < .8f) continue;
                    if (Mathf.Abs(ground.y - transform.position.y) > 2.5f) continue;
                    // Far from the player, not right past him, not a marathon.
                    Vector3 away = Flat(ground - transform.position), fromPlayer = Flat(transform.position - player);
                    float score = Flat(ground - player).magnitude - away.magnitude * .2f
                        + (fromPlayer.sqrMagnitude > .01f && away.sqrMagnitude > .01f ? Vector3.Dot(away.normalized, fromPlayer.normalized) * 3 : 0);
                    if (score > bestScore) { bestScore = score; best = ground; }
                }
            return best;
        }

        void Enter(Mode next)
        {
            mode = next;
            modeSince = Time.time;
            stuckSince = Time.time;
            progressFrom = transform.position;
            cornerCount = 0;
            nextPathAt = 0;
            if (overhead) overhead.SetAlert(0);
            SetTongue(0);
            yaw = transform.eulerAngles.y;
        }

        void Update()
        {
            var world = World;
            if (!world || !Alive) return;
            if (frozenUntil >= 0 && Time.time >= frozenUntil) { frozenUntil = -1; Tint(false); }
            Looks();
            if (!world.Running || Frozen) return;

            switch (mode)
            {
                case Mode.Disguised:
                    // On guard (bitten once, or hunted and lost): it springs at a player who comes close, E or not.
                    if (alert && !Distracted && shiverUntil < 0 && PlayerDistance() <= Power.ambush && Sees())
                    {
                        EndShiver();
                        StartCoroutine(Bite(warnSeconds));
                        break;
                    }
                    Tells(world);
                    break;
                case Mode.Hunting:
                    Hunt(world);
                    break;
                case Mode.Returning:
                    Return(world);
                    break;
                case Mode.Dazed:
                    // Thawing out: shut, shaking off the cold; then straight back to it.
                    if (Time.time >= recoverAt) StartHunt();
                    break;
            }
        }

        void Hunt(ExpeditionWorld world)
        {
            Breathe(world, 1.4f);
            // A noise (the Lure card) pulls it away from whoever it was after: it hops there and snaps at nothing.
            if (Lured)
            {
                if (hopping) { Hop(); return; }
                if (Flat(lurePoint - transform.position).magnitude < 1)
                {
                    Turn(Flat(lurePoint - transform.position), 300);
                    lidAngle = Mathf.Abs(Mathf.Sin(Time.time * 12)) * 18;
                    ApplyLid();
                    return;
                }
                BeginHop(Waypoint(lurePoint), Power.speed * .8f * SpeedScale / HuntHops, 1 / HuntHops, world);
                return;
            }
            Vector3 feet = TargetFeet();
            float distance = Vector3.Distance(feet, transform.position);
            bool sees = Sees(Target);
            // Close by it smells the player even round a corner or behind a wall: the trail never goes cold there.
            bool senses = sees || distance <= Power.scent;
            if (senses) { lastSeen = feet; unseenFor = 0; }
            else unseenFor += Time.deltaTime;

            // Under the crows it forgets the player: it stays put snapping at the birds.
            if (Distracted)
            {
                if (!hopping)
                {
                    lidAngle = Mathf.Abs(Mathf.Sin(Time.time * 18)) * 30;
                    ApplyLid();
                    yaw += Mathf.Sin(Time.time * 5) * Time.deltaTime * 200;
                    transform.rotation = Quaternion.Euler(0, yaw, 0);
                    return;
                }
            }

            if (!hopping)
            {
                bool outran = distance > Power.giveUp || Flat(feet - home).magnitude > HuntLeash + 4 || unseenFor > LoseTrailSeconds;
                if (outran && !TargetIsPlayer) { target = null; return; } // lost the decoy: back to the player
                if (outran) { StartReturn(); return; }
                if (!Distracted && sees && distance <= AttackRange && Time.time >= nextBiteAt)
                {
                    StartCoroutine(Bite(Power.warn / SpeedScale));
                    return;
                }
            }

            if (hopping) { Hop(); return; }
            Vector3 goal = senses ? feet : lastSeen;
            // Right by the player (or on the last spot it saw him), waiting for the jaws to be ready: it faces him,
            // jaws clacking, and edges round.
            if (Flat(goal - transform.position).magnitude < (sees ? 1.4f : .8f))
            {
                Turn(Flat(feet - transform.position), 720);
                lidAngle = Mathf.Abs(Mathf.Sin(Time.time * 16)) * 10;
                ApplyLid();
                stuckSince = Time.time;
                progressFrom = transform.position;
                return;
            }
            float stride = Power.speed * SpeedScale / HuntHops;
            // The last hop stops short of the player: it lands in front of him, not on him.
            if (senses) stride = Mathf.Min(stride, Mathf.Max(.3f, Flat(goal - transform.position).magnitude - 1.2f));
            BeginHop(Waypoint(goal), stride, 1 / HuntHops, world);
        }

        void Return(ExpeditionWorld world)
        {
            if (world.sfx) world.sfx.StopLoop(this);
            if (hiding)
            {
                // Running scared, the coins rattling; caught up with, it bolts for another spot.
                if (!hopping && PlayerDistance() <= CowardSpookRange && Time.time - modeSince > .6f) { StartHide(); return; }
            }
            else if (!hopping && !Distracted && PlayerDistance() <= Power.reaggro && Flat(PlayerFeet() - home).magnitude < HuntLeash && Sees())
            {
                StartHunt();
                return;
            }
            if (hopping) { Hop(); return; }
            Vector3 target = hiding ? retreat : home;
            bool home_ = Flat(target - transform.position).magnitude < .5f;
            // Home (or its hiding spot), or stuck on the way for long: it settles down there and plays chest again.
            if (home_ || Time.time - modeSince > 20)
            {
                hiding = false;
                mode = Mode.Disguised;
                alert = true;
                SetLid(0, true);
                transform.rotation = Quaternion.Euler(0, yaw, 0);
                SnapToGround();
                ScheduleTwitch();
                return;
            }
            float speed = (hiding ? CowardSpeed : ReturnSpeed) * SpeedScale, hops = hiding ? HuntHops : 2.4f;
            float stride = Mathf.Min(speed / hops, Flat(target - transform.position).magnitude);
            BeginHop(Waypoint(target), stride, 1 / hops, world);
        }

        /// <summary>Starts one hop towards the point (a stride at most), round what is in the way.</summary>
        void BeginHop(Vector3 towards, float stride, float seconds, ExpeditionWorld world)
        {
            Vector3 start = transform.position;
            Vector3 direction = Flat(towards - start);
            if (direction.sqrMagnitude < .0004f) return;
            direction.Normalize();

            // Stuck (a wall, a ledge the path did not see): a hop sideways to get round it.
            if (Time.time - stuckSince > 1.2f)
            {
                if (Flat(transform.position - progressFrom).magnitude < .6f)
                    direction = Quaternion.Euler(0, Random.value < .5f ? -75 : 75, 0) * direction;
                stuckSince = Time.time;
                progressFrom = transform.position;
                nextPathAt = 0;
            }

            Vector3 end = Vector3.zero;
            bool found = false;
            // Straight first, then a little to either side.
            foreach (float turn in Turns)
            {
                Vector3 d = Quaternion.Euler(0, turn, 0) * direction;
                Vector3 candidate = Clear(start, start + d * stride);
                if (Flat(candidate - start).magnitude < stride * .35f) continue;
                candidate = KeptOut(Leashed(candidate));
                if (!TryGround(candidate, out var ground, out var normal) || normal.y < .6f) continue;
                if (Mathf.Abs(ground.y - start.y) > .9f) continue;
                end = ground;
                found = true;
                break;
            }
            if (!found) { Turn(direction, 540); return; }

            hopping = true;
            hopFrom = start;
            hopTo = end;
            hopTime = 0;
            hopSeconds = seconds;
            world.Play(rattleCue, Centre, mode == Mode.Hunting || hiding ? .55f : .35f, Random.Range(.92f, 1.12f));
            Hop();
        }

        static readonly float[] Turns = { 0, 30, -30, 60, -60, 95, -95 };

        /// <summary>The hop under way: a low arc, the mouth turning smoothly to where it goes, the lid chattering.</summary>
        void Hop()
        {
            hopTime += Time.deltaTime;
            float k = Mathf.Clamp01(hopTime / hopSeconds);
            transform.position = Vector3.Lerp(hopFrom, hopTo, k) + Vector3.up * Mathf.Sin(k * Mathf.PI) * hopHeight;
            Vector3 heading = Flat(mode == Mode.Hunting && !Lured && Vector3.Distance(TargetFeet(), transform.position) < 4 ? TargetFeet() - transform.position : hopTo - hopFrom);
            Turn(heading, 600);
            lidAngle = Mathf.Sin(k * Mathf.PI) * (mode == Mode.Hunting || hiding ? 16 : 8);
            ApplyLid();
            if (k < 1) return;
            hopping = false;
            transform.position = hopTo;
            SnapToGround();
            var world = World;
            if (world) world.Play(hopCue, transform.position, mode == Mode.Hunting ? .75f : .5f);
            if (Flat(transform.position - progressFrom).magnitude > .6f) { stuckSince = Time.time; progressFrom = transform.position; }
        }

        /// <summary>Moved by «Подмена»: a hop under way stops where it is now, and it stands on the ground there.</summary>
        public void Displaced()
        {
            hopping = false;
            SnapToGround();
        }

        /// <summary>Turns the mouth (the front, -z) towards the direction, upright, at most this many degrees a second.</summary>
        void Turn(Vector3 direction, float degreesPerSecond)
        {
            direction.y = 0;
            if (direction.sqrMagnitude > .0004f)
                yaw = Mathf.MoveTowardsAngle(yaw, Quaternion.LookRotation(-direction).eulerAngles.y, degreesPerSecond * Time.deltaTime);
            transform.rotation = Quaternion.Euler(0, yaw, 0);
        }

        /// <summary>The next corner on the walkable path to the goal (round trees, rocks, walls); the goal itself without a navmesh.</summary>
        Vector3 Waypoint(Vector3 goal)
        {
            Vector3 position = transform.position;
            if (Time.time >= nextPathAt || Flat(goal - pathGoal).magnitude > 1.5f)
            {
                nextPathAt = Time.time + .3f;
                pathGoal = goal;
                cornerCount = 0;
                path ??= new NavMeshPath();
                if (NavMesh.SamplePosition(position, out var from, 1.5f, NavMesh.AllAreas)
                    && NavMesh.SamplePosition(goal, out var to, 2.5f, NavMesh.AllAreas)
                    && NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, path)
                    && path.status != NavMeshPathStatus.PathInvalid)
                    cornerCount = path.GetCornersNonAlloc(corners);
            }
            for (int i = 0; i < cornerCount; i++)
                if (Flat(corners[i] - position).magnitude > .5f)
                {
                    // Skip the rest when the goal is in plain view along the ground.
                    if (i < cornerCount - 1 && !NavMesh.Raycast(position, goal, out _, NavMesh.AllAreas)) return goal;
                    return corners[i];
                }
            return goal;
        }

        /// <summary>
        /// How far along from → to the body can hop before something solid is in the way (a trunk, a wall, a rock).
        /// The ground, loose props, the player and its own parts do not count.
        /// </summary>
        Vector3 Clear(Vector3 from, Vector3 to)
        {
            Vector3 delta = Flat(to - from);
            float length = delta.magnitude;
            if (length < .01f) return to;
            Vector3 direction = delta / length;
            Vector3 origin = from + Vector3.up * (height * .6f + .15f);
            int count = Physics.SphereCastNonAlloc(origin, .3f, direction, Hits, length + .3f, ~((1 << 2) | (1 << 4)), QueryTriggerInteraction.Ignore);
            float allowed = length;
            var player = World && World.motor ? World.motor.transform : null;
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                if (hit.distance <= 0 || hit.collider.transform.IsChildOf(transform)) continue;
                if (player && hit.collider.transform.IsChildOf(player)) continue;
                if (PropPhysics.Movable(hit.collider.attachedRigidbody)) continue;
                // A gentle slope met at the chest's middle is walkable ground, not a wall.
                if (hit.normal.y > .6f) continue;
                allowed = Mathf.Min(allowed, Mathf.Max(0, hit.distance - .3f));
            }
            return from + direction * allowed;
        }

        /// <summary>A clear line from its mouth to the player's body: no wall, rock or card fog between.</summary>
        bool Sees() => Sees(World ? World.Player : null);

        /// <summary>A clear line from its mouth to that fighter's body (the player, a decoy).</summary>
        bool Sees(ICombatant who)
        {
            var world = World;
            if (!world || !Combat.IsAlive(who)) return false;
            Vector3 eye = Centre + Vector3.up * .2f, target = who.Centre;
            var whose = who.Root;
            if (world.IsVisionBlocked(eye, target)) return false;
            Vector3 delta = target - eye;
            float length = delta.magnitude;
            if (length < .5f) return true;
            int count = Physics.RaycastNonAlloc(eye, delta / length, Hits, length, ~((1 << 2) | (1 << 4)), QueryTriggerInteraction.Ignore);
            var player = world.motor ? world.motor.transform : null;
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                if (hit.collider.transform.IsChildOf(transform)) continue;
                if (player && hit.collider.transform.IsChildOf(player)) continue;
                if (whose && hit.collider.transform.IsChildOf(whose)) continue;
                if (hit.collider.attachedRigidbody && !hit.collider.attachedRigidbody.isKinematic) continue;
                return false;
            }
            return true;
        }

        /// <summary>Close up: breathing and a lid twitch now and then. From afar it is just a chest.</summary>
        void Tells(ExpeditionWorld world)
        {
            float distance = PlayerDistance();
            if (distance > tellDistance)
            {
                if (!startled) EndShiver();
                if (world.sfx) world.sfx.StopLoop(this);
                if (lidAngle != 0) { lidAngle = Mathf.MoveTowards(lidAngle, 0, Time.deltaTime * lidSpeed); ApplyLid(); }
                if (startled) Sway();
                return;
            }
            Breathe(world, 1);
            if (lidAngle != 0) { lidAngle = Mathf.MoveTowards(lidAngle, 0, Time.deltaTime * lidSpeed); ApplyLid(); }
            if (Time.time >= nextTwitch && shiverUntil < 0)
            {
                shiverBase = transform.rotation;
                shiverUntil = Time.time + twitchSeconds;
                shiverStrength = twitchAngle * Random.Range(.7f, 1.1f);
                ScheduleTwitch();
            }
            Sway();
        }

        void Sway()
        {
            if (shiverUntil < 0) return;
            float left = shiverUntil - Time.time;
            if (left <= 0) { EndShiver(); return; }
            // A small sideways sway that dies out; the lid stays shut.
            float sway = Mathf.Sin(Time.time * 45) * shiverStrength * (left / twitchSeconds);
            transform.rotation = shiverBase * Quaternion.Euler(0, sway * .3f, sway);
        }

        void EndShiver()
        {
            startled = false;
            if (shiverUntil < 0) return;
            transform.rotation = shiverBase;
            shiverUntil = -1;
        }

        void Breathe(ExpeditionWorld world, float loudness)
        {
            if (!world.sfx || !breath) return;
            float distance = PlayerDistance();
            float fade = Mathf.Clamp01(1 - distance / Mathf.Max(.1f, tellDistance));
            world.sfx.Loop(this, breath, Centre, breathVolume * loudness * fade);
        }

        void ScheduleTwitch()
        {
            float span = Random.Range(twitchEvery.x, twitchEvery.y);
            nextTwitch = Time.time + (alert ? span * .75f : span);
        }

        IEnumerator Flinch()
        {
            float time = 0;
            while (time < .18f)
            {
                time += Time.deltaTime;
                float k = 1 - time / .18f;
                if (mode == Mode.Disguised || mode == Mode.Dazed)
                {
                    lidAngle = Mathf.Max(lidAngle, 18 * k);
                    ApplyLid();
                }
                yield return null;
            }
        }

        // ---------------- pose helpers ----------------

        void SetLid(float angle, bool instant)
        {
            lidAngle = lidTarget = angle;
            if (instant) ApplyLid();
        }

        void ApplyLid()
        {
            var lid = Lid;
            if (!lid || (chest && chest.Opened && mode != Mode.Dead)) return;
            lid.localRotation = lidClosed * Quaternion.Euler(lidAngle, 0, 0);
        }

        /// <summary>0 tongue inside, 1 hanging out over the front.</summary>
        void SetTongue(float amount)
        {
            if (!tongue) return;
            // Inside it lies back and down; out it swings up over the front edge and hangs down outside.
            tongue.localRotation = tongueRest * Quaternion.Euler(Mathf.Lerp(0, -247, amount), 0, 0);
            tongue.localScale = Vector3.one * Mathf.Lerp(.85f, 1.15f, amount);
        }

        void ApplyTilt()
        {
            Vector3 euler = transform.eulerAngles;
            transform.rotation = Quaternion.Euler(0, euler.y, tilt);
        }

        /// <summary>Fire flicker and the mirror's size, every frame.</summary>
        void Looks()
        {
            if (!Frozen)
            {
                if (Burning) { SetTint(Color.Lerp(Color.white, BurnTint, .55f + Mathf.Sin(Time.time * 30) * .25f)); burnShown = true; }
                else if (burnShown) { burnShown = false; Tint(false); }
            }
            float wanted = Time.time < shrinkUntil ? shrinkScale : 1;
            if (scaleRecorded && !Mathf.Approximately(shownScale, wanted))
            {
                shownScale = Mathf.MoveTowards(shownScale, wanted, Time.deltaTime * 1.5f);
                transform.localScale = authoredScale * shownScale;
            }
        }
        bool burnShown, scaleRecorded;

        void SetTint(Color colour)
        {
            if (tinted == null) return;
            block ??= new MaterialPropertyBlock();
            foreach (var renderer in tinted)
            {
                if (!renderer) continue;
                renderer.GetPropertyBlock(block);
                block.SetColor(BaseColor, colour);
                renderer.SetPropertyBlock(block);
            }
        }

        void Tint(bool frozen)
        {
            if (tinted == null) return;
            block ??= new MaterialPropertyBlock();
            foreach (var renderer in tinted)
            {
                if (!renderer) continue;
                renderer.GetPropertyBlock(block);
                block.SetColor(BaseColor, frozen ? frozenTint : Color.white);
                renderer.SetPropertyBlock(block);
            }
        }

        // ---------------- ground and circle ----------------

        /// <summary>A point kept within the circle of <see cref="HuntLeash"/> around home (a little inside for the body).</summary>
        public Vector3 Leashed(Vector3 point)
        {
            Vector3 offset = Flat(point - home);
            float limit = HuntLeash - .4f;
            return offset.magnitude > limit ? new Vector3(home.x, point.y, home.z) + offset.normalized * limit : point;
        }

        /// <summary>A hop or lunge target kept out of card barriers (the Bubble's dome), with room for the chest.</summary>
        Vector3 KeptOut(Vector3 point) => CardBarriers.KeepOut(World, point, BarrierRadius);

        /// <summary>Half the chest's width, for card barriers, m.</summary>
        public const float BarrierRadius = .45f;

        Vector3 Ground(Vector3 point) => TryGround(point, out var ground, out _) ? ground : point;

        void SnapToGround()
        {
            if (!TryGround(transform.position, out var ground, out _)) return;
            if (chest) chest.Place(ground, transform.rotation); else transform.position = ground;
        }

        /// <summary>The first solid surface under the point that is not this chest, a coin or water.</summary>
        bool TryGround(Vector3 point, out Vector3 ground, out Vector3 normal)
        {
            ground = point;
            normal = Vector3.up;
            int count = Physics.RaycastNonAlloc(point + Vector3.up * 1.5f, Vector3.down, Hits, 5, ~((1 << 2) | (1 << 4)), QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                if (hit.collider.transform.IsChildOf(transform) || hit.distance >= best) continue;
                if (PropPhysics.Movable(hit.collider.attachedRigidbody)) continue;
                best = hit.distance;
                ground = hit.point;
                normal = hit.normal;
            }
            return best < float.MaxValue;
        }

        Vector3 PlayerFeet()
        {
            var world = World;
            return world && world.motor ? world.motor.transform.position : transform.position + Vector3.forward * 100;
        }

        float PlayerDistance() => Vector3.Distance(PlayerFeet(), transform.position);

        /// <summary>The feet of whoever it goes for (<see cref="Target"/>).</summary>
        Vector3 TargetFeet()
        {
            var who = Target;
            if (who == null || TargetIsPlayer) return PlayerFeet();
            return who.Position;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            Vector3 centre = Application.isPlaying && homed ? home : transform.position;
            UnityEditor.Handles.color = new Color(1, .3f, .2f, .8f);
            UnityEditor.Handles.DrawWireDisc(centre, Vector3.up, HuntLeash);
            UnityEditor.Handles.color = new Color(1, .9f, .3f, .5f);
            UnityEditor.Handles.DrawWireDisc(transform.position, Vector3.up, tellDistance);
        }
#endif
    }
}
