using System;
using System.Collections.Generic;
using Hakaton.Character;
using Hakaton.Decks;
using Hakaton.SpecialItems;
using Hakaton.Trading;

namespace Hakaton.Computer
{
    /// <summary>
    /// One thing the PC can improve, as a row of segments: bought steps are filled. Pressing the row buys the next
    /// step. New improvements are new tracks; the window lays out whatever it is given.
    /// </summary>
    public abstract class PcUpgradeTrack
    {
        public abstract string Title { get; }
        /// <summary>Steps bought so far.</summary>
        public abstract int Step { get; }
        /// <summary>Steps that can be bought in total.</summary>
        public abstract int Steps { get; }
        /// <summary>"3 → 4", or the final value when maxed.</summary>
        public abstract string Values { get; }
        public abstract int Price { get; }
        public bool Maxed => Step >= Steps;
        /// <summary>Buys the next step. Returns an error to show, or null.</summary>
        public abstract string Buy();
        /// <summary>Said after a successful purchase.</summary>
        public abstract string Bought { get; }

        /// <summary>"4 карты", "5 карт": Russian plural for a card count.</summary>
        public static string Cards(int n)
        {
            int last = n % 10, lastTwo = n % 100;
            string word = last == 1 && lastTwo != 11 ? "карта" : last >= 2 && last <= 4 && (lastTwo < 12 || lastTwo > 14) ? "карты" : "карт";
            return n + " " + word;
        }

        // The pixel font has no arrow: » reads as one.
        const string Arrow = " » ";

        /// <summary>"30 с": a whole number of seconds.</summary>
        public static string Seconds(float seconds) => Whole(seconds) + " с";

        static string Whole(float seconds) => ((int)Math.Round(seconds)).ToString();

        /// <summary>"15%": a chance (0..1) as whole percent.</summary>
        public static string Percent(float chance) => ((int)Math.Round(chance * 100)) + "%";

        /// <summary>
        /// The PC's improvements: hand size and the deck limit (deck workshop; the deck limit only from
        /// <see cref="DeckWorkshop.DeckTrackCards"/> cards in the deck or a bought step, and then for good — balance stage 5:
        /// with a deck of a few cards the row is useless), then the shift length when the shop is
        /// given and has upgrades to sell, then the player's stamina when given, the phone's battery once the phone is bought,
        /// then the bulk buyer's chance — only once the player has met him (a surprise until then).
        /// </summary>
        public static IReadOnlyList<PcUpgradeTrack> For(DeckWorkshop model, TradingSession shop = null, StaminaUpgrade stamina = null,
            SpecialItemsHost items = null, HeartsUpgrade hearts = null, KickUpgrade kick = null,
            KickDamageUpgrade kickDamage = null)
        {
            var tracks = new List<PcUpgradeTrack> { new HandTrack(model) };
            if (model.DeckTrackVisible) tracks.Add(new DeckTrack(model));
            if (shop != null && shop.ShiftSteps > 0) tracks.Add(new ShiftTrack(shop));
            if (stamina != null && stamina.Steps > 0) tracks.Add(new StaminaTrack(model, stamina));
            if (hearts != null && hearts.Steps > 0) tracks.Add(new HeartsTrack(model, hearts));
            if (kick != null && kick.Steps > 0) tracks.Add(new KickTrack(model, kick));
            if (kickDamage != null && kickDamage.Steps > 0) tracks.Add(new KickDamageTrack(model, kickDamage));
            if (items && items.phone && items.phone.BatterySteps > 0 && items.Inventory.Owns(PhoneBatteryTrack.PhoneId))
                tracks.Add(new PhoneBatteryTrack(model, items));
            if (shop != null && shop.BulkBuyerMet && shop.BulkBuyerSteps > 0) tracks.Add(new BulkBuyerTrack(shop));
            return tracks;
        }

        sealed class HandTrack : PcUpgradeTrack
        {
            readonly DeckWorkshop model;
            public HandTrack(DeckWorkshop model) => this.model = model;
            public override string Title => "Размер руки";
            public override int Step => model.HandSize - model.Rules.InitialHand;
            public override int Steps => model.Rules.MaxHand - model.Rules.InitialHand;
            public override string Values => Maxed ? Cards(model.HandSize) : model.HandSize + Arrow + (model.HandSize + 1);
            public override int Price => Maxed ? 0 : model.HandPrice;
            public override string Buy() => model.ImproveHand();
            public override string Bought => $"В руке теперь {Cards(model.HandSize)}.";
        }

        sealed class DeckTrack : PcUpgradeTrack
        {
            readonly DeckWorkshop model;
            public DeckTrack(DeckWorkshop model) => this.model = model;
            public override string Title => "Размер колоды";
            public override int Step
            {
                get
                {
                    for (int i = 0; i < model.Rules.DeckSteps; i++)
                        if (model.Rules.DeckLimitAt(i) == model.DeckLimit) return i;
                    return 0;
                }
            }
            public override int Steps => model.Rules.DeckSteps - 1;
            public override string Values => model.DeckAtMaximum ? Cards(model.DeckLimit) : model.DeckLimit + Arrow + model.NextDeckLimit;
            public override int Price => model.DeckLimitPrice;
            public override string Buy() => model.ImproveDeckLimit();
            public override string Bought => $"Колода вмещает {Cards(model.DeckLimit)}, коллекция — {model.CollectionLimit}.";
        }

        sealed class ShiftTrack : PcUpgradeTrack
        {
            readonly TradingSession shop;
            public ShiftTrack(TradingSession shop) => this.shop = shop;
            public override string Title => "Время смены";
            public override int Step => shop.ShiftLevel;
            public override int Steps => shop.ShiftSteps;
            public override string Values => Maxed ? Seconds(shop.ShiftLength) : Whole(shop.ShiftLength) + Arrow + Seconds(shop.NextShiftLength);
            public override int Price => shop.ShiftPrice;
            public override string Buy() => shop.ImproveShift();
            public override string Bought => $"Смена длится {Seconds(shop.ShiftLength)}.";
        }

        /// <summary>«Выносливость»: seconds of sprint (one more pip under the crosshair), paid from the shared wallet.</summary>
        sealed class StaminaTrack : PcUpgradeTrack
        {
            readonly DeckWorkshop model;
            readonly StaminaUpgrade stamina;
            public StaminaTrack(DeckWorkshop model, StaminaUpgrade stamina) { this.model = model; this.stamina = stamina; }
            public override string Title => "Выносливость";
            public override int Step => stamina.Level;
            public override int Steps => stamina.Steps;
            public override string Values => Maxed ? Seconds(stamina.Seconds) : Whole(stamina.Seconds) + Arrow + Seconds(stamina.NextSeconds);
            public override int Price => stamina.Price;
            public override string Buy()
            {
                if (model.IsAway) return "Сначала вернитесь в лавку.";
                if (stamina.Maxed) return "Выносливость уже на пределе.";
                if (!model.Wallet.TrySpend(stamina.Price)) return "Не хватает монет.";
                stamina.Raise();
                return null;
            }
            public override string Bought => $"Бег без передышки: {Seconds(stamina.Seconds)}.";
        }

        /// <summary>«Сердца»: one more whole heart on every outing, paid from the shared wallet.</summary>
        sealed class HeartsTrack : PcUpgradeTrack
        {
            readonly DeckWorkshop model;
            readonly HeartsUpgrade hearts;
            public HeartsTrack(DeckWorkshop model, HeartsUpgrade hearts) { this.model = model; this.hearts = hearts; }
            public override string Title => "Сердца";
            public override int Step => hearts.Level;
            public override int Steps => hearts.Steps;
            public override string Values => Maxed ? Hearts(hearts.Hearts) : hearts.Hearts + Arrow + Hearts(hearts.NextHearts);
            public override int Price => hearts.Price;
            public override string Buy()
            {
                if (model.IsAway) return "Сначала вернитесь в лавку.";
                if (hearts.Maxed) return "Сердец уже максимум.";
                if (!model.Wallet.TrySpend(hearts.Price)) return "Не хватает монет.";
                hearts.Raise();
                return null;
            }
            public override string Bought => $"На вылазке теперь {Hearts(hearts.Hearts)}.";
        }

        /// <summary>«Пинок»: the kick's cooldown on outings (<see cref="KickUpgrade"/>).</summary>
        sealed class KickTrack : PcUpgradeTrack
        {
            readonly DeckWorkshop model;
            readonly KickUpgrade kick;
            public KickTrack(DeckWorkshop model, KickUpgrade kick) { this.model = model; this.kick = kick; }
            public override string Title => "Перезарядка пинка";
            public override int Step => kick.Level;
            public override int Steps => kick.Steps;
            public override string Values => Maxed ? Tenths(kick.Cooldown) + " с" : Tenths(kick.Cooldown) + Arrow + Tenths(kick.NextCooldown) + " с";
            public override int Price => kick.Price;
            public override string Buy()
            {
                if (model.IsAway) return "Сначала вернитесь в лавку.";
                if (kick.Maxed) return "Пинок уже быстрее некуда.";
                if (!model.Wallet.TrySpend(kick.Price)) return "Не хватает монет.";
                kick.Raise();
                return null;
            }
            public override string Bought => $"Пинок перезаряжается за {Tenths(kick.Cooldown)} с.";
        }

        /// <summary>«Урон пинка»: ×2, ×3, ×4 the kick's damage (<see cref="KickDamageUpgrade"/>).</summary>
        sealed class KickDamageTrack : PcUpgradeTrack
        {
            readonly DeckWorkshop model;
            readonly KickDamageUpgrade damage;
            public KickDamageTrack(DeckWorkshop model, KickDamageUpgrade damage) { this.model = model; this.damage = damage; }
            public override string Title => "Урон пинка";
            public override int Step => damage.Level;
            public override int Steps => damage.Steps;
            public override string Values => Maxed ? "×" + damage.Multiplier : "×" + damage.Multiplier + Arrow + "×" + damage.NextMultiplier;
            public override int Price => damage.Price;
            public override string Buy()
            {
                if (model.IsAway) return "Сначала вернитесь в лавку.";
                if (damage.Maxed) return "Пинок уже бьёт в полную силу.";
                if (!model.Wallet.TrySpend(damage.Price)) return "Не хватает монет.";
                damage.Raise();
                return null;
            }
            public override string Bought => $"Пинок теперь бьёт ×{damage.Multiplier}.";
        }

        /// <summary>"1,6" (a comma in Russian, a point otherwise), "2": seconds to a tenth.</summary>
        public static string Tenths(float seconds)
        {
            string text = (Math.Round(seconds * 10) / 10).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            return Hakaton.Localization.Loc.IsRussian ? text.Replace('.', ',') : text;
        }

        /// <summary>"5 сердец", "1 сердце", "3 сердца".</summary>
        public static string Hearts(int n)
        {
            int last = n % 10, lastTwo = n % 100;
            string word = last == 1 && lastTwo != 11 ? "сердце" : last >= 2 && last <= 4 && (lastTwo < 12 || lastTwo > 14) ? "сердца" : "сердец";
            return n + " " + word;
        }

        /// <summary>«Батарея телефона»: spins per outing of the phone's one-armed bandit, paid from the shared wallet.</summary>
        sealed class PhoneBatteryTrack : PcUpgradeTrack
        {
            public const string PhoneId = "phone";
            readonly DeckWorkshop model;
            readonly SpecialItemsHost items;
            public PhoneBatteryTrack(DeckWorkshop model, SpecialItemsHost items) { this.model = model; this.items = items; }
            PhoneSettings Phone => items.phone;
            int Level => items.Inventory.PhoneBatteryLevel;
            public override string Title => "Батарея телефона";
            public override int Step => Math.Min(Level, Steps);
            public override int Steps => Phone.BatterySteps;
            public override string Values => Maxed ? Spins(Phone.SpinsAt(Level)) : Phone.SpinsAt(Level) + Arrow + Spins(Phone.SpinsAt(Level + 1));
            public override int Price => Phone.BatteryPriceAt(Level);
            public override string Buy()
            {
                if (model.IsAway) return "Сначала вернитесь в лавку.";
                if (Maxed) return "Батарея уже на пределе.";
                if (!model.Wallet.TrySpend(Price)) return "Не хватает монет.";
                items.Inventory.SetPhoneBattery(Level + 1);
                return null;
            }
            public override string Bought => $"Телефон держит {Spins(Phone.SpinsAt(Level))} за вылазку.";
        }

        /// <summary>"10 спинов", "1 спин", "3 спина".</summary>
        public static string Spins(int n)
        {
            int last = n % 10, lastTwo = n % 100;
            string word = last == 1 && lastTwo != 11 ? "спин" : last >= 2 && last <= 4 && (lastTwo < 12 || lastTwo > 14) ? "спина" : "спинов";
            return n + " " + word;
        }

        sealed class BulkBuyerTrack : PcUpgradeTrack
        {
            readonly TradingSession shop;
            public BulkBuyerTrack(TradingSession shop) => this.shop = shop;
            public override string Title => "Скупщик";
            public override int Step => shop.BulkBuyerLevel;
            public override int Steps => shop.BulkBuyerSteps;
            public override string Values => Maxed ? Percent(shop.BulkBuyerChance)
                : Percent(shop.BulkBuyerChance) + Arrow + Percent(shop.NextBulkBuyerChance);
            public override int Price => shop.BulkBuyerUpgradePrice;
            public override string Buy() => shop.ImproveBulkBuyer();
            public override string Bought => $"Скупщик заходит чаще: {Percent(shop.BulkBuyerChance)}.";
        }
    }
}
