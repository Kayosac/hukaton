using System;
using System.Collections;
using Hakaton.Feel;
using Hakaton.SpecialItems;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Hakaton.Backroom
{
    /// <summary>
    /// A special item on the goblin dealer's table, in its own place left or right of the card row (board
    /// «Спецпредметы»): always there once it is open and not bought, in its own colours. Deals in with the cards, lifts and shows its price
    /// under the pointer, blinks while it is new (until the pointer first finds it), shakes on a refusal. While the dealer
    /// talks about it (his introduction, «берёшь?») it is held up in the middle of the screen (<see cref="Present"/>);
    /// when bought it comes up to the middle, then leaves into the bag.
    /// </summary>
    public sealed class SpecialItemOfferView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        public RectTransform body;
        public Image icon;
        [Tooltip("The price over the item, shown under the pointer.")]
        public TMP_Text price;
        public CanvasGroup group;
        public float hoverLift = 18;
        [Min(1)] public float hoverScale = 1.08f;
        [Tooltip("A new item blinks (its own picture) until the pointer first finds it.")]
        [Range(0, 1)] public float blinkMinimumAlpha = .35f;
        [Min(.1f)] public float blinkFrequency = 2.2f;
        [Tooltip("The panel under the item: when it is bought it slides off to its own side.")]
        public RectTransform panel;
        public float panelExit = 220;
        [Header("Bought")]
        [Tooltip("Where it is held up when bought, in the table's space, and how much bigger it gets there.")]
        public Vector2 inspectAt = new Vector2(0, 40);
        [Min(1)] public float inspectScale = 2.2f;
        [Min(.05f)] public float riseSeconds = .35f;
        [Min(0)] public float holdSeconds = .8f;
        [Min(.05f)] public float leaveSeconds = .35f;
        [Header("Glow while held up")]
        [Tooltip("A soft turning radiance behind the item while it is held up in the middle (introduced or bought).")]
        public Color glowColor = new Color(1, .84f, .42f, .9f);
        [Tooltip("The radiance's size against the item's own.")]
        [Min(1)] public float glowSize = 2.1f;
        [Tooltip("Turns per second of the rays; the fainter second layer turns the other way, slower.")]
        public float glowTurn = .07f;

        public event Action<SpecialItemOfferView> Clicked, Hovered, Left;
        /// <summary>Back in its place after being held up (<see cref="Present"/>): the table sets whether it takes the pointer now.</summary>
        public event Action<SpecialItemOfferView> Settled;
        public SpecialItemDefinition Item { get; private set; }
        public bool IsNew { get; set; }
        public bool Busy => flight != null;
        /// <summary>The pointer is on it (and it is not flying).</summary>
        public bool Hovering => hovering && flight == null;

        SpringFloat lift, scale, shake;
        Vector2 home;
        bool hovering;
        float dealDelay;
        Coroutine flight;
        Vector2 iconHome, panelHome;
        Image panelImage;
        int homeSibling = -1;
        RectTransform glowRays, glowHalo;
        Image glowRaysImage, glowHaloImage;
        float glowSpin;
        static Sprite raysSprite, haloSprite;

        void Awake()
        {
            home = body.anchoredPosition;
            if (icon) iconHome = icon.rectTransform.anchoredPosition;
            if (panel) { panelHome = panel.anchoredPosition; panelImage = panel.GetComponent<Image>(); }
            homeSibling = transform.GetSiblingIndex();
            Hide();
        }

        /// <summary>Its current place among its siblings becomes the one it goes back to after being held up.</summary>
        public void RememberHome() => homeSibling = transform.GetSiblingIndex();

        public void Deal(SpecialItemDefinition item, bool isNew, float delay)
        {
            Item = item;
            IsNew = isNew;
            gameObject.SetActive(true);
            if (flight != null) { StopCoroutine(flight); flight = null; }
            if (icon) { icon.sprite = item.tableSprite ? item.tableSprite : item.menuIcon; icon.color = Color.white; }
            if (price) price.text = "";
            if (group) { group.alpha = 1; group.interactable = group.blocksRaycasts = true; }
            hovering = false;
            lift.Snap(-420);
            scale.Snap(.6f);
            shake.Snap(0);
            dealDelay = delay;
            Apply();
        }

        public void Hide()
        {
            if (flight != null) { StopCoroutine(flight); flight = null; }
            ResetPose();
            Item = null;
            hovering = false;
            gameObject.SetActive(false);
        }

        public void Refuse() => shake.Kick(80);

        /// <summary>Bought: the item (not its panel) up to the middle over the cards, held a moment, then off into the bag. <paramref name="done"/> when gone.</summary>
        public void Lift(Action done, Action stowed, Func<bool> keepShowing = null)
        {
            if (flight != null) StopCoroutine(flight);
            flight = StartCoroutine(Fly(done, stowed, keepShowing));
        }

        /// <summary>
        /// Held up in the middle of the screen, over the cards, while <paramref name="showing"/> holds (he talks about it),
        /// then back to its place on the table. A purchase meanwhile (<see cref="Lift"/>) carries on from the middle.
        /// </summary>
        public void Present(Func<bool> showing)
        {
            if (flight != null || !Item) return;
            flight = StartCoroutine(Show(showing));
        }

        IEnumerator Show(Func<bool> showing)
        {
            hovering = false;
            if (price) price.text = "";
            if (group) group.blocksRaycasts = false;
            if (icon) icon.color = Color.white;
            // Dealt in a moment ago (the table just opened): it lands in its place at its own size first, and only
            // then comes up to the middle; otherwise it rises from under the screen, shrunk by the deal.
            for (float waited = 0; waited < 2 && (dealDelay > 0 || Mathf.Abs(lift.Value) > .5f || Mathf.Abs(scale.Value - 1) > .01f); waited += Time.unscaledDeltaTime)
            {
                float dt = Time.unscaledDeltaTime;
                if (dealDelay > 0) dealDelay -= dt;
                else
                {
                    lift.Step(0, 9, .55f, dt);
                    scale.Step(1, 9, .5f, dt);
                }
                Apply();
                yield return null;
            }
            dealDelay = 0;
            lift.Snap(0);
            scale.Snap(1);
            Apply();
            var iconRect = icon.rectTransform;
            transform.SetAsLastSibling();
            Vector3 from = iconRect.position;
            Vector3 to = transform.parent.TransformPoint(inspectAt);
            for (float t = 0; t < riseSeconds; t += Time.unscaledDeltaTime)
            {
                float k = 1 - Mathf.Pow(1 - t / riseSeconds, 3);
                iconRect.position = Vector3.LerpUnclamped(from, to, k);
                iconRect.localScale = Vector3.one * Mathf.Lerp(1, inspectScale, k);
                Glow(k);
                yield return null;
            }
            iconRect.position = to;
            iconRect.localScale = Vector3.one * inspectScale;
            for (float t = 0; showing == null || showing(); t += Time.unscaledDeltaTime)
            {
                iconRect.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(t * 2.4f) * 2.5f);
                Glow(1);
                yield return null;
            }
            Quaternion tilt = iconRect.localRotation;
            for (float t = 0; t < riseSeconds; t += Time.unscaledDeltaTime)
            {
                float k = 1 - Mathf.Pow(1 - t / riseSeconds, 3);
                iconRect.position = Vector3.LerpUnclamped(to, from, k);
                iconRect.localScale = Vector3.one * Mathf.Lerp(inspectScale, 1, k);
                iconRect.localRotation = Quaternion.Slerp(tilt, Quaternion.identity, k);
                Glow(1 - k);
                yield return null;
            }
            Glow(0);
            flight = null;
            ResetPose();
            if (group) group.blocksRaycasts = group.interactable;
            Settled?.Invoke(this);
        }

        /// <summary>The bought item's show is skipped: gone at once.</summary>
        public void Finish(Action stowed)
        {
            if (flight == null) return;
            StopCoroutine(flight);
            flight = null;
            stowed?.Invoke();
            Hide();
        }

        IEnumerator Fly(Action done, Action stowed, Func<bool> keepShowing)
        {
            if (price) price.text = "";
            if (group) group.blocksRaycasts = false;
            if (icon) icon.color = Color.white;
            var iconRect = icon.rectTransform;
            float side = Mathf.Sign(((RectTransform)transform).anchoredPosition.x == 0 ? -1 : ((RectTransform)transform).anchoredPosition.x);
            // Only the item flies to the middle, over the cards; its panel slides off to its own side.
            transform.SetAsLastSibling();
            Vector3 from = iconRect.position;
            Vector3 to = transform.parent.TransformPoint(inspectAt);
            for (float t = 0; t < riseSeconds; t += Time.unscaledDeltaTime)
            {
                float k = 1 - Mathf.Pow(1 - t / riseSeconds, 3);
                iconRect.position = Vector3.LerpUnclamped(from, to, k);
                iconRect.localScale = Vector3.one * Mathf.Lerp(1, inspectScale, k);
                Panel(side, k);
                Glow(k);
                yield return null;
            }
            iconRect.position = to;
            iconRect.localScale = Vector3.one * inspectScale;
            Panel(side, 1);
            // Held up while the dealer still talks about it (keepShowing), at least holdSeconds.
            for (float t = 0; t < holdSeconds || keepShowing != null && keepShowing(); t += Time.unscaledDeltaTime)
            {
                iconRect.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(t * 9) * 3 * Mathf.Lerp(1, .4f, Mathf.Clamp01(t - holdSeconds)));
                Glow(1);
                yield return null;
            }
            iconRect.localRotation = Quaternion.identity;
            stowed?.Invoke();
            Vector3 away = to + transform.parent.TransformVector(new Vector3(-40, -520, 0));
            for (float t = 0; t < leaveSeconds; t += Time.unscaledDeltaTime)
            {
                float k = t / leaveSeconds;
                k *= k;
                iconRect.position = Vector3.LerpUnclamped(to, away, k);
                iconRect.localScale = Vector3.one * Mathf.Lerp(inspectScale, .4f, k);
                iconRect.localRotation = Quaternion.Euler(0, 0, k * 220);
                // The radiance stays in the middle and dies away as the item leaves it.
                Glow(1 - Mathf.Clamp01(t / leaveSeconds * 2.5f), to);
                yield return null;
            }
            flight = null;
            Hide();
            done?.Invoke();
        }

        /// <summary>
        /// The radiance behind the held-up item: two soft layers of rays turning opposite ways round a warm halo, sized
        /// from the item, at <paramref name="strength"/> 0 … 1 (0 hides it). Behind the icon, never over it, and never
        /// catches the pointer.
        /// </summary>
        void Glow(float strength, Vector3? at = null)
        {
            if (strength <= 0)
            {
                if (glowRays) glowRays.gameObject.SetActive(false);
                if (glowHalo) glowHalo.gameObject.SetActive(false);
                return;
            }
            if (!icon) return;
            if (!glowRays) (glowRays, glowRaysImage) = GlowLayer("Glow rays", RaysSprite());
            if (!glowHalo) (glowHalo, glowHaloImage) = GlowLayer("Glow halo", HaloSprite());
            var iconRect = icon.rectTransform;
            // Behind the icon in its own parent: the halo at the back, the rays between it and the icon.
            int index = iconRect.GetSiblingIndex();
            if (glowRays.GetSiblingIndex() != index - 1 || glowHalo.GetSiblingIndex() != index - 2)
            {
                glowHalo.SetAsLastSibling();
                glowRays.SetAsLastSibling();
                index = iconRect.GetSiblingIndex();
                glowHalo.SetSiblingIndex(index);
                glowRays.SetSiblingIndex(index + 1);
            }
            float k = Mathf.SmoothStep(0, 1, strength);
            var size = iconRect.rect.size;
            float side = Mathf.Max(size.x, size.y) * glowSize;
            glowSpin += Time.unscaledDeltaTime * 360 * glowTurn;
            float breathe = 1 + .04f * Mathf.Sin(Time.unscaledTime * 2.1f);
            foreach (var (layer, image, scaleBy, turn, alpha) in new[] {
                (glowHalo, glowHaloImage, .8f, 0f, .75f), (glowRays, glowRaysImage, 1f, 1f, 1f) })
            {
                layer.gameObject.SetActive(true);
                layer.position = at ?? iconRect.position;
                layer.sizeDelta = Vector2.one * side;
                layer.localScale = iconRect.localScale * (scaleBy * breathe * Mathf.Lerp(.6f, 1, k));
                layer.localRotation = Quaternion.Euler(0, 0, -glowSpin * turn);
                var c = glowColor;
                c.a *= alpha * k;
                image.color = c;
            }
        }

        (RectTransform, Image) GlowLayer(string name, Sprite sprite)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(icon.rectTransform.parent, false);
            rect.anchorMin = rect.anchorMax = icon.rectTransform.anchorMin;
            rect.pivot = new Vector2(.5f, .5f);
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            image.preserveAspect = true;
            go.SetActive(false);
            return (rect, image);
        }

        /// <summary>Soft rays fading to nothing at the edge: 14 broad ones, a fainter 7 between, no hard line anywhere.</summary>
        static Sprite RaysSprite()
        {
            if (raysSprite) return raysSprite;
            return raysSprite = Radial("Special item glow rays", (r, a) =>
            {
                float broad = Mathf.Pow(.5f + .5f * Mathf.Cos(a * 14), 2.2f);
                float fine = Mathf.Pow(.5f + .5f * Mathf.Cos(a * 7 + 1.3f), 4) * .45f;
                float rays = Mathf.Clamp01(broad + fine);
                float fade = 1 - Edge(.15f, 1, r);   // out to the edge
                float core = 1 - Edge(0, .32f, r);   // no rays meeting in a point: the middle is plain glow
                return Mathf.Clamp01(fade * fade * Mathf.Lerp(rays, .8f, core));
            });
        }

        /// <summary>A round warm halo, brightest behind the item, gone well before the edge.</summary>
        static Sprite HaloSprite()
        {
            if (haloSprite) return haloSprite;
            return haloSprite = Radial("Special item glow halo", (r, a) => { float f = 1 - Edge(0, .9f, r); return f * f; });
        }

        /// <summary>0 below <paramref name="low"/>, 1 above <paramref name="high"/>, a smooth S between.</summary>
        static float Edge(float low, float high, float x)
        {
            float t = Mathf.Clamp01((x - low) / (high - low));
            return t * t * (3 - 2 * t);
        }

        static Sprite Radial(string name, Func<float, float, float> alphaAt)
        {
            const int N = 256;
            var texture = new Texture2D(N, N, TextureFormat.RGBA32, true) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var pixels = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = (x + .5f) / N * 2 - 1, dy = (y + .5f) / N * 2 - 1;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = r >= 1 ? 0 : alphaAt(r, Mathf.Atan2(dy, dx));
                    pixels[y * N + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255));
                }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            // A full quad: a tight outline would cut the soft edge off along a hard line.
            return Sprite.Create(texture, new Rect(0, 0, N, N), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect);
        }

        /// <summary>The panel slides off towards its own side of the screen and fades (<paramref name="k"/> 0 … 1).</summary>
        void Panel(float side, float k)
        {
            if (!panel) return;
            panel.anchoredPosition = panelHome + new Vector2(side * panelExit * k, 0);
            if (panelImage) panelImage.color = new Color(1, 1, 1, 1 - k);
        }

        /// <summary>Back to rest after a purchase: the icon in its place, the panel under it.</summary>
        void ResetPose()
        {
            Glow(0);
            if (icon)
            {
                var iconRect = icon.rectTransform;
                iconRect.anchoredPosition = iconHome;
                iconRect.localScale = Vector3.one;
                iconRect.localRotation = Quaternion.identity;
            }
            if (panel) panel.anchoredPosition = panelHome;
            if (panelImage) panelImage.color = Color.white;
            if (homeSibling >= 0 && transform.parent && homeSibling < transform.parent.childCount) transform.SetSiblingIndex(homeSibling);
        }

        void Update()
        {
            if (flight != null) return;
            float dt = Time.unscaledDeltaTime;
            if (dealDelay > 0) { dealDelay -= dt; return; }
            lift.Step(hovering ? hoverLift : 0, 9, .55f, dt);
            scale.Step(hovering ? hoverScale : 1, 9, .5f, dt);
            shake.Step(0, 18, .2f, dt);
            if (icon && IsNew)
            {
                float wave = .5f + .5f * Mathf.Cos(Time.unscaledTime * blinkFrequency * Mathf.PI * 2);
                icon.color = new Color(1, 1, 1, Mathf.Lerp(blinkMinimumAlpha, 1, wave));
            }
            else if (icon) icon.color = Color.white;
            Apply();
        }

        void Apply()
        {
            body.anchoredPosition = new Vector2(Mathf.Round(shake.Value * .1f), Mathf.Round(lift.Value));
            body.localScale = Vector3.one * scale.Value;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (flight != null || !Item) return;
            hovering = true;
            scale.Kick(1.5f);
            if (price) price.text = Item.price.ToString();
            Hovered?.Invoke(this);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            hovering = false;
            if (price) price.text = "";
            Left?.Invoke(this);
        }

        /// <summary>
        /// The price stands beside the item, on the side towards the middle of the screen (<paramref name="side"/> +1:
        /// to its right, -1: to its left), not over it.
        /// </summary>
        public void PriceTowards(float side)
        {
            if (!price) return;
            var rect = price.rectTransform;
            float s = side >= 0 ? 1 : -1;
            rect.anchorMin = rect.anchorMax = new Vector2(s > 0 ? 1 : 0, .5f);
            rect.pivot = new Vector2(s > 0 ? 0 : 1, .5f);
            rect.anchoredPosition = new Vector2(s * 8, 0);
            price.alignment = s > 0 ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
            // white with a black outline, so it does not melt into the yellow plate
            price.color = Color.white;
            price.outlineWidth = .28f;
            price.outlineColor = Color.black;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (flight != null || !Item || eventData.button != PointerEventData.InputButton.Left) return;
            Clicked?.Invoke(this);
        }
    }
}
