using UnityEngine;

namespace Hakaton.Expeditions
{
    /// <summary>Once-per-game moments of the outings (the forgiven first drowning…), saved by the game loop.</summary>
    public sealed partial class ExpeditionWorld
    {
        /// <summary>What has already happened once in this game (live state; the game loop saves and restores a copy).</summary>
        public OutingFirstsSave Firsts { get; private set; } = new OutingFirstsSave();

        /// <summary>The last outing was the first drowning of the game: nothing was lost.</summary>
        public bool LastOutingForgiven { get; private set; }

        /// <summary>A copy of <see cref="Firsts"/> for the save file.</summary>
        public OutingFirstsSave SaveFirsts() => JsonUtility.FromJson<OutingFirstsSave>(JsonUtility.ToJson(Firsts));

        /// <summary>Takes the saved state (a copy); null — a save from before it: nothing has happened yet.</summary>
        public void RestoreFirsts(OutingFirstsSave save)
        {
            Firsts = save != null ? JsonUtility.FromJson<OutingFirstsSave>(JsonUtility.ToJson(save)) : new OutingFirstsSave();
            pendingLine = null;
        }

        /// <summary>Shown the first time the player comes up to an anthill's mouth (once per game).</summary>
        public const string AnthillLine = "Муравейник. Внутри темно и бьют больно. „Пора домой“ работает и там.";
        /// <summary>Shown at the first hit taken on an outing, not in the cave prologue (once per game).</summary>
        public const string FirstHurtLine = "Упадёшь — половина добычи останется в лесу.";
        /// <summary>Shown the first time the player goes past the calm start into the endless world's ring 1 (once per game).</summary>
        public const string WilderRingLine = "Дальше звери злее, а добыча богаче.";
        /// <summary>Shown after the first mimic bite of the game (once per game).</summary>
        public const string MimicLine = "Сундук с зубами. Заморозь или брось карту в закрытый.";
        /// <summary>Shown when the first chest of the game opened on an outing has poured out (not a mimic; once per game).</summary>
        public const string ChestCoinsLine = "Монеты из сундука идут в кошелёк, не в выручку.";
        /// <summary>How long a once-per-game line stays, seconds: no passing notice replaces it meanwhile.</summary>
        public const float FirstLineSeconds = 5;
        /// <summary>A later line that came while another once-per-game line held the screen waits for it this long at most.</summary>
        const float PendingLineSeconds = 10;

        string pendingLine;
        float pendingSince;

        /// <summary>
        /// The game's lesson cards (the game loop sets it): asks for the one-time lesson <c>id</c> with its text; true when a
        /// card took it, false when that lesson was given before or there are no cards (then the line comes the old way, as
        /// a held notice).
        /// </summary>
        public System.Func<string, string, bool> LessonCards;

        /// <summary>Asks the lesson cards for a one-time lesson; false without cards or when it was given before.</summary>
        public bool AskLesson(string id, string text) => LessonCards != null && LessonCards(id, text);

        /// <summary>The lesson id of a once-per-game line.</summary>
        public static string LessonId(string line) =>
            line == FirstHurtLine ? "first-hurt" : line == AnthillLine ? "first-anthill" : line == WilderRingLine ? "first-wilder"
            : line == MimicLine ? "first-mimic" : line == ChestCoinsLine ? "first-chest" : line;

        /// <summary>
        /// «Пора домой» has come into the hand: the first time in the game it is a lesson card. True when a card took it
        /// (otherwise the thrower says it as a notice, as every later time).
        /// </summary>
        public bool NoteReturnCardReady(string line) => AskLesson("return-card", line);

        /// <summary>
        /// A mimic has bitten the player (<c>ChestMimic</c> tells): the first time in the game the line about mimics comes.
        /// When the bite was also the game's first hit, its line goes first and this one follows it. True when it was
        /// shown or queued now.
        /// </summary>
        public bool NoteMimicBite()
        {
            if (Firsts.mimicLineShown || pendingLine == MimicLine || !Running || InPrologue) return false;
            ShowFirstLine(MimicLine);
            return true;
        }

        /// <summary>
        /// A chest has been opened and has poured out (<c>TreasureChest</c> tells, never for a mimic's): the first time in the
        /// game the line about its coins comes. One coming while another once-per-game line holds the screen waits for it.
        /// True when it was shown or queued now.
        /// </summary>
        public bool NoteChestOpened()
        {
            if (Firsts.chestLineShown || pendingLine == ChestCoinsLine || !Running || InPrologue) return false;
            ShowFirstLine(ChestCoinsLine);
            return true;
        }

        // Every frame of an outing: the first steps past the calm start, and a line waiting for another to go.
        void TickFirsts()
        {
            if (InPrologue) return;
            if (pendingLine != null && Time.time >= noticeHeldUntil)
            {
                string text = pendingLine;
                pendingLine = null;
                if (Time.time - pendingSince <= PendingLineSeconds) ShowFirstLine(text);
            }
            if (!Firsts.wilderRingLineShown && pendingLine != WilderRingLine && activeWorld is IOutingCentre centre)
            {
                float from = centre.WilderFrom;
                if (from > 0 && DistanceFromCentre >= from) ShowFirstLine(WilderRingLine);
            }
        }

        // Shows a once-per-game line and marks it shown; one coming while another holds the screen waits for it.
        void ShowFirstLine(string text)
        {
            // With lesson cards the line is a card: it never waits for another line, the cards queue themselves.
            if (LessonCards != null && AskLesson(LessonId(text), text)) { MarkFirstLine(text); return; }
            if (Time.time < noticeHeldUntil && Notice != text)
            {
                if (pendingLine == null) { pendingLine = text; pendingSince = Time.time; }
                return;
            }
            MarkFirstLine(text);
            AnnounceHeld(text, FirstLineSeconds);
        }

        void MarkFirstLine(string text)
        {
            if (text == WilderRingLine) Firsts.wilderRingLineShown = true;
            else if (text == MimicLine) Firsts.mimicLineShown = true;
            else if (text == ChestCoinsLine) Firsts.chestLineShown = true;
        }

        /// <summary>
        /// The player has come up to an anthill's mouth (<c>DungeonEntrance</c> asks): the first time in the game the line
        /// about the anthill comes, as the outing's other notices do. True when it was shown now.
        /// </summary>
        public bool NoteAnthillApproached()
        {
            if (Firsts.anthillLineShown || !Running || InPrologue) return false;
            Firsts.anthillLineShown = true;
            if (!AskLesson(LessonId(AnthillLine), AnthillLine)) AnnounceHeld(AnthillLine, FirstLineSeconds);
            return true;
        }

        // The first hit of the game on an outing (not in the prologue, not the one that ends it): what a defeat costs.
        void NoteHurt(int change)
        {
            if (change >= 0 || Firsts.firstHurtLineShown || !Running || InPrologue || !vitals || vitals.HalfHearts <= 0) return;
            Firsts.firstHurtLineShown = true;
            if (!AskLesson(LessonId(FirstHurtLine), FirstHurtLine)) AnnounceHeld(FirstHurtLine, FirstLineSeconds);
        }

        /// <summary>
        /// Called as a defeat is counted: true for the game's first drowning (outside the prologue, which never gets here),
        /// which keeps all the loot; marks the forgiveness as used.
        /// </summary>
        bool ForgiveDrowning(bool drowned)
        {
            if (!drowned || Firsts.drownForgiven) return false;
            Firsts.drownForgiven = true;
            return true;
        }
    }
}
