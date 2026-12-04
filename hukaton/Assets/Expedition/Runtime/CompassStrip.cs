using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Hakaton.Expeditions
{
    /// <summary>
    /// The compass strip across the top of the screen on an outing: the sides of the world (С, СВ, В, …) and ticks
    /// between them slide past as the view turns, the one straight ahead under the small mark in the middle. Only the
    /// sides of the world for now: nothing else is marked on it. North is +Z in the world.
    /// Built in code by the expedition HUD (<see cref="ExpeditionHud"/>), in its own font; the ends fade out softly.
    /// </summary>
    public sealed class CompassStrip : MonoBehaviour
    {
        [Tooltip("Width and height of the strip, in the HUD's units.")]
        public Vector2 size = new Vector2(360, 40);
        [Tooltip("How many degrees of the horizon the strip shows from end to end.")]
        [Range(60, 360)] public float span = 150;
        [Tooltip("How far each end fades out, in the HUD's units.")]
        [Min(0)] public int fade = 56;
        public float cardinalSize = 32, intercardinalSize = 21;
        public Color letterColour = new Color32(0xF5, 0xE4, 0xB7, 0xFF);
        public Color northColour = new Color32(0xF2, 0x8A, 0x6E, 0xFF);
        public Color tickColour = new Color(1, 1, 1, .55f);
        public Color shadowColour = new Color(0, 0, 0, .85f);

        static readonly string[] Names = { "С", "СВ", "В", "ЮВ", "Ю", "ЮЗ", "З", "СЗ" };

        ExpeditionWorld world;
        RectTransform strip, content;
        readonly List<(RectTransform mark, RectTransform shadow, float bearing)> marks = new List<(RectTransform, RectTransform, float)>();
        float shownHeading = float.NaN;

        /// <summary>The strip at the top middle of <paramref name="parent"/>, its letters in <paramref name="font"/>.</summary>
        public static CompassStrip Create(RectTransform parent, ExpeditionWorld world, TMP_FontAsset font, float top = 8)
        {
            var go = new GameObject("Compass strip", typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.pivot = new Vector2(.5f, 1);
            var compass = go.AddComponent<CompassStrip>();
            compass.world = world;
            rect.anchoredPosition = new Vector2(0, -top);
            rect.sizeDelta = compass.size;
            compass.Build(font);
            return compass;
        }

        void Build(TMP_FontAsset font)
        {
            strip = (RectTransform)transform;
            var mask = gameObject.AddComponent<RectMask2D>();
            mask.softness = new Vector2Int(fade, 0);
            content = new GameObject("Marks", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(strip, false);
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(.5f, .5f);
            content.sizeDelta = Vector2.zero;
            float h = size.y;
            for (int step = 0; step < 24; step++)
            {
                float bearing = step * 15;
                if (step % 3 == 0)
                {
                    int i = step / 3;
                    bool cardinal = i % 2 == 0;
                    var colour = i == 0 ? northColour : letterColour;
                    var shadow = Letter(font, Names[i], cardinal ? cardinalSize : intercardinalSize, shadowColour);
                    var letter = Letter(font, Names[i], cardinal ? cardinalSize : intercardinalSize, colour);
                    marks.Add((letter, shadow, bearing));
                }
                else
                {
                    var tick = Bar(new Vector2(2, h * .22f), tickColour);
                    marks.Add((tick, null, bearing));
                }
            }
            // The mark straight ahead: a short bar under the strip's middle, over the letters.
            var ahead = Bar(new Vector2(2, h * .2f), letterColour);
            ahead.SetParent(strip, false);
            ahead.anchorMin = ahead.anchorMax = new Vector2(.5f, 0);
            ahead.pivot = new Vector2(.5f, 0);
            ahead.anchoredPosition = Vector2.zero;
        }

        RectTransform Letter(TMP_FontAsset font, string text, float fontSize, Color colour)
        {
            var go = new GameObject(text, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(content, false);
            rect.sizeDelta = new Vector2(60, size.y);
            var label = go.AddComponent<TextMeshProUGUI>();
            if (font) label.font = font;
            label.text = text;
            label.fontSize = fontSize;
            label.color = colour;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;
            return rect;
        }

        RectTransform Bar(Vector2 barSize, Color colour)
        {
            var go = new GameObject("Tick", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(content, false);
            rect.sizeDelta = barSize;
            var image = go.GetComponent<Image>();
            image.color = colour;
            image.raycastTarget = false;
            return rect;
        }

        /// <summary>Degrees clockwise from north (+Z) of a forward direction.</summary>
        public static float Heading(Vector3 forward) => Mathf.Repeat(Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg, 360);

        /// <summary>Where a bearing sits on the strip, in its units from the middle (+ to the right), seen facing <paramref name="heading"/>.</summary>
        /// <summary>Marks sit this far above the middle so the ahead bar stays clear of the letters.</summary>
        const float Lift = 4;

        public static float Offset(float bearing, float heading, float width, float span) => Mathf.DeltaAngle(heading, bearing) * width / span;

        void LateUpdate()
        {
            bool show = world && world.Running && !world.InPrologue && world.viewCamera;
            if (content.gameObject.activeSelf != show) content.gameObject.SetActive(show);
            foreach (Transform child in strip) if (child != content && child.gameObject.activeSelf != show) child.gameObject.SetActive(show);
            if (!show) return;
            float heading = Heading(world.viewCamera.transform.forward);
            if (Mathf.Abs(Mathf.DeltaAngle(heading, shownHeading)) < .05f) return;
            shownHeading = heading;
            float half = size.x * .5f + 40;
            foreach (var (mark, shadow, bearing) in marks)
            {
                float x = Mathf.Round(Offset(bearing, heading, size.x, span));
                bool inView = Mathf.Abs(x) < half;
                if (mark.gameObject.activeSelf != inView) mark.gameObject.SetActive(inView);
                if (shadow && shadow.gameObject.activeSelf != inView) shadow.gameObject.SetActive(inView);
                if (!inView) continue;
                mark.anchoredPosition = new Vector2(x, Lift);
                if (shadow) shadow.anchoredPosition = new Vector2(x + 1, Lift - 1);
            }
        }
    }
}
