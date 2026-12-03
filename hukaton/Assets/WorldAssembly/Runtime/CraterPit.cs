using System;
using System.Collections;
using System.Collections.Generic;
using Hakaton.Decks;
using Hakaton.Expeditions;
using Hakaton.Expeditions.Cards;
using Hakaton.Feel;
using UnityEngine;

namespace Hakaton.WorldAssembly.Unity
{
    /// <summary>What a crater pit does once its prize is in reach (one per pit, from the seed).</summary>
    public enum PitTwist
    {
        /// <summary>Taking the prize: the dead dig out from under the standing stones and the gravestones.</summary>
        Ambush,
        /// <summary>Nothing at all: the pit only looked like a trap.</summary>
        Silence,
        /// <summary>The four stones carry the four elements; the lit one gives a second find to a card of its element.</summary>
        Elements,
        /// <summary>Taking the prize wakes a ghost no card kills: it follows the prize up to the rim and lets go there.</summary>
        Cursed,
        /// <summary>Taking the prize: lightning runs between the stones, a few waves of random lines, each shown a moment before.</summary>
        Lightning,
        /// <summary>Taking the prize: the rim's boulders come loose and roll down into the pit.</summary>
        Landslide
    }

    /// <summary>
    /// A crater landmark's pit (Kayospace, the board of the endless world: «ямы»). Rule one: the prize at the bottom is
    /// always there (the streamer puts the crater's find-hard or crystal on its first find spot, near the bottom).
    /// The pit adds one twist, picked from the seed (<see cref="PitTwist"/>). It works with what the chunk scene
    /// already stands there: the four tall marked stones round the bottom, the two gravestones, the boulders of the
    /// rim. The pit's chunks are merged meshes; a stone is cut out of its merged look before it moves.
    /// The streamer remembers a pit that went off (<see cref="Save"/>): it does not go off twice.
    /// </summary>
    public sealed class CraterPit : MonoBehaviour
    {
        public enum Element { Fire, Water, Air, Earth }

        [Serializable]
        public struct Save
        {
            public bool sprung;
            /// <summary>Element stones: the lit stone got its card.</summary>
            public bool solved;
            /// <summary>Element stones: the find the stone gave is still lying there.</summary>
            public bool bonusLeft;
        }

        // ---------- tuning (constants: values the open editor would not refresh on a live component) ----------

        /// <summary>How far round the prize the pit's stones are looked for (stones stand 4.2 m from the bottom, the prize 3 m).</summary>
        const float StoneSearch = 8.5f;
        /// <summary>The rim (the crater is 12.4 m across to its ridge at 12.6): the ghost lets go past it.</summary>
        const float RimRadius = 12.6f;
        /// <summary>Ambush: the stones shake this long before the dead come out; the next stone starts this much later.</summary>
        const float AmbushShake = 1.1f, AmbushStagger = .45f;
        /// <summary>Lightning: telegraph, waves, pause between waves, how near a line hurts, damage in ½ hearts.</summary>
        const float BoltWarn = .85f, BoltGap = .7f, BoltReach = .9f;
        const int BoltWaves = 4, BoltDamage = 2;
        /// <summary>Landslide: rumble before the first boulder, gap between boulders, rolling damage in ½ hearts.</summary>
        const float SlideWarn = .9f, SlideStagger = .35f;
        const int SlideDamage = 2;
        /// <summary>Element stones: how close to a stone a card's impact counts as a hit on it.</summary>
        const float GlyphHitReach = 1.1f;

        public static readonly string[] ElementNames = { "огонь", "вода", "воздух", "земля" };

        /// <summary>Which element a card is, by its id (the cards' own lines: fire burns, water soaks, air blows, stone falls).</summary>
        public static Element? ElementOf(string cardId)
        {
            switch (cardId)
            {
                case "fire": case "powder_barrel": return Element.Fire;
                case "water_jet": case "rain_cloud": case "bubble": case "ice": return Element.Water;
                case "fan": case "draft": case "updraft": case "lightning": return Element.Air;
                case "rockfall": case "stone_cube": case "mushroom_trampoline": case "tree_awakening": return Element.Earth;
                default: return null;
            }
        }

        /// <summary>The pit's twist from a roll in [0, 1): the ambush and the element stones most often, silence now and then.</summary>
        public static PitTwist Pick(double roll)
        {
            if (roll < .24) return PitTwist.Ambush;
            if (roll < .42) return PitTwist.Elements;
            if (roll < .58) return PitTwist.Cursed;
            if (roll < .74) return PitTwist.Lightning;
            if (roll < .88) return PitTwist.Landslide;
            return PitTwist.Silence;
        }

        /// <summary>How many of the dead dig out: two in the centre ring, three further out (where the crater has its own guards too).</summary>
        public static int AmbushCount(int ring) => ring >= 1 ? 3 : 2;

        // ---------- set by the streamer ----------

        /// <summary>Tests and cheats: every pit made from now on takes this twist instead of the seed's.</summary>
        public static PitTwist? ForcedTwist;

        public PitTwist Twist { get; private set; }
        /// <summary>The prize at the bottom (rule one); null once taken on an earlier visit.</summary>
        public WorldLoot Prize => prize;
        public bool Armed { get; private set; }
        public bool Sprung { get; private set; }
        public bool Solved { get; private set; }
        public Vector3 Centre { get; private set; }
        /// <summary>The marked stones round the bottom (by angle) and the gravestones; found once the chunks round the pit load.</summary>
        public readonly List<Transform> stones = new List<Transform>();
        public readonly List<Transform> graves = new List<Transform>();
        /// <summary>Element stones: each stone's element, and which one is lit.</summary>
        public readonly List<Element> elements = new List<Element>();
        public int Marked { get; private set; } = -1;
        public WorldCreature Ghost { get; private set; }
        public WorldLoot Bonus { get; private set; }

        ExpeditionWorld world;
        WorldContent content;
        WorldLoot prize;
        int ring;
        uint seed;
        Func<Vector3, float, string, List<Transform>> find;
        Func<string, Vector3, uint, WorldCreature> spawnCreature;
        Func<string, Vector3, uint, WorldLoot> placeLoot;
        readonly List<Renderer> glyphs = new List<Renderer>();
        MaterialPropertyBlock paint;
        static readonly int BaseMap = Shader.PropertyToID("_BaseMap"), BaseColor = Shader.PropertyToID("_BaseColor"), Emission = Shader.PropertyToID("_EmissionColor");
        bool subscribed;

        public void Begin(ExpeditionWorld world, WorldContent content, PitTwist twist, WorldLoot prize, int ring, uint seed, Save? save,
            Func<Vector3, float, string, List<Transform>> find, Func<string, Vector3, uint, WorldCreature> spawnCreature,
            Func<string, Vector3, uint, WorldLoot> placeLoot)
        {
            this.world = world; this.content = content; Twist = twist; this.prize = prize; this.ring = ring; this.seed = seed;
            this.find = find; this.spawnCreature = spawnCreature; this.placeLoot = placeLoot;
            if (save is Save s) { Sprung = s.sprung; Solved = s.solved; }
            // A prize taken on an earlier visit: whatever was going to happen has happened.
            if (!prize) Sprung = true;
            restoreBonus = save is Save b && b.solved && b.bonusLeft;
            prizeAt = prize ? prize.transform.position : transform.position;
        }

        bool restoreBonus;
        Vector3 prizeAt;

        public Save Capture() => new Save { sprung = Sprung, solved = Solved, bonusLeft = Bonus && !Bonus.Taken };

        void OnDestroy()
        {
            if (subscribed && world) world.Impacted -= OnImpact;
            if (Ghost) Destroy(Ghost.gameObject);
        }

        void Update()
        {
            if (!world || !world.Running) return;
            if (!Armed) { TryArm(); return; }
            if (!Sprung && (!prize || prize.Taken))
            {
                Sprung = true;
                Spring();
            }
            if (Twist == PitTwist.Elements) PulseGlyphs();
        }

        // ---------- finding the pit's stones ----------

        void TryArm()
        {
            var tall = find(prizeAt, StoneSearch, "StoneMarkTall");
            // The four stones stand in four chunks: wait for all of them, unless the player is already at the bottom.
            bool near = world.motor && Flat(world.motor.transform.position - prizeAt).magnitude < 9;
            if (tall.Count < 4 && !(near && tall.Count >= 2)) return;
            var sum = Vector3.zero;
            foreach (var t in tall) sum += t.position;
            Centre = sum / tall.Count;
            // By angle round the bottom, so that the seed lays the elements the same way every visit.
            tall.Sort((a, b) => Angle(a.position).CompareTo(Angle(b.position)));
            stones.AddRange(tall);
            graves.AddRange(find(Centre, 11, "Gravestone"));
            Armed = true;
            if (Twist == PitTwist.Elements) LayElements();
        }

        float Angle(Vector3 p) => Mathf.Atan2(p.z - Centre.z, p.x - Centre.x);

        // ---------- the twist ----------

        void Spring()
        {
            switch (Twist)
            {
                case PitTwist.Ambush: StartCoroutine(Ambush()); break;
                case PitTwist.Cursed: Curse(); break;
                case PitTwist.Lightning: StartCoroutine(Bolts()); break;
                case PitTwist.Landslide: StartCoroutine(Landslide()); break;
                // Silence: nothing. The element stones do not care about the prize.
            }
        }

        Vector3 Player => world.motor ? world.motor.transform.position : Centre;

        static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

        uint Roll(int salt) => Hash32(seed, (uint)salt);

        static uint Hash32(uint a, uint b)
        {
            uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u;
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
            return h;
        }

        void Dust(Vector3 at, float scale)
        {
            if (world.vfx) VfxBurst.Spawn(world.vfx.dustPuff, at, Quaternion.identity, null, new Color(.55f, .48f, .38f), scale);
        }

        void Shake(float trauma)
        {
            if (world.feel) world.feel.AddTrauma(trauma);
        }

        // Ambush: the stones farthest from the player first (the player sees them come), never one under their feet.
        IEnumerator Ambush()
        {
            var spots = new List<Transform>();
            foreach (var s in stones) if (s) spots.Add(s);
            foreach (var g in graves) if (g) spots.Add(g);
            var player = Player;
            spots.RemoveAll(s => Flat(s.position - player).magnitude < 3.2f);
            spots.Sort((a, b) => Flat(b.position - player).sqrMagnitude.CompareTo(Flat(a.position - player).sqrMagnitude));
            int count = Mathf.Min(AmbushCount(ring), spots.Count);
            world.Play(content.pitRumble, Centre);
            Shake(.25f);
            for (int i = 0; i < count; i++)
            {
                StartCoroutine(DigOut(spots[i], i));
                yield return new WaitForSeconds(AmbushStagger);
            }
        }

        IEnumerator DigOut(Transform stone, int index)
        {
            MergedLooks.Unmerge(stone.gameObject);
            var rest = stone.localRotation;
            var restAt = stone.position;
            var toCentre = Flat(Centre - restAt).normalized;
            if (toCentre == Vector3.zero) toCentre = Vector3.forward;
            Dust(restAt + toCentre * .5f, .8f);
            world.Play(content.pitCrumble, restAt, .8f);
            for (float t = 0; t < AmbushShake; t += Time.deltaTime)
            {
                if (!stone) yield break;
                float k = t / AmbushShake;
                float wobble = Mathf.Sin(t * 55) * Mathf.Lerp(1.5f, 5, k);
                stone.localRotation = rest * Quaternion.Euler(wobble, 0, Mathf.Cos(t * 47) * Mathf.Lerp(1, 4, k));
                yield return null;
            }
            if (!stone) yield break;
            // The stone leans away from the hole the dead one came out of, and sinks a little.
            var side = Vector3.Cross(Vector3.up, toCentre);
            stone.rotation = Quaternion.AngleAxis(-16 - index * 3, side) * stone.rotation;
            stone.position = restAt - Vector3.up * .18f - toCentre * .12f;
            var at = restAt + toCentre * 1.1f;
            if (Physics.Raycast(at + Vector3.up * 3, Vector3.down, out var ground, 8, ~0, QueryTriggerInteraction.Ignore)) at = ground.point;
            Dust(at, 1.4f);
            world.Play(content.pitCrash, at);
            Shake(.18f);
            var dead = spawnCreature("zombie-beekeeper", at + Vector3.up * .1f, Roll(40 + index));
            if (dead)
            {
                // Out of a grave nobody is peaceful (the beekeeper is, out in the apiaries).
                dead.temperament = Temperament.Aggressive;
                dead.transform.rotation = Quaternion.LookRotation(Flat(Player - at).normalized == Vector3.zero ? toCentre : Flat(Player - at).normalized);
                dead.MarkPlayer(20);
            }
        }

        // Cursed prize: a ghost rises where the prize lay and keeps after it to the rim.
        void Curse()
        {
            var at = prizeAt + Vector3.up * .4f;
            Dust(at, 1);
            Ghost = spawnCreature("sheet-ghost", at, Roll(50));
            if (!Ghost) return;
            Ghost.undying = true;
            Ghost.MarkPlayer(999);
            StartCoroutine(Haunt());
        }

        IEnumerator Haunt()
        {
            while (Ghost && world.Running)
            {
                if (Flat(Player - Centre).magnitude > RimRadius + .6f) break;
                // It never loses the scent.
                Ghost.MarkPlayer(5);
                yield return new WaitForSeconds(.5f);
            }
            if (!Ghost) yield break;
            var ghost = Ghost;
            Ghost = null;
            ghost.undying = false;
            if (world.vfx) VfxBurst.Spawn(world.vfx.paperPoof, ghost.transform.position + Vector3.up, Quaternion.identity, null, Color.white, 1.4f);
            world.Play(content.pitGhostGone, ghost.transform.position);
            world.creatures.Remove(ghost);
            Destroy(ghost.gameObject);
        }

        // Lightning grid: the lines between pairs of stones (the four sides and the two diagonals).
        IEnumerator Bolts()
        {
            var pairs = new List<(Transform a, Transform b)>();
            for (int i = 0; i < stones.Count; i++)
                for (int j = i + 1; j < stones.Count; j++)
                    if (stones[i] && stones[j]) pairs.Add((stones[i], stones[j]));
            if (pairs.Count == 0) yield break;
            world.Play(content.thunder, Centre, .6f);
            Shake(.15f);
            yield return new WaitForSeconds(.5f);
            var rng = new System.Random((int)(Roll(60) & 0x7fffffff));
            for (int wave = 0; wave < BoltWaves; wave++)
            {
                // Two or three lines a wave; never all of them, so there is always somewhere to stand.
                var lit = new List<(Transform a, Transform b)>(pairs);
                for (int i = lit.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (lit[i], lit[j]) = (lit[j], lit[i]); }
                int keep = Mathf.Min(lit.Count, 2 + rng.Next(2));
                lit.RemoveRange(keep, lit.Count - keep);
                var warnings = new List<LineRenderer>();
                foreach (var (a, b) in lit) warnings.Add(Warning(Top(a), Top(b)));
                world.Play(content.pitCrackle, Centre, .7f);
                for (float t = 0; t < BoltWarn; t += Time.deltaTime)
                {
                    float k = t / BoltWarn;
                    foreach (var w in warnings)
                        if (w) w.widthMultiplier = Mathf.Lerp(.04f, .12f, k) * (Mathf.Sin(t * 60) > 0 ? 1 : .4f);
                    yield return null;
                }
                foreach (var w in warnings) if (w) Destroy(w.gameObject);
                bool hit = false;
                foreach (var (a, b) in lit)
                {
                    if (!a || !b) continue;
                    var from = Top(a); var to = Top(b);
                    LightningArc.Spawn(content.lightning, from, to, null);
                    if (!hit && Across(from, to)) hit = true;
                }
                world.Play(content.thunder, Centre);
                Shake(.3f);
                if (hit)
                {
                    var away = Flat(Player - Centre).normalized;
                    world.HurtPlayer(BoltDamage, away * 3 + Vector3.up * 2, Centre, DamageKind.Lightning);
                }
                yield return new WaitForSeconds(BoltGap);
            }
        }

        static Vector3 Top(Transform stone) => stone.position + Vector3.up * 1.25f;

        /// <summary>The player stands on the line between the two stones (seen from above), not past either end.</summary>
        bool Across(Vector3 a, Vector3 b)
        {
            var p = Flat(Player); a = Flat(a); b = Flat(b);
            var ab = b - a;
            float k = Vector3.Dot(p - a, ab) / Mathf.Max(.001f, ab.sqrMagnitude);
            if (k < 0 || k > 1) return false;
            return Vector3.Distance(p, a + ab * k) <= BoltReach;
        }

        LineRenderer Warning(Vector3 from, Vector3 to)
        {
            var go = new GameObject("Pit bolt warning");
            go.transform.SetParent(transform, true);
            var line = go.AddComponent<LineRenderer>();
            var arc = content.lightning ? content.lightning.line : null;
            if (arc) { line.sharedMaterial = arc.sharedMaterial; line.colorGradient = arc.colorGradient; }
            line.useWorldSpace = true;
            line.positionCount = 7;
            for (int i = 0; i < 7; i++)
            {
                float k = i / 6f;
                line.SetPosition(i, Vector3.Lerp(from, to, k) + Vector3.up * (Mathf.Sin(k * Mathf.PI) * -.15f));
            }
            line.widthMultiplier = .04f;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return line;
        }

        // Landslide: the rim's boulders come loose, nearest to the player's side first.
        IEnumerator Landslide()
        {
            var rocks = new List<Transform>();
            // Only those on the inner side of the ridge: the ones beyond it would roll away from the pit.
            foreach (var name in new[] { "BoulderMedium", "BoulderLarge", "BoulderSplit", "RocksTallGroup" })
                foreach (var r in find(Centre, RimRadius + .4f, name))
                {
                    float d = Flat(r.position - Centre).magnitude;
                    if (d > 7.5f && !rocks.Contains(r)) rocks.Add(r);
                }
            var player = Player;
            rocks.Sort((a, b) => Flat(a.position - player).sqrMagnitude.CompareTo(Flat(b.position - player).sqrMagnitude));
            int count = Mathf.Min(rocks.Count, 3 + Mathf.Clamp(ring, 0, 2));
            world.Play(content.pitRumble, Centre);
            Shake(.4f);
            yield return new WaitForSeconds(SlideWarn);
            for (int i = 0; i < count; i++)
            {
                if (rocks[i]) Roll(rocks[i], i);
                Shake(.12f);
                yield return new WaitForSeconds(SlideStagger);
            }
        }

        void Roll(Transform rock, int index)
        {
            MergedLooks.Unmerge(rock.gameObject);
            var bounds = new Bounds(rock.position, Vector3.zero);
            foreach (var r in rock.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(r.bounds);
            // Gone now, not at the end of the frame: a moving body may not keep a concave collider for a moment.
            foreach (var c in rock.GetComponentsInChildren<Collider>()) DestroyImmediate(c);
            rock.SetParent(transform, true);
            float radius = Mathf.Clamp((bounds.extents.x + bounds.extents.y + bounds.extents.z) / 3, .35f, 1.2f);
            var ball = rock.gameObject.AddComponent<SphereCollider>();
            ball.center = rock.InverseTransformPoint(bounds.center);
            ball.radius = radius / Mathf.Max(.01f, rock.lossyScale.x);
            if (!rock.TryGetComponent(out Rigidbody body)) body = rock.gameObject.AddComponent<Rigidbody>();
            if (!body) { Debug.LogWarning($"Crater pit: {rock.name} cannot roll.", rock); return; }
            body.isKinematic = false;
            body.mass = 60 * radius * radius * radius;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.angularDamping = .3f;
            var down = Flat(Centre - rock.position).normalized;
            // A shove off the ridge toward the bottom, a little to the side so they do not all meet in the middle.
            var aside = Vector3.Cross(Vector3.up, down) * ((index % 2 == 0 ? 1 : -1) * .25f);
            body.position += Vector3.up * .15f;
            body.linearVelocity = (down + aside).normalized * 5.5f + Vector3.up * 1.2f;
            body.angularVelocity = Vector3.Cross(Vector3.up, down) * 6;
            Dust(rock.position, 1.3f);
            world.Play(content.pitCrumble, rock.position);
            var roller = rock.gameObject.AddComponent<PitBoulder>();
            roller.Begin(world, content, radius, SlideDamage);
        }

        // ---------- the element stones ----------

        void LayElements()
        {
            if (!subscribed) { world.Impacted += OnImpact; subscribed = true; }
            // Four stones, four elements, in a turn of the circle from the seed; one of them lit.
            int turn = (int)(Roll(70) % 4);
            for (int i = 0; i < stones.Count; i++) elements.Add((Element)((i + turn) % 4));
            Marked = (int)(Roll(71) % (uint)stones.Count);
            for (int i = 0; i < stones.Count; i++) glyphs.Add(PaintGlyph(stones[i], elements[i]));
            if (Solved) { Douse(Marked); if (restoreBonus) GiveBonus(); }
        }

        Renderer PaintGlyph(Transform stone, Element element)
        {
            var sprite = content.pitGlyphs != null && (int)element < content.pitGlyphs.Length ? content.pitGlyphs[(int)element] : null;
            if (!stone || !sprite) return null;
            // On the face toward the bottom of the pit, over the old drawing (a little above the stone's middle): found by a
            // ray at the stone's own mesh (its collider is in the chunk's merged collision, not on it).
            var toCentre = Flat(Centre - stone.position).normalized;
            var mesh = stone.GetComponentInChildren<MeshFilter>();
            float height = 1.7f;
            if (mesh && mesh.sharedMesh) height = mesh.sharedMesh.bounds.size.y * mesh.transform.lossyScale.y;
            var start = stone.position + Vector3.up * height * .5f + toCentre * 2;
            var at = stone.position + Vector3.up * height * .5f + toCentre * .4f;
            var normal = toCentre;
            if (mesh && mesh.sharedMesh)
            {
                var probe = mesh.gameObject.AddComponent<MeshCollider>();
                probe.sharedMesh = mesh.sharedMesh;
                Physics.SyncTransforms();
                if (probe.Raycast(new Ray(start, -toCentre), out var hit, 3)) { at = hit.point; normal = Flat(hit.normal).normalized; }
                DestroyImmediate(probe);
            }
            if (normal == Vector3.zero) normal = toCentre;
            // Bare stone over the old drawing first, then the element's drawing on it.
            if (content.pitGlyphBacking) Paint(Quad(stone, "Pit glyph backing", at + normal * .012f, normal, .56f), content.pitGlyphBacking.texture, Bare, Color.black);
            var renderer = Quad(stone, "Pit glyph " + element, at + normal * .024f, normal, .42f);
            Paint(renderer, sprite.texture, Dim, Color.black);
            return renderer;
        }

        /// <summary>A quad on a stone's face, cut out by its texture's alpha (the forest's decals are drawn the same way).</summary>
        MeshRenderer Quad(Transform stone, string name, Vector3 at, Vector3 normal, float size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            DestroyImmediate(go.GetComponent<Collider>());
            go.name = name;
            go.layer = stone.gameObject.layer;
            go.transform.SetParent(stone, true);
            go.transform.position = at;
            go.transform.rotation = Quaternion.LookRotation(-normal, Vector3.up);
            go.transform.localScale = Vector3.one * size / Mathf.Max(.01f, stone.lossyScale.x);
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = content.pitGlyphMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return renderer;
        }

        static readonly Color Dim = new Color(.2f, .17f, .14f, 1);
        /// <summary>The backing patch: the tone of the marked stones' bare face.</summary>
        static readonly Color Bare = new Color(.56f, .56f, .57f, 1);

        void Paint(Renderer renderer, Texture texture, Color colour, Color glow)
        {
            if (!renderer) return;
            if (paint == null) paint = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(paint);
            if (texture) paint.SetTexture(BaseMap, texture);
            paint.SetColor(BaseColor, colour);
            paint.SetColor(Emission, glow);
            renderer.SetPropertyBlock(paint);
        }
        static readonly Color[] Lit =
        {
            new Color(1, .55f, .18f), new Color(.35f, .7f, 1), new Color(.8f, .95f, 1), new Color(.6f, .9f, .35f)
        };
        float flickerUntil, flickerStone = -1;

        void PulseGlyphs()
        {
            for (int i = 0; i < glyphs.Count; i++)
            {
                var g = glyphs[i];
                if (!g) continue;
                bool flick = i == (int)flickerStone && Time.time < flickerUntil && Mathf.Sin(Time.time * 50) > 0;
                if (i == Marked && !Solved)
                {
                    // The lit stone breathes in its element's colour.
                    float k = .55f + .45f * Mathf.Sin(Time.time * 2.4f);
                    var lit = Lit[(int)elements[i]];
                    Paint(g, null, flick ? Dim : lit, flick ? Color.black : lit * (.3f + .7f * k));
                }
                else Paint(g, null, flick ? Color.Lerp(Dim, Color.white, .5f) : Dim, Color.black);
            }
        }

        void OnImpact(CardCopy copy, Collider target, Vector3 point)
        {
            if (!Armed || Solved || copy == null || copy.Spec == null) return;
            int stone = StoneAt(target, point);
            if (stone < 0) return;
            var element = ElementOf(copy.Spec.Id);
            if (stone == Marked && element == elements[stone])
            {
                Solved = true;
                world.Play(content.pitChime, stones[stone].position);
                if (world.vfx) VfxBurst.Spawn(world.vfx.pickupSparkle, glyphs[stone] ? glyphs[stone].transform.position : point, Quaternion.identity, null, Lit[(int)element], 1.5f);
                Douse(stone);
                GiveBonus();
                return;
            }
            // Wrong card, or the wrong stone: the drawing flickers, the stone thuds. Nothing else.
            flickerStone = stone;
            flickerUntil = Time.time + .5f;
            world.Play(content.pitThud, stones[stone].position);
        }

        int StoneAt(Collider target, Vector3 point)
        {
            for (int i = 0; i < stones.Count; i++)
            {
                var s = stones[i];
                if (!s) continue;
                if (target && target.transform.IsChildOf(s)) return i;
                var d = Flat(point - s.position).magnitude;
                if (d <= GlyphHitReach && point.y > s.position.y - .3f && point.y < s.position.y + 2.2f) return i;
            }
            return -1;
        }

        /// <summary>The answered stone goes dark: its drawing is plain paint again.</summary>
        void Douse(int stone)
        {
            if (stone >= 0 && stone < glyphs.Count) Paint(glyphs[stone], null, Dim, Color.black);
        }

        void GiveBonus()
        {
            if (Marked < 0 || Marked >= stones.Count || !stones[Marked]) return;
            var stone = stones[Marked];
            var at = stone.position + Flat(Centre - stone.position).normalized * 1.1f;
            if (Physics.Raycast(at + Vector3.up * 3, Vector3.down, out var ground, 8, ~0, QueryTriggerInteraction.Ignore)) at = ground.point;
            Bonus = placeLoot("find", at + Vector3.up * .05f, Roll(80));
        }
    }

    /// <summary>A boulder of a pit's landslide: hurts the player it rolls into while it still rolls, then rests.</summary>
    public sealed class PitBoulder : MonoBehaviour
    {
        ExpeditionWorld world;
        WorldContent content;
        Rigidbody body;
        float radius, born, lastThud;
        int damage;
        bool hitPlayer;

        public void Begin(ExpeditionWorld world, WorldContent content, float radius, int damage)
        {
            this.world = world; this.content = content; this.radius = radius; this.damage = damage;
            body = GetComponent<Rigidbody>();
            born = Time.time;
        }

        void FixedUpdate()
        {
            if (!body || !world) return;
            float speed = body.linearVelocity.magnitude;
            if (!hitPlayer && speed > 1.6f && world.vitals && world.Running)
            {
                var centre = transform.TransformPoint(GetComponent<SphereCollider>().center);
                if (Vector3.Distance(centre, world.vitals.Centre) < radius + .55f)
                {
                    hitPlayer = true;
                    var push = body.linearVelocity.normalized;
                    world.HurtPlayer(damage, push * 3 + Vector3.up * 2, centre, DamageKind.Hit);
                }
            }
            // Settled: a stone again, the same as any other.
            if (Time.time - born > 3 && speed < .15f && body.angularVelocity.magnitude < .2f)
            {
                body.isKinematic = true;
                enabled = false;
            }
        }

        void OnCollisionEnter(Collision collision)
        {
            if (collision.relativeVelocity.magnitude > 3 && Time.time - lastThud > .25f)
            {
                lastThud = Time.time;
                world.Play(content.pitCrash, transform.position, Mathf.Clamp01(collision.relativeVelocity.magnitude / 8));
            }
        }
    }
}
