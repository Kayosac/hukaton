using UnityEngine;
using UnityEngine.UI;

namespace Hakaton.Decks.Unity
{
    /// <summary>Keeps the printed TMP fields on the face while its Image is dealt, resized or turned over.</summary>
    [ExecuteAlways]
    public sealed class CardFaceUI : MonoBehaviour
    {
        public MaskableGraphic surface;
        public DeckPrototypeConfig catalogue;
        public CardFaceLabels lettering;
        public CanvasGroup visibility;
        public bool fitCardAspect;

        Texture shown;
        bool bound;

        void OnEnable()
        {
            if (catalogue) catalogue.FaceTextChanged += RefreshText;
            RefreshText();
        }

        void OnDisable()
        {
            if (catalogue) catalogue.FaceTextChanged -= RefreshText;
        }

        void RefreshText() { bound = false; Refresh(); }
        void LateUpdate() => Refresh();

        public void Refresh()
        {
            if (!surface || !catalogue || !lettering || !visibility) return;
            Texture texture = null;
            if (surface is RawImage raw) texture = raw.texture;
            else if (surface is Image image && image.overrideSprite) texture = image.overrideSprite.texture;
            if (!bound || shown != texture)
            {
                bound = true;
                shown = texture;
                catalogue.TryGetFace(texture, out var title, out var lines);
                lettering.SetContent(title, lines);
            }
            var parent = surface.rectTransform;
            var rt = (RectTransform)transform;
            Vector2 pivot = parent.pivot;
            if (rt.pivot != pivot)
            {
                rt.pivot = pivot;
                rt.anchorMin = rt.anchorMax = pivot;
                rt.anchoredPosition = Vector2.zero;
            }
            float sx = parent.rect.width / CardFaceLabels.Width, sy = parent.rect.height / CardFaceLabels.Height;
            if (fitCardAspect) sx = sy = Mathf.Min(sx, sy);
            var scale = new Vector3(sx, sy, 1);
            if (rt.localScale != scale) rt.localScale = scale;
            float alpha = surface.enabled ? surface.color.a : 0;
            if (visibility.alpha != alpha) visibility.alpha = alpha;
        }
    }
}
