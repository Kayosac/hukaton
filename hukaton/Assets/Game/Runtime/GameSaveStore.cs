using System;
using System.IO;
using Hakaton.Decks;
using Hakaton.Trading;
using UnityEngine;

namespace Hakaton.Game
{
    [Serializable]
    public sealed class GameSave
    {
        public int version = 1;
        public int coins;
        public bool goalCelebrated;
        /// <summary>The goblin's word after the first drowning was heard to the end. False in older saves: it comes once more.</summary>
        public bool drownLectureGiven;
        /// <summary>Once-per-game moments of the outings (the forgiven first drowning…). Null in older saves.</summary>
        public Hakaton.Expeditions.OutingFirstsSave outingFirsts;
        /// <summary>The line about the shift clock was shown at the first shift after the tutorial. False in older saves: it
        /// comes once.</summary>
        public bool shiftClockLineGiven;
        /// <summary>The one-time lesson cards already given (their ids). Null in older saves: none yet.</summary>
        public string[] tipsShown;
        /// <summary>Items the player has had in hand (the PC's «Справочник» shows them open). Null in older saves: worked
        /// out from what the save still holds.</summary>
        public string[] codexSeen;
        public WorkshopSave cards;
        public TradingSave shop;
        /// <summary>The goblin card dealer: his current ten, its reveal, purchases and when he may come again. Null in old saves.</summary>
        public GoblinSave goblin;
        /// <summary>The shop tutorial's progress. Null in saves made before it: the tutorial counts as done.</summary>
        public Hakaton.Tutorial.TutorialSave tutorial;
        /// <summary>The player's own improvements («Выносливость»). Missing in older saves: nothing bought yet.</summary>
        public PlayerSave player;
        /// <summary>The outing map: opened points, where they were drawn, which are still new. Null in old saves.</summary>
        public OutingMapSave map;
        /// <summary>The god in the mountains has been met (his «?» is gone from the map). False in older saves.</summary>
        public bool godMet;
        /// <summary>An outing into the endless world has come back (the stranger may come after it). False in older saves.</summary>
        public bool endlessVisited;
        /// <summary>The stranger at the end of a shift has come (once per save). False in older saves.</summary>
        public bool strangerVisited;
        /// <summary>The stranger has come back (his second visit, the end of the demo). False in older saves (worked out from
        /// the end shown).</summary>
        public bool strangerReturned;
        /// <summary>Outings made (the workshop's journeys) when the god was met, and at the stranger's first visit: the slow
        /// player's way to the stranger and to the end. -1: not yet, or an older save (counted from its load).</summary>
        public int journeysAtGod = -1, journeysAtStranger = -1;
        /// <summary>Outings made when the story first sent the player off to find an anthill (the search thickens the
        /// anthills outing by outing until the apron is home). -1: not yet, or an older save (counted from its next outing).</summary>
        public int journeysAtHunt = -1;
        /// <summary>An anthill's Queen has been slain (the ant compass is on the goblin's table). False in older saves.</summary>
        public bool queenSlain;
        /// <summary>An anthill's prize chest has been opened (from now on an anthill may be the large one, with the Queen).
        /// False in older saves: the next anthills are small until a prize chest is opened.</summary>
        public bool anthillPrizeOpened;
        /// <summary>The previous owner's apron from an anthill's prize chest has come home (DungeonProgress.KeepsakeHome).</summary>
        public bool keepsakeHome;
        /// <summary>Shifts that ended by themselves after the first endless outing while the stranger had not come (his
        /// bad-luck guard counts them). 0 in older saves.</summary>
        public int strangerChances;
        /// <summary>Special items: bought ones, the dealer's introductions, the phone's battery steps. Null in old saves.</summary>
        public Hakaton.SpecialItems.SpecialItemsSave specialItems;
        /// <summary>The first-open guides of the brazier and the PC: shown ones, where a half-shown one stopped. Null in old saves.</summary>
        public Hakaton.Guide.GuideSave guides;
        /// <summary>хаPAY: the lots on the site and their clocks, the first lot, the sales. Null in old saves.</summary>
        public Hakaton.Hapay.HapaySave hapay;
        /// <summary>«Закрой окно» on the PC: openings and play time since the last attack, the record, an attack walked
        /// out of. Missing in old saves: nothing counted, so the first attack waits the whole cooldown.</summary>
        public Hakaton.Computer.PcPopupSave popups;
        /// <summary>The frightened Гвоздик on the PC: which of his two scenes were shown, and at which outing the last.
        /// Missing in old saves: none shown yet.</summary>
        public Hakaton.Computer.PcNailFearSave nailFear;
        /// <summary>The goals chain (balance stage 6): the goblin's first card, the first loot home, the goblin after the god,
        /// the end of the demo, the side goals. Missing in older saves: worked out from the rest (GoalChain.FromOlderSave).</summary>
        public GoalsSave goals;

        /// <summary>«Выносливость» steps bought on the PC (0 when the save predates them).</summary>
        public int StaminaLevel => player != null ? player.staminaLevel : 0;
        /// <summary>«Сердца» steps bought on the PC (0 when the save predates them).</summary>
        public int HeartsLevel => player != null ? player.heartsLevel : 0;
        /// <summary>«Перезарядка пинка» steps bought on the PC (0 when the save predates them).</summary>
        public int KickLevel => player != null ? player.kickLevel : 0;
        /// <summary>«Урон пинка» steps bought on the PC (0 when the save predates them).</summary>
        public int KickDamageLevel => player != null ? player.kickDamageLevel : 0;
    }

    [Serializable]
    public sealed class PlayerSave
    {
        /// <summary>«Выносливость» steps bought on the PC: each adds a second of sprint (one pip).</summary>
        public int staminaLevel;
        /// <summary>«Сердца» steps bought on the PC: each adds one whole heart to every outing.</summary>
        public int heartsLevel;
        /// <summary>«Перезарядка пинка» steps bought on the PC: each shortens the kick's cooldown.</summary>
        public int kickLevel;
        /// <summary>«Урон пинка» steps bought on the PC: ×2, ×3, ×4 the kick's damage.</summary>
        public int kickDamageLevel;
    }

    /// <summary>One safe-shop snapshot for the entire economy; physical outings are not resumed halfway.</summary>
    public static class GameSaveStore
    {
        public static bool Save(string path, GameSave save, out string error)
        {
            error = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var temporary = path + ".tmp";
                File.WriteAllText(temporary, JsonUtility.ToJson(save, true));
                if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
                else File.Move(temporary, path);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            { error = "Не удалось сохранить игру: " + e.Message; return false; }
        }

        public static bool Load(string path, Func<GameSave, bool> validate, out GameSave save, out string warning)
        {
            save = null; warning = null;
            if (!File.Exists(path) && !File.Exists(path + ".bak")) return false;
            if (TryRead(path, validate, out save)) return true;
            if (TryRead(path + ".bak", validate, out save))
            { warning = "Загружена резервная копия прогресса."; return true; }
            warning = "Сохранение повреждено. Начат новый сеанс; исходные файлы сохранены.";
            return false;
        }

        static bool TryRead(string path, Func<GameSave, bool> validate, out GameSave save)
        {
            save = null;
            try
            {
                if (!File.Exists(path)) return false;
                var candidate = JsonUtility.FromJson<GameSave>(File.ReadAllText(path));
                if (!validate(candidate)) return false;
                save = candidate; return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            { return false; }
        }

        /// <summary>
        /// A new game from nothing: the save, its backup and any half-written file leave, so nothing loads back.
        /// The latest of them is kept aside as «.before-restart-&lt;time&gt;». Returns that copy's path (null if none).
        /// </summary>
        public static string Discard(string path)
        {
            string latest = File.Exists(path) ? path : File.Exists(path + ".bak") ? path + ".bak" : null;
            string kept = null;
            if (latest != null)
            {
                kept = path + ".before-restart-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(latest, kept, true);
            }
            foreach (string file in new[] { path, path + ".bak", path + ".tmp" })
                if (File.Exists(file)) File.Delete(file);
            return kept;
        }

        public static bool PreserveInvalidFiles(string path, out string error)
        {
            error = null;
            try
            {
                string suffix = ".invalid-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
                foreach (string source in new[] { path, path + ".bak" })
                    if (File.Exists(source)) File.Move(source, source + suffix);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            { error = "Не удалось сохранить копию повреждённого файла. Автосохранение этого сеанса отключено: " + e.Message; return false; }
        }
    }
}
