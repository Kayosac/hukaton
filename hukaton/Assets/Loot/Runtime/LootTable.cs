using System;
using System.Collections.Generic;
using UnityEngine;

namespace Hakaton.Loot
{
    /// <summary>One row of a drop table: the item, its chance per roll and how many copies drop.</summary>
    [Serializable]
    public sealed class LootDrop
    {
        public LootItem item;
        [Tooltip("Шанс выпасть за один бросок, от 0 до 1 (0.25 = каждый четвёртый раз).")]
        [Range(0, 1)] public float chance = 1;
        [Tooltip("Сколько копий выпадает, если строка сработала: от и до включительно.")]
        [Min(1)] public int min = 1;
        [Min(1)] public int max = 1;

        public int MinCount => Mathf.Max(1, min);
        public int MaxCount => Mathf.Max(MinCount, max);
    }

    /// <summary>
    /// What a creature (or anything else) leaves behind. Every row is rolled on its own, so several items can drop
    /// at once. With <see cref="atLeastOne"/>, <see cref="minimumDrops"/> copies are picked with the chances as weights
    /// when ordinary rolls produced fewer. Copies may repeat; distinct item kinds are not required.
    /// </summary>
    [Serializable]
    public sealed class LootTable
    {
        [Tooltip("Если обычные броски дали меньше minimumDrops — добрать копии (строки с большим шансом выпадают чаще).")]
        public bool atLeastOne = true;
        [Tooltip("Минимум копий при включённом atLeastOne. 1 сохраняет прежнее поведение; копии могут повторяться.")]
        [Min(1)] public int minimumDrops = 1;
        public LootDrop[] entries = new LootDrop[0];

        public bool IsEmpty
        {
            get
            {
                if (entries != null) foreach (var entry in entries) if (entry != null && entry.item) return false;
                return true;
            }
        }

        /// <summary>Rolls the table with Unity's random and appends one item per dropped copy.</summary>
        public void Roll(List<LootItem> into) => Roll(() => UnityEngine.Random.value, into);

        /// <summary>Rolls the table; <paramref name="next"/> returns uniform values in [0, 1].</summary>
        public void Roll(Func<float> next, List<LootItem> into)
        {
            if (entries == null || into == null || next == null) return;
            int before = into.Count;
            foreach (var entry in entries)
            {
                if (entry == null || !entry.item || entry.chance <= 0) continue;
                if (entry.chance < 1 && next() >= entry.chance) continue;
                Add(entry, next, into);
            }
            int required = before + Mathf.Max(1, minimumDrops);
            if (!atLeastOne || into.Count >= required) return;
            float total = 0;
            int valid = 0;
            foreach (var entry in entries)
                if (entry != null && entry.item) { total += Mathf.Max(0, entry.chance); valid++; }
            if (valid == 0) return;
            while (into.Count < required)
            {
                float pick = next() * (total > 0 ? total : valid);
                LootDrop chosen = null;
                foreach (var entry in entries)
                {
                    if (entry == null || !entry.item) continue;
                    chosen = entry;
                    pick -= total > 0 ? Mathf.Max(0, entry.chance) : 1;
                    if (pick < 0) break;
                }
                Add(chosen, next, into);
            }
        }

        /// <summary>
        /// The exact chance that one roll of the table (<see cref="Roll(Func{float}, List{LootItem})"/>) leaves at least one
        /// <paramref name="item"/>, the <see cref="atLeastOne"/> top-up included: every row is followed through failing and
        /// through each copy count, then the top-up picks. For what players are told (the PC's «Справочник»), so it follows
        /// any change of the tables by itself.
        /// </summary>
        public float ChanceOf(LootItem item)
        {
            if (!item || entries == null) return 0;
            var rows = new List<LootDrop>();
            foreach (var entry in entries) if (entry != null && entry.item) rows.Add(entry);
            if (rows.Count == 0) return 0;
            int required = Mathf.Max(1, minimumDrops);
            float weights = 0;
            foreach (var row in rows) weights += Mathf.Max(0, row.chance);
            double TopUp(int count)
            {
                if (!atLeastOne || count >= required) return 0;
                double sum = 0;
                foreach (var row in rows)
                {
                    double pick = weights > 0 ? Mathf.Max(0, row.chance) / weights : 1.0 / rows.Count;
                    if (pick <= 0) continue;
                    if (row.item == item) { sum += pick; continue; }
                    int spread = row.MaxCount - row.MinCount + 1;
                    double rest = 0;
                    for (int c = row.MinCount; c <= row.MaxCount; c++) rest += TopUp(count + c) / spread;
                    sum += pick * rest;
                }
                return sum;
            }
            double Rows(int index, int count, bool found)
            {
                if (found) return 1;
                if (index == rows.Count) return TopUp(count);
                var row = rows[index];
                double hit = row.chance <= 0 ? 0 : Math.Min(1, row.chance);
                double result = hit < 1 ? (1 - hit) * Rows(index + 1, count, false) : 0;
                if (hit <= 0) return result;
                if (row.item == item) return result + hit;
                int spread = row.MaxCount - row.MinCount + 1;
                for (int c = row.MinCount; c <= row.MaxCount; c++) result += hit / spread * Rows(index + 1, count + c, false);
                return result;
            }
            return (float)Rows(0, 0, false);
        }

        static void Add(LootDrop entry, Func<float> next, List<LootItem> into)
        {
            int spread = entry.MaxCount - entry.MinCount;
            int count = entry.MinCount + (spread > 0 ? Mathf.Min(spread, (int)(next() * (spread + 1))) : 0);
            for (int i = 0; i < count; i++) into.Add(entry.item);
        }
    }
}
