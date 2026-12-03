using UnityEngine;
using TMPro;
using Hakaton.Decks;
using Hakaton.Decks.Unity;

namespace Hakaton.Expeditions
{
    /// <summary>One physical card quad drawn with the two-sided Hakaton/Card shader.</summary>
    public sealed class CardView : MonoBehaviour
    {
        public MeshRenderer meshRenderer;
        [Header("Printed face")]
        public DeckPrototypeConfig catalogue;
        public MeshFilter faceMesh;
        public CardFaceLabels faceText;
        public Mesh cardQuad;
        Mesh printedFace;
        [Header("Upgrade mark (front only)")]
        public TMP_FontAsset levelFont;
        public Color levelMarkColor = Color.white;
        public Color levelPaperColor = new Color(.16f, .10f, .06f, 1);
        [Tooltip("Right/top inset in card UVs; negative values place the mark outside the card.")]
        public Vector2 levelMarkInset = new Vector2(0, -.005f);
        [Min(16)] public int levelMarkSize = 48;
        public int Level { get; private set; } = 1;
        // The physical face samples the saved TMP bitmap directly, so the mark follows its
        // depth, alpha, front/back and sorting rules without a second floating renderer.
        const int MaxMarkGlyphs = 16;
        const float LevelPaperPadding = 6f;
        readonly Vector4[] glyphUVs = new Vector4[MaxMarkGlyphs];
        readonly Vector4[] glyphRects = new Vector4[MaxMarkGlyphs];
        static readonly int FrontId = Shader.PropertyToID("_MainTex"), BackId = Shader.PropertyToID("_BackTex"),
            FlashId = Shader.PropertyToID("_Flash"), FlashColourId = Shader.PropertyToID("_FlashColor"),
            GlowId = Shader.PropertyToID("_Glow"), GlowColourId = Shader.PropertyToID("_GlowColor"),
            AlphaId = Shader.PropertyToID("_Alpha"), TintId = Shader.PropertyToID("_Tint");
        MaterialPropertyBlock block;
        Texture front, back;
        float flash, glow, alpha = 1;
        Color flashColour = Color.white, glowColour = new Color(1, .85f, .4f), tint = Color.white;

        MaterialPropertyBlock Block => block ??= new MaterialPropertyBlock();

        public void Show(Texture frontTexture, Texture backTexture, int level = 1)
        {
            Level = level;
            front = frontTexture;
            back = backTexture;
            flash = glow = 0;
            alpha = 1;
            tint = Color.white;
            bool wasEnabled = isActiveAndEnabled;
            gameObject.SetActive(true);
            Apply();
            // Activation binds through OnEnable. An already active, pooled card must bind its new face here.
            if (wasEnabled || !isActiveAndEnabled || !front) RefreshFaceText();
            ApplyLevelMark();
        }

        public void Hide() => gameObject.SetActive(false);
        public bool Visible => gameObject.activeSelf;
        public Texture Front => front;
        public Texture Back => back;

        public void SetFlash(float amount, Color colour) { flash = amount; flashColour = colour; Apply(); }
        public void SetGlow(float amount, Color colour) { glow = amount; glowColour = colour; Apply(); }
        public void SetAlpha(float amount) { alpha = amount; Apply(); }
        public void SetTint(Color colour) { tint = colour; Apply(); }
        public void SetOrder(int order) { meshRenderer.sortingOrder = order; }

        void Apply()
        {
            if (!meshRenderer) return;
            var b = Block;
            meshRenderer.GetPropertyBlock(b);
            if (front) b.SetTexture(FrontId, front);
            if (back) b.SetTexture(BackId, back);
            b.SetFloat("_FrontIsBack", front && front == back ? 1 : 0);
            b.SetFloat(FlashId, flash);
            b.SetColor(FlashColourId, flashColour);
            b.SetFloat(GlowId, glow);
            b.SetColor(GlowColourId, glowColour);
            b.SetFloat(AlphaId, alpha);
            b.SetColor(TintId, tint);
            meshRenderer.SetPropertyBlock(b);
        }

        public void RefreshFaceText()
        {
            if (!faceMesh || !faceText || !catalogue || !cardQuad) return;
            if (front == back || !catalogue.TryGetFace(front, out var title, out var lines) || lines == null || lines.Length == 0)
            {
                faceText.SetContent(string.Empty, null);
                faceMesh.sharedMesh = cardQuad;
                return;
            }
            faceText.SetContent(title, lines);
            if (!printedFace) printedFace = new Mesh { name = "Card with TMP lettering", hideFlags = HideFlags.DontSave };
            CardFaceMesh.Write(printedFace, cardQuad, faceText);
            faceMesh.sharedMesh = printedFace;
            var b = Block;
            meshRenderer.GetPropertyBlock(b);
            b.SetTexture("_CardTitleFont", faceText.titleFont.atlasTexture);
            b.SetTexture("_CardBodyFont", faceText.bodyFont.atlasTexture);
            b.SetColor("_CardTextInk", faceText.ink);
            meshRenderer.SetPropertyBlock(b);
        }

        void OnEnable()
        {
            if (catalogue) catalogue.FaceTextChanged += RefreshFaceText;
            if (front) RefreshFaceText();
        }

        void OnDisable()
        {
            if (catalogue) catalogue.FaceTextChanged -= RefreshFaceText;
        }

        void OnDestroy()
        {
            if (!printedFace) return;
            if (Application.isPlaying) Destroy(printedFace);
            else DestroyImmediate(printedFace);
        }

        void ApplyLevelMark()
        {
            if (!meshRenderer) return;
            var b = Block;
            meshRenderer.GetPropertyBlock(b);
            string mark = CardCopy.UpgradeMark(Level);
            int count = levelFont ? Mathf.Min(mark.Length, MaxMarkGlyphs) : 0;
            b.SetFloat("_LevelGlyphCount", count);
            var bounds = new Bounds(Vector3.zero, new Vector3(1, 1, .01f));
            if (count > 0)
            {
                var atlas = levelFont.atlasTexture;
                float scale = levelMarkSize / levelFont.faceInfo.pointSize;
                float right = 1 - levelMarkInset.x;
                float top = 1 - levelMarkInset.y;
                float bottom = top;
                for (int i = count - 1; i >= 0; i--)
                {
                    var glyph = levelFont.characterLookupTable[mark[i]].glyph;
                    var rect = glyph.glyphRect;
                    var metric = glyph.metrics;
                    float width = metric.width * scale / 256f;
                    float height = metric.height * scale / 384f;
                    glyphRects[i] = new Vector4(right - width, top - height, width, height);
                    bottom = Mathf.Min(bottom, top - height);
                    glyphUVs[i] = new Vector4((float)rect.x / atlas.width, (float)rect.y / atlas.height,
                        (float)rect.width / atlas.width, (float)rect.height / atlas.height);
                    right -= metric.horizontalAdvance * scale / 256f;
                }
                float left = glyphRects[0].x;
                var markRect = new Vector4(left - LevelPaperPadding / 256f, bottom - LevelPaperPadding / 384f,
                    1 - levelMarkInset.x - left + 2 * LevelPaperPadding / 256f, top - bottom + 2 * LevelPaperPadding / 384f);
                b.SetVector("_LevelMarkRect", markRect);
                bounds.Encapsulate(new Vector3(markRect.x - .5f, markRect.y - .5f, 0));
                bounds.Encapsulate(new Vector3(markRect.x + markRect.z - .5f, markRect.y + markRect.w - .5f, 0));
                b.SetColor("_LevelPaperColor", levelPaperColor);
                b.SetTexture("_LevelFont", atlas);
                b.SetColor("_LevelMarkColor", levelMarkColor);
                b.SetVectorArray("_LevelGlyphUVs", glyphUVs);
                b.SetVectorArray("_LevelGlyphRects", glyphRects);
            }
            meshRenderer.localBounds = bounds;
            meshRenderer.SetPropertyBlock(b);
        }

        /// <summary>Copies another card's faces (used when a hand card becomes a projectile or debris).</summary>
        public void CopyFrom(CardView other) => Show(other.front, other.back, other.Level);
    }
}
