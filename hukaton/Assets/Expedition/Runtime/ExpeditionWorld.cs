using System;
using System.Collections;
using System.Collections.Generic;
using Hakaton.Character;
using Hakaton.Decks;
using Hakaton.Decks.Unity;
using Hakaton.Feel;
using Hakaton.Loot;
using UnityEngine;

namespace Hakaton.Expeditions
{
    /// <summary>
    /// Owns one outing in the authored valley: resets the world, keeps the loot ledger, routes card impacts to
    /// their effects and runs the return / defeat transitions. Spawns only authored prefabs.
    /// Services for card effects (objects until the end of the outing, zones, fighters) are in ExpeditionWorld.Cards.cs.
    /// </summary>
    public sealed partial class ExpeditionWorld : MonoBehaviour, IExternalMotorControl
    {
        [Header("Game systems")]
        public DeckPrototype workshop;
        public ExpeditionSettings settings;
        public FirstPersonMotor motor;
        public PlayerControlGate control;
        public PlayerVitals vitals;
        [Tooltip("The player's debuffs (on the player rig next to the vitals).")]
        public PlayerStatuses statuses;
        public Camera viewCamera;
        public CardThrower thrower;
        [Tooltip("The kick (F): the player's action without cards.")]
        public PlayerKick kick;
        [Tooltip("Trophy cards: now and then a creature, a chest or a crate leaves a one-throw card that flies into the hand.")]
        public TrophyCards trophies;
        public ExpeditionHud hud;
        public CardHandView hand;
        [Header("Feel")]
        public CameraFeel feel;
        public TimeFeel time;
        public SfxPlayer sfx;
        public ScreenFade fade;
        public ExpeditionAudio cues;
        public ExpeditionVfx vfx;
        [Header("Authored places and prefabs")]
        public Transform departurePose;
        public Transform shopPose;
        public Transform spawnedObjects;
        public CardProjectile projectilePrefab;
        public CardDebris debrisPrefab;
        public string locationName = "Тихая лощина";
        [Header("Loot")]
        [Tooltip("Every item the game knows: what finds and trophies are, how they look, rarity colours.")]
        public LootCatalog lootCatalog;
        [Tooltip("The pickup creatures' drops are spawned from (Assets/Loot/Prefabs/Loot drop.prefab).")]
        public WorldLoot lootDrop;
        [Header("World content")]
        [Tooltip("Optional: builds a new world for every outing (IOutingWorld) and fills the content lists below as it loads. " +
                 "Without it the authored content below is reset each outing.")]
        public MonoBehaviour outingWorld;
        [Tooltip("Optional: the ready-made location offered at the door beside the endless world (AuthoredOutingWorld).")]
        public AuthoredOutingWorld readyWorld;
        public List<WorldLoot> finds = new List<WorldLoot>();
        public List<WorldObstacle> obstacles = new List<WorldObstacle>();
        public List<WorldCreature> creatures = new List<WorldCreature>();
        public List<PhysicsProp> props = new List<PhysicsProp>();

        /// <summary>The world the current (or next) outing goes to: the endless one unless the ready place was chosen.</summary>
        public IOutingWorld OutingWorld => activeWorld ?? ChosenWorld;
        /// <summary>
        /// How far (on the ground, metres) the player stands from the centre of the outing's world (the endless world's start
        /// hill); 0 in a world without one, in the prologue, underground, and between outings.
        /// </summary>
        public float DistanceFromCentre
        {
            get
            {
                if (!Running || InPrologue || !motor || !(activeWorld is IOutingCentre world) || !world.TryGetCentre(out var centre)) return 0;
                var offset = motor.transform.position - centre;
                return new Vector2(offset.x, offset.z).magnitude;
            }
        }
        IOutingWorld ChosenWorld => NextPlace == OutingPlace.Ready && readyWorld ? readyWorld : outingWorld as IOutingWorld;
        IOutingWorld activeWorld;
        /// <summary>Chosen at the door before departing; read when the outing begins.</summary>
        public OutingPlace NextPlace { get; set; } = OutingPlace.Endless;
        public bool HasPlaceChoice => readyWorld && outingWorld is IOutingWorld;
        /// <summary>The place exists in this scene (the outing map shows only those).</summary>
        public bool HasPlace(OutingPlace place) => place == OutingPlace.Ready ? (bool)readyWorld
            : place == OutingPlace.Endless && outingWorld is IOutingWorld;
        /// <summary>The title of a place, as the map card and the arrival title show it.</summary>
        public string PlaceName(OutingPlace place) => place == OutingPlace.Ready && readyWorld ? readyWorld.placeName : locationName;
        /// <summary>The title of the place the next outing goes to.</summary>
        public string NextLocationName => NextPlace == OutingPlace.Ready && readyWorld ? readyWorld.placeName : locationName;

        readonly List<LootSave> loot = new List<LootSave>();
        readonly List<LootSave> pickups = new List<LootSave>();
        public IReadOnlyList<LootSave> Loot => loot.AsReadOnly();
        /// <summary>Every find picked up on this outing, one entry per copy, in the order it was picked up.</summary>
        public IReadOnlyList<LootSave> Pickups => pickups.AsReadOnly();
        public int LootValue { get; private set; }
        public bool Returning { get; private set; }
        /// <summary>The last outing ended in deep water (not the prologue's dips); read by the shop on the way home.</summary>
        public bool LastOutingDrowned { get; private set; }
        /// <summary>
        /// How the last outing ended, for the player (<see cref="DefeatLoot.Notice"/> after a defeat: what came home of
        /// the finds and coins); set just before the outing is handed back to the game.
        /// </summary>
        public string LastOutingNotice { get; private set; }
        public bool Running => workshop.Model != null && workshop.Model.IsAway && !Returning;
        public int Impacts { get; private set; }
        public WorldLoot FocusedLoot { get; private set; }
        /// <summary>The usable thing under the crosshair within reach (chest, oddity…), only when no find is focused.</summary>
        public IInteractable FocusedInteractable { get; private set; }
        /// <summary>The focused interactable when it is a chest.</summary>
        public TreasureChest FocusedChest => FocusedInteractable as TreasureChest;
        /// <summary>Coins picked up on this outing; credited to the wallet on the way home (part lost on defeat).</summary>
        public int Coins { get; private set; }
        /// <summary>Raised for each coin picked up: its value and colour.</summary>
        public event Action<int, Color> CoinsCollected;
        int coinStreak;
        float lastCoinTime = -10;
        public string Notice { get; private set; }
        /// <summary>How to use the special item in the hand (lines, bottom left of the HUD), or null with nothing in it.</summary>
        public string HeldItemHint { get; set; }
        public float NoticeUntil { get; private set; }
        /// <summary>Raised for each item picked up.</summary>
        public event Action<LootItem> Collected;
        public event Action<Vector3> PlayerLaunched;
        /// <summary>Every card landing: the copy and what it hit (the tutorial watches its bush).</summary>
        public event Action<CardCopy, Collider, Vector3> Impacted;
        /// <summary>The same impact, with the card's definition (its face: name, category line).</summary>
        public event Action<CardCopy, CardDefinition, Collider, Vector3> ImpactedBy;
        /// <summary>The Return card was used in the cave prologue and the screen is dark: the tutorial takes the player on.</summary>
        public event Action PrologueReturned;
        /// <summary>The cave prologue runs instead of an outing to the valley.</summary>
        public bool InPrologue { get; private set; }
        /// <summary>A place far below the valley's floor (the god's mountains): falling under the kill height is not death there.</summary>
        public bool IgnoreKillHeight { get; set; }
        /// <summary>Where a fall into the prologue's water puts the player back when no shores are listed below.</summary>
        public Transform prologueShore;
        /// <summary>Safe spots on both banks of the prologue's water: a fall returns the player to the nearest one.</summary>
        public Transform[] prologueShores = new Transform[0];
        /// <summary>The cave's roots and water: searched instead of the valley's while the prologue runs.</summary>
        public WorldObstacle[] prologueObstacles = new WorldObstacle[0];
        /// <summary>The cave's creatures (mushrooms without trophies): spawned instead of the valley's while the prologue runs.</summary>
        public WorldCreature[] prologueCreatures = new WorldCreature[0];
        /// <summary>The creatures of the place the player is in: the cave's during the prologue, the valley's otherwise.</summary>
        public IReadOnlyList<WorldCreature> ActiveCreatures => InPrologue ? (IReadOnlyList<WorldCreature>)prologueCreatures : creatures;
        /// <summary>The player's side (cards, hazards, allies) hit, knocked down or froze a creature (at most every quarter second per creature).</summary>
        public event Action<WorldCreature> CreatureAttackedByPlayer;
        /// <summary>A creature died (any cause). The game loop notes the first slain Queen (the ant compass opens).</summary>
        public event Action<WorldCreature> CreatureDied;
        public void ReportCreatureDied(WorldCreature creature) => CreatureDied?.Invoke(creature);

        /// <summary>
        /// The player's side attacked <paramref name="victim"/> (<paramref name="by"/>: null for cards and hazards, or an
        /// ally): every creature around may notice it and stand up for its kin (<see cref="WorldCreature.WitnessKinAttacked"/>).
        /// </summary>
        public void ReportPlayerAttack(WorldCreature victim, ICombatant by)
        {
            if (!victim) return;
            var around = ActiveCreatures;
            for (int i = 0; i < around.Count; i++)
            {
                var witness = around[i];
                if (witness && witness != victim) witness.WitnessKinAttacked(victim, by);
            }
            CreatureAttackedByPlayer?.Invoke(victim);
        }

        /// <summary>The world of the loaded game scene: for loose things that knock, break and bend grass without a reference to it.</summary>
        public static ExpeditionWorld Active { get; private set; }

        void Awake()
        {
            Active = this;
            workshop.Departed += BeginOuting;
            // Walking into loose things shoves them; creatures are not shoved (they stand their ground and answer for themselves).
            if (motor)
            {
                motor.PushFilter = PropPhysics.IsLoose;
                motor.Bumped += WakeBumped;
            }
            if (vitals) vitals.Changed += NoteHurt;
        }

        // Walking into a dormant prop light enough to be shoved makes it a real body; the same step then shoves it.
        void WakeBumped(Rigidbody bumped, Vector3 point, Vector3 velocity)
        {
            if (Running && bumped.isKinematic && bumped.mass <= motor.pushMaxMass && velocity.sqrMagnitude > .25f) PropPhysics.Ready(bumped);
        }
        void OnDestroy()
        {
            if (Active == this) Active = null;
            if (motor) motor.Bumped -= WakeBumped;
            if (vitals) vitals.Changed -= NoteHurt;
            if (workshop) workshop.Departed -= BeginOuting;
        }

        public void BeginOuting()
        {
            InPrologue = false;
            Returning = false;
            LastOutingDrowned = false;
            LastOutingForgiven = false;
            noticeHeldUntil = 0;
            outingSeed = workshop.Model.Current != null ? workshop.Model.Current.Seed : workshop.Model.Journeys * 1637;
            Impacts = 0;
            LootValue = 0;
            Coins = 0;
            loot.Clear();
            pickups.Clear();
            ClearCardEffects();
            foreach (Transform child in spawnedObjects) Destroy(child.gameObject);
            Pose start;
            if (activeWorld != null) activeWorld.EndOuting();
            activeWorld = ChosenWorld;
            if (activeWorld != null) start = activeWorld.BeginOuting(this);
            else
            {
                start = new Pose(departurePose.position, departurePose.rotation);
                var random = new System.Random(workshop.Model.Journeys * 1637);
                foreach (var obstacle in obstacles) obstacle.ResetForOuting();
                foreach (var find in finds) find.ResetForOuting(random);
                foreach (var prop in props) prop.ResetForOuting();
                foreach (var creature in creatures) creature.ResetForOuting(random);
            }
            vitals.Restore();
            motor.Teleport(start.position, start.rotation);
            thrower.ResetSelection();
            control.CaptureCursor();
            hud.canvas.enabled = true;
            hud.BeginOuting();
            hand.Deal();
            ShedDummies();
            if (time) time.ResetTime();
            if (sfx) sfx.listener = viewCamera.transform;
            if (sfx && cues) sfx.Loop(this, cues.ambience, viewCamera.transform.position);
            OutingBegan?.Invoke();
        }

        void Update()
        {
            FocusedLoot = null;
            FocusedInteractable = null;
            if (!Running) return;
            TickFirsts();
            if (Time.time >= nextPropTick)
            {
                nextPropTick = Time.time + .25f;
                PropPhysics.Tick(motor.transform.position, .25f);
            }
            if (sfx && cues && !InPrologue) sfx.Loop(this, cues.ambience, viewCamera.transform.position);
            if (!IgnoreKillHeight && motor.transform.position.y < settings.killHeight) { vitals.Hurt(vitals.CapacityHalfHearts, Vector3.zero, null); return; }
            if (control.GameplayActive) FocusedLoot = FindFocusedLoot();
            if (FocusedLoot) FocusedLoot.SetFocused(true);
            else if (control.GameplayActive) FocusedInteractable = FindInteractable(viewCamera.transform);
            FocusedInteractable?.SetFocused(true);
        }

        float nextPropTick;
        WorldLoot FindFocusedLoot()
        {
            var eye = viewCamera.transform;
            // Generous aim assist: a fat sphere cast, then the closest loot to the crosshair ray.
            var hits = Physics.SphereCastAll(eye.position, .35f, eye.forward, settings.interactionReach, ~(1 << 2), QueryTriggerInteraction.Ignore);
            WorldLoot best = null;
            float bestScore = float.MaxValue;
            foreach (var hit in hits)
            {
                var item = hit.collider.GetComponentInParent<WorldLoot>();
                if (!item || !item.Available) continue;
                Vector3 toItem = item.transform.position - eye.position;
                // Only a find in plain sight: nothing solid between the eye and the middle of it.
                Vector3 toMiddle = hit.collider.bounds.center - eye.position;
                if (Physics.Raycast(eye.position, toMiddle.normalized, out var blocker, Mathf.Max(0, toMiddle.magnitude - .05f), ~(1 << 2), QueryTriggerInteraction.Ignore)
                    && !blocker.collider.transform.IsChildOf(item.transform)) continue;
                float score = Vector3.Cross(eye.forward, toItem).magnitude + toItem.magnitude * .05f;
                if (score < bestScore) { bestScore = score; best = item; }
            }
            return best;
        }

        /// <summary>
        /// The usable thing under the crosshair: the first solid thing a thin cast from <paramref name="eye"/> meets
        /// within reach must belong to an <see cref="IInteractable"/> that can be used now.
        /// </summary>
        public IInteractable FindInteractable(Transform eye)
        {
            if (!eye || !settings) return null;
            if (!Physics.SphereCast(eye.position, .12f, eye.forward, out var hit, settings.interactionReach + .4f, ~(1 << 2), QueryTriggerInteraction.Ignore))
                return null;
            var target = hit.collider.GetComponentInParent<IInteractable>();
            return target != null && !(target is UnityEngine.Object gone && !gone) && target.CanInteract ? target : null;
        }

        /// <summary>E: picks up the focused find, or uses the focused interactable (opens a chest, answers a phone…).</summary>
        public bool TryPickUpFocused()
        {
            if (FocusedLoot) return FocusedLoot.PickUp(viewCamera.transform);
            var target = FocusedInteractable;
            return target != null && !(target is UnityEngine.Object gone && !gone) && target.CanInteract && target.Interact();
        }

        /// <summary>Raised once an outing (not the cave prologue) has begun: the player is in place, the hand dealt.</summary>
        public event Action OutingBegan;

        /// <summary>
        /// Leaky pocket: up to <paramref name="amount"/> outing coins fall out of the purse (they lie on the ground as
        /// <see cref="WorldCoin"/>s and can be picked up again). Returns how many actually fell.
        /// </summary>
        public int LoseCoins(int amount)
        {
            if (!Running || amount <= 0 || Coins <= 0) return 0;
            int lost = Mathf.Min(amount, Coins);
            Coins -= lost;
            return lost;
        }

        /// <summary>Adds coins to this outing's purse (a chest's coin reaching the bag).</summary>
        public void CollectCoins(int amount, Color colour)
        {
            if (!Running || amount <= 0) return;
            Coins = checked(Coins + amount);
            CoinsArrived(amount, colour);
        }

        /// <summary>
        /// Coins straight into the player's balance (the phone's winnings): shown on the HUD at once and never lost on a
        /// defeat, with the same sound and line as coins reaching the bag.
        /// </summary>
        public void CreditCoins(int amount, Color colour)
        {
            if (!Running || amount <= 0) return;
            workshop.Model.Wallet.Credit(amount);
            CoinsArrived(amount, colour);
        }

        void CoinsArrived(int amount, Color colour)
        {
            coinStreak = Time.time - lastCoinTime < .35f ? coinStreak + 1 : 0;
            lastCoinTime = Time.time;
            Play(cues ? cues.coinPickup : null, null, 1, 1 + Mathf.Min(coinStreak, 14) * .035f);
            CoinsCollected?.Invoke(amount, colour);
        }

        /// <summary>Credits one copy of the item to this outing's bag.</summary>
        public void Collect(LootItem item)
        {
            if (!Running || !item) return;
            if (lootCatalog && !lootCatalog.Contains(item))
                Debug.LogError($"Picked up '{item.name}', which is not in the loot catalogue: the shop will refuse this outing's delivery.", item);
            var entry = loot.Find(x => x.id == item.id);
            if (entry == null) loot.Add(new LootSave { id = item.id, name = item.displayName, value = item.price, count = 1 });
            else entry.count++;
            pickups.Add(new LootSave { id = item.id, name = item.displayName, value = item.price, count = 1 });
            LootValue += item.price;
            Play(cues ? cues.pickup : null);
            Collected?.Invoke(item);
        }

        /// <summary>A drop of <paramref name="item"/> at <paramref name="position"/>, alive until the outing ends.</summary>
        public WorldLoot SpawnLoot(LootItem item, Vector3 position)
        {
            if (!item) return null;
            if (!lootDrop)
            {
                Debug.LogError("ExpeditionWorld: assign the loot drop prefab.", this);
                return null;
            }
            var drop = Instantiate(lootDrop, position, Quaternion.identity, spawnedObjects);
            drop.world = this;
            drop.Setup(item);
            return drop;
        }

        public void Announce(string text, float seconds = 3)
        {
            // A once-per-game line holds its time: a passing notice does not replace it.
            if (Time.time < noticeHeldUntil && text != Notice) return;
            Notice = text; NoticeUntil = Time.time + seconds;
        }

        /// <summary>A notice no other replaces for <paramref name="seconds"/> (the once-per-game lines of the outings).</summary>
        public void AnnounceHeld(string text, float seconds)
        {
            Notice = text; NoticeUntil = Time.time + seconds;
            noticeHeldUntil = NoticeUntil;
        }
        float noticeHeldUntil;

        // ---------- presentation helpers ----------

        public AudioSource Play(SfxCue cue, Vector3? position = null, float volume = 1, float pitch = 1)
            => sfx && cue ? sfx.Play(cue, position, volume, pitch) : null;

        /// <summary>A sound in a managed mix bus (creatures): rationed by priority so a crowd never becomes a din.</summary>
        public AudioSource PlayIn(SfxBus bus, UnityEngine.Object owner, float priority, SfxCue cue, Vector3 position, float volume = 1, float pitch = 1,
            UnityEngine.Object group = null, int groupVoices = 0, float muffle = 0)
            => sfx && cue ? sfx.Play(cue, position, bus, owner, priority, volume, pitch, group, groupVoices, muffle) : null;

        public VfxBurst Spawn(VfxBurst prefab, Vector3 position, Quaternion rotation, Color tint, float scale = 1)
            => VfxBurst.Spawn(prefab, position, rotation, spawnedObjects, tint, scale);

        public Texture Artwork(CardCopy card)
        {
            var sprite = card.IsReturn ? workshop.config.returnArtwork : workshop.config.Find(card.Spec.Id)?.artwork;
            return sprite ? sprite.texture : null;
        }

        public Color Accent(CardCopy card)
        {
            if (card == null || card.IsReturn) return new Color(1f, .82f, .35f);
            var definition = workshop.config.Find(card.Spec.Id);
            return definition ? definition.accent : Color.white;
        }

        /// <summary>
        /// Throws a card from the hand. A card whose one throw releases several (<see cref="ICardVolley"/>: Веер) flies as
        /// a volley: every card an ordinary projectile of the same copy; the one along the throw is returned
        /// (<see cref="CardProjectile.Volley"/> lists them all).
        /// </summary>
        public CardProjectile Launch(CardCopy card, Vector3 position, Vector3 velocity, CardView source, Pose? handPose)
        {
            var definition = card != null && !card.IsReturn && workshop && workshop.config ? workshop.config.Find(card.Spec.Id) : null;
            if (definition && definition.effectAsset is ICardVolley volley)
                return LaunchVolley(volley, card, definition, position, velocity, source, handPose);
            return LaunchOne(card, position, velocity, source, handPose);
        }

        CardProjectile LaunchOne(CardCopy card, Vector3 position, Vector3 velocity, CardView source, Pose? handPose)
        {
            var projectile = Instantiate(projectilePrefab, position, Quaternion.LookRotation(velocity.normalized), spawnedObjects);
            projectile.Launch(this, card, source, velocity, handPose);
            return projectile;
        }

        readonly Vector3[] volleyVelocities = new Vector3[16];
        readonly float[] volleyRolls = new float[16];

        /// <summary>
        /// One throw, several cards (Веер): each flies its own way from the same point, showing the same copy; for the
        /// first moment they spread out of the hand like a hand of cards fanned open. The middle and the two outer ones
        /// flutter, the rest fly silent (the effect layers the throw itself).
        /// </summary>
        CardProjectile LaunchVolley(ICardVolley volley, CardCopy card, CardDefinition definition, Vector3 position, Vector3 velocity,
            CardView source, Pose? handPose)
        {
            System.Array.Clear(volleyRolls, 0, volleyRolls.Length);
            int count = Mathf.Clamp(volley.Volley(new CardFlightLaunch(this, card, definition, position, velocity), volleyVelocities, volleyRolls,
                out int centre), 1, volleyVelocities.Length);
            centre = Mathf.Clamp(centre, 0, count - 1);
            var shared = new CardVolley(count);
            var eye = viewCamera ? viewCamera.transform : null;
            float width = hand ? hand.cardWidth : .07f;
            CardProjectile main = null;
            for (int i = 0; i < count; i++)
            {
                Pose? pose = handPose;
                if (handPose.HasValue && eye)
                {
                    float roll = volleyRolls[i];
                    // Spread about a point below the hand: a card leaning right moves right.
                    pose = new Pose(handPose.Value.position - eye.right * (Mathf.Sin(roll * Mathf.Deg2Rad) * width * 1.4f),
                        Quaternion.AngleAxis(roll, eye.forward) * handPose.Value.rotation);
                }
                var projectile = LaunchOne(card, position, volleyVelocities[i], source, pose);
                projectile.JoinVolley(shared, i == centre ? 1 : i == 0 || i == count - 1 ? .5f : 0);
                if (i == centre) main = projectile;
            }
            volley.Launched(this, shared.Cards);
            return main;
        }

        public CardDebris SpawnDebris(CardView source, Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 spin, float seconds)
        {
            if (!debrisPrefab) return null;
            var debris = Instantiate(debrisPrefab, position, rotation, spawnedObjects);
            debris.view.CopyFrom(source);
            debris.view.transform.localScale = source.transform.lossyScale;
            debris.Fling(this, velocity, spin, seconds);
            return debris;
        }

        public void SpawnStuckCard(CardView source, Vector3 position, Quaternion rotation, Transform target, Color colour)
        {
            if (!debrisPrefab) return;
            var debris = Instantiate(debrisPrefab, position, rotation, spawnedObjects);
            debris.view.CopyFrom(source);
            debris.view.transform.localScale = source.transform.lossyScale;
            debris.Stick(this, target, 3.5f, .45f, colour, vfx ? vfx.cardBurn : null);
        }

        public WorldObstacle ObstacleNear(Vector3 point, float radius, ObstacleKind kind)
        {
            foreach (var obstacle in InPrologue ? (IEnumerable<WorldObstacle>)prologueObstacles : obstacles)
                if (obstacle.kind == kind && obstacle.DistanceTo(point) <= radius) return obstacle;
            return null;
        }

        // ---------- impacts ----------

        public void ApplyImpact(CardCopy copy, CardDefinition definition, Collider target, Vector3 point, Vector3 normal, Vector3 velocity,
            Vector3? throwOrigin = null)
        {
            if (!Running || !definition) return;
            // A batter (the rooster) knocks some cards away in a fight: they do nothing (WorldCreature.Tricks.cs).
            var struck = target ? target.GetComponentInParent<WorldCreature>() : null;
            if (struck && struck.TryDeflectCard(point)) return;
            Impacts++;
            var context = new ImpactContext(this, copy, definition, target, point, normal, velocity, throwOrigin);
            if (definition.effectAsset is CardEffect effect)
            {
                effect.Apply(context);
                // A card that strikes also knocks the loose thing it hit (a crate, a pot, a chest) along its flight.
                // A fixed thing that breaks (a fence) takes the same blow.
                float boost = PropPhysics.LevelBoost(context.Level);
                if (effect.BodyNudge > 0 && target
                    && !PropPhysics.Nudge(target.attachedRigidbody, point, velocity, effect.BodyNudge * boost, effect.BodyFling, effect.BodyLift, effect.BodySpin * boost, context.Blow))
                    PropPhysics.HitFixed(target, point, velocity, effect.BodyNudge * boost, context.Blow);
            }
            else Debug.LogWarning($"Card '{definition.id}' has no effect asset assigned.", definition);
            Impacted?.Invoke(copy, target, point);
            ImpactedBy?.Invoke(copy, definition, target, point);
        }

        public void OnPlayerLaunched(Vector3 push)
        {
            if (feel) { feel.PunchFov(55); feel.Kick(new Vector3(18, 0, 0)); feel.AddTrauma(.2f); }
            Play(cues ? cues.launch : null);
            PlayerLaunched?.Invoke(push);
        }

        // ---------- return and defeat ----------

        public void ReturnToShop(bool defeated) => ReturnToShop(defeated, false);

        // The outing's seed (the deck's, set on departure): a defeat draws the finds it keeps from it.
        int outingSeed;

        /// <summary>Deep water: no damage over time, the player drowns at once — then the drowning plays out (Sink).</summary>
        public void Drown()
        {
            if (InPrologue)
            {
                // The prologue has no death: a short dip into the dark and back on the nearest shore.
                if (!shoreTrip) StartCoroutine(BackToShore());
                return;
            }
            // Lost at once, as ever: no hit can stop it. The hearts go out one by one while the body sinks (Sink).
            if (!Running || vitals.HalfHearts == 0 || vitals.Immortal) return;
            ReturnToShop(true, true);
        }

        bool shoreTrip;

        IEnumerator BackToShore()
        {
            shoreTrip = true;
            thrower.Cancel();
            control.SetBlocked(this, true);
            Play(cues ? cues.drownSplash : null);
            if (fade) yield return fade.FadeTo(1, .25f);
            var shore = NearestShore(motor.transform.position);
            if (shore) motor.Teleport(shore.position, shore.rotation);
            yield return new WaitForSecondsRealtime(.15f);
            control.SetBlocked(this, false);
            if (fade) yield return fade.FadeTo(0, .35f);
            shoreTrip = false;
        }

        /// <summary>The listed prologue shore closest to the point (on the ground plane), or the single fallback.</summary>
        public Transform NearestShore(Vector3 point)
        {
            Transform best = null;
            float bestDistance = float.MaxValue;
            foreach (var shore in prologueShores)
            {
                if (!shore) continue;
                Vector3 offset = shore.position - point;
                offset.y = 0;
                if (offset.sqrMagnitude < bestDistance) { bestDistance = offset.sqrMagnitude; best = shore; }
            }
            return best ? best : prologueShore;
        }

        /// <summary>
        /// The cave prologue (board, «Туториал», 01–04): the outing the tutorial runs itself, starting at its own spot,
        /// with an empty hand the tutorial fills. No loot, no Return card, no death.
        /// </summary>
        public void BeginPrologue(Transform start)
        {
            InPrologue = true;
            Returning = false;
            LastOutingDrowned = false;
            Impacts = 0;
            LootValue = 0;
            Coins = 0;
            loot.Clear();
            pickups.Clear();
            ClearCardEffects();
            foreach (Transform child in spawnedObjects) Destroy(child.gameObject);
            foreach (var obstacle in prologueObstacles) obstacle.ResetForOuting();
            // spawned like the valley's: each one at a random spot of its own
            var random = new System.Random(Environment.TickCount);
            foreach (var creature in prologueCreatures) if (creature) creature.ResetForOuting(random);
            vitals.Restore();
            motor.Teleport(start.position, start.rotation);
            thrower.ResetSelection();
            control.CaptureCursor();
            hud.canvas.enabled = true;
            hud.BeginOuting();
            hand.Deal();
            if (time) time.ResetTime();
        }

        /// <summary>Ends the prologue on the spot (the screen is already dark): clears it and moves the player to the shop.</summary>
        public void EndPrologue()
        {
            if (!InPrologue) return;
            workshop.Model.Current?.Defeat();
            thrower.Cancel();
            ClearCardEffects();
            hand.Hide();
            hud.canvas.enabled = false;
            motor.Teleport(shopPose.position, shopPose.rotation);
            vitals.Restore();
            if (sfx) sfx.StopLoop(this);
            control.SetBlocked(this, false);
            Returning = false;
            InPrologue = false;
        }

        void ReturnToShop(bool defeated, bool drowned)
        {
            if (!Running) return;
            // The prologue has no defeat; its Return card (from the goblin) ends the cave instead of an outing.
            if (InPrologue && defeated) return;
            if (!defeated && !workshop.Model.Current.ReturnHome()) return;
            if (defeated) workshop.Model.Current.Defeat();
            Returning = true;
            LastOutingDrowned = drowned && !InPrologue;
            thrower.Cancel();
            // Drowning keeps the mouse: the player can still look around while sinking; the body is held by Sink.
            if (!drowned) control.SetBlocked(this, true);
            StartCoroutine(InPrologue ? PrologueReturn() : ReturnTransition(defeated, drowned));
        }

        /// <summary>The cave's Return card: the same fling and dark as at the end of an outing, then the tutorial moves on.</summary>
        IEnumerator PrologueReturn()
        {
            yield return FlingReturnCard();
            hand.Hide();
            if (fade) yield return fade.FadeTo(1, settings.returnFadeSeconds);
            if (time) time.ResetTime();
            if (!InPrologue) yield break;
            Returning = false;
            PrologueReturned?.Invoke();
        }

        /// <summary>The Return card is flung skyward and bursts.</summary>
        IEnumerator FlingReturnCard()
        {
            var eye = viewCamera.transform;
            if (hand.Take(-1, out var pose, out var view))
                SpawnDebris(view, pose.position, pose.rotation, eye.forward * 4 + Vector3.up * 9, new Vector3(0, 0, 900), .7f);
            Play(cues ? cues.returnCard : null);
            if (feel) { feel.Kick(new Vector3(-35, 0, 0)); feel.PunchFov(30); }
            yield return new WaitForSecondsRealtime(.3f);
            Spawn(vfx ? vfx.returnPoof : null, eye.position + eye.forward * 2.5f + Vector3.up * 1.5f, Quaternion.identity, new Color(1f, .82f, .35f));
        }

        // The drowning, seen through: the water closes over, the player breathes out a gush of bubbles, the hearts go out
        // in beats (a heart a beat, at most DrownBeats beats) with a hurt sound, a kick and a gasp of bubbles each, and
        // the view sinks into the dark. Timings are here, not in the settings asset, so they can be tuned by feel.
        // The body goes under fast (the eyes below the surface within about a second), then drifts down slowly.
        const float DrownFirstBeat = .7f, DrownBeatEvery = .6f, DrownAfterLastBeat = .7f, DrownSinkFast = 3f, DrownSinkSlow = .35f, DrownSinkDepth = 2.6f;
        const int DrownBeats = 5;

        DrowningOverlay drowningView;

        /// <summary>The drowning's beats for these hearts: how many, and how many half hearts each takes.</summary>
        public static (int beats, int each) DrownBeatsFor(int halfHearts)
        {
            int beats = Mathf.Clamp(Mathf.CeilToInt(halfHearts / 2f), 1, DrownBeats);
            return (beats, Mathf.Max(1, Mathf.CeilToInt(halfHearts / (float)beats)));
        }

        /// <summary>How long the drowning plays before the return, s, for these hearts.</summary>
        public static float DrownSeconds(int halfHearts) => DrownFirstBeat + (DrownBeatsFor(halfHearts).beats - 1) * DrownBeatEvery + DrownAfterLastBeat;

        /// <summary>The body sinks and the player drowns, beat by beat, into the dark; the mouse still looks around.</summary>
        IEnumerator Sink()
        {
            if (motor.ExternallyControlled) motor.RevokeExternalControl();
            bool sinking = motor.TryClaimExternalControl(this);
            Play(cues ? cues.drownSplash : null);
            var (beats, each) = DrownBeatsFor(vitals.HalfHearts);
            float total = DrownSeconds(vitals.HalfHearts);
            if (!drowningView && hud) drowningView = DrowningOverlay.Ensure(hud.canvas);
            if (drowningView) drowningView.Submerge(total);
            // The cards slip out of the hand and fly off, carried along with the view.
            hand.ScatterAll(settings.drownCardsSpeed, 1.2f, viewCamera.transform);
            float time = 0, nextBeat = DrownFirstBeat;
            int beat = 0;
            float startY = motor.transform.position.y;
            var controller = motor.characterController;
            bool controllerWasOn = controller && controller.enabled;
            if (sinking && controller) controller.enabled = false;
            float start = fade ? fade.Amount : 0;
            while (time < total)
            {
                time += Time.unscaledDeltaTime;
                if (beat < beats && time >= nextBeat)
                {
                    beat++;
                    nextBeat += DrownBeatEvery;
                    vitals.DrownBeat(each, beat == beats);
                    if (drowningView) drowningView.Burst(7 + beat * 2, 1.3f);
                }
                // Dimmer with every beat, black at the end.
                float k = Mathf.Clamp01(time / total);
                float dark = Mathf.Max(k * k * .9f, beats > 0 ? (float)beat / beats * .75f : 0);
                if (time >= total - DrownAfterLastBeat * .6f) dark = Mathf.Lerp(dark, 1, Mathf.Clamp01((time - (total - DrownAfterLastBeat * .6f)) / (DrownAfterLastBeat * .6f)));
                if (fade) fade.Set(Mathf.Max(start, dark), settings.drownColour);
                if (sinking && motor.ExternalOwner == (IExternalMotorControl)this)
                {
                    // The body goes under a fixed depth whatever the bed: knee-deep water still swallows the player whole.
                    // The collider is off so the shallow ground does not stop the fall; the murk hides what is passed.
                    float sunk = startY - motor.transform.position.y;
                    float step = Mathf.Min(Mathf.Lerp(DrownSinkFast, DrownSinkSlow, Mathf.Clamp01(time / 1.1f)) * Time.unscaledDeltaTime, DrownSinkDepth - sunk);
                    if (step > 0) motor.transform.position += Vector3.down * step;
                }
                yield return null;
            }
            if (controller) controller.enabled = controllerWasOn;
            // Whatever the beats left, the drowning took it all.
            if (vitals.HalfHearts > 0) vitals.DrownBeat(vitals.HalfHearts, true);
            if (fade) fade.Set(1, settings.drownColour);
            if (drowningView) drowningView.Clear();
        }

        Vector3 IExternalMotorControl.OnControlRevoked() => Vector3.zero;

        IEnumerator ReturnTransition(bool defeated, bool drowned)
        {
            if (drowned) { yield return Sink(); control.SetBlocked(this, true); }
            else if (defeated)
            {
                if (time) time.SlowMotion(.9f, .25f, .2f);
                if (feel) { feel.AddTrauma(.6f); feel.Kick(new Vector3(40, 0, 25)); }
                yield return new WaitForSecondsRealtime(.75f);
            }
            // The Return card is flung skyward and bursts — then the screen goes dark.
            else yield return FlingReturnCard();
            hand.Hide();
            if (fade && !drowned) yield return fade.FadeTo(1, settings.returnFadeSeconds);
            else if (fade) fade.Set(1, settings.drownColour);
            // A beat of black before the shop: never tear down the outing in the frame that finished the sinking.
            if (drowned) yield return new WaitForSecondsRealtime(.2f);
            if (time) time.ResetTime();
            if (sfx) sfx.StopLoop(this);

            // The game's first drowning costs nothing: every find and coin comes home (the prologue's dips never get here).
            bool forgiven = defeated && ForgiveDrowning(drowned);
            LastOutingForgiven = forgiven;
            bool losing = defeated && !forgiven;
            // The purse goes into the wallet; a defeat costs the same share as the finds.
            int coinsKept = losing ? DefeatLoot.KeptCoins(Coins, settings.defeatLootLoss) : Coins;
            if (coinsKept > 0) workshop.Model.Wallet.Credit(coinsKept);
            string coinNote = Coins > 0 ? $" Монет: +{coinsKept}." : "";
            int coinsCarried = Coins;
            Coins = 0;
            // A defeat keeps ceil(half) of the whole bag, single copies drawn at random from the outing's seed.
            var retained = losing
                ? DefeatLoot.Keep(loot, settings.defeatLootLoss, DefeatLoot.RandomFor(outingSeed))
                : loot.ConvertAll(entry => new LootSave { id = entry.id, name = entry.name, count = entry.count, value = entry.value });
            int total = 0, kept = 0;
            foreach (var entry in loot) total += entry.count;
            foreach (var entry in retained) kept += entry.count;
            LastOutingNotice = defeated ? DefeatLoot.Notice(drowned, kept, total, coinsKept, coinsCarried, forgiven)
                : $"Вы дома. В запас лавки добавлено: {kept}.{coinNote}";
            // Nothing a card made outlives the outing: objects, zones, statuses, the player's modifiers.
            ClearCardEffects();
            motor.Teleport(shopPose.position, shopPose.rotation);
            activeWorld?.EndOuting();
            activeWorld = null;
            vitals.Restore();
            control.SetBlocked(this, false);
            hud.canvas.enabled = false;
            Returning = false;
            // Complete only after local cleanup: the integration callback disables this world root.
            workshop.CompleteOuting(LastOutingNotice, retained, defeated);
            if (fade) fade.StartCoroutine(fade.FadeTo(0, settings.arriveFadeSeconds));
        }
    }
}
