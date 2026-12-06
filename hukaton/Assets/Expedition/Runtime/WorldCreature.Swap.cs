using Hakaton.Expeditions.Cards;

namespace Hakaton.Expeditions
{
    /// <summary>«Подмена» (<see cref="SwapEffect"/>): what may be swapped and how it catches up after.</summary>
    public sealed partial class WorldCreature
    {
        /// <summary>Alive and in the open: not dying, not under ground, not gone in a blink.</summary>
        public bool CanBeSwapped => Alive && body && !burrowed && !blinking;

        /// <summary>Moved by a swap: the agent goes where the body now stands, the plan is dropped, a grip lets go.</summary>
        public void Displaced()
        {
            holding = false;
            SwapEffect.Settle(navigator);
        }
    }
}
