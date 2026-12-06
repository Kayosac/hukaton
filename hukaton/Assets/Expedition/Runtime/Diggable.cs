using System.Collections.Generic;
using UnityEngine;

namespace Hakaton.Expeditions
{
    /// <summary>
    /// Loose earth across a way (a dungeon's rubble plug) that is taken apart blow by blow: the player's boot
    /// (<see cref="PlayerKick"/>) and a recruited worker ant (<see cref="WorldCreature.digs"/>) each take a share off, and
    /// it visibly sinks until the way is open.
    /// </summary>
    public interface IDiggable
    {
        bool Open { get; }
        /// <summary>Its middle, at about chest height.</summary>
        Vector3 Middle { get; }
        /// <summary>Where a digger stands to dig at it, on the side of <paramref name="from"/>.</summary>
        Vector3 DigSpot(Vector3 from);
        /// <summary>The boot's blow. True when it took something off.</summary>
        bool Kicked(Vector3 point, Vector3 direction);
        /// <summary>A digger's blow.</summary>
        void Dug(WorldCreature by);
    }

    /// <summary>The diggable things standing now (they add and remove themselves).</summary>
    public static class Diggables
    {
        public static readonly List<IDiggable> All = new List<IDiggable>();
    }
}
