using System;
using System.Linq;
using Hakaton.Character;
using Hakaton.Loot;
using Hakaton.Trading;
using Hakaton.Trading.Unity;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Hakaton.Tutorial
{
    /// <summary>
    /// The shop part of the tutorial (board, «Туториал · согласовано», 05–11). The goblin on the counter hands over two
    /// old wares (cap and fang); the player puts both on display and opens the shop. Two staged visitors answer exactly
    /// (<see cref="ScriptedHaggle"/>, numbers scaled to each ware's price R), the clock stands still, the way out and the backroom stay closed.
    /// Any two sales finish it: the shop closes, the goblin hints at the backroom and leaves in a poof.
    /// Explanations block movement and wait for E; lines during trading only comment.
    /// </summary>
    public sealed class ShopTutorial : MonoBehaviour
    {
        [Header("Scene")]
        public TradingPrototype trade;
        public PlayerControlGate control;
        public CounterGoblin goblin;
        public TutorialBubble bubble;
        [Tooltip("The backroom curtain: shut until the goblin calls the player in (the line that names it). Found in " +
                 "the scene when empty.")]
        public BackroomCurtain curtain;

        [Header("The two wares")]
        [Tooltip("Sold first, to the visitor who asks the price.")]
        public LootItem cap;
        [Tooltip("Sold second, to the visitor who names his price.")]
        public LootItem fang;
        string CapId => cap ? cap.id : string.Empty;
        string FangId => fang ? fang.id : string.Empty;

        [Header("Lines")]
        [TextArea] public string[] arrival =
        {
            "Вот моя лавка. Давно моя. Очень давно. Пока начнём со старых запасов.",
            "Шляпка и клык. Поставь их на витрину — пусть покупатели видят товар."
        };
        [TextArea] public string stockedLine = "Теперь становись за прилавок и открывай лавку.";
        [TextArea] public string bothFirst = "Сначала выставь оба товара.";
        [TextArea] public string capLesson = "Спрашивает цену. Число у товара — ориентир. Можешь назвать его или попросить больше.";
        [TextArea] public string fangLesson = "Этот уже назвал свою цену. Хочешь больше — предложи встречную. Но терпение у него не бесконечное.";
        [TextArea] public string cheapLine = "Можно было попросить больше. Но монеты уже у тебя.";
        [TextArea] public string walkedLine = "Ушёл? Товар-то остался. Следующий!";
        [TextArea] public string refusedLine = "Не хочешь — не продавай. Найдём другого.";
        [Tooltip("The goblin's last words; the last one sends him off in a poof. A save keeps how many lines of the " +
                 "current explanation were read, so a new line goes before the last one: a player saved in the middle " +
                 "of the finale then reads it instead of skipping or repeating one.")]
        [TextArea] public string[] finale =
        {
            "Вот и первые деньги. Теперь будет куда нести свои находки.",
            "Перед уходом загляни за занавеску. Там ещё кое-что есть.",
            "Там не пещера. Каждая карта — один раз. Последней придёт „Пора домой“: зажми и держи, пока не унесёт. В глубокую воду не суйся: я за тобой нырять не буду.",
            "А у меня дела поважнее."
        };

        public ShopTutorialStage Stage { get; private set; } = ShopTutorialStage.Done;
        public bool Active => Stage != ShopTutorialStage.Done;
        public event Action Changed;

        int linesRead;
        bool stockGiven, soldCap, soldFang, blocking, continueRequested;
        int seenSettlement, seenDeparture;
        long seenCustomer;
        TradingSession Session => trade.Session;

        /// <summary>A new game: the goblin is on the counter and starts talking.</summary>
        public void Begin()
        {
            Stage = ShopTutorialStage.Arrival;
            linesRead = 0;
            stockGiven = soldCap = soldFang = false;
            Enter();
        }

        public TutorialSave Save() => new TutorialSave { stage = (int)Stage, linesRead = linesRead, stockGiven = stockGiven };

        /// <summary>
        /// A save made in the middle (board, 08): the shop is closed, an unread line is shown again whole, wares already
        /// sold are not needed again. Which ware is still unsold is read from the shop itself.
        /// </summary>
        public bool TryRestore(TutorialSave save)
        {
            if (save == null || save.stage < 0 || save.stage > (int)ShopTutorialStage.Done) return false;
            Stage = (ShopTutorialStage)save.stage;
            linesRead = Mathf.Max(0, save.linesRead);
            stockGiven = save.stockGiven;
            soldCap = stockGiven && !Has(CapId);
            soldFang = stockGiven && !Has(FangId);
            Enter();
            return true;
        }

        void Enter()
        {
            seenSettlement = Session.SettlementSequence;
            seenDeparture = Session.DepartureSequence;
            seenCustomer = Session.CurrentCustomer?.Id ?? 0;
            goblin.Show(Active);
            Apply();
            Changed?.Invoke();
        }

        /// <summary>The shop rules that hold while the tutorial runs.</summary>
        void Apply()
        {
            bool on = Active;
            trade.ExitsLocked = on;
            Session.ClockPaused = on;
            Session.CustomerScript = on ? NextVisitor : null;
            trade.OpenRefusal = on && Stage < ShopTutorialStage.Trading ? bothFirst : null;
            // While the visitor talks the goblin's comments hang over his own head, clear of the visitor's lines.
            if (bubble)
            {
                bool over = on && Stage == ShopTutorialStage.Trading && goblin && goblin.face;
                bubble.FollowOverHead(over ? goblin.face.spriteRenderer : null, over ? ViewCamera : null);
            }
            if (!on) SetBlocking(false);
            UpdateCurtain(false);
        }

        /// <summary>The finale line that calls the player behind the curtain: the backroom opens with it.</summary>
        int InviteLine => Mathf.Max(0, Array.FindIndex(finale, line => line != null && line.Contains("занавеск")));

        /// <summary>The backroom is the player's: after the lesson, or from the goblin's call in the finale.</summary>
        public bool BackroomOpen => !Active || Stage == ShopTutorialStage.Finale && linesRead >= InviteLine;

        /// <summary>Shut while the backroom is not yet the player's; the goblin's call parts it before his eyes.</summary>
        void UpdateCurtain(bool lineShown)
        {
            if (!curtain) curtain = FindAnyObjectByType<BackroomCurtain>(FindObjectsInactive.Include);
            if (!curtain) return;
            if (lineShown && Active && Stage == ShopTutorialStage.Finale && linesRead == InviteLine) curtain.Invite();
            else if (!curtain.Invited || !BackroomOpen) curtain.Locked = !BackroomOpen;
        }

        Camera ViewCamera => goblin.viewer && goblin.viewer.TryGetComponent(out Camera own) ? own : Camera.main;

        bool Has(string id) => Session.Inventory.Any(i => i.Definition.Id == id) || Session.Slots.Any(i => i != null && i.Definition.Id == id);
        int SlotOf(string id)
        {
            for (int i = 0; i < Session.Slots.Count; i++) if (Session.Slots[i] != null && Session.Slots[i].Definition.Id == id) return i;
            return -1;
        }

        /// <summary>The staged visitor for the next unsold ware on display: the cap first, then the fang.</summary>
        CustomerTerms NextVisitor()
        {
            if (!Active) return null;
            int cap = soldCap ? -1 : SlotOf(CapId), fang = soldFang ? -1 : SlotOf(FangId);
            // Tuned at cap R = 60 (accepts up to 69, last offer 66, leaves at 90) and fang R = 120 (opens at 90, pays up
            // to 104, last offer 108, leaves at 135); kept in proportion to the wares' current prices.
            if (cap >= 0)
            {
                int r = Price(this.cap);
                return new CustomerTerms { RequestedSlot = cap, AsksPrice = true, MaxPrice = Scale(r, 1.15f),
                    Script = new ScriptedHaggle(Scale(r, 1.15f), Scale(r, 1.1f), Scale(r, 1.5f)) };
            }
            if (fang >= 0)
            {
                int r = Price(this.fang);
                return new CustomerTerms { RequestedSlot = fang, AsksPrice = false, OpeningRatio = FangOpening, MaxPrice = Scale(r, 104f / 120),
                    Script = new ScriptedHaggle(Scale(r, 104f / 120), Scale(r, .9f), Scale(r, 1.125f)) };
            }
            return null;
        }

        const float FangOpening = .75f;
        static int Price(LootItem ware) => ware ? ware.price : 1;
        static int Scale(int price, float ratio) => Mathf.Max(1, Mathf.FloorToInt(price * ratio + .5f));
        /// <summary>Selling the fang at the visitor's opening offer earns the goblin's grumble.</summary>
        int FangOpeningPrice => Scale(Price(fang), FangOpening);

        void Update()
        {
            if (!Active || !trade || Session == null || GamePause.Suspended) return;
            Apply();
            switch (Stage)
            {
                case ShopTutorialStage.Arrival: Explain(arrival, ShopTutorialStage.Stocking); break;
                case ShopTutorialStage.Stocking:
                    if (blocking) Explain(new[] { stockedLine }, ShopTutorialStage.Trading);
                    else if (stockGiven && SlotOf(CapId) >= 0 && SlotOf(FangId) >= 0 && !Session.IsOpen) { linesRead = 0; Explain(new[] { stockedLine }, ShopTutorialStage.Trading); }
                    break;
                case ShopTutorialStage.Trading: ObserveTrade(); break;
                case ShopTutorialStage.Finale: Explain(finale, ShopTutorialStage.Done); break;
            }
        }

        /// <summary>Shows the current line of a blocking explanation; E closes it. The last one moves to the next stage.</summary>
        void Explain(string[] lines, ShopTutorialStage next)
        {
            if (Session.IsOpen) return;
            if (linesRead >= lines.Length) { Advance(next); return; }
            if (!blocking)
            {
                SetBlocking(true);
                bubble.Say(lines[linesRead], true);
                goblin.Speak(linesRead == 0);
                // The wares are handed over with the line that names them, exactly once.
                if (Stage == ShopTutorialStage.Arrival && linesRead == lines.Length - 1) GiveStock();
                UpdateCurtain(true);
                return;
            }
            if (DialogueAdvance.Pressed && !bubble.SkipTyping()) continueRequested = true;
            if (!continueRequested) return;
            continueRequested = false;
            linesRead++;
            SetBlocking(false);
            bubble.Hide();
            Changed?.Invoke();
            if (linesRead >= lines.Length) Advance(next);
        }

        /// <summary>Ends the shop lesson where it stands (cheats, tests): the goblin leaves, the shop is free.</summary>
        public void Skip()
        {
            if (!Active) return;
            bubble.Hide();
            goblin.Show(false);
            Stage = ShopTutorialStage.Done;
            linesRead = 0;
            Apply();
            Changed?.Invoke();
        }

        /// <summary>Closes the line on screen, as E does.</summary>
        public void Continue()
        {
            if (blocking && !bubble.SkipTyping()) continueRequested = true;
        }

        void Advance(ShopTutorialStage next)
        {
            if (next == ShopTutorialStage.Done && goblin.isActiveAndEnabled) goblin.Poof();
            Stage = next;
            linesRead = 0;
            Apply();
            Changed?.Invoke();
        }

        void GiveStock()
        {
            if (stockGiven) return;
            stockGiven = true;
            foreach (var id in new[] { CapId, FangId })
            {
                var definition = Session.FindDefinition(id);
                if (definition != null) Session.SeedInventory(definition, 1);
            }
            trade.SelectStock(CapId);
            trade.RefreshPresentation();
            Changed?.Invoke();
        }

        void ObserveTrade()
        {
            if (Session.SettlementSequence != seenSettlement)
            {
                seenSettlement = Session.SettlementSequence;
                seenDeparture = Session.DepartureSequence;
                string sold = Session.LastSoldItem?.Definition.Id;
                if (sold == CapId) soldCap = true;
                if (sold == FangId) soldFang = true;
                if (sold == FangId && Session.LastSalePrice == FangOpeningPrice) bubble.Say(cheapLine, false);
                else bubble.Hide();
                Changed?.Invoke();
                if (soldCap && soldFang)
                {
                    // Any two sales end the lessons: the shop closes on its own.
                    trade.CloseShopNow();
                    Stage = ShopTutorialStage.Finale;
                    linesRead = 0;
                    Changed?.Invoke();
                }
                return;
            }
            if (Session.DepartureSequence != seenDeparture)
            {
                seenDeparture = Session.DepartureSequence;
                var outcome = Session.LastDeparture?.Outcome;
                if (outcome == CustomerOutcome.WalkedAway) bubble.Say(walkedLine, false);
                else if (outcome == CustomerOutcome.Refused) bubble.Say(refusedLine, false);
                else bubble.Hide();
            }
            var customer = Session.CurrentCustomer;
            if (customer != null && customer.Id != seenCustomer)
            {
                seenCustomer = customer.Id;
                bool cap = Session.CurrentDeal?.Item.Definition.Id == CapId;
                bubble.Say(cap ? capLesson : fangLesson, false);
                goblin.Speak(false);
            }
            if (!Session.IsOpen && Session.CurrentCustomer == null && bubble.Visible && !blocking && Time.frameCount % 600 == 0) bubble.Hide();
        }

        void SetBlocking(bool value)
        {
            blocking = value;
            if (control) { control.AllowPause(this, true); control.SetBlocked(this, value); }
        }

        void OnDisable()
        {
            SetBlocking(false);
            if (curtain) curtain.Locked = false;
            if (trade)
            {
                trade.ExitsLocked = false;
                trade.OpenRefusal = null;
                if (bubble) bubble.FollowOverHead(null, null);
                if (Session != null) { Session.ClockPaused = false; Session.CustomerScript = null; }
            }
        }
    }
}
