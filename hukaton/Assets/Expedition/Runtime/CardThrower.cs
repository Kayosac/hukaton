using System;
using System.Collections.Generic;
using Hakaton.Character;
using Hakaton.Decks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Hakaton.Expeditions
{
    /// <summary>Limits on what the player may do with the hand (the tutorial's instruction cards).</summary>
    public interface IThrowRules
    {
        bool CanSelect(CardCopy card);
        bool CanThrow(CardCopy card);
        bool CanDiscard();
        void Discarded();
    }

    /// <summary>
    /// Expedition input and the throw itself. Hold LMB to charge, release LMB to throw; Shift stays a plain sprint,
    /// also while charging. RMB cancels. Wheel / 1–9, 0 (also on the numpad; 0 is the tenth card) select from the one shared hand,
    /// R held for <see cref="ExpeditionSettings.discardHold"/> discards the hand (a new one is drawn; in the cave prologue a press
    /// is enough), E picks up. «Пора домой» goes home after LMB is held for <see cref="ExpeditionSettings.returnHold"/>, counted
    /// only from a press made once the card is selected. Charging never changes card power — only flight speed and range.
    /// </summary>
    [DefaultExecutionOrder(-225)]
    public sealed class CardThrower : MonoBehaviour
    {
        public ExpeditionWorld world;
        public FirstPersonInput input;
        public PlayerControlGate control;
        [Tooltip("Solid glowing preview of the first moments of flight (material Fx Aim trajectory: thin white core, halo in the card's colour).")]
        public LineRenderer trajectory;
        [Tooltip("Camera-space point where a card physically leaves the hand.")]
        public Transform launchSocket;
        [Tooltip("Width of the preview in its middle, on screen with its glow, pixels at 1080 lines; the bright core is about a fifth of it. Scales with the window height, the same at any distance.")]
        [Min(.5f)] public float previewWidthPixels = 16;
        [Tooltip("Width at the two ends, as a share of the middle: the stripe thins out towards both ends.")]
        [Range(0, 1)] public float previewEndWidth = .15f;
        [Tooltip("How soon the stripe swells from its ends: below 1 it fills out quickly and stays thick longer, above 1 it is thick only right in the middle.")]
        [Range(.2f, 3)] public float previewTaperPower = .7f;
        [Tooltip("Share of the stripe's screen length at each end over which it fades in from (and out to) full transparency.")]
        [Range(.01f, .5f)] public float previewFadeShare = .3f;
        [Tooltip("Screen length of one line segment, pixels at 1080 lines: the path is cut into pieces of this length so the width stays exact along it.")]
        [Min(1)] public float previewDashPixels = 12;
        [Tooltip("The preview starts this far along the flight, metres, so it does not sprout from the card in the hand.")]
        [Min(0)] public float previewStartOffset = .25f;
        [Tooltip("Залп («Веер»): заранее настроенные линии путей боковых карт (дети рядом с trajectory, тот же материал), до 6 — " +
                 "веер III из 7 карт. Рантайм их только включает, выключает и задаёт точки; линий меньше, чем боковых карт, — " +
                 "лишние пути не рисуются.")]
        public LineRenderer[] volleyLines = new LineRenderer[0];
        [Tooltip("A volley («Веер»): width of the side cards' paths as a share of the middle one.")]
        [Range(.1f, 1)] public float volleySideWidth = .5f;
        [Tooltip("A volley («Веер»): opacity of the side cards' paths.")]
        [Range(.1f, 1)] public float volleySideAlpha = .75f;

        public ThrowPreparation Preparation { get; } = new ThrowPreparation();
        /// <summary>R being held to discard the hand (the HUD shows its ring).</summary>
        public HoldGesture DiscardHold { get; } = new HoldGesture();
        /// <summary>LMB being held on «Пора домой» to go back to the shop (the HUD shows its ring).</summary>
        public HoldGesture ReturnHold { get; } = new HoldGesture();
        /// <summary>Optional limits (the cave's instruction cards: strict order, R only after two throws).</summary>
        public IThrowRules rules;
        public event Action<CardCopy> Thrown;
        /// <summary>Every throw of any thrower, right after <see cref="Thrown"/>. Static so card effect assets (Эхо
        /// remembers the last card thrown) can listen without a scene reference.</summary>
        public static event Action<CardThrower, CardCopy> AnyThrown;
        public event Action SelectionChanged;
        public bool HasThrown { get; private set; }

        // Keys for the hand's cards in order: 1–9, then 0 for the tenth (the numpad mirrors them).
        static readonly Key[] CardKeys =
            { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0 };
        static readonly Key[] NumpadCardKeys =
            { Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7, Key.Numpad8, Key.Numpad9, Key.Numpad0 };

        int selectedId = int.MinValue, selectedIndex;
        float nextDiscard;
        // The frame «Пора домой» became the selected card: only a press after it counts towards going home.
        int returnSelectedFrame = -1;
        bool returnWasInHand, fullChargeCued;
        readonly Vector3[] previewPoints = new Vector3[128];
        readonly Gradient previewGradient = new Gradient();
        readonly GradientColorKey[] previewColours = new GradientColorKey[2];
        readonly GradientAlphaKey[] previewAlphas = new GradientAlphaKey[6];
        // The preview as drawn: one vertex per piece, a fixed screen length apart.
        const int MaxDashPoints = 512, WidthKeys = 24;
        readonly Vector3[] dashPoints = new Vector3[MaxDashPoints];
        // Length of the drawn line from its start to each dash point, metres (the LineRenderer keys width and colour by it).
        readonly float[] dashLengths = new float[MaxDashPoints];
        readonly Keyframe[] widthKeys = new Keyframe[WidthKeys];
        readonly AnimationCurve widthCurve = new AnimationCurve();
        readonly Vector3[] volleyVelocities = new Vector3[16];

        public CardCopy Selected
        {
            get
            {
                var trip = world.workshop.Model?.Current;
                if (trip == null || trip.Completed) return null;
                var hand = trip.Deck.Hand;
                if (hand.Count == 0) return null;
                for (int i = 0; i < hand.Count; i++)
                    if (hand[i].Id == selectedId) { selectedIndex = i; return hand[i]; }
                // The selected copy left the hand: keep the same position in the fan instead of jumping.
                int index = Mathf.Clamp(selectedIndex, 0, hand.Count - 1);
                selectedId = hand[index].Id;
                return hand[index];
            }
        }

        /// <summary>
        /// True while «Пора домой» is the selected card and may be used: holding LMB (a fresh press) for
        /// <see cref="ExpeditionSettings.returnHold"/> takes the player home.
        /// </summary>
        public bool ReturnReady
        {
            get
            {
                var card = Selected;
                return card != null && card.IsReturn && (rules == null || rules.CanThrow(card));
            }
        }

        /// <summary>R would discard something right now: the hand holds a card other than «Пора домой», the rules allow it
        /// and the short cooldown after the last discard is over.</summary>
        public bool DiscardAvailable
        {
            get
            {
                if (!world.Running || Time.time < nextDiscard) return false;
                if (rules != null && !rules.CanDiscard()) return false;
                var trip = world.workshop.Model?.Current;
                if (trip == null || trip.Completed) return false;
                foreach (var card in trip.Deck.Hand) if (!card.IsReturn) return true;
                return false;
            }
        }

        void Update()
        {
            if (!world.Running || !control.GameplayActive) { Cancel(); CancelHolds(); return; }
            if (control.CapturedThisFrame) return;
            TrackReturnCard();
            var keys = Keyboard.current;
            var mouse = Mouse.current;
            if (mouse == null) return;
            if (keys != null)
            {
                // The cave prologue teaches R as a press (its instruction card); everywhere else the hand goes only after a hold.
                if (world.InPrologue)
                {
                    DiscardHold.Cancel();
                    if (keys.rKey.wasPressedThisFrame) Discard();
                }
                else if (DiscardHold.Tick(keys.rKey.wasPressedThisFrame, keys.rKey.isPressed, Time.deltaTime,
                             world.settings.discardHold, DiscardAvailable))
                    Discard();
                if (keys.eKey.wasPressedThisFrame) world.TryPickUpFocused();
                for (int i = 0; i < CardKeys.Length; i++)
                    if (keys[CardKeys[i]].wasPressedThisFrame || keys[NumpadCardKeys[i]].wasPressedThisFrame) { Select(i); break; }
            }
            // Shift (the sprint) turns the wheel sideways on macOS and some mice: read either axis, so cards scroll while running.
            Vector2 scroll = mouse.scroll.ReadValue();
            float wheel = Mathf.Abs(scroll.y) >= Mathf.Abs(scroll.x) ? scroll.y : scroll.x;
            if (Mathf.Abs(wheel) > .1f && !Preparation.Active) Step(wheel > 0 ? -1 : 1);
            if (mouse.rightButton.wasPressedThisFrame && Preparation.Active) { Cancel(); world.Play(world.cues ? world.cues.cancel : null); return; }
            var selected = Selected;
            if (selected != null && selected.IsReturn)
            {
                // A charge begun on a card that has since left the hand has nothing to throw.
                if (Preparation.Active) Cancel();
                // A button still down from before the card was selected (the last throw) never counts: a new press is needed.
                bool freshPress = mouse.leftButton.wasPressedThisFrame && Time.frameCount > returnSelectedFrame;
                if (ReturnHold.Tick(freshPress, mouse.leftButton.isPressed, Time.deltaTime, world.settings.returnHold, ReturnReady))
                {
                    world.ReturnToShop(false);
                    return;
                }
            }
            else if (mouse.leftButton.wasPressedThisFrame) Begin();
            if (Preparation.Active)
            {
                Preparation.Tick(Time.deltaTime, world.settings.chargeSeconds);
                ChargeFeedback();
                if (mouse.leftButton.wasReleasedThisFrame) Release();
            }
            UpdatePreview();
        }

        void TrackReturnCard()
        {
            var selected = Selected;
            bool hasReturn = selected != null && selected.IsReturn;
            if (hasReturn && !returnWasInHand)
            {
                returnSelectedFrame = Time.frameCount;
                ReturnHold.Cancel();
                // The first time in the game a lesson card, later a notice.
                const string line = "Карта возвращения готова — удерживай ЛКМ, чтобы вернуться в лавку";
                if (!world.NoteReturnCardReady(line)) world.Announce(line, 4);
                world.Play(world.cues ? world.cues.returnAppears : null);
            }
            if (!hasReturn) ReturnHold.Cancel();
            returnWasInHand = hasReturn;
        }

        /// <summary>Starts charging the selected card. «Пора домой» is not thrown: it is held (see <see cref="ReturnHold"/>).</summary>
        public void Begin()
        {
            var card = Selected;
            if (!world.Running || card == null || card.IsReturn) return;
            if (rules != null && !rules.CanThrow(card))
            {
                world.Play(world.cues ? world.cues.cancel : null);
                return;
            }
            Preparation.Begin();
            fullChargeCued = false;
            world.Play(world.cues ? world.cues.charge : null, null, .6f);
        }

        void ChargeFeedback()
        {
            if (!fullChargeCued && Preparation.Charge >= 1)
            {
                fullChargeCued = true;
                world.Play(world.cues ? world.cues.chargeReady : null, null, .55f);
            }
        }

        public CardProjectile Release()
        {
            var card = Selected;
            if (!Preparation.Active || !world.Running || card == null || card.IsReturn) return null;
            float charge = Preparation.Charge;
            ComputeLaunch(charge, out var origin, out var velocity);
            // Crooked hands: the card flies off the aim (the preview and the area ring keep showing the aim).
            var statuses = world.statuses;
            if (statuses && statuses.Has(PlayerStatusKind.CrookedHands))
            {
                var eyeAxes = world.viewCamera.transform;
                velocity = PlayerStatusRules.Crook(velocity, eyeAxes.up, eyeAxes.right,
                    statuses.Strength(PlayerStatusKind.CrookedHands, 0), UnityEngine.Random.value, UnityEngine.Random.value);
                var crooked = statuses.Definition(PlayerStatusKind.CrookedHands);
                if (crooked) world.Play(crooked.tickCue);
            }
            Cancel();
            // A card whose throw may bring it back (Бумеранг) is held while it flies.
            bool mayComeBack = CustomFlight(card) is ICustomFlight custom && custom.MayComeBack;
            if (world.workshop.Model.Current.Release(card.Id, mayComeBack) == null) return null;
            world.hand.Take(card.Id, out var handPose, out var handView);
            var projectile = world.Launch(card, origin, velocity, handView, handView ? handPose : (Pose?)null);

            // The socket can sit inside a wall when hugging geometry: resolve at the wall immediately (every card of a volley).
            var eye = world.viewCamera.transform.position;
            if (CardFlight.Sweep(eye, origin, world.settings.cardRadius, out var hit))
            {
                if (projectile.Volley == null) projectile.Resolve(hit.collider, hit.point, hit.normal);
                else foreach (var thrown in projectile.Volley.Cards) thrown.Resolve(hit.collider, hit.point, hit.normal);
            }

            if (world.feel)
            {
                world.feel.Kick(new Vector3(-30 - 40 * charge, UnityEngine.Random.Range(-8f, 8f), UnityEngine.Random.Range(-4f, 4f)));
                world.feel.PunchFov(10 + 25 * charge);
            }
            world.Play(world.cues ? world.cues.cardThrow : null, null, .7f + .3f * charge, Mathf.Lerp(.95f, 1.12f, charge));
            HasThrown = true;
            Thrown?.Invoke(card);
            AnyThrown?.Invoke(this, card);
            return projectile;
        }

        /// <summary>Shared by the real throw and its preview: aim converges on what the crosshair points at.</summary>
        public void ComputeLaunch(float charge, out Vector3 origin, out Vector3 velocity)
        {
            var camera = world.viewCamera.transform;
            origin = launchSocket ? launchSocket.position : camera.position + camera.forward * .45f;
            float speed = Mathf.Lerp(world.settings.minimumSpeed, world.settings.maximumSpeed, charge);
            float distance = world.settings.aimConvergeDistance;
            if (Physics.Raycast(camera.position, camera.forward, out var hit, distance, CardFlight.CollisionMask, QueryTriggerInteraction.Ignore))
                distance = Mathf.Max(2, hit.distance);
            Vector3 aim = camera.position + camera.forward * distance;
            Vector3 direction = (aim - origin).normalized;
            velocity = direction * speed + world.motor.PlanarVelocity * world.settings.inheritVelocity;
        }

        public void Cancel()
        {
            Preparation.Cancel();
            if (trajectory) trajectory.enabled = false;
            HideVolleyLines(0);
        }

        /// <summary>Drops a hold of R or of LMB on «Пора домой» in progress: a new press is needed.</summary>
        public void CancelHolds()
        {
            DiscardHold.Cancel();
            ReturnHold.Cancel();
        }

        public void ResetSelection()
        {
            Cancel();
            selectedId = int.MinValue;
            selectedIndex = 0;
            nextDiscard = 0;
            returnWasInHand = false;
            returnSelectedFrame = -1;
            CancelHolds();
        }

        void Step(int direction)
        {
            var trip = world.workshop.Model.Current;
            int count = trip.Deck.Hand.Count;
            if (count < 2) return;
            var current = Selected;
            int index = 0;
            for (int i = 0; i < count; i++) if (trip.Deck.Hand[i].Id == current.Id) index = i;
            Select((index + direction + count) % count);
        }

        public void Select(int index)
        {
            if (!world.Running) return;
            var trip = world.workshop.Model.Current;
            var hand = trip.Deck.Hand;
            if (index < 0 || index >= hand.Count) return;
            if (selectedId == hand[index].Id) return;
            if (rules != null && !rules.CanSelect(hand[index])) return;
            Cancel();
            selectedId = hand[index].Id;
            selectedIndex = index;
            world.Play(world.cues ? world.cues.cardSelect : null, null, .6f);
            SelectionChanged?.Invoke();
        }

        /// <summary>Selects a particular copy (a card the tutorial just handed over), ignoring the rules.</summary>
        public void SelectCopy(int copyId)
        {
            var hand = world.workshop.Model?.Current?.Deck.Hand;
            if (hand == null) return;
            for (int i = 0; i < hand.Count; i++)
            {
                if (hand[i].Id != copyId) continue;
                Cancel();
                selectedId = copyId;
                selectedIndex = i;
                SelectionChanged?.Invoke();
                return;
            }
        }

        /// <summary>Discards the hand at once: what a completed hold of R does (in the cave prologue, a press of R).</summary>
        public void Discard()
        {
            if (!world.Running || Time.time < nextDiscard) return;
            if (rules != null && !rules.CanDiscard()) return;
            var trip = world.workshop.Model.Current;
            bool any = false;
            foreach (var card in trip.Deck.Hand) if (!card.IsReturn) { any = true; break; }
            if (!any) return;
            Cancel();
            var discarded = trip.DiscardHand();
            rules?.Discarded();
            nextDiscard = Time.time + world.settings.discardCooldown;
            world.hand.Scatter(discarded);
            world.Play(world.cues ? world.cues.discard : null);
            if (world.feel) world.feel.Kick(new Vector3(-12, 0, 6));
        }

        void UpdatePreview()
        {
            if (!trajectory) return;
            var card = Selected;
            bool show = Preparation.Active && card != null && world.settings.previewSeconds > 0;
            trajectory.enabled = show;
            if (!show) { HideVolleyLines(0); return; }
            ComputeLaunch(Preparation.Charge, out var position, out var velocity);
            // A volley (Веер) shows the path of every card: the middle one as usual, the side ones thinner.
            var definition = card.IsReturn ? null : world.workshop.config.Find(card.Spec.Id);
            if (definition && definition.effectAsset is ICardVolley volley)
            {
                int count = Mathf.Clamp(volley.Volley(new CardFlightLaunch(world, card, definition, position, velocity), volleyVelocities, null,
                    out int centre), 1, volleyVelocities.Length);
                int side = 0;
                for (int i = 0; i < count; i++)
                {
                    bool middle = i == centre;
                    var line = middle ? trajectory : VolleyLine(side++);
                    if (!line) continue;
                    line.enabled = true;
                    DrawPreview(line, card, BallisticPreview(position, volleyVelocities[i]), middle ? 1 : volleySideWidth, middle ? 1 : volleySideAlpha);
                }
                HideVolleyLines(side);
                return;
            }
            HideVolleyLines(0);
            int used;
            // A card with its own flight (Бумеранг) shows that whole path, there and back.
            if (CustomFlight(card) is ICustomFlight custom)
                used = Mathf.Clamp(custom.PreviewPath(new CardFlightLaunch(world, card, world.workshop.config.Find(card.Spec.Id), position, velocity), previewPoints), 1, previewPoints.Length);
            else used = BallisticPreview(position, velocity);
            DrawPreview(trajectory, card, used, 1, 1);
        }

        /// <summary>Линия пути <paramref name="index"/>-й боковой карты залпа из настроенных в префабе; null — линий меньше.</summary>
        LineRenderer VolleyLine(int index) => volleyLines != null && index < volleyLines.Length ? volleyLines[index] : null;

        /// <summary>Hides the volley's side paths from <paramref name="from"/> on.</summary>
        void HideVolleyLines(int from)
        {
            if (volleyLines == null) return;
            for (int i = from; i < volleyLines.Length; i++)
                if (volleyLines[i]) volleyLines[i].enabled = false;
        }

        /// <summary>The effect of the card's definition when it flies its own way, else null.</summary>
        ICustomFlight CustomFlight(CardCopy card)
        {
            if (card == null || card.IsReturn) return null;
            var definition = world.workshop.config.Find(card.Spec.Id);
            return definition ? definition.effectAsset as ICustomFlight : null;
        }

        /// <summary>The first moments of the ordinary ballistic flight, up to the first contact.</summary>
        int BallisticPreview(Vector3 position, Vector3 velocity)
        {
            float seconds = Mathf.Lerp(.12f, world.settings.previewSeconds, Preparation.Charge);
            int count = Mathf.Clamp(Mathf.CeilToInt(seconds / (1f / 50f)), 2, previewPoints.Length);
            float step = seconds / (count - 1);
            previewPoints[0] = position;
            int used = 1;
            for (int i = 1; i < count; i++)
            {
                Vector3 next = position, nextVelocity = velocity;
                CardFlight.Advance(ref next, ref nextVelocity, world.settings, step);
                if (CardFlight.Sweep(position, next, world.settings.cardRadius, out var hit))
                {
                    previewPoints[used++] = hit.point;
                    break;
                }
                position = next;
                velocity = nextVelocity;
                previewPoints[used++] = position;
            }
            return used;
        }

        /// <param name="widthScale">Share of the full width (a volley's side paths are thinner).</param>
        /// <param name="alphaScale">Share of the full opacity.</param>
        void DrawPreview(LineRenderer line, CardCopy card, int used, float widthScale, float alphaScale)
        {
            var view = world.viewCamera;
            used = TrimStart(used, previewStartOffset);
            int dashes = view ? LayOutDashes(view, used) : 0;
            if (dashes < 2) { line.enabled = false; return; }
            line.positionCount = dashes;
            for (int i = 0; i < dashes; i++) line.SetPosition(i, dashPoints[i]);
            UpdatePreviewWidth(line, view, dashes, widthScale);
            // The halo glows in the card's accent (the core is white in the shader); both ends melt into transparency.
            Color core = world.Accent(card);
            previewColours[0] = new GradientColorKey(core, 0);
            previewColours[1] = new GradientColorKey(core, 1);
            float fade = previewFadeShare;
            float[] shares = { 0, fade * .4f, fade, 1 - fade, 1 - fade * .4f, 1 };
            float[] alphas = { 0, .55f, 1, 1, .55f, 0 };
            for (int i = 0; i < previewAlphas.Length; i++)
                previewAlphas[i] = new GradientAlphaKey(alphas[i] * alphaScale, LengthShareAt(shares[i], dashes));
            previewGradient.SetKeys(previewColours, previewAlphas);
            line.colorGradient = previewGradient;
        }

        /// <summary>Drops the first <paramref name="offset"/> metres of the sampled path (at most half of it) in place.</summary>
        int TrimStart(int count, float offset)
        {
            float total = 0;
            for (int i = 1; i < count; i++) total += Vector3.Distance(previewPoints[i - 1], previewPoints[i]);
            float skip = Mathf.Min(offset, total * .5f);
            if (skip <= 0) return count;
            float walked = 0;
            for (int first = 1; first < count; first++)
            {
                float segment = Vector3.Distance(previewPoints[first - 1], previewPoints[first]);
                if (walked + segment < skip) { walked += segment; continue; }
                Vector3 start = Vector3.Lerp(previewPoints[first - 1], previewPoints[first], segment > 1e-6f ? (skip - walked) / segment : 1);
                // Reads stay ahead of writes (first >= 1), so the shift is safe in place.
                int kept = 0;
                previewPoints[kept++] = start;
                for (int i = first; i < count; i++) previewPoints[kept++] = previewPoints[i];
                return kept;
            }
            return count;
        }

        /// <summary>
        /// Re-cuts the sampled path into pieces of equal SCREEN length (<see cref="previewDashPixels"/> at 1080 lines),
        /// so the width keys and the line's shading stay even on screen near the hand and far away.
        /// Points are placed perspective-correctly on the world path; the end of the path closes the last dash.
        /// </summary>
        int LayOutDashes(Camera view, int count)
        {
            float aspect = view.aspect, near = view.nearClipPlane;
            // Screen lengths in units of the view height.
            float period = previewDashPixels / 1080f;
            Vector3 a = previewPoints[0], va = view.WorldToViewportPoint(a);
            if (va.z < near) return 0;
            int dashes = 0;
            dashPoints[dashes++] = a;
            float carry = 0;
            for (int i = 1; i < count; i++)
            {
                Vector3 b = previewPoints[i], vb = view.WorldToViewportPoint(b);
                if (vb.z < near) break;
                float length = Vector2.Distance(new Vector2(va.x * aspect, va.y), new Vector2(vb.x * aspect, vb.y));
                float next = period - carry;
                while (next <= length && dashes < MaxDashPoints - 1)
                {
                    float f = next / length;
                    // Screen fraction → world fraction along a perspective-projected segment.
                    float t = f * va.z / ((1 - f) * vb.z + f * va.z);
                    dashPoints[dashes++] = Vector3.LerpUnclamped(a, b, t);
                    next += period;
                }
                carry = length - (next - period);
                a = b;
                va = vb;
                if (dashes >= MaxDashPoints - 1) break;
            }
            // A tail shorter than a quarter dash would squeeze a whole dash into a sliver: end on the last dash instead.
            if (carry > period * .25f) dashPoints[dashes++] = a;
            return dashes;
        }

        /// <summary>Thickness along the stripe, 0..1 of its screen length: thin at both ends, full in the middle.</summary>
        public static float Taper(float share, float endWidth, float power)
        {
            float swell = Mathf.Pow(Mathf.Sin(Mathf.Clamp01(share) * Mathf.PI), power);
            return Mathf.Lerp(endWidth, 1, swell);
        }

        /// <summary>
        /// Share of the line's WORLD length (what the LineRenderer keys its width and colour by) at a share of its SCREEN
        /// length: the dash points are equally spaced on screen, so the screen share is their index share.
        /// </summary>
        float LengthShareAt(float screenShare, int count)
        {
            float total = dashLengths[count - 1];
            if (total <= 1e-6f) return screenShare;
            float index = Mathf.Clamp01(screenShare) * (count - 1);
            int i = Mathf.Min((int)index, count - 2);
            return Mathf.Clamp01(Mathf.Lerp(dashLengths[i], dashLengths[i + 1], index - i) / total);
        }

        /// <summary>
        /// Width so the line is <see cref="previewWidthPixels"/> (at 1080 lines) wide on screen in its middle and thins
        /// towards both ends (<see cref="Taper"/>), whatever the depth: proportional to the depth in front of the camera.
        /// Keys sit at even shares of the SCREEN length, timed by the share of the world length the renderer uses.
        /// </summary>
        void UpdatePreviewWidth(LineRenderer line, Camera view, int count, float widthScale)
        {
            var eye = view.transform;
            Vector3 origin = eye.position, forward = eye.forward;
            float perMetreOfDepth = previewWidthPixels * widthScale / 1080f * 2 * Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad);
            dashLengths[0] = 0;
            for (int i = 1; i < count; i++) dashLengths[i] = dashLengths[i - 1] + Vector3.Distance(dashPoints[i - 1], dashPoints[i]);
            float total = dashLengths[count - 1];
            float lastTime = -1;
            for (int k = 0; k < WidthKeys; k++)
            {
                float share = k / (WidthKeys - 1f);
                float index = share * (count - 1);
                int i = Mathf.Min((int)index, count - 2);
                Vector3 point = Vector3.Lerp(dashPoints[i], dashPoints[i + 1], index - i);
                float time = total > 1e-6f ? Mathf.Lerp(dashLengths[i], dashLengths[i + 1], index - i) / total : share;
                // Keys must keep strictly increasing times.
                time = Mathf.Max(time, lastTime + 1e-4f);
                if (k == WidthKeys - 1) time = Mathf.Max(time, 1);
                lastTime = time;
                float depth = Mathf.Max(view.nearClipPlane, Vector3.Dot(point - origin, forward));
                widthKeys[k] = new Keyframe(time, perMetreOfDepth * depth * Taper(share, previewEndWidth, previewTaperPower));
            }
            // Straight lines between the keys.
            for (int k = 0; k < WidthKeys; k++)
            {
                float slopeIn = k > 0 ? (widthKeys[k].value - widthKeys[k - 1].value) / Mathf.Max(1e-4f, widthKeys[k].time - widthKeys[k - 1].time) : 0;
                float slopeOut = k < WidthKeys - 1 ? (widthKeys[k + 1].value - widthKeys[k].value) / Mathf.Max(1e-4f, widthKeys[k + 1].time - widthKeys[k].time) : slopeIn;
                widthKeys[k].inTangent = k > 0 ? slopeIn : slopeOut;
                widthKeys[k].outTangent = slopeOut;
            }
            widthCurve.keys = widthKeys;
            line.widthMultiplier = 1;
            line.widthCurve = widthCurve;
        }

        void OnDisable() { Cancel(); CancelHolds(); }
    }
}
