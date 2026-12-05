using System.Collections.Generic;
using System.Linq;
using Hakaton.Trading.Unity;
using Hakaton.Tutorial;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Hakaton.Game
{
    /// <summary>
    /// While the player learns the shop, the one thing to use next glows: lit the way the aimed-at display place is lit
    /// (its colour pushed above white), breathing. The free display place and the counter in the
    /// goblin's lesson; the curtain, the rope and the goblin while a goal waits on him; the door on the way to the first
    /// outing, the god's «?», the anthill and the knock; the display and the counter again until the first revenue goal is
    /// taken. Only while the player walks the closed shop with nothing else holding them.
    /// Added to the <see cref="GameLoop"/> on its own when a scene loads: nothing to wire in the scene.
    /// </summary>
    public sealed class ShopMarkers : MonoBehaviour
    {
        /// <summary>What glows; None: nothing.</summary>
        public enum Target { None, DisplaySlot, Counter, Curtain, Rope, Goblin, Door }

        /// <summary>The shop's highlight colour (TradingPrototype.slotHighlightColor); the aimed-at display place is lit ×4.</summary>
        static readonly Color Glow = new Color(.9f, .8f, .35f);
        const float BreathSeconds = 1.3f, FadeSpeed = 5;
        /// <summary>How far above white, breathing between the two: whole lit things bloom over the room past ~3, the
        /// small display place needs about its own aimed-at ×4, the unlit hand-drawn sprites take the tint at full.</summary>
        static readonly Vector2 MeshBright = new Vector2(1.6f, 2.6f), PlaceBright = new Vector2(3, 5), SpriteBright = new Vector2(1f, 1.2f);

        GameLoop loop;
        Transform curtain;
        Renderer[] counterParts = new Renderer[0];
        bool lookedForCurtain, lookedForCounter;
        readonly List<Renderer> wanted = new List<Renderer>();
        readonly List<Renderer> lit = new List<Renderer>();
        readonly Dictionary<Renderer, bool> hadBlock = new Dictionary<Renderer, bool>();
        MaterialPropertyBlock block;
        float shown;

        /// <summary>What glows now (tests).</summary>
        public Target Current { get; private set; }
        /// <summary>The renderers lit now (tests).</summary>
        public IReadOnlyList<Renderer> Lit => lit;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            AttachAll();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => AttachAll();

        static void AttachAll()
        {
            foreach (var game in FindObjectsByType<GameLoop>(FindObjectsSortMode.None))
                if (!game.GetComponent<ShopMarkers>()) game.gameObject.AddComponent<ShopMarkers>();
        }

        void Awake()
        {
            loop = GetComponent<GameLoop>();
            block = new MaterialPropertyBlock();
        }

        void OnDisable() => Release(lit);

        // After TradingPrototype's Update, which sets the display places' own tint every frame.
        void LateUpdate()
        {
            var target = Pick();
            if (target != Current || !wanted.SequenceEqual(lit))
            {
                Release(lit.Where(r => !wanted.Contains(r)).ToList());
                if (target != Current) shown = 0;
                lit.Clear();
                lit.AddRange(wanted.Where(r => r));
                Current = target;
            }
            if (lit.Count == 0) return;
            shown = Mathf.MoveTowards(shown, 1, FadeSpeed * Time.unscaledDeltaTime);
            float breath = .5f - .5f * Mathf.Cos(Time.unscaledTime * Mathf.PI * 2 / BreathSeconds);
            foreach (var r in lit)
            {
                if (!r) continue;
                Vector2 range = r is SpriteRenderer ? SpriteBright : Current == Target.DisplaySlot ? PlaceBright : MeshBright;
                Color colour = Color.Lerp(Color.white, Glow * Mathf.Lerp(range.x, range.y, breath), shown);
                colour.a = 1;
                if (!hadBlock.ContainsKey(r)) hadBlock[r] = r.HasPropertyBlock();
                r.GetPropertyBlock(block);
                block.SetColor("_BaseColor", colour);
                block.SetColor("_Color", colour);
                r.SetPropertyBlock(block);
            }
        }

        /// <summary>Gives renderers back their own look.</summary>
        void Release(List<Renderer> renderers)
        {
            foreach (var r in renderers)
            {
                if (!r) continue;
                if (hadBlock.TryGetValue(r, out bool had) && had)
                {
                    r.GetPropertyBlock(block);
                    var material = r.sharedMaterial;
                    if (material && material.HasProperty("_BaseColor")) block.SetColor("_BaseColor", material.GetColor("_BaseColor"));
                    if (material && material.HasProperty("_Color")) block.SetColor("_Color", material.GetColor("_Color"));
                    r.SetPropertyBlock(block);
                }
                else r.SetPropertyBlock(null);
                hadBlock.Remove(r);
            }
        }

        static Renderer[] Visible(Transform root) => root ? root.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !(r is ParticleSystemRenderer)).ToArray() : new Renderer[0];

        /// <summary>The thing to light now, and its renderers (filled into <see cref="wanted"/>).</summary>
        Target Pick()
        {
            wanted.Clear();
            if (!loop || !loop.trade || loop.trade.Session == null || loop.Phase != GamePhase.Shop || loop.InCave) return Target.None;
            var trade = loop.trade;
            var session = trade.Session;
            // Only while walking the closed shop: never at the counter with a visitor, in a window, during a line.
            var control = trade.World ? trade.World.Control : null;
            if (!control || !control.enabled || control.HasModalOwner || Hakaton.Character.GamePause.Suspended || session.IsOpen
                || session.ExpeditionId != 0 || loop.LectureActive || loop.EndCardUp || loop.services && loop.services.IsOpen) return Target.None;

            if (loop.tutorial && loop.tutorial.Active)
            {
                var stage = loop.tutorial.Stage;
                if (stage != ShopTutorialStage.Stocking && stage != ShopTutorialStage.Trading) return Target.None;
                return Stock();
            }

            if (loop.FinalePending || loop.AnsweringKnock) return Door();
            switch (loop.CurrentGoal)
            {
                case MainGoal.GoblinCard:
                case MainGoal.GoblinNews:
                    return Goblin();
                case MainGoal.BringLoot:
                case MainGoal.MeetGod:
                case MainGoal.FindAnthill:
                case MainGoal.AnthillDepth:
                case MainGoal.AnswerDoor:
                    return Door();
                case MainGoal.FirstRevenue:
                    // The first goal of revenue is still learning the round: what came home goes out, then the shop opens;
                    // with nothing to sell, out of the door for more.
                    var target = Stock();
                    return target != Target.None ? target : Door();
                default:
                    return Target.None;
            }
        }

        /// <summary>A free display place while there is stock to put out; then the counter while something is on display.</summary>
        Target Stock()
        {
            var session = loop.trade.Session;
            var world = loop.trade.World;
            bool anyDisplayed = false;
            int free = -1;
            for (int i = 0; i < session.Slots.Count; i++)
            {
                if (session.Slots[i] != null) anyDisplayed = true;
                else if (free < 0) free = i;
            }
            if (session.Inventory.Count > 0 && free >= 0 && world && world.SlotRenderers != null && free < world.SlotRenderers.Length && world.SlotRenderers[free])
            {
                wanted.Add(world.SlotRenderers[free]);
                return Target.DisplaySlot;
            }
            if (anyDisplayed && Counter())
            {
                wanted.AddRange(counterParts);
                return Target.Counter;
            }
            return Target.None;
        }

        /// <summary>The goblin over the backroom: the curtain from the shop, the rope in the backroom, he himself once down.</summary>
        Target Goblin()
        {
            var rig = loop.services ? loop.services.goblin : null;
            if (!rig || rig.IsMoving) return Target.None;
            if (rig.IsDeployed)
            {
                if (rig.drawing && rig.drawing.spriteRenderer) wanted.Add(rig.drawing.spriteRenderer);
                else if (rig.goblinRoot) wanted.AddRange(Visible(rig.goblinRoot));
                return wanted.Count > 0 ? Target.Goblin : Target.None;
            }
            if (Curtain() && !InBackroom())
            {
                wanted.AddRange(Visible(curtain));
                return wanted.Count > 0 ? Target.Curtain : Target.None;
            }
            if (rig.pullHandle) wanted.AddRange(Visible(rig.pullHandle));
            return wanted.Count > 0 ? Target.Rope : Target.None;
        }

        Target Door()
        {
            if (!loop.door) return Target.None;
            wanted.AddRange(Visible(loop.door.hinge ? loop.door.hinge : loop.door.transform));
            return wanted.Count > 0 ? Target.Door : Target.None;
        }

        bool Counter()
        {
            if (!lookedForCounter)
            {
                lookedForCounter = true;
                var target = FindObjectsByType<TradingInteractionTarget>(FindObjectsSortMode.None).FirstOrDefault(t => t.kind == TradingTargetKind.Counter);
                // The aim's target may be a bare collider: then the counter is drawn by its parent.
                // Only the counter itself, not the scales and mugs standing on it.
                var root = target ? (Visible(target.transform).Length > 0 ? target.transform : target.transform.parent) : null;
                counterParts = Visible(root).Where(r => r.name.StartsWith("Counter")).ToArray();
            }
            return counterParts.Length > 0;
        }

        bool Curtain()
        {
            if (!curtain && !lookedForCurtain)
            {
                lookedForCurtain = true;
                var cloth = FindAnyObjectByType<BackroomCurtain>();
                curtain = cloth ? cloth.transform : null;
            }
            return curtain;
        }

        /// <summary>On the other side of the curtain from the counter.</summary>
        bool InBackroom()
        {
            var world = loop.trade.World;
            if (!loop.player || !world || !world.CounterPose) return false;
            Vector3 across = curtain.forward;
            float shop = Vector3.Dot(world.CounterPose.position - curtain.position, across);
            float player = Vector3.Dot(loop.player.transform.position - curtain.position, across);
            return Mathf.Sign(shop) != Mathf.Sign(player);
        }
    }
}
