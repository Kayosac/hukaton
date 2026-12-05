using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Hakaton.Localization
{
    /// <summary>
    /// The «Язык» button of the settings window: each press moves to the next language, the label shows the current
    /// one by its own name («Русский», «English»).
    /// </summary>
    [RequireComponent(typeof(Button))]
    public sealed class LanguageButton : MonoBehaviour
    {
        [Tooltip("The text that shows the current language; the button's own label when empty.")]
        public TMP_Text label;

        void Awake()
        {
            GetComponent<Button>().onClick.AddListener(Loc.NextLanguage);
            if (!label) label = GetComponentInChildren<TMP_Text>(true);
        }

        void OnEnable()
        {
            Loc.Changed += Refresh;
            Refresh();
        }

        void OnDisable() => Loc.Changed -= Refresh;

        void Refresh()
        {
            if (label) label.text = Loc.NativeName(Loc.Language);
        }
    }
}
