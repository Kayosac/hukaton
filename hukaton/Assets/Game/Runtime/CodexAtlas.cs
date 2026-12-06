using System;
using System.Collections.Generic;
using System.Linq;
using Hakaton.Computer;
using Hakaton.Dungeons.Unity;
using Hakaton.Expeditions;
using Hakaton.Loot;
using Hakaton.WorldAssembly;
using Hakaton.WorldAssembly.Unity;
using UnityEngine;

namespace Hakaton.Game
{
    /// <summary>
    /// Where every item comes from, for the PC's «Справочник», read from the game itself when it is first asked: the
    /// drop tables of the creatures (prefabs of the endless world, the anthill's garrison, the creatures standing on the
    /// ready-made location), the pools of the finds, the breakable containers and the chests' bonus tables. Where a
    /// creature lives comes from the endless world's themes (<see cref="CreatureThemes.Homes"/>) and the pit ambushes.
    /// Chances are exact (<see cref="LootTable.ChanceOf"/>, <see cref="LootPool.Chances"/>), so the book never drifts
    /// from the balance. Names stay Russian here; the window translates them.
    /// </summary>
    public sealed class CodexAtlas : IPcCodexAtlas
    {
        const string AnthillName = "Муравейник";
        const string AmbushSpot = "засада в кратере";
        const string UnderwaterSpot = "под водой";
        const string KeepsakeNote = "Пока его не принесли в лавку.";

        /// <summary>Russian names of the endless world's themes (kinds of places): what a creature's «where» lists.</summary>
        static readonly Dictionary<string, string> ThemeNames = new Dictionary<string, string>
        {
            ["apiary"] = "пасека", ["farm"] = "ферма", ["camp"] = "стоянка", ["ruins"] = "руины", ["grove"] = "роща",
            ["hollow"] = "лощина", ["pond"] = "пруд", ["knoll"] = "пригорок", ["rocks"] = "скалы", ["maze"] = "лабиринт",
            ["forest"] = "лес", ["river"] = "река", ["canyon"] = "ущелье", ["plateau"] = "плато", ["summit"] = "вершина",
            ["fort"] = "форт", ["crater"] = "кратер", ["watchhill"] = "сторожевой холм", ["beeyard"] = "пасечный двор",
            ["village"] = "деревня", ["stone-forest"] = "каменный лес", ["mesa"] = "столовая гора", ["sinkhole"] = "провал",
            ["lake"] = "озеро", ["flooded-village"] = "затопленная деревня", ["swamp"] = "болото", ["giant-log"] = "огромное бревно",
        };
        const string RottenSwamp = "гнилая топь";

        /// <summary>The endless world's find roles, as the player knows them.</summary>
        static readonly Dictionary<string, string> FindNames = new Dictionary<string, string>
        {
            ["find"] = "Обычная находка", ["find-hard"] = "Ценная находка", ["crystal"] = "Кристалл",
        };
        const string PlainFind = "Находка";

        /// <summary>Breakable kinds by asset name (only those that may hold an item need one).</summary>
        static readonly Dictionary<string, string> ContainerNames = new Dictionary<string, string>
        {
            ["Crate"] = "Ящик", ["Clay pot"] = "Глиняный горшок", ["Bottle"] = "Бутылка", ["Pumpkin"] = "Тыква",
            ["Beehive"] = "Улей", ["Lantern"] = "Фонарь",
        };

        readonly ExpeditionWorld expedition;
        Dictionary<string, List<PcCodexSource>> byItem;
        static readonly List<PcCodexSource> None = new List<PcCodexSource>();

        public CodexAtlas(ExpeditionWorld expedition) { this.expedition = expedition; }

        /// <summary>The anthill prize chest's keepsake (the previous owner's apron), for saves from before the book.</summary>
        public LootItem Keepsake
        {
            get
            {
                if (byItem == null) SafeBuild();
                return keepsake;
            }
        }
        LootItem keepsake;

        public IReadOnlyList<PcCodexSource> SourcesOf(string itemId)
        {
            if (byItem == null) SafeBuild();
            return itemId != null && byItem.TryGetValue(itemId, out var list) ? list : None;
        }

        /// <summary>Forget what was read (the tables changed under a running game: tests, the editor).</summary>
        public void Forget() => byItem = null;

        // ---------- reading the game ----------

        /// <summary>A creature kind with its own table (the same name with another table is another line).</summary>
        sealed class CreatureKind
        {
            public string name;
            public LootTable table;
            public readonly Dictionary<string, PcCodexPlace> places = new Dictionary<string, PcCodexPlace>();
        }

        sealed class Holder
        {
            public PcCodexSourceKind kind;
            public string title;
            public Func<LootItem, float> chance;
            public Func<LootItem, LootDrop> row;
            public IEnumerable<LootItem> items;
            public string note;
            public readonly Dictionary<string, PcCodexPlace> places = new Dictionary<string, PcCodexPlace>();
        }

        readonly Dictionary<string, CreatureKind> creatures = new Dictionary<string, CreatureKind>();
        readonly Dictionary<string, Holder> holders = new Dictionary<string, Holder>();

        /// <summary>A table the reading does not expect must not take the PC down: the book is just emptier.</summary>
        void SafeBuild()
        {
            try { Build(); }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                byItem ??= new Dictionary<string, List<PcCodexSource>>(StringComparer.Ordinal);
            }
        }

        void Build()
        {
            byItem = new Dictionary<string, List<PcCodexSource>>(StringComparer.Ordinal);
            creatures.Clear();
            holders.Clear();
            if (!expedition) return;
            var streamer = expedition.outingWorld as WorldStreamer;
            var content = streamer ? streamer.content : null;
            string endless = expedition.PlaceName(OutingPlace.Endless);
            var ready = expedition.readyWorld;
            string readyName = ready ? ready.placeName : null;

            // Creatures of the endless world, by theme and ring; the pit ambushes add their own.
            if (content)
                foreach (var entry in content.creatures)
                {
                    if (entry.prefabs == null) continue;
                    var spots = new List<string>();
                    int ring = 3;
                    foreach (var (theme, at) in CreatureThemes.Homes(entry.role))
                    {
                        string spot = CreatureThemes.IsSwampTheme(theme) && theme != "swamp" && theme != "flooded-village" ? RottenSwamp
                            : ThemeNames.TryGetValue(theme, out var named) ? named : null;
                        if (spot != null && !spots.Contains(spot)) spots.Add(spot);
                        ring = Math.Min(ring, at);
                    }
                    if (CraterPit.AmbushNear.Contains(entry.role)) { spots.Add(AmbushSpot); ring = 0; }
                    else if (CraterPit.AmbushFar.Contains(entry.role)) { spots.Add(AmbushSpot); ring = Math.Min(ring, 1); }
                    if (spots.Count == 0) continue;
                    foreach (var prefab in entry.prefabs) AddCreature(prefab, endless, spots, ring);
                }
            // The anthill's garrison.
            var kit = content ? content.anthillKit : null;
            if (kit)
                foreach (var post in kit.garrison)
                    if (post.creature) AddCreature(post.creature.GetComponent<WorldCreature>(), AnthillName, null, -1);
            // The ready-made location's own creatures (their tables may differ from the prefabs').
            if (ready)
            {
                var standing = ready.creatures.Count > 0 ? ready.creatures : ready.GetComponentsInChildren<WorldCreature>(true).ToList();
                foreach (var creature in standing) AddCreature(creature, readyName, null, -1);
            }

            // Finds: the endless world's roles, the ready-made location's spots.
            var poolNames = new Dictionary<LootPool, string>();
            if (content)
                foreach (var role in content.loot)
                {
                    if (!role.prefab) continue;
                    string title = FindNames.TryGetValue(role.id, out var named) ? named : PlainFind;
                    if (role.prefab.pool && !poolNames.ContainsKey(role.prefab.pool)) poolNames.Add(role.prefab.pool, title);
                    AddFind(role.prefab, title, endless, null);
                }
            if (ready)
            {
                var finds = ready.finds.Count > 0 ? ready.finds : ready.GetComponentsInChildren<WorldLoot>(true).ToList();
                foreach (var find in finds)
                    if (find) AddFind(find, find.pool && poolNames.TryGetValue(find.pool, out var t) ? t : PlainFind, readyName, null);
            }

            // Containers that may hold an item.
            if (ready)
                foreach (var breakable in ready.GetComponentsInChildren<Breakable>(true)) AddContainer(breakable.kind, readyName, null);
            if (streamer && streamer.catalog)
            {
                var kinds = new HashSet<BreakableKind>();
                foreach (var chunk in streamer.catalog.entries)
                    if (chunk.prefab)
                        foreach (var breakable in chunk.prefab.GetComponentsInChildren<Breakable>(true))
                            if (breakable.kind && breakable.kind.items && breakable.kind.itemChance > 0) kinds.Add(breakable.kind);
                foreach (var kind in kinds) AddContainer(kind, endless, null);
            }
            if (kit) foreach (var prop in kit.breakables) AddContainer(prop.kind as BreakableKind, AnthillName, null);

            // Chests with something besides coins.
            if (kit)
            {
                foreach (var chest in new[] { kit.prizeChest, kit.sideChest, kit.stashChest })
                    if (chest) AddChest(chest.GetComponent<TreasureChest>(), AnthillName, null);
            }
            if (content)
            {
                foreach (var table in content.chestTables) AddChests(table, endless, null);
                foreach (var table in content.sunkenTables) AddChests(table, endless, UnderwaterSpot);
            }
            if (ready) foreach (var site in ready.chestSites) if (site) AddChests(site.table, readyName, null);

            // Into lines per item.
            foreach (var kind in creatures.Values)
                foreach (var item in kind.table.entries.Where(e => e != null && e.item).Select(e => e.item).Distinct())
                {
                    float chance = kind.table.ChanceOf(item);
                    if (chance <= 0) continue;
                    var source = new PcCodexSource { Kind = PcCodexSourceKind.Creature, Title = kind.name, Chance = chance };
                    var rows = kind.table.entries.Where(e => e != null && e.item == item).ToList();
                    if (rows.Count == 1) { source.MinCount = rows[0].MinCount; source.MaxCount = rows[0].MaxCount; }
                    source.Places.AddRange(kind.places.Values);
                    Add(item, source);
                }
            foreach (var holder in holders.Values)
                foreach (var item in holder.items.Distinct())
                {
                    float chance = holder.chance(item);
                    if (chance <= 0) continue;
                    var source = new PcCodexSource { Kind = holder.kind, Title = holder.title, Chance = chance, Note = holder.note };
                    var row = holder.row?.Invoke(item);
                    if (row != null) { source.MinCount = row.MinCount; source.MaxCount = row.MaxCount; }
                    source.Places.AddRange(holder.places.Values);
                    Add(item, source);
                }
            foreach (var list in byItem.Values)
                list.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : b.Chance.CompareTo(a.Chance));
        }

        void Add(LootItem item, PcCodexSource source)
        {
            if (!byItem.TryGetValue(item.id, out var list)) byItem.Add(item.id, list = new List<PcCodexSource>());
            list.Add(source);
        }

        static void Place(Dictionary<string, PcCodexPlace> places, string name, IEnumerable<string> spots, int ring)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (!places.TryGetValue(name, out var place)) places.Add(name, place = new PcCodexPlace { Name = name, Ring = ring });
            else if (ring >= 0) place.Ring = place.Ring < 0 ? ring : Math.Min(place.Ring, ring);
            if (spots != null) foreach (var spot in spots) if (!string.IsNullOrEmpty(spot) && !place.Spots.Contains(spot)) place.Spots.Add(spot);
        }

        static string Signature(LootTable table) => table == null || table.entries == null ? "" :
            table.atLeastOne + "/" + table.minimumDrops + ":" + string.Join(";", table.entries.Where(e => e != null && e.item)
                .Select(e => e.item.id + "@" + e.chance.ToString("R") + "x" + e.MinCount + "-" + e.MaxCount));

        void AddCreature(WorldCreature creature, string place, IEnumerable<string> spots, int ring)
        {
            if (!creature || creature.drops == null || creature.drops.IsEmpty || string.IsNullOrEmpty(creature.displayName)) return;
            string key = creature.displayName + "|" + Signature(creature.drops);
            if (!creatures.TryGetValue(key, out var kind))
                creatures.Add(key, kind = new CreatureKind { name = creature.displayName, table = creature.drops });
            Place(kind.places, place, spots, ring);
        }

        void AddFind(WorldLoot find, string title, string place, IEnumerable<string> spots)
        {
            if (find.pool && !find.pool.IsEmpty)
            {
                var pool = find.pool;
                var odds = pool.Chances().GroupBy(c => c.item).ToDictionary(g => g.Key, g => g.Sum(c => c.chance));
                Hold("find|" + title + "|" + pool.GetInstanceID(), PcCodexSourceKind.Find, title, odds.Keys,
                    item => odds.TryGetValue(item, out var p) ? p : 0, null, null, place, spots);
            }
            else if (find.item)
            {
                var item = find.item;
                Hold("find|" + title + "|" + item.id, PcCodexSourceKind.Find, title, new[] { item }, i => i == item ? 1 : 0, null, null, place, spots);
            }
        }

        void AddContainer(BreakableKind kind, string place, IEnumerable<string> spots)
        {
            if (!kind || !kind.items || kind.itemChance <= 0 || kind.items.IsEmpty) return;
            var odds = kind.items.Chances().GroupBy(c => c.item).ToDictionary(g => g.Key, g => g.Sum(c => c.chance) * kind.itemChance);
            string title = ContainerNames.TryGetValue(kind.name, out var named) ? named : kind.name;
            Hold("container|" + kind.GetInstanceID(), PcCodexSourceKind.Container, title, odds.Keys,
                item => odds.TryGetValue(item, out var p) ? p : 0, null, null, place, spots);
        }

        void AddChests(ChestSpawnTable table, string place, string spot)
        {
            if (!table || table.entries == null) return;
            foreach (var entry in table.entries)
                if (entry.prefab && entry.weight > 0) AddChest(entry.prefab, place, spot != null ? new[] { spot } : null);
        }

        void AddChest(TreasureChest chest, string place, IEnumerable<string> spots)
        {
            if (!chest || !chest.tier) return;
            var tier = chest.tier;
            if (tier.bonus != null && !tier.bonus.IsEmpty)
            {
                var bonus = tier.bonus;
                Hold("chest|" + tier.GetInstanceID(), PcCodexSourceKind.Chest, tier.displayName,
                    bonus.entries.Where(e => e != null && e.item).Select(e => e.item), bonus.ChanceOf,
                    item => { var rows = bonus.entries.Where(e => e != null && e.item == item).ToList(); return rows.Count == 1 ? rows[0] : null; },
                    null, place, spots);
            }
            if (chest.keepsake)
            {
                var keepsake = chest.keepsake;
                this.keepsake = keepsake;
                Hold("keepsake|" + tier.GetInstanceID(), PcCodexSourceKind.Chest, tier.displayName, new[] { keepsake },
                    i => i == keepsake ? 1 : 0, null, KeepsakeNote, place, spots);
            }
        }

        void Hold(string key, PcCodexSourceKind kind, string title, IEnumerable<LootItem> items, Func<LootItem, float> chance,
            Func<LootItem, LootDrop> row, string note, string place, IEnumerable<string> spots)
        {
            if (!holders.TryGetValue(key, out var holder))
                holders.Add(key, holder = new Holder { kind = kind, title = title, items = items.ToList(), chance = chance, row = row, note = note });
            Place(holder.places, place, spots, -1);
        }
    }
}
