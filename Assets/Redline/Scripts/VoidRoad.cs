using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    // One layout per run. Signed offsets are metres right of the original centreline.
    sealed class VoidRoad
    {
        internal const float HalfStride = 27.5f;
        public const float Reach = 42;
        public struct Section
        {
            public float station, lane;
            public Vector2 edges;
            // centre offset, station, signed radius (negative = debris), landing or tile index
            public Vector4 cut;

            public bool Blocked(float x, float front)
            {
                if (x < edges.x || x > edges.y) return true;
                float radius = Mathf.Abs(cut.z);
                if (radius == 0) return false;
                float u = (x - cut.x) / radius, v = (station - cut.y) / radius;
                if (cut.z < 0) return VoidDebris.Solid((int)cut.w, u, v);
                if (front < cut.w && cut.w > 0) return false;
                // Use the same texels for a missing slab as for its warning.
                int tile = cut.w > 0 ? Mathf.RoundToInt(cut.w / HalfStride) % VoidDebris.Count : -(int)cut.w;
                return VoidDebris.Solid(tile, u, v * .66f);
            }
        }

        readonly List<Section> keys = new List<Section>(112);
        readonly Dictionary<int, float> strikes = new Dictionary<int, float>();

        public void Roll(System.Random rng, bool nightmare)
        {
            keys.Clear();
            strikes.Clear();
            float Range(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
            void Add(float s, float lane = 0, float left = -14, float right = 14, Vector4 cut = default)
            {
                if (cut.z > 0 && cut.w == 0) cut.w = -(Mathf.FloorToInt(s) % VoidDebris.Count);
                keys.Add(new Section { station = s, lane = lane, edges = new Vector2(left, right), cut = cut });
            }

            // Shorter runs of intact asphalt between isolated tears as the
            // bridge deteriorates. Leave the false ending completely clear.
            Add(0);
            int side = rng.Next(2) == 0 ? -1 : 1;
            int index = 0;
            for (float s = Range(116, 163); s < 3030; index++)
            {
                float t = s / 3030;
                float lane = side * Range(5.6f, 6.5f);
                float outside = Range(11, 14);
                float inside = Range(10, 14) - 5 * t - (nightmare ? 2 : 0);
                Vector4 cut = default;
                if (index % 4 == 2)
                {
                    // A short neck between longer, wide stretches of bridge.
                    float half = (nightmare ? 6.55f : 7.4f) - 3.6f * t;
                    outside = Mathf.Abs(lane) + half;
                    inside = half - Mathf.Abs(lane);
                }
                else
                {
                    bool shard = index == 0 || (index % 4 != 1 && rng.Next(2) == 0);
                    float radius = shard ? Range(2.65f, 3.3f) : Range(2.2f, 2.9f) + 1.6f * t;
                    if (nightmare) radius += .55f;
                    float x = lane - side * (radius + Range(3.1f, nightmare ? 4.3f : 5.8f));
                    cut = new Vector4(x, s, shard ? -radius : radius, shard ? rng.Next(VoidDebris.Count) : 0);
                }
                Add(s, lane, side > 0 ? -inside : -outside, side > 0 ? outside : inside, cut);
                if (rng.Next(4) != 0) side = -side;
                // Minimum 30 m to cross from a dodge back to the centre,
                // even for the last pair of Nightmare tears.
                float next = s + (nightmare ? Range(90, 126) - 30 * t : Range(119, 169) - 48 * t);
                Add((s + next) * .5f);
                s = next;
            }
            Add(3330);
            Add(3460, 0, -10, 10);

            // Alternating plants are 27.5 m apart. Every third one offers a
            // change of line. Reserve a corridor first, then break its far side.
            int first = rng.Next(2) == 0 ? 127 : 128;
            for (int plant = first; plant <= 181; plant = plant == 167 ? 172 : plant + 3)
            {
                bool final = plant >= 172;
                float t = Mathf.InverseLerp(127, 169, plant);
                side = (plant & 1) == 0 ? 1 : -1;
                float inset = final ? Range(6.1f, 6.8f) : Range(3.6f, 5.2f) + t;
                float half = final ? Range(2.7f, 3.05f) : Range(4.9f, 5.7f) - 1.55f * t;
                if (nightmare) half -= final ? .28f : .72f;
                float outer = inset + half, inner = inset - half;
                bool attack = final || (plant > first && plant < 169 && !strikes.ContainsKey(plant-3) &&
                    (nightmare || strikes.Count == 0 || !strikes.ContainsKey(plant-6) || rng.Next(3) != 0));
                float s = plant * HalfStride + Reach;
                Vector4 cut = default;
                if (attack)
                {
                    float x = -side * Range(1.7f, 2.6f);
                    strikes.Add(plant, x);
                    cut = new Vector4(x, s, Mathf.Abs(x) + Mathf.Max(inner, 1.1f), plant * HalfStride);
                    // Intact until the palm lands. The bite reaches through
                    // the threatened lip so there is no blind outer pocket.
                    inner = -Mathf.Abs(x) - 1;
                }
                else
                {
                    s += Range(-9, 9);
                    if (plant == first + 6 || (plant != first && plant != 169 && rng.Next(3) == 0))
                    {
                        // Split path, both shoulders genuinely passable.
                        cut = new Vector4(0, s, inset - (nightmare ? 2.65f : 3.1f), 0);
                        inner = -outer;
                    }
                }
                float left = side > 0 ? inner : -outer, right = side > 0 ? outer : -inner;
                Add(s, side * inset, left, right, cut);
                // Mirror the first approach on some runs, then rejoin the
                // last four plants through a fork with either side open.
                if (plant == 167) Add(4700, 5.6f, -10, 10, new Vector4(0, 4700, 2.6f, 0));
                if (final && plant < 181)
                {
                    // Pinch down behind the hand before the next crossing.
                    Add(s + 17, side * inset, side * inset - half, side * inset + half, cut);
                }
            }
            Add(5140);
            Add(VoidStage.Length);
        }

        public Section At(float s)
        {
            int lo = 0, hi = keys.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (keys[mid].station < s) lo = mid; else hi = mid;
            }
            Section a = keys[lo], b = keys[hi];
            float t = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a.station, b.station, s));
            // Pad each cut with empty rows before changing its coordinates,
            // so interpolated mesh attributes can never create a stray hole.
            Vector4 cut = s - a.station < b.station - s ? a.cut : b.cut;
            if (Mathf.Abs(s - cut.y) > 12) cut.z = 0;
            return new Section { station = s, edges = Vector2.Lerp(a.edges, b.edges, t),
                lane = Mathf.Lerp(a.lane, b.lane, t), cut = cut };
        }

        public bool Strike(int plant, out float x) => strikes.TryGetValue(plant, out x);
    }
}
