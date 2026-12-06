using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Hakaton.Localization;
using Hakaton.Loot;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Hakaton.Computer
{
    /// <summary>
    /// «Справочник»: every item of the loot catalogue, in the order the sort button picks (<see cref="PcCodexSortMode"/>;
    /// items not found yet always come last, in the catalogue's order, since nothing of them is known). Items the player has had in hand
    /// (<see cref="PcComputer.Seen"/>) show their picture, name, category and rarity; the rest are a question mark and
    /// «???». Clicking an open item fills the card beside the list: the picture twice as big, the name, and where it
    /// comes from — the creatures that drop it, the finds, containers and chests that hold it, each with its chance and
    /// where it is met (<see cref="PcComputer.Atlas"/>, built from the game's own tables). Read-only.
    /// </summary>
    public sealed class PcCodexWindow : MonoBehaviour
    {
        const string SortKey = "Hakaton.Computer.CodexSort";
        /// <summary>The sort button's order, round and round.</summary>
        public static readonly PcCodexSortMode[] SortCycle =
        {
            PcCodexSortMode.FoundFirst, PcCodexSortMode.Name, PcCodexSortMode.Category, PcCodexSortMode.Rarity,
            PcCodexSortMode.Price, PcCodexSortMode.Source
        };

        public PcComputer computer;
        public PcWindow window;
        [Tooltip("Names, rarities and pictures of the items (Assets/Loot/Loot catalog.asset).")]
        public LootCatalog catalog;
        [Tooltip("Baked pixel icons of every catalogue item (the same as «Склад»).")]
        public PcStockIcons icons;
        [Tooltip("The picture of an item not found yet: a question mark.")]
        public Sprite unknownIcon;

        [Header("List")]
        public PcScrollRect scroll;
        public RectTransform rowsRoot;
        public PcCodexRow rowPrefab;

        [Header("Toolbar")]
        public RectTransform totals;
        public TMP_Text foundTotal;
        [Tooltip("Cycles through the orders of the list.")]
        public Button sortButton;
        public TMP_Text sortLabel;

        [Header("Card")]
        public RectTransform card;
        public Image picture;
        public TMP_Text title, details;
        [Tooltip("«Где добыть» over the sources.")]
        public TMP_Text sourcesCaption;
        public PcScrollRect sourcesScroll;
        public TMP_Text sources;
        [Tooltip("Shown on the card instead of an item while none is chosen.")]
        public TMP_Text hint;

        [Header("Look")]
        public Color headingColour = new Color(.16f, .27f, .58f, 1);
        public Color chanceColour = new Color(.1f, .45f, .1f, 1);
        public Color placeColour = new Color(.33f, .33f, .33f, 1);

        readonly List<PcCodexRow> rows = new List<PcCodexRow>();
        readonly List<LootItem> items = new List<LootItem>();
        PcCodexSeen subscribed;
        bool dirty;
        int selected = -1;
        LootItem chosen;
        PcCodexSortMode sort;

        /// <summary>The rows, in the order shown (for tests and the guide).</summary>
        public IReadOnlyList<PcCodexRow> Rows => rows;
        /// <summary>The item on the card (null: none chosen).</summary>
        public LootItem Selected => selected >= 0 && selected < items.Count ? items[selected] : null;
        /// <summary>The items in the order the rows show them.</summary>
        public IReadOnlyList<LootItem> Items => items;
        public int IndexOf(string id) => items.FindIndex(i => i.id == id);
        public PcCodexSortMode Sort => sort;
        public int KnownCount => items.Count(Known);
        public int TotalCount => items.Count;

        void Awake()
        {
            sort = (PcCodexSortMode)Mathf.Clamp(PlayerPrefs.GetInt(SortKey, 0), 0, SortCycle.Length - 1);
            if (sortButton) sortButton.onClick.AddListener(NextSort);
            window.Opened += OnOpened;
            Loc.Changed += OnLanguage;
        }

        void OnDestroy() => Loc.Changed -= OnLanguage;
        void OnDisable() => Subscribe(null);

        void OnLanguage() => dirty = true;

        void Subscribe(PcCodexSeen seen)
        {
            if (subscribed == seen) return;
            if (subscribed != null) subscribed.Changed -= OnSeenChanged;
            subscribed = seen;
            if (subscribed != null) subscribed.Changed += OnSeenChanged;
            dirty = true;
        }

        void OnSeenChanged() => dirty = true;

        void OnOpened()
        {
            Refresh();
            // The first item the player has had, so the card shows what the window is for at once.
            if (Selected == null || !Known(Selected)) Select(items.FindIndex(Known), false);
            if (scroll) scroll.verticalNormalizedPosition = 1;
            window.SetStatus(Loc.T("PC/Codex_status_open", "Открытые вещи уже бывали у вас в руках. Щёлкните по такой — узнаете, откуда она."));
        }

        bool Known(LootItem item) => item && computer && computer.Seen != null && computer.Seen.Has(item.id);

        Sprite PictureOf(LootItem item)
        {
            var baked = icons ? icons.Baked(item.id) : null;
            return baked ? baked : item.icon;
        }

        /// <summary>Whatever the shop holds now has been in the player's hands: opened before the list is drawn.</summary>
        void NoteShop()
        {
            var shop = computer ? computer.Shop : null;
            if (shop == null || computer.Seen == null) return;
            computer.Seen.MarkAll(shop.Inventory.Select(i => i.Definition.Id).Concat(shop.Slots.Where(i => i != null).Select(i => i.Definition.Id)));
        }

        public void Refresh()
        {
            Subscribe(computer ? computer.Seen : null);
            NoteShop();
            dirty = false;
            items.Clear();
            if (catalog) items.AddRange(Sorted(catalog.items.Where(i => i && !string.IsNullOrEmpty(i.id)).ToList()));
            selected = chosen ? items.IndexOf(chosen) : -1;
            while (rows.Count < items.Count)
            {
                var row = Instantiate(rowPrefab, rowsRoot);
                row.name = "Row " + (rows.Count + 1);
                int index = rows.Count;
                if (row.button) row.button.onClick.AddListener(() => Select(rows[index].Index, true));
                rows.Add(row);
            }
            for (int i = 0; i < rows.Count; i++)
            {
                bool used = i < items.Count;
                rows[i].gameObject.SetActive(used);
                if (used) BindRow(i);
            }
            int known = KnownCount;
            if (foundTotal) foundTotal.text = Loc.F("PC/Codex_found", "Открыто: {0} из {1}", known, items.Count);
            if (sortLabel) sortLabel.text = Loc.F("PC/Sorting", "Сортировка: {0}", SortLabel(sort));
            ShowCard();
        }

        void BindRow(int i)
        {
            var item = items[i];
            bool known = Known(item);
            string line = known ? RowLine(item) : Loc.T("PC/Codex_unknown_row", "ещё не попадался");
            rows[i].Bind(i, known, known ? PictureOf(item) : unknownIcon, known ? Loc.Auto(item.displayName) : "???", line,
                catalog ? catalog.Colour(item.rarity) : Color.white, i % 2 == 1, i == selected);
        }

        static string RowLine(LootItem item)
        {
            string rarity = Loc.Auto(PcStock.RarityLabel((int)item.rarity));
            return string.IsNullOrEmpty(item.category) ? rarity : Loc.Auto(item.category) + " · " + rarity;
        }

        /// <summary>Puts the item at <paramref name="index"/> on the card (-1: none).</summary>
        public void Select(int index, bool clicked)
        {
            int before = selected;
            selected = index >= 0 && index < items.Count ? index : -1;
            chosen = Selected;
            if (clicked && computer) computer.Ui(PcComputer.UiSound.Click);
            if (before >= 0 && before < rows.Count && before < items.Count) BindRow(before);
            if (selected >= 0 && selected < rows.Count) BindRow(selected);
            ShowCard();
            if (clicked) window.SetStatus(Loc.T("PC/Codex_status_odds", "Шанс — за одного врага, одну находку, один ящик или сундук."));
        }

        /// <summary>Next order of the list (the sort button); remembered between games, like the other PC windows.</summary>
        public void NextSort() => SetSort(SortCycle[(System.Array.IndexOf(SortCycle, sort) + 1) % SortCycle.Length], true);

        public void SetSort(PcCodexSortMode mode, bool clicked = false)
        {
            sort = mode;
            PlayerPrefs.SetInt(SortKey, (int)sort);
            if (clicked && computer) computer.Ui(PcComputer.UiSound.Click);
            Refresh();
            if (scroll) scroll.verticalNormalizedPosition = 1;
            if (clicked) window.SetStatus(Loc.F("PC/SortingDot", "Сортировка: {0}.", SortLabel(sort)));
        }

        public static string SortLabel(PcCodexSortMode mode)
        {
            switch (mode)
            {
                case PcCodexSortMode.Name: return Loc.Auto("по имени");
                case PcCodexSortMode.Category: return Loc.Auto("по категории");
                case PcCodexSortMode.Rarity: return Loc.Auto("по редкости");
                case PcCodexSortMode.Price: return Loc.Auto("по цене");
                case PcCodexSortMode.Source: return Loc.T("PC/Codex_sort_source", "по источнику");
                default: return Loc.T("PC/Codex_sort_found", "открытые сначала");
            }
        }

        /// <summary>
        /// The list in the current order. Open items first, sorted; the ones not found yet after them in the catalogue's
        /// order (their name, rarity and price are a secret, so sorting by them would give it away). Ties: the name.
        /// </summary>
        List<LootItem> Sorted(List<LootItem> all)
        {
            var byName = System.StringComparer.CurrentCultureIgnoreCase;
            var known = all.Select((item, index) => (item, index, name: Loc.Auto(item.displayName))).Where(x => Known(x.item)).ToList();
            IEnumerable<(LootItem item, int index, string name)> order;
            switch (sort)
            {
                case PcCodexSortMode.Name:
                    order = known.OrderBy(x => x.name, byName).ThenBy(x => x.index);
                    break;
                case PcCodexSortMode.Category:
                    order = known.OrderBy(x => Loc.Auto(x.item.category ?? ""), byName).ThenBy(x => x.name, byName).ThenBy(x => x.index);
                    break;
                case PcCodexSortMode.Rarity:
                    order = known.OrderByDescending(x => x.item.rarity).ThenBy(x => x.name, byName).ThenBy(x => x.index);
                    break;
                case PcCodexSortMode.Price:
                    order = known.OrderByDescending(x => x.item.price).ThenBy(x => x.name, byName).ThenBy(x => x.index);
                    break;
                case PcCodexSortMode.Source:
                    // By the likeliest source: everything the goblin dog drops together, then the next creature…, then
                    // finds, crates and chests; items with no source at the end.
                    var atlas = computer ? computer.Atlas : null;
                    var main = known.ToDictionary(x => x.item, x => atlas?.SourcesOf(x.item.id)?.OrderByDescending(s => s.Chance).FirstOrDefault());
                    order = known.OrderBy(x => main[x.item] == null)
                        .ThenBy(x => main[x.item] != null ? (int)main[x.item].Kind : 0)
                        .ThenBy(x => main[x.item] != null ? Loc.Auto(main[x.item].Title) : "", byName)
                        .ThenByDescending(x => main[x.item] != null ? main[x.item].Chance : 0)
                        .ThenBy(x => x.name, byName).ThenBy(x => x.index);
                    break;
                default:
                    order = known;
                    break;
            }
            return order.Select(x => x.item).Concat(all.Where(i => !Known(i))).ToList();
        }

        void ShowCard()
        {
            var item = Selected;
            bool any = item != null;
            if (hint)
            {
                hint.gameObject.SetActive(!any);
                hint.text = Loc.T("PC/Codex_pick", "Выберите предмет в списке.");
            }
            foreach (var part in new Component[] { picture, title, details, sourcesCaption, sourcesScroll })
                if (part) part.gameObject.SetActive(any);
            if (!any) return;
            bool known = Known(item);
            picture.sprite = known ? PictureOf(item) : unknownIcon;
            picture.enabled = picture.sprite;
            title.text = known ? Loc.Auto(item.displayName) : "???";
            details.text = known
                ? RowLine(item) + "\n" + Loc.F("PC/Codex_price", "Цена в лавке: {0}", item.price)
                : Loc.T("PC/Codex_unknown_card", "Этот предмет вам ещё не попадался.");
            if (sourcesCaption) sourcesCaption.gameObject.SetActive(known);
            if (sourcesScroll) sourcesScroll.gameObject.SetActive(known);
            if (!known) return;
            if (sourcesCaption) sourcesCaption.text = Loc.T("PC/Codex_where", "Где добыть");
            sources.text = Describe(computer && computer.Atlas != null ? computer.Atlas.SourcesOf(item.id) : null);
            if (sourcesScroll)
            {
                // Laid out first: a new, longer text must not be scrolled by the old content's size.
                sources.ForceMeshUpdate();
                if (sourcesScroll.content) LayoutRebuilder.ForceRebuildLayoutImmediate(sourcesScroll.content);
                sourcesScroll.verticalNormalizedPosition = 1;
            }
        }

        /// <summary>The sources as the card shows them: grouped by kind, each with its chance and its places.</summary>
        public string Describe(IReadOnlyList<PcCodexSource> list)
        {
            if (list == null || list.Count == 0) return Loc.T("PC/Codex_nowhere", "Откуда он берётся, не знает даже Гвоздик.");
            var text = new StringBuilder();
            string heading = "#" + ColorUtility.ToHtmlStringRGB(headingColour), chance = "#" + ColorUtility.ToHtmlStringRGB(chanceColour),
                place = "#" + ColorUtility.ToHtmlStringRGB(placeColour);
            foreach (var group in list.GroupBy(s => s.Kind).OrderBy(g => g.Key))
            {
                if (text.Length > 0) text.Append('\n');
                text.Append("<color=").Append(heading).Append('>').Append(KindHeading(group.Key)).Append("</color>\n");
                foreach (var source in group)
                {
                    text.Append(Loc.Auto(source.Title)).Append(" — <color=").Append(chance).Append('>').Append(Percent(source.Chance)).Append("</color>");
                    if (source.MaxCount > 1)
                        text.Append(' ').Append(source.MinCount == source.MaxCount ? "×" + source.MaxCount : Loc.F("PC/Codex_count", "×{0}–{1}", source.MinCount, source.MaxCount));
                    text.Append('\n');
                    foreach (var where in source.Places)
                        text.Append("<color=").Append(place).Append(">  ").Append(Place(where)).Append("</color>\n");
                    if (!string.IsNullOrEmpty(source.Note))
                        text.Append("<color=").Append(place).Append(">  ").Append(Loc.Auto(source.Note)).Append("</color>\n");
                }
            }
            return text.ToString().TrimEnd('\n');
        }

        static string KindHeading(PcCodexSourceKind kind)
        {
            switch (kind)
            {
                case PcCodexSourceKind.Creature: return Loc.T("PC/Codex_kind_creature", "С кого падает");
                case PcCodexSourceKind.Find: return Loc.T("PC/Codex_kind_find", "Лежит в находках");
                case PcCodexSourceKind.Container: return Loc.T("PC/Codex_kind_container", "Бывает в ящиках");
                default: return Loc.T("PC/Codex_kind_chest", "Бывает в сундуках");
            }
        }

        static string Place(PcCodexPlace place)
        {
            string name = Loc.Auto(place.Name);
            if (place.Spots.Count > 0) name += ": " + string.Join(", ", place.Spots.Select(Loc.Auto));
            if (place.Ring == 1) name += " " + Loc.T("PC/Codex_ring1", "(подальше от холма)");
            else if (place.Ring >= 2) name += " " + Loc.T("PC/Codex_ring2", "(только далеко от холма)");
            return name;
        }

        /// <summary>«35%», «<1%», «100%».</summary>
        public static string Percent(float chance)
        {
            if (chance >= .995f) return "100%";
            if (chance < .005f) return "<1%";
            return Mathf.RoundToInt(chance * 100).ToString(CultureInfo.InvariantCulture) + "%";
        }

        void Update()
        {
            if (!window.IsOpen) return;
            var seen = computer ? computer.Seen : null;
            if (seen != subscribed || dirty) Refresh();
        }

        /// <summary>
        /// The parts of the window a guide can point at, by key: «icon», «totals», «list», «card», «sources», «status»,
        /// «sort», «close»; null when the part is absent or hidden.
        /// </summary>
        public RectTransform Spot(string key)
        {
            RectTransform Of(Component c) => c && c.gameObject.activeInHierarchy ? (RectTransform)c.transform : null;
            switch (key)
            {
                case "icon":
                    var program = computer && computer.desktop ? computer.desktop.programs.FirstOrDefault(p => p.window == window) : null;
                    return program?.icon ? (RectTransform)program.icon.transform : null;
                case "totals": return totals && totals.gameObject.activeInHierarchy ? totals : null;
                case "sort": return Of(sortButton);
                case "list": return Of(scroll);
                case "card": return card && card.gameObject.activeInHierarchy ? card : null;
                case "sources": return Of(sourcesScroll);
                case "status": return window.status ? Of(window.status) : null;
                case "close": return Of(window.closeButton);
                default: return null;
            }
        }
    }
}
