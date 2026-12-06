using System.Linq;
using Hakaton.Dungeons;
using Hakaton.Dungeons.Unity;
using NUnit.Framework;
using UnityEditor;

namespace Hakaton.WorldAssembly.Tests
{
    /// <summary>
    /// Acid larvae live in every anthill, not only in the nursery of a large one by the Queen (Kayosac, 2026-12-06:
    /// «личинки кислотные вообще не появляются»): the small anthill's own rooms hold some, about one or two a visit.
    /// </summary>
    public sealed class AnthillLarvaeTests
    {
        const string KitPath = "Assets/Dungeons/Anthill/Anthill Kit.asset";

        [Test]
        public void TheSmallAnthillHasLarvaeOfItsOwn()
        {
            var kit = AssetDatabase.LoadAssetAtPath<DungeonKit>(KitPath);
            Assert.That(kit, Is.Not.Null);
            var recipe = new DungeonRecipe();
            var larvae = kit.garrison.Where(g => g.creature && g.creature.name == "BubbleLarva").ToList();
            Assert.That(larvae.Any(g => g.role == RoomRole.Nursery), Is.True, "the nursery keeps its larvae");
            // Expected larvae in a small anthill: its path once each, a branch at its chance.
            double expected = 0;
            foreach (var g in larvae)
            {
                double rooms = recipe.SmallPath.Count(r => r == g.role) + recipe.SmallBranches.Count(r => r == g.role) * recipe.SmallBranchChance;
                expected += rooms * g.chance * (g.count.x + g.count.y) / 2.0;
            }
            Assert.That(expected, Is.InRange(.8, 2.5), "larvae in a small anthill, on average");
        }
    }
}
