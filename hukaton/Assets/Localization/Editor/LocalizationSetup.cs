using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using I2.Loc;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace Hakaton.Localization
{
    /// <summary>
    /// Authoring tools for I2 Localization (menu Hakaton/Localization, or the editor bridge's <c>invoke</c>):
    /// seed terms from a CSV in I2's format (Key,Type,Desc,Russian [ru],English [en]) and put Localize components on
    /// prefab labels whose Russian text matches a term.
    /// </summary>
    public static class LocalizationSetup
    {
        public const string SourcePath = "Assets/Resources/I2Languages.asset";
        public const string SeedFolder = "Localization";

        /// <summary>Prefabs whose static labels are localized by matching their text; labels set from code are skipped.</summary>
        static readonly string[] LabelPrefabs =
        {
            // nested windows before the menus that contain them: their labels are localized once, in their own prefab
            "Assets/Game/Prefabs/UI/Settings window.prefab",
            "Assets/Game/Prefabs/UI/Menu dialog.prefab",
            "Assets/Game/Prefabs/UI/Main menu.prefab",
            "Assets/Game/Prefabs/UI/Pause menu.prefab",
        };

        static LanguageSourceData Source(out LanguageSourceAsset asset)
        {
            asset = AssetDatabase.LoadAssetAtPath<LanguageSourceAsset>(SourcePath);
            if (!asset) throw new InvalidOperationException("No I2 language source at " + SourcePath);
            return asset.mSource;
        }

        /// <summary>Every TMP label of a prefab: path, text, and the term already on it.</summary>
        public static string Dump(string prefabPath)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var report = new StringBuilder();
                foreach (var label in root.GetComponentsInChildren<TMP_Text>(true))
                {
                    var localize = label.GetComponent<Localize>();
                    var parent = label.transform.parent;
                    var layout = parent ? parent.GetComponentInParent<UnityEngine.UI.LayoutGroup>(true) : null;
                    report.Append(PathOf(label.transform, root.transform)).Append(" | ")
                        .Append(((RectTransform)label.transform).anchoredPosition).Append(" | layout: ")
                        .Append(layout ? layout.GetType().Name + "@" + layout.name : "-").Append(" | ")
                        .Append(label.text.Replace("\n", "\\n")).Append(" | ").AppendLine(localize ? localize.Term : "-");
                }
                return report.ToString();
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>Every RectTransform of a prefab down to <paramref name="depth"/>: path, position, size, anchors.</summary>
        public static string DumpRects(string prefabPath)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var report = new StringBuilder();
                foreach (var rect in root.GetComponentsInChildren<RectTransform>(true))
                {
                    string path = PathOf(rect, root.transform);
                    if (path.Split('/').Length > 2) continue;
                    report.Append(path.Length == 0 ? "<root>" : path).Append(" pos=").Append(rect.anchoredPosition)
                        .Append(" size=").Append(rect.rect.size).Append(" anchors=").Append(rect.anchorMin).Append(rect.anchorMax)
                        .Append(rect.gameObject.activeSelf ? "" : " (inactive)").AppendLine();
                }
                return report.ToString();
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>The Google settings of the language source as the editor holds them (they may be unsaved).</summary>
        public static string GoogleSettings(string unused = null)
        {
            var source = Source(out var asset);
            return "url=" + source.Google_WebServiceURL + "\nkey=" + source.Google_SpreadsheetKey + "\nname=" + source.Google_SpreadsheetName
                + "\npassword=" + source.Google_Password + "\nterms=" + source.mTerms.Count + " dirty=" + EditorUtility.IsDirty(asset);
        }


        [MenuItem("Hakaton/Localization/Import seed CSVs")]
        static void ImportMenu() => Debug.Log(ImportSeeds());

        /// <summary>Merges every <c>Localization/*.csv</c> (next to Assets) into the language source.</summary>
        public static string ImportSeeds(string unused = null)
        {
            var source = Source(out var asset);
            var report = new StringBuilder();
            foreach (var file in Directory.GetFiles(SeedFolder, "*.csv").OrderBy(f => f))
            {
                string error = source.Import_CSV(string.Empty, File.ReadAllText(file, Encoding.UTF8), eSpreadsheetUpdateMode.Merge);
                report.Append(Path.GetFileName(file)).Append(": ").AppendLine(string.IsNullOrEmpty(error) ? "ok" : error);
            }
            source.UpdateDictionary(true);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            Loc.Reindex();
            report.Append("languages: ").AppendLine(string.Join(", ", source.mLanguages.Select(l => l.Name + " [" + l.Code + "]")));
            report.Append("terms: ").Append(source.mTerms.Count);
            return report.ToString();
        }

        [MenuItem("Hakaton/Localization/Localize prefab labels")]
        static void LocalizeMenu() => Debug.Log(LocalizeLabels());

        /// <summary>
        /// Puts a Localize component on every label of <see cref="LabelPrefabs"/> whose text equals the Russian text of a
        /// term, unless code writes that label (a StitchedLinenButton label or a MenuDialog field).
        /// </summary>
        public static string LocalizeLabels(string unused = null)
        {
            var source = Source(out _);
            int russian = source.GetLanguageIndexFromCode("ru");
            if (russian < 0) return "FAILED no Russian [ru] language in the source";
            var byText = new Dictionary<string, string>();
            foreach (var term in source.mTerms)
            {
                string text = Normalize(term.Languages[russian]);
                if (text.Length > 0 && !byText.ContainsKey(text)) byText[text] = term.Term;
            }

            var report = new StringBuilder();
            foreach (var path in LabelPrefabs)
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                int added = 0;
                try
                {
                    var codeWritten = CodeWrittenLabels(root);
                    foreach (var label in root.GetComponentsInChildren<TMP_Text>(true))
                    {
                        if (codeWritten.Contains(label) || InsideListedPrefab(label.gameObject, path)) continue;
                        if (!byText.TryGetValue(Normalize(label.text), out var term)) continue;
                        var localize = label.GetComponent<Localize>() ?? label.gameObject.AddComponent<Localize>();
                        if (localize.Term == term) continue;
                        localize.SetTerm(term);
                        added++;
                        report.Append("  ").Append(PathOf(label.transform, root.transform)).Append(" -> ").AppendLine(term);
                    }
                    if (added > 0) PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
                report.Insert(0, Path.GetFileName(path) + ": " + added + "\n");
            }
            return report.ToString();
        }

        const string SettingsPrefab = "Assets/Game/Prefabs/UI/Settings window.prefab";
        const string LanguageButtonName = "Language button";

        [MenuItem("Hakaton/Localization/Add language button to settings")]
        static void LanguageButtonMenu() => Debug.Log(AddLanguageButton());

        /// <summary>
        /// Settings window: a «Язык» row under «Счётчик FPS» — a copy of that label and, in the value column, a
        /// clickable text showing the language (<see cref="LanguageButton"/>). The window grows by one row: everything above keeps
        /// its distance from the top edge, «Назад» its distance from the bottom edge.
        /// </summary>
        public static string AddLanguageButton(string unused = null)
        {
            const float Grow = 60, RowY = -150, ButtonWidth = 160;
            var root = PrefabUtility.LoadPrefabContents(SettingsPrefab);
            try
            {
                if (root.GetComponentInChildren<LanguageButton>(true)) return "already there";
                var window = (RectTransform)root.transform;
                var back = window.Find("Back") as RectTransform;
                var fpsLabel = window.Find("FPS counter label") as RectTransform;
                if (!back || !fpsLabel) return "FAILED no Back / FPS counter label";

                window.sizeDelta += new Vector2(0, Grow);
                foreach (RectTransform child in window)
                    if (child.anchorMin == child.anchorMax) child.anchoredPosition += new Vector2(0, Grow / 2);
                back.anchoredPosition -= new Vector2(0, Grow);

                var label = (RectTransform)UnityEngine.Object.Instantiate(fpsLabel.gameObject, window).transform;
                label.name = "Language label";
                label.SetSiblingIndex(back.GetSiblingIndex());
                label.sizeDelta = new Vector2(200, label.sizeDelta.y);
                label.anchoredPosition = new Vector2(-178 + 100, RowY);
                var labelText = label.GetComponent<TMP_Text>();
                labelText.text = "Язык";
                var oldLocalize = label.GetComponent<Localize>();
                (oldLocalize ? oldLocalize : label.gameObject.AddComponent<Localize>()).SetTerm("Menu/Language");

                // the switch is plain text in the value column, like «80%»: a click moves to the next language
                var valueText = (RectTransform)window.Find("Master value");
                var copy = UnityEngine.Object.Instantiate(valueText.gameObject, window);
                copy.name = LanguageButtonName;
                var rect = (RectTransform)copy.transform;
                rect.SetSiblingIndex(back.GetSiblingIndex());
                rect.sizeDelta = new Vector2(ButtonWidth, valueText.sizeDelta.y + 8);
                rect.anchoredPosition = new Vector2(178 - ButtonWidth / 2, RowY);
                var text = copy.GetComponent<TMP_Text>();
                text.raycastTarget = true;
                var plain = copy.AddComponent<UnityEngine.UI.Button>();
                plain.transition = UnityEngine.UI.Selectable.Transition.None;
                plain.targetGraphic = text;
                var languageButton = copy.AddComponent<LanguageButton>();
                languageButton.label = text;
                text.text = "Русский";

                PrefabUtility.SaveAsPrefabAsset(root, SettingsPrefab);
                return "OK window " + window.sizeDelta + ", row at " + RowY + ", back at " + back.anchoredPosition;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>True when the label belongs to a nested instance of another prefab of <see cref="LabelPrefabs"/>.</summary>
        static bool InsideListedPrefab(GameObject gameObject, string ownPath)
        {
            for (var root = PrefabUtility.GetNearestPrefabInstanceRoot(gameObject); root;
                 root = root.transform.parent ? PrefabUtility.GetNearestPrefabInstanceRoot(root.transform.parent.gameObject) : null)
            {
                string source = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root);
                if (source != ownPath && LabelPrefabs.Contains(source)) return true;
            }
            return false;
        }

        /// <summary>
        /// Menus: drops Localize components added as overrides on nested listed windows (they come from the window's own
        /// prefab) and gives each nested window root the size of its prefab.
        /// </summary>
        public static string CleanNestedWindows(string unused = null)
        {
            var report = new StringBuilder();
            foreach (var path in LabelPrefabs)
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                int removed = 0, resized = 0;
                try
                {
                    foreach (var localize in root.GetComponentsInChildren<Localize>(true))
                        if (PrefabUtility.IsAddedComponentOverride(localize) && InsideListedPrefab(localize.gameObject, path))
                        {
                            UnityEngine.Object.DestroyImmediate(localize);
                            removed++;
                        }
                    foreach (var rect in root.GetComponentsInChildren<RectTransform>(true))
                    {
                        if (!PrefabUtility.IsAnyPrefabInstanceRoot(rect.gameObject)) continue;
                        string source = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(rect.gameObject);
                        if (source == path || !LabelPrefabs.Contains(source)) continue;
                        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(source);
                        var size = ((RectTransform)asset.transform).sizeDelta;
                        if (rect.sizeDelta != size) { rect.sizeDelta = size; resized++; }
                    }
                    if (removed + resized > 0) PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
                report.Append(Path.GetFileName(path)).Append(": removed ").Append(removed).Append(", resized ").Append(resized).AppendLine();
            }
            return report.ToString();
        }

        /// <summary>Labels that scripts overwrite at runtime: MenuDialog's title, body and button labels.</summary>
        static HashSet<TMP_Text> CodeWrittenLabels(GameObject root)
        {
            var result = new HashSet<TMP_Text>();
            foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (!behaviour || behaviour.GetType().Name != "MenuDialog") continue;
                var serialized = new SerializedObject(behaviour);
                foreach (var field in new[] { "title", "body" })
                    if (serialized.FindProperty(field)?.objectReferenceValue is TMP_Text text) result.Add(text);
                foreach (var field in new[] { "cancelButton", "confirmButton" })
                    if (serialized.FindProperty(field)?.objectReferenceValue is Component button)
                        foreach (var text in button.GetComponentsInChildren<TMP_Text>(true)) result.Add(text);
            }
            return result;
        }

        static string Normalize(string text) => (text ?? string.Empty).Replace("\r", "").Trim();

        static string PathOf(Transform transform, Transform root)
        {
            var parts = new List<string>();
            for (var t = transform; t && t != root; t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts);
        }

        /// <summary>
        /// Bridge helper: each «|»-separated text as it reads in English, and whether it has a term
        /// (<c>invoke Hakaton.Localization.LocalizationSetup.Preview Продано: Банка мёда за 40 монет.|Конец демо</c>).
        /// The saved language is put back.
        /// </summary>
        public static string Preview(string texts)
        {
            string before = Loc.Language;
            var report = new StringBuilder();
            try
            {
                Loc.SetLanguage("English");
                foreach (var text in (texts ?? "").Replace("\\n", "\n").Split('|'))
                    report.Append(Loc.Covers(text) ? "ok   " : "MISS ").Append(text.Replace("\n", "/")).Append(" => ")
                        .AppendLine(Loc.Auto(text).Replace("\n", "/"));
            }
            finally { Loc.SetLanguage(before); }
            return report.ToString();
        }
    }
}
