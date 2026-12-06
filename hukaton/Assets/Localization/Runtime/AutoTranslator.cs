using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Hakaton.Localization
{
    /// <summary>
    /// Translates every TextMeshPro label whose whole text is a known term in any language: inspector texts and code
    /// literals need no changes, the term's Russian text is the key (<see cref="Loc.Auto"/>). TMP reports a changed text
    /// while it builds the mesh, so such a label is remembered and translated again in <see cref="Canvas.preWillRenderCanvases"/>,
    /// before the canvases rebuild their meshes: a label that code refills with the Russian text every frame (often
    /// «if (label.text != russian) label.text = russian», always true once the label reads English) still renders the
    /// translation. Translating after the rebuild (willRenderCanvases) showed the English for a frame now and then and
    /// the Russian otherwise. On a language change every label is translated again.
    /// Texts with numbers or names inside match a template term (<see cref="Loc.Auto"/>).
    /// </summary>
    public sealed class AutoTranslator : MonoBehaviour
    {
        static AutoTranslator instance;
        static readonly HashSet<TMP_Text> Tracked = new HashSet<TMP_Text>();
        static readonly List<TMP_Text> Work = new List<TMP_Text>();
        static readonly HashSet<TMP_Text> Kept = new HashSet<TMP_Text>();

        /// <summary>
        /// Leaves this label's text as written in every language (keys printed on a card: «W», «S», «R»). Without it a
        /// lone «W» or «S» would be swapped for the compass's «З», «Ю».
        /// </summary>
        public static void KeepAsWritten(TMP_Text label, bool keep)
        {
            if (!label) return;
            if (keep) { Kept.Add(label); Tracked.Remove(label); }
            else Kept.Remove(label);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (instance) return;
            var host = new GameObject("Auto translator") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(host);
            instance = host.AddComponent<AutoTranslator>();
        }

        void OnEnable()
        {
            TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextChanged);
            Loc.Changed += TranslateAll;
            Canvas.preWillRenderCanvases += BeforeRender;
            TranslateAll();
        }

        void OnDisable()
        {
            TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextChanged);
            Loc.Changed -= TranslateAll;
            Canvas.preWillRenderCanvases -= BeforeRender;
        }

        static void OnTextChanged(Object changed)
        {
            if (!(changed is TMP_Text label) || Kept.Contains(label)) return;
            if (rebuilding) return;
            string translated = Loc.Auto(label.text);
            NoteUntranslated(label, translated);
            if (translated == label.text) return;
            Tracked.Add(label);
            // The mesh just built is Russian and goes on screen this frame (TMP announces the change during the canvas
            // rebuild, after BeforeRender): rebuild it at once in the current language, so a new label never shows a
            // Russian frame.
            rebuilding = true;
            try { label.text = translated; label.ForceMeshUpdate(); }
            finally { rebuilding = false; }
        }

        static bool rebuilding;

        /// <summary>
        /// Editor only: a Russian text with no term (whatever the language now) is written once to
        /// Logs/loc-untranslated.txt (time, object path, text), so a playthrough lists what still lacks a translation.
        /// </summary>
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        static void NoteUntranslated(TMP_Text label, string text)
        {
#if UNITY_EDITOR
            if (!Loc.HasRussian(text)) return;
            // Tags apart: a fading line (alpha changing every frame) is one entry.
            string key = System.Text.RegularExpressions.Regex.Replace(text, "<[^<>]+>", "");
            if (Noted.Contains(key)) return;
            if (Noted.Count > 20000) Noted.Clear();
            Noted.Add(key);
            if (Loc.Covers(text)) return;
            string path = label.name;
            for (var parent = label.transform.parent; parent; parent = parent.parent) path = parent.name + "/" + path;
            try
            {
                System.IO.File.AppendAllText(System.IO.Path.Combine(Application.dataPath, "../Logs/loc-untranslated.txt"),
                    System.DateTime.Now.ToString("HH:mm:ss") + "\t" + path + "\t" + text.Replace("\n", "\\n") + "\n");
            }
            catch (System.IO.IOException) { }
#endif
        }

#if UNITY_EDITOR
        static readonly HashSet<string> Noted = new HashSet<string>();
#endif

        static void BeforeRender()
        {
            if (Tracked.Count == 0) return;
            Work.Clear();
            Work.AddRange(Tracked);
            foreach (var label in Work)
                if (label) Translate(label);
                else Tracked.Remove(label);
        }

        static void TranslateAll()
        {
            foreach (var label in FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (Kept.Contains(label)) continue;
                else if (Loc.Auto(label.text) != label.text) { Tracked.Add(label); Translate(label); }
                else if (label.gameObject.activeInHierarchy) NoteUntranslated(label, label.text);
        }

        static void Translate(TMP_Text label)
        {
            if (!label || Kept.Contains(label)) return;
            string text = label.text, translated = Loc.Auto(text);
            if (translated != text) label.text = translated;
            else NoteUntranslated(label, text);
        }
    }
}
