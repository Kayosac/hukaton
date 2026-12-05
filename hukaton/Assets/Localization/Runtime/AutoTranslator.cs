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
    /// Texts with numbers inside are translated where code builds them (<see cref="Loc.F"/>).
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
            if (changed is TMP_Text label && !Typed(label) && Loc.Auto(label.text) != label.text) Tracked.Add(label);
        }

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
        }

        static void Translate(TMP_Text label)
        {
            if (!label) return;
            string text = label.text, translated = Loc.Auto(text);
            if (translated != text) label.text = translated;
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
