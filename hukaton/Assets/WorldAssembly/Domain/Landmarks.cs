using System;
using System.Collections.Generic;

namespace Hakaton.WorldAssembly
{
    /// <summary>
    /// A set piece bigger than one chunk (Kayospace «Открытый мир v2»: ориентиры на несколько чанков): Size × Size flat
    /// low chunks built as one piece of ground and cut into part prefabs. Every part is one walkable region open on
    /// all edges, so a landmark joins anything flat around it; its relief lives inside and meets the neighbours at
    /// ground level. The start hill is one too, always at the centre of the world.
    /// </summary>
    public sealed class LandmarkKind
    {
        public readonly string Id;
        public readonly int Size;
        /// <summary>The part with the landmark's reward and its guard (canonical part indices), or none.</summary>
        public readonly int FocusI, FocusJ;
        public bool HasFocus => FocusI >= 0;
        /// <summary>The part holding a reward only cards reach (the island of the lake), or none.</summary>
        public readonly int PocketI, PocketJ;
        /// <summary>The land it stands in: the planner places it only where every part has this biome.</summary>
        public readonly Biome Biome;

        public LandmarkKind(string id, int size, int focusI = -1, int focusJ = -1, int pocketI = -1, int pocketJ = -1, Biome biome = Biome.Forest)
        {
            Id = id; Size = size; FocusI = focusI; FocusJ = focusJ; PocketI = pocketI; PocketJ = pocketJ; Biome = biome;
        }

        public string PartId(int i, int j) => $"{Id}-{i}{j}";

        /// <summary>Canonical part at world offset (wi, wj) inside the landmark, turned by quarter turns clockwise.</summary>
        public (int i, int j) PartAt(int rotation, int wi, int wj)
        {
            int n = Size - 1;
            switch (rotation & 3)
            {
                case 1: return (n - wj, wi);
                case 2: return (n - wi, n - wj);
                case 3: return (wj, n - wi);
                default: return (wi, wj);
            }
        }
    }

    public static class Landmarks
    {
        /// <summary>The hill the player starts on: 3 × 3 chunks round (0, 0), the top in the middle chunk.</summary>
        public static readonly LandmarkKind StartHill = new LandmarkKind("start-hill", 3);

        /// <summary>Landmarks the district planner places.</summary>
        public static readonly LandmarkKind[] Placed =
        {
            new LandmarkKind("watchhill", 2, 1, 1),
            new LandmarkKind("crater", 2, 1, 1),
            new LandmarkKind("fort", 2, 1, 0),
            new LandmarkKind("beeyard", 2, 1, 1),
            new LandmarkKind("village", 2, 0, 1),
            new LandmarkKind("stone-forest", 2, 1, 0),
            new LandmarkKind("giant-log", 2, 0, 0),
            new LandmarkKind("mesa", 2, 0, 1),
            new LandmarkKind("sinkhole", 2, 1, 0),
            // The old bog is the rotten swamp's own landmark now.
            new LandmarkKind("swamp", 2, 1, 1, biome: Biome.Swamp),
            new LandmarkKind("flooded-village", 2, 0, 1, biome: Biome.Swamp),
            new LandmarkKind("lake", 2, 1, 1, 1, 1),
        };

        /// <summary>How many lots each landmark has in the planner's draw (1 if not named): craters were 1 in 13 and a
        /// player met barely one within 400 m of the start (Kayosac, 2026-12-06: «совсем не попадаются кратеры с камнями»),
        /// so the crater draws three lots: ~2.6 → ~6 within 400 m.</summary>
        public static readonly Dictionary<string, int> Lots = new Dictionary<string, int> { ["crater"] = 3 };

        /// <summary>The planner's draw: every placed landmark as many times as it has lots.</summary>
        public static readonly LandmarkKind[] Draw = MakeDraw();

        static LandmarkKind[] MakeDraw()
        {
            var draw = new List<LandmarkKind>();
            foreach (var k in Placed)
                for (int n = Lots.TryGetValue(k.Id, out var lots) ? lots : 1; n > 0; n--) draw.Add(k);
            return draw.ToArray();
        }

        public static IEnumerable<LandmarkKind> All
        {
            get
            {
                yield return StartHill;
                foreach (var k in Placed) yield return k;
            }
        }

        public static LandmarkKind Get(string id)
        {
            foreach (var k in All) if (k.Id == id) return k;
            throw new ArgumentException("no landmark " + id);
        }

        /// <summary>Landmark and part of a landmark part shape, from its id.</summary>
        public static (LandmarkKind kind, int i, int j) Parse(string shapeId)
        {
            int dash = shapeId.LastIndexOf('-');
            var kind = Get(shapeId.Substring(0, dash));
            return (kind, shapeId[dash + 1] - '0', shapeId[dash + 2] - '0');
        }
    }
}
