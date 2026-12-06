using System;
using System.Collections.Generic;

namespace Hakaton.Character
{
    /// <summary>
    /// «Урон пинка» on the PC (Kayosac, 2026-12-06): three steps, ×2, ×3, ×4 the kick's damage, each dearer than the
    /// matching step of <see cref="KickUpgrade"/>. A pure model: the PC pays from the shared wallet, the game save keeps
    /// <see cref="Level"/>, and the game hands <see cref="Multiplier"/> to the kick's rules whenever it <see cref="Changed"/>.
    /// </summary>
    public sealed class KickDamageUpgrade
    {
        /// <summary>The damage multiplier after each step.</summary>
        public static readonly int[] Multipliers = { 2, 3, 4 };
        public static readonly int[] DefaultPrices = { 500, 1100, 2000 };

        readonly int[] prices;

        public int Level { get; private set; }
        public int Steps => prices.Length;
        public bool Maxed => Level >= Steps;
        /// <summary>Price of the next step; 0 once maxed.</summary>
        public int Price => PriceAt(Level);
        /// <summary>The kick's damage multiplier now (1 before any step).</summary>
        public int Multiplier => MultiplierAt(Level);
        /// <summary>The multiplier after the next step (the current one once maxed).</summary>
        public int NextMultiplier => MultiplierAt(Math.Min(Level + 1, Steps));

        /// <summary>Raised when the level changes (a purchase, the cheat, a loaded save).</summary>
        public event Action Changed;

        public KickDamageUpgrade(IReadOnlyList<int> prices = null)
        {
            prices = prices ?? DefaultPrices;
            int steps = Math.Min(prices.Count, Multipliers.Length);
            this.prices = new int[steps];
            for (int i = 0; i < steps; i++)
            {
                if (prices[i] < 0) throw new ArgumentOutOfRangeException(nameof(prices), "Prices cannot be negative.");
                this.prices[i] = prices[i];
            }
        }

        public int PriceAt(int level) => level >= 0 && level < Steps ? prices[level] : 0;
        public int MultiplierAt(int level)
        {
            level = Clamp(level);
            return level == 0 ? 1 : Multipliers[level - 1];
        }

        public bool Raise()
        {
            if (Maxed) return false;
            Level++;
            Changed?.Invoke();
            return true;
        }

        public bool Maximize()
        {
            if (Maxed) return false;
            Level = Steps;
            Changed?.Invoke();
            return true;
        }

        /// <summary>A saved level, clamped to the steps there are now.</summary>
        public void Restore(int level)
        {
            level = Clamp(level);
            if (level == Level) return;
            Level = level;
            Changed?.Invoke();
        }

        int Clamp(int level) => Math.Max(0, Math.Min(level, Steps));
    }
}
