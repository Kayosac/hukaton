using System.Linq;
using Hakaton.Dungeons;
using Hakaton.Dungeons.Unity;
using Hakaton.Expeditions;
using Hakaton.WorldAssembly.Unity;
using NUnit.Framework;
using UnityEditor;

namespace Hakaton.WorldAssembly.Tests
{
    /// <summary>
    /// While the story sends the player to the anthill (until Delmon's apron is home) every anthill is the small one (one
    /// level, no Queen); after it every one is deep: two or three levels, about half each, the Queen at the bottom
    /// (Kayosac, 2026-12-06).
    /// </summary>
    public sealed class AnthillFirstSmallTests
    {
        const string KitPath = "Assets/Dungeons/Anthill/Anthill Kit.asset";
        const int Seeds = 200;

        [Test]
        public void EveryAnthillIsSmallUntilTheApronIsHomeThenDeepWithTheQueen()
        {
            var kit = AssetDatabase.LoadAssetAtPath<DungeonKit>(KitPath);
            Assert.That(kit, Is.Not.Null);
            bool was = DungeonProgress.AnthillPrizeOpened, home = DungeonProgress.KeepsakeHome;
            try
            {
                DungeonProgress.Restore(true, false);
                Assert.That(DungeonSite.Deep, Is.False, "an opened prize chest is not enough: the apron has to be home");
                for (int seed = 1; seed <= Seeds; seed++)
                {
                    var plan = DungeonGenerator.Generate(seed, kit.Recipe(DungeonSite.Deep));
                    Assert.That(plan.Large, Is.False, $"seed {seed}: large before the apron is home");
                    Assert.That(plan.Levels, Is.EqualTo(1), $"seed {seed}: one level");
                    Assert.That(plan.Rooms.Any(r => r.Shape.Role == RoomRole.Queen), Is.False, $"seed {seed}: no Queen");
                }

                DungeonProgress.NoteKeepsakeHome();
                Assert.That(DungeonSite.Deep, Is.True);
                int three = 0;
                for (int seed = 1; seed <= Seeds; seed++)
                {
                    var plan = DungeonGenerator.Generate(seed, kit.Recipe(DungeonSite.Deep));
                    Assert.That(plan.Large, Is.True, $"seed {seed}: deep after the apron");
                    Assert.That(plan.Levels, Is.InRange(2, 3), $"seed {seed}: two or three levels");
                    if (plan.Levels == 3) three++;
                    Assert.That(plan.Rooms.Count(r => r.Shape.Role == RoomRole.Queen), Is.EqualTo(1), $"seed {seed}: the Queen");
                    Assert.That(plan.Goal.Shape.Role, Is.EqualTo(RoomRole.Queen), $"seed {seed}: at the bottom");
                }
                UnityEngine.Debug.Log($"[Anthill] deep: {three} of {Seeds} go three levels down");
                Assert.That(three, Is.InRange(Seeds * .35, Seeds * .65), "two or three levels, about half each");
            }
            finally { DungeonProgress.Restore(was, home); }
        }

        [Test]
        public void TheSameSeedLaysASmallOrADeepAnthill()
        {
            // The small and the deep anthill of a seed begin alike (the same entrance chamber); the rest is laid apart.
            var kit = AssetDatabase.LoadAssetAtPath<DungeonKit>(KitPath);
            for (int seed = 1; seed <= 60; seed++)
            {
                var small = DungeonGenerator.Generate(seed, kit.Recipe(false));
                var deep = DungeonGenerator.Generate(seed, kit.Recipe(true));
                Assert.That(small.Large, Is.False, $"seed {seed}");
                Assert.That(deep.Large, Is.True, $"seed {seed}");
            }
        }
    }
}
