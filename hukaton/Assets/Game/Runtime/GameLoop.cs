using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hakaton.Backroom;
using Hakaton.Character;
using Hakaton.Decks;
using Hakaton.Decks.Unity;
using Hakaton.Economy.Unity;
using Hakaton.Expeditions;
using Hakaton.Feel;
using Hakaton.GodMountains;
using Hakaton.Hapay;
using Hakaton.ShopBlockout;
using Hakaton.SpecialItems;
using Hakaton.Trading;
using Hakaton.Trading.Unity;
using Hakaton.Tutorial;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Hakaton.Game
{
    public enum GamePhase { Shop, Expedition }

    /// <summary>Where a new game begins: the cave prologue, or right where the tutorial ends (for testing).</summary>
    public enum NewGameStart { Cave, AfterTutorial }

    /// <summary>Coordinates authored subsystems. Owns transitions and a single save, never constructs the scene.</summary>
    public sealed class GameLoop : MonoBehaviour
    {
        [Header("Authored game systems")]
        public TradingPrototype trade;
        public DeckPrototype workshop;
        public ExpeditionWorld expedition;
        public CoinWalletHost wallet;
        public ShopBackroomServices services;
        [Tooltip("A new game starts with the goblin on the counter.")]
        public ShopTutorial tutorial;
        [Tooltip("A new game opens in the cave prologue; the shop tutorial follows it. Empty: straight to the shop.")]
        public CaveTutorial cave;
        [Tooltip("The map at the door: opened outing points, a card with «Идти» / «Остаться». Empty: straight to the endless world.")]
        public OutingMap outingMap;
        [Tooltip("The shop's front door: shut, open for visitors, a crack open while the map is up; the knock at the end of the demo.")]
        public ShopDoor door;
        [Tooltip("The one trip to the god: the «?» on the map from the revenue goal until he is met. Empty: no «?».")]
        public GodMountainsVisit godVisit;
        [Tooltip("The goblin's word in the shop after the first drowning (once per save). Empty: just the notice.")]
        public GoblinLecture lecture;
        [Tooltip("The record of the brazier's and the PC's first-open guides (saved with the game).")]
        public Hakaton.Guide.GuideBook guides;
        [TextArea] public string[] drownLecture =
        {
            "Когда-нибудь ты научишься плавать, но не сегодня.",
            "Больше так не рискуй."
        };
        [Tooltip("Said once, as the shop's notice, the first time the player opens the shop after the tutorial (saved: never " +
                 "again; never in the tutorial's own trade). Empty: nothing.")]
        public string shiftClockLine = "Часы идут, только пока ты думаешь над ценой.";
        [Tooltip("How long the line about the shift clock stays up, seconds. It shows as the shop opens, while the first " +
                 "visitor walks in; his first line waits until it is gone, so his speech plate never covers it.")]
        [Min(1)] public float shiftClockLineSeconds = 5;
        [Tooltip("Back from the god: the goblin waits on the counter (the shop tutorial's goblin) and has a word, then poofs.")]
        [TextArea] public string[] godReturnLecture =
        {
            "Где ты был? Почему ты вернулся с пустыми руками?",
            "Так никуда не годится, партнёр.",
            "Но ладно, в этот раз прощаю, я видел по бухгалтерии. От тебя есть польза.",
            "А у меня есть для тебя кое-что интересное. Заглядывай."
        };
        [Header("Visitors about the previous owner")]
        [Tooltip("Now and then an ordinary visitor says one of these before naming his item (after the first revenue goal, " +
                 "never in the tutorial): the shop had an owner before. Empty: never.")]
        [TextArea] public string[] previousOwnerAsides =
        {
            "А где прежний хозяин? Он мне скидку обещал.",
            "Новенький? Прежний тоже начинал со шляпок.",
            "О, лавка снова открыта. Давно её не было.",
            "Тут раньше другой стоял. Вежливый был.",
            "Прежнему я тоже носил… ладно, неважно.",
            "Ты не видел того, кто тут торговал до тебя?"
        };
        [Tooltip("Chance that an ordinary visitor has a word about the previous owner.")]
        [Range(0, 1)] public float previousOwnerAsideChance = .08f;
        [Header("The stranger at the end of a shift, the end of the demo")]
        [Tooltip("Once per game the shift that closes with this much revenue (or more) — by itself, by the player, or by the " +
                 "bulk buyer taking everything — brings one more visitor as its last: a stranger (Visitor roster → Stranger, " +
                 "the blacksmith's look) who buys nothing and only talks, his lines read on like any visitor's. Revenue passed " +
                 "mid-shift: he comes at the end of that shift.")]
        [Min(1)] public int strangerRevenue = 808;
        [Tooltip("He also comes, whatever the revenue, at the end of the first shift closed after this many outings since the " +
                 "god was met: a slow trader still meets him (the demo has to end within 90 minutes for anyone).")]
        [Min(0)] public int strangerOutingsAfterGod = 2;
        [TextArea] public string[] strangerLines =
        {
            "Странно, эта лавка так давно пустовала.",
            "А ты кто такой?",
            "Где прежний хозяин, знаешь?",
            "...",
            "Не хочешь со мной говорить?",
            "Я бы на твоём месте был поаккуратнее."
        };
        [Tooltip("His face (and voice) on each of his lines, in order; missing entries are neutral.")]
        public CustomerMood[] strangerMoods =
        {
            CustomerMood.Neutral, CustomerMood.Neutral, CustomerMood.Neutral,
            CustomerMood.Displeased, CustomerMood.Displeased, CustomerMood.Angry
        };
        [Tooltip("When the shift is over after him, the goblin poofs in on the counter (the shop tutorial's goblin), the view " +
                 "turns to him, he says these lines (E or a click) and poofs away.")]
        [TextArea] public string[] strangerGoblinLines =
        {
            "Кто это был?",
            "Не слушай этого идиота.",
            "За работу, партнёр!",
            "И загляни ко мне. Нашёл тут кое-что от прежнего хозяина."
        };
        [Header("The stranger again: the end of the demo")]
        [Tooltip("Kept for the cheat menu's text: he no longer comes back by revenue. He comes back once as the last visitor " +
                 "of the first shift closed after the previous owner's apron has come home from the anthill (DungeonProgress.KeepsakeHome).")]
        [Min(1)] public int finaleRevenue = 1616;
        [Min(0)] public int finaleOutingsAfterStranger = 2;
        [Tooltip("The goblin's word when the previous owner's apron comes home from the anthill's prize chest.")]
        [TextArea] public string[] keepsakeLecture =
        {
            "Это ещё что? Где взял?",
            "Под холмом? В сундуке у муравьёв?",
            "…Положи на витрину. Или нет. Не клади.",
            "Продай кому-нибудь. Только не говори, откуда."
        };
        [TextArea] public string[] strangerReturnLines =
        {
            "Опять ты.",
            "Ты был под холмом. От тебя пахнет, как от него тогда.",
            "Значит, остался. Он тоже остался.",
            "Он тоже сначала просто торговал.",
            "Я ещё зайду.",
            "Если он вернётся — дверь не открывай."
        };
        public CustomerMood[] strangerReturnMoods =
        {
            CustomerMood.Displeased, CustomerMood.Neutral, CustomerMood.Neutral, CustomerMood.Neutral, CustomerMood.Displeased, CustomerMood.Angry
        };
        [Tooltip("The goblin's word after the stranger's second visit; then the knock and the end of the demo.")]
        [TextArea] public string[] strangerReturnGoblinLines =
        {
            "Опять этот?",
            "Что он тебе наплёл? А, неважно.",
            "Дверь как дверь. Ходил через неё и будешь ходить.",
            "За работу, партнёр."
        };
        [Tooltip("After the goblin's last word somebody knocks on the shop's door (ShopDoor: series of blows with short " +
                 "pauses) and does not stop until the player answers the door with E; then the door opens a little, the end card.")]
        public string knockLine = "Кто-то стучит. С той стороны двери.";
        [Tooltip("Seconds the knock's notice stays up (plus one).")]
        [Min(0)] public float knockSeconds = 3;
        [Tooltip("Seconds between reminders of the knock's notice while nobody answers the door.")]
        [Min(1)] public float knockLineEvery = 20;
        [Tooltip("The door's prompt while somebody knocks.")]
        public string answerDoorPrompt = "E  Открыть дверь";
        [Tooltip("Seconds the door stands opened to the knock before the screen goes dark.")]
        [Min(0)] public float answerSeconds = 1.6f;
        [Tooltip("Said as the door opens to the knock. Empty: nothing.")]
        public string answerLine = "За дверью никого.";
        [Tooltip("Seconds from the shift's end (the view back from the counter) to the goblin's puff.")]
        [Min(0)] public float strangerGoblinDelay = .6f;
        [Tooltip("Once the goblin has had his word after the stranger and gone: the end of the demo, once per game (ScreenFade " +
                 "title with titleCue). The game goes on after it.")]
        public string finaleTitle = "Конец демо";
        // Not serialized: the scene once kept an older caption (Kayosac picked the new lines, 2026-12-05).
        [NonSerialized] public string finaleCaption = "Спасибо за игру";
        /// <summary>The hook under the title, above the caption.</summary>
        [NonSerialized] public string finaleHook = "Он ещё постучит.";
        [Tooltip("The end card stays at least this long, then until any key or click.")]
        [Min(.5f)] public float finaleSeconds = 4;
        public string finalePrompt = "Нажми любую клавишу";
        public FirstPersonMotor player;
        [Tooltip("Special items (board «Спецпредметы»): sold by the goblin dealer once open, kept forever, used on outings with Q.")]
        public SpecialItemsHost specialItems;
        [Tooltip("хаPAY (board «Спецпредметы»): the collectors' site on the PC, opened by the special item «Аккаунт на хаPAY». " +
                 "Its clocks run while the game runs; a sale takes the goods from storage, then the display, into the shop's revenue.")]
        public HapayHost hapay;
        [Tooltip("Id of the special item that opens хаPAY.")]
        public string hapayAccountId = "hapay_account";
        [Header("Authored phase roots")]
        public GameObject shopGeometry;
        public GameObject expeditionGeometry;
        public Canvas shopHud;
        public Canvas progressCanvas;
        public TMP_Text objectiveLabel, resultLabel;
        [Tooltip("The goals list on the shop HUD (title and the revenue goal with their shadows). A completed goal leaves the "
            + "list; the revenue goal is the only one, so the whole block hides once it is reached.")]
        public GameObject goalsBlock;
        [Header("Presentation")]
        public ScreenFade fade;
        public SfxPlayer sfx;
        public SfxCue departCue, titleCue, goalCue;
        [Tooltip("How long the big «new goal» banner holds once the first goal is given (the shop tutorial is over).")]
        [Min(.5f)] public float goalBannerSeconds = 2.8f;
        [Tooltip("Heading size of the «new goal» banner against the location title's (big letters).")]
        [Min(1)] public float goalBannerScale = 1.5f;
        [Tooltip("Size of the «Новая цель лавки» line against the banner's heading (1 = as big).")]
        [Range(.3f, 1.2f)] public float goalCaptionScale = .85f;
        [Tooltip("Colour of the «Новая цель лавки» line; while the banner holds it pulses toward white.")]
        public Color goalCaptionColour = new Color(1, .8f, .1f, 1);
        [Tooltip("Celebration burst in front of the player when the revenue goal is reached.")]
        public VfxBurst goalConfetti;
        [Min(.05f)] public float departFadeSeconds = .35f;
        [Header("Progress")]
        [Min(1)] public int revenueGoal = 404;
        [Tooltip("The goals chain's later revenue goals (balance stage 6). The locks of the first goal (the place choice, the " +
                 "goblin's friendly trade, the special items, the bulk buyer) stay on revenueGoal.")]
        [Min(1)] public int secondRevenueGoal = 808;
        [Min(1)] public int thirdRevenueGoal = 1616;
        [Min(1)] public int lastRevenueGoal = 3232;
        [Tooltip("How long a new main goal's line glows in goalCaptionColour, seconds.")]
        [Min(0)] public float goalHighlightSeconds = 2;
        [Tooltip("The side goal «+ Отойди от холма на … м»: how far from the endless world's start hill, metres.")]
        [Min(1)] public int farGoalMetres = 250;
        [Tooltip("The side goal's line under the main one (Pixeloid, more modest than the main line; its shadow mirrors it). " +
                 "Empty: no side goals on screen.")]
        public TMP_Text sideGoalLabel;
        [Tooltip("On an outing, under the goals: «В сумке: N шт · ≈ S» (finds carried and their base prices). Empty: no line.")]
        public TMP_Text bagLabel;
        [Tooltip("The goals list's title («ЦЕЛИ:»); on an outing the list moves down by outingGoalsShift, clear of the hearts.")]
        public RectTransform goalsTitle;
        [Tooltip("On an outing the goals list (title, main, side and bag lines) sits this much lower than in the shop, in the " +
                 "HUD's layout units: clear of the hearts, the wallet and the effect badges top left.")]
        public Vector2 outingGoalsShift = new Vector2(0, -16);
        public bool persistProgress = true;
        public string saveFile = "hakaton-v1.json";
        [Tooltip("A new game started «after the tutorial» gets these coins in the wallet (balance stage 10: 100, about what " +
                 "a played tutorial leaves; the two lesson sales alone would be 173).")]
        [Min(0)] public int tutorialEarnings = 100;
        [Tooltip("...and this much revenue, as if the lessons had been sold at the counter (balance stage 10). Old saves are " +
                 "not touched: it is given only to a new game started «after the tutorial».")]
        [Min(0)] public int tutorialRevenue = 100;
        [Header("Locomotion tuning")]
        public float shopWalkSpeed = 2.1f, shopSprintSpeed = 3.5f, shopJumpHeight = .45f;
        public float worldWalkSpeed = 4f, worldSprintSpeed = 6.5f, worldJumpHeight = 1.2f;
        public GamePhase Phase { get; private set; }
        public bool GoalReached => trade.Session != null && trade.Session.GrossRevenue >= revenueGoal;
        /// <summary>The cheat completes the current main goal, whichever it is (after the tutorial, while a goal is left).</summary>
        public bool CanCompleteActiveGoal => Ready && !InCave && !tutorial.Active && CurrentGoal != MainGoal.None;
        /// <summary>The revenue marks of the goals chain: the first is <see cref="revenueGoal"/>.</summary>
        public GoalMarks GoalMarks => new GoalMarks(revenueGoal, secondRevenueGoal, thirdRevenueGoal, lastRevenueGoal);
        /// <summary>The main goal the player has now (balance stage 6): the first of the chain not done yet.</summary>
        public MainGoal CurrentGoal => trade && trade.Session != null ? GoalChain.Main(GoalFactsNow(), GoalMarks) : MainGoal.None;
        /// <summary>What the goals chain knows of the game now.</summary>
        public GoalFacts GoalFactsNow() => new GoalFacts
        {
            given = GoalGiven, revenue = trade.Session.GrossRevenue, goblinCardBought = goblinCardBought,
            lootBroughtHome = lootBroughtHome, godMet = godMet, goblinAfterGod = goblinAfterGod, finaleShown = finaleShown,
            trophyCardTaken = trophyCardTaken, displayFilled = displayFilled, wentFar = wentFar,
            anthillFound = expedition && expedition.Firsts != null && expedition.Firsts.anthillLineShown,
            keepsakeHome = Hakaton.Expeditions.DungeonProgress.KeepsakeHome, strangerVisited = strangerVisited,
            strangerReturned = strangerReturned, queenSlain = queenSlain, hapayOpen = hapay && hapay.Open, hapaySold = hapaySold,
            pitPrizeTaken = pitPrizeTaken
        };
        /// <summary>The side goal the player has now, under the main one (one at a time).</summary>
        /// <summary>The side goals in their own list now (all at once, any order; not tied to the main goal).</summary>
        public System.Collections.Generic.List<SideGoal> CurrentSideGoals => trade && trade.Session != null
            ? GoalChain.Sides(GoalFactsNow()) : new System.Collections.Generic.List<SideGoal>();
        // The goals chain's own facts (saved in GameSave.goals).
        bool goblinCardBought, lootBroughtHome, goblinAfterGod, finaleShown, trophyCardTaken, displayFilled, wentFar, hapaySold, pitPrizeTaken;
        int shownSides = -1;
        // The main goal on screen; a change is announced (sound, the line glowing, the banner of a revenue goal) once the
        // goals are in view. A loaded save takes its goal silently.
        MainGoal shownGoal;
        bool goalsTracked, goalFanfarePending;
        string goalNoticePending;
        float goalHighlightUntil;
        Color objectiveColour = Color.white;
        long bannerTarget;
        /// <summary>The first goal is the player's once the cave and the shop tutorial are behind him: only then is it listed.</summary>
        public bool GoalGiven => !InCave && !tutorial.Active;
        /// <summary>Map points marked «after the revenue goal» (the god's «?») appear only once it is reached.</summary>
        public bool PlaceChoiceUnlocked => GoalReached;
        /// <summary>The endless (procedural) world opens only once the god has been met (in a scene without the god's
        /// trip, with the revenue goal).</summary>
        public bool EndlessWorldUnlocked => godMet || !godVisit && PlaceChoiceUnlocked;
        /// <summary>The save file, in <see cref="GameSaveFolder.Current"/> (the player's folder; a temporary one under tests).</summary>
        public string SavePath => Path.Combine(GameSaveFolder.Current, EditorSaveFile ?? saveFile);
#if UNITY_EDITOR
        /// <summary>
        /// Dev tooling: an editor (a worktree's) can play on a save file of its own (SessionState «Hakaton.SaveFile», set
        /// per editor process), so its tests never touch the player's progress. Never in a build.
        /// </summary>
        static string EditorSaveFile
        {
            get { string file = UnityEditor.SessionState.GetString("Hakaton.SaveFile", ""); return file.Length > 0 ? file : null; }
        }
#else
        static string EditorSaveFile => null;
#endif
        public string LastNotice { get; private set; }
        public bool Ready { get; private set; }
        /// <summary>This launch continued a saved game (the main menu's «Продолжить»).</summary>
        public bool LoadedFromSave { get; private set; }
        /// <summary>This launch began a new game by itself: no save, nothing broken (the cave, or the shop for tests).</summary>
        public bool FreshStart { get; private set; }
        /// <summary>The cave prologue is running: leaving now starts it again next time.</summary>
        public bool InCave => cave && cave.Active;
        /// <summary>Leaving now loses something: the cave run or the current outing (the shop is saved as it is).</summary>
        public bool LeavingLosesProgress => Ready && (InCave || InGodMountains || Phase == GamePhase.Expedition);
        /// <summary>The trip to the god is running: leaving now leaves him unmet, his «?» stays on the map.</summary>
        public bool InGodMountains => godVisit && godVisit.Active;
        /// <summary>The god has been met (saved): his «?» is gone from the map for good.</summary>
        public bool GodMet => godMet;
        /// <summary>An anthill's Queen has been slain (saved): the ant compass is for sale.</summary>
        public bool QueenSlain => queenSlain;
        [Tooltip("The name of the anthill's Queen (WorldCreature.displayName): slaying her the first time opens the ant compass.")]
        public string queenName = "Матка";
        bool queenSlain;

        void NoteSlain(Hakaton.Expeditions.WorldCreature creature)
        {
            if (queenSlain || !creature || creature.displayName != queenName) return;
            queenSlain = true;
            dirty = true;
        }
        /// <summary>The goblin is in the shop with his word about deep water.</summary>
        public bool LectureActive => lecture && lecture.Active;
        /// <summary>The drowning lecture was heard to the end (saved): later drownings only get the notice.</summary>
        public bool DrownLectureGiven => drownLectureGiven;
        /// <summary>The line about the shift clock has been shown (saved): the first shift after the tutorial had it.</summary>
        public bool ShiftClockLineGiven => shiftClockLineGiven;
        /// <summary>The one-time lesson cards (built at start).</summary>
        public TipCard Tips { get; private set; }

        /// <summary>A lesson card may open: nothing fading, no one talking, not on the way between the shop and an outing.</summary>
        bool TipsMayOpen() => !(fade && fade.Busy) && !LectureActive && !departing && !expedition.Returning
            && !(tutorial && tutorial.bubble && tutorial.bubble.Visible) && !(cave && cave.bubble && cave.bubble.Visible);
        bool shiftClockLineGiven;
        bool restoring, dirty, goalCelebrated, preserveInvalidSave, startingOver, drownLectureGiven, godMet, godLectureRunning;
        // The stranger: an endless outing is back (the card pool); he has come (saved); sent for this closing; the
        // goblin's word after him; the end of the demo waiting for the screen.
        /// <summary>The loot id of the previous owner's apron (Loot/Items/delmon_apron).</summary>
        public const string KeepsakeId = "delmon_apron";
        bool keepsakeLectureRunning;
        bool endlessVisited, strangerVisited, strangerSent, strangerForced, strangerGoblinDue, strangerLectureRunning, finalePending;
        float strangerGoblinAt, finaleHoldUntil, finaleAt;
        // The stranger's second visit (saved), sent for this closing, the goblin's word after it; the outings counted at
        // the god and at the first visit (saved; -1: not yet).
        bool strangerReturned, strangerReturnSent, goblinAfterReturn;
        int journeysAtGod = -1, journeysAtStranger = -1;
        // Outings made (the workshop's journeys) when the story first sent the player off to find an anthill (saved; -1: not yet).
        int journeysAtHunt = -1;
        KeepsakeShow keepsakeShow;
        string lastAside;
        // The old chance's count of shifts (saved as it was, so older saves keep it; no longer used).
        int strangerChances;
        /// <summary>The stranger has come (saved): he does not come again.</summary>
        public bool StrangerVisited => strangerVisited;
        /// <summary>The stranger has come back (saved): the end of the demo has been set going.</summary>
        public bool StrangerReturned => strangerReturned;
        int Journeys => workshop && workshop.Model != null ? workshop.Model.Journeys : 0;
        /// <summary>Outings since the god was met (0 before).</summary>
        public int OutingsSinceGod => godMet && journeysAtGod >= 0 ? Math.Max(0, Journeys - journeysAtGod) : 0;
        /// <summary>Outings since the stranger's first visit (0 before).</summary>
        public int OutingsSinceStranger => strangerVisited ? Math.Max(0, Journeys - journeysAtStranger) : 0;
        /// <summary>An outing into the endless world has come back (saved): the card pool's third stage.</summary>
        public bool EndlessVisited => endlessVisited;
        /// <summary>The end of the demo has been shown (saved): once per game.</summary>
        public bool FinaleShown => finaleShown;
        /// <summary>The end of the demo: somebody knocks at the door and waits for the player to open it (with E).</summary>
        public bool FinalePending => finalePending;
        /// <summary>The player has opened the door to the knock: the title is on its way.</summary>
        public bool AnsweringKnock => answeringKnock;
        bool answeringKnock;
        // The return notice waits until the goblin has had his say.
        string noticeAfterLecture;
        // Survives the scene reload of StartOver; read once by the next new game.
        static NewGameStart? pendingStart;
        GoblinCardShop cardShop => services.cardShop;
        long activeOuting;
        bool shopWasOpen;
        int salesAtOpen;
        float noticeUntil, nextTimedSave;
        // The big «new goal» banner of a revenue goal: armed when that goal becomes the main one in front of the player,
        // shown once the screen is free. A loaded save never shows it again.
        bool goalBannerPending;
        float goalBannerAt;
        /// <summary>«Справочник»: the items the player has had in hand (picked up, or in the shop), saved.</summary>
        public readonly Hakaton.Computer.PcCodexSeen CodexSeen = new Hakaton.Computer.PcCodexSeen();
        CodexAtlas codex;
        /// <summary>«Справочник»: where every item comes from, read from the game's own tables when first asked.</summary>
        public CodexAtlas Codex => codex ??= new CodexAtlas(expedition);

        void Start()
        {
            if (!trade || trade.Session == null || !workshop || workshop.Model == null || !expedition || !wallet
                || !services || !services.cardShop || !tutorial || !player || !shopGeometry || !expeditionGeometry || !shopHud || !progressCanvas
                || !objectiveLabel || !resultLabel || !goalsBlock
                || trade.walletHost != wallet || workshop.walletHost != wallet)
            { Debug.LogError("Hakaton scene references are incomplete. Assign GameLoop in the saved scene.", this); enabled = false; return; }
            // The shop's notice line is loud: a plate of its own, bigger letters, a hop and a flash on every new notice.
            NoticePlate.Attach(resultLabel);
            // One-time lessons are cards with a pause (Kayosac, 2026-12-05); the outings ask for theirs through the world.
            Tips = TipCard.Create(transform, resultLabel.font);
            Tips.time = expedition.time;
            Tips.control = player.control;
            Tips.CanOpen = TipsMayOpen;
            expedition.LessonCards = (id, text) => Tips.ShowOnce(id, text);
            // The PC sells the shop's shift upgrade («Время смены»); the session is built at runtime, so it is handed over here.
            if (services.computer) services.computer.Shop = trade.Session;
            // «Справочник» on the PC: the items the player has had (saved here) and where every item comes from.
            if (services.computer)
            {
                services.computer.Seen = CodexSeen;
                services.computer.Atlas = Codex;
            }
            CodexSeen.Changed += MarkDirty;
            expedition.Collected += item => { if (item) CodexSeen.Mark(item.id); };
            // «Выносливость» on the PC: the player's own upgrade, handed over the same way.
            if (services.computer && player.stamina) services.computer.Stamina = player.stamina.Upgrade;
            // «Сердца» on the PC: the outing hearts of the player's vitals.
            if (services.computer && expedition.vitals) services.computer.Hearts = expedition.vitals.Upgrade;
            // «Перезарядка пинка» on the PC: steps shorten the kick's cooldown on outings.
            if (services.computer && KickUpgrade != null) services.computer.Kick = KickUpgrade;
            // «Урон пинка» on the PC: ×2, ×3, ×4 the kick's damage to creatures.
            if (services.computer) services.computer.KickDamage = KickDamage;
            // «Закрой окно» on the PC: never during the shop tutorial or in the cave, and not before the god has been met
            // (balance stage 10); its counters are saved.
            if (Popups)
            {
                Popups.Allowed = () => !tutorial.Active && !InCave && godMet;
                Popups.Changed += MarkDirty;
            }
            // The frightened Гвоздик: after the stranger, then after хаPAY; never in the tutorial or the cave; saved.
            if (NailFear)
            {
                NailFear.Allowed = () => !tutorial.Active && !InCave;
                NailFear.StrangerMet = () => strangerVisited;
                NailFear.HapayOwned = () => specialItems && specialItems.Inventory.Owns(hapayAccountId);
                NailFear.Changed += MarkDirty;
            }
            // Special items: the phone and the player open after the god (once the goblin has had his word); the dealer sells them, the PC grows the battery.
            if (specialItems)
            {
                specialItems.UnlockCheck = unlock => unlock == SpecialItemUnlock.Always || unlock == SpecialItemUnlock.FirstGoal && GoalReached
                    // The goblin's word after the god ends with «у меня есть для тебя кое-что интересное»: the items open then.
                    || unlock == SpecialItemUnlock.AfterGod && godMet && !godLectureRunning
                    // The goblin's word after the stranger ends with «загляни ко мне…»: the хаPAY account opens then.
                    || unlock == SpecialItemUnlock.AfterStranger && strangerVisited && !strangerGoblinDue && !strangerLectureRunning
                    // The first anthill found (the player has come up to one: «Найди Муравейник» done), or later story
                    // steps in older saves: the ant compass is for sale on the goblin's table from his next visit (Kayosac).
                    || unlock == SpecialItemUnlock.AfterAnthill
                        && (expedition && expedition.Firsts != null && expedition.Firsts.anthillLineShown
                            || Hakaton.Expeditions.DungeonProgress.KeepsakeHome || queenSlain);
                if (expedition) expedition.CreatureDied += NoteSlain;
                cardShop.SpecialItems = specialItems;
                if (services.computer) services.computer.SpecialItems = specialItems;
                specialItems.Inventory.Changed += MarkDirty;
            }
            if (hapay)
            {
                hapay.Stock = new HapayShopStock(trade.Session, trade.lootCatalog);
                hapay.SellGoods = SellToCollector;
                hapay.ItemName = id => { var item = trade.lootCatalog ? trade.lootCatalog.Find(id) : null; return item ? item.displayName : id; };
                hapay.ItemIcon = id => { var item = trade.lootCatalog ? trade.lootCatalog.Find(id) : null; return item ? item.icon : null; };
                hapay.Market.Changed += MarkDirty;
                hapay.Sold += NoteHapaySale;
                if (services.computer) services.computer.Hapay = hapay;
            }
            // The bulk buyer («Скупщик») comes only once the shop has made its revenue goal. The session checks its own
            // revenue against it, so the unlock holds after loading a save and after the cheat completes the goal.
            trade.Session.BulkBuyerUnlockRevenue = revenueGoal;
            // A shift that closes with the stranger's revenue brings him as its last visitor (once per game).
            trade.Session.ClosingVisitor = StrangerAtClosing;
            trade.Session.VisitorAside = PreviousOwnerAside;
            // The goblin's word at the counter holds the shift clock like any story visitor's.
            trade.ShiftClockHold = () => LectureActive;
            // The shop's room tone is not heard on the god's mountain (that trip has no expedition of its own).
            trade.AwayFromShop = () => InGodMountains;
            trade.ExpeditionRequested += TryDepartFromDoor;
            trade.DoorPrompt = () => finalePending && !finaleShown ? answerDoorPrompt : null;
            workshop.OutingCompleted += CompleteOuting;
            trade.Session.Changed += MarkDirty;
            workshop.Model.Changed += MarkDirty;
            if (outingMap) outingMap.Changed += MarkDirty;
            cardShop.Visits.Changed += MarkDirty;
            // The goblin dealer trades «по-свойски» (face up, half price, no dummy) until the shop's first goal; his first
            // call or opening after it lays a new usual table and he explains the usual trade.
            cardShop.FriendlyTrade = () => !GoalReached;
            tutorial.Changed += MarkDirty;
            if (player.stamina) player.stamina.Upgrade.Changed += MarkDirty;
            if (expedition.vitals) expedition.vitals.Upgrade.Changed += MarkDirty;
            if (KickUpgrade != null) KickUpgrade.Changed += MarkDirty;
            KickDamage.Changed += MarkDirty;
            if (lecture) lecture.Finished += OnLectureFinished;
            if (guides)
            {
                guides.Progress.Changed += MarkDirty;
                // The brazier's and the PC's tours come at their first use, from the very first visit to the backroom
                // (Kayosac, 2026-12-05: no waiting for the first outing), so no AutoStart gate is set.
            }
            // Anthills are small until a prize chest has been opened (saved): a new game starts with none opened.
            Hakaton.Expeditions.DungeonProgress.Restore(false);
            Hakaton.Expeditions.DungeonProgress.Changed += MarkDirty;
            Hakaton.Expeditions.DungeonProgress.PitPrizeTaken += NotePitPrize;
            restoring = true;
            string warning = null;
            bool loaded = false;
            if (persistProgress)
            {
                if (!GameSaveFolder.IsRedirected && EditorSaveFile == null)
                    GameSaveFolder.ImportPreviousDesktopSlot(SavePath, Application.companyName);
                if (GameSaveStore.Load(SavePath, ValidateSave, out var save, out warning)) loaded = Restore(save);
                else if (warning != null)
                {
                    preserveInvalidSave = !GameSaveStore.PreserveInvalidFiles(SavePath, out var preservationError);
                    if (preserveInvalidSave) warning = preservationError;
                }
            }
            LoadedFromSave = loaded;
            SetPhase(GamePhase.Shop);
            // A new game (no save): the cave prologue, then the goblin partner on the counter.
            bool afterTutorial = false;
            if (!loaded && warning == null)
            {
                FreshStart = true;
                afterTutorial = pendingStart == NewGameStart.AfterTutorial;
                if (afterTutorial)
                {
                    wallet.Wallet.Credit(tutorialEarnings);
                    trade.Session.AddRevenue(tutorialRevenue);
                }
                else if (cave) EnterCave();
                else tutorial.Begin();
            }
            pendingStart = null;
            restoring = false; Ready = true;
            if (afterTutorial) dirty = true;
            // A loaded save takes its current goal silently; a new game announces its first one.
            goalsTracked = !loaded;
            objectiveColour = objectiveLabel.color;
            goalLines = new[] { goalsTitle, objectiveLabel ? objectiveLabel.rectTransform : null,
                sideGoalLabel ? sideGoalLabel.rectTransform : null, bagLabel ? bagLabel.rectTransform : null };
            goalLineHomes = Array.ConvertAll(goalLines, line => line ? line.anchoredPosition : Vector2.zero);
            goalsTitleLabel = goalsTitle ? goalsTitle.GetComponent<TMP_Text>() : null;
            goalsTitleText = goalsTitleLabel ? goalsTitleLabel.text : "";
            cardShop.Bought += NoteGoblinCardBought;
            if (expedition.trophies) expedition.trophies.Arrived += NoteTrophyCard;
            if (tutorial.Active || cave && cave.Active) Notify(string.Empty, 0);
            else
            {
                bool fresh = !loaded || trade.Session.GrossRevenue == 0 && trade.Session.Inventory.Count == 0;
                string line = warning ?? (fresh
                    ? "Колоды готовы. Выйдите через дверь за первой добычей.\nЦель лавки — " + revenueGoal + " монет выручки."
                    : "С возвращением. Запас, колоды и выручка сохранены.");
                // The first word of the shop is a lesson card, once per game.
                if (warning != null || !fresh || !Tips.ShowOnce("shop-start", line)) Notify(line, 9);
            }
            RefreshProgress();
            nextTimedSave = Time.unscaledTime + 15;
        }

        void OnDestroy()
        {
            if (trade) trade.ExpeditionRequested -= TryDepartFromDoor;
            if (services && cardShop) cardShop.Bought -= NoteGoblinCardBought;
            if (expedition && expedition.trophies) expedition.trophies.Arrived -= NoteTrophyCard;
            if (outingMap) outingMap.Changed -= MarkDirty;
            if (workshop) workshop.OutingCompleted -= CompleteOuting;
            if (trade?.Session != null) trade.Session.Changed -= MarkDirty;
            if (workshop?.Model != null) workshop.Model.Changed -= MarkDirty;
            if (services && cardShop) cardShop.Visits.Changed -= MarkDirty;
            if (tutorial) tutorial.Changed -= MarkDirty;
            if (player && player.stamina) player.stamina.Upgrade.Changed -= MarkDirty;
            if (expedition && expedition.vitals) expedition.vitals.Upgrade.Changed -= MarkDirty;
            if (kickUpgrade != null) kickUpgrade.Changed -= MarkDirty;
            if (kickDamage != null) kickDamage.Changed -= MarkDirty;
            if (specialItems) specialItems.Inventory.Changed -= MarkDirty;
            if (hapay) { hapay.Market.Changed -= MarkDirty; hapay.Sold -= NoteHapaySale; }
            if (lecture) lecture.Finished -= OnLectureFinished;
            if (guides) guides.Progress.Changed -= MarkDirty;
            if (Popups) Popups.Changed -= MarkDirty;
            if (NailFear) NailFear.Changed -= MarkDirty;
            Hakaton.Expeditions.DungeonProgress.Changed -= MarkDirty;
            Hakaton.Expeditions.DungeonProgress.PitPrizeTaken -= NotePitPrize;
        }
        /// <summary>The PC's popup mini-game (part of the backroom PC prefab).</summary>
        Hakaton.Computer.PcPopupAttack Popups => services && services.computer ? services.computer.popups : null;
        Hakaton.Computer.PcNailFear NailFear => services && services.computer ? services.computer.nailFear : null;
        // Quitting (and leaving Play mode in the editor) saves here, while everything is still alive; then the scene is torn
        // down in no particular order, so OnDisable must not save again: the special items and хаPAY would already be
        // destroyed and the save would be overwritten without them (they were lost on every quit).
        bool quitting;
        void OnApplicationQuit() { SaveNow(); quitting = true; }
        void OnApplicationPause(bool paused) { if (paused) SaveNow(); }
        void OnDisable() { if (Ready && !quitting) SaveNow(); }
        void MarkDirty() { if (!restoring) dirty = true; }

        /// <summary>
        /// «Перезарядка пинка» bought on the PC (<see cref="Hakaton.Character.KickUpgrade"/>), from the kick prefab's own
        /// cooldown; every change sets the kick's cooldown. Null when the scene has no kick.
        /// </summary>
        public Hakaton.Character.KickUpgrade KickUpgrade
        {
            get
            {
                if (kickUpgrade != null || !expedition || !expedition.kick) return kickUpgrade;
                var kick = expedition.kick;
                kickUpgrade = new Hakaton.Character.KickUpgrade(Mathf.Max(.1f, kick.cooldown));
                kickUpgrade.Changed += () => { if (kick) kick.cooldown = kickUpgrade.Cooldown; };
                return kickUpgrade;
            }
        }
        Hakaton.Character.KickUpgrade kickUpgrade;

        /// <summary>«Урон пинка» bought on the PC; every change sets the kick's damage multiplier (KickRules).</summary>
        public Hakaton.Character.KickDamageUpgrade KickDamage
        {
            get
            {
                if (kickDamage != null) return kickDamage;
                kickDamage = new Hakaton.Character.KickDamageUpgrade();
                kickDamage.Changed += () => Hakaton.Expeditions.KickRules.DamageMultiplier = kickDamage.Multiplier;
                Hakaton.Expeditions.KickRules.DamageMultiplier = kickDamage.Multiplier;
                return kickDamage;
            }
        }
        Hakaton.Character.KickDamageUpgrade kickDamage;

        /// <summary>
        /// The goblin, trophy cards and the phone offer only the cards of the player's pool stage (CardPool): 1 until the
        /// god is met, 2 after him, 3 after the first return from the endless world. Derived, never saved on its own.
        /// </summary>
        void SyncPoolStage()
        {
            if (workshop && workshop.Model != null) workshop.Model.PoolStage = CardPool.StageOf(godMet, endlessVisited);
        }
        void LateUpdate()
        {
            if (!Ready) return;
            SyncPoolStage();
            if (Popups) Popups.CountPlayTime(Time.unscaledDeltaTime);
            // Once the endless world is open, the first shift opened with a full display starts with the bulk buyer.
            trade.Session.BulkBuyerPromised = EndlessWorldUnlocked;
            celebratedNow = false;
            TrackShift();
            // The whole tutorial is behind the player: a later new game may skip it.
            if (Phase == GamePhase.Shop && !tutorial.Active && !InCave) MenuProgress.MarkTutorialCompleted();
            TrackGoals();
            TrackSideGoal();
            TryShowGoalBanner();
            TrackStranger();
            KnockUntilAnswered();
            if (door) door.Ajar = Phase == GamePhase.Shop && (outingMap && outingMap.IsOpen || departing && !answeringKnock);
            TickHapay();
            if (Phase == GamePhase.Shop && !expedition.Returning)
            {
                if (GoalReached && !goalCelebrated && !trade.Session.IsOpen && !services.IsOpen && !LectureActive)
                {
                    goalCelebrated = true; dirty = true; celebratedNow = true;
                    if (sfx) sfx.Play(goalCue);
                    var eye = trade.World.ViewCamera.transform;
                    VfxBurst.Spawn(goalConfetti, eye.position + eye.forward * 2.5f + Vector3.up * .6f, Quaternion.identity, null, Color.white);
                    if (fade) fade.StartCoroutine(fade.ShowTitle("Лавка процветает!", revenueGoal + " монет выручки · можно продолжать", 2.4f));
                }
                if (dirty || Time.unscaledTime >= nextTimedSave) SaveNow();
            }
            RefreshProgress();
        }
        /// <summary>хаPAY is open once the account is bought; its clocks run while the game runs (not paused, not in a menu).</summary>
        void TickHapay()
        {
            if (!hapay) return;
            hapay.Open = specialItems && specialItems.Inventory.Owns(hapayAccountId);
            if (!GamePause.Suspended) hapay.Tick(Time.unscaledDeltaTime);
        }

        /// <summary>A collector buys a set on хаPAY: from storage first, then the display, into the shop's revenue.</summary>
        bool SellToCollector(IReadOnlyList<HapayWant> wants, int price)
        {
            var list = new List<KeyValuePair<string, int>>();
            foreach (var want in wants) list.Add(new KeyValuePair<string, int>(want.item, want.count));
            if (!trade.Session.SellSet(list, price)) return false;
            trade.RefreshPresentation();
            dirty = true;
            return true;
        }

        /// <summary>Notes a worked shift (a sale, then the shop closed) for the goblin dealer's save; it no longer gates his call.</summary>
        void TrackShift()
        {
            bool open = trade.Session.IsOpen;
            if (open && !shopWasOpen) { salesAtOpen = trade.Session.SalesCount; AnnounceShiftClock(); }
            if (!open && shopWasOpen)
            {
                cardShop.Visits.ShiftClosed(trade.Session.SalesCount > salesAtOpen);
                // A save from before the end of the demo, where the stranger had come already: the title comes at the end
                // of the first shift closed with his revenue, without a second visit.
                if (strangerReturned && !finaleShown && !finalePending && !strangerGoblinDue && !strangerLectureRunning)
                    finalePending = true;
            }
            shopWasOpen = open;
        }
        /// <summary>
        /// The first shift the player opens after the tutorial: once per save, the shop's notice tells how its clock runs
        /// (only while the player decides on a price). It shows while the first visitor walks in, and his first line waits
        /// until it is gone (TradingPrototype.VisitorHeldByNotice). Not in the tutorial's trade, nor in the cave.
        /// </summary>
        void AnnounceShiftClock()
        {
            if (shiftClockLineGiven || tutorial.Active || InCave || string.IsNullOrEmpty(shiftClockLine)) return;
            shiftClockLineGiven = true;
            dirty = true;
            // A lesson card (the world stands while it is up); without one the plate holds the first visitor.
            if (!Tips.ShowOnce("shift-clock", shiftClockLine)) trade.ShowNotice(shiftClockLine, shiftClockLineSeconds, holdVisitor: true);
        }

        /// <summary>
        /// The shift is about to close (by itself, by the player, by the bulk buyer): once per game, with
        /// <see cref="strangerRevenue"/> made (or by the cheat), one more visitor — the stranger who only talks. Null: the
        /// shop closes as usual.
        /// </summary>
        CustomerTerms StrangerAtClosing()
        {
            if (tutorial.Active || InCave || strangerLines == null || strangerLines.Length == 0) return null;
            if (!strangerVisited)
            {
                // Not before the goblin's news after the god: the stranger comes after the goblin's part of the story.
                if (!strangerForced && !goblinAfterGod) return null;
                if (!strangerForced && !StrangerFirstDue(strangerVisited, trade.Session.GrossRevenue, strangerRevenue, godMet,
                        OutingsSinceGod, strangerOutingsAfterGod)) return null;
                strangerForced = false;
                strangerSent = true;
                strangerReturnSent = false;
                return new CustomerTerms { Name = "Незнакомец", Talk = strangerLines, TalkMoods = strangerMoods };
            }
            // Again, once: the end of the demo. Not while his first visit's word is still going on.
            if (strangerReturned || strangerGoblinDue || strangerLectureRunning || strangerReturnLines == null
                || strangerReturnLines.Length == 0) return null;
            if (!strangerForced && !StrangerReturnDue(strangerReturned, Hakaton.Expeditions.DungeonProgress.KeepsakeHome, OutingsSinceStranger)) return null;
            strangerForced = false;
            strangerSent = true;
            strangerReturnSent = true;
            return new CustomerTerms { Name = "Незнакомец", Talk = strangerReturnLines, TalkMoods = strangerReturnMoods };
        }

        /// <summary>
        /// The stranger at the counter counts as come (saved). Once the shift has really ended after him (the shop closed, the
        /// view back from the counter, nothing in front), the goblin poofs in on the counter with his word.
        /// </summary>
        void TrackStranger()
        {
            var customer = trade.Session.CurrentCustomer;
            if (strangerSent && customer != null && customer.IsTalker)
            {
                strangerSent = false;
                strangerGoblinDue = true;
                goblinAfterReturn = strangerReturnSent;
                if (strangerReturnSent) { if (!strangerReturned) { strangerReturned = true; dirty = true; } }
                else if (!strangerVisited) { strangerVisited = true; journeysAtStranger = Journeys; dirty = true; }
            }
            if (!strangerGoblinDue) return;
            if (Phase != GamePhase.Shop || trade.Session.IsOpen || trade.ViewTransitioning || services.IsOpen || LectureActive
                || GamePause.Suspended || expedition.Returning || departing)
            {
                strangerGoblinAt = Time.unscaledTime + strangerGoblinDelay;
                return;
            }
            if (Time.unscaledTime < strangerGoblinAt) return;
            strangerGoblinDue = false;
            var goblinLines = goblinAfterReturn ? strangerReturnGoblinLines : strangerGoblinLines;
            if (lecture && tutorial.goblin && !tutorial.Active && goblinLines != null && goblinLines.Length > 0)
                strangerLectureRunning = lecture.Play(goblinLines, tutorial.goblin, true);
            // No goblin to have his word: after the second visit the end of the demo straight away.
            if (!strangerLectureRunning && goblinAfterReturn) Knock();
        }

        /// <summary>Does the stranger come as the last visitor of a closing shift? Not yet come and the revenue made.</summary>
        public static bool StrangerDue(bool visited, long revenue, long threshold) => !visited && revenue >= threshold;

        /// <summary>His first visit: the revenue made, or (once the god is met) the outings since the god done.</summary>
        public static bool StrangerFirstDue(bool visited, long revenue, long threshold, bool godMet, int outingsSinceGod, int outings) =>
            !visited && (revenue >= threshold || godMet && outingsSinceGod >= outings);

        /// <summary>Does the stranger come back (the end of the demo)? Not yet back, and the previous owner's apron brought
        /// home from the anthill, and at least one outing since his first visit (an apron brought before he came does not
        /// bring him back at the very next shift): the end waits until the player has seen the anthill's depth.</summary>
        public static bool StrangerReturnDue(bool returned, bool keepsakeHome, int outingsSince) => !returned && keepsakeHome && outingsSince >= 1;

        /// <summary>
        /// The goblin is gone after the stranger's second visit: somebody knocks on the shop's door and goes on knocking
        /// until the player answers the door (<see cref="KnockUntilAnswered"/>, <see cref="AnswerTheKnock"/>).
        /// </summary>
        void Knock()
        {
            if (finaleShown) return;
            finalePending = true;
            finaleAt = 0;
        }

        /// <summary>
        /// A word about the shop's previous owner for an ordinary visitor now and then (after the first revenue goal, not
        /// in the tutorial or the cave), never the same twice in a row. Its own chance: the visitors' terms are untouched.
        /// </summary>
        string PreviousOwnerAside()
        {
            if (tutorial.Active || InCave || !GoalReached || previousOwnerAsides == null || previousOwnerAsides.Length == 0) return null;
            if (UnityEngine.Random.value >= previousOwnerAsideChance) return null;
            string line = previousOwnerAsides[UnityEngine.Random.Range(0, previousOwnerAsides.Length)];
            if (line == lastAside && previousOwnerAsides.Length > 1)
                line = previousOwnerAsides[(Array.IndexOf(previousOwnerAsides, line) + 1) % previousOwnerAsides.Length];
            lastAside = line;
            return line;
        }

        /// <summary>
        /// Somebody knocks and waits: series of blows go on, without end, while the player is in the quiet shop (they hush
        /// while a window, a talk or the pause is up). The notice reminds now and then. The end of the demo comes only
        /// through the door (<see cref="AnswerTheKnock"/>), once per game.
        /// </summary>
        void KnockUntilAnswered()
        {
            if (finaleShown) finalePending = false;
            bool knocking = finalePending && !answeringKnock && Phase == GamePhase.Shop && !trade.Session.IsOpen
                && !trade.ViewTransitioning && !services.IsOpen && !LectureActive && !GamePause.Suspended && !expedition.Returning
                && !departing && !(fade && fade.Busy);
            if (door) door.KnockingWanted = knocking;
            if (!knocking || Time.unscaledTime < finaleAt) return;
            if (!string.IsNullOrEmpty(knockLine)) Notify(knockLine, knockSeconds + 1);
            finaleAt = Time.unscaledTime + knockLineEvery;
        }

        /// <summary>The door can be answered: the player stands in the quiet shop.</summary>
        bool CanAnswerKnock() => Ready && finalePending && !finaleShown && !answeringKnock && Phase == GamePhase.Shop
            && !expedition.Returning && !trade.Session.IsOpen && !services.IsOpen && !trade.ExitsLocked && !trade.ViewTransitioning
            && !player.control.HasModalOwner && !LectureActive && !(fade && fade.Busy);

        /// <summary>
        /// E on the door after the knock: the door opens a little to the street, the screen goes dark, «Конец демо» (once
        /// per game, saved); the shop is back with the door shut and the game goes on.
        /// </summary>
        System.Collections.IEnumerator AnswerTheKnock()
        {
            answeringKnock = true;
            departing = true;
            player.control.SetBlocked(this, true);
            if (door) door.Answering = true;
            yield return new WaitForSecondsRealtime(.5f);
            if (!string.IsNullOrEmpty(answerLine)) Notify(answerLine, answerSeconds + 1);
            yield return new WaitForSecondsRealtime(Mathf.Max(0, answerSeconds - .5f));
            if (fade) yield return fade.FadeTo(1, .9f);
            finalePending = false;
            finaleShown = true;
            dirty = true;
            if (door) { door.Answering = false; door.Snap(); }
            if (sfx) sfx.Play(titleCue);
            // The next goal's banner waits until the title has gone.
            finaleHoldUntil = Time.unscaledTime + finaleSeconds + 2.5f;
            if (fade)
            {
                string caption = string.IsNullOrEmpty(finaleHook) ? finaleCaption : finaleHook + "\n" + finaleCaption;
                endCardDismissed = false;
                yield return fade.ShowEnding(finaleTitle, caption, finalePrompt, finaleSeconds, () => endCardDismissed || AnyKeyOrClick());
                finaleHoldUntil = Time.unscaledTime + 1.5f;
                yield return fade.FadeTo(0, .8f);
            }
            player.control.SetBlocked(this, false);
            departing = false;
            answeringKnock = false;
        }

        bool endCardDismissed;
        /// <summary>The end card is up (after the knock): it stays until a key or click (tests: <see cref="DismissEndCard"/>).</summary>
        public bool EndCardUp => answeringKnock && finaleShown;
        /// <summary>Tests: as if a key had been pressed on the end card.</summary>
        public void DismissEndCard() => endCardDismissed = true;

        static bool AnyKeyOrClick()
        {
            var keys = UnityEngine.InputSystem.Keyboard.current;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var pad = UnityEngine.InputSystem.Gamepad.current;
            return keys != null && keys.anyKey.wasPressedThisFrame
                || mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame)
                || pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame);
        }

        /// <summary>Cheats: the next closing shift brings the stranger (and the goblin after him), whatever was before.</summary>
        public void ForceStrangerNext()
        {
            strangerForced = true;
            MarkDirty();
        }

        void NoteGoblinCardBought(CardCopy copy)
        {
            if (goblinCardBought) return;
            goblinCardBought = true;
            MarkDirty();
        }

        /// <summary>
        /// Follows the goals chain: records the goblin's first visit after the god, and when the main goal changes in front
        /// of the player arms its announcement (sound, glow, the banner of a revenue goal, «Выручка N взята.»).
        /// </summary>
        void TrackGoals()
        {
            // «Загляни к гоблину»: his table laid at least once after the god (and after the goblin's word about him).
            if (godMet && !godLectureRunning && !goblinAfterGod && cardShop.IsOpen) { goblinAfterGod = true; dirty = true; }
            var goal = CurrentGoal;
            if (goal == shownGoal) { goalsTracked = true; return; }
            var previous = shownGoal;
            shownGoal = goal;
            if (!goalsTracked) { goalsTracked = true; return; }
            if (previous != MainGoal.None)
                for (var taken = previous; taken != goal && taken <= MainGoal.LastRevenue; taken++)
                {
                    string notice = GoalChain.TakenNotice(taken, GoalMarks, trade.Session.GrossRevenue);
                    if (notice != null) goalNoticePending = notice;
                }
            goalFanfarePending = goal != MainGoal.None || goalNoticePending != null;
            if (GoalChain.IsRevenueGoal(goal)) { bannerTarget = GoalChain.RevenueTarget(goal, GoalMarks); ArmGoalBanner(); }
        }

        void NoteHapaySale(Hakaton.Hapay.HapayLot lot, int price) { if (!hapaySold) { hapaySold = true; MarkDirty(); } }
        void NotePitPrize() { if (!pitPrizeTaken) { pitPrizeTaken = true; MarkDirty(); } }

        void NoteTrophyCard(CardCopy card)
        {
            if (trophyCardTaken) return;
            trophyCardTaken = true;
            MarkDirty();
        }

        /// <summary>
        /// The side goal: records the full display (only while it is the goal), the walk away from the hill; a side goal
        /// done goes with <see cref="goalCue"/> (one whose window closed just goes).
        /// </summary>
        void TrackSideGoal()
        {
            if (!GoalGiven || tutorial.Active || InCave) return;
            if (!displayFilled && trade.Session.Slots.Count > 0 && trade.Session.DisplayCount >= trade.Session.Slots.Count)
            { displayFilled = true; dirty = true; }
            var facts = GoalFactsNow();
            int done = 0;
            for (var goal = SideGoal.TrophyCard; goal <= SideGoal.PitPrize; goal++)
                if (GoalChain.Done(goal, facts)) done++;
            // A side goal done goes with the goal's sound (not when a save is loaded).
            if (shownSides >= 0 && done > shownSides && progressCanvas.enabled && sfx) sfx.Play(goalCue);
            shownSides = done;
        }

        /// <summary>The goals are in view: the new main goal's sound and glow, and the notice of a revenue goal just taken.</summary>
        void AnnounceGoal(bool celebrating)
        {
            if (!goalFanfarePending) return;
            // «Выручка N взята.» is the shop's notice: it waits for the shop.
            if (goalNoticePending != null && GoalsOnOuting) return;
            goalFanfarePending = false;
            // The first goal's own celebration has just played the same sound.
            if (!celebrating && sfx) sfx.Play(goalCue);
            if (shownGoal != MainGoal.None) goalHighlightUntil = Time.unscaledTime + goalHighlightSeconds;
            if (goalNoticePending != null) Notify(goalNoticePending, 5);
            goalNoticePending = null;
        }

        void ArmGoalBanner()
        {
            goalBannerPending = true;
            // Lets the goblin's poof settle first (and the end of the demo go).
            goalBannerAt = Mathf.Max(Time.unscaledTime + 1, finaleHoldUntil);
        }

        /// <summary>A revenue goal is the main one now: its name comes up in big letters over the shop, once nothing else holds the screen.</summary>
        void TryShowGoalBanner()
        {
            if (!goalBannerPending) return;
            if (trade.Session.GrossRevenue >= bannerTarget) { goalBannerPending = false; return; }
            if (Time.unscaledTime < goalBannerAt || Phase != GamePhase.Shop || !GoalGiven || GamePause.Suspended || LectureActive
                || services.IsOpen || trade.Session.IsOpen || expedition.Returning || departing || !fade || fade.Busy) return;
            goalBannerPending = false;
            if (sfx) sfx.Play(titleCue);
            int target = (int)Math.Min(int.MaxValue, bannerTarget);
            fade.StartCoroutine(fade.ShowBanner(("Выручка: " + target + " " + Coins(target)).ToUpperInvariant(),
                "Новая цель лавки", goalBannerSeconds, goalBannerScale, goalCaptionScale, goalCaptionColour));
        }
        static string Coins(int n)
        {
            int tens = n % 100, ones = n % 10;
            if (tens >= 11 && tens <= 14) return "монет";
            return ones == 1 ? "монета" : ones >= 2 && ones <= 4 ? "монеты" : "монет";
        }

        bool progressHudLost, celebratedNow, goalsShifted;
        RectTransform[] goalLines;
        Vector2[] goalLineHomes;
        TMP_Text goalsTitleLabel;
        string goalsTitleText;

        /// <summary>The goals are on screen on an outing too (not in the cave prologue, not at the god's).</summary>
        public bool GoalsOnOuting => Phase == GamePhase.Expedition && !InCave && !InGodMountains && expedition.Running;

        /// <summary>On an outing the goals list moves down by <see cref="outingGoalsShift"/>; in the shop it is where it was authored.</summary>
        void PlaceGoalLines(bool outing)
        {
            if (goalLines == null || goalsShifted == outing) return;
            goalsShifted = outing;
            for (int i = 0; i < goalLines.Length; i++)
                if (goalLines[i]) goalLines[i].anchoredPosition = goalLineHomes[i] + (outing ? outingGoalsShift : Vector2.zero);
        }
        void RefreshProgress()
        {
            if (!Ready) return;
            if (!progressCanvas || !objectiveLabel || !resultLabel || !goalsBlock || trade.Session == null)
            {
                if (!progressHudLost)
                {
                    progressHudLost = true;
                    Debug.LogError("GameLoop: Progress HUD was destroyed at runtime (canvas=" + (bool)progressCanvas
                        + ", objective=" + (bool)objectiveLabel + ", goals=" + (bool)goalsBlock + ", result=" + (bool)resultLabel
                        + ", session=" + (trade.Session != null) + "). The revenue HUD is skipped; the game keeps running.", this);
                }
                return;
            }
            // In the shop between shifts, and on an outing; never at the counter with a visitor, in a backroom window, in the
            // cave prologue or at the god's.
            bool outing = GoalsOnOuting;
            progressCanvas.enabled = Phase == GamePhase.Shop && !services.IsOpen && !trade.Session.IsOpen || outing;
            PlaceGoalLines(outing);
            // One main goal at a time (GoalChain). The block goes when there is none (in the tutorial, after the last goal):
            // the block, not the labels, as their shadows mirror activeSelf.
            var goal = CurrentGoal;
            bool goalListed = goal != MainGoal.None;
            // The bag on an outing (not in the prologue, not at the god's), under the goals; it stays after the last goal.
            string bag = outing && bagLabel ? Hakaton.Expeditions.ExpeditionHud.BagLine(expedition.Loot) : "";
            bool shown = goalListed || bag.Length > 0;
            if (goalsBlock.activeSelf != shown) goalsBlock.SetActive(shown);
            string titleNow = goalListed ? Hakaton.Localization.Loc.T("Goals/Title", goalsTitleText) : "";
            if (goalsTitleLabel && goalsTitleLabel.text != titleNow) goalsTitleLabel.text = titleNow;
            if (!goalListed) objectiveLabel.text = "";
            if (goalListed)
            {
                objectiveLabel.text = GoalChain.MainLine(goal, trade.Session.GrossRevenue, GoalMarks);
                if (progressCanvas.enabled) AnnounceGoal(celebratedNow);
                objectiveLabel.color = Time.unscaledTime < goalHighlightUntil ? goalCaptionColour : objectiveColour;
            }
            if (sideGoalLabel)
                sideGoalLabel.text = goalListed && !tutorial.Active ? GoalChain.SideBlock(GoalFactsNow(), trade.Session.DisplayCount,
                    trade.Session.Slots.Count) : "";
            // The side block is centred on its anchor: it goes down half a line for each line past the first, so the block
            // starts under the main line.
            if (sideGoalLabel && goalLineHomes != null && goalLineHomes.Length > 2)
            {
                var place = goalLineHomes[2] + (goalLineHomes[2] - goalLineHomes[1]) * (Mathf.Max(0, SideLineCount() - 1) * .5f)
                    + (outing ? outingGoalsShift : Vector2.zero);
                if (sideGoalLabel.rectTransform.anchoredPosition != place) sideGoalLabel.rectTransform.anchoredPosition = place;
            }
            if (bagLabel)
            {
                bagLabel.text = bag;
                // Right under the last line shown: the main line's place, the side line's, or its own.
                int sideLines = SideLineCount();
                int slot = 1 + (goalListed ? 1 : 0) + (sideLines > 0 ? 1 : 0);
                if (goalLineHomes != null && slot < goalLineHomes.Length)
                {
                    // The side block may run to several lines: the bag goes under its last one.
                    var step = goalLineHomes[2] - goalLineHomes[1];
                    var place = goalLineHomes[Mathf.Min(slot, 3)] + step * Mathf.Max(0, sideLines - 1) + (outing ? outingGoalsShift : Vector2.zero);
                    if (bagLabel.rectTransform.anchoredPosition != place) bagLabel.rectTransform.anchoredPosition = place;
                }
            }
            else if (progressCanvas.enabled) AnnounceGoal(celebratedNow);
            // The shop's notices stay in the shop: an outing has its own.
            resultLabel.text = !outing && Time.unscaledTime < noticeUntil && string.IsNullOrEmpty(trade.Notice) ? LastNotice : string.Empty;
        }
        int SideLineCount() => sideGoalLabel && sideGoalLabel.text.Length > 0 ? sideGoalLabel.text.Split('\n').Length : 0;
        public void Notify(string message, float seconds = 5)
        { LastNotice = message; noticeUntil = Time.unscaledTime + seconds; }
        bool departing;
        /// <summary>The player's E on the shop's door (tests and cheats use it too).</summary>
        public void UseDoor() => TryDepartFromDoor();
        void TryDepartFromDoor()
        {
            if (departing) return;
            // Somebody knocks: the door is the end of the demo, not the map.
            if (finalePending && !finaleShown)
            {
                if (CanAnswerKnock()) StartCoroutine(AnswerTheKnock());
                return;
            }
            if (!CanDepartNow(out var error)) { if (error != null) Notify(error); return; }
            // A goal done in the shop holds the door: leaving would let the chain run on past it.
            string held = GoalHoldsDoor(CurrentGoal);
            if (held != null) { Notify(held, 4); return; }
            // The door opens the map. Before the revenue goal it holds only the ready-made location (the old apiary);
            // the god's «?» grows next to it with the goal, and the endless world once the god has been met.
            if (outingMap)
            {
                outingMap.Open(MapSiteUnlocked, MapPlaceName, place =>
                {
                    if (departing) return;
                    if (place == OutingPlace.God)
                    {
                        if (CanVisitGodNow()) StartCoroutine(VisitGod());
                        return;
                    }
                    if (!CanDepartNow(out var refusal)) { if (refusal != null) Notify(refusal); return; }
                    expedition.NextPlace = place;
                    StartCoroutine(DepartWithTransition());
                });
                if (outingMap.IsOpen) return;
            }
            expedition.NextPlace = !EndlessWorldUnlocked && expedition.readyWorld ? OutingPlace.Ready : OutingPlace.Endless;
            StartCoroutine(DepartWithTransition());
        }

        /// <summary>
        /// The notice when the main goal <paramref name="goal"/> is done inside the shop and so keeps the door shut (the
        /// goblin's card, the goblin's news after the god); null when the door is free.
        /// </summary>
        public static string GoalHoldsDoor(MainGoal goal) =>
            goal == MainGoal.GoblinCard ? "Сначала возьми карту у гоблина: дёрни верёвку в подсобке."
            : goal == MainGoal.GoblinNews ? "Сначала загляни к гоблину: у него новинки."
            : null;

        /// <summary>While the god is the goal the map shows only his «?»: other trips would run the chain on past him.</summary>
        bool MapSiteUnlocked(OutingMap.Site site) => (CurrentGoal != MainGoal.MeetGod || site.place == OutingPlace.God) && MapSiteOpen(site);

        bool MapSiteOpen(OutingMap.Site site) => site.unlock == OutingMapUnlock.GodMeeting
            ? site.place == OutingPlace.God && godVisit && PlaceChoiceUnlocked && !godMet
            : expedition.HasPlace(site.place)
              && (site.unlock == OutingMapUnlock.Always || site.unlock == OutingMapUnlock.RevenueGoal && PlaceChoiceUnlocked
                  || site.unlock == OutingMapUnlock.AfterGod && EndlessWorldUnlocked);

        string MapPlaceName(OutingPlace place) => place == OutingPlace.God && godVisit ? godVisit.mapName : expedition.PlaceName(place);

        /// <summary>The god's trip takes no deck: only the door's own conditions apply (no open shop, window or talk).</summary>
        bool CanVisitGodNow() => Ready && godVisit && !godMet && !godVisit.Active && Phase == GamePhase.Shop && !expedition.Returning
            && !trade.Session.IsOpen && !services.IsOpen && !trade.ExitsLocked && !trade.ViewTransitioning
            && !player.control.HasModalOwner && !workshop.Model.IsAway;

        /// <summary>
        /// The «?»: the usual dark of the door but no title (the player must not learn where he goes), the shop saved as
        /// it stands, then the visit loads the mountains and opens the screen itself.
        /// </summary>
        System.Collections.IEnumerator VisitGod()
        {
            departing = true;
            player.control.SetBlocked(this, true);
            if (sfx) sfx.Play(departCue);
            if (fade) yield return fade.FadeTo(1, departFadeSeconds);
            player.control.SetBlocked(this, false);
            departing = false;
            if (!CanVisitGodNow()) { if (fade) yield return fade.FadeTo(0, .6f); yield break; }
            SaveNow();
            SetPhase(GamePhase.Expedition);
            godVisit.Finished += LeaveGodMountains;
            godVisit.Begin();
        }

        /// <summary>The screen is dark and the player stands in the shop: the god was met (saved) or the trip broke off.</summary>
        void LeaveGodMountains(bool met)
        {
            godVisit.Finished -= LeaveGodMountains;
            SetPhase(GamePhase.Shop);
            if (met)
            {
                godMet = true;
                journeysAtGod = Journeys;
                // Back from the god like from any outing: the goblin's next call brings a new table.
                cardShop.Visits.OutingReturned();
                if (outingMap) outingMap.Forget(outingMap.SiteFor(OutingPlace.God));
                // A trip without loot like any other: goods already in the shop still get at least half a shift.
                string shiftNotice = trade.Session.ReturnWithoutLoot() && trade.Session.LastReturn == ShiftReturn.HalfShift
                    ? trade.Session.LastMessage : null;
                // the goblin is on the counter as the picture comes back: where were you, and empty-handed?
                if (lecture && !(tutorial && tutorial.Active)) godLectureRunning = lecture.Play(godReturnLecture, tutorial ? tutorial.goblin : null);
                if (shiftNotice != null) { if (godLectureRunning) noticeAfterLecture = shiftNotice; else Notify(shiftNotice, 8); }
            }
            dirty = true;
            if (fade) StartCoroutine(fade.FadeTo(0, .6f));
        }

        /// <summary>Cheats: the god's «?» comes back on the map (with the revenue goal) for another trip; the endless world
        /// leaves it until he is met again.</summary>
        public void ForgetGodMeeting()
        {
            godMet = false;
            if (outingMap) outingMap.Forget(outingMap.SiteFor(OutingPlace.Endless));
            MarkDirty();
        }

        /// <summary>Cheats: as if the god had been met (no trip, no talk): his «?» leaves the map, the endless world opens.</summary>
        public void MarkGodMet()
        {
            godMet = true;
            if (journeysAtGod < 0) journeysAtGod = Journeys;
            if (outingMap) outingMap.Forget(outingMap.SiteFor(OutingPlace.God));
            MarkDirty();
        }

        bool CanDepartNow(out string error)
        {
            error = null;
            if (!Ready || Phase != GamePhase.Shop || expedition.Returning || trade.Session.IsOpen || services.IsOpen || trade.ExitsLocked
                || trade.ViewTransitioning || player.control.HasModalOwner) return false;
            error = workshop.Model.CanDepart();
            return error == null;
        }

        /// <summary>Fade out of the shop, switch phases in the dark, fade into the valley under its title.</summary>
        System.Collections.IEnumerator DepartWithTransition()
        {
            departing = true;
            player.control.SetBlocked(this, true);
            if (sfx) sfx.Play(departCue);
            if (fade) yield return fade.FadeTo(1, departFadeSeconds);
            player.control.SetBlocked(this, false);
            bool departed = TryDepart();
            departing = false;
            if (!fade) yield break;
            if (departed)
            {
                if (sfx) sfx.Play(titleCue);
                fade.StartCoroutine(fade.ShowTitle(expedition.NextLocationName, "Колоды собраны · добыча ждёт", 1.4f));
            }
            yield return fade.FadeTo(0, .6f);
        }

        /// <summary>
        /// The outing about to start in the search for the first anthill (goal «Найди Муравейник», until one is found),
        /// counted from 0: the world stands the anthills thicker the longer the search
        /// goes (DungeonProgress.HuntOuting, WorldRules.HuntDungeonChance); -1 outside it.
        /// </summary>
        public int HuntOutingNow
        {
            get
            {
                var goal = CurrentGoal;
                // Only until the first anthill is found: after that they stand as thick as ever (Kayosac, 2026-12-06).
                bool found = expedition && expedition.Firsts != null && expedition.Firsts.anthillLineShown;
                bool hunting = !found && !Hakaton.Expeditions.DungeonProgress.KeepsakeHome && goal == MainGoal.FindAnthill;
                if (!hunting) return -1;
                return journeysAtHunt < 0 ? 0 : Math.Max(0, Journeys - journeysAtHunt);
            }
        }

        void NoteHuntOuting()
        {
            int outing = HuntOutingNow;
            if (outing >= 0 && journeysAtHunt < 0) { journeysAtHunt = Journeys; dirty = true; }
            Hakaton.Expeditions.DungeonProgress.HuntOuting = outing;
        }

        public bool TryDepart()
        {
            if (!CanDepartNow(out var error)) { if (error != null) Notify(error); return false; }
            NoteHuntOuting();
            // Capture the safe state before cards are shuffled or the world is changed.
            SaveNow();
            restoring = true;
            activeOuting = trade.BeginExternalExpedition();
            if (activeOuting <= 0) { restoring = false; return false; }
            SetPhase(GamePhase.Expedition);
            error = workshop.TryDepart();
            if (error != null)
            {
                // Nobody left: no trip, so no empty-return half shift either.
                trade.CancelExternalExpedition(activeOuting);
                activeOuting = 0; SetPhase(GamePhase.Shop); Notify(error);
            }
            restoring = false;
            return error == null;
        }
        void CompleteOuting(IReadOnlyList<LootSave> loot, bool defeated)
        {
            if (Phase != GamePhase.Expedition || activeOuting <= 0) return;
            var delivery = loot.Where(x => x.count > 0).Select(x => new StockDelivery(x.id, x.count)).ToArray();
            restoring = true;
            if (!trade.CompleteExternalExpedition(activeOuting, delivery))
            {
                restoring = false;
                Debug.LogError("Outing delivery contains unknown stock. Check saved loot IDs and shop catalogue.", this);
                return;
            }
            activeOuting = 0;
            SetPhase(GamePhase.Shop);
            restoring = false;
            cardShop.Visits.OutingReturned();
            // The first outing into the endless world is back: from now on a shift's end may bring the stranger.
            if (expedition.NextPlace == OutingPlace.Endless) endlessVisited = true;
            SyncPoolStage();
            int kept = delivery.Sum(x => x.count);
            // The previous owner's apron from the anthill's prize chest has come home: noted for good, and the goblin's word.
            bool keepsakeNow = !Hakaton.Expeditions.DungeonProgress.KeepsakeHome && loot.Any(x => x.count > 0 && x.id == KeepsakeId);
            if (keepsakeNow) Hakaton.Expeditions.DungeonProgress.NoteKeepsakeHome();
            // «Принеси добычу»: an outing has come home with at least one find.
            if (kept > 0) lootBroughtHome = true;
            // Nothing brought back but goods in the shop: the session has given at least half a shift.
            bool halfShift = trade.Session.LastReturn == ShiftReturn.HalfShift;
            // After a defeat the world's own line says what came home (DefeatLoot.Notice): «Поражение. Домой пришло …»;
            // a clock raised to half a shift adds the shop's line under it.
            string notice = defeated ? (string.IsNullOrEmpty(expedition.LastOutingNotice) ? "Поражение." : expedition.LastOutingNotice)
                    + (halfShift ? "\n" + TradingSession.HalfShiftNote : "")
                : kept > 0 ? "Доставлено предметов: " + kept + ". Смена восстановлена.\nВыложите добычу на витрину и откройте лавку."
                // Without loot the shop's own message: «полсмены ваши» only when the clock was raised, else the clock is as it was.
                : trade.Session.LastMessage;
            // The first drowning: the goblin waits in the shop (the screen is still dark) with a word about deep water;
            // the notice comes once he is gone.
            if (defeated && expedition.LastOutingDrowned && !drownLectureGiven && !tutorial.Active && lecture && lecture.Play(drownLecture))
            { noticeAfterLecture = notice; Notify(string.Empty, 0); }
            else if (keepsakeNow && !tutorial.Active && lecture && keepsakeLecture != null && keepsakeLecture.Length > 0
                && (keepsakeLectureRunning = lecture.Play(keepsakeLecture, tutorial.goblin)))
            { noticeAfterLecture = notice; Notify(string.Empty, 0); ShowKeepsake(); }
            // The first loot brought home: what to do with it is a lesson card, once per game.
            else if (!(kept > 0 && !defeated && Tips.ShowOnce("loot-home", notice))) Notify(notice, 8);
            dirty = true;
        }

        /// <summary>While the goblin talks about the apron, it comes up out of the player into his hands, then back into the bag.</summary>
        void ShowKeepsake()
        {
            var item = trade && trade.lootCatalog ? trade.lootCatalog.Find(KeepsakeId) : null;
            if (!item || !item.icon) return;
            if (!keepsakeShow) keepsakeShow = gameObject.AddComponent<KeepsakeShow>();
            var holder = tutorial.goblin && tutorial.goblin.face ? tutorial.goblin.face.transform : null;
            keepsakeShow.Play(item.icon, item.iconHeight, holder, lecture.view ? lecture.view.viewCamera : null, () => lecture.Line >= 0, () => keepsakeLectureRunning && lecture.Active);
        }

        /// <summary>The apron is up on the screen (flying or in the goblin's hands): tests.</summary>
        public bool KeepsakeShowing => keepsakeShow && keepsakeShow.Showing;

        void OnLectureFinished()
        {
            // The goblin's word after the stranger: the end of the demo comes next.
            if (strangerLectureRunning)
            {
                strangerLectureRunning = false;
                // After the first visit the хаPAY account opens (UnlockCheck); after the second, the knock and the end.
                if (goblinAfterReturn) Knock();
                dirty = true;
                return;
            }
            // The goblin's word about the previous owner's apron.
            if (keepsakeLectureRunning)
            {
                keepsakeLectureRunning = false; dirty = true;
                if (!string.IsNullOrEmpty(noticeAfterLecture)) Notify(noticeAfterLecture, 8);
                noticeAfterLecture = null;
                return;
            }
            // The goblin's word after the god: the special items open now (UnlockCheck), not the drowning lecture.
            if (godLectureRunning)
            {
                godLectureRunning = false; dirty = true;
                if (!string.IsNullOrEmpty(noticeAfterLecture)) Notify(noticeAfterLecture, 8);
                noticeAfterLecture = null;
                return;
            }
            drownLectureGiven = true;
            dirty = true;
            if (!string.IsNullOrEmpty(noticeAfterLecture)) Notify(noticeAfterLecture, 8);
            noticeAfterLecture = null;
        }

        /// <summary>Cheats: the next drowning brings the goblin's word again.</summary>
        public void ForgetDrownLecture()
        {
            drownLectureGiven = false;
            MarkDirty();
        }

        /// <summary>The brazier's and the PC's first-open guides come again at their next opening.</summary>
        public void ForgetGuides()
        {
            if (guides) guides.Progress.Forget();
        }
        /// <summary>The prologue runs in the expedition phase: nothing is saved there, quitting starts the cave again.</summary>
        void EnterCave()
        {
            SetPhase(GamePhase.Expedition);
            cave.Finished += LeaveCave;
            cave.Begin();
        }

        /// <summary>The screen is dark after the goblin's last line: the shop, the goblin on the counter, light.</summary>
        void LeaveCave()
        {
            cave.Finished -= LeaveCave;
            SetPhase(GamePhase.Shop);
            tutorial.Begin();
            // Out of the dark straight at the partner on the counter.
            if (tutorial.goblin && player.view)
                player.view.ResetPose(Quaternion.LookRotation(tutorial.goblin.transform.position - player.view.pitchPivot.position));
            dirty = true;
            if (fade) StartCoroutine(fade.FadeTo(0, .6f));
        }

        /// <summary>
        /// Cheats: erases the save and its backup (a copy stays next to it as «.before-restart-&lt;time&gt;») and loads the scene again as a new
        /// game — from the cave, or from where the tutorial ends: shop closed, goblin gone, backroom open.
        /// </summary>
        public void StartOver(NewGameStart from)
        {
            startingOver = true;
            GameSaveStore.Discard(SavePath);
            pendingStart = from;
            SceneManager.LoadScene(gameObject.scene.path);
        }

        /// <summary>
        /// Back to the main menu: the shop is saved as it stands; an outing or the cave is dropped (the save on disk is
        /// the shop before it). The scene loads again and opens on the menu over the new starting point.
        /// </summary>
        public void ReturnToMainMenu()
        {
            SaveNow();
            startingOver = true;
            SceneManager.LoadScene(gameObject.scene.path);
        }

        /// <summary>Closes the game under the same rule as <see cref="ReturnToMainMenu"/>.</summary>
        public void QuitGame()
        {
            SaveNow();
            startingOver = true;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>Skips whatever part of the tutorial is running (cheats, tests).</summary>
        public void SkipTutorial()
        {
            if (cave && cave.Active) cave.Skip();
            tutorial.Skip();
        }

        /// <summary>Debug credit to the shared balance, without recording a sale or advancing the revenue goal.</summary>
        public bool AddThousandCoins()
        {
            if (!Ready || wallet.Wallet.Balance > int.MaxValue - 1000) return false;
            wallet.Wallet.Credit(1000);
            MarkDirty();
            if (workshop.EmbeddedOpen) workshop.RefreshWorkshop();
            SaveNow(); // Away from the shop, the dirty state is saved on return.
            return true;
        }

        /// <summary>
        /// Cheats: completes the current main goal. A revenue goal (404, 808, 1616, 3232) gets its revenue without coins or
        /// sales; the god counts as met (as <see cref="MarkGodMet"/>); the others are marked done (the end of the demo as shown,
        /// without its title). The normal goal celebration and unlocks still apply.
        /// </summary>
        public bool CompleteActiveGoal()
        {
            if (!CanCompleteActiveGoal) return false;
            var goal = CurrentGoal;
            switch (goal)
            {
                case MainGoal.GoblinCard: goblinCardBought = true; break;
                case MainGoal.BringLoot: lootBroughtHome = true; break;
                case MainGoal.MeetGod: MarkGodMet(); break;
                case MainGoal.GoblinNews: goblinAfterGod = true; break;
                case MainGoal.FindAnthill: if (expedition.Firsts != null) expedition.Firsts.anthillLineShown = true; break;
                case MainGoal.AnthillDepth: Hakaton.Expeditions.DungeonProgress.NoteKeepsakeHome(); break;
                case MainGoal.WorkShift: strangerReturned = true; Knock(); break;
                case MainGoal.AnswerDoor: finalePending = false; finaleShown = true; break;
                default:
                    if (!trade.Session.CompleteRevenueGoal(GoalChain.RevenueTarget(goal, GoalMarks))) return false;
                    break;
            }
            dirty = true;
            RefreshProgress();
            SaveNow(); // During an outing, Changed keeps the progress dirty until the return to the shop.
            return true;
        }

        void SetPhase(GamePhase phase)
        {
            Phase = phase;
            bool atShop = phase == GamePhase.Shop;
            shopGeometry.SetActive(atShop);
            expeditionGeometry.SetActive(!atShop);
            trade.enabled = atShop;
            shopHud.enabled = atShop;
            services.enabled = atShop;
            player.walkSpeed = atShop ? shopWalkSpeed : worldWalkSpeed;
            player.sprintSpeed = atShop ? shopSprintSpeed : worldSprintSpeed;
            player.jumpHeight = atShop ? shopJumpHeight : worldJumpHeight;
            if (atShop) { expedition.hand.Hide(); workshop.CloseEmbedded(); trade.RefreshPresentation(); }
            else trade.World.HeldItem.SetActive(false);
        }
        public GameSave Capture() => new GameSave {
            coins = wallet.Wallet.Balance, goalCelebrated = goalCelebrated, drownLectureGiven = drownLectureGiven,
            outingFirsts = expedition.SaveFirsts(),
            shiftClockLineGiven = shiftClockLineGiven,
            tipsShown = Tips ? Tips.Save() : null,
            codexSeen = CodexSeen.Save(),
            cards = workshop.Model.Save(), shop = trade.Session.Save(), goblin = cardShop.Visits.Save(), tutorial = tutorial.Save(),
            player = new PlayerSave { staminaLevel = player.stamina ? player.stamina.Upgrade.Level : 0,
                heartsLevel = expedition.vitals ? expedition.vitals.Upgrade.Level : 0,
                kickLevel = KickUpgrade != null ? KickUpgrade.Level : 0, kickDamageLevel = KickDamage.Level },
            map = outingMap ? outingMap.Save() : null, godMet = godMet, queenSlain = queenSlain,
            anthillPrizeOpened = Hakaton.Expeditions.DungeonProgress.AnthillPrizeOpened,
            keepsakeHome = Hakaton.Expeditions.DungeonProgress.KeepsakeHome,
            endlessVisited = endlessVisited, strangerVisited = strangerVisited, strangerChances = strangerChances,
            strangerReturned = strangerReturned, journeysAtGod = journeysAtGod, journeysAtStranger = journeysAtStranger,
            journeysAtHunt = journeysAtHunt,
            specialItems = specialItems ? specialItems.Inventory.Save() : null,
            guides = guides ? guides.Progress.Save() : null,
            hapay = hapay ? hapay.Market.Save() : null,
            popups = Popups ? Popups.Save() : null,
            nailFear = NailFear ? NailFear.Save() : null,
            goals = new GoalsSave { version = GoalsSave.Current, goblinCardBought = goblinCardBought, lootBroughtHome = lootBroughtHome,
                goblinAfterGod = goblinAfterGod, finaleShown = finaleShown, trophyCardTaken = trophyCardTaken,
                displayFilled = displayFilled, wentFar = wentFar, hapaySold = hapaySold, pitPrizeTaken = pitPrizeTaken }
        };
        /// <summary>Items taken out of the game. Old saves still hold them in stock: they quietly drop out on load.</summary>
        static readonly string[] RetiredItems = { "common_find", "special_find", "blue_mushroom", "fire_seed", "ice_amber", "wind_feather" };
        static void DropRetiredItems(GameSave save)
        {
            if (save?.shop?.items == null) return;
            save.shop.items.RemoveAll(entry => entry != null && Array.IndexOf(RetiredItems, entry.definitionId) >= 0);
        }

        public bool ValidateSave(GameSave save)
        {
            DropRetiredItems(save);
            return save != null && save.version == 1 && save.coins >= 0
                && save.cards != null && save.shop != null && save.cards.coins == save.coins
                && workshop.Model.CanRestoreProgress(save.cards) && trade.Session.CanRestore(save.shop)
                && (save.player == null || save.player.staminaLevel >= 0);
        }
        public bool Restore(GameSave save)
        {
            if (Phase != GamePhase.Shop || trade.Session.IsOpen || trade.Session.ExpeditionId != 0
                || workshop.Busy || workshop.Model.IsAway || expedition.Returning || !ValidateSave(save)) return false;
            bool wasRestoring = restoring; restoring = true;
            if (!trade.Session.TryRestore(save.shop) || !workshop.Model.TryRestoreProgress(save.cards))
            { restoring = wasRestoring; return false; }
            wallet.Wallet.TryRestoreBalance(save.coins);
            if (save.goblin != null)
            {
                // Saves from before balance stage 4: the shop (restored above) tells whether the friendly trade is over.
                cardShop.UpgradeSave(save.goblin, GoalReached);
                cardShop.Visits.TryRestore(save.goblin, id => workshop.Model.Spec(id) != null);
            }
            if (save.tutorial != null) tutorial.TryRestore(save.tutorial);
            // Resizes the stamina to the bought steps and fills it (older saves: none bought).
            if (player.stamina) player.stamina.Upgrade.Restore(save.StaminaLevel);
            if (expedition.vitals) expedition.vitals.Upgrade.Restore(save.HeartsLevel);
            KickUpgrade?.Restore(save.KickLevel);
            KickDamage.Restore(save.KickDamageLevel);
            godMet = save.godMet;
            queenSlain = save.queenSlain;
            Hakaton.Expeditions.DungeonProgress.Restore(save.anthillPrizeOpened, save.keepsakeHome);
            endlessVisited = save.endlessVisited;
            SyncPoolStage();
            strangerVisited = save.strangerVisited;
            strangerChances = Math.Max(0, save.strangerChances);
            // Saves from before the second visit: the end shown means he has been back; the outings are counted from now.
            strangerReturned = save.strangerReturned || save.strangerVisited && save.goals != null && save.goals.finaleShown;
            int journeysNow = save.cards != null ? save.cards.journeys : Journeys;
            journeysAtGod = !godMet ? -1 : save.journeysAtGod >= 0 ? save.journeysAtGod : journeysNow;
            // A save without the record (older, or the stranger came before it was kept): counted as one outing since him.
            journeysAtStranger = !strangerVisited ? -1 : save.journeysAtStranger >= 0 ? save.journeysAtStranger : journeysNow - 1;
            journeysAtHunt = save.journeysAtHunt;
            if (outingMap)
            {
                outingMap.Restore(save.map);
                if (godMet) outingMap.Forget(outingMap.SiteFor(OutingPlace.God));
                // Saves from before the rule: the endless world goes until the god has been met.
                else outingMap.Forget(outingMap.SiteFor(OutingPlace.Endless));
            }
            if (specialItems) specialItems.Restore(save.specialItems);
            // A record from before the PC's parts keeps what was seen (balance stage 10).
            if (guides) guides.Progress.Restore(save.guides, Hakaton.Computer.PcGuide.UpgradeOlderRecord);
            if (hapay) hapay.Market.Restore(save.hapay);
            if (Popups) Popups.Restore(save.popups);
            if (NailFear) NailFear.Restore(save.nailFear);
            goalCelebrated = save.goalCelebrated;
            RestoreGoals(save);
            drownLectureGiven = save.drownLectureGiven;
            shiftClockLineGiven = save.shiftClockLineGiven;
            if (Tips) Tips.Restore(save.tipsShown);
            RestoreCodex(save);
            // Saves from before the forgiven first drowning: a player who has heard the goblin about water has drowned already.
            expedition.RestoreFirsts(save.outingFirsts ?? new Hakaton.Expeditions.OutingFirstsSave { drownForgiven = save.drownLectureGiven });
            trade.RefreshPresentation(); workshop.RefreshWorkshop();
            restoring = wasRestoring; dirty = false;
            RefreshProgress(); // The goals list follows the restored revenue at once.
            return true;
        }
        /// <summary>
        /// «Справочник»'s record. Older saves (none kept) open what they still show the player had: the shop's goods
        /// and the previous owner's apron once it is home.
        /// </summary>
        void RestoreCodex(GameSave save)
        {
            CodexSeen.Restore(save.codexSeen);
            if (save.shop?.items != null) CodexSeen.MarkAll(save.shop.items.Select(i => i.definitionId));
            if (save.keepsakeHome && Codex.Keepsake) CodexSeen.Mark(Codex.Keepsake.id);
        }

        /// <summary>
        /// The goals chain's facts from the save. A save from before the chain (no record) gets them from what it holds
        /// (GoalChain.FromOlderSave): its revenue and the god, the goblin's table, an outing back with goods in the shop, the
        /// items the goblin opens after the god.
        /// </summary>
        void RestoreGoals(GameSave save)
        {
            bool goblinSold = save.goblin?.offer?.sold != null && save.goblin.offer.sold.Contains(true);
            bool outingWithGoods = save.cards != null && save.cards.journeys > 0
                && trade.Session.Inventory.Count + trade.Session.DisplayCount > 0;
            bool afterGodItems = false;
            if (specialItems && specialItems.catalog)
                foreach (var item in specialItems.catalog.Items)
                    if (item && item.unlock >= SpecialItemUnlock.AfterGod
                        && (specialItems.Inventory.WasIntroduced(item.id) || specialItems.Inventory.Owns(item.id))) afterGodItems = true;
            var goals = GoalChain.FromOlderSave(save.goals, trade.Session.GrossRevenue, save.godMet, goblinSold, outingWithGoods, afterGodItems);
            goblinCardBought = goals.goblinCardBought;
            lootBroughtHome = goals.lootBroughtHome;
            goblinAfterGod = goals.goblinAfterGod;
            finaleShown = goals.finaleShown;
            trophyCardTaken = goals.trophyCardTaken;
            displayFilled = goals.displayFilled;
            wentFar = goals.wentFar;
            hapaySold = goals.hapaySold;
            pitPrizeTaken = goals.pitPrizeTaken;
        }

        public bool SaveNow()
        {
            if (!Ready || !persistProgress || restoring || preserveInvalidSave || startingOver || Phase != GamePhase.Shop || expedition.Returning) return false;
            var snapshot = Capture();
            if (!ValidateSave(snapshot)) { Notify("Сохранение отложено: состояние игры не прошло проверку."); return false; }
            bool success = GameSaveStore.Save(SavePath, snapshot, out var error);
            if (!success) Notify(error, 8);
            else dirty = false;
            nextTimedSave = Time.unscaledTime + 15;
            return success;
        }
    }
}
