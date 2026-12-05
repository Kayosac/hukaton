using Hakaton.Feel;
using UnityEngine;

namespace Hakaton.Trading.Unity
{
    /// <summary>
    /// The shop's front door. Shut by default; swings open while a visitor walks through the doorway (in or out), stands
    /// a crack open while the map at the door is up (<see cref="Ajar"/>), opens a little wider when the player answers the
    /// knock at the end of the demo (<see cref="Answering"/>). While <see cref="KnockingWanted"/> somebody knocks from the
    /// street in series of blows with short pauses: each blow is its own sound, rattles the shut leaf and shakes the view a
    /// little; the first blow of a series shakes dust off the frame.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ShopDoor : MonoBehaviour
    {
        [Header("Leaf")]
        [Tooltip("The leaf turns about this transform's local Y.")]
        public Transform hinge;
        [Tooltip("Local Y angle of the hinge: the leaf shut in its frame.")]
        public float closedYaw = 90;
        [Tooltip("Local Y angle: wide open for a visitor (out into the street).")]
        public float openYaw = 0;
        [Tooltip("Local Y angle: a crack open while the map at the door is up.")]
        public float ajarYaw = 74;
        [Tooltip("Local Y angle: opened to the knock at the end of the demo.")]
        public float answerYaw = 58;
        [Tooltip("Seconds the leaf takes to swing open / to swing shut (smoothed).")]
        [Min(.02f)] public float openSeconds = .14f, closeSeconds = .22f;
        [Tooltip("Seconds the leaf takes to creep a crack open (the map, the knock).")]
        [Min(.02f)] public float creepSeconds = .45f;

        [Header("Visitors")]
        [Tooltip("The shop's visitors: the door opens while one of them is near the doorway.")]
        public TradingCustomerPresenter visitors;
        [Tooltip("The middle of the doorway on the visitors' route.")]
        public Transform doorway;
        [Tooltip("A visitor this close to the doorway (metres, along the ground) holds the door open.")]
        [Min(.1f)] public float visitorReach = .95f;

        [Header("Sound")]
        public SfxPlayer sfx;
        [Tooltip("Swinging open for a visitor.")]
        public SfxCue openCue;
        [Tooltip("Creeping a crack open (the map, the knock).")]
        public SfxCue creakCue;
        [Tooltip("Opened slowly to the knock at the end of the demo.")]
        public SfxCue answerCue;
        [Tooltip("The leaf comes to in its frame.")]
        public SfxCue closeCue;

        [Header("Knock")]
        [Tooltip("One blow of a fist on the leaf (several clips: a different one each blow).")]
        public SfxCue knockCue;
        [Tooltip("Blows in one series (inclusive range).")]
        public Vector2Int blowsPerSeries = new Vector2Int(3, 5);
        [Tooltip("Seconds between blows of a series (range).")]
        public Vector2 blowGap = new Vector2(.22f, .34f);
        [Tooltip("Seconds of quiet between series (range).")]
        public Vector2 seriesPause = new Vector2(1.3f, 2.4f);
        [Tooltip("The volume of a blow: the softest and the hardest (the last of a series lands hardest).")]
        public Vector2 blowVolume = new Vector2(.75f, 1f);
        [Tooltip("A blow kicks the shut leaf in its frame: degrees per second, and how it springs back.")]
        public float knockKick = 70;
        [Min(1)] public float rattleStiffness = 900;
        [Min(0)] public float rattleDamping = 28;
        [Tooltip("Dust shaken off the frame on each blow.")]
        public VfxBurst knockDust;
        public Transform knockDustPoint;
        [Min(.01f)] public float knockDustScale = .2f;
        [Tooltip("The view shakes a little on each blow.")]
        public CameraFeel feel;
        [Range(0, 1)] public float knockTrauma = .14f;

        /// <summary>The map at the door is up: the door stands a crack open.</summary>
        public bool Ajar { get; set; }
        /// <summary>The player answers the knock at the end of the demo.</summary>
        public bool Answering { get; set; }
        /// <summary>A visitor is in the doorway.</summary>
        public bool VisitorNear { get; private set; }
        /// <summary>The leaf's current hinge angle (without the rattle).</summary>
        public float Yaw => yaw;
        public bool Knocking => KnockingWanted;
        /// <summary>Somebody knocks from the street, series after series, until this is cleared.</summary>
        public bool KnockingWanted { get; set; }

        const float RattleStep = 1f / 240;
        float yaw, yawVelocity, rattle, rattleVelocity, nextBlowIn, lastTarget;
        bool closeDue;
        int blowsLeft, blowIndex;
        Quaternion rest;
        bool ready;

        void Awake()
        {
            if (!hinge) { Debug.LogError("ShopDoor needs its hinge.", this); enabled = false; return; }
            rest = Quaternion.Euler(hinge.localEulerAngles.x, 0, hinge.localEulerAngles.z);
            yaw = lastTarget = closedYaw;
            Apply();
            ready = true;
        }

        /// <summary>The target angle now: a visitor wins over the crack (he needs the way), the crack over shut.</summary>
        public float TargetYaw => VisitorNear ? openYaw : Answering ? answerYaw : Ajar ? ajarYaw : closedYaw;

        void Update()
        {
            if (!ready) return;
            float dt = Time.unscaledDeltaTime;
            VisitorNear = AnyVisitorNear();
            float target = TargetYaw;
            if (target != lastTarget) Sound(target);
            float seconds = VisitorNear ? openSeconds : target == closedYaw ? closeSeconds : creepSeconds;
            yaw = Mathf.SmoothDamp(yaw, target, ref yawVelocity, seconds, Mathf.Infinity, dt);
            if (closeDue && Mathf.Abs(yaw - closedYaw) < 2)
            {
                closeDue = false;
                Play(closeCue);
            }
            TickKnock(dt);
            // The rattle: a damped spring around the leaf's angle, in small steps so a long frame (a hitch, a capture)
            // cannot make it blow up.
            for (float left = Mathf.Min(dt, .25f); left > 0; left -= RattleStep)
            {
                float step = Mathf.Min(left, RattleStep);
                rattleVelocity += (-rattleStiffness * rattle - rattleDamping * rattleVelocity) * step;
                rattle += rattleVelocity * step;
            }
            if (float.IsNaN(rattle) || float.IsInfinity(rattle)) rattle = rattleVelocity = 0;
            Apply();
        }

        /// <summary>The leaf sets off somewhere new: a creak open, or the thud once it is back in its frame.</summary>
        void Sound(float target)
        {
            bool wasClosed = lastTarget == closedYaw;
            lastTarget = target;
            if (target == closedYaw) { closeDue = true; return; }
            closeDue = false;
            // Wider open from a crack (a visitor while the map is up) creaks again; narrowing to a crack is silent.
            if (target == openYaw) Play(openCue);
            else if (target == answerYaw) Play(answerCue ? answerCue : creakCue);
            else if (wasClosed) Play(creakCue);
        }

        void Play(SfxCue cue)
        {
            if (sfx && cue) sfx.Play(cue, hinge.position);
        }

        bool AnyVisitorNear()
        {
            if (!visitors || !doorway) return false;
            if (Near(visitors.actor)) return true;
            if (visitors.extraActors != null)
                foreach (var actor in visitors.extraActors)
                    if (Near(actor)) return true;
            return false;
        }

        bool Near(Hakaton.Character.SpriteNpcActor actor)
        {
            if (!actor || !actor.IsBusy || !actor.isActiveAndEnabled) return false;
            Vector3 offset = actor.transform.position - doorway.position;
            offset.y = 0;
            return offset.sqrMagnitude <= visitorReach * visitorReach;
        }

        void TickKnock(float dt)
        {
            if (!KnockingWanted || yaw < closedYaw - 3) { blowsLeft = 0; nextBlowIn = 0; return; }
            nextBlowIn -= dt;
            if (nextBlowIn > 0) return;
            if (blowsLeft <= 0) { blowsLeft = Random.Range(blowsPerSeries.x, blowsPerSeries.y + 1); blowIndex = 0; }
            blowsLeft--;
            Blow(blowIndex++ == 0, blowsLeft == 0);
            nextBlowIn = blowsLeft > 0 ? Random.Range(blowGap.x, blowGap.y) : Random.Range(seriesPause.x, seriesPause.y);
        }

        void Blow(bool first, bool last)
        {
            float strength = last ? 1 : Random.Range(0f, .75f);
            if (sfx && knockCue)
                sfx.Play(knockCue, hinge.position, Mathf.Lerp(blowVolume.x, blowVolume.y, strength), Random.Range(.96f, 1.04f));
            // Pushed in from the street: the shut leaf jumps against its frame and springs back.
            rattleVelocity += knockKick * (.7f + .3f * strength) * Mathf.Sign(closedYaw - openYaw);
            if (first && knockDust)
            {
                var point = knockDustPoint ? knockDustPoint : transform;
                VfxBurst.Spawn(knockDust, point.position, point.rotation, null, Color.white, knockDustScale);
            }
            if (feel) feel.AddTrauma(knockTrauma * (.6f + .4f * strength));
        }

        void Apply() => hinge.localRotation = Quaternion.Euler(0, yaw + rattle, 0) * rest;

        /// <summary>Jump to the target at once (e.g. behind a dark screen).</summary>
        public void Snap()
        {
            VisitorNear = AnyVisitorNear();
            yaw = lastTarget = TargetYaw;
            yawVelocity = 0;
            closeDue = false;
            Apply();
        }
    }
}
