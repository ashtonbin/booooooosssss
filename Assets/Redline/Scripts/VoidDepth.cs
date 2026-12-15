using UnityEngine;

namespace Redline
{
    // The bridge sits between Chainsmoker and its fog. Nothing here has a collider.
    sealed class VoidDepth
    {
        readonly CircuitTrack track;
        readonly RedlineBootstrap game;
        readonly Transform sky, limbs, fog;
        readonly MeshRenderer fogRenderer;
        readonly Texture2D noise, arms;
        const int Pixels = 320;
        const float Pitch = .4f;
        readonly byte[] coverage = new byte[Pixels * Pixels];
        Vector2 maskCenter;
        int lastPlant = -1;
        readonly Mesh quad, skin;
        readonly Material[] materials = new Material[3];
        readonly Vector3[] points = new Vector3[128];
        readonly Vector4[] uv = new Vector4[128];
        readonly int[] indices = new int[384];
        int vertices, triangles;
        bool bound;
        Vector2 origin;
        const float Stride = VoidRoad.HalfStride * 2;
        readonly VoidRoad layout;
        static readonly int Hands = Shader.PropertyToID("_VoidHands");
        static readonly int Plume = Shader.PropertyToID("_Plume");
        static readonly int EngulfId = Shader.PropertyToID("_Engulf");

        public VoidDepth(RedlineBootstrap owner, Transform parent, VoidRoad road, Texture2D fragments)
        {
            layout = road;
            game = owner;
            track = game.Track;
            var shader = Resources.Load<Shader>("VoidDepth");
            var field = new byte[256 * 256];
            new System.Random(892).NextBytes(field);
            noise = new Texture2D(256, 256, TextureFormat.R8, false, true) {
                wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            noise.SetPixelData(field, 0);
            noise.Apply(false, true);
            quad = new Mesh { name = "Abyss plane",
                vertices = new[] { new Vector3(-.5f,-.5f), new Vector3(.5f,-.5f), new Vector3(-.5f,.5f), new Vector3(.5f,.5f) },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one }, triangles = new[] { 0,2,1,1,2,3 } };
            skin = new Mesh { name = "Chainsmoker" };
            skin.MarkDynamic();
            sky = Layer(0, "Distant spans", quad);
            limbs = Layer(1, "Chainsmoker", skin);
            arms = new Texture2D(Pixels, Pixels, TextureFormat.R8, false, true) {
                name = "Chainsmoker silhouette", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            materials[1].SetTexture("_Arms", arms);
            materials[1].SetTexture("_VoidDebris", fragments);
            fog = Layer(2, "Chainsmoker fog", quad);
            fogRenderer = fog.GetComponent<MeshRenderer>();
            fog.localScale = new Vector3(88, 88, 1);
            sky.localScale = new Vector3(640, 180, 1);

            Transform Layer(int part, string title, Mesh mesh)
            {
                var obj = new GameObject(title);
                obj.transform.SetParent(parent, false);
                var mat = materials[part] = new Material(shader);
                mat.SetTexture("_Noise", noise);
                mat.SetFloat("_Part", part);
                obj.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = obj.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = mat;
                renderer.sortingOrder = part == 2 ? 3 : part - 8; // asphalt 2, cars 10
                renderer.receiveShadows = false;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                return obj.transform;
            }
        }

        public void Begin()
        {
            lastPlant = -1;
            fogRenderer.sortingOrder = 3;
            materials[2].SetFloat(EngulfId, 0);
            sky.gameObject.SetActive(true);
        }
        public void Engulf(float amount)
        {
            fogRenderer.sortingOrder = 14;
            materials[2].SetFloat(EngulfId, amount);
        }
        public void Hide()
        {
            sky.gameObject.SetActive(false);
            limbs.gameObject.SetActive(false);
            fog.gameObject.SetActive(false);
            Shader.SetGlobalVector(Hands, Vector4.zero);
        }

        public void ResetStride() => lastPlant = -1;

        // Return the landing side only on the frame the reaching hand plants.
        public int Draw(float time, float front, float chase, float near)
        {
            sky.position = game.Car.RenderPosition + Vector3.forward;
            bool seen = chase > .001f;
            if (limbs.gameObject.activeSelf != seen)
            {
                limbs.gameObject.SetActive(seen);
                fog.gameObject.SetActive(seen);
            }
            if (!seen)
            {
                Shader.SetGlobalVector(Hands, Vector4.zero);
                lastPlant = -1;
                return 0;
            }

            // The hands stay on the bridge while the weight lurches over them.
            // The head follows late, sometimes hanging at an angle for a stride.
            float step = front / Stride;
            float phase = step * 2 * Mathf.PI;
            float pull = Mathf.Sin(phase * 2 - 1.1f);
            pull *= Mathf.Abs(pull);
            var axis = track.GetAtDistance(front);
            Vector2 up = axis.tangent, right = new Vector2(up.y, -up.x);
            float lean = 3.6f * Mathf.Sin(phase - .41f) + 1.8f * Mathf.Sin(.67f * time);
            Vector2 head = axis.point + right * lean + up * (-7 + 2.6f * pull + 2 * near);
            origin = head;
            limbs.position = new Vector3(head.x, head.y, .08f);
            // Follow the break even on bends. The emitter moves independently
            // with the skull, and the clear zone tracks the actual rendered car.
            fog.SetPositionAndRotation(axis.point - up * 10, Quaternion.FromToRotation(Vector3.up, up));
            float gap = Vector2.Dot((Vector2)game.Car.RenderPosition - axis.point, up);
            materials[2].SetVector(Plume, new Vector4(lean, Vector2.Dot(head - axis.point, up), near, gap));
            vertices = triangles = 0;
            Vector2 neck = head - up * 8 - right * (.48f * lean);
            Vector2 across = (right + up * (.19f * Mathf.Cos(phase))).normalized;
            Vector2 shoulders = neck - up * 4;
            // An unlit chest, cut off below the shoulders. The torso fades
            // before the lower edge even on unusually tall displays.
            Pair(neck + up * 5, across * 4, 6);
            Pair(neck, across * 6, 6.12f); Link();
            Pair(shoulders + up * 2, across * 20, 6.2f); Link();
            Pair(shoulders - up * 6, across * 21, 6.36f); Link();
            Pair(shoulders - up * 17, across * 15, 6.62f); Link();
            Pair(shoulders - up * 39, across * 11, 7); Link();

            // A single point-sampled silhouette avoids shading the internal
            // joins. Anchor the grid in the world so planted hands stay still.
            Vector2 center = (head + up * 9) / Pitch;
            maskCenter = new Vector2(Mathf.Round(center.x), Mathf.Round(center.y)) * Pitch;
            System.Array.Clear(coverage, 0, coverage.Length);
            Vector2 left = Reach(-1, step, shoulders - across * 18);
            Vector2 rightHand = Reach(1, step + .5f, shoulders + across * 18);
            Shader.SetGlobalVector(Hands, new Vector4(left.x, left.y, rightHand.x, rightHand.y));

            arms.SetPixelData(coverage, 0);
            arms.Apply(false, false);
            const float half = Pixels * Pitch * .5f;
            Pair(maskCenter - Vector2.up * half, Vector2.right * half, 8);
            Pair(maskCenter + Vector2.up * half, Vector2.right * half, 9); Link();

            float tilt = .23f * Mathf.Sin(.71f * time) + .12f * Mathf.Sin(phase - 1.1f);
            Vector2 crown = (up + right * tilt).normalized;
            Vector2 width = new Vector2(crown.y, -crown.x) * 7.8f;
            Pair(head - crown * 10, width, 4);
            Pair(head + crown * 10, width, 5); Link();

            // Torn asphalt breaks into plates which spin and recede below the lip.
            for (int i = 0; i < 20; i++)
            {
                float r = Mathf.Repeat(.618034f * i, 1);
                float age = Mathf.Repeat(front / (32 + 19 * r) + i * .373f, 1);
                float s = front - age * (24 + 14 * r) + (i % 3 == 1 ? 25 : 1);
                var road = track.GetAtDistance(s);
                Vector2 edges = layout.At(s).edges;
                float sign = (i & 1) == 1 ? -1 : 1;
                float x = sign > 0 ? edges.y : edges.x;
                if (i % 3 != 1) x *= Mathf.Sin(i * 5.43f);
                Vector2 p = road.point + new Vector2(road.tangent.y,-road.tangent.x) * (x + sign * age * (7 + 15 * r));
                float angle = i * 7 + (4 + 5 * r) * age * sign;
                float size = (.48f + 1.65f * r) * (1 - age * age);
                Vector2 v = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * size;
                Vector2 n = new Vector2(v.y, -v.x) * (.26f + .4f * Mathf.Sin(7 * i));
                Pair(p - v, n * .6f, 2 + age);
                Pair(p + v * .62f + n, n, 2 + age);
                for (int j = 0; j < 4; j++)
                {
                    uv[vertices - 4 + j].z = j / 2;
                    uv[vertices - 4 + j].w = i % VoidDebris.Count;
                }
                Link();
            }
            skin.SetVertices(points, 0, vertices);
            skin.SetUVs(0, uv, 0, vertices);
            if (!bound)
            {
                skin.SetTriangles(indices, 0, triangles, 0, false);
                skin.bounds = new Bounds(Vector3.zero, new Vector3(180, 180, 2));
                bound = true;
            }

            // Reach resets its swing at each whole cycle, with the right
            // hand half a stride ahead. No clock or velocity estimate needed.
            int plant = Mathf.FloorToInt(2 * step);
            bool landed = lastPlant >= 0 && plant == lastPlant + 1;
            lastPlant = plant;
            return landed ? ((plant & 1) == 0 ? -1 : 1) : 0;
        }

        Vector2 Reach(int side, float step, Vector2 shoulder)
        {
            // Stance is locked to a position on the actual curved bridge, not
            // a screen coordinate. During recovery the wrist swings wide.
            float cycle = Mathf.Floor(step);
            float planted = side > 0 ? .71f : .60f;
            float swing = Mathf.InverseLerp(planted, 1, step - cycle);
            float lift = Mathf.Sin(Mathf.PI * swing);
            int plant = (int)cycle * 2 - (side > 0 ? 1 : 0);
            float t = Mathf.SmoothStep(0, 1, swing);
            float from = layout.Strike(plant, out float x0) ? 1 - t : 0;
            float to = layout.Strike(plant + 2, out float x1) ? t : 0;
            float station = (plant + 2 * t) * VoidRoad.HalfStride + Mathf.Lerp(39, VoidRoad.Reach, from + to);
            var ledge = track.GetAtDistance(station);
            Vector2 forward = ledge.tangent;
            Vector2 outwards = side * new Vector2(forward.y, -forward.x);
            Vector2 edges = layout.At(station).edges;
            float rest = (side > 0 ? edges.y : -edges.x) + 3.9f;
            float reach = rest * (1 - from - to) + side * (from * x0 + to * x1);
            Vector2 palm = ledge.point + outwards * (reach + lift * 12);
            Vector2 wrist = palm - forward * 4.4f + outwards * 2;
            // Two bone solve with a small amount of foreshortening at full reach.
            Vector2 axis = wrist - shoulder;
            Vector2 normal = side * new Vector2(axis.y, -axis.x).normalized;
            float bend = Mathf.Sqrt(Mathf.Max(9, 34 * 34 - axis.sqrMagnitude * .25f));
            Vector2 elbow = shoulder + axis * .48f + normal * bend;
            Vector2 lower = (wrist - elbow).normalized;
            Vector2 camber = (wrist + elbow) * .5f + normal * 1.7f;
            Strand(shoulder, (shoulder + elbow) * .5f + normal * 2, elbow, 6.8f, 4.5f, 2.8f);
            Strand(elbow, camber, wrist, 3, 3.5f, 1.6f);
            Strand(wrist - lower, (wrist + palm) * .5f, palm + forward, 1.65f, 3.2f, 2.62f);

            // A low opposing thumb and four long, folding fingers. The pads
            // hook inwards on contact and uncurl as the arm lifts away.
            for (int i = 0; i < 5; ++i)
            {
                float finger = i - 2.5f;
                Vector2 root = palm + outwards * (finger * 1.26f);
                if (i == 0) root -= forward * 2;
                float length = i == 0 ? 4.2f : 8.4f - Mathf.Abs(i - 2) * 1.16f;
                Vector2 knuckle = root + forward * (.55f * length) + outwards * (finger * (.55f + .63f * lift));
                Vector2 tip = knuckle + forward * (length * (.32f + .26f * lift)) - outwards * (1.3f - finger * .46f);
                Vector2 start = i == 0 ? palm - forward * 2 : root - forward - .48f * outwards * finger;
                Finger(start, knuckle, tip);
            }
            return palm;
        }

        void Finger(Vector2 start, Vector2 knuckle, Vector2 tip)
        {
            // One tapered strip through the moving knuckle. Reserve the last
            // radius for a rounded pad, keeping the same reach and mid-point.
            const float radius = .36f;
            Vector2 control = 2 * knuckle - .5f * (start + tip);
            Vector2 direction = (tip - control).normalized;
            Vector2 pad = tip - direction * radius;
            Strand(start, control + direction * (.5f * radius), pad, 1.1f, .63f, radius);
        }

        void Strand(Vector2 a, Vector2 b, Vector2 c, float w1, float w2, float w3)
        {
            // Overlapping discs along the original curve merge at the wrist,
            // knuckles and fingertips before any light is applied.
            float spacing = Mathf.Max(Pitch, .45f * Mathf.Min(w1, w3));
            int count = Mathf.Max(1, Mathf.CeilToInt(2 * Mathf.Max((b-a).magnitude, (c-b).magnitude) / spacing));
            for (int i = 0; i <= count; i++)
            {
                float t = i / (float)count, u = 1 - t;
                Vector2 p = (u*u*a + 2*u*t*b + t*t*c - maskCenter) / Pitch + Vector2.one * (Pixels * .5f - .5f);
                float radius = (t < .5f ? Mathf.Lerp(w1,w2,2*t) : Mathf.Lerp(w2,w3,2*t-1)) / Pitch;
                int top = Mathf.Min(Pixels - 1, Mathf.FloorToInt(p.y + radius));
                for (int y = Mathf.Max(0, Mathf.CeilToInt(p.y - radius)); y <= top; ++y)
                {
                    float dy = p.y - y;
                    float dx = Mathf.Sqrt(Mathf.Max(0, radius * radius - dy * dy));
                    int first = Mathf.Max(0, Mathf.CeilToInt(p.x - dx));
                    int last = Mathf.Min(Pixels - 1, Mathf.FloorToInt(p.x + dx));
                    for (int x = first; x <= last; ++x) coverage[y * Pixels + x] = 255;
                }
            }
        }

        void Pair(Vector2 p, Vector2 n, float t)
        {
            p -= origin;
            points[vertices] = p - n; uv[vertices++] = new Vector2(-1, t);
            points[vertices] = p + n; uv[vertices++] = new Vector2(1, t);
        }
        void Link()
        {
            int a = vertices - 4;
            indices[triangles++] = a; indices[triangles++] = a+1; indices[triangles++] = a+2;
            indices[triangles++] = a+1; indices[triangles++] = a+2; indices[triangles++] = a+3;
        }

        public void Dispose()
        {
            Object.Destroy(noise);
            Object.Destroy(arms);
            Object.Destroy(quad);
            Object.Destroy(skin);
            foreach (var mat in materials) Object.Destroy(mat);
        }
    }
}
