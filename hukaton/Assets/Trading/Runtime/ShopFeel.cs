using Hakaton.Character;
using Hakaton.Feel;
using UnityEngine;

namespace Hakaton.Trading.Unity
{
    /// <summary>
    /// Sound and juice for the shop, driven only by observing the trade session: bells, visitor voices,
    /// coin bursts and a punchy wallet on sales, a loud tick-tock over the last seconds of the shift (the clock on the
    /// HUD shakes along, TradingHud), placement clacks.
    /// Never changes trade state.
    /// </summary>
    public sealed class ShopFeel : MonoBehaviour
    {
        public TradingPrototype trade;
        public TradingHud hud;
        public SfxPlayer sfx;
        public ShopAudio cues;
        public CameraFeel feel;
        [Header("Effects (Retro Arsenal)")]
        [Tooltip("Where sale coins burst from: the deal spot on the counter.")]
        public Transform saleAnchor;
        public VfxBurst saleBurst, bigSaleBurst;
        [Tooltip("Coin size relative to the pack's default; keeps coins in proportion to the visitor.")]
        [Min(.05f)] public float saleScale = .12f, bigSaleScale = .15f;
        [Tooltip("Sales at or above this price use the big coin cascade.")]
        [Min(1)] public int bigSale = 100;
        public Color walletFlash = new Color(1f, .84f, .45f);
        [Tooltip("Used only without a HUD: the clock ticks over the last this many seconds of a shift. With a HUD its " +
                 "Countdown Seconds rule both the ticking and the shaking.")]
        [Min(0)] public float tickingSeconds = 3;
        [Tooltip("The tock between two ticks: pitch and loudness relative to the tick.")]
        [Range(.5f, 1.5f)] public float tockPitch = .8f;
        [Range(0, 1)] public float tockVolume = .7f;
        [Header("Bulk buyer («Скупщик») arrival")]
        [Tooltip("Seconds into the arrival sting where its big stab lands: the camera punches then.")]
        [Min(0)] public float bulkStabAt = .68f;
        public float bulkFovPunch = -12, bulkTrauma = .25f;

        long seenCustomer;
        int seenSettlement, seenDeparture, seenRevision = -1, lastTick = -1, displayedGold;
        bool seenOpen;
        float voiceAt = -1, bulkStab = -1;
        CustomerMood pendingMood;
        long greetedCustomer;
        // The bulk buyer's speech: the line he has voiced last (-1: none yet) and when the pending line's phrase plays.
        int voicedLine = -1;
        float lineVoiceAt = -1;
        /// <summary>His first line comes up with the greeting: its phrase waits for the greeting to finish.</summary>
        const float AfterGreeting = .8f;
        // The visitor whose voice we heard last: still speaks while walking out.
        NpcAppearance voice;
        TextPunch walletPunch;
        Color walletRest;
        float walletGlow;

        void OnEnable()
        {
            if (trade) { trade.ItemPlaced += OnPlaced; trade.ItemTaken += OnTaken; trade.SlotHovered += OnHovered; trade.ItemInspected += OnTaken; trade.ItemReturned += OnPlaced; }
        }

        void OnDisable()
        {
            if (trade) { trade.ItemPlaced -= OnPlaced; trade.ItemTaken -= OnTaken; trade.SlotHovered -= OnHovered; trade.ItemInspected -= OnTaken; trade.ItemReturned -= OnPlaced; }
            if (sfx) sfx.StopLoop(this);
        }

        static SfxCue Voice(SfxCue own, SfxCue common) => own ? own : common;

        /// <summary>
        /// A talker's phrase for a line: his own line phrases when he has them, else his voice by the line's mood (angry, or
        /// thinking). A silent line (no letters, «...») is not voiced.
        /// </summary>
        SfxCue TalkerVoice(Customer customer, int line)
        {
            if (line < 0 || line >= customer.Lines.Count) return null;
            bool silent = true;
            foreach (char c in customer.Lines[line]) if (char.IsLetter(c)) { silent = false; break; }
            if (silent) return null;
            if (voice.voiceLines != null && voice.voiceLines.Length > 0) return voice.VoiceLine(line, customer.Lines.Count);
            return line < customer.LineMoods.Count && customer.LineMoods[line] == CustomerMood.Angry
                ? Voice(voice.voiceAngry, cues.npcAngry) : Voice(voice.voiceThinking, cues.npcNeutral);
        }

        void OnPlaced(int slot) => sfx?.Play(cues ? cues.placeItem : null, trade.World.SlotAnchors[slot].position);
        void OnTaken(int slot) => sfx?.Play(cues ? cues.takeItem : null, trade.World.SlotAnchors[slot].position);
        void OnHovered(int slot) => sfx?.Play(cues ? cues.slotHover : null);

        void Start()
        {
            var session = trade ? trade.Session : null;
            if (session == null) return;
            seenSettlement = session.SettlementSequence;
            seenDeparture = session.DepartureSequence;
            seenOpen = session.IsOpen;
            displayedGold = session.Gold;
            if (hud && hud.walletText)
            {
                walletPunch = new TextPunch(hud.walletText.rectTransform);
                walletRest = hud.walletText.color;
            }
        }

        void Update()
        {
            var session = trade ? trade.Session : null;
            if (session == null || !sfx || !cues) return;
            float dt = Time.unscaledDeltaTime;

            if (session.IsOpen != seenOpen)
            {
                seenOpen = session.IsOpen;
                sfx.Play(seenOpen ? cues.shopOpen : cues.shopClose);
            }

            var customer = session.CurrentCustomer;
            if (customer != null && customer.Id != seenCustomer)
            {
                seenCustomer = customer.Id;
                sfx.Play(cues.doorBell);
                seenRevision = -1;
                // The bulk buyer is rare and worth a whole display: a sting the player cannot miss, the camera punches on its stab.
                if (customer.IsBulkBuyer && cues.bulkBuyerArrive)
                {
                    sfx.Play(cues.bulkBuyerArrive);
                    bulkStab = Time.unscaledTime + bulkStabAt;
                }
            }
            if (bulkStab > 0 && Time.unscaledTime >= bulkStab)
            {
                bulkStab = -1;
                if (feel) { feel.PunchFov(bulkFovPunch); feel.AddTrauma(bulkTrauma); }
            }

            // The visitor greets the shopkeeper in their own voice once they reach the counter.
            if (customer != null && customer.Id != greetedCustomer && trade.CustomerReady)
            {
                greetedCustomer = customer.Id;
                voice = trade.World.Customers.VisitorAppearance;
                if (voice && voice.voiceArrive) sfx.Play(voice.voiceArrive);
                voicedLine = -1;
                lineVoiceAt = -1;
            }

            // A visitor who explains himself line by line (the bulk buyer) says each line in his own phrase.
            if (customer != null && (customer.IsBulkBuyer || customer.IsTalker) && customer.Id == greetedCustomer && voice
                && customer.Lines != null)
            {
                int line = customer.IsTalker ? customer.Line : trade.BulkLine;
                if (line != voicedLine)
                {
                    lineVoiceAt = Time.unscaledTime + (voicedLine < 0 && voice.voiceArrive ? AfterGreeting : 0);
                    voicedLine = line;
                }
                if (lineVoiceAt > 0 && Time.unscaledTime >= lineVoiceAt)
                {
                    lineVoiceAt = -1;
                    var phrase = customer.IsTalker ? TalkerVoice(customer, line) : voice.VoiceLine(line, customer.Lines.Count);
                    if (phrase) sfx.Play(phrase);
                }
            }

            var deal = session.CurrentDeal;
            if (deal != null && deal.Revision != seenRevision && trade.CustomerReady)
            {
                bool first = seenRevision < 0;
                seenRevision = deal.Revision;
                pendingMood = deal.Mood;
                // Lands together with the visitor's answer after the trade's thinking beat.
                voiceAt = Time.unscaledTime + (first ? .1f : trade.reactionBeat);
            }
            if (voiceAt > 0 && Time.unscaledTime >= voiceAt)
            {
                voiceAt = -1;
                // Each visitor answers in a voice of their own; the shop's common cues stand in when one is missing.
                sfx.Play(pendingMood == CustomerMood.Angry ? Voice(voice ? voice.voiceAngry : null, cues.npcAngry)
                    : pendingMood == CustomerMood.Happy ? Voice(voice ? voice.voiceHappy : null, cues.npcHappy)
                    : Voice(voice ? voice.voiceThinking : null, cues.npcNeutral));
            }

            if (session.SettlementSequence != seenSettlement)
            {
                seenSettlement = session.SettlementSequence;
                int price = session.LastSalePrice;
                sfx.Play(price >= bigSale ? cues.saleBig : cues.saleSmall);
                sfx.Play(Voice(voice ? voice.voiceHappy : null, cues.npcHappy), null, .8f);
                if (saleAnchor)
                    VfxBurst.Spawn(price >= bigSale && bigSaleBurst ? bigSaleBurst : saleBurst, saleAnchor.position,
                        Quaternion.identity, null, Color.white, price >= bigSale ? bigSaleScale : saleScale);
                if (feel) { feel.PunchFov(-14); feel.AddTrauma(.12f); }
                walletPunch?.Hop(3);
                walletGlow = 1;
            }

            if (session.DepartureSequence != seenDeparture)
            {
                seenDeparture = session.DepartureSequence;
                if (session.LastDeparture != null && session.LastDeparture.Outcome == CustomerOutcome.WalkedAway)
                {
                    sfx.Play(cues.walkOut);
                    sfx.Play(Voice(voice ? voice.voiceAngry : null, cues.npcAngry));
                    if (feel) feel.AddTrauma(.15f);
                }
            }

            // The last seconds of a shift: tick on each whole second, tock on each half, louder towards the end.
            float countdown = hud ? hud.countdownSeconds : tickingSeconds;
            if (!TradingHud.InCountdownWindow(session, countdown)) lastTick = -1;
            // Closed, paused or standing within the window (the clock runs only while the player decides): silent, and the
            // beat goes on from where it was when the clock runs again.
            else if (TradingHud.InCountdown(session, countdown) && trade.ShiftClockRunning)
            {
                int half = Mathf.CeilToInt(session.RemainingSeconds * 2);
                if (half != lastTick)
                {
                    lastTick = half;
                    bool tick = half % 2 == 0;
                    float urgency = Mathf.Lerp(.75f, 1, 1 - session.RemainingSeconds / Mathf.Max(.01f, countdown));
                    sfx.Play(cues.shiftCountdown ? cues.shiftCountdown : cues.clockTick, null,
                        urgency * (tick ? 1 : tockVolume), tick ? 1 : tockPitch);
                }
            }

            // Wallet counts up instead of jumping, with a coin tick per step and a punch.
            if (displayedGold != session.Gold)
            {
                int step = Mathf.Max(1, Mathf.Abs(session.Gold - displayedGold) / 12);
                displayedGold = displayedGold < session.Gold ? Mathf.Min(session.Gold, displayedGold + step) : Mathf.Max(session.Gold, displayedGold - step);
                if (displayedGold < session.Gold) sfx.Play(cues.coinTick, null, .35f);
            }
            if (hud && hud.walletText)
            {
                hud.walletText.text = TradingHud.FormatMoney(displayedGold);
                walletGlow = Mathf.MoveTowards(walletGlow, 0, dt * 1.6f);
                hud.walletText.color = Color.Lerp(walletRest, walletFlash, walletGlow);
                walletPunch?.Update(dt);
            }

            if (cues.ambience && trade.World && trade.World.ViewCamera)
                sfx.Loop(this, cues.ambience, trade.World.ViewCamera.transform.position,
                    session.ExpeditionId == 0 && (trade.AwayFromShop == null || !trade.AwayFromShop()) ? 1 : 0);
        }
    }
}
