using NUnit.Framework;

namespace Hakaton.Character.Tests
{
    /// <summary>«Пинок» on the PC: four steps take the kick's 2 s cooldown down to 0.8 s.</summary>
    public sealed class KickUpgradeTests
    {
        [Test]
        public void FourStepsTakeTwoSecondsDownToPointEight()
        {
            var upgrade = new KickUpgrade(2);
            Assert.That((upgrade.Level, upgrade.Steps, upgrade.Price, upgrade.Maxed), Is.EqualTo((0, 4, 150, false)));
            float[] expected = { 2, 1.6f, 1.3f, 1, .8f };
            int[] prices = { 150, 400, 750, 1200, 0 };
            for (int level = 0; level <= 4; level++)
            {
                Assert.That(upgrade.Cooldown, Is.EqualTo(expected[level]).Within(1e-4f), "cooldown at step " + level);
                Assert.That(upgrade.Price, Is.EqualTo(prices[level]), "price at step " + level);
                if (level < 4) Assert.That(upgrade.NextCooldown, Is.EqualTo(expected[level + 1]).Within(1e-4f));
                upgrade.Raise();
            }
            Assert.That(upgrade.Maxed, Is.True);
            Assert.That(upgrade.Raise(), Is.False);
        }

        [Test]
        public void ARestoredLevelIsClampedAndAnnounced()
        {
            var upgrade = new KickUpgrade(2);
            int changes = 0;
            upgrade.Changed += () => changes++;
            upgrade.Restore(9);
            Assert.That((upgrade.Level, changes), Is.EqualTo((4, 1)));
            upgrade.Restore(-3);
            Assert.That((upgrade.Level, upgrade.Cooldown), Is.EqualTo((0, 2f)));
        }

        [Test]
        public void DamageGoesTimesTwoThreeFourAndCostsMoreThanTheCooldown()
        {
            var damage = new KickDamageUpgrade();
            var cooldown = new KickUpgrade(2);
            Assert.That((damage.Level, damage.Steps, damage.Multiplier, damage.NextMultiplier), Is.EqualTo((0, 3, 1, 2)));
            for (int level = 0; level < damage.Steps; level++)
                Assert.That(damage.PriceAt(level), Is.GreaterThan(cooldown.PriceAt(level)), "step " + (level + 1) + " dearer than the cooldown's");
            int[] expected = { 1, 2, 3, 4 };
            for (int level = 0; level <= 3; level++)
            {
                Assert.That(damage.Multiplier, Is.EqualTo(expected[level]));
                damage.Raise();
            }
            Assert.That((damage.Maxed, damage.Price, damage.Raise()), Is.EqualTo((true, 0, false)));
        }
    }
}
