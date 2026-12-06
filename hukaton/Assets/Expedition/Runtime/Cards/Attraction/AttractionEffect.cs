using System.Collections.Generic;
using Hakaton.Decks.Unity;
using UnityEngine;

namespace Hakaton.Expeditions.Cards
{
    /// <summary>
    /// «Притяжение» (тьма, ранг 2/5). One pull toward the point of impact on every free body in reach (I 3 m, II 4 m,
    /// III 5 m): creatures, allies, the chest mimic, objects and loot. Mass does not matter: each body is thrown on an
    /// short led flight (AttractionPull) that sets it down next to the centre in about half a second, a robot as surely as a twig (only fixed things —
    /// kinematic bodies that are not dormant props — stay). Creatures are knocked off their feet for the flight so their
    /// legs do not cancel it. The player is pulled by the motor's normalized impulse (6 / 9 / 12). A pull, not a hold;
    /// pulled loot is not picked up.
    /// Rules and numbers: tmp/new-cards/cards.md; shared systems: tmp/new-cards/API.md.
    /// </summary>
    public sealed class AttractionEffect : CardEffect, ICardStatLine, ICardArea
    {
        [Header("Board numbers (I / II / III)")]
        [Tooltip("Reach, m: everything free inside is pulled in, whatever it weighs.")]
        public LevelFloat reach = new LevelFloat(3, 4, 5);
        [Tooltip("The player's pull: normalized impulse toward the centre.")]
        public LevelFloat impulse = new LevelFloat(6, 9, 12);

        [Header("Feel")]
        [Tooltip("Upward share of the player's pull so he slides instead of sticking (0 = flat).")]
        [Range(0, 1)] public float lift = .2f;
        [Tooltip("Flight time of a pulled body at the edge / right by the centre, s.")]
        public Vector2 flightSeconds = new Vector2(.6f, .35f);
        [Tooltip("Bodies land this far short of the centre (plus a creature's girth), so they pile round it, m.")]
        [Min(0)] public float landShort = .45f;
        [Tooltip("A pulled creature stays off its feet this long after landing, s.")]
        [Range(0, 2)] public float creatureStagger = .45f;

        /// <summary>The little hop that takes a pulled body off the ground, m/s up.</summary>
        const float Hop = 2.5f;

        static readonly Collider[] Overlaps = new Collider[160];

        public override void Apply(in ImpactContext c)
        {
            var world = c.World;
            float radius = c.At(reach);
            Vector3 centre = c.Point;
            bool meaningful = false;
            if (c.PlayerWithin(radius) && Toward(c.PlayerCentre, centre, out var playerPull))
            {
                world.motor.ApplyNormalizedImpulse(playerPull * c.At(impulse));
                meaningful = true;
            }
            var seen = new HashSet<Rigidbody>();
            int count = Physics.OverlapSphereNonAlloc(centre, radius, Overlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var body = Overlaps[i] ? Overlaps[i].attachedRigidbody : null;
                Overlaps[i] = null;
                if (!body || !seen.Add(body)) continue;
                var loot = body.GetComponent<WorldLoot>();
                if (loot && loot.Available && body.isKinematic)
                {
                    // Finds rest kinematic in the valley: let this one move until the outing ends.
                    body.isKinematic = false;
                    world.RestoreAtOutingEnd(() => { if (body) body.isKinematic = true; });
                }
                // A chest mimic is pulled in and stunned like a creature (shut, it tumbles over and wakes up).
                var mimic = body.GetComponentInParent<ChestMimic>();
                if (mimic && mimic.Alive)
                {
                    Vector3 flat = centre - body.worldCenterOfMass;
                    flat.y = 0;
                    float distance = Mathf.Max(0, flat.magnitude - landShort - .4f);
                    // Its hop goes .16 m per unit of impulse: ask for the hop that ends at the centre.
                    if (distance > .05f) mimic.Hurl(flat.normalized * Mathf.Max(distance, .8f) / .16f * Mathf.Max(.3f, mimic.SizeScale), creatureStagger + .4f);
                    meaningful = true;
                    continue;
                }
                var creature = body.GetComponent<WorldCreature>();
                Vector3 toward = centre - body.worldCenterOfMass;
                toward.y = 0;
                float flight = FlightTime(body, centre, radius);
                if (creature)
                {
                    if (!creature.Alive || body.isKinematic) continue;
                    if (toward.magnitude < landShort + .4f) continue;
                    // Off its feet for the whole flight and a moment after (a burrowed one is torn out), then led in.
                    if (!creature.Blow(toward.normalized + Vector3.up * Hop, flight + creatureStagger, centre)) continue;
                    if (AttractionPull.Lead(body, centre, landShort + .35f, flight, Hop)) meaningful = true;
                    continue;
                }
                if (!PropPhysics.Ready(body) || toward.magnitude < landShort + .05f) continue;
                // What a card's blow breaks breaks here too (a pot shatters instead of flying).
                if (!loot && body.TryGetComponent(out Breakable breakable)
                    && breakable.Hit(toward.magnitude / flight, body.worldCenterOfMass, toward, c.Blow)) { meaningful = true; continue; }
                if (!AttractionPull.Lead(body, centre, landShort, flight, Hop)) continue;
                if (!loot)
                {
                    // Loose things come in tumbling.
                    body.maxAngularVelocity = Mathf.Max(body.maxAngularVelocity, 30);
                    body.AddTorque(Random.onUnitSphere * 6, ForceMode.VelocityChange);
                    if (body.TryGetComponent(out PhysicsProp prop)) prop.Thrown();
                }
                meaningful = true;
            }
            Feedback(c, meaningful);
        }

        float FlightTime(Rigidbody body, Vector3 centre, float radius)
        {
            float distance = Vector3.Distance(body.worldCenterOfMass, centre);
            return Mathf.Lerp(flightSeconds.y, flightSeconds.x, Mathf.Clamp01(distance / Mathf.Max(.1f, radius)));
        }

        bool Toward(Vector3 from, Vector3 to, out Vector3 direction)
        {
            direction = to - from;
            if (direction.sqrMagnitude < .0004f) return false;
            direction = (direction.normalized + Vector3.up * lift).normalized;
            return true;
        }

        public bool TryGetStat(out string label, out LevelFloat values, out string unit)
        {
            label = "Радиус";
            values = reach;
            unit = " м";
            return true;
        }

        bool ICardArea.TryGetArea(CardDefinition definition, int level, Collider target, out float radius)
        {
            radius = reach.At(level);
            return true;
        }

        bool ICardArea.LeavesOutlinedZone => false;
    }
}
