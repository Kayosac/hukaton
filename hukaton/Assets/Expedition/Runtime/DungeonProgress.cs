using System;

namespace Hakaton.Expeditions
{
    /// <summary>
    /// What the player has done in the dungeons that outlives an outing. Kept here, where both the world's dungeons and
    /// the game (which saves it, <c>GameSave.anthillPrizeOpened</c>) can see it; the game restores it on every launch and
    /// new game.
    /// </summary>
    public static class DungeonProgress
    {
        /// <summary>
        /// An anthill's prize chest has been opened at least once. Until then every anthill is the small one (one level,
        /// no Queen); after it the kit's own chance of a large one holds. A dungeon already laid this outing stays as it
        /// is: going in again finds it as it was left.
        /// </summary>
        public static bool AnthillPrizeOpened { get; private set; }

        /// <summary>The progress changed during play (the game marks its save dirty).</summary>
        public static event Action Changed;

        /// <summary>
        /// The previous owner's keepsake (TreasureChest.keepsake: his apron, in the anthill's prize chest) has been
        /// brought home (saved). Until then every prize chest pours it out, once an outing.
        /// </summary>
        public static bool KeepsakeHome { get; private set; }

        static bool keepsakeOut;

        /// <summary>
        /// While the story sends the player to an anthill (until the apron is home): which outing of that search this is,
        /// counted from 0 at the first; -1 when it does not. The game sets it before each outing; the world stands the
        /// anthills thicker past the calm start the longer the search goes (WorldRules.HuntDungeonChance).
        /// </summary>
        public static int HuntOuting { get; set; } = -1;

        /// <summary>A prize chest opened now pours out the keepsake.</summary>
        public static bool KeepsakeDue => !KeepsakeHome && !keepsakeOut;

        /// <summary>From the save (or false for a new game): no <see cref="Changed"/>.</summary>
        public static void Restore(bool anthillPrizeOpened, bool keepsakeHome = false)
        {
            AnthillPrizeOpened = anthillPrizeOpened;
            KeepsakeHome = keepsakeHome;
            keepsakeOut = false;
            HuntOuting = -1;
        }

        /// <summary>A prize chest has poured the keepsake out: not again this outing.</summary>
        public static void NoteKeepsakeOut() => keepsakeOut = true;

        /// <summary>A new outing: a prize chest may pour the keepsake out again (if it has not reached home).</summary>
        public static void NewOuting() => keepsakeOut = false;

        /// <summary>A crater pit's prize has just been taken (the game notes the side goal).</summary>
        public static event Action PitPrizeTaken;

        public static void NotePitPrizeTaken() => PitPrizeTaken?.Invoke();

        /// <summary>The keepsake has been brought home: no prize chest pours it out any more.</summary>
        public static void NoteKeepsakeHome()
        {
            if (KeepsakeHome) return;
            KeepsakeHome = true;
            Changed?.Invoke();
        }

        /// <summary>An anthill's prize chest has just been opened.</summary>
        public static void NoteAnthillPrizeOpened()
        {
            if (AnthillPrizeOpened) return;
            AnthillPrizeOpened = true;
            Changed?.Invoke();
        }
    }
}
