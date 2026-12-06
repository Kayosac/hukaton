using System.Collections.Generic;
using Hakaton.Character;
using Hakaton.Decks.Unity;
using Hakaton.Feel;
using UnityEngine;
using UnityEngine.AI;

namespace Hakaton.Expeditions.Cards
{
    /// <summary>
    /// «Подмена» (тьма, ранг 5/5). On a real hit of the card the player swaps places with what it hit, as far away as the
    /// card flew (no range of its own, Kayosac 2026-12-06):
    /// <list type="bullet">
    /// <item>a loose, movable object of any weight (a non-kinematic Rigidbody; the Stone cube qualifies);</item>
    /// <item>a creature (Kayosac 2026-12-06): any <see cref="WorldCreature"/> (a beast, an ant, the Queen, a leech — one
    /// that holds the player lets go), the awakened tree ally, a chest mimic.</item>
    /// </list>
    /// The player goes where it stood (if the capsule fits there), it goes to the player's feet (if it fits there, nudged a
    /// little). Each keeps ITS OWN velocity (owner's decision): they exchange positions, not motion. Water and drops are
    /// not checked: whoever lands over them falls or drowns («утопился = утопился»). Otherwise a miss with a notice.
    /// Levels give uses, not range: 1 / 2 / 3 per outing (CardDefinition.uses, as the Teleport), so no stat line.
    /// The scarecrow is a fixed decoy, not a creature: it is not swapped.
    /// </summary>
    public sealed class SwapEffect : CardEffect
    {
        [Header("Placement")]
        [Tooltip("Furthest the player may be shifted from the object's place to fit, m.")]
        [Min(0)] public float maxShift = .6f;
        [Tooltip("Furthest the object may be shifted from the player's place to fit, m.")]
        [Min(0)] public float objectShift = .8f;

        [Header("Presentation")]
        public VfxBurst swapVfx;
        public SfxCue swapSound;
        public Color tint = new Color(.55f, .3f, .85f);
        [Min(0)] public float fovPunch = 45;

        /// <summary>Why a swap cannot happen. Living, TooHeavy and TooFar are no longer given (kept for old callers).</summary>
        public enum Refusal { None, NoObject, Living, Fixed, TooHeavy, TooFar, NoRoom, NoRoomForIt }

        /// <summary>The board's conditions on a hit object that is not a creature (room is checked separately).</summary>
        public Refusal Check(Rigidbody body)
        {
            if (!body) return Refusal.NoObject;
            // Weight and distance do not matter (owner's decisions 2026-11-15, 2026-12-06).
            if (body.isKinematic && !PropPhysics.Movable(body)) return Refusal.Fixed;
            return Refusal.None;
        }

        public static string Explain(Refusal refusal)
        {
            switch (refusal)
            {
                case Refusal.NoObject: return "Подмена: нужен предмет или существо";
                case Refusal.Fixed: return "Подмена: предмет закреплён";
                case Refusal.NoRoom: return "Подмена: там не поместиться";
                case Refusal.NoRoomForIt: return "Подмена: ему здесь не поместиться";
                default: return "";
            }
        }

        public override void Apply(in ImpactContext c)
        {
            var creature = c.Creature;
            if (creature) { SwapLiving(c, creature, creature.body, creature.CanBeSwapped, creature.Displaced); return; }
            var ally = c.TargetAs<TreeAlly>();
            if (ally) { SwapLiving(c, ally, ally.body, ally.Alive, () => Settle(ally.navigator)); return; }
            var mimic = c.TargetAs<ChestMimic>();
            if (mimic) { SwapLiving(c, mimic, mimic.GetComponent<Rigidbody>(), mimic.isActiveAndEnabled, mimic.Displaced); return; }

            var motor = c.Motor;
            var body = c.Body;
            // Anything else that fights (the scarecrow) stands fixed in the ground.
            var refusal = c.HitCombatant != null ? Refusal.Fixed : Check(body);
            Vector3 playerFeet = TeleportEffect.Feet(motor);
            Vector3 arrival = default;
            if (refusal == Refusal.None && !TryFindPlayerPlace(motor, body.GetComponentsInChildren<Collider>(), Bounds(body), out arrival)) refusal = Refusal.NoRoom;
            if (refusal != Refusal.None) { Refuse(c, refusal); return; }

            // A dormant prop becomes a real body before it is moved (cut out of its chunk's look, falls where it lands).
            PropPhysics.Ready(body);
            Vector3 objectFrom = body.worldCenterOfMass;
            Vector3 objectTo = ObjectPlace(Bounds(body), body.GetComponentsInChildren<Collider>(), playerFeet, motor, out _);
            // Exchange positions only: the motor keeps the player's velocity, the body keeps its own.
            TeleportEffect.MoveFeetTo(motor, arrival);
            Vector3 shift = objectTo - BottomCentre(Bounds(body));
            Vector3 pose = body.position + shift;
            body.position = pose;
            body.transform.position = pose;
            body.WakeUp();
            Present(c, objectFrom, objectFrom + shift);
        }

        /// <summary>
        /// A creature: the player goes to its feet, it goes to the player's feet (it must fit there; a little nudge is
        /// allowed). Its root and body move together; <paramref name="displaced"/> lets it catch up (its path, its grip).
        /// </summary>
        void SwapLiving(in ImpactContext c, Component who, Rigidbody body, bool swappable, System.Action displaced)
        {
            var motor = c.Motor;
            var own = who.GetComponentsInChildren<Collider>();
            var bounds = CollidersBounds(own, who.transform.position);
            Vector3 playerFeet = TeleportEffect.Feet(motor);
            Vector3 arrival = default, to = default;
            var refusal = swappable ? Refusal.None : Refusal.NoObject;
            if (refusal == Refusal.None && !TryFindPlayerPlace(motor, own, bounds, out arrival)) refusal = Refusal.NoRoom;
            if (refusal == Refusal.None)
            {
                to = ObjectPlace(bounds, own, playerFeet, motor, out bool fits);
                if (!fits) refusal = Refusal.NoRoomForIt;
            }
            if (refusal != Refusal.None) { Refuse(c, refusal); return; }

            Vector3 from = bounds.center;
            Vector3 shift = to - BottomCentre(bounds);
            TeleportEffect.MoveFeetTo(motor, arrival);
            var root = who.transform;
            root.position += shift;
            if (body)
            {
                body.position = body.transform == root ? root.position : body.position + shift;
                if (!body.isKinematic) body.WakeUp();
            }
            Physics.SyncTransforms();
            displaced?.Invoke();
            Present(c, from, from + shift);
        }

        /// <summary>A walking agent put back on the mesh where its body now stands (the body owns the position).</summary>
        public static void Settle(NavMeshAgent agent)
        {
            if (!agent || !agent.enabled) return;
            var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
            Vector3 at = agent.transform.position;
            if (NavMesh.SamplePosition(at, out var hit, 2f, filter)) agent.Warp(hit.position);
            if (agent.isOnNavMesh) agent.ResetPath();
        }

        void Refuse(in ImpactContext c, Refusal refusal)
        {
            Feedback(c, false);
            c.World.Announce(Explain(refusal), 1.6f);
        }

        void Present(in ImpactContext c, Vector3 from, Vector3 to)
        {
            var world = c.World;
            world.Spawn(swapVfx, from, Quaternion.identity, tint);
            world.Spawn(swapVfx, to, Quaternion.identity, tint);
            world.Play(swapSound, TeleportEffect.CapsuleCentre(c.Motor));
            if (world.feel) { world.feel.PunchFov(fovPunch); world.feel.AddTrauma(.12f); }
            Feedback(c, true);
        }

        bool TryFindPlayerPlace(FirstPersonMotor motor, Collider[] leaving, Bounds bounds, out Vector3 feet)
        {
            var controller = motor.characterController;
            var settings = PlayerCapsulePlacement.Settings.For(controller.radius + controller.skinWidth, controller.height);
            settings.maxShift = maxShift;
            var colliders = new HashSet<Collider>(leaving);
            // What leaves its place does not block the player.
            return PlayerCapsulePlacement.TryFind(BottomCentre(bounds), Vector3.up, settings, out feet, colliders.Contains);
        }

        /// <summary>Where the bottom of what is swapped goes: the player's feet, nudged if it does not fit there
        /// (<paramref name="fits"/> false: nowhere within <see cref="objectShift"/>, the player's feet are returned).</summary>
        Vector3 ObjectPlace(Bounds bounds, Collider[] ownColliders, Vector3 playerFeet, FirstPersonMotor motor, out bool fits)
        {
            var own = new HashSet<Collider>(ownColliders);
            // The player is leaving this place.
            if (motor && motor.characterController) own.Add(motor.characterController);
            Vector3 extents = bounds.extents * .96f;
            Vector3 best = playerFeet + Vector3.up * .02f;
            float step = .1f;
            for (float d = 0; d <= objectShift + 1e-4f; d += step)
                foreach (var direction in Directions)
                {
                    Vector3 bottom = best + direction * d;
                    var hits = Physics.OverlapBox(bottom + Vector3.up * bounds.extents.y, extents, Quaternion.identity, ~(1 << 2), QueryTriggerInteraction.Ignore);
                    bool blocked = false;
                    foreach (var hit in hits) if (!own.Contains(hit)) { blocked = true; break; }
                    if (!blocked) { fits = true; return bottom; }
                    if (d == 0) break;
                }
            fits = false;
            return best;
        }

        static readonly Vector3[] Directions =
        {
            Vector3.up, Vector3.forward, Vector3.back, Vector3.left, Vector3.right,
            (Vector3.up + Vector3.forward).normalized, (Vector3.up + Vector3.back).normalized,
            (Vector3.up + Vector3.left).normalized, (Vector3.up + Vector3.right).normalized
        };

        static Bounds Bounds(Rigidbody body)
        {
            bool any = false;
            var bounds = new Bounds(body.worldCenterOfMass, Vector3.zero);
            foreach (var part in body.GetComponentsInChildren<Collider>())
            {
                if (!part.enabled || part.isTrigger || part.attachedRigidbody != body) continue;
                if (!any) { bounds = part.bounds; any = true; }
                else bounds.Encapsulate(part.bounds);
            }
            return bounds;
        }

        static Bounds CollidersBounds(Collider[] parts, Vector3 fallback)
        {
            bool any = false;
            var bounds = new Bounds(fallback, Vector3.zero);
            foreach (var part in parts)
            {
                if (!part.enabled || part.isTrigger) continue;
                if (!any) { bounds = part.bounds; any = true; }
                else bounds.Encapsulate(part.bounds);
            }
            return bounds;
        }

        static Vector3 BottomCentre(Bounds bounds) => new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
    }
}
