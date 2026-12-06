using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Hakaton.WorldAssembly.Tests
{
    /// <summary>
    /// No two anthills stand nearer than <see cref="WorldRules.MinDungeonSpacing"/> (Kayosac, 2026-12-06: a tester often
    /// met two facing each other), and which one gives way does not depend on which chunk the world planned first.
    /// </summary>
    public sealed class AnthillSpacingTests
    {
        [Test]
        public void NoTwoAnthillsStandTooNear([Values(.09, .2)] double chance)
        {
            var rules = new WorldRules { NearDungeonChance = chance };
            const double reach = 400;
            int r = (int)Math.Ceiling(reach / rules.ChunkSize);
            for (int seed = 1; seed <= 20; seed++)
            {
                var map = new WorldMap(seed, rules);
                var found = new List<ChunkCoord>();
                for (int x = -r; x <= r; x++)
                    for (int y = -r; y <= r; y++)
                        if (map.Chunk(x, y).Event == WorldEvents.Dungeon) found.Add(new ChunkCoord(x, y));
                for (int i = 0; i < found.Count; i++)
                    for (int j = i + 1; j < found.Count; j++)
                    {
                        double dx = found[i].X - found[j].X, dy = found[i].Y - found[j].Y;
                        double d = Math.Sqrt(dx * dx + dy * dy) * rules.ChunkSize;
                        Assert.That(d, Is.GreaterThanOrEqualTo(rules.MinDungeonSpacing), $"seed {seed}: {found[i]} and {found[j]}");
                    }
            }
        }

        [Test]
        public void TheSameAnthillsWhicheverChunkIsPlannedFirst()
        {
            var rules = new WorldRules { NearDungeonChance = .2 };
            const int r = 22;
            for (int seed = 1; seed <= 6; seed++)
            {
                var inward = new WorldMap(seed, rules);
                var outward = new WorldMap(seed, rules);
                var a = new HashSet<ChunkCoord>();
                var b = new HashSet<ChunkCoord>();
                for (int x = r; x >= -r; x--)
                    for (int y = r; y >= -r; y--)
                        if (inward.Chunk(x, y).Event == WorldEvents.Dungeon) a.Add(new ChunkCoord(x, y));
                for (int x = -r; x <= r; x++)
                    for (int y = -r; y <= r; y++)
                        if (outward.Chunk(x, y).Event == WorldEvents.Dungeon) b.Add(new ChunkCoord(x, y));
                Assert.That(a.SetEquals(b), $"seed {seed}");
            }
        }
    }
}
