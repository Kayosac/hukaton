using Febucci.TextAnimatorForUnity;
using TMPro;
using UnityEngine;

namespace Hakaton.DialogueUI
{
    /// <summary>
    /// A spoken line printed letter by letter (Text Animator's typewriter on the same TMP label).
    /// Setting the same line again does not restart it; a new line starts typing from the first letter.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(TMP_Text))]
    public sealed class TypedLine : MonoBehaviour
    {
        [SerializeField] TypewriterComponent typewriter;

        string line;

        /// <summary>Letters are still appearing.</summary>
        public bool IsTyping => typewriter && typewriter.isActiveAndEnabled && typewriter.IsShowingText;

        public void Show(string text) => Show(text, 1);

        /// <summary>As <see cref="Show(string)"/>, typed <paramref name="speed"/> times faster than the typewriter's own pace.</summary>
        public void Show(string text, float speed)
        {
            text = Hakaton.Localization.Loc.Auto(text ?? string.Empty);
            if (text == line) return;
            line = text;
            if (typewriter && typewriter.isActiveAndEnabled)
            {
                typewriter.SetTypewriterSpeed(speed);
                typewriter.ShowText(text);
                typewriter.SetTypewriterSpeed(speed);
            }
            else GetComponent<TMP_Text>().text = text;
        }

        /// <summary>The next <see cref="Show"/> types again even if it repeats this line (the bubble was hidden).</summary>
        public void Forget() => line = null;

        /// <summary>Forgets the line on <paramref name="label"/> if it is typed.</summary>
        public static void Forget(TMP_Text label)
        {
            if (label && label.TryGetComponent(out TypedLine typed)) typed.Forget();
        }

        /// <summary>Shows the rest of the line at once. True if it was still typing.</summary>
        public bool Skip()
        {
            if (!IsTyping) return false;
            typewriter.SkipTypewriter();
            return true;
        }

        /// <summary>Prints the line on <paramref name="label"/>: typed if it carries a <see cref="TypedLine"/>, plain otherwise.</summary>
        public static void Say(TMP_Text label, string text, float speed = 1)
        {
            if (!label) return;
            if (label.TryGetComponent(out TypedLine typed)) typed.Show(text, speed);
            else label.text = text;
        }

        void OnDisable() => line = null;
    }
}
