using System;
using Hakaton.Localization;

namespace Hakaton.Game
{
    /// <summary>The shop's main goals, in the order they come (balance stage 6). None: no goal (before it is given, after the last).</summary>
    public enum MainGoal
    {
        None = 0,
        /// <summary>«Возьми карту у гоблина: дёрни верёвку в подсобке» — a card bought from the goblin.</summary>
        GoblinCard = 1,
        /// <summary>«Принеси добычу со Старой пасеки» — an outing came home with at least one find.</summary>
        BringLoot = 2,
        /// <summary>«Выручка: X/404» — the first revenue goal (its locks stay on <see cref="GameLoop.revenueGoal"/>).</summary>
        FirstRevenue = 3,
        /// <summary>«Узнай, что за „?“ у двери» — the god has been met.</summary>
        MeetGod = 4,
        /// <summary>«Загляни к гоблину: у него новинки» — the goblin called at least once after the god.</summary>
        GoblinNews = 5,
        /// <summary>«Выручка: X/808» — or the stranger has called (a slow trader meets him by outings first).</summary>
        SecondRevenue = 6,
        /// <summary>«Найди Муравейник» — come up to an anthill's mouth (or the apron already home).</summary>
        FindAnthill = 7,
        /// <summary>«Принеси добычу из глубины Муравейника» — the previous owner's apron from the prize chest has come home.</summary>
        AnthillDepth = 8,
        /// <summary>«Отработай смену до конца» — the stranger has come back at a shift's end.</summary>
        WorkShift = 9,
        /// <summary>«Открой дверь» — somebody knocks; done once the end of the demo has been shown.</summary>
        AnswerDoor = 10,
        /// <summary>«Выручка: X/1616» — after the end of the demo.</summary>
        ThirdRevenue = 11,
        /// <summary>«Выручка: X/3232»; after it the goals list is empty.</summary>
        LastRevenue = 12
    }

    /// <summary>
    /// The side goals: their own list under the main goal, all at once and in any order, not tied to the main chain. Each
    /// shows from when it can be done (<see cref="GoalChain.Open"/>) until it is done.
    /// </summary>
    public enum SideGoal
    {
        None = 0,
        /// <summary>«+ Добудь трофейную карту» — after the tutorial.</summary>
        TrophyCard = 1,
        /// <summary>«+ Заполни витрину: N/6» — after the tutorial.</summary>
        FullDisplay = 2,
        /// <summary>«+ Убей Матку Муравейника» — once the apron is home (the large anthills with the Queen come after a prize chest).</summary>
        QueenSlain = 3,
        /// <summary>«+ Продай вещь на хаPAY» — once the хаPAY account is open.</summary>
        HapaySale = 4,
        /// <summary>«+ Забери приз со дна кратера» — once the endless world is open (the god met).</summary>
        PitPrize = 5
    }

    /// <summary>The revenue marks of the chain. The first is the shop's <see cref="GameLoop.revenueGoal"/>.</summary>
    [Serializable]
    public struct GoalMarks
    {
        public long first, second, third, last;
        public GoalMarks(long first, long second, long third, long last) { this.first = first; this.second = second; this.third = third; this.last = last; }
        public static GoalMarks Default => new GoalMarks(404, 808, 1616, 3232);
    }

    /// <summary>What has happened in the game, as far as the goals are concerned.</summary>
    public struct GoalFacts
    {
        /// <summary>The cave and the shop tutorial are behind the player (<see cref="GameLoop.GoalGiven"/>).</summary>
        public bool given;
        public long revenue;
        public bool goblinCardBought, lootBroughtHome, godMet, goblinAfterGod, finaleShown;
        public bool trophyCardTaken, displayFilled, wentFar, anthillFound;
        /// <summary>The previous owner's apron from the anthill's prize chest has come home (DungeonProgress.KeepsakeHome).</summary>
        public bool keepsakeHome;
        /// <summary>The stranger has called once / has come back.</summary>
        public bool strangerVisited, strangerReturned;
        /// <summary>Side goals: an anthill's Queen slain, a sale on хаPAY (and its account open), a crater pit's prize taken.</summary>
        public bool queenSlain, hapayOpen, hapaySold, pitPrizeTaken;
    }

    /// <summary>The goals' own record in the save. Null in saves from before balance stage 6 (see <see cref="GoalChain.FromOlderSave"/>).</summary>
    [Serializable]
    public sealed class GoalsSave
    {
        /// <summary>1 once written by balance stage 6; 0 (or the whole record missing) in older saves.</summary>
        public int version;
        public bool goblinCardBought, lootBroughtHome, goblinAfterGod, finaleShown;
        public bool trophyCardTaken, displayFilled, wentFar;
        /// <summary>Side goals since 05.12.2026 (false in older saves).</summary>
        public bool hapaySold, pitPrizeTaken;
        public const int Current = 1;
    }

    /// <summary>
    /// The rules of the goals chain, without Unity: which main goal and which side goal the player has now, and their
    /// lines. Goals come in order; one whose condition is already met is passed over.
    /// </summary>
    public static class GoalChain
    {
        public const string GoblinCardLine = "Возьми карту у гоблина: дёрни верёвку в подсобке";
        public const string BringLootLine = "Принеси добычу со Старой пасеки";
        public const string MeetGodLine = "Узнай, что за „?“ у двери";
        public const string GoblinNewsLine = "Загляни к гоблину: у него новинки";
        public const string WorkShiftLine = "Отработай смену до конца";
        public const string TrophyCardLine = "+ Добудь трофейную карту: 0/1";
        public const string FindAnthillLine = "Найди Муравейник";
        public const string AnthillDepthLine = "Принеси добычу из глубины Муравейника";
        public const string AnswerDoorLine = "Открой дверь: кто-то стучит";
        /// <summary>The heading over the side goals' list.</summary>
        public const string SideHeading = "Побочные:";

        /// <summary>Is this goal done?</summary>
        public static bool Done(MainGoal goal, in GoalFacts facts, GoalMarks marks)
        {
            switch (goal)
            {
                case MainGoal.GoblinCard: return facts.goblinCardBought;
                case MainGoal.BringLoot: return facts.lootBroughtHome;
                case MainGoal.FirstRevenue: return facts.revenue >= marks.first;
                case MainGoal.MeetGod: return facts.godMet;
                case MainGoal.GoblinNews: return facts.goblinAfterGod;
                case MainGoal.SecondRevenue: return facts.revenue >= marks.second || facts.strangerVisited || facts.finaleShown;
                case MainGoal.FindAnthill: return facts.anthillFound || facts.keepsakeHome || facts.finaleShown;
                case MainGoal.AnthillDepth: return facts.keepsakeHome || facts.finaleShown;
                case MainGoal.WorkShift: return facts.strangerReturned || facts.finaleShown;
                case MainGoal.AnswerDoor: return facts.finaleShown;
                case MainGoal.ThirdRevenue: return facts.revenue >= marks.third;
                case MainGoal.LastRevenue: return facts.revenue >= marks.last;
                default: return true;
            }
        }

        /// <summary>The first goal of the chain not done yet; None before the goals are given and after the last.</summary>
        public static MainGoal Main(in GoalFacts facts, GoalMarks marks)
        {
            if (!facts.given) return MainGoal.None;
            for (var goal = MainGoal.GoblinCard; goal <= MainGoal.LastRevenue; goal++)
                if (!Done(goal, facts, marks)) return goal;
            return MainGoal.None;
        }

        /// <summary>The revenue the goal asks for, or 0 when it is not a revenue goal.</summary>
        public static long RevenueTarget(MainGoal goal, GoalMarks marks) =>
            goal == MainGoal.FirstRevenue ? marks.first : goal == MainGoal.SecondRevenue ? marks.second
            : goal == MainGoal.ThirdRevenue ? marks.third : goal == MainGoal.LastRevenue ? marks.last : 0;

        public static bool IsRevenueGoal(MainGoal goal) => RevenueTarget(goal, GoalMarks.Default) > 0;

        /// <summary>The main line as the player reads it.</summary>
        public static string MainLine(MainGoal goal, long revenue, GoalMarks marks)
        {
            switch (goal)
            {
                case MainGoal.GoblinCard: return Loc.T("Goals/GoblinCard", GoblinCardLine);
                case MainGoal.BringLoot: return Loc.T("Goals/BringLoot", BringLootLine);
                case MainGoal.MeetGod: return Loc.T("Goals/MeetGod", MeetGodLine);
                case MainGoal.GoblinNews: return Loc.T("Goals/GoblinNews", GoblinNewsLine);
                case MainGoal.FindAnthill: return Loc.T("Goals/FindAnthill", FindAnthillLine);
                case MainGoal.AnthillDepth: return Loc.T("Goals/AnthillDepth", AnthillDepthLine);
                case MainGoal.WorkShift: return Loc.T("Goals/WorkShift", WorkShiftLine);
                case MainGoal.AnswerDoor: return Loc.T("Goals/AnswerDoor", AnswerDoorLine);
                case MainGoal.None: return "";
                default: return Loc.F("Goals/Revenue", "Выручка: {0}/{1}", revenue, RevenueTarget(goal, marks));
            }
        }

        /// <summary>
        /// The notice when a revenue goal is taken: «Выручка 808 взята.» for the second, the third and the last, when the revenue
        /// is really there (808 also passes with the stranger's visit); null for the others (the first has its own celebration).
        /// </summary>
        public static string TakenNotice(MainGoal taken, GoalMarks marks, long revenue = long.MaxValue) =>
            (taken == MainGoal.SecondRevenue || taken == MainGoal.ThirdRevenue || taken == MainGoal.LastRevenue)
            && revenue >= RevenueTarget(taken, marks) ? Loc.F("Goals/RevenueTaken", "Выручка {0} взята.", RevenueTarget(taken, marks)) : null;

        /// <summary>
        /// The goals' record for a save made before them (<paramref name="save"/> null or version 0), from what the save does
        /// hold. Goals 1 and 2 count as done with <paramref name="revenue"/> ≥ 200 or the god met; otherwise a card bought at the
        /// goblin's table and an outing back with goods in the shop. The goblin after the god: an item he opens after the god
        /// (or later) introduced or bought. A current record is returned as it is.
        /// </summary>
        public static GoalsSave FromOlderSave(GoalsSave save, long revenue, bool godMet, bool goblinSold, bool outingWithGoods, bool afterGodItems)
        {
            if (save != null && save.version >= GoalsSave.Current) return save;
            bool early = revenue >= LegacyEarlyGoalsRevenue || godMet;
            return new GoalsSave
            {
                version = GoalsSave.Current,
                goblinCardBought = early || goblinSold,
                lootBroughtHome = early || outingWithGoods,
                goblinAfterGod = godMet && afterGodItems
            };
        }

        /// <summary>Is this side goal done?</summary>
        public static bool Done(SideGoal goal, in GoalFacts facts)
        {
            switch (goal)
            {
                case SideGoal.TrophyCard: return facts.trophyCardTaken;
                case SideGoal.FullDisplay: return facts.displayFilled;
                case SideGoal.QueenSlain: return facts.queenSlain;
                case SideGoal.HapaySale: return facts.hapaySold;
                case SideGoal.PitPrize: return facts.pitPrizeTaken;
                default: return true;
            }
        }

        /// <summary>Can the side goal be done now (is it in the list)? From the end of the tutorial; the walk from the hill once
        /// the endless world is open. Not tied to the main goal.</summary>
        public static bool Open(SideGoal goal, in GoalFacts facts)
        {
            if (!facts.given) return false;
            switch (goal)
            {
                case SideGoal.QueenSlain: return facts.keepsakeHome || facts.queenSlain;
                case SideGoal.HapaySale: return facts.hapayOpen || facts.hapaySold;
                case SideGoal.PitPrize: return facts.godMet;
                default: return true;
            }
        }

        /// <summary>The side goals in the list now: open and not done, in their order.</summary>
        public static System.Collections.Generic.List<SideGoal> Sides(in GoalFacts facts)
        {
            var list = new System.Collections.Generic.List<SideGoal>();
            for (var goal = SideGoal.TrophyCard; goal <= SideGoal.PitPrize; goal++)
                if (Open(goal, facts) && !Done(goal, facts)) list.Add(goal);
            return list;
        }

        /// <summary>The side line as the player reads it: <paramref name="display"/> of <paramref name="slots"/> places taken,
        /// <paramref name="farMetres"/> to walk from the hill.</summary>
        public static string SideLine(SideGoal goal, int display, int slots)
        {
            switch (goal)
            {
                case SideGoal.TrophyCard: return Loc.T("Goals/TrophyCard", TrophyCardLine);
                case SideGoal.FullDisplay: return Loc.F("Goals/FullDisplay", "+ Заполни витрину: {0}/{1}", display, slots);
                case SideGoal.QueenSlain: return Loc.T("Goals/Queen", QueenLine);
                case SideGoal.HapaySale: return Loc.T("Goals/Hapay", HapayLine);
                case SideGoal.PitPrize: return Loc.T("Goals/Pit", PitLine);
                default: return "";
            }
        }

        public const string QueenLine = "+ Убей Матку Муравейника";
        public const string HapayLine = "+ Продай вещь на хаPAY";
        public const string PitLine = "+ Забери приз со дна кратера";

        /// <summary>The side goals' block: the heading and a line each; empty when there are none.</summary>
        public static string SideBlock(in GoalFacts facts, int display, int slots)
        {
            var sides = Sides(facts);
            if (sides.Count == 0) return "";
            var text = new System.Text.StringBuilder(Loc.T("Goals/SideHeading", SideHeading));
            foreach (var goal in sides) text.Append('\n').Append(SideLine(goal, display, slots));
            return text.ToString();
        }

        /// <summary>An older save with this much revenue is past goals 1 and 2.</summary>
        public const long LegacyEarlyGoalsRevenue = 200;
    }
}
