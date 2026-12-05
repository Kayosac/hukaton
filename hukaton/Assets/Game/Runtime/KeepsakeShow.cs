using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace Hakaton.Game
{
    /// <summary>
    /// The previous owner's apron while the goblin talks about it (GameLoop.keepsakeLecture): its picture comes up out of
    /// the player (from under the screen) into the goblin's hands, as if he holds it up and turns it over, and when he is
    /// done it goes back down the same way, into the bag. A screen overlay of its own, made on first use.
    /// </summary>
    public sealed class KeepsakeShow : MonoBehaviour
    {
        /// <summary>Where its middle is held, against the goblin's middle (his sprite's centre): beside him, to his left
        /// (the player's right), held up a little, metres.</summary>
        public Vector3 holdOffset = new Vector3(.32f, .08f, 0);
        /// <summary>Its height in the world, metres: the item's own (LootItem.iconHeight, as on the display shelf).</summary>
        [Min(.05f)] public float worldHeight = .45f;
        /// <summary>The size on screen (canvas units) when it cannot be worked out from the camera.</summary>
        [Min(16)] public float heldSize = 260;
        [Min(.05f)] public float flySeconds = .45f;

        RectTransform frame;
        Image picture;
        Coroutine run;
        Camera view;
        float heldNow;
        float Held => heldNow > 0 ? heldNow : heldSize;

        /// <summary>The picture is up (flying or held).</summary>
        public bool Showing => run != null;

        /// <summary>
        /// Out of the player once <paramref name="started"/> holds (the first line is up), held by <paramref name="holder"/>
        /// while <paramref name="talking"/> holds, then back down into the bag.
        /// </summary>
        public void Play(Sprite icon, float height, Transform holder, Camera view, Func<bool> started, Func<bool> talking)
        {
            if (height > 0) worldHeight = height;
            this.view = view;
            if (!icon || talking == null) return;
            Build();
            if (run != null) StopCoroutine(run);
            picture.sprite = icon;
            picture.preserveAspect = true;
            run = StartCoroutine(Run(holder, started, talking));
        }

        void Build()
        {
            if (frame) return;
            var canvasGo = new GameObject("Keepsake show", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 40;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1;
            var go = new GameObject("Apron", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(canvasGo.transform, false);
            frame = (RectTransform)go.transform;
            frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(.5f, .5f);
            picture = go.GetComponent<Image>();
            picture.raycastTarget = false;
            frame.gameObject.SetActive(false);
        }

        /// <summary>The goblin's hands on the screen (canvas space), or the middle a little low without him.</summary>
        Vector2 HeldAt(Transform holder)
        {
            var canvas = (RectTransform)frame.parent;
            Vector2 size = canvas.rect.size;
            Vector2 fallback = new Vector2(0, -size.y * .08f);
            // The player's own camera (Camera.main may be another one in the shop).
            var cam = view && view.isActiveAndEnabled ? view : Camera.main;
            if (!holder || !cam) return fallback;
            Vector3 world = holder.position + cam.transform.right * holdOffset.x + Vector3.up * holdOffset.y;
            Vector3 screen = cam.WorldToScreenPoint(world);
            if (screen.z <= 0) return fallback;
            // As big as it stands on the shelf: its world height seen from here.
            Vector3 top = cam.WorldToScreenPoint(world + Vector3.up * worldHeight);
            float tall = Mathf.Abs(top.y - screen.y) / cam.pixelHeight * size.y;
            if (tall > 8) heldNow = tall;
            Vector2 p = new Vector2(screen.x / cam.pixelWidth - .5f, screen.y / cam.pixelHeight - .5f);
            p = Vector2.Scale(p, size);
            float half = Held * .55f;
            p.x = Mathf.Clamp(p.x, -size.x * .5f + half, size.x * .5f - half);
            p.y = Mathf.Clamp(p.y, -size.y * .5f + half, size.y * .5f - half);
            return p;
        }

        /// <summary>Under the bottom edge of the screen: the player, and the bag.</summary>
        Vector2 Below => new Vector2(0, -((RectTransform)frame.parent).rect.size.y * .5f - Held);

        IEnumerator Run(Transform holder, Func<bool> started, Func<bool> talking)
        {
            while (started != null && !started())
            {
                if (!talking()) { run = null; yield break; }
                yield return null;
            }
            frame.gameObject.SetActive(true);
            Vector2 at0 = HeldAt(holder);
            frame.sizeDelta = Vector2.one * Held;
            Vector2 from = Below;
            for (float t = 0; t < flySeconds; t += Time.unscaledDeltaTime)
            {
                float k = 1 - Mathf.Pow(1 - t / flySeconds, 3);
                frame.anchoredPosition = Vector2.LerpUnclamped(from, HeldAt(holder), k) + Vector2.up * Mathf.Sin(k * Mathf.PI) * 60;
                frame.localScale = Vector3.one * Mathf.Lerp(.35f, 1, k);
                frame.localRotation = Quaternion.Euler(0, 0, Mathf.Lerp(-25, 0, k));
                yield return null;
            }
            float held = 0;
            while (talking())
            {
                held += Time.unscaledDeltaTime;
                // In his hands: a little sway, as if he turns it over.
                frame.anchoredPosition = HeldAt(holder) + Vector2.up * Mathf.Sin(held * 3.1f) * 5;
                frame.sizeDelta = Vector2.one * Held;
                frame.localScale = Vector3.one;
                frame.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(held * 2.2f) * 4);
                yield return null;
            }
            Vector2 at = frame.anchoredPosition;
            Quaternion tilt = frame.localRotation;
            for (float t = 0; t < flySeconds; t += Time.unscaledDeltaTime)
            {
                float k = Mathf.Pow(t / flySeconds, 2);
                frame.anchoredPosition = Vector2.LerpUnclamped(at, Below, k) + Vector2.up * Mathf.Sin(k * Mathf.PI) * 40;
                frame.localScale = Vector3.one * Mathf.Lerp(1, .35f, k);
                frame.localRotation = Quaternion.Slerp(tilt, Quaternion.Euler(0, 0, 25), k);
                yield return null;
            }
            frame.gameObject.SetActive(false);
            run = null;
        }

        void OnDisable()
        {
            if (frame) frame.gameObject.SetActive(false);
            run = null;
        }
    }
}
