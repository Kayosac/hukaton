using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Hakaton.Computer
{
    /// <summary>
    /// One line of «Справочник»: the item's picture and name with its category and rarity once the player has had it,
    /// a question mark and «???» before that. A button: clicking it shows the item on the card beside the list.
    /// </summary>
    public sealed class PcCodexRow : MonoBehaviour
    {
        public Button button;
        public Image background;
        [Tooltip("Even and odd rows, like an XP list view; the chosen one in the selection blue.")]
        public Color evenColour = Color.white, oddColour = new Color(.93f, .95f, .99f, 1), selectedColour = new Color(.19f, .42f, .77f, 1);
        public Image icon;
        [Tooltip("Tinted with the rarity colour of the catalogue (hidden for an unknown item).")]
        public Image gem;
        public TMP_Text title, details;
        public Color textColour = new Color(.1f, .1f, .1f, 1), unknownColour = new Color(.55f, .55f, .55f, 1);

        public int Index { get; private set; }
        public bool Known { get; private set; }

        public void Bind(int index, bool known, Sprite picture, string name, string line, Color rarityColour, bool odd, bool selected)
        {
            Index = index;
            Known = known;
            if (background) background.color = selected ? selectedColour : odd ? oddColour : evenColour;
            if (icon)
            {
                icon.sprite = picture;
                icon.enabled = picture;
            }
            if (gem)
            {
                gem.enabled = known;
                gem.color = rarityColour;
            }
            title.text = name;
            title.color = selected ? Color.white : known ? textColour : unknownColour;
            if (details)
            {
                details.text = line;
                details.color = selected ? new Color(.88f, .92f, 1, 1) : unknownColour;
            }
        }
    }
}
