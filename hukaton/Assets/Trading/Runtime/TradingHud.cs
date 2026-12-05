using System.Globalization;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using TMPro;
using Hakaton.DialogueUI;
using Hakaton.Feel;

namespace Hakaton.Trading.Unity
{
    /// <summary>
    /// Presentation only: updates controls already authored in TradingHUD.prefab. Shop HUD and the trading
    /// conversation follow the 2026-11-10 UI handoff (736 × 368 reference layout): balance top left, shift clock
    /// top right, the visitor's lines in the stitched-linen bubble, linen buttons along the bottom. During a
    /// conversation the visitor's name, the goals block and the aim point are never shown.
    /// </summary>
    public sealed class TradingHud : MonoBehaviour
    {
        [Header("Compact exploration HUD")]
        public RectTransform layoutRoot, selectedItemPanel, contextPanel, noticePanel;
        public CanvasGroup selectedVisibility, contextVisibility, noticeVisibility;
        public TMP_Text walletText, contextPrompt, contextDetail, noticeText;
        [Tooltip("Item card, first line: name and count (accent font).")]
        [FormerlySerializedAs("selectedItemText")] public TMP_Text selectedItemTitle;
        [Tooltip("Item card, second line: base price (body font).")]
        public TMP_Text selectedItemDetail;
        public Image contextProgressFill, reticleDot;
        public GameObject reticle;
        [Tooltip("Magnification of the shop HUD layout (736 × 368 mockup units).")]
        public ReferenceUiScale shopLayout;
        [Tooltip("The aim point is a small white square, an even whole number of screen pixels (PixelSquare).")]
        public Color reticleIdle = Color.white;
        public Color reticleFocused = Color.white;

        [Header("Shift clock")]
        [Tooltip("Shown the whole shift: from the first opening until the time is up, at the counter and away from it " +
                 "(while the shop is closed the clock stands still and the cross is hidden).")]
        public GameObject shiftClock;
        [Tooltip("Dial, fill, frame and cross: faded together once the shift is over.")]
        public CanvasGroup clockBody;
        [Tooltip("Radial fill: remaining share of the shift.")]
        public Image clockFill;
        [Tooltip("The red cross on the clock closes the shop.")]
        [FormerlySerializedAs("closeShop")] public Button clockClose;
        [Tooltip("White resting face over the faded clock when the shift has ended (outside Clock Body, never faded).")]
        public GameObject clockRestingFace;
        [Range(0, 1)] public float endedClockAlpha = .38f;
        [Tooltip("Clock Body while the shift's time stands (TradingPrototype.ShiftClockRunning is false: nobody at the counter, " +
                 "a line still typing, the visitor thinking, a story visitor talking, the camera moving, the shop closed). Unlike " +
                 "the ended shift there is no resting face. The cross is outside Clock Body and stays bright.")]
        [Range(0, 1)] public float standingClockAlpha = .6f;
        [Tooltip("Seconds Clock Body takes between the running look (full) and the standing one (Standing Clock Alpha), both " +
                 "ways, in unscaled time like the rest of the clock: no blink after every answer. 0: at once. Only the fade is " +
                 "eased: the fill shows each change at once, the cross never fades, the ended shift's look comes at once.")]
        [Min(0)] public float clockFadeSeconds = .15f;
        [Tooltip("Over the last this many seconds of a running shift the clock shakes and ShopFeel ticks (one setting for both).")]
        [Min(0)] public float countdownSeconds = 3;
        [Tooltip("How far the clock jumps about at the very end, in layout units (whole units: crisp pixels).")]
        [Min(0)] public float shakeDistance = 3;
        [Tooltip("How far it turns about its centre at the very end, degrees.")]
        [Min(0)] public float shakeAngle = 7;
        [Tooltip("New shake offsets per second (not every frame, so the jumps read at any frame rate).")]
        [Min(1)] public float shakeRate = 30;
        [Tooltip("Swell on each whole second (the tick), shrinking back over Tick Punch Seconds.")]
        [Min(0)] public float tickPunch = .15f;
        [Min(.01f)] public float tickPunchSeconds = .16f;

        [Header("Conversation")]
        [Tooltip("Everything shown only while a visitor stands at the counter.")]
        public GameObject conversation;
        [Tooltip("Positions the speech bubble at the counter.")]
        public RectTransform speechAnchor;
        [Tooltip("The bubble itself; hops when the visitor answers.")]
        public RectTransform speechBubble;
        public TMP_Text speech;
        [Tooltip("Small red 'ПОСЛЕДНЕЕ' inside the bubble on a last offer.")]
        public GameObject lastOfferMark;
        public Vector2 speechAtCounter = new Vector2(410, -8);
        [Tooltip("Offer group (green accept, red decline), centred along the bottom. Regular visitors name an item and " +
                 "haggle at once, so it stays hidden for them; the bulk buyer («Скупщик») answers here: sell all, or refuse.")]
        [FormerlySerializedAs("requestActions")] public GameObject offerActions;
        [Tooltip("Green answer of the offer group.")]
        [FormerlySerializedAs("browseDisplay")] public StitchedLinenButton acceptOffer;
        [Tooltip("Red answer of the offer group.")]
        [FormerlySerializedAs("refuseRequest")] public StitchedLinenButton declineOffer;
        [Tooltip("Label of the green answer.")]
        [FormerlySerializedAs("browseLabel")] public TMP_Text acceptOfferLabel;
        [Tooltip("Haggling: price row and the two small actions.")]
        public GameObject dealActions;
        public StitchedLinenButton[] priceButtons = new StitchedLinenButton[5];
        [Tooltip("Top line of each price button: key and markup.")]
        public TMP_Text[] priceKeyLabels = new TMP_Text[5];
        [Tooltip("Price on each button.")]
        public TMP_Text[] priceLabels = new TMP_Text[5];
        public StitchedLinenButton accept, refuseDeal;
        public TMP_Text acceptLabel;
        [Tooltip("'Space' hint, shown only while selling is possible.")]
        public GameObject acceptKey;

        [Header("Approved tints")]
        public Color positiveTint = new Color32(0x94, 0xCE, 0x80, 0xFF);
        public Color negativeTint = new Color32(0xF0, 0x78, 0x72, 0xFF);
        public Color startPriceTint = new Color32(0xFF, 0xE4, 0x88, 0xFF);
        [Tooltip("The sell action while it cannot be pressed (waiting for the visitor's offer); authored on the button.")]
        public Color waitingTint = new Color32(0x9B, 0xA1, 0x91, 0xFF);

        [Header("Feedback")]
        [Min(0)] public float fadeSpeed = 8;
        [Min(4)] public float contextHeight = 12;
        [Min(4)] public float contextHeightWithDetail = 24;
        [Tooltip("Reference units the bubble hops when the visitor answers.")]
        [Min(0)] public float answerHop = 2;

        [Header("Stamina")]
        [Tooltip("The arc of pips around the aim, under it (Stamina pips prefab); shows itself only while stamina matters.")]
        public Hakaton.Character.StaminaPips staminaPips;

        [Tooltip("Set when a ShopFeel animates the wallet counter.")]
        public bool feelDrivesWallet;
        TradingPrototype controller;
        long shownCustomerId, shownDealId;
        int shownDealRevision;
        TextPunch speechPunch;
        long revealedDealId;
        int revealedRevision = -1;
        long bulkSpeaker;
        int bulkLineShown = -1;
        RectTransform clockRect;
        Vector2 clockRest;
        bool clockShaking, clockEasing;
        int countdownSecond = -1;
        float punchAt = -1, nextShake;
        Vector2 shakeOffset;
        float shakeTurn;

        public void Bind(TradingPrototype value)
        {
            if (controller != null) return;
            controller = value;
            clockClose.onClick.AddListener(controller.ToggleShop);
            for (int i = 0; i < priceButtons.Length; i++)
            {
                int index = i;
                priceButtons[i].onClick.AddListener(() => controller.OfferPrice(shownDealId, shownDealRevision, index));
            }
            accept.onClick.AddListener(() => controller.AcceptPrice(shownDealId, shownDealRevision));
            refuseDeal.onClick.AddListener(() => controller.RefuseCustomer(shownCustomerId));
            acceptOffer.onClick.AddListener(() => controller.SellToBulkBuyer(shownCustomerId));
            declineOffer.onClick.AddListener(() => controller.RefuseCustomer(shownCustomerId));
            selectedVisibility.alpha = contextVisibility.alpha = noticeVisibility.alpha = 0;
            // The trading notice is a loud plate: bigger letters, a frame, a hop and a flash on every new notice.
            NoticePlate.Attach(noticeText, noticePanel);
            speechPunch = new TextPunch(speechBubble);
            Refresh();
        }

        void LateUpdate()
        {
            if (controller == null || controller.Session == null) return;
            Refresh();
            speechPunch?.Update(Time.unscaledDeltaTime);
        }

        /// <summary>Prints the rest of the visitor's line at once; true if it was still typing (the press is spent on that).</summary>
        public bool SkipSpeechTyping() => speech && speech.TryGetComponent(out TypedLine typed) && typed.Skip();

        /// <summary>The visitor's line is still appearing letter by letter (the shift clock waits for it).</summary>
        public bool SpeechTyping => speech && speech.isActiveAndEnabled && speech.TryGetComponent(out TypedLine typed) && typed.IsTyping;

        static readonly NumberFormatInfo MoneyFormat = new NumberFormatInfo { NumberGroupSeparator = " ", NumberGroupSizes = new[] { 3 } };
        /// <summary>Balance as shown next to the coin: digits only, a space between thousands ("1 250").</summary>
        public static string FormatMoney(int value) => value.ToString("#,0", MoneyFormat);

        /// <summary>Radial fill of the shift clock: the remaining share of the shift.</summary>
        public static float ClockFill(float remainingSeconds, float shiftSeconds)
            => shiftSeconds > 0 ? Mathf.Clamp01(remainingSeconds / shiftSeconds) : 0;

        /// <summary>
        /// The shift is on: it has begun (the shop was opened, so time has run) and is not over, or the shop is open now
        /// (also the last visitor after time is up). Away from the counter the clock stands still but stays in view.
        /// </summary>
        public static bool ShiftClockShown(TradingSession session)
            => session != null && session.ExpeditionId == 0
               && (session.IsOpen || session.RemainingSeconds > 0 && session.RemainingSeconds < session.ShiftLength);

        /// <summary>Time left is within the last <paramref name="seconds"/> (whether the clock runs now or not).</summary>
        public static bool InCountdownWindow(TradingSession session, float seconds)
            => session != null && session.RemainingSeconds > 0 && session.RemainingSeconds <= seconds;

        /// <summary>
        /// The session's side of the countdown: open, not paused by the tutorial, within the last <paramref name="seconds"/>.
        /// The clock ticks and shakes only while its time also runs (TradingPrototype.ShiftClockRunning).
        /// </summary>
        public static bool InCountdown(TradingSession session, float seconds)
            => session != null && session.IsOpen && !session.ClockPaused && session.RemainingSeconds > 0
               && session.RemainingSeconds <= seconds;

        void Refresh()
        {
            var session = controller.Session;
            bool exploring = !session.IsOpen;
            // ShopFeel animates the wallet when present; otherwise show the balance directly.
            if (!feelDrivesWallet) walletText.text = FormatMoney(session.Gold);
            RefreshClock(session);
            reticle.SetActive(exploring && controller.GameplayActive);
            reticleDot.color = string.IsNullOrEmpty(controller.ContextPrompt) ? reticleIdle : reticleFocused;

            // The card describes what the aim rests on: the stock about to be placed on a free slot (with how many
            // are left), the item on the hovered slot, or the item the visitor asked for and is haggling over.
            var item = controller.FocusedItem;
            var deal = session.CurrentDeal;
            bool haggling = session.IsOpen && deal != null && controller.CustomerReady && !controller.ViewTransitioning;
            // A displayed model lifted for a close look: its card and the hint how to turn it stay up while it is held.
            var inspector = controller.Inspector;
            var inspected = inspector && inspector.Presenting && exploring ? inspector.Item : null;
            bool showItem = haggling || inspected != null || (item != null && session.ExpeditionId == 0 && exploring && controller.GameplayActive);
            if (haggling)
            {
                selectedItemTitle.text = deal.Item.Definition.Name;
                selectedItemDetail.text = $"Базовая цена: {deal.R}";
            }
            else if (inspected != null)
            {
                selectedItemTitle.text = inspected.Definition.Name;
                selectedItemDetail.text = $"Базовая цена: {inspected.Definition.RecommendedPrice}";
            }
            else if (showItem)
            {
                if (exploring && controller.PlacementFocused)
                {
                    int count = 0;
                    foreach (var stock in session.Inventory) if (stock.Definition.Id == item.Definition.Id) count++;
                    selectedItemTitle.text = $"{item.Definition.Name} ×{count}";
                }
                else selectedItemTitle.text = item.Definition.Name;
                selectedItemDetail.text = $"Базовая цена: {item.Definition.RecommendedPrice}";
            }
            Fade(selectedVisibility, showItem);
            bool hasContext = inspected != null || exploring && controller.GameplayActive && !string.IsNullOrEmpty(controller.ContextPrompt);
            if (hasContext)
            {
                string prompt = inspected != null ? DisplayItemInspector.Hint : controller.ContextPrompt;
                string detail = inspected != null ? string.Empty : controller.ContextDetail;
                contextPrompt.text = prompt;
                contextDetail.text = detail;
                contextPanel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                    string.IsNullOrEmpty(detail) ? contextHeight : contextHeightWithDetail);
            }
            Fade(contextVisibility, hasContext);
            contextProgressFill.fillAmount = Mathf.Clamp01(controller.ContextProgress);
            contextProgressFill.transform.parent.gameObject.SetActive(controller.ContextProgress > 0);
            noticeText.text = controller.Notice;
            Fade(noticeVisibility, !string.IsNullOrEmpty(controller.Notice));

            // The arc under the aim, together with the aim itself; it shows only while the stamina is not full.
            if (staminaPips) staminaPips.Present(controller.Stamina, exploring && controller.GameplayActive, Time.unscaledDeltaTime);
            bool talking = session.IsOpen && session.CurrentCustomer != null && controller.CustomerReady && !controller.ViewTransitioning;
            conversation.SetActive(talking);
            if (talking) RefreshTrade();
        }

        /// <summary>
        /// Radial fill of the remaining shift. Once time is up the cross goes (the shift is over already), the clock
        /// fades to 38% and the opaque white resting face lies over it; the current visitor can still be served. While the
        /// time stands (TradingPrototype.ShiftClockRunning is false) the clock is only faded to Standing Clock Alpha, over
        /// Clock Fade Seconds both ways (<see cref="ClockBodyAlpha"/>); the cross, outside Clock Body, stays bright.
        /// </summary>
        void RefreshClock(TradingSession session)
        {
            bool shown = ShiftClockShown(session);
            shiftClock.SetActive(shown);
            if (!shown) { clockEasing = false; StopShake(true); return; }
            bool ended = session.RemainingSeconds <= 0;
            clockFill.fillAmount = ended ? 0 : ClockFill(session.RemainingSeconds, session.ShiftLength);
            // The cross closes an open shop; away from the counter there is nothing to close.
            clockClose.gameObject.SetActive(session.IsOpen && !ended);
            clockClose.interactable = !controller.ViewTransitioning;
            clockBody.alpha = ClockBodyAlpha(ended);
            clockRestingFace.SetActive(ended);
            ShakeClock(session);
        }

        /// <summary>
        /// Clock Body's alpha this frame. Between running (1) and standing (Standing Clock Alpha) it moves at the speed that
        /// covers that whole way in Clock Fade Seconds (unscaled), both ways. The ended shift's look comes at once, as before
        /// (its white resting face appears at once too); right after the clock appears or that look goes, the running or
        /// standing look is taken at once rather than faded into.
        /// </summary>
        float ClockBodyAlpha(bool ended)
        {
            if (ended) { clockEasing = false; return endedClockAlpha; }
            float target = controller.ShiftClockRunning ? 1 : standingClockAlpha;
            if (!clockEasing || clockFadeSeconds <= 0) { clockEasing = true; return target; }
            float speed = Mathf.Max(.01f, 1 - standingClockAlpha) / clockFadeSeconds;
            return Mathf.MoveTowards(clockBody.alpha, target, speed * Time.unscaledDeltaTime);
        }

        /// <summary>
        /// The last seconds: the clock jumps and turns about its centre harder and harder, and swells on every whole
        /// second (when ShopFeel ticks). Back at rest once the countdown is over.
        /// </summary>
        void ShakeClock(TradingSession session)
        {
            if (!InCountdown(session, countdownSeconds) || !controller.ShiftClockRunning)
            {
                // Closed, paused or standing within the last seconds: the beat goes on from where it was when the clock runs again.
                StopShake(!InCountdownWindow(session, countdownSeconds));
                return;
            }
            if (!clockRect) clockRect = (RectTransform)shiftClock.transform;
            if (!clockShaking) { clockShaking = true; clockRest = clockRect.anchoredPosition; nextShake = 0; }
            float now = Time.unscaledTime;
            int second = Mathf.CeilToInt(session.RemainingSeconds);
            if (second != countdownSecond) { countdownSecond = second; punchAt = now; }
            // From a third of the full shake at the start of the countdown to all of it at the end.
            float strength = Mathf.Lerp(.35f, 1, 1 - session.RemainingSeconds / Mathf.Max(.01f, countdownSeconds));
            if (now >= nextShake)
            {
                nextShake = now + 1 / shakeRate;
                var jump = Random.insideUnitCircle * shakeDistance * strength;
                shakeOffset = new Vector2(Mathf.Round(jump.x), Mathf.Round(jump.y));
                shakeTurn = Random.Range(-1f, 1f) * shakeAngle * strength;
            }
            float punch = punchAt < 0 ? 0 : Mathf.Clamp01(1 - (now - punchAt) / tickPunchSeconds);
            float scale = 1 + tickPunch * punch * punch;
            // Turn and swell about the dial's centre, not the top-right pivot the clock hangs from.
            var size = clockRect.rect.size;
            var centre = new Vector2(size.x * (.5f - clockRect.pivot.x), size.y * (.5f - clockRect.pivot.y));
            var turn = Quaternion.Euler(0, 0, shakeTurn);
            Vector2 moved = turn * (centre * scale);
            clockRect.localRotation = turn;
            clockRect.localScale = new Vector3(scale, scale, 1);
            clockRect.anchoredPosition = clockRest + shakeOffset + centre - moved;
        }

        void StopShake(bool forgetBeat)
        {
            if (forgetBeat) countdownSecond = -1;
            punchAt = -1;
            if (!clockShaking) return;
            clockShaking = false;
            clockRect.anchoredPosition = clockRest;
            clockRect.localRotation = Quaternion.identity;
            clockRect.localScale = Vector3.one;
        }

        void Fade(CanvasGroup group, bool visible)
        {
            group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1 : 0, fadeSpeed * Time.unscaledDeltaTime);
        }

        void RefreshTrade()
        {
            var session = controller.Session;
            var customer = session.CurrentCustomer;
            var deal = session.CurrentDeal;
            if (customer.Id != shownCustomerId) TypedLine.Forget(speech);
            shownCustomerId = customer.Id;
            shownDealId = deal == null ? 0 : deal.Id;
            shownDealRevision = deal == null ? 0 : deal.Revision;
            bool ready = controller.ActionsReady;
            speechAnchor.anchoredPosition = speechAtCounter;
            if (customer.IsBulkBuyer)
            {
                RefreshBulkBuyer(customer, ready);
                return;
            }
            if (customer.IsTalker)
            {
                RefreshTalker(customer);
                return;
            }
            // Every visitor names an item on the display himself and the haggle over it starts at once: the offer
            // group never shows for him.
            offerActions.SetActive(false);
            dealActions.SetActive(deal != null);
            if (deal == null)
            {
                lastOfferMark.SetActive(false);
                return;
            }

            // The answer, the counter offer and the face land together after the visitor's thinking beat.
            bool revealed = controller.ReactionRevealed;
            if (revealed && (deal.Id != revealedDealId || deal.Revision != revealedRevision))
            {
                bool answer = deal.Id == revealedDealId;
                revealedDealId = deal.Id;
                revealedRevision = deal.Revision;
                if (answer)
                {
                    speechPunch.Hop(answerHop);
                    if (deal.Mood == CustomerMood.Angry || deal.IsLastOffer) speechPunch.Shake(.35f, 1);
                }
            }
            TypedLine.Say(speech, revealed ? deal.Reaction : "…");
            lastOfferMark.SetActive(revealed && deal.IsLastOffer);
            var options = deal.GetPriceOptions();
            for (int i = 0; i < priceButtons.Length; i++)
            {
                var option = options[i];
                priceKeyLabels[i].text = $"{i + 1} {(option.Percent == 0 ? "Старт" : $"+{option.Percent}%")}";
                priceLabels[i].text = option.Price.ToString(CultureInfo.InvariantCulture);
                priceButtons[i].interactable = ready && option.Enabled;
            }
            bool offer = revealed && deal.N.HasValue;
            acceptLabel.text = offer ? $"Продать за {deal.N.Value}" : "Ждём предложение";
            accept.interactable = ready && offer;
            acceptKey.SetActive(offer);
            refuseDeal.interactable = ready;
        }

        /// <summary>
        /// A visitor who only talks (the stranger at the end of a shift): his lines follow one another on the speech plate,
        /// a press reads on; no prices, no answers. The plate hops on each new line and shakes on an angry one.
        /// </summary>
        void RefreshTalker(Customer customer)
        {
            dealActions.SetActive(false);
            offerActions.SetActive(false);
            lastOfferMark.SetActive(false);
            if (customer.Lines.Count == 0) return;
            int line = Mathf.Clamp(customer.Line, 0, customer.Lines.Count - 1);
            if (customer.Id != bulkSpeaker) { bulkSpeaker = customer.Id; bulkLineShown = line; }
            else if (line != bulkLineShown)
            {
                bulkLineShown = line;
                speechPunch.Hop(answerHop);
                if (customer.LineMood == CustomerMood.Angry) speechPunch.Shake(.35f, 1);
            }
            TypedLine.Say(speech, customer.Lines[line]);
        }

        /// <summary>
        /// The bulk buyer: no haggle. His lines follow one another on the speech plate (a press reads on); with the last
        /// one, his offer, the green «Продать всё за X» and the red «Отказать» appear.
        /// </summary>
        void RefreshBulkBuyer(Customer customer, bool ready)
        {
            dealActions.SetActive(false);
            lastOfferMark.SetActive(false);
            if (customer.Lines.Count == 0)
            {
                offerActions.SetActive(false);
                return;
            }
            int line = Mathf.Clamp(controller.BulkLine, 0, customer.Lines.Count - 1);
            if (customer.Id != bulkSpeaker) { bulkSpeaker = customer.Id; bulkLineShown = line; }
            else if (line != bulkLineShown) { bulkLineShown = line; speechPunch.Hop(answerHop); }
            TypedLine.Say(speech, customer.Lines[line]);
            bool offer = controller.BulkOfferShown;
            offerActions.SetActive(offer);
            if (!offer) return;
            acceptOfferLabel.text = $"Продать всё за {customer.BulkPrice}";
            acceptOffer.interactable = ready;
            declineOffer.interactable = ready;
        }
    }
}
