using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    /// <summary>Substantial road hazards that require choosing a line through the stage.</summary>
    public sealed class RallyHazards : MonoBehaviour
    {
        public struct HazardSurface
        {
            public float GripMultiplier, Drag, Impact, YawKick;
            public bool IsOil;
        }
        struct Hazard
        {
            public Vector2 Position, Forward, Size;
            public int Kind;
            public float Distance, Lateral;
            public StormRoad.StrikeSite Site;
        }
        sealed class FlarePair
        {
            public float Distance;
            public float Intensity = 1;
            public Material Core, Spill;
        }
        static readonly int TintId = Shader.PropertyToID("_Color");
        static readonly Color FlareCore = new Color(1, .10f, .08f, .95f);
        static readonly Color FlareSpill = new Color(.68f, .012f, .025f, .39f);
        StormRoad storm;
        readonly List<Hazard> hazards = new List<Hazard>();
        readonly List<FlarePair> flarePairs = new List<FlarePair>();
        readonly List<Object> owned = new List<Object>();
        CircuitTrack track;
        RedlineBootstrap game;
        Material material, stormHazardMaterial;
        readonly Sprite[] rocks = new Sprite[RockStyles.Length];
        const int Rock = 0, Oil = 1, Fence = 2, Barrier = 3, Tree = 4, Gate = 5;
        static readonly string[] Warnings = { "ROCKS ON ROAD", "OIL SPILL", "FENCE ON ROAD", "BARRICADE", "FALLEN TREE" };
        Sprite oil, fence, slab, glow, barrier, tree;
        const float GateReach = 14f;
        // Ignore the mirrors and outer lip of the fenders when threading a slot.
        const float GateHalfCar = .84f;
        static bool FitsGate(Hazard gate, float x) => Mathf.Abs(x) <= gate.Size.x * .5f - GateHalfCar;
        LevelThreeAtmosphere pass;
        readonly List<Hazard> gates = new List<Hazard>();
        public int GateCount => gates.Count;
        public float GateDistance(int index) => gates[index].Distance;

        public bool InGate(int index, Vector2 point)
        {
            var gate = gates[index];
            Vector2 delta = point - gate.Position;
            Vector2 right = new Vector2(gate.Forward.y, -gate.Forward.x);
            // At top speed the car still takes several physics steps to cross this band.
            return Mathf.Abs(Vector2.Dot(delta, gate.Forward)) <= .8f &&
                FitsGate(gate, Vector2.Dot(delta, right));
        }
        public int HazardCount => hazards.Count;
        public int LayoutSeed { get; private set; }
        public int OilCount { get; private set; }
        public int RockCount { get; private set; }
        public int FenceCount { get; private set; }
        public Vector2[] HazardPositions { get; private set; }
        public float[] HazardDistances { get; private set; }
        public string[] HazardLabels { get; private set; }
        public Vector2[] HazardSizes { get; private set; }
        public int[] HazardKinds { get; private set; }
        public float HazardLateral(int index) => hazards[index].Lateral;
        public float MinimumClearWidth { get; private set; } = float.MaxValue;
        public Vector2 TunnelEntrance { get; private set; }
        public Vector2 TunnelEnd { get; private set; }

        public void Initialize(CircuitTrack road)
        {
            track = road;
            game = track.GetComponentInParent<RedlineBootstrap>();
            material = new Material(Resources.Load<Shader>("RedlineUnlit"));
            material.SetFloat("_NightEmission", .24f); owned.Add(material);
            if (track.IsGriefer)
            {
                storm = new StormRoad(this, track, game, owned);
                stormHazardMaterial = new Material(material);
                stormHazardMaterial.SetFloat("_NightEmission", 0);
                stormHazardMaterial.SetFloat("_NightHazard", 1);
                owned.Add(stormHazardMaterial);
            }
            for (int i = 0; i < rocks.Length; i++) rocks[i] = MakeSprite(0, i);
            oil = MakeSprite(Oil);
            if (!track.IsGriefer) fence = MakeSprite(Fence);
            slab = MakeSprite(3); glow = MakeSprite(4);
            if (track.IsLevelThree) BuildLevelThree();
            else BuildEarlierLevels();
            LayoutSeed = ChooseLayoutSeed();
            if (LayoutSeed != 0) ShuffleLayout(new System.Random(LayoutSeed));
            if (track.Nightmare) TightenRoute();
            HazardPositions = new Vector2[hazards.Count];
            HazardDistances = new float[hazards.Count]; HazardLabels = new string[hazards.Count];
            HazardSizes = new Vector2[hazards.Count]; HazardKinds = new int[hazards.Count];
            for (int i = 0; i < hazards.Count; i++)
            {
                // Assign silhouettes in driving order, including the infill between traffic encounters.
                hazards[i] = BuildObstacle(hazards[i]);
                HazardPositions[i] = hazards[i].Position; HazardDistances[i] = hazards[i].Distance;
                HazardSizes[i] = hazards[i].Size; HazardKinds[i] = hazards[i].Kind;
                if (hazards[i].Kind == Gate)
                {
                    float opening = hazards[i].Lateral;
                    HazardLabels[i] = opening < -1 ? "GATE LEFT" : opening > 1 ? "GATE RIGHT" : "GATE CENTER";
                    continue;
                }
                string escape = hazards[i].Lateral > 0 ? "LEFT" : "RIGHT";
                HazardLabels[i] = (hazards[i].Site != null ? "FALLEN PYLON" : Warnings[hazards[i].Kind]) + " / KEEP " + escape;
            }
            BuildTunnel();
            if (track.IsGriefer)
            {
                BuildRoadMarkers();
                storm.BuildTunnel(material, slab, glow);
            }
            else BuildRoadPaint();
        }

        // Extend existing choices instead of asking for another reversal in a
        // short gap. Work after shuffling so each pair shares its actual clear side.
        void TightenRoute()
        {
            int original = hazards.Count;
            for (int i = 1; i < original; i++)
            {
                Hazard a = hazards[i-1], b = hazards[i];
                float span = b.Distance - a.Distance;
                float middle = a.Distance + span * .5f;
                if (track.IsLevelThree)
                {
                    if (a.Kind == Gate || b.Kind == Gate || a.Lateral * b.Lateral <= 0) continue;
                    // Leave each traffic crossing and both gate approaches untouched.
                    if (Mathf.Abs(Mathf.Repeat(middle - 250 + 175, 350) - 175) < 42) continue;
                    Add(middle, Mathf.Sign(a.Lateral) * .95f, Rock);
                }
                else if (track.IsGriefer)
                {
                    if (span < 34 || span > 70 || a.Lateral * b.Lateral <= 0 ||
                        GrieferTraffic.IsTrafficZone(middle)) continue;
                    Add(middle, Mathf.Sign(a.Lateral) * .8f, Rock);
                }
                else if (span >= 84)
                {
                    // Extend unpaired highway obstructions toward the centreline.
                    Add(b.Distance - 24, Mathf.Sign(b.Lateral) * 1.05f, Rock);
                }
            }
            hazards.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        }

        int ChooseLayoutSeed()
        {
            // Replay a particular layout in the full-drive check without changing preferences.
            string[] args = System.Environment.GetCommandLineArgs();
            int index = System.Array.IndexOf(args, "--layout-seed");
            if (index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out int seed) && seed >= 0)
                return seed;
            if (!game || !game.Menu || !game.Menu.RandomLayout) return 0;
            return 1 + (System.Guid.NewGuid().GetHashCode() & 0x3fffffff);
        }

        // Roll once at course construction. Keep all authored distances, including traffic
        // buffers, and move the logical hazards before deriving sprites, collisions and notes.
        void ShuffleLayout(System.Random random)
        {
            int mirror = 1;
            for (int i = 0; i < hazards.Count; i++)
            {
                Hazard h = hazards[i];
                // Mirror a whole group, changing direction only across a long clear
                // stretch or a center gate. Close pairs keep their shared escape lane.
                bool centerGate = h.Kind == Gate && h.Lateral == 0;
                if (i == 0 || centerGate || h.Distance - hazards[i - 1].Distance >= 80)
                    mirror = random.Next(2) == 0 ? -1 : 1;

                float lateral;
                if (centerGate) lateral = random.Next(-5, 6) * .1f;
                else
                {
                    // Bound gate offsets by the original 3.6 m maximum. Even the
                    // widest tree at its innermost position leaves 3.45 m of road.
                    float offset = h.Kind == Gate ? random.Next(25, 37) * .1f :
                        Mathf.Abs(h.Lateral) + random.Next(-3, 5) * .1f;
                    lateral = mirror * Mathf.Sign(h.Lateral) * offset;
                }
                h.Position += new Vector2(h.Forward.y, -h.Forward.x) * (lateral - h.Lateral);
                h.Lateral = lateral;
                hazards[i] = h;
            }
        }

        void BuildEarlierLevels()
        {
            // Spacing follows the route length. Alternating intrusions make the
            // driver change line rather than cruise past tiny shoulder props.
            int[] kinds = { 0, 1, 2, 0, 2, 1 };
            if (track.IsGriefer)
            {
                // Keep the clear side consistent through a pocket. Reserve the
                // traffic crossings and leave the first metres of both portals clear.
                foreach (var site in StormRoad.Layout)
                {
                    if (GrieferTraffic.IsTrafficZone(site.distance)) continue;
                    Add(site.distance, site.lateral, site.oil ? Oil : Rock, site.strike);
                }
                return;
            }
            for (int i = 0; i < 24; i++)
            {
                int kind = kinds[i % kinds.Length];
                float side = (i & 1) == 0 ? 1 : -1;
                float lateral = side * (kind == Rock ? 1.5f : kind == Oil ? 1.55f : 1.7f);
                float distance = track.Length * (.035f + i * .039f);
                if (i % 4 == 1 || i % 4 == 2)
                    Add(distance - (27 + i % 7), side * (2.1f + .2f * (i % 5)), Rock);
                Add(distance, lateral, kind);
            }
        }

        internal void ResetStorm() => storm?.Reset();

        internal bool StepStorm(float station, float lateral) => storm.Step(station, lateral);

        internal bool PendingStrike(int index) => hazards[index].Site?.Pending == true;

        void BuildLevelThree()
        {
            barrier = MakeSprite(5);
            tree = MakeSprite(6);
            pass = gameObject.AddComponent<LevelThreeAtmosphere>();
            pass.Initialize(game);
            // Start distance, first clear side (-1 left, +1 right), obstacles before and
            // after the gate, and offset of the opening. Every retry uses the same lines.
            Section(60,   -1, Rock, Barrier,  2.6f);
            Section(150,  -1, Tree, Rock,    -3.1f);
            Section(240,   1, Barrier, Fence, -2.8f);
            Section(333,   1, Rock, Tree,      0f);
            Section(424,  -1, Fence, Barrier,  3.3f);
            Section(510,   1, Rock, Barrier, -3.2f);
            Section(600,   1, Barrier, Tree,   3.5f);
            Section(690,  -1, Oil, Fence,      0f);
            Section(780,  -1, Rock, Barrier,  3.1f);
            Section(874,   1, Tree, Rock,    -3.4f);
            Section(962,   1, Barrier, Tree, -3.3f);
            Section(1052, -1, Rock, Fence,     0f);
            Section(1140,  1, Tree, Rock,    -3.6f);
            Section(1228,  1, Rock, Barrier, -3.1f);
            Section(1315, -1, Barrier, Tree,  3.2f);
            Section(1403,  1, Rock, Oil,       0f);
            Section(1495, -1, Fence, Rock,    3.5f);
            Section(1583, -1, Tree, Barrier,  3.3f);
            Section(1670,  1, Rock, Fence,   -3.5f);
            Section(1758, -1, Barrier, Rock,   0f);
            Section(1846, -1, Tree, Rock,     3.2f);
            Section(1932,  1, Barrier, Fence, -3.4f);
            Section(2020, -1, Tree, Barrier,  3.6f);
            Section(2108, -1, Rock, Tree,     3.2f);
            Section(2196,  1, Barrier, Rock,   0f);
            Section(2284,  1, Rock, Barrier, -3.6f);
            Section(2370, -1, Fence, Tree,    3.2f);
            Section(2456, -1, Rock, Barrier,  3.5f);
            Section(2542,  1, Tree, Rock,    -3.5f);
            Section(2628,  1, Barrier, Tree, -3.4f);
        }

        void Section(float start, int side, int first, int last, float opening)
        {
            Add(start, -side * 1.35f, first);
            Add(start + 30, opening, Gate);
            // Force a reversal after a side gate. Center gates feed the opposite lane.
            int exitSide = opening == 0 ? -side : opening > 0 ? -1 : 1;
            Add(start + 58, -exitSide * 1.35f, last);
        }

        Hazard BuildGate(Hazard h)
        {
            // Position denotes the open slot. Both arms share one warning and one collision test.
            float width = GateCount < 10 ? 4.5f : GateCount < 20 ? 4f : 3.5f;
            if (track.Nightmare) width -= .2f;
            h.Size = new Vector2(width, 2.1f);
            gates.Add(h);
            MinimumClearWidth = Mathf.Min(MinimumClearWidth, width);
            var lights = MakeEmissive(LevelThreeAtmosphere.LampColor);
            pass.RegisterGate(lights);
            Vector2 right = new Vector2(h.Forward.y, -h.Forward.x);
            for (int side = -1; side <= 1; side += 2)
            {
                float span = GateReach - width * .5f - side * h.Lateral;
                Vector2 edge = h.Position + right * (side * width * .5f);
                // Split long arms so the painted stripes keep a consistent scale.
                int panels = Mathf.CeilToInt(span / 7f);
                float length = span / panels;
                for (int j = 0; j < panels; j++)
                    Draw("Gate rail", barrier, edge + right * (side * length * (j + .5f)),
                        h.Forward, new Vector2(length / .96f, h.Size.y), Color.white, 5);
                Vector2 lamp = edge + right * (side * .17f);
                Draw("Gate reflection", glow, lamp - h.Forward * 1.6f, h.Forward,
                    new Vector2(5.4f, 13), new Color(.26f, .88f, 1, .18f), 4).sharedMaterial = lights;
                Draw("Gate marker", glow, lamp, h.Forward,
                    new Vector2(1.1f, 3.4f), Color.white, 6).sharedMaterial = lights;
            }
            return h;
        }

        // A single static batch, tucked below every obstacle and gate reflection.
        // The highway has weathered amber dashes and occasional reflector posts.
        // The pass uses pairs of short cold ticks to give a sense of speed.
        void BuildRoadPaint()
        {
            bool cold = track.IsLevelThree;
            var points = new List<Vector3>();
            var colors = new List<Color32>();
            var indices = new List<int>();
            float spacing = cold ? 14 : 12;
            for (int i = 1; i * spacing < track.Length - 100; i++)
            {
                var road = track.GetAtDistance(i * spacing);
                Vector2 right = new Vector2(road.tangent.y, -road.tangent.x);
                if (!cold && i % 17 != 0)
                    Stamp(road.point, .15f, 3.4f, new Color(.63f,.46f,.2f,.29f + .085f * (i % 4)));
                if (!cold && i % 3 != 1) continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 p = road.point + right * ((track.roadHalfWidth + (cold ? .28f : 1.24f)) * side);
                    if (cold)
                    {
                        Stamp(p, .4f, .17f, new Color(.32f,.85f,.87f,.62f));
                        Stamp(p - road.tangent * .72f, .4f, .12f, new Color(.21f,.68f,.75f,.42f));
                    }
                    else
                    {
                        Stamp(p, .31f, .56f, new Color(.034f,.036f,.041f,.94f));
                        Stamp(p - road.tangent * .14f, .26f, .15f, new Color(.96f,.81f,.48f,.91f));
                    }
                }

                void Stamp(Vector2 center, float width, float length, Color tint)
                {
                    int v = points.Count;
                    Vector2 w = right * (.5f * width), h = road.tangent * (.5f * length);
                    points.Add(center - w - h); points.Add(center + w - h);
                    points.Add(center - w + h); points.Add(center + w + h);
                    for (int j = 0; j < 4; j++) colors.Add(tint);
                    indices.Add(v); indices.Add(v+2); indices.Add(v+1);
                    indices.Add(v+1); indices.Add(v+2); indices.Add(v+3);
                }
            }
            var mesh = new Mesh { name = cold ? "Pass edge marks" : "Highway markings" };
            owned.Add(mesh);
            mesh.SetVertices(points); mesh.SetColors(colors); mesh.SetTriangles(indices, 0);
            mesh.UploadMeshData(true);
            var paint = new GameObject(mesh.name);
            paint.transform.SetParent(transform, false);
            paint.transform.localPosition = Vector3.back * .03f;
            paint.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = paint.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = 3;
        }

        void BuildRoadMarkers()
        {
            // Leave the first hairpin and stretches between encounters free of fixed lights.
            foreach (float progress in new[] { .025f, .094f, .20f, .40f, .61f, .80f })
            {
                var pair = new FlarePair
                {
                    Distance = track.Length * progress,
                    Core = MakeEmissive(FlareCore),
                    Spill = MakeEmissive(FlareSpill)
                };
                flarePairs.Add(pair);
                var road = track.GetAtDistance(pair.Distance);
                Vector2 right = new Vector2(road.tangent.y, -road.tangent.x);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 position = road.point + right * (track.roadHalfWidth + .35f) * side;
                    Draw("Red road flare spill", glow, position, road.tangent, new Vector2(16, 23),
                        Color.white, 4).sharedMaterial = pair.Spill;
                    Draw("Red road flare", glow, position, road.tangent, new Vector2(.85f, 2.2f),
                        Color.white, 6).sharedMaterial = pair.Core;
                }
            }
        }

        void LateUpdate()
        {
            if (flarePairs.Count == 0 || !game || !game.Rally) return;
            float progress = game.Rally.ProgressDistance;
            foreach (var pair in flarePairs)
            {
                float intensity = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(pair.Distance + 1, pair.Distance + 28, progress));
                if (Mathf.Approximately(pair.Intensity, intensity)) continue;
                pair.Intensity = intensity;
                SetFlareIntensity(pair.Core, FlareCore, intensity);
                SetFlareIntensity(pair.Spill, FlareSpill, intensity);
            }
        }

        static void SetFlareIntensity(Material lamp, Color tint, float strength)
        {
            tint.a *= strength;
            lamp.SetColor(TintId, tint);
        }

        void Add(float distance, float lateral, int kind, bool strike = false)
        {
            if (distance > track.Length - (strike ? 85 : 120)) return;
            var point = track.GetAtDistance(distance);
            var right = new Vector2(point.tangent.y, -point.tangent.x);
            hazards.Add(new Hazard { Position = point.point + right * lateral, Forward = point.tangent,
                Kind = kind, Distance = distance, Lateral = lateral, Site = strike ? new StormRoad.StrikeSite() : null });
        }

        Hazard BuildObstacle(Hazard hazard)
        {
            if (hazard.Kind == Gate) return BuildGate(hazard);
            string name;
            Sprite sprite;
            bool mirror = false;
            switch (hazard.Kind)
            {
                case Rock:
                    int variant = RockCount % rocks.Length;
                    float scale = .94f + .02f * (Mathf.RoundToInt(hazard.Distance) % 7);
                    hazard.Size = RockStyles[variant].Size * (track.IsLevelThree ? 1.16f * scale : scale);
                    sprite = rocks[variant]; name = RockStyles[variant].Name;
                    mirror = (RockCount / rocks.Length & 1) != 0;
                    RockCount++;
                    break;
                case Oil:
                    hazard.Size = new Vector2(8, 12.5f);
                    sprite = oil; name = "Oil spill"; mirror = (OilCount++ & 1) != 0;
                    break;
                case Fence:
                    hazard.Size = new Vector2(7, 1.7f);
                    sprite = fence; name = "Broken roadside fence"; FenceCount++;
                    break;
                case Barrier:
                    hazard.Size = new Vector2(7.6f, 2.1f);
                    sprite = barrier; name = "Striped barricade";
                    break;
                default:
                    hazard.Size = new Vector2(8.3f, 3.2f);
                    sprite = tree; name = "Fallen pine"; mirror = hazard.Lateral > 0;
                    break;
            }
            MinimumClearWidth = Mathf.Min(MinimumClearWidth, track.roadHalfWidth + Mathf.Abs(hazard.Lateral) - hazard.Size.x * .5f);
            var obstacle = Draw(name, sprite, hazard.Position, hazard.Forward, hazard.Size, Color.white, 5);
            obstacle.flipX = mirror;
            if (stormHazardMaterial) obstacle.sharedMaterial = stormHazardMaterial;
            if (hazard.Site != null)
                storm.BuildSite(hazard.Site, hazard.Distance, hazard.Lateral, obstacle, slab);
            return hazard;
        }

        public HazardSurface Sample(Vector2 position)
        {
            var result = new HazardSurface { GripMultiplier = 1 };
            foreach (var h in hazards)
            {
                // All narrow-phase shapes fit in this radius, including gate rails.
                Vector2 delta = position - h.Position;
                if (delta.sqrMagnitude > 16 * 16 || h.Site?.Pending == true) continue;
                Vector2 right = new Vector2(h.Forward.y, -h.Forward.x);
                float x = Vector2.Dot(delta, right), y = Vector2.Dot(delta, h.Forward);
                // The fallen mast bridges the rubble and shoulder on the blocked side.
                if (h.Site != null && Mathf.Abs(y) <= 1.88f && x * h.Lateral >= 0 && Mathf.Abs(x) <= h.Site.Reach + .88f)
                {
                    result.Impact = .68f;
                    result.YawKick = x >= 0 ? 85 : -85;
                    continue;
                }
                float radiusX = h.Size.x * .5f + .88f, radiusY = h.Size.y * .5f + 1.65f;
                if (h.Kind == Gate)
                {
                    // Round the inside corners so the driver can turn as the tail clears.
                    if (Mathf.Abs(y) > 1.65f || Mathf.Abs(x + h.Lateral) > GateReach + GateHalfCar) continue;
                    if (FitsGate(h, x)) continue;
                    float intoSlot = Mathf.Max(0, h.Size.x * .5f - Mathf.Abs(x));
                    float pastFace = Mathf.Max(0, Mathf.Abs(y) - .81f);
                    if (intoSlot * intoSlot + pastFace * pastFace >= GateHalfCar * GateHalfCar) continue;
                }
                else if (h.Kind == Barrier || h.Kind == Tree)
                {
                    // The ends of long obstacles should still register a hit.
                    float end = Mathf.Max(0, Mathf.Abs(x) - h.Size.x * .47f);
                    float depth = 1.65f + h.Size.y * .31f;
                    if (end * end / (.88f * .88f) + y * y / (depth * depth) > 1) continue;
                }
                else if (x * x / (radiusX * radiusX) + y * y / (radiusY * radiusY) > 1) continue;
                if (h.Kind == Oil) { result.IsOil = true; result.GripMultiplier = .34f; result.Drag = 2.8f; }
                else { result.Impact = h.Kind == 0 ? .68f : .48f; result.YawKick = x >= 0 ? 85 : -85; }
            }
            return result;
        }

        /// <summary>A smooth clear-side line used by the optional complete-drive QA.</summary>
        public float SafeLateralOffsetAt(float distance)
        {
            if (track.IsLevelThree)
            {
                float previous = 5, side = 0;
                foreach (var h in hazards)
                {
                    float next = h.Kind == Gate ? h.Lateral : h.Lateral > 0 ? -4.55f : 4.55f;
                    if (distance <= h.Distance)
                        return Mathf.SmoothStep(side, next, Mathf.InverseLerp(previous + 3, h.Distance - 3, distance));
                    previous = h.Distance;
                    side = next;
                }
                return Mathf.SmoothStep(side, 0, Mathf.InverseLerp(previous + 6, previous + 60, distance));
            }
            float offset = 0, strongest = 0;
            foreach (var h in hazards)
            {
                float ahead = h.Distance - distance;
                float approach = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(80, 28, ahead));
                float release = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(12, 55, -ahead));
                float weight = approach * release;
                if (weight <= strongest) continue;
                strongest = weight;
                float clearance = h.Kind == 0 ? 4.2f : h.Kind == 1 ? 5.0f : 4.8f;
                offset = (h.Lateral > 0 ? -1 : 1) * clearance * weight;
            }
            return offset;
        }

        void BuildTunnel()
        {
            var entry = track.GetAtDistance(track.Length - 35);
            Vector2 f = entry.tangent, r = new Vector2(f.y, -f.x);
            float halfWidth = track.roadHalfWidth;
            TunnelEntrance = entry.point; TunnelEnd = track.GetAtDistance(track.Length).point;
            Draw("Tunnel dark interior", slab, entry.point + f * 21, f, new Vector2(halfWidth * 2, 42), new Color(.045f,.052f,.062f), 6);
            for (int side = -1; side <= 1; side += 2)
            {
                Draw("Tunnel concrete wall", slab, entry.point + f * 20 + r * (side * (halfWidth + 1.2f)), f,
                    new Vector2(2.4f, 46), new Color(.48f,.49f,.49f), 18);
                Draw("Tunnel entrance pillar", slab, entry.point + r * (side * (halfWidth + 1.2f)), f,
                    new Vector2(3, 4), new Color(.59f,.59f,.54f), 19);
                Color marker = track.IsGriefer ? new Color(1, .48f, .16f, .95f) : new Color(1,.84f,.49f,.9f);
                Draw("Tunnel marker", glow, entry.point - f * 1.2f + r * (side * (halfWidth + .3f)), f,
                    new Vector2(1, 1.8f), marker, 21, true);
            }
            // The car is visibly swallowed by the roof during its guided finish.
            Draw("Tunnel roof", slab, entry.point + f * 27, f, new Vector2(halfWidth * 2 + 5, 36), new Color(.20f,.23f,.25f), 20);
            Draw("Tunnel portal lintel", slab, entry.point + f * 8.6f, f, new Vector2(halfWidth * 2 + 5, 2.4f), new Color(.47f,.48f,.45f), 21);
            if (track.IsGriefer || track.IsLevelThree)
            {
                Draw("Warm tunnel approach", glow, entry.point - f * 45, f, new Vector2(54, 150),
                    new Color(.75f, .30f, .055f, .20f), 4, true);
                Draw("Tunnel threshold light", glow, entry.point - f * 6, f, new Vector2(halfWidth * 2.7f, 33),
                    new Color(1, .45f, .11f, .39f), 7, true);
                Draw("Steady tunnel lintel light", glow, entry.point + f * 8.4f, f, new Vector2(halfWidth * 1.75f, .78f),
                    new Color(1, .59f, .21f, .8f), 22, true);
            }
        }

        Material MakeEmissive(Color tint)
        {
            var lamp = new Material(material);
            lamp.SetFloat("_NightEmission", 1);
            lamp.SetColor(TintId, tint);
            owned.Add(lamp);
            return lamp;
        }

        internal SpriteRenderer Draw(string title, Sprite sprite, Vector2 position, Vector2 forward, Vector2 size, Color tint, int order, bool emissive = false)
        {
            var child = new GameObject(title); child.transform.SetParent(transform, false);
            child.transform.position = new Vector3(position.x, position.y, -order * .01f);
            child.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(forward.y, forward.x) * Mathf.Rad2Deg - 90);
            child.transform.localScale = new Vector3(size.x, size.y, 1);
            var renderer = child.AddComponent<SpriteRenderer>(); renderer.sprite = sprite;
            renderer.sharedMaterial = material; renderer.color = tint; renderer.sortingOrder = order;
            if (emissive)
            {
                renderer.color = Color.white;
                renderer.sharedMaterial = MakeEmissive(tint);
            }
            return renderer;
        }

        // Dimensions are in road metres. Each stone is (centre X/Y, radii X/Y, horizontal shear)
        // in the sprite's -1..1 square, back to front. Keep the overall outline close to the hit ellipse.
        sealed class RockStyle
        {
            public readonly string Name;
            public readonly Vector2 Size;
            public readonly Color Tint;
            public readonly (float X, float Y, float Rx, float Ry, float Lean)[] Stones;

            public RockStyle(string name, float width, float length, Color tint,
                params (float X, float Y, float Rx, float Ry, float Lean)[] stones)
            {
                Name = name;
                Size = new Vector2(width, length);
                Tint = tint;
                Stones = stones;
            }
        }

        static readonly RockStyle[] RockStyles =
        {
            new RockStyle("Granite boulder", 4.1f, 4.4f, new Color(.94f, .98f, 1f),
                (-.03f, .03f, .93f, .91f, .13f), (.62f, -.57f, .23f, .20f, -.2f),
                (.34f, -.80f, .12f, .10f, .2f), (-.78f, .53f, .12f, .14f, -.3f)),
            new RockStyle("Split boulder", 5.5f, 3.7f, new Color(1f, .91f, .79f),
                (-.41f, .08f, .51f, .80f, .16f), (.39f, -.08f, .53f, .80f, .21f),
                (-.18f, -.73f, .21f, .19f, -.3f), (.12f, .73f, .22f, .18f, .25f)),
            new RockStyle("Rockfall debris", 5.1f, 5.3f, new Color(.89f, .94f, 1f),
                (-.12f, .66f, .40f, .31f, .26f), (.46f, .46f, .31f, .35f, -.22f),
                (-.60f, .28f, .33f, .41f, .34f), (.66f, -.13f, .30f, .37f, .15f),
                (-.49f, -.37f, .39f, .36f, -.25f), (.04f, .08f, .50f, .48f, -.18f),
                (.32f, -.48f, .40f, .33f, .32f), (-.11f, -.69f, .26f, .26f, .17f),
                (-.86f, -.11f, .11f, .12f, -.1f), (.77f, .43f, .12f, .13f, .2f)),
            new RockStyle("Fractured slab", 5.8f, 3.4f, new Color(.87f, .92f, .96f),
                (.12f, .43f, .73f, .45f, -.32f), (-.15f, -.19f, .79f, .55f, -.30f),
                (.59f, -.26f, .32f, .37f, -.25f), (.02f, -.72f, .43f, .19f, -.3f),
                (-.67f, .48f, .16f, .20f, -.2f)),
            new RockStyle("Sandstone outcrop", 4.9f, 4.7f, new Color(1f, .86f, .72f),
                (.02f, .39f, .66f, .57f, .20f), (-.45f, -.18f, .51f, .58f, -.13f),
                (.36f, -.27f, .56f, .59f, .25f), (-.16f, -.80f, .18f, .14f, .1f),
                (.72f, .40f, .19f, .23f, -.2f)),
            new RockStyle("Slate ridge", 3.9f, 6.1f, new Color(.84f, .92f, 1f),
                (.31f, .54f, .46f, .38f, -.22f), (-.26f, .19f, .63f, .60f, .38f),
                (.51f, -.13f, .42f, .44f, .14f), (-.08f, -.52f, .58f, .41f, .34f),
                (-.76f, -.36f, .14f, .16f, -.1f), (.51f, -.67f, .13f, .12f, -.4f))
        };

        static Color RockPixel(RockStyle style, float x, float y, float noise)
        {
            Color pixel = Color.clear;
            for (int i = 0; i < style.Stones.Length; i++)
            {
                var stone = style.Stones[i];
                float v = (y - stone.Y) / stone.Ry;
                if (Mathf.Abs(v) > 1.12f) continue;
                float u = (x - stone.X - stone.Lean * (y - stone.Y)) / stone.Rx;
                // Offset the crown and break up the silhouette with unequal fracture planes.
                float chip = .035f * Mathf.Sin(13*u + 8*v + i) + .018f * Mathf.Sin(19*v - 7*u);
                float left = -u + .12f*v, right = u - .08f*v;
                float upper = Mathf.Max(v + .08f*u, .74f*v - .63f*u);
                float lower = Mathf.Max(-v - .15f*u, .71f*u - .78f*v);
                float edge = Mathf.Max(Mathf.Max(left, right), Mathf.Max(upper, lower));
                edge = Mathf.Max(edge, Mathf.Max(.82f*u + .56f*v, -.62f*u - .73f*v));
                edge += chip + noise * .026f;
                if (edge > 1.10f) continue;
                if (edge > .97f)
                {
                    float shadow = (1.10f - edge) * 4f;
                    if (pixel.a == 0) pixel = new Color(.06f, .05f, .05f, shadow);
                    else pixel = Color.Lerp(pixel, new Color(.06f, .05f, .05f, pixel.a), shadow);
                    continue;
                }
                float ridge = v - .31f*u + chip;
                float shade = ridge > .13f ? .73f : .58f;
                if (upper > .65f + chip) shade = .87f;
                if (left > .61f + .23f*v) shade = .66f;
                if (right > .46f + .35f*v) shade = .39f;
                if (lower > .52f - .16f*u + chip) shade = .25f;
                if (edge > .88f) shade *= .54f;
                // A thin fault with a lit lip across the large stones.
                float seam = u + .40f*v + .15f - .34f*Mathf.Abs(v - .20f) + chip;
                if (stone.Rx > .45f && v > -.29f && Mathf.Abs(seam) < .052f)
                    shade *= seam < .016f ? .42f : 1.16f;
                shade += noise * .08f - .025f * (i % 4);
                pixel = style.Tint * new Color(shade * .93f, shade, shade * 1.05f, 1);
            }
            return pixel;
        }

        static Color OilPixel(float x, float y, float radius)
        {
            // Warped shoreline, with a few beads separated from the main pool.
            float warp = .065f*Mathf.Sin(10*y+3*x) + .042f*Mathf.Sin(13*x-5*y)
                + .019f*Mathf.Sin(23*y+11*x) + .013f*Mathf.Cos(30*x-19*y);
            float d = radius + warp - .85f;
            d = Mathf.Min(d, Vector2.Distance(new Vector2(x,y), new Vector2(.67f,.66f))-.046f);
            d = Mathf.Min(d, Vector2.Distance(new Vector2(x,y), new Vector2(-.80f,.47f))-.057f);
            d = Mathf.Min(d, Vector2.Distance(new Vector2(x,y), new Vector2(-.69f,.64f))-.027f);
            if (d > .015f) return Color.clear;

            // Thin-film bands follow the flow of the oil over a near-black base.
            float flow = radius + warp*.65f + .14f*Mathf.Sin(5*x+3*y) - .09f*y;
            float phase = flow*19 + 2*Mathf.Sin(7*y-2*x);
            float film = .5f+.5f*Mathf.Cos(phase);
            Color tint = Color.Lerp(new Color(.16f,.60f,.67f), new Color(.67f,.26f,.62f), film);
            tint = Color.Lerp(tint, new Color(.88f,.64f,.29f), Mathf.Max(0, Mathf.Sin(phase-1.1f))*.62f);
            float sheen = Mathf.Pow(.5f+.5f*Mathf.Sin(flow*12+2*x), 3);
            Color color = Color.Lerp(new Color(.022f,.024f,.05f), tint, .07f + .64f*sheen);
            float glint = Mathf.Clamp01(1 - Mathf.Abs(d+.041f)*49);
            color = Color.Lerp(color, new Color(.76f,.87f,.97f), glint * Mathf.Clamp01(y-x+.18f));
            color.a = 1 - Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.018f,.015f,d));
            return color;
        }

        Sprite MakeSprite(int kind, int variant = 0)
        {
            const int n = 128;
            var texture = new Texture2D(n,n,TextureFormat.RGBA32,true) { name = "Rally surface " + kind,
                filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[n*n]; uint seed = 43739u + (uint)kind * 73 + (uint)variant * 101;
            for (int y=0;y<n;y++) for (int x=0;x<n;x++)
            {
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float noise = (seed & 65535)/65535f-.5f;
                float px=(x+.5f)/n*2-1, py=(y+.5f)/n*2-1;
                float radius=Mathf.Sqrt(px*px+py*py);
                Color c;
                if (kind==0) c = RockPixel(RockStyles[variant], px, py, noise);
                else if (kind==Oil) c = OilPixel(px, py, radius);
                else if (kind==2) c = FencePixel(px, py, noise);
                else if (kind==5) c = BarrierPixel(px, py, noise);
                else if (kind==6) c = TreePixel(px, py, noise);
                else if (kind==4) c=new Color(1,1,1,Mathf.Pow(Mathf.Clamp01(1-radius*radius),2));
                else c=new Color(1+noise*.07f,1+noise*.07f,1+noise*.07f,1);
                pixels[y*n+x]=c;
            }
            texture.SetPixels(pixels); owned.Add(texture);
            texture.Apply(true, true);
            var sprite = Sprite.Create(texture, new Rect(0,0,n,n), Vector2.one*.5f, n, 0, SpriteMeshType.FullRect);
            owned.Add(sprite);
            return sprite;
        }

        static Color BarrierPixel(float x, float y, float noise)
        {
            float u = Mathf.Abs(x), v = Mathf.Abs(y);
            // Reflective diagonals, amber end caps and two dark stabilising feet.
            if (Mathf.Abs(u - .80f) < .09f && Mathf.Abs(y - .54f) < .19f)
                return new Color(1, .80f, .24f);
            if (u < .96f && v < .49f)
            {
                if (v > .39f || u > .91f) return new Color(.22f, .22f, .19f);
                Color stripe = Mathf.Repeat((x + y * .24f) * 3.2f, 1) < .5f ?
                    new Color(1, .39f, .07f) : new Color(.98f, .94f, .80f);
                return Color.Lerp(stripe, Color.black, Mathf.Clamp01(.10f - y * .23f + noise * .08f));
            }
            if (Mathf.Abs(u - .8f) < .105f && v < .91f) return new Color(.18f, .19f, .19f);
            return Color.clear;
        }

        static Color FencePixel(float x, float y, float noise)
        {
            // Two weathered boards split at different points, with square saddle posts.
            float post = Mathf.Abs(x + y * .022f) - .69f;
            bool upright = Mathf.Abs(post) < .085f && Mathf.Abs(y) < .91f;
            float split = y > 0 ? .22f : -.13f;
            float cut = x - split + .052f * Mathf.Sin(44*y) + .019f * noise;
            float offset = x < split ? -.11f*x : .32f*x - .19f;
            float rail = y - offset - (y > 0 ? .34f : -.34f);
            if (Mathf.Abs(x) < .955f && Mathf.Abs(rail) < .218f && Mathf.Abs(cut) > .043f)
            {
                if (rail < -.137f) return new Color(.25f,.15f,.10f);
                if (Mathf.Abs(cut) < .10f || rail > .168f) return new Color(.97f,.82f,.56f);
                if (post*post + rail*rail*.06f < .0012f)
                    return rail > .05f ? new Color(.82f,.82f,.75f) : new Color(.16f,.13f,.11f);
                float grain = .055f * Mathf.Sin(rail*68 + 3*Mathf.Sin(x*5)) + noise*.10f;
                return new Color(.78f+grain, .63f+grain, .44f+grain);
            }
            if (upright)
            {
                if (Mathf.Abs(y) > .78f) return new Color(.91f,.69f,.39f);
                if (Mathf.Abs(y) > .61f) return new Color(.80f,.24f,.08f);
                return post > .034f ? new Color(.29f,.17f,.10f) : new Color(.52f,.33f,.19f);
            }
            return (Mathf.Abs(rail+.08f) < .25f && Mathf.Abs(x) < .97f) || Mathf.Abs(post) < .09f
                ? new Color(.025f,.02f,.016f,.54f) : Color.clear;
        }

        // Base, tip and needle spread of the snapped pine's largest boughs.
        static readonly (Vector2 Base, Vector2 Tip, float Spread)[] Boughs =
        {
            (new Vector2(-.55f,-.06f), new Vector2(-.32f, .67f), 0),
            (new Vector2(-.21f, .02f), new Vector2( .04f,-.77f), 0),
            (new Vector2(-.11f, .03f), new Vector2( .22f, .86f), .115f),
            (new Vector2( .16f, .08f), new Vector2( .54f,-.80f), .15f),
            (new Vector2( .28f, .11f), new Vector2( .62f, .84f), .14f),
            (new Vector2( .51f, .15f), new Vector2( .86f,-.44f), .105f),
            (new Vector2( .57f, .16f), new Vector2( .93f, .60f), .10f)
        };

        static Color TreePixel(float x, float y, float noise)
        {
            float bend = .18f*x + .042f*Mathf.Sin(5*x + 1);
            float width = .248f - .132f*x + .028f*noise;
            float bark = (y - bend) / width;
            float breakLine = -.875f + .061f*Mathf.Sin(13*bark) + noise*.03f;
            if (x > breakLine - .065f && x < .965f && Mathf.Abs(bark) < 1)
            {
                if (x < breakLine + .075f)
                    return x < breakLine + .03f ? new Color(1,.85f,.54f) : new Color(.78f,.49f,.23f);
                float furrow = Mathf.Sin(16*bark + 2*Mathf.Sin(7*x + bark));
                float light = .63f + bark*.20f - .25f*bark*bark + noise*.12f;
                if (furrow < -.57f) light *= .60f;
                if (Mathf.Abs(bark-.54f) < .095f) light += .18f;
                return new Color(light, light*.61f, light*.34f);
            }
            Vector2 p = new Vector2(x,y);
            foreach (var branch in Boughs)
            {
                Vector2 axis = branch.Tip - branch.Base;
                float along = Vector2.Dot(p - branch.Base, axis) / axis.sqrMagnitude;
                if (along < 0 || along > 1) continue;
                Vector2 delta = p - (branch.Base + axis*along);
                // The billboard is much longer than it is tall in road coordinates.
                delta.y *= .39f;
                float r = delta.magnitude;
                if (r < .044f - .029f*along)
                    return along > .88f ? new Color(.94f,.73f,.44f) : new Color(.55f,.34f,.18f);
                float needle = Mathf.Repeat(along*4 - r*2, 1);
                if (r < branch.Spread * (1-along*.75f) * (1.29f-.61f*needle+noise*.23f))
                {
                    float light = .31f + needle*.16f + delta.y*.82f + noise*.11f;
                    return new Color(light*.59f, light, light*.73f);
                }
            }
            return Mathf.Abs(x) < .96f && Mathf.Abs(y-bend+.09f) < width+.035f
                ? new Color(.02f,.012f,.008f,.63f) : Color.clear;
        }

        void OnDestroy() { foreach (var asset in owned) if (asset) Destroy(asset); }
    }
}
