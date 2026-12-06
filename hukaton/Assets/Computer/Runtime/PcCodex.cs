using System;
using System.Collections.Generic;
using System.Linq;

namespace Hakaton.Computer
{
    /// <summary>
    /// Orders of «Справочник»'s list: open items first in the catalogue's order, by name, by category, rarest first,
    /// dearest first, or by the likeliest source (creature by creature, then finds, crates, chests).
    /// </summary>
    public enum PcCodexSortMode { FoundFirst, Name, Category, Rarity, Price, Source }

    /// <summary>What kind of place an item comes from, in the order «Справочник» lists them.</summary>
    public enum PcCodexSourceKind { Creature, Find, Container, Chest }

    /// <summary>One place where a source is met: «Бесконечный мир» with its spots (пасека, роща…) and nearest ring.</summary>
    public sealed class PcCodexPlace
    {
        /// <summary>Russian, as in the game's texts (translated when shown): «Старая пасека», «Бесконечный мир», «Муравейник».</summary>
        public string Name;
        /// <summary>Kinds of places inside it (Russian, lower case): «пасека», «роща»… Empty: the whole place.</summary>
        public readonly List<string> Spots = new List<string>();
        /// <summary>The endless world only: the nearest ring it is met in (0 by the hill, 1 further, 2 far away); -1 elsewhere.</summary>
        public int Ring = -1;
    }

    /// <summary>
    /// One source of an item for «Справочник»: a creature that drops it, a kind of find it may turn out to be, a container
    /// or a chest that holds it — with the chance per one of them (one beaten creature, one find, one chest) and where
    /// it is met. Built from the game's real tables (see IPcCodexAtlas), never typed by hand.
    /// </summary>
    public sealed class PcCodexSource
    {
        public PcCodexSourceKind Kind;
        /// <summary>Russian name of the creature, find, container or chest (translated when shown).</summary>
        public string Title;
        /// <summary>Chance per one: at least one copy of the item, 0..1.</summary>
        public float Chance;
        public int MinCount = 1, MaxCount = 1;
        /// <summary>Russian remark under the line (the apron: «пока не принесён домой»); null for none.</summary>
        public string Note;
        public readonly List<PcCodexPlace> Places = new List<PcCodexPlace>();
    }

    /// <summary>Where every item comes from (the game builds it from its drop tables, pools and spawn rules).</summary>
    public interface IPcCodexAtlas
    {
        /// <summary>The item's sources, most likely first within a kind; empty when nothing in the game gives it.</summary>
        IReadOnlyList<PcCodexSource> SourcesOf(string itemId);
    }

    /// <summary>
    /// The items the player has had in hand at least once («Справочник» opens them): picked up on an outing, or ever
    /// in the shop's storeroom or on its display. Saved with the game (<c>GameSave.codexSeen</c>).
    /// </summary>
    public sealed class PcCodexSeen
    {
        readonly HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>A new item was opened (or the record was restored).</summary>
        public event Action Changed;

        public int Count => ids.Count;
        public bool Has(string id) => !string.IsNullOrEmpty(id) && ids.Contains(id);

        /// <summary>Opens the item; true when it was new.</summary>
        public bool Mark(string id)
        {
            if (string.IsNullOrEmpty(id) || !ids.Add(id)) return false;
            Changed?.Invoke();
            return true;
        }

        /// <summary>Opens several at once (one <see cref="Changed"/>); how many were new.</summary>
        public int MarkAll(IEnumerable<string> many)
        {
            int added = 0;
            if (many != null) foreach (var id in many) if (!string.IsNullOrEmpty(id) && ids.Add(id)) added++;
            if (added > 0) Changed?.Invoke();
            return added;
        }

        public string[] Save() => ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();

        /// <summary>The saved record; null (an older save) opens nothing by itself (the game adds what the save still holds).</summary>
        public void Restore(IEnumerable<string> saved)
        {
            ids.Clear();
            if (saved != null) foreach (var id in saved) if (!string.IsNullOrEmpty(id)) ids.Add(id);
            Changed?.Invoke();
        }
    }
}
