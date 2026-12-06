using System.Collections.Generic;
using System.Linq;
using Hakaton.Dungeons;
using Hakaton.Dungeons.Unity;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Hakaton.WorldAssembly.Tests
{
    /// <summary>
    /// The way through a chamber's doorway is clear (Kayosac, 2026-12-06: a prop hanging in a doorway; two roots either
    /// side of it, in the way for nothing): in thirty anthills, small and deep, nothing but the doorway's own collar stands
    /// in the opening or a step either side of it, neither a chamber's prop nor the corridor's dressing.
    /// </summary>
    public sealed class AnthillDoorwaysTests
    {
        const string KitPath = "Assets/Dungeons/Anthill/Anthill Kit.asset";
        GameObject root;

        [TearDown]
        public void PutBack()
        {
            if (root) Object.DestroyImmediate(root);
        }

        [Test]
        public void NothingStandsInADoorway()
        {
            var kit = AssetDatabase.LoadAssetAtPath<DungeonKit>(KitPath);
            Assert.That(kit, Is.Not.Null);
            root = new GameObject("Doorways test anthill");
            root.transform.SetPositionAndRotation(new Vector3(0, -3000, 0), Quaternion.Euler(0, 23, 0));
            var b = root.AddComponent<DungeonBuilder>();
            b.kit = kit;
            var found = new List<string>();
            var buffer = new Collider[64];
            int doors = 0;
            for (int i = 1; i <= 30; i++)
            {
                int seed = 5000 + i * 7919;
                var plan = b.Build(seed, i % 2 == 0);
                Physics.SyncTransforms();
                foreach (var kv in plan.Cells)
                {
                    if (kv.Value.Kind != CellKind.Room) continue;
                    foreach (var d in Dirs.All)
                    {
                        if (!plan.IsDoorway(kv.Key, d)) continue;
                        doors++;
                        var local = DungeonGeometry.Center(kv.Key, kv.Value.Floor) + DungeonGeometry.Offset(d) * (DungeonPlan.CellSize / 2);
                        var rot = b.Built.rotation * Quaternion.LookRotation(DungeonGeometry.Offset(d));
                        var centre = b.Built.TransformPoint(local + Vector3.up * 1.25f);
                        // The opening (2.64 m wide), from the knee to over the head, and a step either side of the collar.
                        var half = new Vector3(.95f, .95f, 1.3f);
                        var seen = new HashSet<Transform>();
                        int k = Physics.OverlapBoxNonAlloc(centre, half, buffer, rot, ~0, QueryTriggerInteraction.Ignore);
                        for (int h = 0; h < k; h++) seen.Add(Top(buffer[h].transform, b));
                        foreach (var r in b.Built.GetComponentsInChildren<Renderer>())
                        {
                            if (!r.enabled || r is ParticleSystemRenderer) continue;
                            var lc = Quaternion.Inverse(rot) * (r.bounds.center - centre);
                            if (Mathf.Abs(lc.x) < half.x && Mathf.Abs(lc.y) < half.y && Mathf.Abs(lc.z) < half.z) seen.Add(Top(r.transform, b));
                        }
                        foreach (var t in seen)
                            if (t && !t.name.StartsWith("AN04_TunnelCollar"))
                                found.Add($"{t.name.Replace("(Clone)", "").Trim()} (seed {seed}, cell {kv.Key.X},{kv.Key.Y} {d})");
                    }
                }
            }
            Debug.Log($"[Anthill doorways] {doors} doorways, {b.DoorwayClearings} chamber props taken out of them; in the way: " +
                      string.Join(", ", found.GroupBy(f => f.Split(' ')[0]).Select(g => $"{g.Key} x{g.Count()}")));
            Assert.That(found, Is.Empty, "in a doorway: " + string.Join("; ", found.Take(12)));
        }

        /// <summary>The thing a collider or renderer belongs to: the child of a cell's group, of the dungeon, or of a chamber's props.</summary>
        static Transform Top(Transform t, DungeonBuilder b)
        {
            while (t.parent && t.parent != b.Built && !b.CellGroups.ContainsValue(t.parent) && !t.parent.GetComponent<ChamberTemplate>() && t.parent.name != "Props") t = t.parent;
            return t;
        }
    }
}
