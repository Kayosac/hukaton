using System.Linq;
using Hakaton.Dungeons.Unity;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

namespace Hakaton.WorldAssembly.Tests
{
    /// <summary>
    /// The Queen's chamber (Kayosac, 2026-12-06: «скучно»; then its dressing closed the enemies' ways): thick with small
    /// props that stop no one (<see cref="PropFootprint.Underfoot"/>), and in three deep anthills at least half of its
    /// floor and a third of the floor behind her bed stays walkable (63% and 43% bare).
    /// </summary>
    public sealed class AnthillQueenChamberTests
    {
        const string KitPath = "Assets/Dungeons/Anthill/Anthill Kit.asset";
        GameObject root;

        [TearDown]
        public void PutBack()
        {
            if (root) Object.DestroyImmediate(root);
        }

        [Test]
        public void ThickWithBroodAndStillOpen([Values(3, 7, 11)] int seed)
        {
            var kit = AssetDatabase.LoadAssetAtPath<DungeonKit>(KitPath);
            root = new GameObject("Queen chamber test anthill");
            root.transform.position = new Vector3(0, -2000, 0);
            var builder = root.AddComponent<DungeonBuilder>();
            builder.kit = kit;
            var plan = builder.Build(seed);
            Assert.That(plan.Boss, Is.Not.Null, "a deep anthill has the Queen");
            var chamber = builder.Chambers[plan.Boss.Index].transform;
            int small = chamber.Find("Props").Cast<Transform>().Count(p => PropFootprint.Underfoot.Any(n => p.name.StartsWith(n)));
            Assert.That(small, Is.GreaterThanOrEqualTo(40), "eggs, nests, fungi and bowls in plenty");

            int all = 0, open = 0, back = 0, backOpen = 0;
            for (float z = -1.5f; z <= 17.5f; z += .5f)
                for (float x = -1.5f; x <= 17.5f; x += .5f)
                {
                    var p = chamber.TransformPoint(new Vector3(x, 0, z));
                    bool walkable = NavMesh.SamplePosition(p, out var hit, .4f, NavMesh.AllAreas) && new Vector2(hit.position.x - p.x, hit.position.z - p.z).magnitude < .2f;
                    all++; if (walkable) open++;
                    if (z >= 11.5f) { back++; if (walkable) backOpen++; }
                }
            Debug.Log($"[Queen chamber] seed {seed}: {small} small props, {100f * open / all:F0}% walkable, behind the bed {100f * backOpen / back:F0}%");
            Assert.That((float)open / all, Is.GreaterThanOrEqualTo(.5f), "the chamber's floor is mostly open");
            Assert.That((float)backOpen / back, Is.GreaterThanOrEqualTo(.33f), "the floor behind the bed is open");
        }
    }
}
