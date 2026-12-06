using System;
using Hakaton.WorldAssembly.Unity;
using NUnit.Framework;
using UnityEngine;

namespace Hakaton.WorldAssembly.Tests
{
    /// <summary>
    /// Just past the calm start anthills are likelier (<see cref="WorldRules.NearDungeonChance"/>): whichever way the
    /// player first walks out, one stands not far off, so the first is met well before the demo's end.
    /// </summary>
    public sealed class AnthillNearStartTests
    {
        const int Worlds = 40;
        const double Reach = 360;

        [Test]
        public void AnAnthillStandsNotFarWhicheverWayThePlayerWalks()
        {
            var rules = new WorldRules();
            Assert.That(rules.NearDungeonChance, Is.GreaterThan(rules.DungeonChance[1]), "likelier just past ring 0");
            var (covered, worst) = Survey(rules, "later outings");
            Assert.That(covered, Is.GreaterThanOrEqualTo(.75), "most directions out of the start have an anthill within reach");
            Assert.That(worst, Is.GreaterThanOrEqualTo(4), "every world has anthills in at least half the directions");
        }

        [Test]
        public void TheLongerTheSearchTheThickerTheyStand()
        {
            var plain = new WorldRules();
            Assert.That(plain.HuntChanceAt(-1), Is.EqualTo(plain.NearDungeonChance), "no search: the world's own chance");
            Assert.That(plain.HuntChanceAt(0), Is.EqualTo(plain.NearDungeonChance), "a quick player searches as usual");
            double before = 0, coveredBefore = 0;
            for (int outing = 0; outing < plain.HuntDungeonChance.Length + 1; outing++)
            {
                double chance = plain.HuntChanceAt(outing);
                Assert.That(chance, Is.GreaterThanOrEqualTo(before), "never thinner as the search goes on");
                before = chance;
                var rules = new WorldRules { NearDungeonChance = chance };
                var (covered, _) = Survey(rules, $"search outing {outing + 1} (chance {chance:0.00})");
                Assert.That(covered, Is.GreaterThanOrEqualTo(coveredBefore - .03));
                coveredBefore = covered;
            }
            var last = new WorldRules { NearDungeonChance = plain.HuntChanceAt(99) };
            var (coveredLast, worstLast) = Survey(last, "a long search");
            Assert.That(coveredLast, Is.GreaterThanOrEqualTo(.95), "in the end nearly every direction out of the start has an anthill within reach");
            Assert.That(worstLast, Is.GreaterThanOrEqualTo(6));
            Assert.That(plain.HuntChanceAt(99), Is.LessThanOrEqualTo(.2), "never thicker than the old first-time exception: not one at every step");
        }

        static (double covered, int worst) Survey(WorldRules rules, string what)
        {
            int sectors = 0, count = 0, worst = 8;
            int reach = (int)Math.Ceiling(Reach / rules.ChunkSize);
            for (int seed = 1; seed <= Worlds; seed++)
            {
                var map = new WorldMap(seed, rules);
                var has = new bool[8];
                for (int x = -reach; x <= reach; x++)
                    for (int y = -reach; y <= reach; y++)
                    {
                        if (Math.Sqrt(x * x + y * y) * rules.ChunkSize > Reach) continue;
                        if (map.Chunk(x, y).Event != WorldEvents.Dungeon) continue;
                        count++;
                        has[(int)Math.Floor((Math.Atan2(y, x) + Math.PI) / (Math.PI / 4)) & 7] = true;
                    }
                int n = 0;
                foreach (var h in has) if (h) n++;
                sectors += n;
                worst = Math.Min(worst, n);
            }
            double covered = sectors / (8.0 * Worlds);
            Debug.Log($"[World] {what}: anthills within {Reach} m: {count / (double)Worlds:0.0} a world; of 8 directions {covered:P0} have one (worst world {worst})");
            return (covered, worst);
        }
    }
}
