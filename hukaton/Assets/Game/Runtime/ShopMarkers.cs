using System.Linq;
using Hakaton.ShopBlockout;
using Hakaton.Trading.Unity;
using Hakaton.Tutorial;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Hakaton.Game
{
    /// <summary>
    /// A small, quiet pixel diamond (a sprite turned to the eye) over the one thing in the shop the player should go to now, while learning the shop: the free
    /// display place and the counter in the goblin's lesson; the curtain, the rope and the goblin while a goal waits on him;
    /// the door on the way to the first outing, to the god's «?» and to the knock; the display and the counter again until the
    /// first revenue goal is taken. Shown only while the player walks the closed shop with nothing else holding them.
    /// Added to the <see cref="GameLoop"/> on its own when a scene loads: nothing to wire in the scene.
    /// </summary>
    public sealed class ShopMarkers : MonoBehaviour
    {
        /// <summary>What the diamond points at; None hides it.</summary>
        public enum Target { None, DisplaySlot, Counter, Curtain, Rope, Goblin, Door }

        /// <summary>World height of the diamond up close; further off it keeps about the size it has at <see cref="KeepSizeFrom"/>.</summary>
        const float Size = .16f, KeepSizeFrom = 2.5f, Opacity = .92f;
        const float BobMetres = .02f, BobPeriod = 2.2f, FadeSpeed = 4;
        /// <summary>Over a display place / the counter / the rope's handle / the goblin's head.</summary>
        const float OverSlot = .22f, SlotOut = .32f, OverCounter = .3f, UnderGrip = .12f, OverGoblin = .22f;
        /// <summary>In the middle of a doorway, a little above the eyes; it fades when the player is about to step through.</summary>
        const float DoorwayHeight = 1.85f, DoorwayNear = .3f, DoorwayFar = .6f;
        static readonly Color32 Fill = new Color32(232, 176, 64, 255), Light = new Color32(255, 222, 128, 255), Rim = new Color32(52, 30, 14, 255);

        GameLoop loop;
        Transform marker, curtain, counter;
        SpriteRenderer sprite;
        float baseScale = 1;
        float shown;
        Vector3 lastSpot;
        Collider grip;
        bool lookedForCurtain, lookedForCounter, lookedForGrip;

        /// <summary>Where the diamond points now (tests and probes).</summary>
        public Target Current { get; private set; }
        public Vector3 Spot => marker ? marker.position : Vector3.zero;
        public bool Visible => marker && marker.gameObject.activeSelf;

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
            Build();
        }

        void OnDestroy()
        {
            if (marker) Destroy(marker.gameObject);
        }

        void LateUpdate()
        {
            Current = Pick(out Vector3 spot, out bool doorway);
            float want = Current == Target.None ? 0 : 1;
            if (Current != Target.None && doorway && loop.player)
            {
                // Walking through: let it go, so it does not sit in the player's face.
                Vector3 flat = loop.player.transform.position - spot;
                flat.y = 0;
                want *= Mathf.InverseLerp(DoorwayNear, DoorwayFar, flat.magnitude);
            }
            if (Current != Target.None)
            {
                if (shown <= .01f || (spot - lastSpot).sqrMagnitude > .25f) shown = Mathf.Min(shown, .01f);
                lastSpot = spot;
            }
            shown = Mathf.MoveTowards(shown, want, FadeSpeed * Time.unscaledDeltaTime);
            bool on = shown > .01f;
            if (marker.gameObject.activeSelf != on) marker.gameObject.SetActive(on);
            if (!on) return;
            float t = Time.unscaledTime;
            marker.position = lastSpot + Vector3.up * (Mathf.Sin(t * Mathf.PI * 2 / BobPeriod) * BobMetres);
            var eye = loop.trade && loop.trade.World ? loop.trade.World.ViewCamera : Camera.main;
            float far = 1;
            if (eye)
            {
                marker.rotation = eye.transform.rotation;
                far = Mathf.Max(1, Vector3.Distance(eye.transform.position, marker.position) / KeepSizeFrom);
            }
            marker.localScale = Vector3.one * (far * baseScale);
            sprite.color = new Color(1, 1, 1, Opacity * Mathf.SmoothStep(0, 1, shown));
        }

        /// <summary>The thing to point at now, and the spot over it.</summary>
        Target Pick(out Vector3 spot, out bool doorway)
        {
            spot = default;
            doorway = false;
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
                return Stock(out spot);
            }

            if (loop.FinalePending || loop.AnsweringKnock) return Door(out spot, out doorway);
            switch (loop.CurrentGoal)
            {
                case MainGoal.GoblinCard:
                case MainGoal.GoblinNews:
                    return Goblin(out spot, out doorway);
                case MainGoal.BringLoot:
                case MainGoal.MeetGod:
                case MainGoal.FindAnthill:
                case MainGoal.AnthillDepth:
                case MainGoal.AnswerDoor:
                    return Door(out spot, out doorway);
                case MainGoal.FirstRevenue:
                    // The first goal of revenue is still learning the round: what came home goes out, then the shop opens;
                    // with nothing to sell, out of the door for more.
                    var target = Stock(out spot);
                    return target != Target.None ? target : Door(out spot, out doorway);
                default:
                    return Target.None;
            }
        }

        /// <summary>A free display place while there is stock to put out; then the counter while something is on display.</summary>
        Target Stock(out Vector3 spot)
        {
            spot = default;
            var session = loop.trade.Session;
            var world = loop.trade.World;
            bool anyDisplayed = false;
            int free = -1;
            for (int i = 0; i < session.Slots.Count; i++)
            {
                if (session.Slots[i] != null) anyDisplayed = true;
                else if (free < 0) free = i;
            }
            if (session.Inventory.Count > 0 && free >= 0 && world && world.SlotAnchors != null && free < world.SlotAnchors.Length && world.SlotAnchors[free])
            {
                // In front of the shelf, a little over the place: the shelf above would hide it right over the place.
                Vector3 place = world.SlotAnchors[free].position;
                Vector3 outward = world.CounterPose ? world.CounterPose.position - place : Vector3.zero;
                outward.y = 0;
                spot = place + Vector3.up * OverSlot + (outward.sqrMagnitude > .01f ? outward.normalized * SlotOut : Vector3.zero);
                return Target.DisplaySlot;
            }
            if (anyDisplayed && Counter())
            {
                spot = Top(counter, OverCounter);
                return Target.Counter;
            }
            return Target.None;
        }

        /// <summary>The goblin over the backroom: the curtain from the shop, the rope in the backroom, he himself once down.</summary>
        Target Goblin(out Vector3 spot, out bool doorway)
        {
            spot = default;
            doorway = false;
            var rig = loop.services ? loop.services.goblin : null;
            if (!rig || rig.IsMoving) return Target.None;
            if (rig.IsDeployed)
            {
                spot = rig.bodyCollider ? rig.bodyCollider.bounds.center + Vector3.up * (rig.bodyCollider.bounds.extents.y + OverGoblin)
                    : rig.goblinRoot.position + Vector3.up * 1.2f;
                return Target.Goblin;
            }
            if (Curtain() && !InBackroom())
            {
                spot = curtain.position + Vector3.up * DoorwayHeight;
                doorway = true;
                return Target.Curtain;
            }
            if (!Grip()) return Target.None;
            // Just under the grip: over it the rope itself would cross the diamond.
            var bounds = grip.bounds;
            spot = bounds.center + Vector3.down * (bounds.extents.y + UnderGrip);
            return Target.Rope;
        }

        Target Door(out Vector3 spot, out bool doorway)
        {
            spot = default;
            doorway = false;
            if (!loop.door) return Target.None;
            var target = FindTarget(TradingTargetKind.Door);
            Vector3 middle = target ? Middle(target.transform) : loop.door.transform.position;
            spot = new Vector3(middle.x, (target ? Floor(target.transform) : loop.door.transform.position.y) + DoorwayHeight, middle.z);
            doorway = true;
            return Target.Door;
        }

        bool Counter()
        {
            if (!counter && !lookedForCounter) { lookedForCounter = true; var target = FindTarget(TradingTargetKind.Counter); counter = target ? target.transform : null; }
            return counter;
        }

        /// <summary>The rope's grip: the lowest collider of the rope's interaction target (the other one is the rope above it).</summary>
        bool Grip()
        {
            if (!grip && !lookedForGrip)
            {
                lookedForGrip = true;
                var rope = FindObjectsByType<ShopInteractionTarget>(FindObjectsSortMode.None).FirstOrDefault(t => t.kind == ShopServiceKind.GoblinRope);
                grip = rope ? rope.GetComponentsInChildren<Collider>().OrderBy(c => c.bounds.center.y).FirstOrDefault() : null;
            }
            return grip;
        }

        bool Curtain()
        {
            if (!curtain && !lookedForCurtain)
            {
                lookedForCurtain = true;
                var found = FindObjectsByType<Transform>(FindObjectsSortMode.None).FirstOrDefault(t => t.name == "Curtained Backroom Entrance");
                curtain = found;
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

        static TradingInteractionTarget FindTarget(TradingTargetKind kind) =>
            FindObjectsByType<TradingInteractionTarget>(FindObjectsSortMode.None).FirstOrDefault(t => t.kind == kind);

        static Vector3 Top(Transform t, float over)
        {
            var bounds = Bounds(t);
            return new Vector3(bounds.center.x, bounds.max.y + over, bounds.center.z);
        }

        static Vector3 Middle(Transform t) => Bounds(t).center;
        static float Floor(Transform t) => Bounds(t).min.y;

        static Bounds Bounds(Transform t)
        {
            var colliders = t.GetComponentsInChildren<Collider>();
            if (colliders.Length == 0) return new Bounds(t.position, Vector3.zero);
            var bounds = colliders[0].bounds;
            for (int i = 1; i < colliders.Length; i++) bounds.Encapsulate(colliders[i].bounds);
            return bounds;
        }

        /// <summary>A flat pixel diamond, drawn like the shop's other sprites (the goblin's material) and turned to the eye.</summary>
        void Build()
        {
            var root = new GameObject("Shop marker");
            marker = root.transform;
            sprite = root.AddComponent<SpriteRenderer>();
            // The drawn diamond (Assets/Resources/ShopMarkerDiamond.png, in the style of the HUD's pips); a plain one if it is missing.
            var drawn = Resources.Load<Sprite>("ShopMarkerDiamond");
            sprite.sprite = drawn ? drawn : DiamondSprite();
            baseScale = Size / Mathf.Max(.001f, sprite.sprite.bounds.size.y);
            var drawing = loop && loop.services && loop.services.goblin && loop.services.goblin.drawing ? loop.services.goblin.drawing.spriteRenderer : null;
            if (drawing && drawing.sharedMaterial) sprite.sharedMaterial = drawing.sharedMaterial;
            sprite.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            sprite.receiveShadows = false;
            root.SetActive(false);
        }

        /// <summary>11×11 pixels: a dark rim, a warm fill, a lighter upper-left facet.</summary>
        static Sprite DiamondSprite()
        {
            const int size = 11, mid = size / 2;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Shop marker" };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int d = Mathf.Abs(x - mid) + Mathf.Abs(y - mid);
                Color32 c = new Color32(0, 0, 0, 0);
                if (d == mid) c = Rim;
                else if (d < mid) c = x <= mid && y >= mid ? Light : Fill;
                pixels[y * size + x] = c;
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(.5f, .5f), size / Size);
        }
    }
}
