using System;
using System.Collections.Generic;
using Hakaton.Character;
using Hakaton.Feel;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Hakaton.Game
{
    /// <summary>
    /// The game's one-time lessons as a card in the middle of the screen (Kayosac, 2026-12-05: «Карточка с паузой»;
    /// before, they were a quiet line at the top that a card's notice could replace). While a card is up the world is
    /// frozen, the player's control is held and the screen behind is dimmed; E (or Enter, Space) closes it. Lessons come
    /// one at a time in the order asked, each at most once per game (<see cref="ShowOnce"/>; the ids shown are saved).
    /// A lesson waits while <see cref="CanOpen"/> says no (a fade, someone talking) and for its own delay.
    /// Built in code over its own overlay canvas, under the pause menu, in the HUD's pixel font.
    /// </summary>
    public sealed class TipCard : MonoBehaviour
    {
        public const string Heading = "Подсказка";
        public const string CloseHint = "E — понятно";
        /// <summary>A card stays at least this long (unscaled) before a key closes it: a press meant for the game does not.</summary>
        public const float MinOpenSeconds = .45f;
        const int SortingOrder = 110;
        const float Width = 820, FontSize = 27, HeadingSize = 18, HintSize = 18, FadeSpeed = 7;
        static readonly Color Dim = new Color(0, 0, 0, .55f);

        /// <summary>
        /// Lesson cards in a game played by tests (its save redirected, <see cref="GameSaveFolder.IsRedirected"/>): off unless a
        /// test turns them on, so the many tests that walk the game see the old notices and never stand frozen on a card.
        /// </summary>
        public static bool CardsInTests;

        /// <summary>Cards are given in this game: always for the player, in tests only when asked for.</summary>
        public static bool Active => CardsInTests || !GameSaveFolder.IsRedirected;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => CardsInTests = false;

        /// <summary>Whether a waiting lesson may open now (set by the game: no fade, no one talking…). Null: always.</summary>
        public Func<bool> CanOpen;
        public TimeFeel time;
        public PlayerControlGate control;

        readonly Queue<(string id, string text, float notBefore)> waiting = new Queue<(string, string, float)>();
        readonly HashSet<string> shown = new HashSet<string>();
        readonly List<string> history = new List<string>();

        Canvas canvas;
        CanvasGroup group;
        RectTransform plate;
        TMP_Text body, heading, hint;
        float openedAt, plateRest;
        int releaseAfterFrame = -1;
        SpringFloat hop;

        /// <summary>The lesson on screen now, or null.</summary>
        public string Current { get; private set; }
        public bool IsOpen => Current != null;
        /// <summary>Every lesson shown in this game session, in order (tests read it).</summary>
        public IReadOnlyList<string> History => history;
        /// <summary>Lessons asked for and still waiting their turn.</summary>
        public int Waiting => waiting.Count;

        /// <summary>
        /// Builds the card under <paramref name="host"/> in <paramref name="font"/>. The canvas stays off until a lesson opens.
        /// </summary>
        public static TipCard Create(Transform host, TMP_FontAsset font)
        {
            var root = new GameObject("Tip card", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
            root.transform.SetParent(host, false);
            var card = root.AddComponent<TipCard>();
            card.Build(font);
            return card;
        }

        void Build(TMP_FontAsset font)
        {
            canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            canvas.enabled = false;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            group = GetComponent<CanvasGroup>();
            group.alpha = 0;
            group.interactable = false;

            var dim = Child<Image>("Dim", transform);
            Stretch(dim.rectTransform);
            dim.color = Dim;

            var plateImage = Child<Image>("Plate", transform);
            plate = plateImage.rectTransform;
            plate.anchorMin = plate.anchorMax = new Vector2(.5f, .5f);
            plate.pivot = new Vector2(.5f, .5f);
            plateImage.color = NoticePlate.PlateColour;

            heading = Text("Heading", font, HeadingSize, NoticePlate.FrameColour);
            heading.text = Heading.ToUpperInvariant();
            body = Text("Text", font, FontSize, Color.white);
            hint = Text("Close hint", font, HintSize, NoticePlate.FlashColour);
            hint.text = CloseHint;
        }

        T Child<T>(string name, Transform parent) where T : Component
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(T));
            go.transform.SetParent(parent, false);
            var graphic = go.GetComponent<T>();
            if (graphic is Graphic g) g.raycastTarget = false;
            return graphic;
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        TMP_Text Text(string name, TMP_FontAsset font, float size, Color colour)
        {
            var text = Child<TextMeshProUGUI>(name, plate);
            if (font) text.font = font;
            text.fontSize = size;
            text.color = colour;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.Normal;
            var rect = text.rectTransform;
            rect.anchorMin = new Vector2(0, 1); rect.anchorMax = new Vector2(1, 1);
            rect.pivot = new Vector2(.5f, 1);
            return text;
        }

        /// <summary>
        /// Asks for the lesson <paramref name="id"/> with <paramref name="text"/>, shown after <paramref name="delay"/> unscaled
        /// seconds at the earliest. False when that lesson was shown (or asked for) before, or cards are off: the caller says it its usual way.
        /// </summary>
        public bool ShowOnce(string id, string text, float delay = 0)
        {
            if (!Active || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(text) || shown.Contains(id)) return false;
            shown.Add(id);
            waiting.Enqueue((id, text, Time.unscaledTime + delay));
            return true;
        }

        /// <summary>Has the lesson <paramref name="id"/> been shown or asked for in this game.</summary>
        public bool Given(string id) => shown.Contains(id);

        /// <summary>The ids of the lessons given, for the save.</summary>
        public string[] Save() { var ids = new string[shown.Count]; shown.CopyTo(ids); return ids; }

        /// <summary>Takes the saved ids (null: a save from before the cards; nothing given yet) and drops anything waiting.</summary>
        public void Restore(string[] ids)
        {
            Close();
            waiting.Clear();
            shown.Clear();
            if (ids != null) foreach (var id in ids) if (!string.IsNullOrEmpty(id)) shown.Add(id);
        }

        /// <summary>Closes the lesson on screen (E does it; tests and a scene change call it).</summary>
        public void Close()
        {
            if (!IsOpen) return;
            Current = null;
            FreezeTime(false);
            // The key that closed the card is still "pressed this frame" for everyone else: the counter takes E as
            // "close the shop", Space/Enter as "deal". Keep the player held and the keys waiting until the next frame.
            releaseAfterFrame = Time.frameCount;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (releaseAfterFrame >= 0 && Time.frameCount > releaseAfterFrame) { releaseAfterFrame = -1; Hold(false); }
            if (IsOpen)
            {
                // The pause menu over the card unfreezes time as it resumes: the card holds it while it is up.
                if (time && !GamePause.Paused) time.SetPaused(true);
                if (Time.unscaledTime - openedAt >= MinOpenSeconds && !GamePause.Paused && ClosePressed()) Close();
            }
            else if (waiting.Count > 0 && Time.unscaledTime >= waiting.Peek().notBefore && !GamePause.Suspended
                     && (CanOpen == null || CanOpen()))
                Open(waiting.Dequeue().text);

            group.alpha = Mathf.MoveTowards(group.alpha, IsOpen ? 1 : 0, FadeSpeed * dt);
            if (!IsOpen && group.alpha <= 0 && canvas.enabled) canvas.enabled = false;
            plate.anchoredPosition = new Vector2(0, plateRest + Mathf.Round(hop.Step(0, 5, .45f, dt)));
        }

        static bool ClosePressed()
        {
            var keyboard = Keyboard.current;
            return keyboard != null && (keyboard.eKey.wasPressedThisFrame || keyboard.enterKey.wasPressedThisFrame
                || keyboard.spaceKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame);
        }

        void Open(string text)
        {
            Current = text;
            history.Add(text);
            openedAt = Time.unscaledTime;
            Layout(text);
            canvas.enabled = true;
            hop.Snap(0);
            hop.Kick(-14 * 45f);
            Freeze(true);
        }

        // Heading, text and the close hint stacked inside the plate, the plate sized round them.
        void Layout(string text)
        {
            const float pad = 32, gap = 14;
            body.text = text;
            float inner = Width - 2 * pad;
            float headingHeight = heading.GetPreferredValues(heading.text, inner, 0).y;
            float bodyHeight = body.GetPreferredValues(text, inner, 0).y;
            float hintHeight = hint.GetPreferredValues(hint.text, inner, 0).y;
            float y = -pad;
            Place(heading, ref y, headingHeight, gap, pad);
            Place(body, ref y, bodyHeight, gap + 6, pad);
            Place(hint, ref y, hintHeight, 0, pad);
            plate.sizeDelta = new Vector2(Width, Mathf.Round(-y + pad));
            plateRest = 0;
        }

        static void Place(TMP_Text text, ref float y, float height, float gap, float pad)
        {
            var rect = text.rectTransform;
            rect.offsetMin = new Vector2(pad, 0);
            rect.offsetMax = new Vector2(-pad, 0);
            rect.anchoredPosition = new Vector2(0, Mathf.Round(y));
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, Mathf.Ceil(height));
            y -= Mathf.Ceil(height) + gap;
        }

        void Freeze(bool frozen)
        {
            FreezeTime(frozen);
            releaseAfterFrame = -1;
            Hold(frozen);
        }

        void FreezeTime(bool frozen)
        {
            // An open pause menu keeps the world frozen after the card closes.
            bool menu = GamePause.Paused;
            if (time) { if (frozen || !menu) time.SetPaused(frozen || menu); }
            else Time.timeScale = frozen || menu ? 0 : 1;
        }

        // Only this card's own claims: whatever else holds the player (the counter, a window) keeps its hold.
        void Hold(bool held)
        {
            if (control) control.SetBlocked(this, held);
            GamePause.Suspend(this, held);
        }

        void OnDestroy()
        {
            if (IsOpen) { Current = null; Freeze(false); }
            else if (releaseAfterFrame >= 0) { releaseAfterFrame = -1; Hold(false); }
        }
    }
}
