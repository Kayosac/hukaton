using UnityEngine;

namespace Hakaton.Expeditions.Cards
{
    /// <summary>
    /// A body caught by «Притяжение»: for a moment it is led to a spot by the point of impact, whatever it weighs and
    /// whatever holds it back (ground friction, a creature's legs). Each physics step its flat speed is set to cover what
    /// is left in the time that is left; a short hop at the start takes it off the ground. Lets go on arrival, when the
    /// time is up, or when the body turns kinematic. Runs after the creatures' own steering.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    [DisallowMultipleComponent]
    public sealed class AttractionPull : MonoBehaviour
    {
        /// <summary>Flat speed limit while led, m/s.</summary>
        public const float MaxSpeed = 14;

        Rigidbody body;
        Vector3 target;
        float endsAt;

        /// <summary>
        /// Leads <paramref name="body"/> to <paramref name="shortBy"/> metres before <paramref name="centre"/> (flat) in
        /// <paramref name="seconds"/>. False when it is already that close.
        /// </summary>
        public static bool Lead(Rigidbody body, Vector3 centre, float shortBy, float seconds, float hop)
        {
            if (!body || body.isKinematic || seconds <= 0) return false;
            Vector3 from = body.worldCenterOfMass;
            Vector3 flat = centre - from;
            flat.y = 0;
            float distance = flat.magnitude - shortBy;
            if (distance < .05f) return false;
            var pull = body.GetComponent<AttractionPull>();
            if (!pull) pull = body.gameObject.AddComponent<AttractionPull>();
            pull.body = body;
            pull.target = from + flat / flat.magnitude * distance;
            pull.endsAt = Time.time + seconds;
            pull.enabled = true;
            var velocity = body.linearVelocity;
            if (hop > 0 && body.useGravity) velocity.y = Mathf.Max(velocity.y, hop);
            body.linearVelocity = velocity;
            pull.Steer(Time.fixedDeltaTime);
            return true;
        }

        void FixedUpdate() => Steer(Time.fixedDeltaTime);

        void Steer(float dt)
        {
            if (!body || body.isKinematic) { enabled = false; return; }
            float left = endsAt - Time.time;
            Vector3 to = target - body.worldCenterOfMass;
            to.y = 0;
            if (left <= 0 || to.magnitude < .08f)
            {
                // Arrived: drop most of the flat speed so it does not sail past.
                var v = body.linearVelocity;
                body.linearVelocity = new Vector3(v.x * .3f, v.y, v.z * .3f);
                enabled = false;
                return;
            }
            Vector3 planar = Vector3.ClampMagnitude(to / Mathf.Max(left, dt * 2), MaxSpeed);
            body.linearVelocity = new Vector3(planar.x, body.linearVelocity.y, planar.z);
        }
    }
}
