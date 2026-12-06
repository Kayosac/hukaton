using System;
using TMPro;
using UnityEngine;

namespace Hakaton.Decks.Unity
{
    [Serializable]
    public struct CardFaceLine
    {
        public enum Kind { Title, Category, Rules, Key }
        public Kind kind;
        [Tooltip("Title uses the catalogue name. Other fields contain the text printed on this card.")]
        [TextArea] public string text;
        [Tooltip("Printable area inside the painted borders, on a 1024 × 1536 card measured from the top left.")]
        public Rect box;
        [Tooltip("Maximum point size. Longer localized text can shrink within the same printable area.")]
        public int fontSize;
    }

    /// <summary>The same editable TMP layout supplies UI cards and the glyphs on a physical card.</summary>
    public sealed class CardFaceLabels : MonoBehaviour
    {
        public const float Width = 1024, Height = 1536;
        public TextMeshProUGUI[] labels;
        public TMP_FontAsset titleFont, bodyFont;
        public Material titleMaterial, bodyMaterial;
        public Color ink = new Color32(31, 23, 18, 255);

        public void SetContent(string title, CardFaceLine[] lines)
        {
            for (int i = 0; i < labels.Length; i++)
            {
                var label = labels[i];
                bool used = lines != null && i < lines.Length;
                label.gameObject.SetActive(used);
                if (!used) continue;
                var line = lines[i];
                bool primary = line.kind == CardFaceLine.Kind.Title || line.kind == CardFaceLine.Kind.Key;
                label.font = primary ? titleFont : bodyFont;
                label.fontSharedMaterial = primary ? titleMaterial : bodyMaterial;
                label.rectTransform.sizeDelta = line.box.size;
                label.rectTransform.anchoredPosition = new Vector2(line.box.center.x, -line.box.center.y);
                label.textWrappingMode = line.kind == CardFaceLine.Kind.Rules || line.kind == CardFaceLine.Kind.Title
                    ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
                label.color = ink;
                // A key is printed as is in every language («W», «R», «SHIFT»); the rest in the current language before
                // fitting: a translation is longer or shorter than the printed Russian.
                bool key = line.kind == CardFaceLine.Kind.Key;
                Hakaton.Localization.AutoTranslator.KeepAsWritten(label, key);
                label.text = key ? line.text
                    : line.kind == CardFaceLine.Kind.Title
                    ? Hakaton.Localization.Loc.Auto(title ?? string.Empty).ToUpperInvariant()
                    : Hakaton.Localization.Loc.Auto(line.text);
                FitToPrintArea(label, line.fontSize);
            }
        }

        static void FitToPrintArea(TextMeshProUGUI label, int maximum)
        {
            label.fontSize = maximum;
            if (Fits(label)) return;

            // Translations can wrap onto more lines. Keep the largest size whose actual ink fits the paper.
            int low = 1, high = Mathf.Max(1, maximum - 1);
            while (low < high)
            {
                int size = (low + high + 1) / 2;
                label.fontSize = size;
                if (Fits(label)) low = size;
                else high = size - 1;
            }
            label.fontSize = low;
        }

        static bool Fits(TextMeshProUGUI label)
        {
            label.ForceMeshUpdate(true);
            var area = label.rectTransform.rect;
            var info = label.textInfo;
            for (int i = 0; i < info.characterCount; i++)
            {
                var glyph = info.characterInfo[i];
                if (glyph.isVisible && (glyph.bottomLeft.x < area.xMin || glyph.topRight.x > area.xMax ||
                                       glyph.bottomLeft.y < area.yMin || glyph.topRight.y > area.yMax))
                    return false;
            }
            // A word broken across two lines («STRIK / E») does not fit either: smaller type instead.
            for (int l = 1; l < info.lineCount; l++)
            {
                int first = info.lineInfo[l].firstCharacterIndex;
                if (first <= 0 || first >= info.characterCount) continue;
                if (char.IsLetterOrDigit(info.characterInfo[first - 1].character) && char.IsLetterOrDigit(info.characterInfo[first].character))
                    return false;
            }
            return true;
        }
    }
}
