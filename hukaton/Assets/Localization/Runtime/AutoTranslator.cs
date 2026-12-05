using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Hakaton.Localization
{
    /// <summary>
    /// Translates every TextMeshPro label whose whole text is a known term in any language: inspector texts and code
    /// literals need no changes, the term's Russian text is the key (<see cref="Loc.Auto"/>). TMP reports a changed text
    /// while it builds the mesh, so such a label is remembered and checked again right before every canvas render: a
    /// label that code refills with the Russian text each frame still shows the translation, without flicker. Labels typed by Text Animator are skipped:
    /// <c>TypedLine</c> translates what it types itself. On a language change every label on screen is translated again.
    /// Texts with numbers or names inside match a template term (<see cref="Loc.Auto"/>).
    /// </summary>
    public sealed class AutoTranslator : MonoBehaviour
    {
        static AutoTranslator instance;
        static readonly HashSet<TMP_Text> Tracked = new HashSet<TMP_Text>();
        static readonly List<TMP_Text> Work = new List<TMP_Text>();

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
            Canvas.willRenderCanvases += BeforeRender;
            TranslateAll();
        }

        void OnDisable()
        {
            TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextChanged);
            Loc.Changed -= TranslateAll;
            Canvas.willRenderCanvases -= BeforeRender;
        }

        static void OnTextChanged(Object changed)
        {
            if (!(changed is TMP_Text label)) return;
            if (Typed(label)) { NoteUntranslated(label, label.text); return; }
            string translated = Loc.Auto(label.text);
            if (translated != label.text) Tracked.Add(label);
            NoteUntranslated(label, translated);
        }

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
                if (!Typed(label) && Loc.Auto(label.text) != label.text) { Tracked.Add(label); Translate(label); }
                else if (label.gameObject.activeInHierarchy) NoteUntranslated(label, label.text);
        }

        static void Translate(TMP_Text label)
        {
            if (!label) return;
            string text = label.text, translated = Loc.Auto(text);
            if (translated != text) label.text = translated;
            else NoteUntranslated(label, text);
        }

        /// <summary>Text Animator owns the label's text (a typed line, an animated caption): leave it alone.</summary>
        static bool Typed(TMP_Text label)
        {
            foreach (var component in label.GetComponents<MonoBehaviour>())
                if (component && component.GetType().Namespace?.StartsWith("Febucci") == true) return true;
            return false;
        }
    }
}
