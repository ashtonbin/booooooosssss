using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    public enum Course { Circuit, Level1, Level2, Level3, Level4 }

    /// <summary>Metre-scale road geometry for the original circuit or one open rally stage.</summary>
    public sealed class CircuitTrack : MonoBehaviour
    {
        public float roadHalfWidth = 8.5f;
        public float sidewalkWidth = 2.4f;
        public Vector2[] Points { get; private set; }
        public float Length { get; private set; }
        public Bounds Bounds { get; private set; }
        public Vector2 StartPosition { get; private set; }
        public float StartHeadingDegrees { get; private set; }
        public Course Layout { get; private set; } = Course.Circuit;
        public bool IsRally => Layout != Course.Circuit;
        public bool IsGriefer => Layout == Course.Level2;
        internal bool OriginalLevelTwo { get; set; }
        public bool ForwardGriefer => IsGriefer && !OriginalLevelTwo;
        public bool IsLevelThree => Layout == Course.Level3;
        public bool Nightmare { get; internal set; }
        public bool IsVoid => Layout == Course.Level4;

        public struct Surface
        {
            public float distance;
            public float progress;
            public Vector2 point;
            public Vector2 tangent;
        }

        const int SegmentsPerBlock = 32;
        struct RoadBlock
        {
            public Vector2 min, max;
            public float DistanceSquared(Vector2 p)
            {
                float x = p.x < min.x ? min.x - p.x : p.x > max.x ? p.x - max.x : 0;
                float y = p.y < min.y ? min.y - p.y : p.y > max.y ? p.y - max.y : 0;
                return x * x + y * y;
            }
        }

        RoadBlock[] blocks;
        float[] cumulative;
        readonly List<Object> generated = new List<Object>(18);
        Material grassMaterial, roadMaterial, paintMaterial;
        Shader roadShader;
        Mesh voidRibbon;
        bool built;

        void OnDestroy()
        {
            // Shared meshes and materials are not owned by their renderers.
            foreach (var asset in generated) if (asset) Destroy(asset);
        }

        public void Build()
        {
            if (built) return;
            built = true;
            // A long main straight, a broad end bend, and a slower infield section.
            Vector2[] knots = {
                new Vector2(-120,-150), new Vector2(80,-150), new Vector2(245,-140),
                new Vector2(305,-80), new Vector2(300,5), new Vector2(240,65),
                new Vector2(150,70), new Vector2(95,80), new Vector2(65,135),
                new Vector2(5,165), new Vector2(-65,145), new Vector2(-110,85),
                new Vector2(-175,65), new Vector2(-260,65), new Vector2(-310,15),
                new Vector2(-315,-70), new Vector2(-270,-135)
            };
            const int steps = 72;
            Points = new Vector2[knots.Length * steps];
            cumulative = new float[Points.Length + 1];
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);
            for (int i = 0; i < knots.Length; ++i)
            {
                Vector2 a = knots[(i + knots.Length - 1) % knots.Length];
                Vector2 b = knots[i];
                Vector2 c = knots[(i + 1) % knots.Length];
                Vector2 d = knots[(i + 2) % knots.Length];
                for (int s = 0; s < steps; ++s)
                {
                    float t = s / (float)steps;
                    Vector2 p = .5f * ((2 * b) + (-a + c) * t +
                        (2 * a - 5 * b + 4 * c - d) * t * t +
                        (-a + 3 * b - 3 * c + d) * t * t * t);
                    Points[i * steps + s] = p;
                    min = Vector2.Min(min, p); max = Vector2.Max(max, p);
                }
            }
            for (int i = 0; i < Points.Length; ++i)
                cumulative[i + 1] = cumulative[i] + Vector2.Distance(Points[i], Points[(i + 1) % Points.Length]);
            Length = cumulative[Points.Length];
            Bounds = new Bounds((min + max) * .5f, max - min + Vector2.one * (roadHalfWidth + sidewalkWidth) * 2);
            Vector2 startTangent = (Points[1] - Points[0]).normalized;
            StartPosition = Points[0] - startTangent * 9f;
            StartHeadingDegrees = Mathf.Atan2(startTangent.y, startTangent.x) * Mathf.Rad2Deg - 90f;

            BuildMeshes(min, max, startTangent);
        }

        public void BuildRally(bool griefer = false) => BuildRally(griefer ? Course.Level2 : Course.Level1);

        public void BuildRally(Course layout)
        {
            if (built) return;
            built = true;
            Layout = layout;
            roadHalfWidth = IsVoid ? 14 : IsLevelThree ? 6.55f : IsGriefer ? 8.25f : 7f;
            sidewalkWidth = IsVoid ? 0 : IsLevelThree ? .75f : IsGriefer ? .55f : 1f;
            if (ForwardGriefer)
            {
                BuildSweepingRoad();
                FinishOpenRoad();
                return;
            }
            // Alternating technical sections, short straights, S bends and four
            // return hairpins. Separate road legs never cross or overlap.
            Vector2[] knots = IsVoid ? VoidStage.Route() : IsLevelThree ? LevelThreeKnots : IsGriefer ? GrieferKnots : new Vector2[] {
                new Vector2(-120,-150), new Vector2(-60,-150), new Vector2(-20,-120), new Vector2(20,-120),
                new Vector2(60,-155), new Vector2(105,-155), new Vector2(125,-115), new Vector2(125,-75),
                new Vector2(170,-55), new Vector2(210,-90), new Vector2(250,-90), new Vector2(280,-50),
                new Vector2(320,-50), new Vector2(350,-90), new Vector2(395,-90), new Vector2(430,-40),
                new Vector2(430,10), new Vector2(475,30), new Vector2(515,10), new Vector2(550,-20),
                new Vector2(590,-20), new Vector2(630,20), new Vector2(680,20), new Vector2(710,30),
                new Vector2(725,55), new Vector2(710,80), new Vector2(680,90), new Vector2(610,90),
                new Vector2(570,125), new Vector2(570,185), new Vector2(610,220), new Vector2(680,220),
                new Vector2(720,190), new Vector2(770,190), new Vector2(810,235), new Vector2(850,235),
                new Vector2(885,195), new Vector2(930,195), new Vector2(960,210), new Vector2(975,245),
                new Vector2(960,280), new Vector2(930,295), new Vector2(870,330), new Vector2(820,330),
                new Vector2(780,290), new Vector2(740,290), new Vector2(710,335), new Vector2(660,335),
                new Vector2(620,290), new Vector2(570,290), new Vector2(535,340), new Vector2(535,400),
                new Vector2(490,430), new Vector2(450,430), new Vector2(420,390), new Vector2(370,390),
                new Vector2(335,435), new Vector2(285,435), new Vector2(250,395), new Vector2(210,395),
                new Vector2(170,445), new Vector2(120,445), new Vector2(80,405), new Vector2(25,405),
                new Vector2(-10,420), new Vector2(-25,445), new Vector2(-10,470), new Vector2(25,485),
                new Vector2(85,485), new Vector2(120,520), new Vector2(165,520), new Vector2(205,480),
                new Vector2(250,480), new Vector2(285,530), new Vector2(330,530), new Vector2(365,490),
                new Vector2(410,490), new Vector2(445,540), new Vector2(490,540), new Vector2(525,500),
                new Vector2(570,500), new Vector2(610,545), new Vector2(650,545), new Vector2(690,510),
                new Vector2(735,510), new Vector2(775,555), new Vector2(820,555), new Vector2(860,520),
                new Vector2(905,520), new Vector2(935,530), new Vector2(950,555), new Vector2(935,580),
                new Vector2(905,590), new Vector2(845,590), new Vector2(800,630), new Vector2(750,630),
                new Vector2(670,630)
            };
            int steps = IsVoid ? 48 : 72;
            Points = new Vector2[(knots.Length - 1) * steps + 1];
            cumulative = new float[Points.Length + 1];
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);
            for (int i = 0; i < knots.Length - 1; i++)
            {
                Vector2 b = knots[i], c = knots[i + 1];
                Vector2 a = i == 0 ? b * 2 - c : knots[i - 1];
                Vector2 d = i + 2 < knots.Length ? knots[i + 2] : c * 2 - b;
                for (int s = 0; s < steps; s++)
                {
                    float t = s / (float)steps;
                    Vector2 p = .5f * ((2 * b) + (-a + c) * t +
                        (2 * a - 5 * b + 4 * c - d) * t * t +
                        (-a + 3 * b - 3 * c + d) * t * t * t);
                    Points[i * steps + s] = p;
                    min = Vector2.Min(min, p); max = Vector2.Max(max, p);
                }
            }
            Points[Points.Length - 1] = knots[knots.Length - 1];
            if (Layout == Course.Level1) ShortenOriginalRally();
            if (IsVoid)
            {
                float length = 0;
                for (int i = 1; i < Points.Length; i++) length += Vector2.Distance(Points[i - 1], Points[i]);
                for (int i = 0; i < Points.Length; i++) Points[i] *= VoidStage.Length / length;
            }
            FinishOpenRoad();
        }

        // Three traverses linked by two return bends. The last straight fits the guided tunnel.
        static readonly Vector2[] LevelThreeKnots =
        {
            new Vector2(0, 0), new Vector2(85, 0), new Vector2(133, 28),
            new Vector2(180, 24), new Vector2(226, -14), new Vector2(285, -20),
            new Vector2(332, -63), new Vector2(385, -63), new Vector2(427, -21),
            new Vector2(490, -17), new Vector2(536, 23), new Vector2(593, 22),
            new Vector2(650, -7), new Vector2(698, 1), new Vector2(726, 39),
            new Vector2(718, 81), new Vector2(680, 106), new Vector2(610, 107),
            new Vector2(553, 144), new Vector2(500, 144), new Vector2(450, 103),
            new Vector2(390, 102), new Vector2(348, 70), new Vector2(297, 76),
            new Vector2(260, 124), new Vector2(202, 136), new Vector2(160, 172),
            new Vector2(108, 170), new Vector2(56, 131), new Vector2(4, 132),
            new Vector2(-30, 163), new Vector2(-34, 204), new Vector2(-3, 241),
            new Vector2(61, 248), new Vector2(116, 283), new Vector2(165, 278),
            new Vector2(212, 232), new Vector2(270, 228), new Vector2(303, 269),
            new Vector2(351, 292), new Vector2(408, 289), new Vector2(463, 248),
            new Vector2(508, 254), new Vector2(546, 302), new Vector2(603, 315),
            new Vector2(655, 288), new Vector2(702, 262), new Vector2(764, 262),
            new Vector2(875, 262)
        };

        // Metres along the stage, then bearing clockwise from north. Ease off
        // inside the tunnel (837–1116 m), then tighten toward the final straight.
        static readonly (int metres, float bearing)[] StormBends =
        {
            (0, 0), (38, 0), (157, 32), (288, -24), (388, 12), (458, 8),
            (525, 30), (668, -41), (818, 22), (912, 10), (1015, -13),
            (1116, 1), (1189, -36), (1306, 25), (1416, -32), (1528, 28),
            (1636, -33), (1704, 5), (1740, 0), (1860, 0)
        };

        void BuildSweepingRoad()
        {
            Points = new Vector2[StormBends[StormBends.Length - 1].metres + 1];
            int bend = 1;
            for (int i = 1; i < Points.Length; i++)
            {
                if (i > StormBends[bend].metres) bend++;
                var from = StormBends[bend - 1];
                var to = StormBends[bend];
                float t = Mathf.InverseLerp(from.metres, to.metres, i - .5f);
                float angle = Mathf.SmoothStep(from.bearing, to.bearing, t) * Mathf.Deg2Rad;
                Points[i] = Points[i - 1] + new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            }
        }

        static readonly Vector2[] GrieferKnots =
        {
            new Vector2(0, 0), new Vector2(65, 0), new Vector2(111, -25),
            new Vector2(158, -25), new Vector2(194, 9), new Vector2(229, 9),
            new Vector2(266, -31), new Vector2(306, -39), new Vector2(346, -15),
            new Vector2(389, -21), new Vector2(427, -53), new Vector2(472, -54),
            new Vector2(496, -35), new Vector2(498, -9), new Vector2(474, 10),
            new Vector2(414, 22), new Vector2(377, 61), new Vector2(335, 65),
            new Vector2(295, 37), new Vector2(247, 53), new Vector2(209, 96),
            new Vector2(166, 97), new Vector2(126, 69), new Vector2(81, 77),
            new Vector2(54, 108), new Vector2(56, 139), new Vector2(83, 159),
            new Vector2(146, 154), new Vector2(188, 180), new Vector2(226, 179),
            new Vector2(268, 142), new Vector2(312, 146), new Vector2(351, 182),
            new Vector2(401, 182), new Vector2(440, 150), new Vector2(489, 151),
            new Vector2(523, 184), new Vector2(580, 200), new Vector2(677, 227)
        };

        void ShortenOriginalRally()
        {
            float originalLength = 0;
            for (int i=1;i<Points.Length;i++) originalLength += Vector2.Distance(Points[i-1],Points[i]);
            float cut = originalLength*.5f-80;
            float travelled = 0;
            var shortened = new List<Vector2>();
            shortened.Add(Points[0]);
            for (int i=1;i<Points.Length;i++)
            {
                float segment = Vector2.Distance(Points[i-1],Points[i]);
                if (travelled+segment>=cut)
                {
                    Vector2 end = Vector2.Lerp(Points[i-1],Points[i],(cut-travelled)/segment);
                    Vector2 forward = (Points[i]-Points[i-1]).normalized;
                    shortened.Add(end);
                    for(int j=1;j<=80;j++) shortened.Add(end+forward*j);
                    break;
                }
                shortened.Add(Points[i]); travelled+=segment;
            }
            Points = shortened.ToArray();
        }

        void FinishOpenRoad()
        {
            cumulative = new float[Points.Length+1];
            Vector2 min = new Vector2(float.MaxValue,float.MaxValue);
            Vector2 max = new Vector2(float.MinValue,float.MinValue);
            foreach(Vector2 point in Points) { min=Vector2.Min(min,point); max=Vector2.Max(max,point); }
            for (int i = 0; i < Points.Length - 1; i++)
                cumulative[i + 1] = cumulative[i] + Vector2.Distance(Points[i], Points[i + 1]);
            Length = cumulative[Points.Length - 1];
            cumulative[Points.Length] = Length;
            Bounds = new Bounds((min + max) * .5f, max - min + Vector2.one * (roadHalfWidth + sidewalkWidth) * 2);
            Vector2 tangent = (Points[1] - Points[0]).normalized;
            StartPosition = Points[0] + tangent * 5f;
            StartHeadingDegrees = Mathf.Atan2(tangent.y, tangent.x) * Mathf.Rad2Deg - 90f;
            BuildMeshes(min, max, tangent);
        }

        void BuildMeshes(Vector2 min, Vector2 max, Vector2 startTangent)
        {
            IndexRoad();
            roadMaterial = MakeMaterial(MakeTexture(2));
            if (IsVoid)
            {
                roadMaterial.SetFloat("_VoidRoad", 1);
                MakeRibbon("Asphalt", roadHalfWidth, 2, roadMaterial, .22f);
                return;
            }
            grassMaterial = MakeMaterial(MakeTexture(0));
            if (IsGriefer) grassMaterial.SetFloat("_StormGround", 1);
            var sidewalkMaterial = MakeMaterial(MakeTexture(1));
            paintMaterial = MakeMaterial(MakeTexture(3));
            MakeGround(min - Vector2.one * 500, max + Vector2.one * 500);
            MakeRibbon("Concrete sidewalk", roadHalfWidth + sidewalkWidth, 1, sidewalkMaterial, .12f);
            MakeRibbon("Asphalt", roadHalfWidth, 2, roadMaterial, .22f);
            MakeEdge("Inside edge", roadHalfWidth - .42f);
            MakeEdge("Outside edge", -roadHalfWidth + .42f);
            MakeStartLine(startTangent);
            if(IsRally)
            {
                // Carry the road past the starting line to the edge of the view.
                MakeApproach(roadHalfWidth+sidewalkWidth,sidewalkMaterial,1,.12f,startTangent);
                MakeApproach(roadHalfWidth,roadMaterial,2,.22f,startTangent);
            }
        }

        void MakeApproach(float width,Material material,int order,float scale,Vector2 forward)
        {
            Vector2 right=new Vector2(forward.y,-forward.x), a=Points[0]-forward*110,b=Points[0]+forward*.1f;
            Vector3[] v={a-right*width,a+right*width,b-right*width,b+right*width};
            Vector2[] uv=new Vector2[4]; for(int i=0;i<4;i++)uv[i]=(Vector2)v[i]*scale;
            MakeMesh("Starting approach",v,uv,new[]{0,1,2,1,3,2},material,order);
        }

        void IndexRoad()
        {
            int count = IsRally ? Points.Length - 1 : Points.Length;
            blocks = new RoadBlock[(count + SegmentsPerBlock - 1) / SegmentsPerBlock];
            for (int b = 0; b < blocks.Length; b++)
            {
                int first = b * SegmentsPerBlock;
                int end = Mathf.Min(first + SegmentsPerBlock, count);
                Vector2 min = Points[first], max = min;
                for (int i = first + 1; i <= end; i++)
                {
                    Vector2 p = Points[i % Points.Length];
                    min = Vector2.Min(min, p);
                    max = Vector2.Max(max, p);
                }
                // Include roundoff at projected endpoints and at the circuit seam.
                Vector2 pad = Vector2.one * .001f;
                blocks[b] = new RoadBlock { min = min - pad, max = max + pad };
            }
        }

        /// <summary>Closest segment projection; progress follows the racing direction from the start line.</summary>
        public Surface GetNearest(Vector2 position)
        {
            if (Points == null || Points.Length == 0) return new Surface { distance = float.MaxValue, tangent = Vector2.up };
            // Each block starts on the road, giving an upper bound even after a
            // teleport. Keep route order for exact ties at vertices and hairpins.
            float limit = float.MaxValue;
            for (int b = 0; b < blocks.Length; ++b)
                limit = Mathf.Min(limit, (position - Points[b * SegmentsPerBlock]).sqrMagnitude);
            float best = float.MaxValue;
            Surface result = default;
            int segmentCount = IsRally ? Points.Length - 1 : Points.Length;
            for (int b = 0; b < blocks.Length; ++b)
            {
                if (blocks[b].DistanceSquared(position) > limit) continue;
                int first = b * SegmentsPerBlock;
                int end = Mathf.Min(first + SegmentsPerBlock, segmentCount);
                for (int i = first; i < end; ++i)
                {
                    Vector2 a = Points[i], delta = Points[(i + 1) % Points.Length] - a;
                    float len2 = delta.sqrMagnitude;
                    float t = len2 > .0001f ? Mathf.Clamp01(Vector2.Dot(position - a, delta) / len2) : 0;
                    Vector2 point = a + delta * t;
                    float distance2 = (position - point).sqrMagnitude;
                    if (distance2 >= best) continue;
                    best = distance2;
                    limit = Mathf.Min(limit, best);
                    float length = Mathf.Sqrt(len2);
                    result.point = point;
                    result.tangent = length > .0001f ? delta / length : Vector2.up;
                    result.progress = (cumulative[i] + length * t) / Length;
                }
            }
            result.distance = Mathf.Sqrt(best);
            return result;
        }

        public Surface GetAtDistance(float meters)
        {
            if (Points == null || Points.Length < 2) return new Surface { tangent = Vector2.up };
            float distance = IsRally ? Mathf.Clamp(meters, 0, Length) : Mathf.Repeat(meters, Length);
            int lastSegment = IsRally ? Points.Length - 2 : Points.Length - 1;
            int low = 0, high = lastSegment;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (cumulative[middle + 1] < distance) low = middle + 1;
                else high = middle;
            }
            Vector2 a = Points[low], delta = Points[(low + 1) % Points.Length] - a;
            float length = delta.magnitude;
            float t = length > .0001f ? Mathf.Clamp01((distance - cumulative[low]) / length) : 0;
            return new Surface { point = a + delta * t, tangent = length > .0001f ? delta / length : Vector2.up,
                progress = distance / Length, distance = 0 };
        }

        void MakeGround(Vector2 min, Vector2 max)
        {
            Vector3[] v = { new Vector3(min.x,min.y,0), new Vector3(max.x,min.y,0),
                new Vector3(min.x,max.y,0), new Vector3(max.x,max.y,0) };
            Vector2[] uv = new Vector2[v.Length];
            for (int i = 0; i < v.Length; ++i) uv[i] = new Vector2(v[i].x, v[i].y) * .09f;
            MakeMesh("Grass", v, uv, new[] { 0, 2, 1, 1, 2, 3 }, grassMaterial, 0);
        }

        Vector2 NormalAt(int i)
        {
            int next = IsRally ? Mathf.Min(i + 1, Points.Length - 1) : (i + 1) % Points.Length;
            int previous = IsRally ? Mathf.Max(i - 1, 0) : (i + Points.Length - 1) % Points.Length;
            Vector2 tangent = (Points[next] - Points[previous]).normalized;
            return new Vector2(-tangent.y, tangent.x);
        }

        internal void ApplyVoidRoad(VoidRoad road, Texture2D fragments)
        {
            var edges = new Vector2[Points.Length * 2];
            var cuts = new Vector4[edges.Length];
            for (int i = 0; i < Points.Length; i++)
            {
                var section = road.At(cumulative[i]);
                edges[2*i] = edges[2*i+1] = section.edges;
                cuts[2*i] = cuts[2*i+1] = section.cut;
            }
            voidRibbon.uv2 = edges;
            voidRibbon.SetUVs(2, cuts);
            roadMaterial.SetTexture("_VoidDebris", fragments);
        }

        void MakeRibbon(string title, float halfWidth, int order, Material material, float textureScale)
        {
            int count = Points.Length;
            int rows = IsRally ? count : count + 1;
            Vector3[] vertices = new Vector3[rows * 2];
            Vector2[] uv = new Vector2[vertices.Length];
            Vector2[] edges = IsVoid ? new Vector2[vertices.Length] : null;
            int[] triangles = new int[(rows - 1) * 6];
            for (int i = 0; i < rows; ++i)
            {
                Vector2 p = Points[i % count], n = NormalAt(i % count);
                vertices[i * 2] = p - n * halfWidth;
                vertices[i * 2 + 1] = p + n * halfWidth;
                uv[i * 2] = (Vector2)vertices[i * 2] * textureScale;
                uv[i * 2 + 1] = (Vector2)vertices[i * 2 + 1] * textureScale;
                if (IsVoid)
                {
                    // Use the same signed road coordinates for paint, cut edges and physics.
                    float s = cumulative[i];
                    uv[i * 2] = new Vector2(halfWidth, s);
                    uv[i * 2 + 1] = new Vector2(-halfWidth, s);
                    edges[i * 2] = edges[i * 2 + 1] = new Vector2(-halfWidth, halfWidth);
                }
                if (i == rows - 1) continue;
                int o = i * 6, j = i * 2;
                triangles[o] = j; triangles[o + 1] = j + 1; triangles[o + 2] = j + 2;
                triangles[o + 3] = j + 1; triangles[o + 4] = j + 3; triangles[o + 5] = j + 2;
            }
            MakeMesh(title, vertices, uv, triangles, material, order, edges);
        }

        void MakeEdge(string title, float offset)
        {
            int count = Points.Length;
            int rows = IsRally ? count : count + 1;
            Vector3[] vertices = new Vector3[rows * 2];
            Vector2[] uv = new Vector2[vertices.Length];
            int[] triangles = new int[(rows - 1) * 6];
            for (int i = 0; i < rows; ++i)
            {
                Vector2 n = NormalAt(i % count), p = Points[i % count] + n * offset;
                vertices[i * 2] = p - n * .065f;
                vertices[i * 2 + 1] = p + n * .065f;
                uv[i * 2] = new Vector2(0, cumulative[i] * .2f);
                uv[i * 2 + 1] = new Vector2(1, cumulative[i] * .2f);
                if (i == rows - 1) continue;
                int o = i * 6, j = i * 2;
                triangles[o] = j; triangles[o + 1] = j + 1; triangles[o + 2] = j + 2;
                triangles[o + 3] = j + 1; triangles[o + 4] = j + 3; triangles[o + 5] = j + 2;
            }
            MakeMesh(title, vertices, uv, triangles, paintMaterial, 3);
        }

        void MakeStartLine(Vector2 tangent)
        {
            Vector2 normal = new Vector2(-tangent.y, tangent.x);
            const int columns = 16;
            Vector3[] vertices = new Vector3[columns * 2 * 4];
            Vector2[] uv = new Vector2[vertices.Length];
            int[] triangles = new int[columns * 2 * 6];
            for (int row = 0; row < 2; ++row)
            for (int col = 0; col < columns; ++col)
            {
                int cell = row * columns + col, j = cell * 4, o = cell * 6;
                Vector2 a = Points[0] + normal * Mathf.Lerp(-roadHalfWidth, roadHalfWidth, col / (float)columns) + tangent * (row * .9f);
                Vector2 across = normal * (roadHalfWidth * 2 / columns), along = tangent * .9f;
                vertices[j] = a; vertices[j + 1] = a + across;
                vertices[j + 2] = a + along; vertices[j + 3] = a + across + along;
                Vector2 center = new Vector2((col + .5f) / columns, (row + .5f) / 2f);
                uv[j] = uv[j + 1] = uv[j + 2] = uv[j + 3] = center;
                triangles[o] = j; triangles[o + 1] = j + 1; triangles[o + 2] = j + 2;
                triangles[o + 3] = j + 1; triangles[o + 4] = j + 3; triangles[o + 5] = j + 2;
            }
            // Unlit mesh shaders do not consistently use vertex colors. One shared checker texture does.
            Texture2D checker = new Texture2D(columns, 2, TextureFormat.RGBA32, false);
            checker.name = "Worn start line"; checker.filterMode = FilterMode.Point; checker.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < 2; ++y) for (int x = 0; x < columns; ++x)
                checker.SetPixel(x, y, (x + y) % 2 == 0 ? new Color(.78f,.78f,.71f) : new Color(.12f,.14f,.14f));
            checker.Apply(false, true);
            MakeMesh("Start finish", vertices, uv, triangles, MakeMaterial(checker), 4);
        }

        void MakeMesh(string title, Vector3[] vertices, Vector2[] uv, int[] triangles, Material material, int order, Vector2[] edges = null)
        {
            GameObject child = new GameObject(title);
            child.transform.SetParent(transform, false);
            // Depth and sorting both agree, including URP's 2D renderer.
            child.transform.localPosition = new Vector3(0, 0, -order * .01f);
            Mesh mesh = new Mesh { name = title + " mesh" };
            generated.Add(mesh);
            mesh.vertices = vertices; mesh.uv = uv; mesh.triangles = triangles;
            if (edges != null) { mesh.uv2 = edges; voidRibbon = mesh; }
            var vertexColors = new Color32[vertices.Length];
            for (int i = 0; i < vertexColors.Length; i++) vertexColors[i] = new Color32(255, 255, 255, 255);
            mesh.colors32 = vertexColors;
            mesh.RecalculateBounds(); mesh.RecalculateNormals();
            if (edges == null) mesh.UploadMeshData(true); // Keep dynamic road UVs writable.
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = order;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        Material MakeMaterial(Texture2D texture)
        {
            generated.Add(texture);
            if (!roadShader) roadShader = Resources.Load<Shader>("RedlineUnlit");
            if (!roadShader) roadShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (!roadShader) roadShader = Shader.Find("Unlit/Texture");
            Material material = new Material(roadShader) { name = texture.name + " material" };
            generated.Add(material);
            material.mainTexture = texture;
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
            if (material.HasProperty("_Cull")) material.SetFloat("_Cull", 0);
            return material;
        }

        static Texture2D MakeTexture(int type)
        {
            const int size = 128;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            texture.name = new[] { "Bland grass", "Concrete slabs", "Asphalt aggregate", "Worn white paint" }[type];
            texture.wrapMode = TextureWrapMode.Repeat; texture.filterMode = FilterMode.Bilinear;
            Color[] pixels = new Color[size * size];
            uint seed = (uint)(83117 + type * 9137);
            for (int y = 0; y < size; ++y)
            for (int x = 0; x < size; ++x)
            {
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float noise = (seed & 65535) / 65535f - .5f;
                float broad = Mathf.Sin(x * Mathf.PI * 2 / size) * Mathf.Cos(y * Mathf.PI * 4 / size);
                Color c;
                if (type == 0)
                {
                    float v = noise * .035f + broad * .009f;
                    c = new Color(.34f + v, .405f + v, .265f + v * .7f);
                    if ((seed & 255) < 15) c += new Color(.014f, .022f, .005f);
                }
                else if (type == 1)
                {
                    float seam = (x % 32 < 1 || y % 32 < 1) ? -.06f : 0;
                    float v = noise * .026f + seam;
                    c = new Color(.57f + v, .585f + v, .55f + v);
                }
                else if (type == 2)
                {
                    float v = noise * .035f + broad * .005f;
                    c = new Color(.235f + v, .25f + v, .25f + v);
                }
                else
                {
                    float v = noise * .035f;
                    c = new Color(.75f + v, .76f + v, .69f + v);
                }
                c.a = 1; pixels[y * size + x] = c;
            }
            texture.SetPixels(pixels); texture.Apply(true, true);
            return texture;
        }
    }
}
