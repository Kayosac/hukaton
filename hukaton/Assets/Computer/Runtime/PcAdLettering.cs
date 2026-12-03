using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Hakaton.Computer
{
    /// <summary>The editable text printed over an ad's two alternating backgrounds.</summary>
    public sealed class PcAdLettering : MonoBehaviour
    {
        [Serializable]
        public struct InkChange
        {
            public TMP_Text label;
            public Color first, second;
            public PcAdOutline outline;
            public Color firstOutline, secondOutline;
        }

        public InkChange[] inkChanges = Array.Empty<InkChange>();
        public Image background;
        public GameObject firstFrameOnly, secondFrameOnly;

        public void ShowFrame(int frame)
        {
            bool second = (frame & 1) != 0;
            if (firstFrameOnly) firstFrameOnly.SetActive(!second);
            if (secondFrameOnly) secondFrameOnly.SetActive(second);
            foreach (var ink in inkChanges)
            {
                if (ink.label) ink.label.color = second ? ink.second : ink.first;
                if (ink.outline) ink.outline.SetInk(second ? ink.secondOutline : ink.firstOutline);
            }
        }
    }
}
