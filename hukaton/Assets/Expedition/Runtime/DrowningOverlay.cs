using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Hakaton.Expeditions
{
    /// <summary>
    /// The drowning seen from inside: a murky water tint over the view and pixel bubbles the player breathes out,
    /// rising from the bottom of the screen. Lives on the HUD canvas, under the screen fade, so it sinks into the dark
    /// with the rest of the view. Made in code: a tint and a pool of bubble images with a pixel sprite.
    /// </summary>
    public sealed class DrowningOverlay : MonoBehaviour
    {
        // A bubble: an outlined pixel circle with a highlight, 12 px, drawn without smoothing.
        const int SpritePixels = 12;
        const int Pool = 48;
        static readonly Color Tint = new Color(.05f, .28f, .3f, 1);

        sealed class Bubble
        {
            public RectTransform rect;
            public Image image;
            public float age, life, speed, wobble, phase, size, x;
        }

        RectTransform area;
        Image tint;
        readonly List<Bubble> bubbles = new List<Bubble>();
        float tintAmount, tintTarget, trickle, trickleUntil;
        static Sprite bubbleSprite;

        /// <summary>The overlay on this canvas, made on first use.</summary>
        public static DrowningOverlay Ensure(Canvas canvas)
        {
            if (!canvas) return null;
            var found = canvas.GetComponentInChildren<DrowningOverlay>(true);
            if (found) return found;
            var go = new GameObject("Drowning overlay", typeof(RectTransform));
            go.transform.SetParent(canvas.transform, false);
            var overlay = go.AddComponent<DrowningOverlay>();
            overlay.Build();
            return overlay;
        }

        void Build()
        {
            area = (RectTransform)transform;
            area.anchorMin = Vector2.zero;
            area.anchorMax = Vector2.one;
            area.offsetMin = area.offsetMax = Vector2.zero;
            // Above the rest of the HUD: the hand and the hearts are seen through the water too.
            transform.SetAsLastSibling();
            var tintGo = new GameObject("Water", typeof(RectTransform));
            tintGo.transform.SetParent(transform, false);
            var tr = (RectTransform)tintGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one; tr.offsetMin = tr.offsetMax = Vector2.zero;
            tint = tintGo.AddComponent<Image>();
            tint.raycastTarget = false;
            tint.color = Color.clear;
            var sprite = BubbleSprite();
            for (int i = 0; i < Pool; i++)
            {
                var b = new GameObject("Bubble", typeof(RectTransform));
                b.transform.SetParent(transform, false);
                var image = b.AddComponent<Image>();
                image.sprite = sprite;
                image.raycastTarget = false;
                image.enabled = false;
                var rect = (RectTransform)b.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, 0);
                bubbles.Add(new Bubble { rect = rect, image = image, life = -1 });
            }
        }

        static Sprite BubbleSprite()
        {
            if (bubbleSprite) return bubbleSprite;
            int n = SpritePixels;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var rim = new Color(.82f, .97f, 1f, .95f);
            var body = new Color(.55f, .85f, .95f, .22f);
            var shine = new Color(1, 1, 1, 1);
            float c = (n - 1) / 2f, r = n / 2f - .5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    Color col = Color.clear;
                    if (d <= r + .2f) col = d >= r - 1.1f ? rim : body;
                    tex.SetPixel(x, y, col);
                }
            // The highlight, upper left.
            tex.SetPixel(3, n - 4, shine); tex.SetPixel(4, n - 4, shine); tex.SetPixel(3, n - 5, shine);
            tex.Apply();
            bubbleSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(.5f, .5f), 100);
            bubbleSprite.name = "Drowning bubble";
            return bubbleSprite;
        }

        /// <summary>Goes under: the water closes over the view and a gush of bubbles bursts out.</summary>
        public void Submerge(float trickleSeconds)
        {
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            tintTarget = .5f;
            trickleUntil = Time.unscaledTime + trickleSeconds;
            Burst(18, 1.2f);
        }

        /// <summary>A gasp: a burst of large bubbles (at each hit of the drowning).</summary>
        public void Burst(int count, float scale = 1)
        {
            for (int i = 0; i < count; i++) Spawn(scale, i * .035f);
        }

        /// <summary>Clears at once (the outing is over).</summary>
        public void Clear()
        {
            tintAmount = tintTarget = 0;
            trickleUntil = 0;
            if (tint) tint.color = Color.clear;
            foreach (var b in bubbles) { b.life = -1; b.image.enabled = false; }
        }

        void Spawn(float scale, float delay)
        {
            Bubble free = null;
            foreach (var b in bubbles) if (b.life < 0) { free = b; break; }
            if (free == null) return;
            float h = area.rect.height, w = area.rect.width;
            // Pixel steps: sizes snap to the sprite's pixel grid times a whole factor.
            int factor = Mathf.Max(1, Mathf.RoundToInt(h / 270f * Random.Range(.6f, 1.6f) * scale));
            free.size = SpritePixels * factor;
            // Out of the mouth: from just under the bottom edge near the middle, spreading upward.
            free.x = Random.Range(-.16f, .16f) * w;
            free.speed = h * Random.Range(.38f, .62f) / Mathf.Sqrt(factor * .8f);
            free.wobble = Random.Range(.012f, .03f) * w;
            free.phase = Random.Range(0, Mathf.PI * 2);
            free.life = Random.Range(1.5f, 2.3f);
            free.age = -delay;
            free.rect.sizeDelta = new Vector2(free.size, free.size);
            free.image.enabled = false;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (Time.unscaledTime < trickleUntil)
            {
                trickle -= dt;
                if (trickle <= 0) { trickle = Random.Range(.08f, .2f); Spawn(Random.Range(.5f, .9f), 0); }
            }
            tintAmount = Mathf.MoveTowards(tintAmount, tintTarget, dt * 2.2f);
            if (tint) tint.color = new Color(Tint.r, Tint.g, Tint.b, tintAmount);
            float h = area.rect.height;
            foreach (var b in bubbles)
            {
                if (b.life < 0) continue;
                b.age += dt;
                if (b.age < 0) continue;
                if (b.age >= b.life) { b.life = -1; b.image.enabled = false; continue; }
                b.image.enabled = true;
                float y = -b.size + b.age * b.speed * (1 + b.age * .35f);
                float x = b.x * (1 + b.age * .9f) + Mathf.Sin(b.phase + b.age * 7) * b.wobble;
                // Whole pixels of the bubble's own grid, so it moves in the game's chunky steps.
                float step = b.size / SpritePixels;
                b.rect.anchoredPosition = new Vector2(Mathf.Round(x / step) * step, Mathf.Round(y / step) * step);
                float fade = Mathf.Clamp01((b.life - b.age) / .35f) * Mathf.Clamp01(1 - y / (h * 1.05f));
                b.image.color = new Color(1, 1, 1, fade);
            }
        }
    }
}
