using System;
using System.Collections.Generic;

namespace Hakaton.Character
{
    /// <summary>
    /// «Пинок» on the PC: every bought step shortens the kick's cooldown (Kayosac, 2026-12-06: «недушный баланс»). A pure
    /// model like <see cref="StaminaUpgrade"/>: the PC pays from the shared wallet, the game save keeps <see cref="Level"/>,
    /// and the game hands <see cref="Cooldown"/> to the player's kick whenever it <see cref="Changed"/>.
    /// </summary>
    public sealed class KickUpgrade
    {
        /// <summary>
        /// The cooldown after each step against the kick's own (Kayosac, 2026-12-06: more steps, 0.3 s at the top):
        /// 2 s » 1.7 » 1.4 » 1.15 » 0.95 » 0.75 » 0.6 » 0.45 » 0.3 s.
        /// </summary>
        public static readonly float[] Factors = { .85f, .7f, .575f, .475f, .375f, .3f, .225f, .15f };
        /// <summary>A gentle climb, the first steps cheaper than stamina (200…) and hearts (250…).</summary>
        public static readonly int[] DefaultPrices = { 150, 300, 500, 750, 1050, 1400, 1800, 2300 };

        readonly int[] prices;

        /// <summary>Seconds between kicks before any step (the kick prefab's cooldown).</summary>
        public float BaseCooldown { get; }
        /// <summary>Steps bought so far (0: the base cooldown).</summary>
        public int Level { get; private set; }
        public int Steps => prices.Length;
        public bool Maxed => Level >= Steps;
        /// <summary>Price of the next step; 0 once maxed.</summary>
        public int Price => PriceAt(Level);
        /// <summary>Seconds between kicks now.</summary>
        public float Cooldown => CooldownAt(Level);
        /// <summary>Seconds between kicks after the next step (the current ones once maxed).</summary>
        public float NextCooldown => CooldownAt(Math.Min(Level + 1, Steps));

        /// <summary>Raised when the level changes (a purchase, the cheat, a loaded save).</summary>
        public event Action Changed;

        public KickUpgrade(float baseCooldown, IReadOnlyList<int> prices = null)
        {
            if (float.IsNaN(baseCooldown) || float.IsInfinity(baseCooldown) || baseCooldown <= 0) throw new ArgumentOutOfRangeException(nameof(baseCooldown));
            prices = prices ?? DefaultPrices;
            int steps = Math.Min(prices.Count, Factors.Length);
            this.prices = new int[steps];
            for (int i = 0; i < steps; i++)
            {
                if (prices[i] < 0) throw new ArgumentOutOfRangeException(nameof(prices), "Prices cannot be negative.");
                this.prices[i] = prices[i];
            }
            BaseCooldown = baseCooldown;
        }

        /// <summary>Price of the step from <paramref name="level"/> to the next one; 0 past the last step.</summary>
        public int PriceAt(int level) => level >= 0 && level < Steps ? prices[level] : 0;
        public float CooldownAt(int level)
        {
            level = Clamp(level);
            return level == 0 ? BaseCooldown : BaseCooldown * Factors[level - 1];
        }

        /// <summary>Takes the next step (the caller has already paid for it). False once maxed.</summary>
        public bool Raise()
        {
            if (Maxed) return false;
            Level++;
            Changed?.Invoke();
            return true;
        }

        /// <summary>Debug/cheat helper: every step for free.</summary>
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
