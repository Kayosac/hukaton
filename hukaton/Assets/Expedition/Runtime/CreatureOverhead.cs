using Hakaton.Feel;
using UnityEngine;

namespace Hakaton.Expeditions
{
    /// <summary>Billboard above a creature: alert bubble (! / !!) and health pips after it is hurt.</summary>
    public sealed class CreatureOverhead : MonoBehaviour
    {
        public SpriteRenderer alert;
        public Sprite alertCalm, alertDanger;
        public SpriteRenderer[] pips;
        public Sprite pipFull, pipEmpty;
        [Min(0)] public float healthSeconds = 2.5f;
        [Tooltip("Closer than this the marks shrink with distance, so they never swallow the screen.")]
        [Min(.1f)] public float fullSizeDistance = 7;

        // Pips are authored at half size; half a pip's height at size 1 (the 32 px heart, light rim included).
        const float AuthoredSize = .5f, PipHalf = .16f;
        // Heart size in metres at Full Size Distance, the same on every creature whatever its Overhead's scale; farther
        // away the hearts keep growing up to PipsMaxGrowth (to 8.4 m), then shrink with distance like the creature.
        // Constants, not Inspector fields: the 39 prefabs share one look, and a serialized default would not refresh.
        const float PipMetres = .24f, PipsMaxGrowth = 1.2f;

        int alertLevel;
        float healthUntil;
        SpringFloat alertScale, pipsScale;
        Camera viewer;
        int shownPips;
        bool oneRow;
        Vector3[] pipHomes;
        Vector3 alertHome;
        float rowBottom, rowTopAuthored;

        /// <summary>0 hides, 1 shows a yellow "!", 2 a red "!!" (attack incoming).</summary>
        public void SetAlert(int level)
        {
            if (level == alertLevel) return;
            if (level > alertLevel) alertScale.Kick(14);
            alertLevel = level;
            if (level > 0) alert.sprite = level >= 2 ? alertDanger : alertCalm;
        }

        public void ShowHealth(int current, int maximum)
        {
            healthUntil = Time.time + healthSeconds;
            pipsScale.Kick(8);
            // One pip per point while they fit; a sturdier body (a level III tree, 32 HP) shares points between pips.
            int perPip = Mathf.Max(1, Mathf.CeilToInt(maximum / (float)Mathf.Max(1, pips.Length)));
            int shown = Mathf.CeilToInt(maximum / (float)perPip), full = Mathf.CeilToInt(current / (float)perPip);
            KnowRow();
            shownPips = Mathf.Min(shown, pips.Length);
            for (int i = 0; i < pips.Length; i++)
            {
                pips[i].gameObject.SetActive(i < shown);
                pips[i].sprite = i < full ? pipFull : pipEmpty;
            }
        }

        public void Clear()
        {
            alertLevel = 0;
            healthUntil = 0;
            alertScale.Snap(0);
            pipsScale.Snap(0);
            Apply();
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            alertScale.Step(alertLevel > 0 ? 1 : 0, 6, .45f, dt);
            pipsScale.Step(Time.time < healthUntil ? 1 : 0, 6, .6f, dt);
            if (!viewer) viewer = Camera.main;
            float near = 1, pipsNear = 1;
            if (viewer)
            {
                Vector3 toMarks = transform.position - viewer.transform.position;
                transform.rotation = Quaternion.LookRotation(toMarks);
                float away = toMarks.magnitude / fullSizeDistance;
                near = Mathf.Clamp(away, .35f, 1);
                pipsNear = Mathf.Clamp(away, .35f, PipsMaxGrowth);
            }
            Apply(near, pipsNear);
        }

        // The authored layout is scaled about the bottom edge of its lowest row, so bigger pips grow up, away from the
        // creature's body; extra rows (sturdy allies) stack above as authored, and the alert is lifted over the row.
        void KnowRow()
        {
            if (pipHomes != null || pips.Length == 0) return;
            pipHomes = new Vector3[pips.Length];
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < pips.Length; i++)
            {
                pipHomes[i] = pips[i].transform.localPosition;
                low = Mathf.Min(low, pipHomes[i].y);
                high = Mathf.Max(high, pipHomes[i].y);
            }
            oneRow = high - low < .001f;
            rowBottom = low - PipHalf * AuthoredSize;
            rowTopAuthored = high + PipHalf * AuthoredSize;
            alertHome = alert.transform.localPosition;
            shownPips = pips.Length;
        }

        void Apply(float near = 1, float pipsNear = 1)
        {
            float a = Mathf.Max(0, alertScale.Value) * near;
            alert.transform.localScale = Vector3.one * a;
            alert.enabled = a > .02f;
            if (pips.Length == 0) return;
            KnowRow();
            float size = PipMetres / (2 * PipHalf * Mathf.Max(.001f, transform.lossyScale.y));
            float p = Mathf.Max(0, pipsScale.Value) * pipsNear * size, grow = p / AuthoredSize;
            // A single row is centred on the pips actually shown (a 6 HP dog shows 6 of 8).
            float shift = oneRow && shownPips > 0 ? -(pipHomes[0].x + pipHomes[shownPips - 1].x) * .5f : 0;
            for (int i = 0; i < pips.Length; i++)
            {
                var home = pipHomes[i];
                pips[i].transform.localScale = Vector3.one * p;
                pips[i].transform.localPosition = new Vector3((home.x + shift) * grow, rowBottom + (home.y - rowBottom) * grow, home.z);
                pips[i].enabled = p > .02f;
            }
            float lift = Mathf.Max(0, rowBottom + (rowTopAuthored - rowBottom) * grow - rowTopAuthored);
            alert.transform.localPosition = alertHome + Vector3.up * lift;
        }
    }
}
