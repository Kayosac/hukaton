using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Hakaton.Feel
{
    /// <summary>
    /// A notice line that is hard to miss (Kayosac, 2026-12-05: the shop's notices were too quiet): bigger pixel letters on a
    /// plain black see-through plate wrapped round the text (Kayosac: «просто черной и полупрозрачной»), and on every new notice a hop of the whole plate and a warm
    /// flash of the letters fading back to their own colour. Added from code to a label already in the HUD
    /// (<see cref="Attach"/>), so the scene and the prefabs stay as they are.
    /// Without a panel the plate is its own: built behind the label and shown only while the label has text. With a panel
    /// (a plate the owner already fades, the label stretched inside it) it only sizes that panel round the text and frames it.
    /// Pixel text never scales or rotates: the hop moves by whole canvas units.
    /// </summary>
    public sealed class NoticePlate : MonoBehaviour
    {
        public static readonly Color PlateColour = new Color(0, 0, 0, .7f);
        public static readonly Color FrameColour = new Color(1f, .8f, .32f, .95f);
        public static readonly Color FlashColour = new Color(1f, .84f, .4f);
        /// <summary>Pixeloid is drawn for multiples of 9: 27 is three canvas units per font pixel.</summary>
        public const float FontSize = 27;
        public const float FlashSeconds = .8f, HopUnits = 12, PlateFadeSpeed = 9;
        /// <summary>Room between the text and the plate's edge, canvas units (left/right, top/bottom).</summary>
        public static readonly Vector2 Padding = new Vector2(22, 12);
        const float MinWidth = 260;

        TMP_Text label;
        RectTransform plate, labelRect;
        Image plateImage;
        bool ownPlate;
        Vector2 labelRest, plateRest, labelInset;
        float maxWidth;
        Color baseColour;
        string shown = "";
        float flashLeft;
        SpringFloat hop;

        /// <summary>The plate round the text (its own or the given panel).</summary>
        public RectTransform Plate => plate;

        /// <summary>
        /// Makes <paramref name="label"/> a loud notice. <paramref name="panel"/>: an existing plate the label is stretched in
        /// (its fading stays its owner's); null: a plate of its own is built behind the label. Idempotent.
        /// </summary>
        public static NoticePlate Attach(TMP_Text label, RectTransform panel = null)
        {
            if (!label) return null;
            var existing = label.GetComponent<NoticePlate>();
            if (existing) return existing;
            var notice = label.gameObject.AddComponent<NoticePlate>();
            notice.Setup(label, panel);
            return notice;
        }

        void Setup(TMP_Text text, RectTransform panel)
        {
            label = text;
            labelRect = label.rectTransform;
            baseColour = label.color;
            label.fontSize = FontSize;
            label.enableAutoSizing = false;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.horizontalAlignment = HorizontalAlignmentOptions.Center;
            ownPlate = !panel;
            if (ownPlate)
            {
                maxWidth = Mathf.Max(MinWidth, labelRect.rect.width);
                var go = new GameObject(label.gameObject.name + " plate", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                plate = (RectTransform)go.transform;
                plate.SetParent(labelRect.parent, false);
                plate.SetSiblingIndex(labelRect.GetSiblingIndex());
                plate.anchorMin = plate.anchorMax = labelRect.anchorMin;
                plate.pivot = new Vector2(.5f, 1);
                plateImage = go.GetComponent<Image>();
                plateImage.raycastTarget = false;
                plateImage.color = Color.clear;
                // A label anchored by its top: its text starts at its top edge.
                label.verticalAlignment = VerticalAlignmentOptions.Top;
            }
            else
            {
                plate = panel;
                plateImage = panel.GetComponent<Image>();
                // The label is stretched inside the panel: what is left round it stays.
                labelInset = -labelRect.sizeDelta;
                maxWidth = Mathf.Max(MinWidth, Mathf.Max(panel.rect.width, 900));
                label.verticalAlignment = VerticalAlignmentOptions.Middle;
            }
            if (plateImage)
            {
                plateImage.color = ownPlate ? Color.clear : PlateColour;
            }
            labelRest = labelRect.anchoredPosition;
            plateRest = plate.anchoredPosition;
        }

        void LateUpdate()
        {
            if (!label || !plate) return;
            float dt = Time.unscaledDeltaTime;
            string text = label.text ?? "";
            bool has = text.Length > 0;
            if (has && text != shown)
            {
                // A new notice: hop and flash.
                hop.Kick(HopUnits * 45f);
                flashLeft = FlashSeconds;
                Fit(text);
            }
            shown = text;

            flashLeft = Mathf.Max(0, flashLeft - dt);
            label.color = Color.Lerp(baseColour, FlashColour, flashLeft / FlashSeconds);

            float y = Mathf.Round(hop.Step(0, 5, .45f, dt));
            plate.anchoredPosition = plateRest + new Vector2(0, y);
            if (ownPlate)
            {
                labelRect.anchoredPosition = labelRest + new Vector2(0, y);
                var colour = PlateColour;
                colour.a = Mathf.MoveTowards(plateImage.color.a, has ? PlateColour.a : 0, PlateFadeSpeed * dt);
                plateImage.color = colour;
            }
        }

        /// <summary>Sizes the plate round <paramref name="text"/> as the label will lay it out.</summary>
        void Fit(string text)
        {
            if (ownPlate)
            {
                var size = label.GetPreferredValues(text, labelRect.rect.width, 0);
                float width = Mathf.Clamp(size.x, 0, maxWidth);
                plate.sizeDelta = new Vector2(Mathf.Round(Mathf.Max(MinWidth, width + 2 * Padding.x)), Mathf.Round(size.y + 2 * Padding.y));
                plate.anchoredPosition = plateRest = labelRest + new Vector2(0, Padding.y);
            }
            else
            {
                var size = label.GetPreferredValues(text, maxWidth - labelInset.x - 2 * Padding.x, 0);
                plate.sizeDelta = new Vector2(
                    Mathf.Round(Mathf.Clamp(size.x + labelInset.x + 2 * Padding.x, MinWidth, maxWidth)),
                    Mathf.Round(size.y + labelInset.y + 2 * Padding.y));
            }
        }
    }
}
