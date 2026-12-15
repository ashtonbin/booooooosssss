using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    // A projection in road coordinates. Each crossing has a fixed heading and passes
    // over the road even if the driver brakes or turns away after the sound starts.
    sealed class OverheadShadow
    {
        const float Duration = 7f;
        static readonly int Mask = Shader.PropertyToID("_OverheadMask");
        static readonly int Pose = Shader.PropertyToID("_OverheadPose");
        static readonly int Flight = Shader.PropertyToID("_OverheadFlight");
        static readonly (float distance, Vector2 heading, float scale)[] Crossings =
        {
            (26, new Vector2(-.48f, -.88f).normalized, .91f),
            (1090, new Vector2(.64f, .77f).normalized, 1.04f),
            (2190, new Vector2(-.37f, .93f).normalized, 1.18f)
        };

        readonly RedlineBootstrap game;
        readonly Texture2D silhouette;
        readonly OverheadAudio sound;
        int next;
        float start = -1;
        Vector2 crossing;

        public OverheadShadow(RedlineBootstrap owner)
        {
            game = owner;
            silhouette = MakeSilhouette();
            sound = new OverheadAudio(owner.Track.gameObject);
        }

        public void Reset()
        {
            next = 0;
            Stop();
            Shader.SetGlobalTexture(Mask, silhouette);
        }

        public void Stop()
        {
            start = -1;
            sound.Update(-1, 0, 0, false);
            Shader.SetGlobalVector(Flight, Vector4.zero);
        }

        // Returns how much of the roadside machinery to duck under the flyover.
        public float Advance()
        {
            var stage = game.Rally;
            if (next >= Crossings.Length) return 0;
            var pass = Crossings[next];
            if (start < 0)
            {
                if (stage.ProgressDistance < pass.distance) return 0;
                start = stage.Elapsed;
                crossing = game.Track.GetAtDistance(pass.distance + 84).point;
            }
            float phase = (stage.Elapsed - start) / Duration;
            if (phase >= 1)
            {
                Stop();
                next++;
                return 0;
            }
            Vector2 axis = pass.heading;
            sound.Update(phase, Mathf.Sign(axis.x), game.Muted ? 0 : game.Master, game.Paused);
            if (game.Paused) return 0;
            // At first it is only audible. The last pass is lower and slower.
            float travel = (phase - .5f) * (338 - 20 * next);
            Vector2 center = crossing + axis * travel;
            float envelope = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.08f, .28f, phase))
                * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.98f, .78f, phase));
            Shader.SetGlobalVector(Pose, new Vector4(center.x, center.y, axis.x, axis.y));
            Shader.SetGlobalVector(Flight, new Vector4(envelope, 1 / pass.scale, phase, next));
            return envelope;
        }

        public void Dispose()
        {
            sound.Dispose();
            Object.Destroy(silhouette);
        }

        // One half of a very large silhouette, from the leading crest to the wake.
        // Use a single-channel mip chain so the light can cast both a soft penumbra
        // and a sharper core. No outline or creature sprite is drawn on the road.
        static readonly Vector2[] Contour =
        {
            new(0,42), new(5,38), new(8,26), new(12,32), new(18,54),
            new(22,61), new(20,46), new(19,28), new(23,17), new(36,21),
            new(52,34), new(66,39), new(84,37), new(108,23), new(122,5),
            new(98,17), new(85,18), new(74,14), new(80,3), new(97,-12),
            new(114,-34), new(89,-18), new(74,-12), new(65,-11), new(61,-16),
            new(70,-32), new(83,-53), new(65,-36), new(51,-28), new(44,-26),
            new(42,-32), new(49,-48), new(51,-65), new(43,-51), new(33,-38),
            new(26,-33), new(24,-41), new(27,-58), new(35,-71), new(37,-82),
            new(30,-71), new(19,-60), new(14,-46), new(11,-38), new(8,-44),
            new(10,-64), new(8,-76), new(4,-53), new(3,-81), new(0,-110)
        };

        static Texture2D MakeSilhouette()
        {
            const int size = 512;
            var data = new byte[size * size];
            var cuts = new List<float>(20);
            for (int row = 0; row < size; row++)
            {
                float y = (row + .5f) * .5f - 128;
                cuts.Clear();
                Vector2 a = Contour[Contour.Length - 1];
                foreach (var b in Contour)
                {
                    if ((a.y > y) != (b.y > y))
                        cuts.Add(a.x + (y - a.y) * (b.x - a.x) / (b.y - a.y));
                    a = b;
                }
                cuts.Sort();
                for (int i = 0; i < cuts.Count; i += 2)
                {
                    int first = Mathf.RoundToInt(cuts[i] * 2);
                    int end = Mathf.RoundToInt(cuts[i+1] * 2);
                    for (int x = first; x < end; x++)
                    {
                        data[row * size + size/2 + x] = 255;
                        data[row * size + size/2 - 1 - x] = 255;
                    }
                }
            }
            var mask = new Texture2D(size, size, TextureFormat.R8, true, true) {
                name = "Overhead light occlusion", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
            };
            mask.SetPixelData(data, 0);
            mask.Apply(true, true);
            return mask;
        }
    }
}
